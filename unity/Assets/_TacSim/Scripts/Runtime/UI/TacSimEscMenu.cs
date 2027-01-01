using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// The menu under the last word of the panel bar. Esc opens it when there is nothing else to leave: no line, no window, no walk
    /// and no target. It pauses nothing, and the keys of a fight go on behind it. To quit and to change the character take a second
    /// press, and the menu says what becomes of the ship or the unit. Orders that are not filed stand over these two as soon as it opens.
    /// </summary>
    public sealed class TacSimEscMenu
    {
        public const string MenuName = "EscMenu";
        internal const float Width = 300f;
        internal const float Top = TacSimFrameLayout.TopMargin + TacSimFrameLayout.BarHeight + 6f;
        /// <summary>Above all windows, and those of the minds and the studio have a canvas of their own.</summary>
        internal const int SortingOrder = 24;
        internal const string Pauses = "The menu pauses nothing.", OrdersName = "Menu_Orders", ShowId = "menu:orders";
        private const float RowHeight = 36f;
        /// <summary>A row that waits for its second press is a button of the kit, a little narrower than the other rows.</summary>
        private const float ArmedHeight = TacSimKitButton.Normal, ArmedInset = 12f;

        private sealed class Row
        {
            public string Rest;
            public string Asks;
            public KeyCode Key;
            public Button Button;
            public Text Word;
            public RectTransform Cap;
            /// <summary>What a second press does, before the sentence for the place. Null for a row that needs one press.</summary>
            public string Does;
            public bool Changes;
            /// <summary>The filled box of the kit behind the word, with the bar of the time that is left.</summary>
            public TacSimChrome Armed;
            /// <summary>Only the one that closes the game is red.</summary>
            public TacSimKitKind Kind => Changes ? TacSimKitKind.Normal : TacSimKitKind.Destructive;
        }

        private readonly TacSimHudController _hud;
        private readonly TacSimPanelBar _bar;
        private readonly Font _font;
        private readonly RectTransform _root;
        private readonly Canvas _canvas;
        private readonly RectTransform _line;
        private readonly TacSimKitLine _deed;
        private readonly Text _foot;
        private readonly List<Row> _rows = new List<Row>();
        private readonly TacSimSecondPress _twice;
        /// <summary>That orders are not filed, and the button that shows them.</summary>
        private readonly RectTransform _orders;
        private readonly Text _ordersLine;
        private readonly TacSimKitButton _show;
        private Row _asking;
        /// <summary>What the first press was for, and how many orders it has named.</summary>
        private string _askedFor;
        private int _askedOrders;
        /// <summary>The window that was on top when the menu opened.</summary>
        private RectTransform _over;

        internal RectTransform Window => _root;
        public bool IsOpen => _root != null && _root.gameObject.activeSelf;
        /// <summary>The player has pressed twice, and the client waits for the server's goodbye.</summary>
        public bool Leaves { get; private set; }
        /// <summary>What the second press does, while it is asked for.</summary>
        public string Deed => _asking != null ? _says : string.Empty;
        private string _says = string.Empty;
        /// <summary>How much of the time for the second press is left, from 1 down to 0.</summary>
        internal float TimeLeft => _twice.TimeLeft;

        internal TacSimEscMenu(Transform layer, Font font, TacSimHudController hud, TacSimPanelBar bar)
        {
            _hud = hud;
            _bar = bar;
            _font = font;
            _twice = new TacSimSecondPress(() => IsOpen);
            _root = TacSimBarParts.Box(layer, MenuName);
            _canvas = _root.gameObject.AddComponent<Canvas>();
            _canvas.vertexColorAlwaysGammaSpace = true;
            _root.gameObject.AddComponent<GraphicRaycaster>();
            // It lies over the words of the map and the tracker, so nothing may show through.
            var fill = _root.gameObject.AddComponent<Image>();
            fill.color = TacSimPalette.PanelSolid;
            TacSimUiTheme.KeepColor(fill);

            Open("Menu_Options", default, null, "Options", () => _hud.DisplayOptions.SetOpen(true));
            Open("Menu_Minds", KeyCode.F10, "F10", "Minds & Sealing", () => _hud.OpenMinds());
            Open("Menu_Bug", KeyCode.F12, "F12", "Report a bug", () => _hud.AskForBugReport());
            Open("Menu_World", KeyCode.L, "L", "World and scenes", () => _hud.SceneIntelModal.SetOpen(true));
            Open("Menu_GroundChart", KeyCode.G, "G", "Ground chart", () => _hud.GroundChart.SetOpen(true));
            Open("Menu_HideHud", KeyCode.F9, "F9", "Hide HUD", () => _hud.DisplayOptions.ToggleCinematicHudMode());
            _line = TacSimBarParts.Box(_root, "Line");
            _line.gameObject.AddComponent<Image>().color = new Color(0.67f, 0.76f, 0.88f, 0.20f);
            _orders = TacSimBarParts.Box(_root, OrdersName);
            var raised = _orders.gameObject.AddComponent<Image>();
            raised.color = TacSimPalette.Raised(0.07f);
            raised.raycastTarget = false;
            _ordersLine = TacSimBarParts.Word(_orders, font, string.Empty, 13, FontStyle.Normal, TextAnchor.MiddleLeft, TacSimBarParts.Bright);
            _ordersLine.horizontalOverflow = HorizontalWrapMode.Wrap;
            TacSimKitWords.OpenLines(_ordersLine);
            _show = new TacSimKitButton(_orders, "Menu_ShowOrders", font, new TacSimKitDesk(_ => { }, () => null, () => IsOpen), TacSimKitButton.InTable, ownLine: false) { OnRaised = true };
            Leave("Menu_ChangeCharacter", "Change character", "Confirm change", "shows the list of characters.", changes: true);
            Leave("Menu_Quit", "Quit", "Confirm quit", "closes the game.", changes: false);

            _deed = new TacSimKitLine(_root, font);
            _foot = TacSimBarParts.Word(_root, font, Pauses, 12, FontStyle.Normal, TextAnchor.MiddleLeft, TacSimBarParts.Muted);
            LayOut();
            _root.gameObject.SetActive(false);
        }

        private Row Add(string name, KeyCode key, string cap, string says, Action press)
        {
            var row = new Row { Rest = says, Key = key, Button = TacSimBarParts.Flat(_root, name, press) };
            row.Word = TacSimBarParts.Word(row.Button.transform, _font, says, 14, FontStyle.Normal, TextAnchor.MiddleLeft, TacSimBarParts.Bright);
            TacSimBarParts.Place(row.Word.rectTransform, Vector2.zero, Vector2.one, new Vector2(12f, 0f), new Vector2(-12f, 0f));
            if (cap != null)
            {
                row.Cap = TacSimBarParts.Cap(row.Button.transform, _font, cap, out float width);
                TacSimBarParts.Place(row.Cap, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-12f - width, -11f), new Vector2(-12f, 11f));
            }
            _rows.Add(row);
            return row;
        }

        private void Open(string name, KeyCode key, string cap, string says, Action opens) => Add(name, key, cap, says, () =>
        {
            SetOpen(false);
            opens();
        });

        private void Leave(string name, string says, string asks, string does, bool changes)
        {
            Row row = null;
            row = Add(name, default, null, says, () => PressToLeave(row));
            row.Asks = asks;
            row.Does = does;
            row.Changes = changes;
            var box = TacSimBarParts.Box(row.Button.transform, "Armed");
            box.SetAsFirstSibling();
            TacSimBarParts.Place(box, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            var fill = box.gameObject.AddComponent<Image>();
            TacSimUiTheme.ApplySlotChrome(fill, TacSimPalette.PanelSolid);
            fill.raycastTarget = false;
            row.Armed = fill.GetComponent<TacSimChrome>();
            box.gameObject.SetActive(false);
        }

        private string DeedOf(Row row) => TacSimTripActs.Joined($"Press again: {row.Does}", Fate);
        /// <summary>The same without the orders: fewer of them are no other press.</summary>
        private string AskedFor(Row row) => TacSimTripActs.Joined(row.Does, FateOfShip);

        /// <summary>What becomes of the player's unit or ship, and of the orders that are not filed, when they go now.</summary>
        internal string Fate => TacSimTripActs.Joined(FateOfShip, _hud.OrdersNotFiled.Fate);

        /// <summary>What becomes of the player's unit or ship when they go now. Empty where nothing goes on without them.</summary>
        internal string FateOfShip =>
            _hud.Overlays != null && _hud.Overlays.IsArenaLiveCombatActive ? "Your unit goes to its mind; BOARD takes it back." :
            _hud.IsShipOnHerWay ? "A ship under way flies on by herself." : string.Empty;

        private void PressToLeave(Row row)
        {
            if (Leaves) return;
            // More orders than the first press has named: it was for something else.
            if (_asking != null && _hud.OrdersNotFiled.Count > _askedOrders) _twice.Disarm();
            if (!_twice.Press($"menu:{row.Button.name}", AskedFor(row), waits => Arm(waits ? row : null))) return;
            Leaves = true;
            LayOut();
            _hud.AskToLeave(row.Changes);
        }

        private void Arm(Row row)
        {
            _asking = row;
            if (row != null) (_askedFor, _askedOrders) = (AskedFor(row), _hud.OrdersNotFiled.Count);
            LayOut();
        }

        /// <summary>The page with the orders, scrolled to the first that is not filed.</summary>
        private void ShowOrders()
        {
            SetOpen(false);
            _hud.PlanPage?.ShowNew(0);
            _hud.SendCommand("ui:open_plan");
        }

        /// <summary>
        /// Leaves a line outside the windows, such as the search of the log. The field may have read the same Esc before this
        /// and given up the focus, but it is still the selected one.
        /// </summary>
        internal static bool LeavesField()
        {
            var events = EventSystem.current;
            if (events == null || events.currentSelectedGameObject == null || events.currentSelectedGameObject.GetComponent<InputField>() == null) return false;
            events.SetSelectedGameObject(null);
            return true;
        }

        public void SetOpen(bool open)
        {
            if (_root == null || open == IsOpen || open && _hud.IsLoginOverlayVisible) return;
            _twice.Disarm();
            _asking = null;
            Leaves = false;
            _over = _hud.WindowOnTop;
            _root.gameObject.SetActive(open);
            LayOut();
            Refresh();
        }

        /// <summary>Follows the screen where the player is, and the time for the second press.</summary>
        internal void Refresh()
        {
            if (!IsOpen) return;
            // A window that opens now is what the player wants to see.
            var top = _hud.WindowOnTop;
            if (top != null && top != _over) { SetOpen(false); return; }
            StandAbove();
            // The match began, the ship left, or orders were added: the press was for something else. With fewer orders it says so and goes on.
            if (_asking != null && (_askedFor != AskedFor(_asking) || _hud.OrdersNotFiled.Count > _askedOrders)) _twice.Disarm();
            if (_ordersLine.text != OrdersLine) LayOut();
            foreach (var row in _rows)
                if (row.Cap != null && row.Cap.gameObject.activeSelf != _bar.IsKeyLive(row.Key)) row.Cap.gameObject.SetActive(!row.Cap.gameObject.activeSelf);
            if (_asking != null) ShowTimeLeft();
        }

        private string OrdersLine => _hud.OrdersNotFiled.Line;

        /// <summary>That orders are not filed, in a box of its own, and nothing without them.</summary>
        /// <returns>Its height.</returns>
        private float LayOutOrders()
        {
            var orders = _hud.OrdersNotFiled;
            bool any = orders.Count > 0;
            TacSimKitWords.Switch(_orders, any);
            _ordersLine.text = OrdersLine;
            // Only the orders of the ship that the player commands have a page.
            var act = orders.Here > 0 ? new TacSimAct { Id = ShowId, Label = "Show", Local = ShowOrders } : null;
            _show.Show(act, act == null ? 0f : _show.WidthFor(act));
            if (!any) return 0f;
            const float inset = 6f, pad = 12f, air = 9f, line = 17f;
            float wide = Width - 2f * inset, button = act == null ? 0f : _show.Root.sizeDelta.x, words = wide - pad - (act == null ? pad : button + 2f * 8f);
            float high = Mathf.Max(RowHeight, line * TacSimKitWords.Lines(_ordersLine, OrdersLine, words) + 2f * air);
            TacSimPanelColumn.Stand(_ordersLine.rectTransform, pad, 0f, words, high);
            _show.Root.anchoredPosition = new Vector2(wide - button - 8f, -Mathf.Floor((high - TacSimKitButton.InTable) / 2f));
            return high;
        }

        /// <summary>The engine takes this only while the canvas is on the screen.</summary>
        private void StandAbove()
        {
            if (_canvas.overrideSorting && _canvas.sortingOrder == SortingOrder) return;
            _canvas.overrideSorting = true;
            _canvas.sortingOrder = SortingOrder;
        }

        private void ShowTimeLeft()
        {
            var (skin, _, _) = TacSimKitLook.Of(_asking.Kind, TacSimKitState.Armed, false, false);
            _asking.Armed.Wear(skin, barLeft: _twice.TimeLeft, bar: TacSimKitLook.Bar(skin));
        }

        private void LayOut()
        {
            float y = 6f;
            void Stand(RectTransform part, float height, float inset, float gap)
            {
                TacSimBarParts.Place(part, Vector2.up, Vector2.up, new Vector2(inset, -y - height), new Vector2(Width - inset, -y));
                y += height + gap;
            }
            foreach (var row in _rows)
            {
                if (row.Does != null && row.Changes)
                {
                    y += 5f;
                    Stand(_line, 1f, 12f, 6f);
                    float orders = LayOutOrders();
                    if (orders > 0f) Stand(_orders, orders, 6f, 4f);
                }
                bool armed = row == _asking;
                bool leaves = Leaves && row.Does != null;
                if (row.Button.name == "Menu_HideHud") row.Rest = _hud.IsCinematicHudActive ? "Show HUD" : "Hide HUD";
                row.Word.text = armed ? row.Asks : row.Rest;
                row.Word.alignment = armed ? TextAnchor.MiddleCenter : TextAnchor.MiddleLeft;
                TacSimFonts.Dress(row.Word, armed ? FontStyle.Bold : FontStyle.Normal);
                row.Word.color = armed ? TacSimKitLook.Of(row.Kind, TacSimKitState.Armed, false, false).Words : leaves ? TacSimBarParts.Muted : TacSimBarParts.Bright;
                row.Button.interactable = !leaves;
                if (row.Armed != null) row.Armed.gameObject.SetActive(armed);
                if (!armed)
                {
                    Stand((RectTransform)row.Button.transform, RowHeight, 6f, 1f);
                    continue;
                }
                y += 4f;
                Stand((RectTransform)row.Button.transform, ArmedHeight, ArmedInset, 6f);
                _says = DeedOf(row);
                float line = _deed.Show(_says, TacSimKitLine.Tone.Deed, Width - 2f * ArmedInset);
                Stand(_deed.Root, line, ArmedInset, 6f);
            }
            if (_asking == null) _deed.Show(null, TacSimKitLine.Tone.Deed, 0f);
            else ShowTimeLeft();
            _foot.text = Leaves ? "Leaving. The game says goodbye first." : Pauses;
            Stand(_foot.rectTransform, 28f, 18f, 4f);
            TacSimBarParts.Place(_root, Vector2.one, Vector2.one,
                new Vector2(-TacSimFrameLayout.SideMargin - Width, -Top - y), new Vector2(-TacSimFrameLayout.SideMargin, -Top));
        }
    }
}
