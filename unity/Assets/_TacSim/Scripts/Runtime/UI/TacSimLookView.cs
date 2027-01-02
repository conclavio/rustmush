using System;
using TacSim.Core;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// The left column of the page `Pilot and look`: the player as the picked look has them, how that look stands, and what can be done with it. To take the
    /// saved look away stands at the lower edge, far from the button that saves. No button moves for a sentence, a reason or a refusal.
    /// </summary>
    internal sealed class TacSimLookView
    {
        internal const float Wide = 288f;
        internal const string PictureName = "LookPicture", TurnName = "Look_";
        private const float ViewHigh = 372f, TurnsY = 382f, TurnHigh = 32f, TurnGap = 6f, StateY = 431f, SaveY = 462f, UnderSave = 504f, Gap = 8f, Sign = 16f, LeastPad = 4f;
        /// <summary>Counted from the lower edge.</summary>
        private const float RemoveUp = TacSimKitButton.InCard, HeadUp = 51f, RuleUp = 60f, DeedUp = 69f;
        private const float TurnBy = 35f;

        private readonly TacSimDossier _window;
        private readonly TacSimLookDraft _look;
        private readonly Func<TacSimAssetCatalog> _catalog;
        private readonly TacSimPagePen _pen;
        private readonly TacSimKitLine _measure;
        private readonly TacSimAvatarPreviewStudio _studio;
        private readonly RawImage _picture;
        private readonly TacSimLogButton[] _turns;
        private readonly TacSimLogButton _face;
        private bool _isOn, _isOther = true;

        internal TacSimLookView(RectTransform into, Font font, TacSimDossier window, TacSimLookDraft look, Func<TacSimAssetCatalog> catalog)
        {
            (_window, _look, _catalog) = (window, look, catalog);
            _pen = new TacSimPagePen(into, font);
            _measure = new TacSimKitLine(into, font);
            var frame = TacSimLogPanel.Framed(into, "LookFrame", 5f, TacSimAvatarPreviewStudio.Backdrop, TacSimPalette.Hairline);
            frame.GetComponent<Image>().raycastTarget = false;
            TacSimPanelColumn.Stand(frame, 0f, 0f, Wide, ViewHigh);
            _studio = frame.gameObject.AddComponent<TacSimAvatarPreviewStudio>();
            // Inside the line of the frame, and never stretched.
            float wide = Wide - 2f, high = wide * TacSimAvatarPreviewStudio.TextureHeight / TacSimAvatarPreviewStudio.TextureWidth;
            _picture = TacSimBarParts.Box(frame, PictureName).gameObject.AddComponent<RawImage>();
            TacSimPanelColumn.Stand(_picture.rectTransform, 1f, (ViewHigh - high) / 2f, wide, high);
            _picture.gameObject.AddComponent<AvatarPreviewDragOrbit>().Studio = _studio;
            // Without a graphics device there is no picture, and a white one would stand there.
            _picture.enabled = false;

            TacSimLogButton Turn(string id, string says, Action press)
            {
                var button = new TacSimLogButton(into, TurnName + id, font, says, 12, FontStyle.Bold, TacSimLogButton.Look.Lined);
                button.Button.onClick.AddListener(() => press());
                return button;
            }
            _face = Turn("Face", Near, () =>
            {
                _studio.SetPortraitZoom(!_studio.IsPortraitZoom);
                window.Draw();
            });
            _turns = new[] { Turn("Left", "Turn left", () => _studio.RotateYaw(-TurnBy)), Turn("Right", "Turn right", () => _studio.RotateYaw(TurnBy)), _face, Turn("Random", "Random", look.Random) };
            TacSimKitButton Button(string id, float height) => new TacSimKitButton(into, id, font, window.Acts, height, ownLine: false, listens: false) { Fills = true };
            Save = Button(TacSimDossier.SaveLookId, TacSimKitButton.Wide);
            Undo = Button(TacSimLookWords.UndoId, TacSimKitButton.Wide);
            Remove = Button(TacSimDossier.RemoveLookId, TacSimKitButton.InCard);
        }

        private const string Near = "Face", Whole = "Whole body";

        internal TacSimKitButton Save { get; }
        internal TacSimKitButton Undo { get; }
        internal TacSimKitButton Remove { get; }
        internal TacSimAvatarPreviewStudio Studio => _studio;
        /// <summary>The camera of the picture runs.</summary>
        internal bool IsRunning => _isOn;

        /// <summary>The look is another one: the picture takes it over when somebody sees it.</summary>
        internal void Changed() => _isOther = true;

        /// <summary>In each frame. The camera runs only while somebody can see its picture.</summary>
        internal void Follow(bool isSeen)
        {
            if (isSeen != _isOn)
            {
                _isOn = isSeen;
                _studio.SetActive(isSeen);
                if (isSeen && _studio.PreviewTexture is { } texture && texture != null) (_picture.texture, _picture.enabled) = (texture, true);
            }
            if (!isSeen || !_isOther) return;
            _isOther = false;
            _studio.ApplyProfile(_catalog(), _look.Draft.Clone());
        }

        /// <summary>Another character plays.</summary>
        internal void Reset()
        {
            _studio.ResetPose();
            _studio.SetPortraitZoom(false);
            _isOther = true;
        }

        internal void Draw(float height)
        {
            DrawTurns();
            _pen.Begin();
            var (says, sign) = TacSimLookWords.StateOf(_look);
            var ink = sign == TacSimLookSign.Saved ? TacSimPalette.Green : sign == TacSimLookSign.Changed ? TacSimPalette.Cyan : TacSimPalette.Text;
            _pen.Mark(TacSimPanelShapes.Of(ShapeOf(sign)), sign == TacSimLookSign.None || sign == TacSimLookSign.Open ? TacSimPalette.TextMuted : ink, 0f, StateY, Sign);
            _pen.Text(says, Sign + Gap, StateY - 1f, Wide - Sign - Gap, face: TacSimFace.Strong, ink: ink);

            Save.Show(TacSimLookWords.SaveOf(_look), (Wide - Gap) / 2f);
            Undo.Show(TacSimLookWords.UndoOf(_look), (Wide - Gap) / 2f);
            Save.Root.anchoredPosition = new Vector2(0f, -SaveY);
            Undo.Root.anchoredPosition = new Vector2((Wide + Gap) / 2f, -SaveY);
            var remove = TacSimLookWords.RemoveOf(_look);
            float removeWide = Remove.WidthFor(remove);
            Remove.Show(remove, removeWide);
            Remove.Root.anchoredPosition = new Vector2(0f, -(height - RemoveUp));
            _pen.Hairline(0f, height - RuleUp, Wide);
            _pen.Label("Take the look away", 0f, height - HeadUp);

            // What stands over that button is read before the press, so what is under the other two gives way to it.
            string deed = Remove.State == TacSimKitState.Armed ? Remove.Line : null, against = deed ?? _window.Refusals.Of(TacSimDossier.RemoveLookId);
            float free = height - DeedUp;
            if (against != null)
            {
                free -= Measure(against);
                _pen.Line(against, deed != null ? TacSimKitLine.Tone.Deed : TacSimKitLine.Tone.Refused, 0f, free, Wide);
            }
            string refused = _window.Refusals.Of(TacSimDossier.SaveLookId), why = refused ?? Reason(Save) ?? Reason(Undo);
            if (why != null && UnderSave + Measure(why) <= free) _pen.Line(why, refused != null ? TacSimKitLine.Tone.Refused : TacSimKitLine.Tone.Reason, 0f, UnderSave, Wide);
            if (Reason(Remove) is { } none)
            {
                float left = removeWide + Gap + 4f, room = Wide - left, high = Measure(none, room);
                _pen.Line(none, TacSimKitLine.Tone.Reason, left, height - RemoveUp + Mathf.Floor((RemoveUp - high) / 2f), room);
            }
            _pen.End();
        }

        /// <summary>Why it is off, if no other line of the page says so.</summary>
        private string Reason(TacSimKitButton button) =>
            button.State != TacSimKitState.Off || button.Line.Length == 0 || button.Line == TacSimLookWords.NotTold || button.Line == _window.Acts.WhyNot ? null : button.Line;

        private static TacSimPanelShape ShapeOf(TacSimLookSign sign) => sign switch
        {
            TacSimLookSign.Saved => TacSimPanelShape.Check,
            TacSimLookSign.Changed => TacSimPanelShape.Disc,
            TacSimLookSign.None => TacSimPanelShape.ThinRing,
            _ => TacSimPanelShape.ThinDashedRing,
        };

        private float Measure(string words, float width = Wide)
        {
            float high = _measure.Show(words, TacSimKitLine.Tone.Reason, width);
            _measure.Show(null, TacSimKitLine.Tone.Reason, 0f);
            return high;
        }

        /// <summary>Four in a row. The one whose word changes keeps its width, so that no other one comes under the mouse.</summary>
        private void DrawTurns()
        {
            string now = _studio.IsPortraitZoom ? Whole : Near;
            _face.Say(Whole);
            float words = 0f;
            foreach (var turn in _turns) words += turn.WordWidth;
            float pad = Mathf.Max(LeastPad, (Wide - 3f * TurnGap - words) / 8f), x = 0f;
            foreach (var turn in _turns)
            {
                float to = turn == _turns[3] ? Wide : x + Mathf.Round(turn.WordWidth + 2f * pad);
                TacSimPanelColumn.Stand(turn.Root, x, TurnsY, to - x, TurnHigh);
                x = to + TurnGap;
            }
            _face.Say(now);
        }
    }
}
