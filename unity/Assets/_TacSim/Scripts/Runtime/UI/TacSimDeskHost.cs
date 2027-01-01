using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>A section of a desk with a sidebar. It stands in <see cref="TacSimDeskHost.Into"/>, and makes its parts once.</summary>
    internal interface ITacSimDeskPage
    {
        /// <summary>The name over it, and a quiet line beside that, or null. They are read at each draw, before <see cref="Draw"/>.</summary>
        string Title { get; }
        string Line { get; }
        /// <summary>Draws all of it as it is now, in one go. Only the open page is drawn.</summary>
        /// <param name="size">What is left under the title, the band of the quest and the strip. It is smaller while those stand.</param>
        void Draw(Vector2 size);
        /// <summary>Whether it is on the screen: it is the open section, and its tab is the open one. What only this page reads is asked for while it is.</summary>
        void SetShown(bool on);
        /// <summary>In each frame while it is on the screen, for its feeds and for what counts down.</summary>
        void Follow();
        /// <summary>Closes the list that lies open in it, for Esc too.</summary>
        /// <returns>False when none did.</returns>
        bool Leaves();
        /// <summary>Asks the server again for what only this page reads: the player pressed `Refresh`, or an act has changed it.</summary>
        void Ask();
        /// <summary>Another character plays.</summary>
        void Reset();
        /// <summary>All words on it, a line each, for the tests.</summary>
        string Words { get; }
    }

    /// <summary>What stands between the title and the page: the band of the quest, and the strip under it.</summary>
    internal interface ITacSimDeskBand
    {
        /// <param name="section">The id of the open section.</param>
        /// <returns>Its height, and 0 when it has nothing to say there: then it is gone.</returns>
        float Draw(string section, float width);
        string Words { get; }
    }

    /// <summary>
    /// The frame of a desk with a sidebar: the names of its sections at the left, and at the right the title, the band of the quest, the strip, and the
    /// open page. It knows nothing of what the sections are about. Each page and band puts itself in from a file of its own.
    /// </summary>
    internal sealed class TacSimDeskHost
    {
        /// <summary>Where the parts stand in the body of the tab. The content grows with the window, and the sidebar does not.</summary>
        internal const float RuleAt = 197f, ContentLeft = 216f, TitleHeight = 28f, BandTop = 34f, UnderBand = 10f;
        /// <summary>The names in the scene.</summary>
        internal const string SideName = "DeskSide", TitleName = "DeskTitle", LineName = "DeskLine", BandName = "DeskBand", StripName = "DeskStrip", PageName = "DeskPage", ListsName = "DeskLists";
        private const float BesideTitle = 14f, LeastLine = 160f, LineHeight = 16f, UnderLine = 6f;

        private readonly TacSimHudController _hud;
        private readonly RectTransform _body, _bandBox, _stripBox;
        private readonly TacSimKitDesk _acts;
        private readonly Text _title, _line;
        private readonly Image _rule;
        private readonly Dictionary<string, ITacSimDeskPage> _pages = new Dictionary<string, ITacSimDeskPage>();
        private ITacSimDeskBand _band, _strip;
        private bool _isDrawing, _isSeen;

        /// <param name="body">The body of the tab. The window says how large it is.</param>
        /// <param name="acts">The desk of every act in the tab. A turn to another section drops a press that waits.</param>
        internal TacSimDeskHost(TacSimHudController hud, RectTransform body, Font font, TacSimKitDesk acts)
        {
            (_hud, _body, _acts) = (hud, body, acts);
            Side = new TacSimKitSidebar(body, SideName, font, Pick);
            _rule = TacSimPanelColumn.Hairline(body);
            Text Says(string name, int size, TacSimFace face, Color ink)
            {
                var text = TacSimBarParts.Word(body, font, string.Empty, size, TacSimFonts.IsBold(face) ? FontStyle.Bold : FontStyle.Normal, TextAnchor.UpperLeft, ink);
                text.name = name;
                TacSimFonts.Wear(text, face);
                TacSimKitWords.OpenLines(text);
                return text;
            }
            _title = Says(TitleName, 20, TacSimFace.Title, TacSimPalette.Text);
            _line = Says(LineName, 12, TacSimFace.Body, TacSimPalette.TextMuted);
            _line.horizontalOverflow = HorizontalWrapMode.Wrap;
            Into = TacSimKitChoices.Root(body, PageName);
            _bandBox = TacSimKitChoices.Root(body, BandName);
            _stripBox = TacSimKitChoices.Root(body, StripName);
            // Last, so that a list that opens lies over everything else.
            Lists = TacSimKitChoices.Root(body, ListsName);
        }

        /// <summary>The sidebar as it is now, with what is counted. It is asked at each draw.</summary>
        internal Func<IReadOnlyList<TacSimKitSideGroup>> Sides { get; set; } = Array.Empty<TacSimKitSideGroup>;
        /// <summary>A row of the sidebar that opens another window was pressed.</summary>
        internal Action<string> OnLink { get; set; }
        /// <summary>It turned to another section.</summary>
        internal event Action OnTurned;

        internal TacSimKitSidebar Side { get; }
        /// <summary>What a page, the band and the strip stand in, from their upper left corners. The host tells them their sizes.</summary>
        internal RectTransform Into { get; }
        internal RectTransform BandInto => _bandBox;
        internal RectTransform StripInto => _stripBox;
        /// <summary>Over everything in the tab and as large as its content, for a list that opens from a box of a page.</summary>
        internal RectTransform Lists { get; }
        /// <summary>The size of the page at the last draw.</summary>
        internal Vector2 Size { get; private set; }
        /// <summary>The id of the open section.</summary>
        internal string Section { get; private set; } = string.Empty;
        internal ITacSimDeskPage PageOf(string section) => section != null && _pages.TryGetValue(section, out var page) ? page : null;
        private ITacSimDeskPage Page => PageOf(Section);

        internal void Put(string section, ITacSimDeskPage page)
        {
            _pages[section] = page;
            page.SetShown(_isSeen && section == Section);
        }

        internal void PutBand(ITacSimDeskBand band) => _band = band;
        internal ITacSimDeskBand Band => _band;
        internal ITacSimDeskBand Strip => _strip;
        internal void PutStrip(ITacSimDeskBand strip) => _strip = strip;

        private void Pick(string id)
        {
            if (Sides().SelectMany(group => group.Rows).Any(row => row.Id == id && row.IsLink)) OnLink?.Invoke(id);
            else Show(id);
        }

        /// <summary>Turns to a section without a draw, for a window that is drawn right after.</summary>
        internal void Turn(string section)
        {
            if (section == Section) return;
            Leaves();
            // A first press of this section does not wait behind another one.
            TacSimSecondPress.DropWaiting();
            Page?.SetShown(false);
            Section = section ?? string.Empty;
            Page?.SetShown(_isSeen);
            // A press that turned can have come from a button, and another one can lie under the mouse now.
            _acts.RowsMoved();
            OnTurned?.Invoke();
        }

        internal void Show(string section)
        {
            Turn(section);
            Draw();
        }

        /// <summary>The tab came onto the screen, or left it.</summary>
        internal void SetSeen(bool on)
        {
            if (_isSeen == on) return;
            _isSeen = on;
            Page?.SetShown(on);
        }

        /// <summary>Draws the sidebar and the open page, while the tab is the open one.</summary>
        internal void Draw()
        {
            if (_isDrawing || _hud.Terminal == null || !_hud.Terminal.IsOpen || !_body.gameObject.activeInHierarchy) return;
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
            TacSimPanelColumn.Stand(Side.Root, 0f, 0f, TacSimKitSidebar.Width, Side.Show(Sides(), Section));
            TacSimPanelColumn.Stand(_rule.rectTransform, RuleAt, 0f, 1f, height);
            float wide = Mathf.Max(0f, width - ContentLeft), y = DrawTitle(Page?.Title ?? string.Empty, Page?.Line, wide);
            foreach (var (box, band) in new[] { (_bandBox, _band), (_stripBox, _strip) })
            {
                float high = band?.Draw(Section, wide) ?? 0f;
                TacSimKitWords.Switch(box, high > 0f);
                TacSimPanelColumn.Stand(box, ContentLeft, y, wide, high);
                if (high > 0f) y += high + UnderBand;
            }
            Size = new Vector2(wide, Mathf.Max(0f, height - y));
            TacSimPanelColumn.Stand(Into, ContentLeft, y, Size.x, Size.y);
            TacSimPanelColumn.Stand(Lists, ContentLeft, y, Size.x, Size.y);
            Page?.Draw(Size);
        }

        /// <returns>Where what follows the title begins.</returns>
        private float DrawTitle(string title, string line, float width)
        {
            _title.text = title;
            float its = Mathf.Ceil(_title.preferredWidth), room = width - its - BesideTitle;
            TacSimPanelColumn.Stand(_title.rectTransform, ContentLeft, 0f, Mathf.Min(its, width), TitleHeight);
            bool any = !string.IsNullOrEmpty(line);
            TacSimKitWords.Switch(_line, any);
            if (!any) return BandTop;
            // Beside the title on one line, and else whole under it.
            bool beside = room >= LeastLine && TacSimKitWords.Lines(_line, line, room) == 1;
            if (beside)
            {
                TacSimPanelColumn.Stand(_line.rectTransform, ContentLeft + its + BesideTitle, 8f, room, LineHeight);
                return BandTop;
            }
            float high = LineHeight * TacSimKitWords.Lines(_line, line, width);
            TacSimPanelColumn.Stand(_line.rectTransform, ContentLeft, TitleHeight, width, high);
            return TitleHeight + high + UnderLine;
        }

        /// <summary>In each frame while the tab is on the screen.</summary>
        internal void Follow() => Page?.Follow();

        /// <summary>Asks the server again for what only the open page reads.</summary>
        internal void Ask() => Page?.Ask();

        /// <summary>Closes the list that lies open on the page, for Esc too.</summary>
        /// <returns>False when none did.</returns>
        internal bool Leaves() => Page?.Leaves() ?? false;

        /// <summary>Another character plays.</summary>
        /// <param name="section">Where it begins again.</param>
        internal void Reset(string section)
        {
            // The open page goes first: one that is drawn while the others forget would read the last character's answers again.
            Turn(section);
            foreach (var page in _pages.Values.Distinct()) page.Reset();
        }

        /// <summary>The title, the band, the strip and the open page as they read.</summary>
        internal string Words => string.Join("\n", new[] { Page?.Title, Page?.Line, _band?.Words, _strip?.Words, Page?.Words }.Where(words => !string.IsNullOrEmpty(words)));
    }
}
