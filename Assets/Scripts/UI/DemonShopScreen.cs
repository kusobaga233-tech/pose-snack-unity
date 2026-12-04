using System;
using System.Collections.Generic;
using PoseSnake.Core;
using PoseSnake.Input;
using PoseSnake.Presentation;
using UnityEngine;
using UnityEngine.UI;

namespace PoseSnake.UI
{
    /// <summary>TV-v5 shop built as live, clipped UGUI. All three input sources share one modal/focus/transaction path.</summary>
    internal sealed partial class DemonShopScreen
    {
        private const float ViewTop = 171, ViewHeight = 744;
        private static readonly Rect View = new Rect(112, ViewTop, 1654, ViewHeight);
        private static readonly Color Ink = new Color32(235, 244, 255, 255), Muted = new Color32(171, 193, 220, 255);
        private static readonly Color Gold = new Color32(255, 215, 134, 255), Green = new Color32(150, 228, 145, 255);
        private static readonly Color Cyan = new Color32(113, 251, 255, 255);
        private static readonly Color[] Tiers = { Muted, new Color32(110, 225, 231, 255), new Color32(230, 122, 220, 255), new Color32(172, 150, 255, 255), new Color32(249, 182, 120, 255), Gold };
        private readonly List<Target> _common = new List<Target>(), _catalog = new List<Target>(), _closet = new List<Target>(), _dialog = new List<Target>();
        private readonly List<Text> _tierStatus = new List<Text>();
        private readonly Hand[] _hands = { new Hand(), new Hand() };
        private RectTransform _root, _content, _shop, _wardrobe, _wardrobeOptions, _modal;
        private Text _balance, _roleLabel, _hint, _actionGuide, _backGuide, _dragGuide;
        private readonly Text[] _seatLabel = new Text[2];
        private Image _thumb, _storeTab, _wardrobeTab;
        private Target _focus, _returnFocus, _shopFocus, _wardrobeApply;
        private bool _isWardrobe, _mouseReady;
        private float _scroll, _maxScroll, _openedAt;
        private int _seat = -1, _character, _optionPage, _generation, _pressGeneration;
        private int _transactionSource, _transactionPerson;
        private long _roleId;
        private string _account, _note = string.Empty;
        private DemonShopSnapshot _wallet;
        private DemonShopProduct _pending, _preview;
        private Target _press;
        private RectTransform _canvas;
        private int _handId0 = -2, _handId1 = -2;
        private bool _trackingOn;
        private float _retryTracking;
        internal Action ExitRequested;
        internal bool Visible { get { return _root != null && _root.gameObject.activeSelf; } }
        internal int OperatorSeat { get { return _seat; } }

        private sealed class Target
        {
            public Rect Area;
            public Image Focus;
            public Action<int> Fire;
            public DemonShopProduct Product;
            public Text Status;
            public Image Icon;
            public bool Scrolls;
            public float Radius;
        }

        internal void Build(RectTransform canvas)
        {
            _canvas = canvas;
            _root = UiKit.NewRect("DemonShop", canvas); UiKit.Stretch(_root);
            Image cover = UiKit.NewImage("Background", _root, FiveScreenArt.ModeBackground ?? UiSprites.BgMenu, Color.white);
            UiKit.Stretch(cover.rectTransform); cover.raycastTarget = true;
            Image wash = UiKit.NewImage("BlueScrim", _root, null, new Color32(8, 18, 42, 98)); UiKit.Stretch(wash.rectTransform);
            _shop = Layer("Products", _root);
            RectTransform clip = Place(UiKit.NewRect("ListClip", _shop), View);
            clip.gameObject.AddComponent<RectMask2D>();
            _content = Place(UiKit.NewRect("Rows", clip), new Rect(0, 0, View.width, ViewHeight));
            _thumb = Box("ProgressThumb", _shop, new Rect(1817, 171, 5, 105), 3, Muted);
            _wardrobe = Layer("Wardrobe", _root);
            _storeTab = Frame("ActiveShopTab", _root, new Rect(600, 48, 310, 76), 25, new Color32(147, 215, 229, 157), 1.5f, 7f);
            _wardrobeTab = Frame("ActiveWardrobeTab", _root, new Rect(1050, 48, 218, 76), 25, new Color32(147, 215, 229, 157), 1.5f, 7f);
            Target shopTab = Button(_common, _root, new Rect(600, 48, 310, 76), "大魔王商店", 46, delegate(int s) { Switch(false); }, false, 25);
            Target wearTab = Button(_common, _root, new Rect(1050, 48, 218, 76), "换衣间", 46, delegate(int s) { Switch(true); }, false, 25);
            _shopTitle = shopTab.Status; _wardrobeTitle = wearTab.Status;
            _roleLabel = Label(_root, "", new Rect(120, 36, 438, 32), 24, Muted, false, TextAnchor.MiddleLeft);
            for (int i = 0; i < 2; i++)
            {
                int seat = i;
                Target t = Button(_common, _root, new Rect(120 + i * 160, 76, 148, 42), "", 20,
                    delegate(int s) { ChooseOperator(seat, s); }, true, 16);
                _seatLabel[i] = t.Status;
            }
            _balance = Label(_root, "", new Rect(1460, 50, 245, 62), 38, Gold, true, TextAnchor.MiddleRight);
            Label(_root, DemonShopCatalog.ExampleLabel + " · " + DemonShopCatalog.LocalLabel, new Rect(1167, 113, 538, 30), 19, Muted, false, TextAnchor.MiddleRight);
            _hint = Label(_root, "", new Rect(120, 924, 1640, 35), 23, Muted, false, TextAnchor.MiddleLeft);
            LegendKey(_root, new Rect(120, 976, 51, 42), 0);
            Label(_root, "选择", new Rect(184, 974, 120, 44), 27, Muted, false, TextAnchor.MiddleLeft);
            LegendKey(_root, new Rect(327, 976, 59, 42), 1);
            _actionGuide = Label(_root, "", new Rect(400, 974, 307, 44), 27, Muted, false, TextAnchor.MiddleLeft);
            LegendKey(_root, new Rect(710, 976, 48, 42), 2);
            _backGuide = Label(_root, "", new Rect(770, 974, 240, 44), 27, Muted, false, TextAnchor.MiddleLeft);
            _dragGuide = Label(_root, "空白处握拳拖动", new Rect(1400, 974, 358, 44), 25, Muted, false, TextAnchor.MiddleRight);
            Box("FooterRule", _root, new Rect(120, 1051, 1638, 1), 0, new Color32(129, 230, 247, 92));
            for (int i = 0; i < 2; i++)
            {
                _hands[i].Dot = Box("P" + (i + 1) + "Wrist", _root, new Rect(0, 0, 15, 15), 7, i == 0 ? Cyan : Green);
                _hands[i].Dot.gameObject.SetActive(false);
            }
            BuildCatalog();
            Hide();
        }
        private Text _shopTitle, _wardrobeTitle;

        internal void Show()
        {
            _root.gameObject.SetActive(true);
            _openedAt = Time.unscaledTime;
            _mouseReady = false;
            _seat = -1;
            _note = string.Empty;
            _roleId = 0; _account = null;
            _wallet = null;
            SetFocus(null, false);
            ScrollTo(0);
            _shopFocus = First(_catalog);
            _isWardrobe = false;
            SyncOwner(true);
            Switch(false);
        }

        internal void Hide()
        {
            if (_root == null) return;
            CloseModal();
            CancelPresses();
            StopTracking();
            _root.gameObject.SetActive(false);
        }

        internal void Back()
        {
            if (!Visible) return;
            if (_modal != null) { CloseModal(); return; }
            if (_isWardrobe) { Switch(false); return; }
            if (ExitRequested != null) ExitRequested();
        }

        private void Switch(bool wardrobe)
        {
            if (_modal != null) return;
            if (!_isWardrobe && _catalog.Contains(_focus)) _shopFocus = _focus;
            _isWardrobe = wardrobe;
            _shop.gameObject.SetActive(!wardrobe);
            _wardrobe.gameObject.SetActive(wardrobe);
            _storeTab.gameObject.SetActive(!wardrobe);
            _wardrobeTab.gameObject.SetActive(wardrobe);
            _shopTitle.color = wardrobe ? Muted : Ink;
            _wardrobeTitle.color = wardrobe ? Ink : Muted;
            _actionGuide.text = wardrobe ? "预览 / 应用" : "查看商品 / 确认购买";
            _backGuide.text = wardrobe ? "返回商店" : "返回模式";
            _dragGuide.enabled = !wardrobe;
            if (wardrobe) { _optionPage = 0; LoadPreview(); BuildWardrobe(); }
            SetFocus(wardrobe ? First(_closet) : _shopFocus, false);
            CancelPresses();
        }

        private void ChooseOperator(int seat, int source)
        {
            // A hand can select only its own seat. A remote/mouse user explicitly selects a named role.
            if (source >= 0 && source != seat) { Note("请用自己的光标选择本人座位"); return; }
            RoleRef role = IdentityService.RoleOf(seat);
            if (role == null || !role.IsBound)
            {
                _seat = -1;
                SyncOwner(true);
                bool opened = !IdentityService.Current.IsGuest && IdentityService.RequestSelectRole(seat, IdentityService.UsedUserIds(seat));
                Note(opened ? "先在平台完成绑定，再点击该座位选为操作者" : "当前没有可用绑定；游客可以浏览，不能购买或应用");
                return;
            }
            _seat = seat;
            _note = string.Empty;
            SyncOwner(true);
        }

        private void SyncOwner(bool force)
        {
            Identity id = IdentityService.Current;
            RoleRef role = _seat < 0 || id.IsGuest ? null : IdentityService.RoleOf(_seat);
            long roleId = role != null && role.IsBound ? role.UserId : 0;
            if (!force && _account == id.AccountId && _roleId == roleId && CurrentSeatLabels()) return;
            if (!force && (_account != id.AccountId || _roleId != roleId))
            {
                _seat = -1; role = null; roleId = 0;
                Note("账号或绑定已变更，请重新选择操作者");
            }
            CloseModal();
            CancelPresses();
            _account = id.AccountId;
            _roleId = roleId;
            _wallet = roleId > 0 ? DemonShop.Load(_account, roleId) : null;
            _roleLabel.text = roleId > 0 ? "操作者：P" + (_seat + 1) + " · " + role.DisplayName : "游客浏览 · 请选择操作者";
            RefreshSeatLabels();
            RefreshWallet();
            if (_isWardrobe) { _optionPage = 0; LoadPreview(); BuildWardrobe(); SetFocus(_common[2 + Mathf.Max(_seat, 0)], false); }
            Note(_note);
        }
        private readonly string[] _seatText = new string[2];
        private string SeatText(int i)
        {
            RoleRef r = IdentityService.RoleOf(i);
            string n = r == null ? "绑定角色" : r.DisplayName;
            if (string.IsNullOrEmpty(n)) n = "平台角色";
            if (n.Length > 4) n = n.Substring(0, 4) + "…";
            return (_seat == i ? "✓ " : "") + "P" + (i + 1) + " " + n;
        }
        private bool CurrentSeatLabels() { return _seatText[0] == SeatText(0) && _seatText[1] == SeatText(1); }
        private void RefreshSeatLabels()
        {
            for (int i = 0; i < 2; i++)
            { _seatText[i] = _seatLabel[i].text = SeatText(i); _seatLabel[i].color = _seat == i ? Green : Ink; }
        }
        private bool HasWallet { get { return _wallet != null && _wallet.Status == DemonShopResult.Ok; } }
        private void Reload() { _wallet = _roleId > 0 ? DemonShop.Load(_account, _roleId) : null; RefreshWallet(); }
        private bool Owns(DemonShopProduct p) { return p != null && HasWallet && _wallet.Owns(p.Id); }
        private bool Locked(int tier) { return tier > (HasWallet ? _wallet.TierBest : 0); }
        private static string ProductTitle(DemonShopProduct p)
        {
            int split = p.Name.IndexOf(" · ", StringComparison.Ordinal);
            return split >= 0 ? p.Name.Substring(split + 3) : p.Name;
        }
        private static string Amount(int amount) { return amount.ToString("N0", System.Globalization.CultureInfo.InvariantCulture); }

        private void Note(string note)
        {
            _note = note ?? string.Empty;
            _hint.text = _note.Length > 0 ? _note : (_roleId == 0 ? "选定已绑定的平台角色后才能消费或换装" : !HasWallet ? "本机存档不可用，本次仅浏览" : "");
        }

        private void BuildCatalog()
        {
            float y = 0;
            for (int tier = 0; tier < DemonTier.Count; tier++)
            {
                if (tier > 0) Box("TierDivider", _content, new Rect(8, y, 1638, 1.5f), 0, new Color32(137, 162, 200, 110));
                Label(_content, DemonTier.NameOf(tier), new Rect(8, y + 7, 164, 50), 37, Tiers[tier], true, TextAnchor.MiddleLeft);
                _tierStatus.Add(Label(_content, "", new Rect(172, y + 12, 640, 38), 24, Muted, false, TextAnchor.MiddleLeft));
                y += 64;
                int n = 0;
                for (int i = 0; i < DemonShopCatalog.Products.Count; i++)
                {
                    DemonShopProduct p = DemonShopCatalog.Products[i];
                    if (p.Tier != tier) continue;
                    Rect area = new Rect(8 + n % 4 * 416, y + n / 4 * 187, 390, 165);
                    Surface("Product_" + p.Id, _content, area, 27, false);
                    Target t = Add(_catalog, _content, area, delegate(int s) { OpenProduct(p, s); }, true, 27);
                    t.Product = p;
                    t.Icon = Portrait(_content, new Rect(area.x + 32, area.y + 23, 122, 122), p.AvatarPath);
                    Label(_content, ProductTitle(p), new Rect(area.x + 170, area.y + 37, 212, 50), 33, Ink, true, TextAnchor.MiddleLeft);
                    t.Status = Label(_content, "", new Rect(area.x + 170, area.y + 94, 212, 46), 27, Gold, true, TextAnchor.MiddleLeft);
                    n++;
                }
                y += ((n + 3) / 4) * 187 - (n == 0 ? 0 : 4);
            }
            _maxScroll = Mathf.Max(0, y - ViewHeight);
            ScrollTo(0);
        }

        private void RefreshWallet()
        {
            _balance.text = HasWallet ? "◈ " + Amount(_wallet.Balance) : "◈ —";
            for (int i = 0; i < _tierStatus.Count; i++) _tierStatus[i].text = Amount(DemonTier.ThresholdOf(i)) + (Locked(i) ? " 分解锁" : " 分起");
            for (int i = 0; i < _catalog.Count; i++)
            {
                Target t = _catalog[i];
                bool own = Owns(t.Product), locked = !own && Locked(t.Product.Tier);
                t.Status.text = own ? "✓ 已拥有" : locked ? "未解锁" : "◈ " + Amount(t.Product.Price);
                t.Status.color = own ? Green : locked ? Muted : Gold;
                t.Icon.color = locked ? (Color)new Color32(165, 174, 196, 140) : Color.white;
            }
        }

        private void ScrollTo(float y)
        {
            _scroll = Mathf.Clamp(y, 0f, _maxScroll);
            _content.anchoredPosition = new Vector2(0, _scroll);
            float height = Mathf.Clamp(ViewHeight * ViewHeight / (ViewHeight + _maxScroll), 58f, 106f);
            float from = _maxScroll > 0 ? _scroll / _maxScroll * (ViewHeight - height) : 0;
            Place(_thumb.rectTransform, new Rect(1817, ViewTop + from, 5, height));
            _thumb.enabled = _maxScroll > 0;
        }

        private bool ActorCanUse(int source)
        {
            RoleRef live = _seat < 0 ? null : IdentityService.RoleOf(_seat);
            return HasWallet && live != null && live.IsBound && live.UserId == _roleId
                && IdentityService.Current.AccountId == _account && (source < 0 || source == _seat);
        }

        private void OpenProduct(DemonShopProduct p, int source)
        {
            if (_modal != null) return;
            _returnFocus = _focus;
            _pending = p;
            bool owned = Owns(p), locked = !owned && Locked(p.Tier);
            bool canBuy = !owned && !locked && ActorCanUse(source) && _wallet.Balance >= p.Price;
            _transactionSource = source;
            _transactionPerson = source >= 0 ? _hands[source].Person : -1;
            string status = owned ? "✓ 已拥有 · 在换衣间应用" : locked ? Amount(DemonTier.ThresholdOf(p.Tier)) + " 分解锁" : !ActorCanUse(source) ? "请由已绑定的操作者购买" : _wallet.Balance < p.Price ? "余额不足" : "◈ " + Amount(p.Price);
            DrawModal(canBuy ? "确认购买" : "查看商品", p, status, canBuy, owned ? Green : locked ? Muted : Gold, false);
        }

        private void DrawModal(string title, DemonShopProduct p, string detail, bool confirm, Color color, bool success)
        {
            ReplaceModal();
            Image scrim = UiKit.NewImage("ModalScrim", _modal, null, new Color32(3, 9, 21, 190));
            UiKit.Stretch(scrim.rectTransform); scrim.raycastTarget = true;
            Surface("DialogPanel", _modal, new Rect(630, 236, 660, 608), 43, true);
            Label(_modal, title, new Rect(680, 275, 560, 74), 48, Ink, true, TextAnchor.MiddleCenter);
            Portrait(_modal, new Rect(877, 391, 166, 166), p.AvatarPath);
            if (success)
            {
                Box("CheckBack", _modal, new Rect(998, 510, 46, 46), 23, new Color32(8, 47, 61, 255));
                Frame("CheckRing", _modal, new Rect(998, 510, 46, 46), 23, Green, 2, 0);
                Label(_modal, "✓", new Rect(998, 509, 46, 46), 32, Green, true, TextAnchor.MiddleCenter);
            }
            Label(_modal, p.Name, new Rect(680, 566, 560, 61), 40, Ink, true, TextAnchor.MiddleCenter);
            if (!string.IsNullOrEmpty(detail)) Label(_modal, detail, new Rect(680, 631, 560, 51), confirm ? 36 : 26, color, true, TextAnchor.MiddleCenter);
            if (confirm)
            {
                Button(_dialog, _modal, new Rect(678, 725, 264, 68), "取消", 31, delegate(int s) { CloseModal(); }, true, 33);
                Button(_dialog, _modal, new Rect(978, 725, 264, 68), "确认购买", 31, Confirm, true, 33);
            }
            else Button(_dialog, _modal, new Rect(789, 725, 342, 68), success ? "完成" : "返回", 31, delegate(int s) { CloseModal(); }, true, 33);
            SetFocus(First(_dialog), false);
            BringDotsForward();
        }

        private void Confirm(int source)
        {
            if (_pending == null || _modal == null) return;
            // Input cannot be handed off mid-transaction; never accept a second person’s fist.
            if ((_transactionSource >= 0 && (source != _transactionSource || _hands[source].Person != _transactionPerson))
                || (_transactionSource < 0 && source >= 0)) { Note("请由开启确认的操作者完成购买"); return; }
            DemonShopProduct p = _pending;
            if (!ActorCanUse(source)) { CloseModal(); Note("绑定已变更，购买已取消"); return; }
            _pending = null; // Consume before persisting; input transitions below invalidate all in-flight presses.
            CancelPresses();
            DemonShopResult result = DemonShop.ConfirmPurchase(_account, _roleId, p.Id);
            Reload();
            if (result == DemonShopResult.Ok) { Note(""); DrawModal("购买成功", p, "", false, Green, true); }
            else DrawModal("未完成购买", p, ErrorText(result), false, Muted, false);
        }

        private static string ErrorText(DemonShopResult result)
        {
            switch (result)
            {
                case DemonShopResult.AlreadyOwned: return "已拥有，未扣款";
                case DemonShopResult.TierLocked: return "段位未解锁";
                case DemonShopResult.InsufficientFunds: return "余额不足";
                default: return "身份或本机存档不可用，请返回后重试";
            }
        }
        private void ReplaceModal()
        {
            if (_modal != null) Retire(_modal);
            _dialog.Clear();
            _modal = Layer("PurchaseModal", _root);
            CancelPresses();
        }
        private void CloseModal()
        {
            if (_modal == null) return;
            Retire(_modal); _modal = null;
            _dialog.Clear(); _pending = null;
            SetFocus(_returnFocus, false); _returnFocus = null;
            CancelPresses();
        }
    }
}
