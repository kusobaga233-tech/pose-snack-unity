using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using UnityEngine;

namespace PoseSnake.Core
{
    /// <summary>Purely cosmetic SKU; BaseSkinId remains the existing animation/character ID.</summary>
    public sealed class DemonShopProduct
    {
        public readonly string Id;
        public readonly int Tier;
        public readonly string Name;
        public readonly int Price;
        public readonly string BaseSkinId;
        public readonly string AvatarPath;
        public readonly Color BodyColor;
        public readonly Color HeadTint;
        public readonly Color AccentColor;

        internal DemonShopProduct(string id, int tier, string name, int price, string baseSkinId,
            Color bodyColor, Color headTint, Color accentColor)
        {
            Id = id;
            Tier = tier;
            Name = name;
            Price = price;
            BaseSkinId = baseSkinId;
            AvatarPath = "Baked/DemonShop/" + id;
            BodyColor = bodyColor;
            HeadTint = headTint;
            AccentColor = accentColor;
        }
    }

    public static class DemonShopCatalog
    {
        public const string ExampleLabel = "首版示例 · 价格与外观非最终";
        public const string LocalLabel = "本机存档 · 不跨设备同步";

        // Add rows freely; keep SKU IDs stable once released. No one-SKU-per-tier/skin assumption.
        public static readonly ReadOnlyCollection<DemonShopProduct> Products = Array.AsReadOnly(new[]
        {
            Make("classic-coral", 0, "经典蛇 · 柚红", 199, "default", 0xf26877, 0xffc7c8, 0xffe0a3),
            Make("shocked-grape", 0, "震惊蛇 · 葡萄霜", 250, "shocked", 0xa881ff, 0xe5c5ff, 0xded4ff),
            Make("pixel-soda", 0, "像素蛇 · 草莓汽水", 280, "pixel", 0xfa547b, 0xffa2b8, 0xffd0db),
            Make("block-mint", 0, "方块蛇 · 薄荷糖砖", 300, "block", 0x42d9a0, 0x9dffdb, 0xd5ffe9),
            Make("lowpoly-ice", 0, "几何蛇 · 冰蓝切面", 320, "lowpoly", 0x51b4f8, 0xa7deff, 0xd8f0ff),
            Make("neon-lime", 0, "霓虹蛇 · 嫩黄电环", 350, "neon", 0xdbef49, 0xf0ffa9, 0xf7ffd2),
            Make("glitch-acid", 1, "故障蛇 · 酸橙讯号", 650, "glitch", 0xc9f457, 0xefffa1, 0xe2ffa2),
            Make("classic-ocean", 1, "经典蛇 · 远洋蓝", 700, "default", 0x4080e8, 0x93c2ff, 0xdfeeff),
            Make("shocked-melon", 1, "震惊蛇 · 蜜瓜绿", 750, "shocked", 0x65d958, 0xbcffaa, 0xe7ffdb),
            Make("lowpoly-amber", 2, "几何蛇 · 琥珀晶面", 1100, "lowpoly", 0xffb249, 0xffdfad, 0xffebaa),
            Make("pixel-chrome", 2, "像素蛇 · 铬黄磁带", 1200, "pixel", 0xecc536, 0xffed9c, 0xfff9d5),
            Make("block-plum", 2, "方块蛇 · 梅紫糖砖", 1300, "block", 0xa966df, 0xe5b6ff, 0xf2d9ff),
            Make("pixel-aqua", 3, "像素蛇 · 青潮", 1600, "pixel", 0x42e6e5, 0xaaffff, 0xc8fffb),
            Make("glitch-red", 3, "故障蛇 · 红色警报", 1700, "glitch", 0xfa4d40, 0xffaa9d, 0xffd1ba),
            Make("shocked-azure", 3, "震惊蛇 · 晴空蓝", 1850, "shocked", 0x41bcf6, 0x9edbff, 0xd6f6ff),
            Make("neon-magenta", 4, "霓虹蛇 · 玫红频谱", 2400, "neon", 0xff52ad, 0xffb2ed, 0xffc7f7),
            Make("classic-violet", 4, "经典蛇 · 紫藤", 2500, "default", 0xa46af2, 0xd6adff, 0xf5e2ff),
            Make("lowpoly-rose", 4, "几何蛇 · 绯晶", 2650, "lowpoly", 0xf54476, 0xff9dbb, 0xffd7e0),
            Make("block-cobalt", 5, "方块蛇 · 钴蓝瓷釉", 3800, "block", 0x588bff, 0xb1ceff, 0xe0f0ff),
            Make("glitch-aqua", 5, "故障蛇 · 青色终端", 4000, "glitch", 0x3bdaca, 0x9efff4, 0xc2fff2),
            Make("neon-orange", 5, "霓虹蛇 · 橙色余辉", 4200, "neon", 0xff8834, 0xffc994, 0xffe8cd)
        });

        private static readonly Dictionary<string, DemonShopProduct> ById = Index();

        public static DemonShopProduct Find(string productId)
        {
            DemonShopProduct product;
            return productId != null && ById.TryGetValue(productId, out product) ? product : null;
        }

        // TierBest is a historical tier index, not the player's spendable currency or current Points.
        public static bool IsUnlocked(int tier, int tierBest)
        {
            return tier >= 0 && tier < DemonTier.Count && tierBest >= 0 && tierBest < DemonTier.Count
                && DemonTier.ThresholdOf(tierBest) >= DemonTier.ThresholdOf(tier);
        }

        private static Dictionary<string, DemonShopProduct> Index()
        {
            Dictionary<string, DemonShopProduct> index = new Dictionary<string, DemonShopProduct>(StringComparer.Ordinal);
            for (int i = 0; i < Products.Count; i++)
            {
                DemonShopProduct product = Products[i];
                if (product.Tier < 0 || product.Tier >= DemonTier.Count || product.Price <= 0
                    || !DemonShopCodec.IsToken(product.Id) || !DemonShopCodec.IsToken(product.BaseSkinId))
                    throw new InvalidOperationException("Invalid demo shop catalog entry: " + product.Id);
                index.Add(product.Id, product);
            }
            return index;
        }

        private static DemonShopProduct Make(string id, int tier, string name, int price, string baseSkinId,
            int body, int tint, int accent)
        {
            return new DemonShopProduct(id, tier, name, price, baseSkinId, Rgb(body), Rgb(tint), Rgb(accent));
        }

        private static Color Rgb(int rgb)
        {
            return new Color32((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 255);
        }
    }
}
