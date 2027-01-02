using System.Collections.Generic;
using TacSim.Core;
using TacSim.Net;
using TacSim.Space;
using TacSim.World;
using UnityEngine;

namespace TacSim.UI
{
    /// <summary>
    /// The page `Space fit` of the dossier (board 12-4): one card about the ship that the player commands, with what the helm has in an encounter and else what
    /// the ship bay has. It reads and does nothing. What it says is in <see cref="TacSimSpaceFitRows"/>.
    /// </summary>
    internal sealed class TacSimSpaceFitPage : ITacSimDeskPage
    {
        internal const string PageName = "SpaceFitPage", CardName = "SpaceFitCard", LinkId = "fit:bay", AgainId = "fit:again";
        private const float Pad = 16f, Between = 32f, TitleLine = 26f, FigureWide = 126f, LabelHigh = 17f, FigureLine = 24f, Gap = 12f, SmallGap = 4f, OverBars = 24f, MeterStep = TacSimKitMeter.Height + 10f, NoBars = 30f, UnderBars = 4f;

        private readonly TacSimHudController _hud;
        private readonly Font _font;
        private readonly RectTransform _root, _card, _leftBox, _rightBox;
        private readonly TacSimPagePen _pen;
        private readonly TacSimKitList _left, _right;
        private readonly TacSimKitButton _act;
        private readonly List<TacSimKitMeter> _meters = new List<TacSimKitMeter>();
        private TacSimPagePen _over;
        private SpaceFlightController _heard;
        private TacSimSpaceFitSheet _sheet;
        private bool _isShown, _isNew;

        internal TacSimSpaceFitPage(TacSimHudController hud, Font font)
        {
            (_hud, _font) = (hud, font);
            _root = TacSimKitChoices.Root(hud.Dossier.Into, PageName);
            _card = TacSimLogPanel.Framed(_root, CardName, 5f, TacSimPalette.Raised(0.07f), TacSimPalette.Hairline);
            _card.GetComponent<UnityEngine.UI.Image>().raycastTarget = false;
            _pen = new TacSimPagePen(_card, font);
            (_leftBox, _rightBox) = (TacSimBarParts.Box(_card, "SpaceFitLeft"), TacSimBarParts.Box(_card, "SpaceFitRight"));
            _left = ListIn(_leftBox);
            _right = ListIn(_rightBox);
            _act = new TacSimKitButton(_card, "SpaceFit", font, hud.Dossier.Acts, TacSimKitButton.InCard, ownLine: false, listens: false) { Fills = true, OnRaised = true };
            TacSimKitWords.Switch(_root, false);
        }

        private TacSimKitList ListIn(RectTransform box) => new TacSimKitList(box, _font, _hud.Dossier.Acts, _hud.Dossier.Ask, TacSimSpaceFitRows.Columns, TacSimKitTable.Low) { SaysNotices = false };
        private static readonly PortSectionView Read = new PortSectionView(PortSectionState.Data, JsonNode.Null);

        // ---- As a page --------------------------------------------------------------------------------------------------

        public string Title => "Space fit";
        public string Line => null;
        public string Words => TacSimPlanView.WordsOn(_root);

        public void SetShown(bool on)
        {
            _isShown = on;
            TacSimKitWords.Switch(_root, on);
            Hear();
        }

        /// <summary>The window does not follow the cockpit, so the page does, and no longer than it can be seen.</summary>
        private void Hear()
        {
            var space = _isShown ? _hud.SpaceStage : null;
            if (ReferenceEquals(space, _heard)) return;
            if (!(_heard is null)) _heard.OnSpaceTelemetryChanged -= Changed;
            _heard = space;
            if (!(_heard is null)) _heard.OnSpaceTelemetryChanged += Changed;
            _isNew = true;
        }

        private void Changed() => _isNew = true;

        public void Follow()
        {
            Hear();
            if (!_isNew) return;
            _hud.Dossier.Draw();
        }

        public bool Leaves() => false;
        /// <summary>The window asks for the record of the bay. The cockpit comes by itself.</summary>
        public void Ask() { }

        public void Reset()
        {
            _sheet = null;
            _left.ToTop();
            _right.ToTop();
        }

        // ---- Drawing ----------------------------------------------------------------------------------------------------

        public void Draw(Vector2 size)
        {
            _isNew = false;
            TacSimKitChoices.Place(_root, 0f, 0f, size.x, size.y);
            TacSimPanelColumn.Stand(_card, 0f, 0f, size.x, size.y);
            var state = _hud.Dossier.State;
            var (hulls, ship) = (state.Hulls, state.Commanded);
            bool isLive = TacSimSpaceFitRows.IsLive(_hud.SpaceStage, ship);
            var bay = state.Bay;
            var row = isLive ? null : TacSimSpaceFitRows.RowOf(bay.Data, state.CommandedId);
            bool wasLive = _sheet?.Source == TacSimSpaceFitRows.FromHelm;
            _sheet = isLive ? TacSimSpaceFitRows.Live(_hud.SpaceStage) : row == null ? null : TacSimSpaceFitRows.Recorded(row, state.Passed(bay) * TacSimIcRate.Now, bay.Frame?.Long("now_utc", 0) ?? 0);
            if (_sheet != null && isLive != wasLive)
            {
                _left.ToTop();
                _right.ToTop();
            }

            _pen.Begin();
            float wide = size.x - 2f * Pad, y = Pad;
            TacSimAct act = null;
            if (ship == null)
            {
                // Without a ship there is nothing to ask the bay for.
                string none = hulls.Notice ?? (state.CommandedId.Length > 0 ? TacSimSpaceFitRows.NotTold : hulls.Frame?.Str("no_ship_text", null) is { Length: > 0 } said ? TacSimOwnTime.Said(said, hulls.Frame.Long("now_utc", 0))
                    : TacSimFeedWords.Rows(hulls.Data).Count > 0 ? "You command none of your ships." : TacSimShipRows.NoShip);
                _pen.Text(none, Pad, y, wide);
            }
            else
            {
                string name = TacSimShipRows.NameOf(ship);
                float its = _pen.WidthOf(name, 20, TacSimFace.Title) + Gap;
                _pen.Text(name, Pad, y, wide, 20, TacSimFace.Title, line: TitleLine);
                string behind = TacSimShipRows.Behind(ship, TacSimShipWhere.Of(ship, hulls.Frame, state.Passed(hulls), _hud.SpaceStage));
                y += Mathf.Max(TitleLine, 6f + _pen.Text(behind, Pad + its, y + 6f, wide - its, ink: TacSimPalette.TextSecondary)) + SmallGap;
                if (!isLive && bay.Data != null && bay.Notice != null) y += _pen.Line(bay.Notice, TacSimKitLine.Tone.Reason, Pad, y, wide) + SmallGap;
                if (_sheet == null)
                {
                    bool isOnItsWay = bay.State == PortSectionState.Loading;
                    y += _pen.Text(isOnItsWay ? bay.Notice : TacSimSpaceFitRows.NotTold, Pad, y, wide) + SmallGap;
                    // What the server said against the question, whole.
                    if (!isOnItsWay && bay.Data == null && bay.State != PortSectionState.NotHere && bay.Notice != null) y += _pen.Line(bay.Notice, TacSimKitLine.Tone.Refused, Pad, y, wide) + SmallGap;
                    if (!isOnItsWay) act = new TacSimAct { Id = AgainId, Label = "Refresh", Local = _hud.WhyNothingGoes == null ? _hud.Dossier.Ask : (System.Action)null };
                }
                else
                {
                    y += _pen.Text(_sheet.Source, Pad, y, wide, ink: TacSimPalette.TextMuted) + Gap;
                    if (_sheet.UnderWay != null) y += _pen.Text(_sheet.UnderWay, Pad, y, wide, face: TacSimFace.Strong);
                    if (_sheet.UnderWayMore != null) y += _pen.Text(_sheet.UnderWayMore, Pad, y, wide, ink: TacSimPalette.TextSecondary);
                    if (_sheet.UnderWay != null) y += Gap;
                    y = DrawFigures(y);
                    if (!isLive) act = new TacSimAct { Id = LinkId, Label = "Ship bay", Local = () => _hud.OpenWorks(TacSimWorksSection.ShipBay) };
                }
            }
            _act.Show(act, act == null ? 0f : _act.WidthFor(act));
            float foot = size.y - Pad - (act != null && _sheet != null ? TacSimKitButton.InCard + Gap : 0f);
            if (act != null) _act.Root.anchoredPosition = new Vector2(Pad, -(_sheet == null ? y + SmallGap : size.y - Pad - TacSimKitButton.InCard));
            _pen.End();
            DrawLists(y, wide, Mathf.Max(0f, foot - y));
        }

        /// <returns>Where what stands under them begins.</returns>
        private float DrawFigures(float y)
        {
            if (_sheet.Figures.Count == 0) return y;
            float x = Pad;
            foreach (var (name, words, isFigure) in _sheet.Figures)
            {
                _pen.Label(name, x, y);
                _pen.Text(words, x, y + LabelHigh, FigureWide, 16, isFigure ? TacSimFace.Number : TacSimFace.Strong, line: FigureLine);
                x += FigureWide;
            }
            return y + LabelHigh + FigureLine + Gap;
        }

        private void DrawLists(float y, float wide, float height)
        {
            TacSimKitWords.Switch(_leftBox, _sheet != null);
            TacSimKitWords.Switch(_rightBox, _sheet != null);
            if (_sheet == null) return;
            float half = Mathf.Floor((wide - Between) / 2f);
            _left.Place(Pad, y, half, height);
            _left.Over(_sheet.HasSections ? OverBars + (_sheet.NoSections != null ? NoBars : _sheet.Sections.Count * MeterStep) + UnderBars : 0f, _sheet.HasSections ? PutSections : (System.Action<RectTransform, float>)null);
            _left.Draw(Read, _sheet.Left, string.Empty);
            _right.Place(Pad + half + Between, y, wide - half - Between, height);
            _right.Draw(Read, _sheet.Right, string.Empty);
        }

        private void PutSections(RectTransform box, float width)
        {
            _over ??= new TacSimPagePen(box, _font);
            _over.Begin();
            _over.Label(TacSimBayHull.Sections, 0f, SmallGap);
            _over.Text(_sheet.NoSections, 0f, OverBars, width);
            _over.End();
            // The bar that scrolls lies over the right edge.
            float y = OverBars, inside = width - TacSimKitTable.Side;
            for (int i = 0; i < Mathf.Max(_meters.Count, _sheet.Sections.Count); i++)
            {
                if (i == _meters.Count) _meters.Add(new TacSimKitMeter(box, _font));
                TacSimKitWords.Switch(_meters[i].Root, i < _sheet.Sections.Count);
                if (i >= _sheet.Sections.Count) continue;
                var one = _sheet.Sections[i];
                _meters[i].Show(one.Name, one.Figure, one.Share, null, null, inside, one.Word);
                _meters[i].Root.anchoredPosition = new Vector2(0f, -y);
                y += MeterStep;
            }
        }
    }
}
