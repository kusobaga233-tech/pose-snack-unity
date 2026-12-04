using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace PoseSnake.Core
{
    internal interface IDemonShopDisk
    {
        // False means definitively absent, not an unreadable/invalid file. Invalid content returns true.
        bool TryRead(string key, out string content);
        void Commit(string key, string content, bool wasMissing);
    }

    internal sealed class LocalDemonShopDisk : IDemonShopDisk
    {
        private readonly Func<string> _storageRoot;
        private static readonly Encoding Utf8 = new UTF8Encoding(false, true);

        public LocalDemonShopDisk(Func<string> storageRoot) { _storageRoot = storageRoot; }

        public bool TryRead(string key, out string content)
        {
            string file = PathOf(key);
            FileStream input;
            try { input = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read); }
            catch (FileNotFoundException) { content = null; return false; }
            catch (DirectoryNotFoundException) { content = null; return false; }
            using (input)
            {
                if (input.Length > DemonShopCodec.MaxStateChars) { content = null; return true; }
                byte[] bytes = new byte[(int)input.Length];
                int filled = 0;
                while (filled < bytes.Length)
                {
                    int count = input.Read(bytes, filled, bytes.Length - filled);
                    if (count == 0) throw new IOException("Truncated wallet read");
                    filled += count;
                }
                if (input.ReadByte() != -1) throw new IOException("Wallet changed during read");
                try { content = Utf8.GetString(bytes); }
                catch (DecoderFallbackException) { content = null; }
                return true;
            }
        }

        public void Commit(string key, string content, bool wasMissing)
        {
            string file = PathOf(key);
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            string tmp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                byte[] bytes = Utf8.GetBytes(content);
                using (FileStream output = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    output.Write(bytes, 0, bytes.Length);
                    output.Flush(true);
                }
                // Same-directory atomic publication; never replace via truncate or delete-then-move.
                if (wasMissing) File.Move(tmp, file);
                else File.Replace(tmp, file, null);
            }
            finally
            {
                try { File.Delete(tmp); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        private string PathOf(string key)
        {
            string root = _storageRoot();
            if (string.IsNullOrEmpty(root) || !Path.IsPathRooted(root)) throw new IOException("No persistent data root");
            return Path.Combine(Path.Combine(root, "demon-shop-local-v1"), key + ".wallet");
        }
    }

    internal static class DemonShopCodec
    {
        // ASCII-only so this is also a byte limit. Not a per-tier or per-character product count limit.
        public const int MaxStateChars = 1024 * 1024;
        private const string Version = "SHOP1";
        private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

        public static string Key(string account, long user)
        {
            return Hash(account.Length.ToString(Invariant) + ":" + account + ":" + user.ToString(Invariant));
        }

        public static string Encode(string key, DemonShopState state)
        {
            List<string> owned = new List<string>(state.Owned);
            owned.Sort(StringComparer.Ordinal);
            List<string> equipped = new List<string>(state.Equipped.Count);
            foreach (KeyValuePair<string, string> kv in state.Equipped) equipped.Add(kv.Key + ":" + kv.Value);
            equipped.Sort(StringComparer.Ordinal);
            string body = Version + "|" + key + "|" + state.Balance.ToString(Invariant) + "|"
                + string.Join(",", owned.ToArray()) + "|" + string.Join(",", equipped.ToArray());
            string result = body + "|" + Hash(body);
            if (result.Length > MaxStateChars) throw new IOException("Wallet too large");
            return result;
        }

        public static bool TryDecode(string key, string raw, out DemonShopState state)
        {
            state = null;
            if (string.IsNullOrEmpty(raw) || raw.Length > MaxStateChars) return false;
            int checksum = raw.LastIndexOf('|');
            if (checksum <= 0 || raw.Length - checksum - 1 != 64
                || !string.Equals(Hash(raw.Substring(0, checksum)), raw.Substring(checksum + 1), StringComparison.Ordinal))
                return false;

            string[] fields = raw.Substring(0, checksum).Split('|');
            int balance;
            if (fields.Length != 5 || fields[0] != Version || fields[1] != key
                || !int.TryParse(fields[2], NumberStyles.None, Invariant, out balance)
                || balance < 0 || balance > DemonShop.InitialBalance || fields[2] != balance.ToString(Invariant)) return false;
            DemonShopState result = new DemonShopState { Balance = balance };
            if (fields[3].Length != 0)
                foreach (string id in fields[3].Split(','))
                    if (!IsToken(id) || !result.Owned.Add(id)) return false;
            if (fields[4].Length != 0)
                foreach (string entry in fields[4].Split(','))
                {
                    string[] pair = entry.Split(':');
                    if (pair.Length != 2 || !IsToken(pair[0]) || !result.Owned.Contains(pair[1])
                        || result.Equipped.ContainsKey(pair[0])) return false;
                    DemonShopProduct product = DemonShopCatalog.Find(pair[1]);
                    // Retired SKUs are preserved (and simply cannot render unless in the current catalog).
                    if (product != null && product.BaseSkinId != pair[0]) return false;
                    result.Equipped.Add(pair[0], pair[1]);
                }
            state = result;
            return true;
        }

        public static bool IsToken(string value)
        {
            if (string.IsNullOrEmpty(value) || value.Length > 80) return false;
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                if (!(c >= 'a' && c <= 'z') && !(c >= '0' && c <= '9') && c != '-' && c != '_') return false;
            }
            return true;
        }

        private static string Hash(string value)
        {
            byte[] data = Encoding.UTF8.GetBytes(value);
            byte[] hash;
            using (SHA256 algorithm = SHA256.Create()) hash = algorithm.ComputeHash(data);
            StringBuilder text = new StringBuilder(64);
            for (int i = 0; i < hash.Length; i++) text.Append(hash[i].ToString("x2", Invariant));
            return text.ToString();
        }
    }
}
