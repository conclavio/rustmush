using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using TacSim.Core;
using TacSim.Net;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// The bay desk on the Industry tab (doc 53 unit CL.35). What it says of a hull is in <see cref="TacSimBayDesk"/>, and here
    /// is which hull it shows and what a press does. The twin is the bay desk in `TacsimPortModals.svelte`.
    /// </summary>
    public sealed partial class TacSimEconomyPanels
    {
        private readonly PortFeedPane _bayFeed = new PortFeedPane(TacSimBayDesk.Feed, TacSimBayDesk.Section);
        /// <summary>The whole row of another hull than the first of the list.</summary>
        private readonly PortFeedPane _bayHullFeed = new PortFeedPane(TacSimBayDesk.Feed, TacSimBayDesk.Section);
        private JsonNode _bayHullAsks;
        /// <summary>The hull that the player named, empty for the first of the list.</summary>
        private string _bayHull = string.Empty;
        private readonly List<string> _bayPicks = new List<string>();
        /// <summary>An act that went out, until the bay has been read again. No other goes out meanwhile.</summary>
        private readonly TacSimSentWords _sentBay = new TacSimSentWords((_, _) => new List<string>());
        private readonly Dictionary<string, Button> _bayActBtns = new Dictionary<string, Button>(StringComparer.Ordinal);
        private readonly Dictionary<string, Button> _bayPickBtns = new Dictionary<string, Button>(StringComparer.Ordinal);
        private readonly List<Text> _bayTexts = new List<Text>();

        /// <summary>The lines of the desk as they show.</summary>
        internal string BayDeskTextForTests => string.Join("\n", _bayTexts.Select(text => text.text));
        internal Button BayActForTests(string command) => _bayActBtns.TryGetValue(command, out var button) ? button : null;
        internal Button BayPickForTests(string selector) => _bayPickBtns.TryGetValue(selector, out var button) ? button : null;

        private List<JsonNode> BayRows => TacSimFeedWords.Rows(_bayFeed.View(TacSimBayDesk.Section).Data);

        /// <summary>The number of the hull that the desk is on, empty for the first of the list, or null when no hull here has that name.</summary>
        private string BayHullId
        {
            get
            {
                string named = _bayHull.Trim();
                if (Regex.IsMatch(named, @"^#?\d+$")) return "#" + named.TrimStart('#');
                if (named.Length == 0) return named;
                bool Has(JsonNode row, string key) => string.Equals(TacSimBayDesk.Said(row, key), named, StringComparison.OrdinalIgnoreCase);
                var found = BayRows.Find(row => Has(row, "hull_name") || Has(row, "mark"));
                return found != null ? TacSimBayDesk.Said(found, "hull_id") : null;
            }
        }

        /// <summary>Only the first row of a list is whole, so another hull is asked for by her number.</summary>
        private string BayAsked
        {
            get
            {
                string id = BayHullId;
                return string.IsNullOrEmpty(id) || BayRows.FirstOrDefault()?.Str("hull_id") == id ? null : id;
            }
        }

        private PortSectionView BayView => (BayAsked != null ? _bayHullFeed : _bayFeed).View(TacSimBayDesk.Section);
        /// <summary>The whole row of that hull. A name that is not here has none, not the first of the list.</summary>
        private JsonNode DeskRow => (BayHullId != null ? TacSimFeedWords.Rows(BayView.Data).FirstOrDefault() : null) ?? JsonNode.Null;
        private TacSimBayFacts DeskBay => TacSimBayDesk.FactsOf(DeskRow);

        /// <summary>The ship that the player acts from comes first. Without one the first is a rig.</summary>
        private TacSimBayFacts ShipBay(TacSimTradeAndShipState trade)
        {
            var first = BayRows.FirstOrDefault();
            string ship = trade?.ShipHullId?.Trim().TrimStart('#');
            return first != null && !string.IsNullOrEmpty(ship) && TacSimBayDesk.Said(first, "hull_id").TrimStart('#') == ship ? TacSimBayDesk.FactsOf(first) : null;
        }

        private void FollowBay(bool onScreen, PortFeedStore feeds)
        {
            _bayFeed.Follow(onScreen, feeds);
            string asked = BayAsked;
            if (asked != null && _bayHullAsks?.Str("hull_id") != asked) _bayHullAsks = TacSimBayDesk.OfHull(asked);
            _bayHullFeed.Follow(onScreen && asked != null, feeds, _bayHullAsks);
        }

        public void RefreshBay() => _feedsHere?.Refresh(TacSimBayDesk.Feed, TacSimBayDesk.Section);

        /// <summary>What an act of a desk waits for: the section that shows what became of it, and how to ask for that again.</summary>
        private sealed class ActDesk
        {
            public Func<PortSectionView> View;
            public Action Refresh;
            /// <summary>An act that went out, until the section has been read again. No other goes out meanwhile.</summary>
            public TacSimSentWords Sent;
            /// <summary>Where it is drawn, null for the Industry tab.</summary>
            public DeskSheet On;
        }

        /// <summary>The cards of a tab, with the lines and the buttons that the desks drew there.</summary>
        private sealed class DeskSheet
        {
            public Func<Transform> Root;
            public Action Redraw;
            public List<Text> Texts = new List<Text>();
            public Dictionary<string, Button> Acts = new Dictionary<string, Button>(StringComparer.Ordinal);
        }

        private DeskSheet _industrySheet;
        private DeskSheet IndustrySheet => _industrySheet ??= new DeskSheet
        {
            Root = () => _industryOrderCardsRoot, Redraw = () => RebuildIndustryOrderCards(), Texts = _bayTexts, Acts = _bayActBtns,
        };

        private ActDesk BayActs => new ActDesk { View = () => BayView, Refresh = RefreshBay, Sent = _sentBay };

        /// <summary>Shows the bay desk on this hull, for the cards that point to it.</summary>
        public void ShowBay(string hull = "")
        {
            _bayHull = hull ?? string.Empty;
            if (_bayHullInput != null) _bayHullInput.text = _bayHull;
            _bayPicks.Clear();
            BringUp(IndustryDesk.Bay);
            RefreshBay();
            RebuildIndustryOrderCards();
        }

        private void ForgetBay()
        {
            _bayHull = string.Empty;
            _bayPicks.Clear();
            _sentBay.Forget();
        }

        /// <summary>What the desk and the cards beside it are drawn from.</summary>
        private string BayDrawnFrom()
        {
            var view = BayView;
            string list = _bayFeed.View(TacSimBayDesk.Section).Data?.ToJson();
            return $"{_bayFeed.IsShown}\n{_bayHull}\n{string.Join(",", _bayPicks)}\n{_sentBay.IsOut(view)}\n{view.Notice}\n{view.Data?.ToJson()}\n{list}";
        }

        private void DrawBayDesk()
        {
            if (!_bayFeed.IsShown) return;
            var view = BayView;
            var row = DeskRow;
            var head = BayRow("[SHIP BAY & ORDNANCE]" + (row.IsObject ? $" {TacSimBayDesk.Title(row)}" : string.Empty), new Color(0.10f, 0.22f, 0.34f, 0.96f), 92f, FontStyle.Bold);
            PlaceBayButton(CreateButton(head.transform, "REFRESH", new Color(0.16f, 0.36f, 0.48f), RefreshBay), -86f, -6f);

            var hulls = BayRows;
            string cut = _bayFeed.View(TacSimBayDesk.Section).Data is JsonNode list ? TacSimFeedWords.CutLine(list) : null;
            for (int i = 0; hulls.Count > 1 && i < hulls.Count; i++)
            {
                var hull = hulls[i];
                string id = i == 0 ? string.Empty : TacSimBayDesk.Said(hull, "hull_id");
                var card = BayRow($"{TacSimBayDesk.Title(hull)}: {TacSimBayDesk.Condition(hull)}", new Color(0.08f, 0.17f, 0.27f, 0.94f), 92f);
                var show = CreateButton(card.transform, "SHOW", new Color(0.18f, 0.36f, 0.50f), () => ShowBay(id));
                show.interactable = hull.Str("hull_id") != row.Str("hull_id");
                PlaceBayButton(show, -86f, -6f);
            }
            if (cut != null) BayRow(cut, Color.clear);

            if (BayHullId == null)
            {
                BayRow("No hull here has that name. Write her number, as #77.", Color.clear);
                return;
            }
            if (view.Notice != null) BayRow(view.Notice, Color.clear);
            if (view.Data == null) return;
            if (!row.IsObject)
            {
                BayRow(view.Data["rows"].AsArray() == null ? TacSimFeedWords.UnknownList
                    : BayAsked != null ? "The bay tells you nothing of that hull." : "No ship and no rig of yours is here.", Color.clear);
                return;
            }
            foreach (var group in TacSimBayDesk.Of(row))
            {
                BayRow(group.Title, new Color(0.10f, 0.20f, 0.30f, 0.95f), style: FontStyle.Bold);
                foreach (var line in group.Lines) DrawBayLine(line, BayActs);
                if (group.Title == "Work" && TacSimBayDesk.OrderPicked(row, _bayPicks) is TacSimBayAct picked)
                    DrawBayLine(new TacSimBayLine { Text = $"Picked: {string.Join(", ", _bayPicks)}", Act = picked }, BayActs);
            }
        }

        private void DrawBayLine(TacSimBayLine line, ActDesk of)
        {
            float buttons = (line.Act != null ? 100f : 0f) + (line.Pick != null ? 60f : 0f);
            var row = BayRow(line.Text, new Color(0.06f, 0.14f, 0.22f, 0.92f), buttons, warn: line.Warn, on: of.On);
            if (line.Act != null) DrawBayAct(row, line.Text, line.Act, -94f, -6f, of);
            if (line.Pick == null) return;
            bool picks = _bayPicks.Contains(line.Pick);
            var pick = CreateButton(row.transform, picks ? "PICKED" : "PICK", picks ? new Color(0.14f, 0.50f, 0.38f) : new Color(0.20f, 0.32f, 0.44f), () =>
            {
                if (!_bayPicks.Remove(line.Pick)) _bayPicks.Add(line.Pick);
                RebuildIndustryOrderCards();
            });
            PlaceBayButton(pick, -154f, -98f);
            _bayPickBtns[line.Pick] = pick;
        }

        /// <summary>
        /// The button of an act. One that spends or ends something goes out on the second press, and the first shows what it does
        /// and what it costs. Its row says why it is off.
        /// </summary>
        private void DrawBayAct(GameObject row, string words, TacSimBayAct act, float left, float right, ActDesk of)
        {
            bool waits = of.Sent.IsOut(of.View());
            string rest = act.Label.ToUpperInvariant();
            string text = MushProtocol.EscapeUnityRichText(words);
            if (act.Gate.Reason != null) text += $"\n<color=#FFCC66>{MushProtocol.EscapeUnityRichText(act.Gate.Reason)}</color>";
            var label = row.GetComponentInChildren<Text>();
            Button button = null;
            void Show(bool armed)
            {
                if (button == null) return;
                button.GetComponentInChildren<Text>().text = armed ? "CONFIRM" : waits ? "SENT" : rest;
                TacSimKitLook.Dress(button, armed, !armed && waits, () => _twice.TimeLeft);
                SizeBayRow(row, label, armed ? $"{text}\n<color=#FFDF9E>Confirm: {MushProtocol.EscapeUnityRichText(act.Names)}</color>" : text);
            }
            button = CreateButton(row.transform, rest, act.Twice ? new Color(0.46f, 0.30f, 0.14f) : new Color(0.14f, 0.50f, 0.38f), () =>
            {
                if (!act.Gate.Interactable || of.Sent.IsOut(of.View())) return;
                bool isPageTo = TacSimJobsDesk.IsPageTo(act.Command);
                if (!isPageTo && WaitsForRun()) return;
                if (act.Twice && !_twice.Press(act.Command, act.Names, Show)) return;
                if (isPageTo)
                {
                    FillInputLine?.Invoke(act.Command);
                    return;
                }
                _emitCommand?.Invoke(act.Command);
                of.Refresh();
                of.Sent.Send(act.Command, of.View(), () => { });
                _bayPicks.Clear();
                (of.On ?? IndustrySheet).Redraw();
            });
            button.interactable = act.Gate.Interactable && !waits;
            PlaceBayButton(button, left, right);
            Show(false);
            if (act.Twice) _twice.Redrawn(act.Command, act.Names, Show);
            (of.On ?? IndustrySheet).Acts[act.Command] = button;
        }

        private GameObject BayRow(string words, Color bg, float buttons = 0f, FontStyle style = FontStyle.Normal, bool warn = false, DeskSheet on = null)
        {
            on ??= IndustrySheet;
            var row = CreateCardRow(on.Root(), "BayRow", bg, 24f);
            var label = CreateText(row.transform, string.Empty, 10, style, TextAnchor.MiddleLeft, warn ? new Color(1f, 0.86f, 0.62f) : Color.white);
            label.supportRichText = true;
            SetRect(label.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-10f - buttons, -2f));
            SizeBayRow(row, label, MushProtocol.EscapeUnityRichText(words));
            on.Texts.Add(label);
            return row;
        }

        /// <summary>A row is as high as its lines, at about so many characters each.</summary>
        private static void SizeBayRow(GameObject row, Text label, string text)
        {
            label.text = text;
            int lines = Regex.Replace(text, "<[^>]*>", string.Empty).Split('\n').Sum(line => 1 + line.Length / 110);
            var size = row.GetComponent<LayoutElement>();
            size.minHeight = size.preferredHeight = 10f + 14f * lines;
        }

        private static void PlaceBayButton(Button button, float left, float right) =>
            SetRect(button.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(left, 2f), new Vector2(right, -2f));
    }
}
