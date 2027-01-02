using System.Collections.Generic;
using System.Linq;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// Everybody on the sensors, in one order that is a fact and no ranking: the lock, then by side and distance. A press on a row locks it. Under the pointer a
    /// row and its mark on the map light up together. Without room the rows scroll under the head.
    /// </summary>
    internal sealed class TacSimContactList : ITacSimGroundCard
    {
        internal const string Name = "FightContacts", RowName = "Contact_", ConfirmName = "ContactConfirm_", Order = "lock, then by side and distance";
        internal const float RowHigh = 30f;
        internal const int LeastRows = 3;
        private const float Head = 30f, Side = 14f, MarkAt = 20f, NameAt = 34f, NameWide = 34f, Gap = 6f, TextLine = 18f, EmptyHigh = 34f;

        private sealed class View
        {
            internal RectTransform Root;
            internal Image Fill;
            internal Button Button;
            internal Text Name, What, Far;
            internal TacSimKitTag Tag;
            internal TacSimKitButton Confirm;
            internal TacSimFightFrame.Contact Of;
            internal float Top;
            internal bool IsIn, IsLock;
            /// <summary>Whom the row had when the mouse went down on it.</summary>
            internal string Aimed;
        }

        private readonly TacSimFight _fight;
        private readonly Font _font;
        private readonly RectTransform _root, _view, _content;
        private readonly CanvasGroup _fade;
        private readonly ScrollRect _scroll;
        private readonly TacSimChartLines _marks;
        private readonly TacSimPagePen _pen;
        private readonly Dictionary<string, View> _views = new Dictionary<string, View>();
        private string _overRow;
        private float _seen;

        internal TacSimContactList(TacSimFight fight, Font font)
        {
            (_fight, _font) = (fight, font);
            _root = TacSimLogPanel.Framed(fight.Into(TacSimFightPlace.Contacts), Name, 6f, TacSimPalette.PanelFill, TacSimPalette.Hairline);
            _view = TacSimBarParts.Box(_root, "ContactsView");
            _view.gameObject.AddComponent<Image>().color = TacSimBarParts.Clear;
            _view.gameObject.AddComponent<RectMask2D>();
            _content = TacSimKitChoices.Root(_view, "ContactsRows");
            _fade = _content.gameObject.AddComponent<CanvasGroup>();
            _scroll = TacSimKitScroll.Make(_view, _content);
            _marks = TacSimChartLines.Make(_content, "ContactsMarks");
            _pen = new TacSimPagePen(_root, font);
            fight.OnPointed += Light;
            TacSimKitWords.Switch(_root, false);
        }

        private IReadOnlyList<TacSimFightFrame.Contact> Rows => _fight.Contacts;
        public bool Grows => false;
        public float High(float width) => Head + (Rows.Count == 0 ? EmptyHigh : Rows.Count * RowHigh);
        public float Least(float width) => Head + (Rows.Count == 0 ? EmptyHigh : Mathf.Min(LeastRows, Rows.Count) * RowHigh);

        // ---- Words -------------------------------------------------------------------------------------------

        /// <summary>`Nothing on sensors. Sight 600 m`, and for the wreck of the own machine that it has none.</summary>
        internal static string NothingThere(TacSimFightFrame frame) => frame.IsWreck ? TacSimFightWords.NoSensors : $"Nothing on sensors.{(frame.SightM is { } sight ? sight > 0 ? $" Sight {sight} m" : " No sight" : string.Empty)}";

        /// <summary>`Mk1 biped · hostile`. One that nobody has told apart has its side alone.</summary>
        /// <param name="cut">Makes the name of the machine shorter, by the width that the words behind it leave. The side is never cut: the shape of a mark is not enough.</param>
        internal static string What(TacSimFightFrame.Contact one, System.Func<string, string, string> cut = null)
        {
            string side = TacSimContactMarks.WordOf(TacSimContactMarks.Of(one)), machine = TacSimFightWords.Machine(one.UnitType);
            if (machine == null || !one.IsWreck && one.Side == TacSimFightSide.NotToldApart) return side;
            return TacSimFightParts.Join(cut == null ? machine : cut(machine, $" · {side}"), side);
        }

        /// <summary>`180 m · 265°`, and from 2 s on when it was seen in the place of the bearing.</summary>
        internal static string Far(TacSimFightFrame frame, TacSimFightFrame.Contact one, long? ageMs) => TacSimFightParts.Join(TacSimFightParts.MetersTo(frame, one) is { } meters ? $"{meters} m" : null,
            ageMs >= TacSimFightWords.OldAfterMs ? TacSimFightWords.Seen(ageMs.Value) : one.BearingDeg is { } bearing ? $"{bearing:000}°" : null);

        // ---- Drawing -----------------------------------------------------------------------------------------

        private Text Word(Transform on, int size, TacSimFace face, TextAnchor align = TextAnchor.MiddleLeft)
        {
            var text = TacSimBarParts.Word(on, _font, string.Empty, size, TacSimFonts.IsBold(face) ? FontStyle.Bold : FontStyle.Normal, align, TacSimPalette.Text);
            TacSimFonts.Wear(text, face);
            return text;
        }

        public void Draw(Rect at)
        {
            TacSimKitWords.Stand(_root, at.x, at.y, at.width, at.height);
            _pen.Begin();
            _pen.Label(Rows.Count == 0 ? "Contacts" : $"Contacts · {Rows.Count} on sensors", Side, (Head - 14f) / 2f);
            if (Rows.Count > 0) _pen.Text(Order, 0f, (Head - 16f) / 2f, 0f, 12, ink: TacSimPalette.TextMuted, line: 16f, rightEnd: at.width - Side);
            else _pen.Text(NothingThere(_fight.Frame), Side, Head + (EmptyHigh - TextLine) / 2f, at.width - 2f * Side, ink: TacSimPalette.TextSecondary);
            _pen.Hairline(1f, Head - 1f, at.width - 2f);
            _pen.End();

            _seen = Mathf.Max(0f, at.height - Head);
            TacSimKitWords.Stand(_view, 1f, Head, at.width - 2f, _seen);
            _fade.alpha = _fight.Acts.WhyNot != null ? TacSimKitRows.OldAlpha : 1f;
            foreach (var view in _views.Values) view.IsIn = false;
            foreach (var one in Rows) ViewOf(one.Id).IsIn = true;
            var marks = new List<TacSimChartLines.Line>();
            float y = 0f;
            foreach (var one in Rows)
            {
                var view = _views[one.Id];
                (view.Of, view.Top, view.IsLock) = (one, y, one.Id == _fight.Frame.LockId);
                TacSimKitWords.Switch(view.Root, true);
                TacSimKitWords.Stand(view.Root, 0f, y, at.width - 2f, RowHigh);
                Write(view, at.width - 2f);
                var sign = TacSimContactMarks.Of(one);
                TacSimContactMarks.Draw(marks, new Vector2(MarkAt - 1f, y + RowHigh / 2f), sign, TacSimContactMarks.InkOf(sign));
                y += RowHigh;
            }
            foreach (var view in _views.Values.Where(view => !view.IsIn)) TacSimKitWords.Switch(view.Root, false);
            _marks.Show(marks);
            TacSimKitWords.Stand((RectTransform)_marks.transform, 0f, 0f, at.width, Mathf.Max(1f, y));
            TacSimKitScroll.Fit(_scroll, at.width - 2f, y, _seen);
            Light();
        }

        /// <summary>A row is of one contact for as long as that is there, so a press that began on it goes to it, also when the rows move under the mouse. One that is used again takes no press that began before.</summary>
        private View ViewOf(string id)
        {
            if (_views.TryGetValue(id, out var view)) return view;
            string spare = _views.FirstOrDefault(one => !one.Value.IsIn && Rows.All(row => row.Id != one.Key)).Key;
            if (spare != null)
            {
                view = _views[spare];
                if (_overRow == spare) PointAt(spare, false);
                _views.Remove(spare);
                view.Root.name = RowName + id;
                view.Confirm.Button.name = ConfirmName + id;
                _views.Add(id, view);
                return view;
            }
            view = new View { Root = TacSimKitChoices.Root(_content, RowName + id) };
            view.Fill = view.Root.gameObject.AddComponent<Image>();
            view.Fill.color = TacSimBarParts.Clear;
            view.Button = view.Root.gameObject.AddComponent<Button>();
            Bare(view.Button, view.Fill);
            view.Button.onClick.AddListener(() => Press(view));
            view.Root.gameObject.AddComponent<TacSimLogTouch>().On = (over, held) =>
            {
                if (held) view.Aimed = view.Of.Id;
                PointAt(view.Of.Id, over);
            };
            view.Name = Word(view.Root, 13, TacSimFace.Strong);
            view.What = Word(view.Root, 13, TacSimFace.Body);
            view.Far = Word(view.Root, 13, TacSimFace.Body, TextAnchor.MiddleRight);
            view.Tag = new TacSimKitTag(view.Root, _font);
            view.Confirm = new TacSimKitButton(view.Root, ConfirmName + id, _font, _fight.Acts, TacSimKitButton.InTable, ownLine: false, listens: false) { Fills = true };
            _views.Add(id, view);
            // The marks lie over the fill of each row.
            _marks.transform.SetAsLastSibling();
            return view;
        }

        /// <summary>A row draws its own states, so the engine puts no tint over it.</summary>
        internal static void Bare(Button button, Image fill)
        {
            button.targetGraphic = fill;
            button.colors = new ColorBlock { normalColor = Color.white, highlightedColor = Color.white, pressedColor = Color.white, selectedColor = Color.white, disabledColor = Color.white, colorMultiplier = 1f };
        }

        private void Press(View view)
        {
            bool isOther = view.Aimed != null && view.Aimed != view.Of.Id;
            view.Aimed = null;
            if (!isOther) _fight.Acts.Press(_fight.Lock(view.Of.Name));
        }

        private void Write(View view, float width)
        {
            var (one, act) = (view.Of, _fight.Lock(view.Of.Name));
            bool waits = _fight.Acts.IsArmed(act);
            view.Button.interactable = _fight.Acts.CanGo(act);
            var ink = one.IsWreck ? TacSimPalette.TextOff : TacSimPalette.Text;
            (view.Name.text, view.Name.color) = (one.Name, ink);
            float name = Mathf.Max(NameWide, Mathf.Ceil(view.Name.preferredWidth) + Gap), right = width - Side + 1f;
            TacSimKitWords.Stand(view.Name.rectTransform, NameAt - 1f, 0f, name, RowHigh);

            // While the row waits for its second press a button stands in the place of the distance, and the line of alerts says what follows.
            string far = waits ? string.Empty : Far(_fight.Frame, one, one.AgeMs is { } age ? _fight.Clock.Age(age, TacSimFight.Now) : (long?)null);
            float its = waits ? view.Confirm.WidthFor(act) : 0f;
            view.Confirm.Show(waits ? act : null, its);
            if (waits) view.Confirm.Root.anchoredPosition = new Vector2(right - its, -(RowHigh - TacSimKitButton.InTable) / 2f);
            (view.Far.text, view.Far.color) = (far, one.IsWreck ? TacSimPalette.TextOff : TacSimPalette.TextSecondary);
            if (!waits) its = far.Length == 0 ? 0f : Mathf.Ceil(view.Far.preferredWidth);
            TacSimKitWords.Stand(view.Far.rectTransform, right - its, 0f, its, RowHigh);
            right -= its + Gap + 2f;
            float tag = view.Tag.Show(view.IsLock ? "lock" : null, TacSimKitTone.Live);
            if (view.IsLock) view.Tag.Stand(right - tag, (RowHigh - TacSimKitTag.Height) / 2f);
            right -= tag + Gap;

            float left = NameAt - 1f + name, room = Mathf.Max(0f, right - left);
            view.What.color = one.IsWreck ? TacSimPalette.TextOff : TacSimPalette.Text;
            float WidthOf(string words)
            {
                view.What.text = words;
                return Mathf.Ceil(view.What.preferredWidth);
            }
            view.What.text = What(one, (machine, behind) => TacSimKitWords.Cut(machine, room - WidthOf(behind), WidthOf));
            TacSimKitWords.Stand(view.What.rectTransform, left, 0f, room, RowHigh);
        }

        // ---- Under the pointer -------------------------------------------------------------------------------

        private void PointAt(string id, bool over)
        {
            if (over)
            {
                _overRow = id;
                _fight.Point(id);
                return;
            }
            if (_overRow != id) return;
            _overRow = null;
            if (_fight.PointedAt == id) _fight.Point(null);
        }

        /// <summary>The row of what is pointed at, here or on the map, is brighter. One that the map points at comes into sight.</summary>
        private void Light()
        {
            foreach (var view in _views.Values.Where(view => view.IsIn))
            {
                bool isLit = _fight.PointedAt == view.Of.Id;
                var fill = view.IsLock ? TacSimPalette.SelectedFill : isLit ? TacSimPalette.Raised(0.10f) : TacSimBarParts.Clear;
                if (view.IsLock && isLit) fill = TacSimPalette.Mix(TacSimPalette.Text, 0.10f, fill);
                if (!view.Fill.color.Equals(fill)) view.Fill.color = fill;
                if (!isLit || _overRow != null || _seen <= 0f) continue;
                float at = _content.anchoredPosition.y, all = Rows.Count * RowHigh;
                if (view.Top < at) TacSimKitScroll.ScrollTo(_scroll, view.Top, all, _seen);
                else if (view.Top + RowHigh > at + _seen) TacSimKitScroll.ScrollTo(_scroll, view.Top + RowHigh - _seen, all, _seen);
            }
        }

        public void SetShown(bool on)
        {
            TacSimKitWords.Switch(_root, on);
            if (!on && _overRow != null) PointAt(_overRow, false);
        }

        public void Follow() { }
        public bool Leaves() => false;

        public void Reset()
        {
            _overRow = null;
            _content.anchoredPosition = Vector2.zero;
            foreach (var view in _views.Values) view.IsIn = false;
        }

        // ---- For the tests -----------------------------------------------------------------------------------

        internal Button ButtonOf(string id) => _views.TryGetValue(id, out var view) && view.IsIn ? view.Button : null;
        internal TacSimKitButton ConfirmOf(string id) => _views.TryGetValue(id, out var view) && view.IsIn && view.Confirm.Id != null ? view.Confirm : null;
        internal Color FillOf(string id) => _views[id].Fill.color;
        internal float Down => _content.anchoredPosition.y;
        internal void PointForTests(string id, bool over) => PointAt(id, over);
        internal IReadOnlyList<string> RowWords => Rows.Where(one => _views.ContainsKey(one.Id)).Select(one => _views[one.Id]).Select(view =>
            string.Join(" | ", new[] { view.Of.Name, view.What.text, view.Tag.Says, view.Confirm.Id != null ? $"[{view.Confirm.Says}]" : view.Far.text }.Where(words => words.Length > 0))).ToList();
        public string Words => string.Join("\n", _pen.Says.Concat(RowWords));
    }
}
