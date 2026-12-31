using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>What a field of the kit is for now. All words are plain text.</summary>
    internal sealed class TacSimKitFieldLook
    {
        /// <summary>The label over it, the hint while it is empty, and a quiet line under it.</summary>
        public string Caption, Hint, Under;
        /// <summary>What the server said to the words that went out. It stands under the field, whole, and the words stay.</summary>
        public string Refused;
        /// <summary>The cap at its right end, which a press of the mouse takes too: `Enter` when this is null, and none when it is empty. A field for a name has none.</summary>
        public string Submit;
        /// <summary>For the name of a thing, in larger letters.</summary>
        public bool IsName;
        /// <summary>
        /// It finds something in what the window shows: with a glass before the words and a button behind them that empties it. It sends nothing,
        /// so it has no cap, and Enter only leaves it. The owner keeps <see cref="Words"/>.
        /// </summary>
        public bool IsSearch;
        public float Height = 42f;
        /// <summary>The most letters that it takes, or 0.</summary>
        public int Most;
        /// <summary>
        /// The owner's copy of what stands in it, which <see cref="OnEdit"/> keeps: the field says this at each draw. With null the field
        /// keeps the words itself, and is empty after <see cref="OnEnter"/>.
        /// </summary>
        public string Words;
        /// <summary>The player changed the words. Esc is no change.</summary>
        public Action<string> OnEdit;
        /// <summary>The player sends them. It gets no empty words, and it is not called while nothing can be sent.</summary>
        public Action<string> OnEnter;
        /// <summary>It is ready for the next line after one was sent.</summary>
        public bool KeepsKeys;
        /// <summary>An act to the right of it, as high as the field, or null. Why it is off stands under the field.</summary>
        public TacSimAct Beside;
    }

    /// <summary>
    /// A field that the player writes a line in. After Esc the engine puts the old words back; here those of the player stay. It never
    /// takes the keys by itself: the letter of the key that opened a panel would be written in it.
    /// </summary>
    internal sealed class TacSimKitField
    {
        private const float Under = 6f, BesideGap = 8f, NameHeight = 44f;
        /// <summary>A key that is held down comes again within this time. It counts anew once <see cref="Follow"/> has found it up.</summary>
        internal const float RepeatSeconds = 1f;

        private readonly string _name;
        private readonly Font _font;
        private readonly Func<string> _whyNot;
        private readonly TacSimKitDesk _desk;
        private readonly TacSimPanelText _caption;
        private readonly RectTransform _frame;
        private readonly TacSimChrome _chrome;
        private readonly Text _hint;
        private readonly Button _enter;
        private readonly RectTransform _cap;
        private readonly Text _capWord;
        private readonly TacSimKitLine _line;
        private Image _glass;
        private TacSimLogButton _clear;
        private readonly Dictionary<float, TacSimKitButton> _besides = new Dictionary<float, TacSimKitButton>();
        private TacSimKitFieldLook _look = new TacSimKitFieldLook();
        private string _typed = string.Empty;
        private bool _edited, _wasUp;
        private float _enterAt = float.MinValue, _restsUntil = float.MinValue;

        /// <param name="whyNot">Why nothing can be sent now, or null: `() => hud.WhyNothingGoes`.</param>
        /// <param name="desk">Knows the act beside the field. Without one that act has a desk of its own, which sends no command: it is for the window alone then.</param>
        internal TacSimKitField(Transform parent, string name, Font font, Func<string> whyNot, TacSimKitDesk desk = null)
        {
            _name = name;
            _font = font;
            _whyNot = whyNot;
            _desk = desk ?? new TacSimKitDesk(_ => { }, whyNot, () => Root.gameObject.activeInHierarchy);
            Root = TacSimBarParts.Box(parent, name);
            Root.anchorMin = Root.anchorMax = Root.pivot = Vector2.up;
            Root.gameObject.AddComponent<TacSimKitFieldTag>().Field = this;
            _caption = new TacSimPanelText(Root, font, 11, 15f, TacSimFace.Label, TacSimPalette.TextOff);
            _frame = TacSimLogPanel.Framed(Root, $"{name}_Box", 4f, TacSimPalette.PanelSolid, TacSimPalette.ControlBorder);
            _chrome = _frame.GetComponent<TacSimChrome>();
            Input = TacSimLogPanel.Field(_frame, $"{name}_Field", font, string.Empty, 14, keepsWords: true);
            _hint = (Text)Input.placeholder;
            _enter = TacSimBarParts.Flat(_frame, $"{name}_Enter", () => Submit(byKey: false));
            _cap = TacSimBarParts.Cap(_enter.transform, font, "Enter", out _);
            _capWord = _cap.GetComponentInChildren<Text>();
            _line = new TacSimKitLine(Root, font);

            Input.onValueChanged.AddListener(words =>
            {
                // While the engine puts the old words back, those of the player are not these.
                if (Input.wasCanceled && !Input.isFocused) return;
                _typed = words;
                _edited = true;
                _look.OnEdit?.Invoke(words);
            });
            Input.onEndEdit.AddListener(_ =>
            {
                if (Input.wasCanceled) Write(_typed);
            });
            Input.onSubmit.AddListener(_ => Submit(byKey: true));
        }

        /// <summary>The field with its caption and its line. Its upper left corner is what the caller puts in place.</summary>
        internal RectTransform Root { get; }
        internal InputField Input { get; }
        internal TacSimKitButton BesideButton { get; private set; }
        /// <summary>What stands under it now, or empty.</summary>
        internal string Line { get; private set; } = string.Empty;
        internal string Caption => _look.Caption ?? string.Empty;

        /// <summary>False where the window says already why nothing can be sent.</summary>
        internal bool SaysWhy { get; set; } = true;

        /// <summary>
        /// Whether it had the keys in the last frame. The engine takes them away before the client hears of Esc.
        /// </summary>
        internal bool HadKeys { get; private set; }

        /// <summary>In each frame, after the keys were heard.</summary>
        internal void Follow()
        {
            HadKeys = Input.isFocused;
            if (!UnityEngine.Input.anyKey) _wasUp = true;
        }

        /// <summary>The desk of the panel that it stands in, whose rows can move under the mouse, or null for its own.</summary>
        internal TacSimKitDesk On { get; set; }

        /// <summary>
        /// Another page stands around it now. For a moment it sends nothing, since the player has not read what they would answer, and Enter
        /// that is still held down does not count at all.
        /// </summary>
        internal void Rest()
        {
            _restsUntil = Time.unscaledTime + TacSimKitDesk.HoldSeconds;
            _enterAt = Time.unscaledTime;
            _edited = false;
            _wasUp = !UnityEngine.Input.anyKey;
        }

        /// <summary>Draws all of it. It can also stand in the body of a panel (<see cref="TacSimPanelColumn.Put"/>).</summary>
        /// <returns>The height with the caption and the line.</returns>
        internal float LayOut(TacSimKitFieldLook look, float width)
        {
            _look = look;
            if (look.Words != null && look.Words != Input.text) Write(look.Words);
            if (Input.characterLimit != look.Most) Input.characterLimit = look.Most;
            string why = _whyNot?.Invoke();

            float y = 0f;
            bool named = !string.IsNullOrEmpty(look.Caption);
            _caption.Text.gameObject.SetActive(named);
            if (named)
            {
                _caption.Say(look.Caption.ToUpperInvariant(), TacSimPalette.TextOff);
                y = _caption.LayOut(0f, 0f, width, null) + Under;
            }

            float high = look.IsName ? Mathf.Max(look.Height, NameHeight) : look.Height;
            float wide = width;
            ShowBeside(look.Beside, high);
            bool beside = BesideButton != null && look.Beside.Offered;
            if (beside)
            {
                float act = Mathf.Min(BesideButton.WidthFor(look.Beside), Mathf.Floor(width / 2f));
                BesideButton.Show(look.Beside);
                BesideButton.LayOut(act);
                wide = width - act - BesideGap;
                BesideButton.Root.anchoredPosition = new Vector2(wide + BesideGap, -y);
            }
            TacSimPanelColumn.Stand(_frame, 0f, y, wide, high);
            bool refused = !string.IsNullOrEmpty(look.Refused);
            var line = refused ? TacSimPalette.Red : look.IsName ? TacSimPalette.Raised(0.40f) : look.IsSearch ? TacSimPalette.Raised(0.35f) : TacSimPalette.OnPanel(TacSimPalette.Cyan, 0.60f);
            var fill = look.IsName ? TacSimPalette.Raised(0.07f) : look.IsSearch ? TacSimPalette.Raised(0.05f) : TacSimPalette.OnPanel(TacSimPalette.Cyan, 0.07f);
            _chrome.Wear(new TacSimSkin(fill, line));

            string cap = (look.IsName || look.IsSearch) && look.Submit == null ? string.Empty : look.Submit ?? "Enter";
            bool capped = cap.Length > 0;
            _enter.gameObject.SetActive(capped);
            float forWords = wide - 6f;
            if (capped)
            {
                _capWord.text = cap;
                _capWord.color = why == null ? TacSimPalette.Text : TacSimPalette.TextOff;
                _enter.interactable = why == null;
                float capWide = Mathf.Max(22f, Mathf.Ceil(_capWord.preferredWidth) + 10f);
                forWords = wide - 9f - capWide - 8f;
                TacSimPanelColumn.Stand((RectTransform)_enter.transform, wide - 9f - capWide, Mathf.Floor((high - 22f) / 2f), capWide, 22f);
                TacSimPanelColumn.Stand(_cap, 0f, 0f, capWide, 22f);
            }
            if (look.IsSearch) forWords = LayOutSearch(look, wide, high);
            TacSimPanelColumn.Stand((RectTransform)Input.transform, 0f, 0f, forWords, high);
            float pad = look.IsName ? 12f : look.IsSearch ? 28f : 14f;
            foreach (var text in new[] { _hint, Input.textComponent })
            {
                int size = look.IsName ? 18 : look.IsSearch ? 13 : 14;
                if (text.fontSize != size)
                {
                    text.fontSize = size;
                    TacSimFonts.Wear(text, look.IsName ? TacSimFace.Title : TacSimFace.Body);
                }
                if (text.rectTransform.offsetMin.x != pad) text.rectTransform.offsetMin = new Vector2(pad, 0f);
            }
            if (_hint.text != (look.Hint ?? string.Empty)) _hint.text = look.Hint ?? string.Empty;
            y += high;

            string besideSays = beside && BesideButton.Line != why ? BesideButton.Line : string.Empty;
            var (says, tone) = refused ? (look.Refused, TacSimKitLine.Tone.Refused)
                : why != null && SaysWhy ? (why, TacSimKitLine.Tone.Reason)
                : besideSays.Length > 0 ? (besideSays, BesideButton.State == TacSimKitState.Armed ? TacSimKitLine.Tone.Deed : TacSimKitLine.Tone.Reason)
                : (look.Under, TacSimKitLine.Tone.Quiet);
            Line = says ?? string.Empty;
            float under = _line.Show(Line, tone, width);
            _line.Root.anchoredPosition = new Vector2(0f, -y - Under);
            if (under > 0f) y += Under + under;
            Root.sizeDelta = new Vector2(width, y);
            return y;
        }

        /// <returns>The width that is left for the words.</returns>
        private float LayOutSearch(TacSimKitFieldLook look, float wide, float high)
        {
            const float glass = 15f, clear = 22f;
            if (_glass == null)
            {
                _glass = TacSimBarParts.Box(_frame, "Glass").gameObject.AddComponent<Image>();
                _glass.sprite = TacSimBarParts.Of(TacSimBarParts.Shape.Glass);
                _glass.color = TacSimPalette.TextMuted;
                _glass.raycastTarget = false;
                _clear = new TacSimLogButton(_frame, $"{_name}_Clear", _font, "×", 16, FontStyle.Normal, TacSimLogButton.Look.Tab);
                _clear.Button.onClick.AddListener(() =>
                {
                    Write(string.Empty);
                    _look.OnEdit?.Invoke(string.Empty);
                });
            }
            TacSimPanelColumn.Stand(_glass.rectTransform, 7f, Mathf.Floor((high - glass) / 2f), glass, glass);
            TacSimPanelColumn.Stand(_clear.Root, wide - clear - 2f, 0f, clear, high);
            TacSimKitWords.Switch(_clear.Root, Input.text.Length > 0);
            return wide - clear - 4f;
        }

        private void ShowBeside(TacSimAct act, float high)
        {
            TacSimKitButton now = null;
            if (act != null && !_besides.TryGetValue(high, out now)) _besides.Add(high, now = new TacSimKitButton(Root, $"{_name}_Beside", _font, _desk, high, ownLine: false) { Fills = true });
            if (BesideButton != null && BesideButton != now) BesideButton.Show(null);
            BesideButton = now;
        }

        /// <summary>Writes words that the player did not type.</summary>
        private void Write(string words)
        {
            _typed = words ?? string.Empty;
            Input.SetTextWithoutNotify(_typed);
        }

        /// <summary>Another page has the field now.</summary>
        internal void Empty()
        {
            Write(string.Empty);
            Rest();
        }

        /// <param name="byKey">With Enter. A click on the cap can be meant for what lay there before the rows of the panel moved; a key cannot.</param>
        private void Submit(bool byKey)
        {
            // Enter that is held down comes again and again, and the words of a name stay after the first.
            bool again = !_edited && !_wasUp && Time.unscaledTime < _enterAt + RepeatSeconds;
            _enterAt = Time.unscaledTime;
            _wasUp = false;
            if (Time.unscaledTime < _restsUntil || !byKey && (On ?? _desk).IsHeld)
            {
                // The words stay, and the engine has taken the keys away with Enter.
                if (byKey && Root.gameObject.activeInHierarchy) Focus();
                return;
            }
            _edited = false;
            string words = Input.text.Trim();
            var look = _look;
            bool goes = _whyNot?.Invoke() == null;
            if (!again && words.Length > 0 && goes)
            {
                if (look.Words == null) Write(string.Empty);
                look.OnEnter?.Invoke(words);
            }
            // Enter on an empty field leaves it, but not the one that is still held down after a line went out. Words that nobody could send
            // stay, and so do the keys: the next letters are for them.
            bool keeps = (words.Length > 0 || again) && look.KeepsKeys && _look.KeepsKeys || byKey && words.Length > 0 && !goes;
            if (keeps && Root.gameObject.activeInHierarchy) Focus();
        }

        /// <summary>Gives it the keys, with the cursor behind the words.</summary>
        internal void Focus()
        {
            Input.Select();
            Input.ActivateInputField();
            // The field gets the keys only at the end of the frame, and keeps the cursor there then (`TacSimLineField`).
            Input.MoveTextEnd(shift: false);
        }

        /// <summary>The player leaves it, and the words stay.</summary>
        /// <returns>False when it had no keys.</returns>
        internal bool Leave()
        {
            bool had = HadKeys || Input.isFocused;
            HadKeys = false;
            if (Input.isFocused) Input.DeactivateInputField();
            // The engine keeps it as the selected one, and the next Esc would only take that away.
            var events = EventSystem.current;
            if (events != null && events.currentSelectedGameObject == Input.gameObject) events.SetSelectedGameObject(null);
            return had;
        }
    }

    /// <summary>How a panel finds a field that stands in one of its parts.</summary>
    internal sealed class TacSimKitFieldTag : MonoBehaviour
    {
        internal TacSimKitField Field;
    }
}
