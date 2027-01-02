using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// The picked rig under the header: what it does, its charge, its hopper, the posture that it keeps while nobody is at its controls, and the room of
    /// the hold. It always has the same size, so the line of trouble moves nothing. What nobody has told reads `unknown`, over a track with gaps.
    /// </summary>
    internal sealed class TacSimRigCard : ITacSimGroundPart
    {
        internal const string PostureName = "RigPosture", GapsName = "RigNoFigure";
        internal const string LowLine = "Charge is low.";
        private const float Pad = 14f, Between = 12f, GaugeTop = 35f, FaultTop = 85f, Sign = TacSimKitAlert.Size, PillTop = GaugeTop + 15f, PillHeight = 26f, Chevron = 12f;
        /// <summary>The columns: charge, hopper, posture, room of the hold.</summary>
        private static readonly float[] Wide = { 62f, 92f, 96f, 106f };

        private readonly TacSimGround _ground;
        private readonly RectTransform _root, _sign;
        private readonly CanvasGroup _figures;
        private readonly Text _label, _does, _fault, _postureLabel;
        private readonly TacSimKitGauge _charge, _hopper, _room;
        private readonly TacSimChartLines[] _gaps;
        private readonly TacSimLogButton _pill;
        private readonly Image _chevron;
        private readonly TacSimKitMenu _menu;
        private readonly Dictionary<int, string> _asked = new Dictionary<int, string>();

        internal TacSimRigCard(TacSimGround ground, RectTransform into, Font font)
        {
            _ground = ground;
            _root = TacSimKitChoices.Root(into, "RigCardPanel");
            TacSimUiTheme.ApplyPanelChrome(_root.gameObject.AddComponent<Image>(), TacSimBarParts.Panel);
            var figures = TacSimKitChoices.Root(_root, "RigFigures");
            TacSimKitWords.Stand(figures, 0f, 0f, TacSimFrameLayout.ColumnWidth, TacSimGround.CardHeight);
            _figures = figures.gameObject.AddComponent<CanvasGroup>();
            Text Word(Transform on, int size, Color ink, TacSimFace face, TextAnchor align = TextAnchor.MiddleLeft)
            {
                var text = TacSimBarParts.Word(on, font, string.Empty, size, TacSimFonts.IsBold(face) ? FontStyle.Bold : FontStyle.Normal, align, ink);
                TacSimFonts.Wear(text, face);
                return text;
            }
            _label = Word(_root, 11, TacSimPalette.TextMuted, TacSimFace.Label);
            _does = Word(_root, 13, TacSimPalette.Text, TacSimFace.Strong);
            (_charge, _hopper, _room) = (new TacSimKitGauge(figures, font), new TacSimKitGauge(figures, font), new TacSimKitGauge(figures, font));
            _gaps = new[] { TacSimChartLines.Make(figures, GapsName), TacSimChartLines.Make(figures, GapsName) };
            _sign = TacSimKitAlert.Put(_root, font);
            TacSimKitWords.Stand(_sign, Pad, FaultTop + 1f, Sign, Sign);
            _fault = Word(_root, 13, TacSimPalette.Text, TacSimFace.Body);

            _postureLabel = Word(_root, 11, TacSimPalette.TextMuted, TacSimFace.Label, TextAnchor.UpperLeft);
            _postureLabel.text = "POSTURE";
            TacSimKitWords.Stand(_postureLabel.rectTransform, LeftOf(2), GaugeTop, Wide[2], 14f);
            _pill = new TacSimLogButton(_root, PostureName, font, string.Empty, 13, FontStyle.Normal, TacSimLogButton.Look.Pill, PillHeight / 2f, TextAnchor.MiddleLeft);
            _pill.Button.onClick.AddListener(Toggle);
            _chevron = TacSimPanelShapes.Put(_pill.Root, TacSimPanelShape.ChevronDown, Chevron, TacSimPalette.TextSecondary);
            _menu = new TacSimKitMenu(_root, "RigPostures", font, Pick);
            _menu.OnLeft += () => _pill.IsOn = false;
        }

        private static float LeftOf(int column) => Pad + Wide.Take(column).Sum() + column * Between;

        public string Words { get; private set; } = string.Empty;

        public void Draw(Rect at)
        {
            TacSimKitWords.Stand(_root, at.x, at.y, at.width, at.height);
            var rig = _ground.RigNow(_ground.Slot);
            var says = new List<string>();
            _label.text = $"RIG {_ground.Slot}";
            float beside = Pad + Mathf.Ceil(_label.preferredWidth) + 8f, room = at.width - beside - Pad;
            TacSimKitWords.Stand(_label.rectTransform, Pad, 9f, beside - Pad, 18f);
            string does = TacSimRigPlace.Words(rig, _ground.State.Here);
            Write(_does, does, beside, 9f, room);
            says.Add($"Rig {_ground.Slot} {does}");

            var row = rig.Row;
            // The newest answer had no map, or another rig is picked and its map is still to come.
            _figures.alpha = _ground.Refused != null || row == null && _ground.IsOfAnotherPick ? TacSimKitRows.OldAlpha : 1f;
            bool isLow = row?.ChargePct <= TacSimGroundWords.LowCharge;
            Figure(_charge, 0, "Charge", row?.ChargePct is { } pct ? $"{pct}%" : null, row?.ChargePct / 100f, isLow ? TacSimKitTone.Bad : TacSimKitTone.Plain, _gaps[0]);
            string load = TacSimGroundWords.Hopper(row);
            bool isTold = row?.HopperKg != null && row.CapacityKg != null;
            Figure(_hopper, 1, "Hopper", isTold ? load : null, isTold ? row.HopperKg / (float)Math.Max(1L, row.CapacityKg.Value) : (float?)null, TacSimKitTone.Plain, _gaps[1]);
            says.Add(DrawPosture());
            Figure(_room, 3, "Room in the hold", _ground.Site?.RoomT is { } tonnes ? $"{tonnes} t" : null, null, TacSimKitTone.Plain, null);

            string fault = string.Join(" ", new[] { isLow ? LowLine : null, rig.IsStuck ? $"{TacSimGroundWords.Capital(rig.State)}: it cannot come in by itself." : null }.Where(line => line != null));
            TacSimKitWords.Switch(_sign, fault.Length > 0);
            const float from = Pad + Sign + 7f;
            Write(_fault, fault, from, FaultTop, at.width - from - Pad);
            if (fault.Length > 0) says.Add($"! {fault}");
            Words = string.Join("\n", says);

            void Figure(TacSimKitGauge gauge, int column, string name, string value, float? share, TacSimKitTone tone, TacSimChartLines gaps)
            {
                gauge.Show(name, value ?? TacSimGroundWords.Unknown, share, tone, value == null, Wide[column]);
                TacSimKitWords.Stand(gauge.Root, LeftOf(column), GaugeTop, Wide[column], TacSimKitGauge.Height);
                says.Add(gauge.Says);
                if (gaps == null) return;
                TacSimKitWords.Switch(gaps, value == null);
                TacSimKitWords.Stand((RectTransform)gaps.transform, LeftOf(column), GaugeTop + TacSimKitGauge.Height - 4f, Wide[column], 4f);
                if (value == null) gaps.Show(new[] { new TacSimChartLines.Line(new[] { new Vector2(0f, 2f), new Vector2(Wide[column], 2f) }, TacSimPalette.ControlBorder, 1.5f, 4f, 4f) });
            }
        }

        private static void Write(Text text, string words, float x, float y, float room)
        {
            TacSimKitWords.Switch(text, words.Length > 0);
            text.text = TacSimKitWords.Cut(words, room, part =>
            {
                text.text = part;
                return Mathf.Ceil(text.preferredWidth);
            });
            TacSimKitWords.Stand(text.rectTransform, x, y, room, 18f);
        }

        // ---- The posture -------------------------------------------------------------------------------------

        internal const string PosturesHead = "In an open field, with nobody at the controls";
        /// <summary>By `help field`, "Postures": a rig that has nothing to fire cannot guard, and stays as on hold.</summary>
        private static readonly (string Id, string Does)[] Postures = { ("return", "it goes home"), ("guard", "it stays and defends; unarmed, it only stays"), ("hold", "it stays") };

        private TacSimKitChoice[] Choices => Postures.Select(one => new TacSimKitChoice(one.Id, one.Id, one.Does)).ToArray();
        private bool IsSent => _ground.Acts.IsOut(TacSimGround.PostureId);

        private string DrawPosture()
        {
            string posture = _ground.PostureOf(_ground.Slot);
            // The rigs were read again and have the new one, so nothing is on its way any more.
            if (_asked.TryGetValue(_ground.Slot, out string asked) && (asked == posture || !IsSent))
            {
                _asked.Remove(_ground.Slot);
                _ground.Acts.WasRead(TacSimGround.PostureId);
            }
            bool isOn = _ground.Acts.WhyNot == null && !IsSent;
            string says = IsSent ? "Sent" : posture ?? TacSimGroundWords.Unknown;
            if (_pill.Word.text != says) _pill.Say(says);
            _pill.Off = !isOn;
            _chevron.color = isOn ? TacSimPalette.TextSecondary : TacSimPalette.TextOff;
            if (!isOn) _menu.Leave();
            const float pad = 11f;
            TacSimKitWords.Stand(_pill.Root, LeftOf(2), PillTop, Wide[2], PillHeight);
            TacSimBarParts.Place(_pill.Word.rectTransform, Vector2.zero, Vector2.one, new Vector2(pad, 0f), Vector2.zero);
            TacSimKitWords.Stand(_chevron.rectTransform, Wide[2] - pad - Chevron, (PillHeight - Chevron) / 2f, Chevron, Chevron);
            return $"Posture {says}";
        }

        private void Toggle()
        {
            if (_menu.Leave()) return;
            _pill.IsOn = true;
            // It lies over the map, and may be wider than the card.
            _menu.Open(new Vector2(LeftOf(2), PillTop + PillHeight + 4f), new Rect(0f, 0f, 2f * TacSimFrameLayout.ColumnWidth, 400f), PosturesHead, Choices, _ground.PostureOf(_ground.Slot));
        }

        private void Pick(string posture)
        {
            // The one that it has already needs no order, and while one is on its way the next one waits.
            if (posture == _ground.PostureOf(_ground.Slot) || IsSent) return;
            _asked[_ground.Slot] = posture;
            _ground.Acts.Press(_ground.Posture(posture));
            _ground.Touch();
        }

        /// <summary>The list as it stands open, for the tests.</summary>
        internal string Shown => _menu.Shown;
        internal void PressPosture() => _pill.Button.onClick.Invoke();
        internal void PickForTests(string posture) => Pick(posture);

        public void SetShown(bool on)
        {
            TacSimKitWords.Switch(_root, on);
            if (!on) _menu.Leave();
        }

        public void Follow() { }
        public bool Leaves() => _menu.Leave();

        public void Reset()
        {
            _asked.Clear();
            _menu.Leave();
            Words = string.Empty;
        }
    }
}
