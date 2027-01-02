using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// The strip of the drive over the slots: the keys that drive, what was ordered, `Stop`, the places of the ground and `More`. The keys W, S, A and D
    /// steer in the arena itself and are only shown here.
    /// </summary>
    internal sealed class TacSimDriveStrip : ITacSimGroundPart
    {
        /// <summary>With more places than this the strip has one button with a list.</summary>
        internal const int MostPills = 6;
        private const float Side = 13f, EndSide = 9f, CapGap = 4f, PillGap = 6f, Gap = 8f, Wide = 14f, WordsSize = 20f, MoreWidth = 72f, ToWidth = 92f, Chevron = 12f, ChevronSide = 9f, UnderMenu = 6f;
        private const int OrderSize = 13;

        private sealed class Lister
        {
            internal TacSimLogButton Button;
            internal Image Chevron;
        }

        private readonly TacSimFight _fight;
        private readonly Font _font;
        private readonly RectTransform _root;
        private readonly Text _drive, _order, _turn, _to;
        private readonly TacSimKitCap[] _caps;
        private readonly TacSimKitButton _stop;
        private readonly Lister _more, _places;
        private readonly TacSimFightMenu _moreMenu, _placesMenu;
        private readonly Dictionary<string, TacSimKitPlacePill> _pills = new Dictionary<string, TacSimKitPlacePill>();
        private string _pointed;

        internal TacSimDriveStrip(TacSimFight fight, Font font)
        {
            (_fight, _font) = (fight, font);
            _root = TacSimLogPanel.Framed(fight.Into(TacSimFightPlace.Drive), "DriveStrip", 6f, TacSimPalette.PanelFill, TacSimPalette.Hairline);
            _drive = TacSimBarParts.Word(_root, font, "DRIVE", 11, FontStyle.Bold, TextAnchor.MiddleLeft, TacSimPalette.TextMuted);
            TacSimFonts.Wear(_drive, TacSimFace.Label);
            _order = TacSimBarParts.Word(_root, font, string.Empty, OrderSize, FontStyle.Bold, TextAnchor.MiddleLeft, TacSimPalette.Text);
            _turn = TacSimBarParts.Word(_root, font, "turn", 12, FontStyle.Normal, TextAnchor.MiddleLeft, TacSimPalette.TextMuted);
            _to = TacSimBarParts.Word(_root, font, "drive to", 12, FontStyle.Normal, TextAnchor.MiddleRight, TacSimPalette.TextMuted);
            _caps = new[] { "W", "S", "A", "D" }.Select(key => new TacSimKitCap(_root, font, key)).ToArray();
            _stop = new TacSimKitButton(_root, "DriveStop", font, fight.Acts, TacSimKitButton.InRow, ownLine: false, listens: false);
            _more = List("DriveMore", "More", () => _fight.MoreIsOpen = !_fight.MoreIsOpen);
            _places = List("DrivePlaces", "Drive to", () => _fight.PlacesAreOpen = !_fight.PlacesAreOpen);
            _moreMenu = new TacSimFightMenu(_root, "FightMore", font, fight.Acts, () => _fight.MoreIsOpen = false);
            _placesMenu = new TacSimFightMenu(_root, "FightPlaces", font, fight.Acts, () => _fight.PlacesAreOpen = false);
            fight.Acts.OnChanged += () =>
            {
                if (_root.gameObject.activeSelf) fight.Touch();
            };
            SetShown(false);
        }

        private Lister List(string name, string words, Action press)
        {
            var button = new TacSimLogButton(_root, name, _font, words, 13, FontStyle.Bold, TacSimLogButton.Look.Lined, 4f, TextAnchor.MiddleLeft);
            button.Button.onClick.AddListener(() => press());
            TacSimBarParts.Place(button.Word.rectTransform, Vector2.zero, Vector2.one, new Vector2(Side, 0f), Vector2.zero);
            return new Lister { Button = button, Chevron = TacSimPanelShapes.Put(button.Root, TacSimPanelShape.ChevronDown, Chevron, TacSimPalette.Text) };
        }

        internal TacSimFightMenu More => _moreMenu;
        internal TacSimFightMenu Places => _placesMenu;
        internal TacSimKitPlacePill PillOf(string letter) => _pills.TryGetValue(letter, out var pill) ? pill : null;
        internal TacSimKitButton Stop => _stop;
        internal bool KeysAreDim => _caps.All(cap => cap.IsDim);

        /// <summary>The list `More` also opens where nothing in it can be pressed: then it is there to be read.</summary>
        internal void PressMore() => _more.Button.Button.onClick.Invoke();
        internal void PressPlaces() => _places.Button.Button.onClick.Invoke();

        public void Draw(Rect at)
        {
            TacSimKitWords.Stand(_root, at.x, at.y, at.width, at.height);
            float middle = at.height / 2f, row = (at.height - TacSimKitButton.InRow) / 2f, right = at.width - EndSide;
            void Word(Text text, float x, float width) => TacSimKitWords.Stand(text.rectTransform, x, middle - WordsSize / 2f, width, WordsSize);

            bool drives = _fight.State.WhyNoDrive == null && _fight.Acts.WhyNot == null;
            foreach (var cap in _caps) cap.Dim(!drives || _fight.KeysAreTaken);

            // From the right end: what stands there has the same place in every state of this ground.
            Put(_more, _fight.MoreIsOpen, right -= MoreWidth, row, MoreWidth);
            right -= Gap;
            right = DrawPlaces(right, row, middle);
            right -= Wide;
            float turn = Mathf.Ceil(_turn.preferredWidth);
            Word(_turn, right -= turn, turn);
            right -= Gap;
            for (int i = 3; i >= 2; i--)
            {
                TacSimKitWords.Stand(_caps[i].Root, right -= _caps[i].Width, middle - TacSimKitCap.Size / 2f, _caps[i].Width, TacSimKitCap.Size);
                right -= CapGap;
            }
            right -= Wide - CapGap;
            var stop = _fight.Stop;
            float wide = _stop.WidthFor(stop);
            _stop.Show(stop, wide);
            _stop.Root.anchoredPosition = new Vector2(right -= wide, -row);
            right -= Gap;

            float left = Side, drive = Mathf.Ceil(_drive.preferredWidth);
            Word(_drive, left, drive);
            left += drive + Gap;
            for (int i = 0; i < 2; i++)
            {
                TacSimKitWords.Stand(_caps[i].Root, left, middle - TacSimKitCap.Size / 2f, _caps[i].Width, TacSimKitCap.Size);
                left += _caps[i].Width + CapGap;
            }
            left += Gap - CapGap;
            DrawOrder(left, right - left);
            Word(_order, left, Mathf.Max(0f, right - left));
            _order.color = _fight.Acts.WhyNot != null || _fight.State.IsWreck ? TacSimPalette.TextMuted : TacSimPalette.Text;

            DrawLists(at.width);
        }

        /// <summary>The whole name of the place, or as much of the order as there is room for. The place is lit, and the map has its name.</summary>
        private void DrawOrder(float left, float room)
        {
            foreach (string words in TacSimFightWords.DrivesIn(_fight.Frame, _fight.Ground, _fight.SetKph))
            {
                _order.text = words;
                if (Mathf.Ceil(_order.preferredWidth) <= room) return;
            }
        }

        private static void Put(Lister one, bool isOpen, float x, float y, float width)
        {
            TacSimKitWords.Switch(one.Button.Root, true);
            TacSimKitWords.Stand(one.Button.Root, x, y, width, TacSimKitButton.InRow);
            one.Button.IsOn = isOpen;
            one.Chevron.sprite = TacSimPanelShapes.Of(isOpen ? TacSimPanelShape.ChevronUp : TacSimPanelShape.ChevronDown);
            TacSimKitWords.Stand(one.Chevron.rectTransform, width - ChevronSide - Chevron, (TacSimKitButton.InRow - Chevron) / 2f, Chevron, Chevron);
        }

        /// <returns>The left end.</returns>
        private float DrawPlaces(float right, float row, float middle)
        {
            var places = _fight.Ground?.Places ?? Array.Empty<TacSimFightMapData.Place>();
            bool asList = places.Count > MostPills, asPills = places.Count > 0 && !asList;
            foreach (var pill in _pills.Where(one => !asPills || places.All(place => place.Letter != one.Key))) pill.Value.Show(null, false);
            TacSimKitWords.Switch(_to, asPills);
            TacSimKitWords.Switch(_places.Button.Root, asList);
            if (asList)
            {
                Put(_places, _fight.PlacesAreOpen, right -= ToWidth, row, ToWidth);
                return right;
            }
            if (!asPills) return right;
            for (int i = places.Count - 1; i >= 0; i--)
            {
                var place = places[i];
                if (!_pills.TryGetValue(place.Letter, out var pill))
                {
                    _pills[place.Letter] = pill = new TacSimKitPlacePill(_root, _font, _fight.Acts, place.Letter);
                    string letter = place.Letter;
                    pill.Root.gameObject.AddComponent<TacSimLogTouch>().On = (over, _) => Point(letter, over);
                }
                pill.Show(_fight.DriveTo(place.Letter), _fight.DrivesTo(place));
                pill.Root.anchoredPosition = new Vector2(right -= TacSimKitPlacePill.Size, -(middle - TacSimKitPlacePill.Size / 2f));
                right -= PillGap;
            }
            float to = Mathf.Ceil(_to.preferredWidth);
            TacSimKitWords.Stand(_to.rectTransform, right -= to, middle - WordsSize / 2f, to, WordsSize);
            return right;
        }

        /// <summary>A pill under the pointer: its mark lights on the map, and its name stands over the line.</summary>
        private void Point(string letter, bool over)
        {
            if (!over && _pointed != letter) return;
            _pointed = over ? letter : null;
            _fight.Point(_pointed);
            _fight.Hint = over ? () => _fight.Ground?.Places.FirstOrDefault(place => place.Letter == _pointed) is { } place ? string.Join(". ", new[] { $"{place.Letter}  {place.Name}", _fight.DriveTo(place.Letter).Reason }.Where(words => words != null)) : null : null;
        }

        private void DrawLists(float width)
        {
            void Draw(TacSimFightMenu menu, bool isOpen, Func<TacSimFight, IReadOnlyList<TacSimFightMoreRow>> rowsOf)
            {
                if (!isOpen)
                {
                    menu.Close();
                    return;
                }
                var rows = rowsOf(_fight);
                menu.Show(rows, TacSimFightMoreRows.WhyOff(rows, _fight.Acts.WhyNot), width, -UnderMenu);
            }
            Draw(_moreMenu, _fight.MoreIsOpen, TacSimFightMoreRows.More);
            Draw(_placesMenu, _fight.PlacesAreOpen, TacSimFightMoreRows.Places);
        }

        public void SetShown(bool on) => TacSimKitWords.Switch(_root, on);
        public void Follow() { }
        /// <summary>The fight closes its lists itself.</summary>
        public bool Leaves() => false;
        public void Reset() => _pointed = null;

        /// <summary>One line for the strip, then what is open over it.</summary>
        public string Words => string.Join("\n", new[]
        {
            string.Join(" | ", new[]
            {
                "DRIVE", $"W S{(KeysAreDim ? " (dim)" : string.Empty)}", _order.text, $"X {_stop.Says}{(_stop.State == TacSimKitState.Off ? " (off)" : string.Empty)}", $"A D{(KeysAreDim ? " (dim)" : string.Empty)} turn",
                _to.gameObject.activeSelf ? "drive to " + string.Join(" ", (_fight.Ground?.Places ?? Array.Empty<TacSimFightMapData.Place>()).Select(place => PillOf(place.Letter)?.Says)) : null,
                _places.Button.Root.gameObject.activeSelf ? "Drive to" : null, "More",
            }.Where(words => !string.IsNullOrEmpty(words))),
            _moreMenu.Words, _placesMenu.Words,
        }.Where(words => words.Length > 0));
    }
}
