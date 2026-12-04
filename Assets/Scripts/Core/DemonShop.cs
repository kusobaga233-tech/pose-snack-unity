using System;
using System.Collections.Generic;
using UnityEngine;

namespace PoseSnake.Core
{
    public enum DemonShopResult
    {
        Ok, NoRole, IdentityChanged, Corrupt, ReadFailed, WriteFailed,
        InvalidProduct, AlreadyOwned, TierLocked, InsufficientFunds, NotOwned
    }

    public sealed class DemonShopSnapshot
    {
        public readonly DemonShopResult Status;
        public readonly int Balance;
        public readonly int TierBest;
        private readonly DemonShopState _state;

        internal DemonShopSnapshot(DemonShopResult status, int tierBest, DemonShopState state)
        {
            Status = status;
            TierBest = tierBest;
            _state = status == DemonShopResult.Ok ? state : null;
            Balance = _state != null ? _state.Balance : 0;
        }

        public bool Owns(string productId)
        {
            return _state != null && productId != null && _state.Owned.Contains(productId);
        }

        public DemonShopProduct EquippedFor(string baseSkinId)
        {
            return _state != null ? _state.EquippedFor(baseSkinId) : null;
        }
    }

    internal sealed class DemonShopState
    {
        public int Balance = DemonShop.InitialBalance;
        public readonly HashSet<string> Owned = new HashSet<string>(StringComparer.Ordinal);
        public readonly Dictionary<string, string> Equipped = new Dictionary<string, string>(StringComparer.Ordinal);

        public DemonShopProduct EquippedFor(string baseSkinId)
        {
            string sku;
            return baseSkinId != null && Equipped.TryGetValue(baseSkinId, out sku)
                ? DemonShopCatalog.Find(sku) : null;
        }
    }

    /// <summary>Local-only, per account/role. All calls from the Unity main thread; no cloud or round writes.</summary>
    public static class DemonShop
    {
        public const int InitialBalance = 9999;
        private static readonly DemonShopLedger Ledger = new DemonShopLedger(
            new LocalDemonShopDisk(delegate { return Application.persistentDataPath; }), Authorize, ReadBestTier);

        public static DemonShopSnapshot Load(string accountId, long roleUserId)
        {
            return Ledger.Load(accountId, roleUserId);
        }

        // Confirm only after UI approval with the exact account, role, and SKU shown in the modal.
        // Permanent single-purchase SKU ownership is the durable idempotency key for this operation.
        public static DemonShopResult ConfirmPurchase(string accountId, long roleUserId, string productId)
        {
            return Ledger.ConfirmPurchase(accountId, roleUserId, productId);
        }

        public static DemonShopResult Equip(string accountId, long roleUserId, string baseSkinId, string productId)
        {
            return Ledger.Equip(accountId, roleUserId, baseSkinId, productId);
        }

        // Selection/match setup use this read-only API; call at snapshot time, not each render frame.
        public static DemonShopProduct ResolveAppearance(string accountId, long roleUserId, string baseSkinId)
        {
            return Ledger.ResolveAppearance(accountId, roleUserId, baseSkinId);
        }

        private static DemonShopResult Authorize(string accountId, long roleUserId)
        {
            Identity current = IdentityService.Current;
            if (current == null || current.IsGuest || roleUserId <= 0 || string.IsNullOrEmpty(accountId)
                || current.AccountId == Identity.GuestAccountId || accountId == Identity.GuestAccountId)
                return DemonShopResult.NoRole;
            if (!string.Equals(current.AccountId, accountId, StringComparison.Ordinal))
                return DemonShopResult.IdentityChanged;
            RoleRef[] roles = IdentityService.Roles;
            if (roles != null)
                for (int i = 0; i < roles.Length; i++)
                    if (roles[i] != null && roles[i].UserId == roleUserId) return DemonShopResult.Ok;
            return DemonShopResult.NoRole;
        }

        private static int ReadBestTier(string accountId, long roleUserId)
        {
            IDemonStore scores = DemonStore.Disk;
            if (scores == null) throw new InvalidOperationException("Rank store not ready");
            // Reuse existing read-only score normalization (a legacy missing TierBest is at least
            // the tier its saved Points have already reached). Purchases never update that score slot.
            return DemonSave.LoadScope(scores, DemonSave.ScopeOf(accountId, roleUserId)).TierBest;
        }
    }

    internal sealed class DemonShopLedger
    {
        private readonly IDemonShopDisk _disk;
        private readonly Func<string, long, DemonShopResult> _authorize;
        private readonly Func<string, long, int> _readBestTier;
        private readonly object _gate = new object();

        public DemonShopLedger(IDemonShopDisk disk, Func<string, long, DemonShopResult> authorize,
            Func<string, long, int> readBestTier)
        {
            _disk = disk;
            _authorize = authorize;
            _readBestTier = readBestTier;
        }

        public DemonShopSnapshot Load(string account, long user)
        {
            lock (_gate)
            {
                string key;
                bool missing;
                DemonShopState state;
                DemonShopResult result = Read(account, user, out key, out missing, out state);
                int tierBest = 0;
                if (result == DemonShopResult.Ok) result = ReadTier(account, user, out tierBest);
                if (result == DemonShopResult.Ok && missing) result = Write(key, state, missing);
                return new DemonShopSnapshot(result, tierBest, state);
            }
        }

        public DemonShopResult ConfirmPurchase(string account, long user, string productId)
        {
            lock (_gate)
            {
                string key;
                bool missing;
                DemonShopState state;
                DemonShopResult result = Read(account, user, out key, out missing, out state);
                if (result != DemonShopResult.Ok) return result;
                DemonShopProduct product = DemonShopCatalog.Find(productId);
                if (product == null) return DemonShopResult.InvalidProduct;
                if (state.Owned.Contains(product.Id)) return DemonShopResult.AlreadyOwned;
                int tierBest;
                result = ReadTier(account, user, out tierBest);
                if (result != DemonShopResult.Ok) return result;
                if (!DemonShopCatalog.IsUnlocked(product.Tier, tierBest)) return DemonShopResult.TierLocked;
                if (state.Balance < product.Price) return DemonShopResult.InsufficientFunds;
                state.Balance -= product.Price;
                state.Owned.Add(product.Id);
                return Write(key, state, missing);
            }
        }

        public DemonShopResult Equip(string account, long user, string baseSkinId, string productId)
        {
            lock (_gate)
            {
                string key;
                bool missing;
                DemonShopState state;
                DemonShopResult result = Read(account, user, out key, out missing, out state);
                if (result != DemonShopResult.Ok) return result;
                if (!DemonShopCodec.IsToken(baseSkinId)) return DemonShopResult.InvalidProduct;
                if (string.IsNullOrEmpty(productId))
                {
                    return state.Equipped.Remove(baseSkinId) ? Write(key, state, missing) : DemonShopResult.Ok;
                }
                DemonShopProduct product = DemonShopCatalog.Find(productId);
                if (product == null || product.BaseSkinId != baseSkinId) return DemonShopResult.InvalidProduct;
                if (!state.Owned.Contains(productId)) return DemonShopResult.NotOwned;
                string current;
                if (state.Equipped.TryGetValue(baseSkinId, out current) && current == productId)
                    return DemonShopResult.Ok;
                state.Equipped[baseSkinId] = productId;
                return Write(key, state, missing);
            }
        }

        public DemonShopProduct ResolveAppearance(string account, long user, string baseSkinId)
        {
            lock (_gate)
            {
                string key;
                bool missing;
                DemonShopState state;
                DemonShopResult result = Read(account, user, out key, out missing, out state);
                return result == DemonShopResult.Ok && !missing ? state.EquippedFor(baseSkinId) : null;
            }
        }

        private DemonShopResult Read(string account, long user, out string key, out bool missing, out DemonShopState state)
        {
            key = null;
            missing = false;
            state = null;
            DemonShopResult status = _authorize(account, user);
            if (status != DemonShopResult.Ok) return status;
            try
            {
                key = DemonShopCodec.Key(account, user);
                string raw;
                missing = !_disk.TryRead(key, out raw);
                if (missing) state = new DemonShopState();
                else if (!DemonShopCodec.TryDecode(key, raw, out state)) return DemonShopResult.Corrupt;
                return DemonShopResult.Ok;
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[DemonShop] Local wallet read failed: " + ex.GetType().Name);
                return DemonShopResult.ReadFailed;
            }
        }

        private DemonShopResult ReadTier(string account, long user, out int tierBest)
        {
            try { tierBest = _readBestTier(account, user); return DemonShopResult.Ok; }
            catch (Exception ex)
            {
                tierBest = 0;
                Debug.LogWarning("[DemonShop] Rank read failed: " + ex.GetType().Name);
                return DemonShopResult.ReadFailed;
            }
        }

        private DemonShopResult Write(string key, DemonShopState state, bool missing)
        {
            try
            {
                _disk.Commit(key, DemonShopCodec.Encode(key, state), missing);
                return DemonShopResult.Ok;
            }
            catch (Exception ex)
            {
                // Do not publish tentative state or write a compensating update. Re-read on next attempt;
                // even if the prior commit landed but raised an error, ownership prevents a second debit.
                Debug.LogWarning("[DemonShop] Local wallet commit failed: " + ex.GetType().Name);
                return DemonShopResult.WriteFailed;
            }
        }
    }
}
