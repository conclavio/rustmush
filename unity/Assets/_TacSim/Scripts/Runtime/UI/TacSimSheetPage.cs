using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// The page `Sheet` of the dossier (board 12-5): the sheet of the player's own character as the schema of the server orders it, or why there is none. What
    /// only staff may write is not shown to anybody here. It does nothing.
    /// </summary>
    internal sealed class TacSimSheetPage : ITacSimDeskPage
    {
        internal const string PageName = "SheetPage", CardName = "SheetCard", AgainId = "sheet:again", NameField = "name";
        internal const string NoneCame = "The game has sent no sheet.", HowToGetOne = "A character gets one with +chargen: name, callsign and three ratings. A storyteller approves it.",
            WriteIt = "Write +chargen", ChargenLine = "+chargen", None = "none";
        private const float HeadHigh = TacSimKitButton.InCard, TitleLine = 26f, UnderHead = TacSimRigsPage.UnderHead, TagGap = 12f, Gap = 10f, MostWide = 620f;

        private readonly TacSimHudController _hud;
        private readonly Font _font;
        private readonly RectTransform _root, _paper, _view, _content;
        /// <summary>Over all that is of the sheet itself, which is paler while the last question for it was refused.</summary>
        private readonly CanvasGroup _fade;
        private readonly ScrollRect _scroll;
        private readonly TacSimPagePen _pen, _head;
        private readonly TacSimKitTag _tag;
        private readonly TacSimKitButton _again;
        private readonly List<TacSimSheetCard> _cards = new List<TacSimSheetCard>();

        internal TacSimSheetPage(TacSimHudController hud, Font font)
        {
            (_hud, _font) = (hud, font);
            _root = TacSimKitChoices.Root(hud.Dossier.Into, PageName);
            _pen = new TacSimPagePen(_root, font);
            _paper = TacSimKitChoices.Root(_root, "SheetPaper");
            _fade = _paper.gameObject.AddComponent<CanvasGroup>();
            _head = new TacSimPagePen(_paper, font);
            _tag = new TacSimKitTag(_paper, font);
            _again = new TacSimKitButton(_root, "Sheet", font, hud.Dossier.Acts, TacSimKitButton.InCard, ownLine: false, listens: false);
            _view = TacSimBarParts.Box(_paper, "SheetView");
            _view.gameObject.AddComponent<Image>().color = TacSimBarParts.Clear;
            _view.gameObject.AddComponent<RectMask2D>();
            _content = TacSimKitChoices.Root(_view, "SheetContent");
            _scroll = TacSimKitScroll.Make(_view, _content);
            TacSimKitWords.Switch(_root, false);
        }

        // ---- As a page --------------------------------------------------------------------------------------------------

        public string Title => "Sheet";
        public string Line => null;
        public string Words => TacSimPlanView.WordsOn(_root);
        public void SetShown(bool on) => TacSimKitWords.Switch(_root, on);
        public void Follow() { }
        public bool Leaves() => false;
        /// <summary>The window asks for the sheet.</summary>
        public void Ask() { }
        public void Reset() => TacSimKitScroll.ScrollTo(_scroll, 0f, 0f, 0f);

        // ---- What it says -----------------------------------------------------------------------------------------------

        /// <summary>How it stands with the staff, in words. One that the client does not know stands as it came, without the number of a job.</summary>
        internal static (string Words, TacSimKitTone Tone) ApprovalOf(LiveSheetDocument sheet)
        {
            string state = Regex.Replace(sheet.ApprovalState ?? string.Empty, @"\s*\(job #\d+\)", string.Empty).Replace('_', ' ').Trim();
            return state switch
            {
                "approved" => ("approved", TacSimKitTone.Good),
                "pending" => ("waits for approval", TacSimKitTone.Plain),
                "unapproved" => ("not handed in yet", TacSimKitTone.Plain),
                _ => (state.Length == 0 ? TacSimFeedWords.Unknown : state, TacSimKitTone.Open),
            };
        }

        /// <summary>What everybody may see whose sheet it is.</summary>
        internal static List<LiveSheetFieldEntry> FieldsOf(LiveSheetSectionModel section) => section.Fields.Where(field => !field.StaffOnly && field.Id != NameField).ToList();

        /// <summary>`Pilot ratings, of 5`, where all of them have as many dots.</summary>
        internal static string LabelOf(LiveSheetSectionModel section)
        {
            var fields = FieldsOf(section);
            int most = fields.Count == 0 ? 0 : fields[0].Most;
            return most > 0 && fields.TrueForAll(field => field.Kind == "dots" && field.Most == most) ? $"{section.Label}, of {most}" : section.Label;
        }

        // ---- Drawing ----------------------------------------------------------------------------------------------------

        public void Draw(Vector2 size)
        {
            TacSimKitChoices.Place(_root, 0f, 0f, size.x, size.y);
            var state = _hud.Dossier.State;
            bool isOld = state.SheetStand == TacSimSheetStand.Refused;
            var sheet = isOld || state.SheetStand == TacSimSheetStand.Told ? state.Sheet : null;
            _pen.Begin();
            float top = 0f;
            if (sheet == null) DrawNone(state, Mathf.Min(MostWide, size.x));
            else
            {
                _again.Show(null);
                if (isOld) top = _pen.Line($"This may be out of date. {state.SheetRefusal}", TacSimKitLine.Tone.Reason, 0f, 0f, size.x) + Gap;
            }
            _pen.End();
            _fade.alpha = isOld ? TacSimKitRows.OldAlpha : 1f;
            TacSimKitChoices.Place(_paper, 0f, top, size.x, size.y - top);
            _head.Begin();
            float y = sheet != null ? DrawHead(sheet, size.x) : 0f;
            if (sheet == null) _tag.Show(null, TacSimKitTone.Plain);
            _head.End();

            var sections = sheet == null ? new List<LiveSheetSectionModel>() : sheet.Sections.Where(section => FieldsOf(section).Count > 0).ToList();
            float wide = Mathf.Floor((size.x - TacSimRigsPage.Gap) / 2f), at = 0f, room = Mathf.Max(0f, size.y - top - y);
            for (int i = 0; i < sections.Count; i += 2)
            {
                float high = CardAt(i).Draw(sections[i], 0f, at, wide);
                if (i + 1 < sections.Count) high = Mathf.Max(high, CardAt(i + 1).Draw(sections[i + 1], size.x - wide, at, wide));
                at += high + Gap;
            }
            for (int i = sections.Count; i < _cards.Count; i++) _cards[i].Hide();
            TacSimPanelColumn.Stand(_view, 0f, y, size.x + TacSimWindowFrame.Side, room);
            TacSimKitScroll.Fit(_scroll, size.x, Mathf.Max(0f, at - Gap), room);
        }

        private TacSimSheetCard CardAt(int i)
        {
            while (i >= _cards.Count) _cards.Add(new TacSimSheetCard(_content, CardName, _font));
            return _cards[i];
        }

        private float DrawHead(LiveSheetDocument sheet, float width)
        {
            string name = sheet.Sections.SelectMany(section => section.Fields).FirstOrDefault(field => field.Id == NameField && !field.StaffOnly)?.Says;
            if (string.IsNullOrEmpty(name)) name = "No name yet";
            var (words, tone) = ApprovalOf(sheet);
            float tag = _tag.Show(words, tone), room = width - tag - TagGap, its = Mathf.Min(room, _head.WidthOf(name, 20, TacSimFace.Title)), high = _head.Text(name, 0f, (HeadHigh - TitleLine) / 2f, its + 1f, 20, TacSimFace.Title, line: TitleLine);
            _tag.Stand(its + TagGap, (HeadHigh - TacSimKitTag.Height) / 2f);
            return Mathf.Max(HeadHigh, high + HeadHigh - TitleLine) + UnderHead;
        }

        private TacSimAct AskAgain() => new TacSimAct { Id = AgainId, Label = "Try again", Reason = _hud.WhyNothingGoes, Local = _hud.WhyNothingGoes == null ? _hud.Dossier.Ask : (Action)null };

        private void DrawNone(TacSimDossierState state, float width)
        {
            TacSimAct again = null;
            float y = (HeadHigh - TacSimPagePen.Body) / 2f;
            switch (state.SheetStand)
            {
                case TacSimSheetStand.Refused:
                    y += _pen.Text(state.SheetRefusal, 0f, y, width, face: TacSimFace.Strong) + Gap;
                    y += _pen.Text(HowToGetOne, 0f, y, width, ink: TacSimPalette.TextSecondary) + Gap;
                    _pen.Link(WriteIt, _pen.WidthOf(WriteIt, face: TacSimFace.Strong), y, () => _hud.PrefillChatInput(ChargenLine));
                    y += TacSimPagePen.Body + Gap;
                    // The line can also be about too many questions, and the client does not read it for that.
                    again = AskAgain();
                    break;
                case TacSimSheetStand.Nothing:
                    y += _pen.Text(NoneCame, 0f, y, width) + Gap;
                    again = AskAgain();
                    break;
                default:
                    _pen.Text("Loading...", 0f, y, width, ink: TacSimPalette.TextMuted);
                    break;
            }
            _again.Show(again, again == null ? 0f : _again.WidthFor(again));
            if (again != null) _again.Root.anchoredPosition = new Vector2(0f, -y);
        }
    }

    /// <summary>A section of the sheet: a line for each field, with dots and the figure for a rating.</summary>
    internal sealed class TacSimSheetCard
    {
        internal const string DotsName = "SheetDots";
        private const float Pad = 16f, LabelHigh = 22f, RatingHigh = 34f, FigureWide = 30f, RowAir = 6f;

        private readonly RectTransform _root;
        private readonly TacSimPagePen _pen;
        private readonly List<TacSimKitDots> _dots = new List<TacSimKitDots>();

        internal TacSimSheetCard(RectTransform into, string name, Font font)
        {
            _root = TacSimLogPanel.Framed(into, name, 5f, TacSimPalette.Raised(0.07f), TacSimPalette.Hairline);
            _root.GetComponent<Image>().raycastTarget = false;
            _pen = new TacSimPagePen(_root, font);
        }

        internal void Hide() => TacSimKitWords.Switch(_root, false);

        /// <returns>Its height.</returns>
        internal float Draw(LiveSheetSectionModel section, float x, float y, float width)
        {
            TacSimKitWords.Switch(_root, true);
            float at = Pad - 2f, room = width - 2f * Pad;
            int used = 0;
            _pen.Begin();
            _pen.Label(TacSimSheetPage.LabelOf(section), Pad, at);
            at += LabelHigh;
            foreach (var field in TacSimSheetPage.FieldsOf(section))
            {
                if (field.Kind != "dots")
                {
                    bool isEmpty = field.Says == null;
                    at += TacSimPaperRow.Draw(_pen, Pad, at, room, field.Label, field.Says ?? TacSimSheetPage.None, null, isEmpty) + RowAir;
                    continue;
                }
                const float top = (RatingHigh - TacSimPagePen.Body) / 2f;
                float right = Pad + room;
                string figure = field.Value?.ToString() ?? TacSimFeedWords.Unknown;
                float its = _pen.Text(figure, 0f, at + top, 0f, face: field.Value != null ? TacSimFace.Number : TacSimFace.Body, ink: field.Value != null ? TacSimPalette.Text : TacSimPalette.TextOff, rightEnd: right, joins: field.Label);
                if (used == _dots.Count) _dots.Add(new TacSimKitDots(_root, DotsName));
                var dots = _dots[used++];
                TacSimKitWords.Switch(dots.Root, true);
                float wide = dots.Show(field.Value, field.Most);
                dots.Root.anchoredPosition = new Vector2(right - FigureWide - wide, -(at + (RatingHigh - TacSimKitDots.Size) / 2f));
                _pen.Text(field.Label, Pad, at + top, room - Mathf.Max(FigureWide + wide, its) - 12f, says: false);
                at += RatingHigh;
                _pen.Hairline(Pad, at - 1f, room);
            }
            _pen.End();
            for (int i = used; i < _dots.Count; i++) TacSimKitWords.Switch(_dots[i].Root, false);
            at += Pad - RowAir;
            TacSimPanelColumn.Stand(_root, x, y, width, at);
            return at;
        }
    }

    /// <summary>A name at the left with its words at the right end, as in the papers of the dossier. Words that are too long for that stand under the name.</summary>
    internal static class TacSimPaperRow
    {
        private const float Gap = 14f, QuietGap = 5f;

        /// <param name="quiet">More words behind them, which count less.</param>
        /// <param name="isNone">There is nothing, and the words say so.</param>
        /// <returns>Its height.</returns>
        internal static float Draw(TacSimPagePen pen, float x, float y, float width, string name, string words, string quiet, bool isNone = false)
        {
            bool isFigure = words.Length > 0 && char.IsDigit(words[0]);
            var face = isFigure ? TacSimFace.Number : TacSimFace.Body;
            var ink = isNone || words == TacSimFeedWords.Unknown ? TacSimPalette.TextOff : TacSimPalette.Text;
            float right = x + width, its = pen.WidthOf(name), behind = quiet == null ? 0f : pen.WidthOf(quiet) + QuietGap;
            pen.Text(name, x, y, width, ink: TacSimPalette.TextMuted, says: false);
            if (its + Gap + pen.WidthOf(words, face: face) + behind > width) return TacSimPagePen.Body + pen.Text(quiet == null ? words : $"{words} {quiet}", x, y + TacSimPagePen.Body, width, face: TacSimFace.Body, ink: ink, joins: name);
            if (quiet != null) pen.Text(quiet, 0f, y, 0f, ink: TacSimPalette.TextMuted, rightEnd: right, says: false);
            pen.Text(words, 0f, y, 0f, face: face, ink: ink, rightEnd: right - behind, joins: name);
            return TacSimPagePen.Body;
        }
    }
}
