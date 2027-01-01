using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Net;
using UnityEngine;

namespace TacSim.UI
{
    /// <summary>The pages of the tab Sailing plan, in the order of their pills.</summary>
    internal enum TacSimSailingPage { Runs, Departure, Plan }

    /// <summary>A page of the tab Sailing plan. It stands in <see cref="TacSimSailingDesk.Into"/>.</summary>
    internal interface ITacSimSailingView
    {
        /// <summary>Draws all of it as it is now, in one go. Only the open page is drawn.</summary>
        /// <param name="size">Of the page under the pills and the band of the quest. It is 54 or more lower while that stands.</param>
        void Draw(Vector2 size);
        /// <summary>Whether it is the open page. A list in it closes, and a first press of its own ends.</summary>
        void SetShown(bool on);
        /// <summary>Another character plays.</summary>
        void Reset();
        /// <summary>Closes the list that lies open in it, for Esc too.</summary>
        /// <returns>False when none did.</returns>
        bool Leaves();
        /// <summary>In each frame while it is open.</summary>
        void Follow();
        /// <summary>All words on it, a line each, for the tests.</summary>
        string Words { get; }
    }

    /// <summary>The page whose list of places another page can open.</summary>
    internal interface ITacSimSailingPlaces
    {
        void OpenPlaces();
    }

    /// <summary>The page with the orders under "To file".</summary>
    internal interface ITacSimSailingOrders
    {
        /// <summary>Orders were added. It scrolls to the first of them, by its place under "To file", at its next draw.</summary>
        void ShowNew(int first);
    }

    /// <summary>What the quest says over all pages.</summary>
    internal interface ITacSimSailingBand
    {
        /// <returns>Its height, and 0 without words: then it is not there.</returns>
        float Draw(TacSimSailingPage page, float width);
        string Words { get; }
    }

    /// <summary>
    /// The tab Sailing plan: the pills of its pages, the button at their right that asks again, the band of the quest, and the open page. Each page
    /// and the band have a file of their own, which puts them in here.
    /// </summary>
    internal sealed class TacSimSailingDesk
    {
        /// <summary>The name in the scene of the pills, each with the name of its page behind it, and of the button that asks again.</summary>
        internal const string ViewsName = "SailingViews", AgainName = "SailingAgain";
        private const float PillTop = 4f, AgainTop = 5f, UnderRow = 46f, UnderBand = 10f;

        private readonly TacSimHudController _hud;
        private readonly TacSimKitDesk _tools;
        private readonly TacSimKitPills _pills;
        private readonly TacSimKitButton _again;
        private readonly Dictionary<TacSimSailingPage, ITacSimSailingView> _views = new Dictionary<TacSimSailingPage, ITacSimSailingView>();
        private ITacSimSailingBand _band;
        private bool _isDrawing;

        internal TacSimSailingDesk(TacSimHudController hud, RectTransform body, Font font)
        {
            _hud = hud;
            _tools = new TacSimKitDesk(_ => { }, () => hud.WhyNothingGoes, () => hud.Terminal.IsSeen);
            _pills = new TacSimKitPills(body, ViewsName, font, id => Show((TacSimSailingPage)Enum.Parse(typeof(TacSimSailingPage), id)));
            _again = new TacSimKitButton(body, AgainName, font, _tools, TacSimKitButton.InTable, ownLine: false);
            BandBox = TacSimKitChoices.Root(body, "SailingBand");
            Into = TacSimKitChoices.Root(body, "SailingPage");
            // First, so that a list of the page lies over the pills, and nothing of them over it.
            Into.SetAsFirstSibling();
        }

        /// <summary>What a page and the band stand in, from their upper left corners. The desk tells them their sizes.</summary>
        internal RectTransform Into { get; }
        internal RectTransform BandBox { get; }
        internal TacSimSailingPage Page { get; private set; }
        internal ITacSimSailingView ViewOf(TacSimSailingPage page) => _views.TryGetValue(page, out var view) ? view : null;
        /// <summary>The size of the page at the last draw.</summary>
        internal Vector2 Size { get; private set; }

        internal void Put(TacSimSailingPage page, ITacSimSailingView view)
        {
            _views[page] = view;
            view.SetShown(page == Page);
        }

        internal void Put(ITacSimSailingBand band) => _band = band;

        /// <summary>Turns to a page without a draw, for a window that is drawn right after.</summary>
        internal void Turn(TacSimSailingPage page)
        {
            if (page == Page) return;
            Leaves();
            // A first press of this page does not wait behind another one.
            TacSimSecondPress.DropWaiting();
            ViewOf(Page)?.SetShown(false);
            Page = page;
            ViewOf(Page)?.SetShown(true);
        }

        internal void Show(TacSimSailingPage page)
        {
            Turn(page);
            Draw();
        }

        /// <summary>Draws the pills and the open page, when the window is open on this tab.</summary>
        internal void Draw()
        {
            if (_isDrawing || _hud.Terminal == null || !_hud.Terminal.IsOpen || _hud.ActiveTradeTab != TradeTerminalTab.Sailing || _hud.Trade == null) return;
            _isDrawing = true;
            try
            {
                DrawAll(_hud.Terminal.BodyWidth, _hud.Terminal.BodyHeight);
            }
            finally
            {
                _isDrawing = false;
            }
        }

        private void DrawAll(float width, float height)
        {
            _pills.Show(new[]
            {
                new TacSimKitChoice(nameof(TacSimSailingPage.Runs), "Runs from here"), new TacSimKitChoice(nameof(TacSimSailingPage.Departure), "Departure"),
                new TacSimKitChoice(nameof(TacSimSailingPage.Plan), "Filed plan", PlanAside),
            }, Page.ToString());
            _pills.LayOut(0f, PillTop);
            var again = Again;
            _again.Show(again, again == null ? 0f : _again.WidthFor(again));
            if (again != null) _again.Root.anchoredPosition = new Vector2(width - _again.Root.sizeDelta.x, -AgainTop);

            float band = _band?.Draw(Page, width) ?? 0f, top = UnderRow + (band > 0f ? band + UnderBand : 0f);
            TacSimKitWords.Switch(BandBox, band > 0f);
            TacSimKitChoices.Place(BandBox, 0f, UnderRow, width, band);
            Size = new Vector2(width, Mathf.Max(0f, height - top));
            TacSimKitChoices.Place(Into, 0f, top, Size.x, Size.y);
            ViewOf(Page)?.Draw(Size);
        }

        /// <summary>What waits on the page with the orders, so that nobody has to look there: `held · 4 to file`.</summary>
        internal string PlanAside
        {
            get
            {
                int count = _hud.PlanDraft.Orders.Count;
                string state = _hud.SailingPlan.State == "held" || _hud.SailingPlan.State == "paused" ? _hud.SailingPlan.State : null, toFile = count > 0 ? $"{count} to file" : null;
                return state != null && toFile != null ? $"{state} · {toFile}" : state ?? toFile;
            }
        }

        /// <summary>The button at the right of the pills: it asks the server anew for what the open page shows.</summary>
        private TacSimAct Again
        {
            get
            {
                string id = Page == TacSimSailingPage.Departure ? "sail:again" : Page == TacSimSailingPage.Runs ? "run:refresh" : "plan:refresh", label = Page == TacSimSailingPage.Departure ? "Check again" : "Refresh";
                // A passage is planned at a berth.
                if (Page == TacSimSailingPage.Departure && _hud.Trade.HasPassage) return null;
                if (_hud.WhyNothingGoes != null)
                {
                    var off = TacSimAct.Off(label, null);
                    off.Id = id;
                    return off;
                }
                return new TacSimAct { Id = id, Label = label, Local = () => _hud.AskAgainFor(Page) };
            }
        }

        /// <summary>In each frame while the tab is open.</summary>
        internal void Follow() => ViewOf(Page)?.Follow();

        /// <summary>Closes the list that lies open on the page, for Esc too.</summary>
        /// <returns>False when none did.</returns>
        internal bool Leaves() => ViewOf(Page)?.Leaves() ?? false;

        /// <summary>Another character plays.</summary>
        internal void Reset()
        {
            foreach (var view in _views.Values) view.Reset();
            _tools.Forget();
            Turn(TacSimSailingPage.Runs);
        }

        /// <summary>The band and the open page as they read.</summary>
        internal string Words => string.Join("\n", new[] { _band?.Words, ViewOf(Page)?.Words }.Where(words => !string.IsNullOrEmpty(words)));
    }

    /// <summary>A page that has nothing yet but its name.</summary>
    internal sealed class TacSimSailingBlank : ITacSimSailingView
    {
        private readonly UnityEngine.UI.Text _text;

        internal TacSimSailingBlank(RectTransform into, Font font, string words)
        {
            _text = TacSimBarParts.Word(into, font, words, 13, FontStyle.Normal, TextAnchor.UpperLeft, TacSimPalette.TextMuted);
            SetShown(false);
        }

        public void Draw(Vector2 size) => TacSimPanelColumn.Stand(_text.rectTransform, 0f, 0f, size.x, 18f);
        public void SetShown(bool on) => TacSimKitWords.Switch(_text, on);
        public void Reset() { }
        public bool Leaves() => false;
        public void Follow() { }
        public string Words => _text.text;
    }
}
