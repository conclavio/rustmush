using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Net;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// The panel bar at the top right: how the connection is, and a word for each window with the cap of its key. It stays while
    /// a window is open, so it lies on a canvas of its own above the windows. A key has its cap only where it does that on the
    /// screen where the player is (<see cref="IsKeyLive"/>); the word can always be pressed. Under the bar stands one line with
    /// the figures of the ship, while no window is open.
    /// </summary>
    public sealed class TacSimPanelBar
    {
        public const string BarName = "PanelBar";
        public const string MenuButton = "Nav_Menu";
        /// <summary>The line with the figures of the ship. `TacSimWindowRoom` knows it by this name, from when it was the clock.</summary>
        internal const string StatusStrip = "StatusStrip";
        /// <summary>Above the canvas of the HUD (20), and below that of the minds (22) and the studio (23) while they are open. The menu is above all (24).</summary>
        internal const int SortingOrder = 21;
        internal const float StripTop = TacSimFrameLayout.TopMargin + TacSimFrameLayout.BarHeight + 8f;
        internal const float StripHeight = 32f;
        private const float MostFigure = 240f;

        private const float Pad = 8f;

        private sealed class Entry
        {
            public KeyCode Key;
            public Button Button;
            public RectTransform Box;
            public RectTransform Cap;
            public float CapWidth;
            public Text Word;
            public Image Badge;
            public Text BadgeText;
        }

        private readonly TacSimHudController _hud;
        private readonly Font _font;
        private readonly Canvas _canvas;
        private readonly RectTransform _bar;
        private readonly RectTransform _place;
        private readonly RectTransform _strip;
        private readonly List<Entry> _entries = new List<Entry>();
        private readonly List<Text> _figures = new List<Text>();
        private readonly Image _mark;
        private readonly Text _state;
        private bool _hidden;
        private bool _laidOut;
        private float _laidOutAt;

        /// <summary>The menu that drops from the last word of the bar.</summary>
        public TacSimEscMenu Menu { get; }

        /// <param name="place">The panel with the name of the place, which gets the room to the left of the bar.</param>
        public TacSimPanelBar(Transform hudRoot, Font font, TacSimHudController hud, RectTransform place)
        {
            _hud = hud;
            _font = font;
            _place = place;

            _strip = TacSimBarParts.Box(hudRoot, StatusStrip);
            TacSimUiTheme.ApplyPanelChrome(_strip.gameObject.AddComponent<Image>(), TacSimBarParts.Panel);
            _strip.gameObject.SetActive(false);

            var layer = TacSimBarParts.Box(hudRoot, "PanelBarLayer");
            TacSimBarParts.Place(layer, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            _canvas = layer.gameObject.AddComponent<Canvas>();
            _canvas.vertexColorAlwaysGammaSpace = true;
            layer.gameObject.AddComponent<GraphicRaycaster>();
            StandAbove();

            _bar = TacSimBarParts.Box(layer, BarName);
            TacSimUiTheme.ApplyPanelChrome(_bar.gameObject.AddComponent<Image>(), TacSimBarParts.Panel);
            _mark = TacSimBarParts.Box(_bar, "ConnectionMark").gameObject.AddComponent<Image>();
            _mark.raycastTarget = false;
            _state = TacSimBarParts.Word(_bar, font, string.Empty, 13, FontStyle.Normal, TextAnchor.MiddleLeft, TacSimBarParts.Muted);

            Add("Nav_Cargo", KeyCode.I, "I", "Cargo", "InventoryManifestModal", () => _hud.InventoryModal.ToggleOpen());
            Add("Nav_Journal", KeyCode.J, "J", "Journal", "QuestAndOpsJournalModal", () => _hud.QuestJournal.ToggleOpen());
            Add("Nav_Social", KeyCode.O, "O", "Social", "SocialMailCommsModal", () => _hud.SocialModal.ToggleOpen());
            Add("Nav_Nav", KeyCode.N, "N", "Nav", "OpsDirectoryModal", () => _hud.OpsDirectory.ToggleOpen());
            Add("Nav_Sheet", KeyCode.C, "C", "Sheet", "CharacterShipSheetModal", () => _hud.CharacterSheet.ToggleOpen());
            Add("Nav_Map", KeyCode.M, "M", "Map", "SolarSystemMapOverlay", () => _hud.SolarMap.SetOpen(!_hud.SolarMap.IsOpen));
            Add("Nav_Help", KeyCode.Slash, "?", "Help", "KeybindsAndMacrosModal", () => _hud.KeybindHelp.ToggleOpen());
            Add("Nav_Bug", KeyCode.F12, "F12", "Bug", null, () => _hud.AskForBugReport());
            Add(MenuButton, KeyCode.Escape, "Esc", "Menu", null, null);
            foreach (var quiet in _entries.Skip(6)) quiet.Word.color = TacSimBarParts.Muted;

            Menu = new TacSimEscMenu(layer, font, hud, this);
            ShowConnection(MushWsConnectionState.Disconnected);
        }

        /// <param name="window">The window that the word stands for, by its name in the <see cref="TacSimWindowStack"/>.</param>
        private void Add(string name, KeyCode key, string cap, string word, string window, Action opens)
        {
            var button = TacSimBarParts.Flat(_bar, name, () =>
            {
                if (opens == null) { Menu.SetOpen(!Menu.IsOpen); return; }
                Menu.SetOpen(false);
                if (window != null) _hud.WindowStack.Press(window, opens);
                else opens();
            });
            var entry = new Entry { Key = key, Button = button, Box = (RectTransform)button.transform };
            entry.Word = TacSimBarParts.Word(entry.Box, _font, word, 14, FontStyle.Normal, TextAnchor.MiddleLeft, TacSimBarParts.Bright);
            entry.Cap = TacSimBarParts.Cap(entry.Box, _font, cap, out entry.CapWidth);
            entry.Badge = TacSimBarParts.Box(entry.Box, "Badge").gameObject.AddComponent<Image>();
            entry.Badge.sprite = TacSimBarParts.Of(TacSimBarParts.Shape.Dot);
            entry.Badge.raycastTarget = false;
            entry.BadgeText = TacSimBarParts.Word(entry.Badge.transform, _font, string.Empty, 11, FontStyle.Bold, TextAnchor.MiddleCenter, TacSimBarParts.OnCyan);
            TacSimBarParts.Place(entry.BadgeText.rectTransform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            entry.Badge.gameObject.SetActive(false);
            _entries.Add(entry);
        }

        private Entry One(string name) => _entries.Find(one => one.Box.name == name);

        /// <summary>
        /// Whether the key does on this screen what the bar or the menu says beside it. The arena, the helm and a docking by hand
        /// take some keys for themselves. Esc closes an open window first, so it opens the menu only while none is open.
        /// </summary>
        public bool IsKeyLive(KeyCode key)
        {
            if (key == KeyCode.Escape) return !IsWindowOpen;
            if (key == KeyCode.F10) return _hud.BoundWsClient?.State == MushWsConnectionState.Online;
            return !_hud.ShouldSuppressModalHotkeyForCombat(key);
        }

        private bool IsWindowOpen => _hud.IsModalOpen || (_hud.ReplayHud != null && _hud.ReplayHud.IsVisible);

        // ---- What the bar shows ------------------------------------------------------------------------------

        public string ConnectionWord => _state.text;
        internal Sprite ConnectionMark => _mark.sprite;
        internal Color ConnectionColor => _mark.color;
        /// <summary>The canvas of the bar and the menu, for a small panel that hangs from the line under it.</summary>
        internal Transform Layer => _bar.parent;
        internal bool HasCap(string name) => One(name).Cap.gameObject.activeSelf;
        internal string BadgeOf(string name) => One(name).Badge.gameObject.activeSelf ? One(name).BadgeText.text : string.Empty;
        /// <summary>Whether a quest asks for something: an offer here, a step, or a quest to hand in.</summary>
        public bool JournalAsks { get; private set; }
        internal Color JournalColor => One("Nav_Journal").Word.color;

        public void ShowConnection(MushWsConnectionState state)
        {
            // Not in amber while it reconnects: that color is for the quest and the next step.
            var (word, shape, mark, text) = state switch
            {
                MushWsConnectionState.Online => ("Online", TacSimBarParts.Shape.Dot, TacSimBarParts.Green, TacSimBarParts.Muted),
                MushWsConnectionState.Connecting => ("Connecting", TacSimBarParts.Shape.Ring, TacSimBarParts.Muted, TacSimBarParts.Plain),
                MushWsConnectionState.Reconnecting => ("Reconnecting", TacSimBarParts.Shape.DashedRing, TacSimBarParts.Bright, TacSimBarParts.Bright),
                MushWsConnectionState.SessionEnded => ("Session ended", TacSimBarParts.Shape.Square, TacSimBarParts.Red, TacSimBarParts.Bright),
                _ => ("Disconnected", TacSimBarParts.Shape.Cross, TacSimBarParts.Red, TacSimBarParts.Bright),
            };
            _mark.sprite = TacSimBarParts.Of(shape);
            _mark.color = mark;
            _state.color = text;
            Write(_state, word);
            Refresh();
        }

        public void ShowUnread(int unread) => ShowBadge(One("Nav_Social"), unread > 0 ? (unread > 99 ? "99+" : unread.ToString()) : string.Empty, TacSimBarParts.Cyan);

        /// <param name="mark">What stands beside the word: `?` for a quest to hand in, `!` for an offer or a next step, or how many are in hand.</param>
        public void ShowQuests(string mark, bool asks)
        {
            var entry = One("Nav_Journal");
            JournalAsks = asks;
            entry.Word.color = asks ? TacSimBarParts.Amber : TacSimBarParts.Bright;
            TacSimBarParts.Fill(entry.Button, asks ? TacSimPalette.OnPanel(TacSimPalette.Amber, 0.14f) : TacSimBarParts.Clear);
            ShowBadge(entry, mark, TacSimBarParts.Amber);
        }

        private void ShowBadge(Entry entry, string says, Color color)
        {
            entry.Badge.color = color;
            Write(entry.BadgeText, says);
            if (entry.Badge.gameObject.activeSelf == says.Length > 0) return;
            entry.Badge.gameObject.SetActive(says.Length > 0);
            _laidOut = false;
            LayOut();
        }

        /// <summary>
        /// The figures of the ship under the bar, also while she is on her way. A gauge that nobody has said is left out. Without a ship
        /// it says so, beside the money.
        /// </summary>
        internal void ShowShip(TacSimTradeAndShipState trade)
        {
            var now = trade == null ? default : (trade.ShipHullId, trade.ShipHullName, trade.HasNoShip,
                trade.KnowsHoldMass ? (trade.HoldMassTonnes, trade.HoldMassLimitTonnes) : ((int, int)?)null,
                trade.KnowsTank ? (trade.TankTonnes, trade.TankLimitTonnes) : ((int, int)?)null,
                trade.KnowsStores ? trade.StoresCrewDays : (int?)null, trade.KnownCreditsMinor, trade.CreditsText, _canvas.scaleFactor);
            if (_shipIsShown && now.Equals(_shownShip)) return;
            _shipIsShown = true;
            _shownShip = now;
            var (hull, name, none, hold, tank, stores, minor, credits, _) = now;
            var figures = new List<(string label, string value, Color color)>();
            if (!string.IsNullOrEmpty(hull))
            {
                figures.Add((string.Empty, name, TacSimBarParts.Bright));
                if (hold is { } load) figures.Add(("Hold", $"{load.Item1}/{load.Item2} t", TacSimBarParts.Bright));
                if (tank is { } fuel) figures.Add(("Tank", $"{fuel.Item1}/{fuel.Item2} t", TacSimBarParts.Bright));
                if (stores is { } days) figures.Add(("Stores", $"{days} d", TacSimBarParts.Bright));
            }
            else if (none) figures.Add((string.Empty, "No charter · no ship", TacSimBarParts.Muted));
            // In whole credits, or as the server says it when it gives no figure to count with.
            if (minor is { } known) figures.Add((string.Empty, TacSimKitWords.Credits(known - known % 100), TacSimBarParts.Green));
            else if (credits != null && credits.Any(char.IsDigit)) figures.Add((string.Empty, credits, TacSimBarParts.Green));

            int at = 0;
            float x = 12f;
            foreach (var (label, value, color) in figures.Where(one => one.value.Length > 0))
            {
                if (x > 12f) x += 14f;
                if (label.Length > 0) x = Figure(at++, label, x, TacSimBarParts.Muted) + 6f;
                x = Figure(at++, value, x, color);
            }
            for (int rest = at; rest < _figures.Count; rest++) _figures[rest].gameObject.SetActive(false);
            HasFigures = at > 0;
            TacSimBarParts.Place(_strip, Vector2.one, Vector2.one,
                new Vector2(-TacSimFrameLayout.SideMargin - x - 12f, -StripTop - StripHeight), new Vector2(-TacSimFrameLayout.SideMargin, -StripTop));
            SyncStrip();
        }

        /// <summary>What the line was drawn from, with the scale of the screen, since the letters are whole pixels.</summary>
        private (string, string, bool, (int, int)?, (int, int)?, int?, long?, string, float) _shownShip;
        private bool _shipIsShown;

        /// <summary>
        /// Where the line with the figures and the bar begin, for what stands to the left of them: from the right edge of the screen, so
        /// it is less than 0. The line has a place also while it is hidden (<see cref="IsStripShown"/>).
        /// </summary>
        internal float StripLeft => _strip.offsetMin.x;
        internal float BarLeft => _bar.offsetMin.x;
        internal bool IsStripShown => _strip.gameObject.activeSelf;

        private bool HasFigures { get; set; }
        public string ShipLine => string.Join(" ", _figures.Where(one => one.gameObject.activeSelf).Select(one => one.text));

        private float Figure(int at, string says, float x, Color color)
        {
            if (at == _figures.Count)
            {
                _figures.Add(TacSimBarParts.Word(_strip, _font, string.Empty, 13, FontStyle.Normal, TextAnchor.MiddleLeft, color));
                TacSimFonts.Wear(_figures[at], TacSimFace.Number);
            }
            var text = _figures[at];
            if (!text.gameObject.activeSelf) text.gameObject.SetActive(true);
            // Of all of them only the name of a ship can be long, and it is the player's own.
            text.text = TacSimKitWords.Cut(says, MostFigure, part =>
            {
                text.text = part;
                return text.preferredWidth;
            });
            text.color = color;
            float width = Mathf.Ceil(text.preferredWidth);
            TacSimBarParts.Place(text.rectTransform, Vector2.zero, new Vector2(0f, 1f), new Vector2(x, 0f), new Vector2(x + width, 0f));
            return x + width;
        }

        // ---- Each frame --------------------------------------------------------------------------------------

        /// <summary>The clean view has no bar. The menu can still drop there, because Esc brings it.</summary>
        public void SetHidden(bool hidden)
        {
            _hidden = hidden;
            _bar.gameObject.SetActive(!hidden);
            SyncStrip();
        }

        private void SyncStrip()
        {
            // Beside a panel the player walks on, and buys: the figures of the ship stay in sight there.
            bool shown = HasFigures && !_hidden && !_hud.HoldsControls && !(_hud.ReplayHud != null && _hud.ReplayHud.IsVisible);
            if (_strip.gameObject.activeSelf != shown) _strip.gameObject.SetActive(shown);
        }

        /// <summary>Follows what no event tells: the screen where the player is, and the open windows.</summary>
        public void Refresh()
        {
            StandAbove();
            foreach (var entry in _entries)
            {
                bool live = IsKeyLive(entry.Key);
                if (entry.Cap.gameObject.activeSelf == live) continue;
                entry.Cap.gameObject.SetActive(live);
                _laidOut = false;
            }
            LayOut();
            SyncStrip();
            Menu?.Refresh();
        }

        /// <summary>The engine takes this only while the canvas is on the screen, and that is after the sign-in.</summary>
        private void StandAbove()
        {
            if (_canvas.overrideSorting && _canvas.sortingOrder == SortingOrder) return;
            _canvas.overrideSorting = true;
            _canvas.sortingOrder = SortingOrder;
        }

        private void Write(Text text, string says)
        {
            if (text.text == says) return;
            text.text = says;
            _laidOut = false;
        }

        private void LayOut()
        {
            // The words are as wide as their letters, and those stand on whole pixels.
            if (_laidOut && _laidOutAt == _canvas.scaleFactor) return;
            (_laidOut, _laidOutAt) = (true, _canvas.scaleFactor);
            float x = 14f;
            Stand(_mark.rectTransform, ref x, 11f, 11f, 7f);
            Stand(_state.rectTransform, ref x, _state.preferredWidth, 0f, 0f);
            x += 8f;
            foreach (var entry in _entries)
            {
                float inside = Pad;
                if (entry.Cap.gameObject.activeSelf) Stand(entry.Cap, ref inside, entry.CapWidth, 22f, 7f);
                Stand(entry.Word.rectTransform, ref inside, entry.Word.preferredWidth, 0f, 0f);
                if (entry.Badge.gameObject.activeSelf)
                {
                    inside += 6f;
                    Stand(entry.Badge.rectTransform, ref inside, Mathf.Max(18f, entry.BadgeText.preferredWidth + 6f), 18f, 0f);
                }
                Stand(entry.Box, ref x, inside + Pad, 36f, 2f);
            }
            float width = x + 3f;
            const float top = TacSimFrameLayout.TopMargin;
            const float side = TacSimFrameLayout.SideMargin;
            TacSimBarParts.Place(_bar, Vector2.one, Vector2.one, new Vector2(-side - width, -top - TacSimFrameLayout.BarHeight), new Vector2(-side, -top));
            if (_place != null) _place.offsetMax = new Vector2(-side - width - TacSimFrameLayout.Gap, -top);
            // The bar hangs at its right end, so at some scales another width moves the words by a part of a pixel, and they have to find theirs again.
            foreach (var text in _bar.GetComponentsInChildren<Text>()) text.SetVerticesDirty();
        }

        /// <summary>Puts a part at x, in the middle of the height or over all of it, and moves x behind it.</summary>
        private static void Stand(RectTransform part, ref float x, float width, float height, float gap)
        {
            width = Mathf.Ceil(width);
            float half = height * 0.5f;
            TacSimBarParts.Place(part, height > 0f ? new Vector2(0f, 0.5f) : Vector2.zero, height > 0f ? new Vector2(0f, 0.5f) : new Vector2(0f, 1f),
                new Vector2(x, -half), new Vector2(x + width, half));
            x += width + gap;
        }
    }
}
