using System.Collections.Generic;
using System.Linq;
using TacSim.Core;
using TacSim.Net;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// The page `Rigs` of the dossier (board 12-5): the machine of a fight while there is one, and the rigs of the player by ship and by place, each with its
    /// charge, its hopper and its lease. What can be done with a rig is at the vehicle bay, and the page has the way there. What it says is in
    /// <see cref="TacSimRigsRows"/> and <see cref="TacSimDossierUnit"/>.
    /// </summary>
    internal sealed class TacSimRigsPage : ITacSimDeskPage
    {
        internal const string PageName = "RigsPage", ViewName = "RigsView", CardName = "RigCard", UnitName = "RigUnitCard", BayId = "rig:bay";
        internal const string AtTheBay = "The acts of a rig are at the vehicle bay, aboard.", ToBay = "Go to vehicle bay", ToSimulator = "Simulator", NoGuns = "It has no guns.";
        internal const float Gap = 20f, UnderHead = 12f;
        private const float HeadHigh = TacSimKitButton.InCard, UnderLine = 10f, Between = 14f, GroupHigh = 26f, UnderGroup = 8f, UnderCard = 10f, LinkGap = 20f, LookEvery = 0.25f;

        private readonly TacSimHudController _hud;
        private readonly Font _font;
        private readonly RectTransform _root, _view, _content;
        private readonly ScrollRect _scroll;
        private readonly CanvasGroup _fade;
        private readonly TacSimPagePen _pen, _on;
        private readonly TacSimKitButton _act;
        private readonly TacSimRigUnitCard _unit;
        private readonly List<TacSimRigCardView> _cards = new List<TacSimRigCardView>();
        private string _unitReads;
        private float _lookAt;

        internal TacSimRigsPage(TacSimHudController hud, Font font)
        {
            (_hud, _font) = (hud, font);
            _root = TacSimKitChoices.Root(hud.Dossier.Into, PageName);
            _pen = new TacSimPagePen(_root, font);
            _act = new TacSimKitButton(_root, "Rigs", font, hud.Dossier.Acts, TacSimKitButton.InCard, ownLine: false, listens: false);
            _view = TacSimBarParts.Box(_root, ViewName);
            _view.gameObject.AddComponent<Image>().color = TacSimBarParts.Clear;
            _view.gameObject.AddComponent<RectMask2D>();
            _content = TacSimKitChoices.Root(_view, "RigsContent");
            _scroll = TacSimKitScroll.Make(_view, _content);
            _unit = new TacSimRigUnitCard(_content, font);
            var old = TacSimKitChoices.Root(_content, "RigCards");
            _fade = old.gameObject.AddComponent<CanvasGroup>();
            Cards = old;
            _on = new TacSimPagePen(old, font);
            TacSimKitWords.Switch(_root, false);
        }

        private RectTransform Cards { get; }
        private PortSectionView Rigs => _hud.Dossier.State.Rigs;

        /// <summary>What scrolls, for the tests.</summary>
        internal RectTransform View => _view;

        // ---- As a page --------------------------------------------------------------------------------------------------

        public string Title => "Rigs";
        public string Line => null;
        public string Words => TacSimPlanView.WordsOn(_root);

        public void SetShown(bool on) => TacSimKitWords.Switch(_root, on);

        /// <summary>The window does not follow a fight, so the page does.</summary>
        public void Follow()
        {
            if (Time.unscaledTime < _lookAt) return;
            _lookAt = Time.unscaledTime + LookEvery;
            if (TacSimDossierUnit.Of(_hud)?.Reads != _unitReads) _hud.Dossier.Draw();
        }

        public bool Leaves() => false;
        /// <summary>The window asks for the rigs.</summary>
        public void Ask() { }

        public void Reset()
        {
            _unitReads = null;
            TacSimKitScroll.ScrollTo(_scroll, 0f, 0f, 0f);
        }

        // ---- Drawing ----------------------------------------------------------------------------------------------------

        public void Draw(Vector2 size)
        {
            TacSimKitChoices.Place(_root, 0f, 0f, size.x, size.y);
            var view = Rigs;
            var groups = view.Data == null ? new List<TacSimRigGroup>() : TacSimRigsRows.GroupsOf(view.Data, view.Frame, _hud.Dossier.State.Passed(view), _hud.RigTermEnded);
            bool isSplit = groups.Count > 1;

            _pen.Begin();
            float y = DrawHead(size.x, view, isSplit ? null : groups.FirstOrDefault()) + UnderHead;
            if (view.Notice is { } notice) y += _pen.Line(notice, TacSimKitLine.Tone.Reason, 0f, y, size.x) + UnderLine;
            if (view.Data != null)
                foreach (string line in TacSimRigsRows.LinesOf(view.Data, view.Frame)) y += _pen.Text(line, 0f, y, size.x) + UnderLine;
            _pen.End();

            // The bar that scrolls lies in the air beside the cards.
            float room = Mathf.Max(0f, size.y - y), at = 0f;
            var unit = TacSimDossierUnit.Of(_hud);
            _unitReads = unit?.Reads;
            at += _unit.Draw(unit, at, size.x, Gap);
            _fade.alpha = view.Trouble != null && view.Data != null ? TacSimKitRows.OldAlpha : 1f;
            at = DrawGroups(groups, isSplit, at, size.x);
            TacSimPanelColumn.Stand(_view, 0f, y, size.x + TacSimWindowFrame.Side, room);
            TacSimKitChoices.Place(Cards, 0f, 0f, size.x, at);
            TacSimKitScroll.Fit(_scroll, size.x, at, room);
        }

        /// <returns>Its height, which never changes: what stands at the right end takes the place of something as high.</returns>
        private float DrawHead(float width, PortSectionView view, TacSimRigGroup only)
        {
            const float title = 26f, top = (HeadHigh - title) / 2f, small = (HeadHigh - TacSimPagePen.Body) / 2f + 1f;
            float its = _pen.WidthOf(Title, 20, TacSimFace.Title);
            _pen.Text(Title, 0f, top, width, 20, TacSimFace.Title, line: title);
            float right = width - _pen.Link(ToSimulator, width, small, () => _hud.Overlays.ShowArenaLobbyModal(true)) - LinkGap;
            var act = WayToBay(view);
            _act.Show(act, act == null ? 0f : _act.WidthFor(act));
            if (act != null)
            {
                right -= _act.Root.sizeDelta.x;
                _act.Root.anchoredPosition = new Vector2(right, 0f);
            }
            else if (view.Data != null) right -= _pen.Text(AtTheBay, 0f, small, 0f, ink: TacSimPalette.TextMuted, rightEnd: right);
            if (only?.Places != null)
            {
                string long_ = $"{only.Places} on the {only.Ship}";
                float room = right - its - 2f * Between;
                _pen.Text(_pen.WidthOf(long_) <= room ? long_ : only.Places, its + Between, small, room, ink: TacSimPalette.TextMuted);
            }
            return HeadHigh;
        }

        /// <summary>The way to the vehicle bay, or null where nothing leads there. The window goes first: the character walks.</summary>
        private TacSimAct WayToBay(PortSectionView view)
        {
            var space = _hud.SpaceStage;
            bool isHeld = space != null && (space.IsInActiveSpaceBubble() || space.IsDockingActive) || TacSimDossierUnit.Of(_hud) != null;
            string line = view.Data == null ? null : TacSimRigsRows.WayToBay(view.Data, _hud.RoomHere, isHeld);
            if (line == null) return null;
            var act = new TacSimAct { Id = BayId, Label = ToBay, Reason = _hud.WhyNothingGoes };
            if (act.Reason == null)
                act.Local = () =>
                {
                    _hud.Dossier.SetOpen(false);
                    _hud.SendCommand(line);
                };
            return act;
        }

        private float DrawGroups(List<TacSimRigGroup> groups, bool isSplit, float y, float width)
        {
            float wide = Mathf.Floor((width - Gap) / 2f);
            int used = 0;
            _on.Begin();
            foreach (var group in groups)
            {
                if (isSplit)
                {
                    float its = _on.WidthOf(group.Ship, 16, TacSimFace.Strong);
                    _on.Text(group.Ship, 0f, y, width, 16, TacSimFace.Strong, line: 22f);
                    _on.Text(group.Places, its + Between, y + 3f, width - its - Between, ink: TacSimPalette.TextMuted);
                    y += GroupHigh + UnderGroup;
                }
                for (int i = 0; i < group.Cards.Count; i += 2)
                {
                    float high = Put(group.Cards[i], 0f, y);
                    if (i + 1 < group.Cards.Count) high = Mathf.Max(high, Put(group.Cards[i + 1], width - wide, y));
                    y += high + UnderCard;
                }
                y += UnderCard;
            }
            _on.End();
            for (int i = used; i < _cards.Count; i++) _cards[i].Hide();
            return Mathf.Max(0f, y - 2f * UnderCard);

            float Put(TacSimRigEntry card, float x, float top)
            {
                if (used == _cards.Count) _cards.Add(new TacSimRigCardView(Cards, CardName, _font));
                return _cards[used++].Draw(card, x, top, wide);
            }
        }
    }

    /// <summary>A rig of the player as a raised card, or another place of the bay as one low line in a frame.</summary>
    internal sealed class TacSimRigCardView
    {
        internal const float Low = 48f;
        private const float Pad = 16f, LabelHigh = 17f, NameHigh = 25f, Beside = 10f, OverGauges = 10f, GaugeGap = 18f, UnderGauges = 12f, RowAir = 6f, OverNote = 4f, SignAir = 8f;

        private readonly Font _font;
        private readonly TacSimChrome _chrome;
        private readonly TacSimPagePen _pen;
        private readonly RectTransform _sign;
        private readonly List<TacSimKitMeter> _meters = new List<TacSimKitMeter>();

        internal TacSimRigCardView(RectTransform into, string name, Font font)
        {
            _font = font;
            Root = TacSimLogPanel.Framed(into, name, 5f, TacSimPalette.Raised(0.07f), TacSimPalette.Hairline);
            Root.GetComponent<Image>().raycastTarget = false;
            _chrome = Root.GetComponent<TacSimChrome>();
            _pen = new TacSimPagePen(Root, font);
            _sign = TacSimKitAlert.Put(Root, font);
            TacSimKitWords.Switch(Root, false);
        }

        internal RectTransform Root { get; }
        internal void Hide() => TacSimKitWords.Switch(Root, false);

        /// <returns>Its height.</returns>
        internal float Draw(TacSimRigEntry card, float x, float y, float width)
        {
            TacSimKitWords.Switch(Root, true);
            _pen.Begin();
            float high = card.IsOwn ? DrawRig(card, width) : DrawPlace(card, width);
            _pen.End();
            TacSimKitWords.Switch(_sign, card.Warns);
            for (int i = card.Gauges.Count; i < _meters.Count; i++) TacSimKitWords.Switch(_meters[i].Root, false);
            // Nothing lies in an empty place, and its line has gaps.
            _chrome.Wear(card.IsEmpty ? new TacSimSkin(TacSimBarParts.Clear, TacSimPalette.ControlBorder) : new TacSimSkin(card.IsOwn ? TacSimPalette.Raised(0.07f) : TacSimBarParts.Clear, TacSimPalette.Hairline), dashed: card.IsEmpty);
            TacSimPanelColumn.Stand(Root, x, y, width, high);
            return high;
        }

        private float DrawPlace(TacSimRigEntry card, float width)
        {
            const float top = (Low - TacSimPagePen.Body) / 2f;
            float x = Pad;
            foreach (var (words, face, ink) in new[] { (card.Place, TacSimFace.Body, TacSimPalette.TextSecondary), (card.Mark, TacSimFace.Strong, TacSimPalette.Text), (card.Beside, TacSimFace.Body, TacSimPalette.TextMuted) })
            {
                if (string.IsNullOrEmpty(words)) continue;
                _pen.Text(words, x, top, width - Pad - x, face: face, ink: ink);
                x += _pen.WidthOf(words, face: face) + 14f;
            }
            return Low;
        }

        private float DrawRig(TacSimRigEntry card, float width)
        {
            float y = Pad - 2f, room = width - 2f * Pad;
            if (card.Place != null)
            {
                _pen.Label(card.Place, Pad, y);
                y += LabelHigh;
            }
            float its = _pen.WidthOf(card.Mark, 20, TacSimFace.Title) + Beside;
            _pen.Text(card.Mark, Pad, y, room, 20, TacSimFace.Title, line: NameHigh);
            if (!string.IsNullOrEmpty(card.Beside))
            {
                bool fits = its + _pen.WidthOf(card.Beside) <= room;
                if (!fits) y += NameHigh;
                float words = _pen.Text(card.Beside, fits ? Pad + its : Pad, fits ? y + 5f : y, fits ? room - its : room, ink: TacSimPalette.TextSecondary);
                y += fits ? NameHigh : words;
            }
            else y += NameHigh;
            if (card.Gauges.Count > 0)
            {
                y += OverGauges;
                float wide = Mathf.Floor((room - GaugeGap) / 2f);
                for (int i = 0; i < card.Gauges.Count; i++)
                {
                    if (i == _meters.Count) _meters.Add(new TacSimKitMeter(Root, _font));
                    var gauge = card.Gauges[i];
                    TacSimKitWords.Switch(_meters[i].Root, true);
                    _meters[i].Show(gauge.Name, gauge.Figure, gauge.Share, null, null, wide);
                    _meters[i].Root.anchoredPosition = new Vector2(Pad + i * (wide + GaugeGap), -y);
                }
                y += TacSimKitMeter.Height + UnderGauges;
            }
            else y += OverGauges;
            foreach (var (name, words, quiet) in card.Rows) y += TacSimPaperRow.Draw(_pen, Pad, y, room, name, words, quiet) + RowAir;
            if (card.Note != null)
            {
                y += OverNote;
                float from = card.Warns ? TacSimKitAlert.Size + SignAir : 0f;
                if (card.Warns) TacSimPanelColumn.Stand(_sign, Pad, y + 1f, TacSimKitAlert.Size, TacSimKitAlert.Size);
                y += _pen.Text(card.Note, Pad + from, y, room - from, face: TacSimFace.Strong, ink: TacSimPalette.Red) + RowAir;
            }
            return y + Pad - RowAir;
        }
    }

    /// <summary>The machine of a fight, over the rigs: its guns at the left, and its heat at the right.</summary>
    internal sealed class TacSimRigUnitCard
    {
        private const float Pad = 16f, LabelHigh = 17f, NameHigh = 25f, UnderName = 10f, RowAir = 6f, Inside = 48f;

        private readonly RectTransform _root;
        private readonly TacSimPagePen _pen;
        private readonly TacSimKitMeter _heat;

        internal TacSimRigUnitCard(RectTransform into, Font font)
        {
            _root = TacSimLogPanel.Framed(into, TacSimRigsPage.UnitName, 5f, TacSimPalette.Raised(0.07f), TacSimPalette.Hairline);
            _root.GetComponent<Image>().raycastTarget = false;
            _pen = new TacSimPagePen(_root, font);
            _heat = new TacSimKitMeter(_root, font);
            TacSimKitWords.Switch(_root, false);
        }

        /// <returns>Where what stands under it begins, from its top on. 0 without a fight.</returns>
        internal float Draw(TacSimDossierUnit unit, float y, float width, float under)
        {
            TacSimKitWords.Switch(_root, unit != null);
            if (unit == null) return 0f;
            float half = Mathf.Floor((width - 2f * Pad - Inside) / 2f), at = Pad - 2f;
            _pen.Begin();
            _pen.Label("In the fight", Pad, at);
            at += LabelHigh;
            _pen.Text(unit.Name, Pad, at, width - 2f * Pad, 20, TacSimFace.Title, line: NameHigh);
            at += NameHigh + UnderName;
            float guns = at;
            if (unit.Guns.Count == 0) guns += _pen.Text(TacSimRigsPage.NoGuns, Pad, guns, half) + RowAir;
            foreach (var (name, load) in unit.Guns) guns += TacSimPaperRow.Draw(_pen, Pad, guns, half, name, load, null) + RowAir;
            TacSimKitWords.Switch(_heat.Root, unit.Heat != null);
            if (unit.Heat is { } heat)
            {
                _heat.Show("Heat", $"{TacSimTradeWords.Count(heat.Now)} of {TacSimTradeWords.Count(heat.Most)}", heat.Most > 0 ? heat.Now / (float)heat.Most : (float?)null, null, null, half);
                _heat.Root.anchoredPosition = new Vector2(Pad + half + Inside, -at);
            }
            _pen.End();
            float high = Mathf.Max(guns - RowAir, unit.Heat != null ? at + TacSimKitMeter.Height : 0f) + Pad;
            TacSimPanelColumn.Stand(_root, 0f, y, width, high);
            return high + under;
        }
    }
}
