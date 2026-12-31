using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>A person whose name stands over them in the view.</summary>
    internal readonly struct TacSimPersonLabel
    {
        public readonly WorldInteractable Who;
        public readonly string Name;
        /// <summary>One or a few words, or null for the distance alone.</summary>
        public readonly string Role;
        public readonly TacSimMark Mark;
        public readonly bool IsPicked;

        public TacSimPersonLabel(WorldInteractable who, string name, string role, TacSimMark mark, bool isPicked)
        {
            Who = who;
            Name = name ?? string.Empty;
            Role = role;
            Mark = mark;
            IsPicked = isPicked;
        }
    }

    /// <summary>
    /// The names over the people of the room, with their marks, what they are and how far it is to them (board Frame-place of
    /// `docs/interface/12-unity-hud-second-round.md`). It is a layer of the HUD under all of its parts, and not a thing of the world, so
    /// that the letters are as large and as sharp over somebody at the other end of the hall.
    /// </summary>
    internal sealed class TacSimPeopleMarks
    {
        /// <summary>As far as a click picks somebody.</summary>
        internal const float FarthestM = 28f;
        /// <summary>Where a name begins, over the feet.</summary>
        internal const float OverFeetM = 2.05f;
        private const float NameLine = 22f, UnderLine = 16f, LineGap = 2f, MarkGap = 8f;
        private const float PickedSide = 10f, PickedEnd = 4f;
        private const float WidestName = 320f;
        /// <summary>A name that a panel took away, or sent up, comes back when it is this far from the panel. Else one at the edge would come and go in each frame.</summary>
        internal const float BackFrom = 8f;
        private const int MostUp = 2;
        internal const int Nowhere = -1;

        internal enum Form
        {
            Whole,
            /// <summary>Without the second line.</summary>
            NameOnly,
            /// <summary>There is no room for the name, and a mark is never left out.</summary>
            MarkOnly,
            None
        }

        /// <summary>The places that a label needs. Its foot is over the head of the person.</summary>
        internal readonly struct Wanted
        {
            public readonly Vector2 Foot;
            public readonly Vector2 Whole, NameOnly;
            public readonly bool HasMark;
            /// <summary>How many times it stood up in the last frame, or <see cref="Nowhere"/>.</summary>
            public readonly int Was;

            public Wanted(Vector2 foot, Vector2 whole, Vector2 nameOnly, bool hasMark, int was = Nowhere)
            {
                Was = was;
                Foot = foot;
                Whole = whole;
                NameOnly = nameOnly;
                HasMark = hasMark;
            }
        }

        private sealed class Label
        {
            public RectTransform Root, Mark;
            public Image Box;
            public Text Name, Under;
            public TacSimPersonLabel Is;
            public float NameWidth;
            public float UnderWidth;
            public int ShownDecimeters = -1;
            public float Metres;
            public Form Form;
            public int Up = Nowhere;
        }

        private readonly RectTransform _layer;
        private readonly Font _font;
        private readonly Dictionary<WorldInteractable, Label> _labels = new Dictionary<WorldInteractable, Label>();
        private readonly List<Label> _inView = new List<Label>();
        private readonly List<Wanted> _wanted = new List<Wanted>();

        /// <summary>In place of the camera: from a place in the world to a point of a screen of <see cref="ScreenForTests"/>.</summary>
        internal Func<Vector3, Vector3> ProjectForTests;
        internal Vector2 ScreenForTests = new Vector2(1600f, 900f);

        public TacSimPeopleMarks(Transform hud, Font font)
        {
            _font = font;
            _layer = TacSimBarParts.Box(hud, "PeopleMarks");
            TacSimBarParts.Place(_layer, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            // The names move in each frame, and the rest of the HUD need not be built again for that. The layer keeps its place
            // under all parts, and without a raycaster it takes no press.
            var canvas = _layer.gameObject.AddComponent<Canvas>();
            canvas.vertexColorAlwaysGammaSpace = true;
        }

        public bool IsShown => _layer.gameObject.activeSelf;

        /// <summary>Who is here now. Whoever is gone loses their label.</summary>
        public void Take(IReadOnlyList<TacSimPersonLabel> people)
        {
            var gone = _labels.Keys.Where(who => !people.Any(one => ReferenceEquals(one.Who, who))).ToList();
            foreach (var who in gone)
            {
                Destroy(_labels[who].Root.gameObject);
                _labels.Remove(who);
            }
            foreach (var one in people)
            {
                if (!_labels.TryGetValue(one.Who, out var label)) _labels.Add(one.Who, label = Make());
                Say(label, one);
            }
        }

        public void Clear() => Take(Array.Empty<TacSimPersonLabel>());

        public void Hide() => _layer.gameObject.SetActive(false);

        private static void Destroy(GameObject one)
        {
            if (Application.isPlaying) UnityEngine.Object.Destroy(one);
            else UnityEngine.Object.DestroyImmediate(one);
        }

        private Label Make()
        {
            var root = TacSimBarParts.Box(_layer, "Person");
            var middle = new Vector2(0.5f, 0.5f);
            root.anchorMin = root.anchorMax = middle;
            root.pivot = new Vector2(0.5f, 0f);
            var box = root.gameObject.AddComponent<Image>();
            TacSimUiTheme.ApplySlotChrome(box, TacSimPalette.PanelSolid);
            box.raycastTarget = false;
            var fill = TacSimPalette.PanelSolid;
            // As dark as 55% is on the board, over a room of the usual brightness.
            fill.a = TacSimPalette.LinearAlpha(fill, 0.55f, 0.35f);
            box.GetComponent<TacSimChrome>().Wear(new TacSimSkin(fill, TacSimPalette.Cyan));
            Text Words(int size, TacSimFace face, Color color)
            {
                var text = TacSimBarParts.Word(root, _font, string.Empty, size, FontStyle.Normal, TextAnchor.MiddleCenter, color);
                TacSimFonts.Wear(text, face);
                var shadow = text.gameObject.AddComponent<Shadow>();
                shadow.effectColor = new Color(0f, 0f, 0f, 0.8f);
                shadow.effectDistance = new Vector2(1f, -1f);
                return text;
            }
            var label = new Label
            {
                Root = root, Box = box, Mark = TacSimMarkBox.Make(root, _font),
                Name = Words(15, TacSimFace.Strong, TacSimPalette.Text), Under = Words(12, TacSimFace.Number, TacSimPalette.LogBody),
            };
            root.gameObject.SetActive(false);
            return label;
        }

        private static void Say(Label label, TacSimPersonLabel one)
        {
            var was = label.Is;
            label.Is = one;
            if (was.Who != null && was.Name == one.Name && was.Role == one.Role && was.Mark == one.Mark && was.IsPicked == one.IsPicked) return;
            label.Name.text = TacSimKitWords.Cut(one.Name, WidestName, words =>
            {
                label.Name.text = words;
                return Mathf.Ceil(label.Name.preferredWidth);
            });
            label.NameWidth = Mathf.Ceil(label.Name.preferredWidth);
            label.ShownDecimeters = -1;
            TacSimMarkBox.Show(label.Mark, one.Mark);
        }

        private static void SayFar(Label label, float metres)
        {
            label.Metres = metres;
            int decimeters = Mathf.RoundToInt(metres * 10f);
            if (decimeters == label.ShownDecimeters) return;
            label.ShownDecimeters = decimeters;
            label.Under.text = TacSimNearby.Joined(label.Is.Role, TacSimNearby.Far(decimeters / 10f));
            label.UnderWidth = Mathf.Ceil(label.Under.preferredWidth);
        }

        /// <summary>In each frame: puts the names over the heads.</summary>
        /// <param name="camera">Null hides them all.</param>
        /// <param name="feet">Where the player stands.</param>
        /// <param name="canvas">The size of the HUD.</param>
        /// <param name="covered">Where the panels and the windows are, from the middle of the screen.</param>
        public void Draw(Camera camera, Vector3 feet, Vector2 canvas, IReadOnlyList<Rect> covered = null)
        {
            bool sees = camera != null || ProjectForTests != null;
            _layer.gameObject.SetActive(sees);
            if (!sees) return;
            var screen = ProjectForTests != null ? ScreenForTests : new Vector2(Screen.width, Screen.height);
            _inView.Clear();
            foreach (var label in _labels.Values)
            {
                label.Form = Form.None;
                var who = label.Is.Who;
                if (who == null || !who.isActiveAndEnabled) continue;
                float metres = Vector3.Distance(feet, who.transform.position);
                if (metres > FarthestM) continue;
                var head = who.transform.position + Vector3.up * OverFeetM;
                var at = ProjectForTests != null ? ProjectForTests(head) : camera.WorldToScreenPoint(head);
                // Behind the camera, or beside the view.
                if (at.z <= 0.1f || at.x < 0f || at.x > screen.x || at.y < 0f || at.y > screen.y * 1.1f) continue;
                SayFar(label, metres);
                TacSimTacticalBrackets.ComputeCanvasPositionFromScreenPoint(at, screen.x, screen.y, canvas, 0f, out var foot, out _, out _);
                label.Root.anchoredPosition = foot;
                _inView.Add(label);
            }
            // Whom the player picked, then whoever has something for them, then the nearest.
            _inView.Sort((one, other) =>
                one.Is.IsPicked != other.Is.IsPicked ? (one.Is.IsPicked ? -1 : 1)
                : one.Is.Mark != TacSimMark.None != (other.Is.Mark != TacSimMark.None) ? (one.Is.Mark != TacSimMark.None ? -1 : 1)
                : one.Metres.CompareTo(other.Metres));
            _wanted.Clear();
            foreach (var label in _inView) _wanted.Add(WantedBy(label));
            var places = Arrange(_wanted, covered);
            for (int i = 0; i < _inView.Count; i++)
            {
                _inView[i].Up = places[i].Up;
                Stand(_inView[i], places[i].At, places[i].Form);
            }
            foreach (var label in _labels.Values)
            {
                if (label.Form != Form.None) continue;
                label.Up = Nowhere;
                label.Root.gameObject.SetActive(false);
            }
        }

        private static Wanted WantedBy(Label label)
        {
            bool hasMark = label.Is.Mark != TacSimMark.None;
            float side = label.Is.IsPicked ? 2f * PickedSide : 0f, ends = label.Is.IsPicked ? 2f * PickedEnd : 0f;
            float name = label.NameWidth + (hasMark ? TacSimMarkBox.Size + MarkGap : 0f);
            return new Wanted(label.Root.anchoredPosition, new Vector2(Mathf.Max(name, label.UnderWidth) + side, NameLine + LineGap + UnderLine + ends),
                new Vector2(name + side, NameLine + ends), hasMark, label.Up);
        }

        /// <summary>
        /// Where each label stands, so that none lies over another. The first of the list has its place, and each other one goes up by
        /// its own height, twice at most. Then it loses its second line, and in the end its name, but never its mark.
        /// Who stands behind a panel has no label at all, and takes no place from the others.
        /// </summary>
        /// <param name="covered">Where the panels and the windows are.</param>
        internal static List<(Rect At, Form Form, int Up)> Arrange(IReadOnlyList<Wanted> labels, IReadOnlyList<Rect> covered = null)
        {
            var places = new List<(Rect At, Form Form, int Up)>();
            foreach (var label in labels) places.Add(PlaceOf(label, places, covered ?? Array.Empty<Rect>()));
            return places;
        }

        private static (Rect At, Form Form, int Up) PlaceOf(Wanted label, List<(Rect At, Form Form, int Up)> places, IReadOnlyList<Rect> covered)
        {
            (Rect At, Form Form, int Up)? least = null;
            foreach (var (size, form) in new[]
            {
                (label.Whole, Form.Whole), (label.NameOnly, Form.NameOnly), (new Vector2(TacSimMarkBox.Size, TacSimMarkBox.Size), Form.MarkOnly),
            })
            {
                if (form == Form.MarkOnly && !label.HasMark) break;
                bool isFree = false;
                for (int up = 0; up <= MostUp; up++)
                {
                    var at = Over(label.Foot, size, up);
                    if (IsCovered(at, up == label.Was ? 0f : BackFrom, covered)) continue;
                    isFree = true;
                    if (!places.Exists(place => place.Form != Form.None && place.At.Overlaps(at))) return (at, form, up);
                    if (form == Form.MarkOnly) least ??= (at, form, up);
                }
                // The panel is in the way, and not another name.
                if (!isFree && form == Form.Whole) break;
            }
            return least ?? (default, Form.None, Nowhere);
        }

        /// <param name="margin">How far the panels have to be away.</param>
        private static bool IsCovered(Rect at, float margin, IReadOnlyList<Rect> covered)
        {
            var wide = new Rect(at.x - margin, at.y - margin, at.width + 2f * margin, at.height + 2f * margin);
            for (int i = 0; i < covered.Count; i++)
                if (covered[i].Overlaps(wide)) return true;
            return false;
        }

        private static Rect Over(Vector2 foot, Vector2 size, int up) => new Rect(foot.x - size.x * 0.5f, foot.y + up * (size.y + LineGap), size.x, size.y);

        private static void Stand(Label label, Rect at, Form form)
        {
            label.Form = form;
            if (form == Form.None) return;
            label.Root.gameObject.SetActive(true);
            // Whole units: a letter that stands between two pixels is blurred.
            label.Root.anchoredPosition = new Vector2(Mathf.Round(at.center.x), Mathf.Round(at.yMin));
            label.Root.sizeDelta = at.size;
            bool hasMark = label.Is.Mark != TacSimMark.None, hasName = form != Form.MarkOnly, isPicked = label.Is.IsPicked && hasName;
            label.Box.enabled = isPicked;
            label.Name.gameObject.SetActive(hasName);
            label.Under.gameObject.SetActive(form == Form.Whole);
            float top = isPicked ? PickedEnd : 0f;
            float name = (hasName ? label.NameWidth : 0f) + (hasMark ? TacSimMarkBox.Size + (hasName ? MarkGap : 0f) : 0f);
            float x = (at.width - name) * 0.5f;
            if (hasMark)
            {
                TacSimKitWords.Stand(label.Mark, x, top, TacSimMarkBox.Size, TacSimMarkBox.Size);
                x += TacSimMarkBox.Size + MarkGap;
            }
            TacSimKitWords.Stand(label.Name.rectTransform, x, top, label.NameWidth, NameLine);
            TacSimKitWords.Stand(label.Under.rectTransform, 0f, top + NameLine + LineGap, at.width, UnderLine);
        }

        // ---- For the tests ----------------------------------------------------------------------------------

        /// <summary>What stands on the screen: the name, the second line, and where it is from the middle of the screen.</summary>
        internal IEnumerable<(string Name, string Under, TacSimMark Mark, bool IsPicked, Rect At)> Shown => !IsShown
            ? Enumerable.Empty<(string, string, TacSimMark, bool, Rect)>()
            : _labels.Values.Where(label => label.Form != Form.None).Select(label => (
                label.Form == Form.MarkOnly ? string.Empty : label.Name.text, label.Form == Form.Whole ? label.Under.text : string.Empty, label.Is.Mark, label.Is.IsPicked,
                new Rect(label.Root.anchoredPosition - new Vector2(label.Root.sizeDelta.x * 0.5f, 0f), label.Root.sizeDelta)));
    }
}
