using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TacSim.Space;
using TacSim.World;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// The left side of the solar chart (board C): the pills, the square picture of the sky, its legend, and the lines under that. A press picks a
    /// body or a place, or opens the list of a dot that stands for several. A drag turns the picture and the wheel zooms, and both draw this side
    /// alone. It sends nothing.
    /// </summary>
    internal sealed class TacSimChartSky : ITacSimChartView
    {
        internal const string Routes = "routes", Rings = "rings", Tilt = "tilt", Out = "out", In = "in", ToStart = "reset", Refresh = "refresh";
        private const string ButtonName = "ChartSky_";
        internal const float Least = 0.7f, Most = 3f, Step = 0.25f;
        private const float WheelStep = 0.12f, TiltAtFirst = 38f, MostTilt = 65f, TurnPerUnit = 0.45f, TiltPerUnit = 0.35f;
        /// <summary>A press that moves farther than this is a drag, and picks nothing.</summary>
        internal const float PressSlack = 4f;

        // From the top of this side, which is that of the pills.
        internal const float PictureTop = 38f;
        private const float PillPad = 11f, PillGap = 6f, SignPill = 32f;
        private const float LegendGap = 10f, LegendLine = 18f, SignGap = 6f, EntryGap = 18f, UnderLegend = 8f, SayLine = 16f;

        private const float SunSize = 6f, PortSize = 4f, NoPortSize = 2.5f, HereSize = 3.5f, HereRing = 8f, PickRing = 9f, WideRing = 12f, RingWidth = 1.5f;
        private const int AheadDashes = 9;
        private const float ShipReach = 7f, ShortestFlight = 12f;
        private const float RouteDash = 3f, RouteGap = 5f, PickedWidth = 1.5f;
        private const int OrbitParts = 128;
        private const float ChevronWide = 8f, ChevronHigh = 4f, ChevronGap = 5f;

        private readonly RectTransform _root, _picture, _room, _namesLayer;
        private readonly Font _font;
        private readonly Action<Action<TacSimChartPick>> _pick;
        /// <summary>The picture, the marks behind the names, and the signs of the legend.</summary>
        private readonly TacSimChartLines _lines, _chevrons, _signLines;
        private readonly TacSimKitMenu _menu;
        private readonly Dictionary<string, TacSimLogButton> _pills = new Dictionary<string, TacSimLogButton>();
        private readonly TacSimChartImages _shapes, _signs;
        private readonly List<NamePlate> _plates = new List<NamePlate>();
        /// <summary>They measure words, and are never seen.</summary>
        private readonly Text _ofName, _ofSecond, _ofLine;
        private readonly Dictionary<(Text, string), float> _widths = new Dictionary<(Text, string), float>();
        private readonly List<Text> _legendWords = new List<Text>(), _says = new List<Text>();

        private bool _showsRoutes = true, _showsRings, _isTilted;
        private float _tilt, _turn, _zoom = 1f;
        /// <summary>In parts of the picture, up and to the right, as the frame takes it.</summary>
        private Vector2 _pan;

        private TacSimChartState _state;
        private float _size, _height, _scale;
        private List<TacSimChartDot> _shared = new List<TacSimChartDot>();
        private List<TacSimChartMark> _marks = new List<TacSimChartMark>();
        private List<TacSimChartName> _names = new List<TacSimChartName>();
        private TacSimChartShip _ship = new TacSimChartShip();
        /// <summary>What the rows of the open list pick.</summary>
        private readonly Dictionary<string, Action<TacSimChartPick>> _ways = new Dictionary<string, Action<TacSimChartPick>>();
        /// <summary>The body whose name the open list stands beside.</summary>
        private string _listOf;
        private Vector2 _pressedAt;
        private bool _hasMoved, _isStale;

        /// <param name="pick">Changes what is picked, and has the whole chart drawn.</param>
        /// <param name="refresh">Asks the server for the sky.</param>
        internal TacSimChartSky(RectTransform into, Font font, Action<Action<TacSimChartPick>> pick, Action refresh)
        {
            (_root, _font, _pick) = (into, font, pick);
            void Pill(string id, string words, Action press)
            {
                var button = new TacSimLogButton(_root, ButtonName + id, font, words, 13, FontStyle.Normal, TacSimLogButton.Look.Pill, TacSimKitPills.Radius);
                button.Button.onClick.AddListener(() => press());
                _pills.Add(id, button);
            }
            Pill(Routes, "Routes", () => Toggle(Routes));
            Pill(Rings, "Lag rings", () => Toggle(Rings));
            Pill(Tilt, "3D tilt", () => Toggle(Tilt));
            Pill(Out, "−", () => ZoomBy(-Step));
            Pill(In, '+'.ToString(), () => ZoomBy(Step));
            Pill(ToStart, "Reset", ResetView);
            Pill(Refresh, "Refresh", refresh);

            _picture = TacSimLogPanel.Framed(_root, "SkyPicture", 6f, TacSimPalette.PanelSolid, TacSimPalette.Hairline);
            _room = TacSimBarParts.Box(_picture, "SkyRoom");
            _room.gameObject.AddComponent<RectMask2D>();
            _lines = TacSimChartLines.Make(_room, "SkyLines");
            _shapes = new TacSimChartImages(TacSimBarParts.Box(_room, "SkyShapes"));
            _namesLayer = TacSimBarParts.Box(_room, "SkyNames");
            _chevrons = TacSimChartLines.Make(_room, "SkyChevrons");
            _signLines = TacSimChartLines.Make(_root, "SkyLegend");
            _signs = new TacSimChartImages((RectTransform)_signLines.transform);
            _ofName = Word(_namesLayer, 12, TacSimFace.Strong, TacSimBarParts.Clear);
            _ofSecond = Word(_namesLayer, 11, TacSimFace.Body, TacSimBarParts.Clear);
            _ofLine = Word(_namesLayer, 12, TacSimFace.Body, TacSimBarParts.Clear);

            var mouse = _picture.gameObject.AddComponent<TacSimChartMouse>();
            (mouse.Down, mouse.Click, mouse.Drag, mouse.Wheel, mouse.Frame) =
                (at => Press(PlaceOf(at)), at => Release(PlaceOf(at)), at => Move(PlaceOf(at), at.delta / _scale), at => Wheel(PlaceOf(at), at.scrollDelta.y), Follow);
            _menu = new TacSimKitMenu(_root, "ChartSkyList", font, id =>
            {
                if (_ways.TryGetValue(id, out var way)) _pick(way);
            }, countsAside: true);
        }

        internal bool IsTilted => _isTilted;
        internal float Zoom => _zoom;
        internal bool HasQuest { get; private set; }
        internal TacSimChartLines Lines => _lines;
        internal IReadOnlyList<TacSimChartDot> Shared => _shared;
        internal IReadOnlyList<TacSimChartName> Names => _names;
        internal IReadOnlyList<TacSimChartMark> Marks => _marks;
        internal TacSimKitMenu List => _menu;
        internal TacSimLogButton PillOf(string id) => _pills[id];
        /// <summary>The words of the legend, and the lines under it.</summary>
        internal IEnumerable<string> Legend => Shown(_legendWords);
        internal IEnumerable<string> Says => Shown(_says);

        private static IEnumerable<string> Shown(IEnumerable<Text> texts) => texts.Where(text => text.gameObject.activeSelf).Select(text => text.text);

        public string Words => string.Join("\n", _names.SelectMany(name => new[] { name.Mark.Opens ? $"{name.Mark.Name} (opens a list)" : name.Mark.Name, name.Mark.Second })
            .Concat(Legend).Concat(Says).Append(_menu.Shown).Where(line => !string.IsNullOrEmpty(line)));

        public void SetShown(bool on)
        {
            if (!on) _menu.Leave();
        }

        public bool Leaves() => _menu.Leave();

        /// <summary>The pills stay as they are while the client runs, and the view goes back.</summary>
        public void Reset()
        {
            _state = null;
            (_turn, _zoom, _pan) = (0f, 1f, Vector2.zero);
            DrawAgain();
        }

        // ---- The view -------------------------------------------------------------------------------------------

        internal void Toggle(string pill)
        {
            if (pill == Routes) _showsRoutes = !_showsRoutes;
            else if (pill == Rings) _showsRings = !_showsRings;
            else
            {
                _isTilted = !_isTilted;
                _tilt = _isTilted ? TiltAtFirst : 0f;
            }
            DrawAgain();
        }

        internal void ResetView()
        {
            (_isTilted, _tilt, _turn, _zoom, _pan) = (false, 0f, 0f, 1f, Vector2.zero);
            DrawAgain();
        }

        /// <summary>Zooms so that what is picked stays where it is, and that is "here" while nothing else is. When it is not in the picture its middle stays.</summary>
        internal void ZoomBy(float delta)
        {
            var picked = _shared.Find(dot => dot.IsPicked) ?? _shared.Find(dot => dot.IsHere);
            bool isIn = picked != null && picked.At.x >= 0f && picked.At.y >= 0f && picked.At.x <= _size && picked.At.y <= _size;
            ZoomBy(delta, isIn ? picked.At : new Vector2(_size, _size) / 2f);
        }

        /// <summary>
        /// Zooms about a point of the picture. The sky never leaves the picture: what was moved aside to look at the edge comes back on the way out.
        /// </summary>
        private void ZoomBy(float delta, Vector2 about)
        {
            float zoom = Mathf.Clamp(_zoom + delta, Least, Most);
            if (zoom == _zoom || _size <= 0f) return;
            var at = new Vector2(about.x / _size - 0.5f, 0.5f - about.y / _size);
            var pan = at - (at - _pan) * (zoom / _zoom);
            float most = Mathf.Max(0f, (zoom - 1f) / 2f);
            (_zoom, _pan) = (zoom, new Vector2(Mathf.Clamp(pan.x, -most, most), Mathf.Clamp(pan.y, -most, most)));
            DrawAgain();
        }

        /// <summary>The view has changed. An open list would stand beside another dot then. In the game ten moves of the mouse in a frame are one draw.</summary>
        private void DrawAgain()
        {
            _menu.Leave();
            _isStale = true;
            if (!Application.isPlaying) Follow();
        }

        private void Follow()
        {
            bool off = _state?.Hud != null && _state.Hud.WhyNothingGoes != null;
            if (_pills[Refresh].Off != off) _pills[Refresh].Off = off;
            if (_isStale) Draw();
        }

        // ---- The mouse ------------------------------------------------------------------------------------------

        /// <summary>From the upper left corner of the picture, to the right and down.</summary>
        private Vector2 PlaceOf(PointerEventData mouse)
        {
            RectTransformUtility.ScreenPointToLocalPointInRectangle(_picture, mouse.position, mouse.pressEventCamera, out var at);
            var rect = _picture.rect;
            return new Vector2(at.x - rect.xMin, rect.yMax - at.y);
        }

        internal void Press(Vector2 at) => (_pressedAt, _hasMoved) = (at, false);

        private void NoteMove(Vector2 at) => _hasMoved |= Vector2.Distance(at, _pressedAt) > PressSlack;

        /// <param name="by">How far the mouse went since the last frame, to the right and up.</param>
        internal void Move(Vector2 at, Vector2 by)
        {
            NoteMove(at);
            if (!_hasMoved) return;
            _turn = (_turn + by.x * TurnPerUnit) % 360f;
            if (_isTilted) _tilt = Mathf.Clamp(_tilt - by.y * TiltPerUnit, 0f, MostTilt);
            DrawAgain();
        }

        internal void Wheel(Vector2 at, float notches) => ZoomBy(notches * WheelStep, at);

        /// <summary>The mouse came up over the picture. The engine calls that a click, also after a drag.</summary>
        internal void Release(Vector2 at)
        {
            NoteMove(at);
            if (_hasMoved)
            {
                // The names can go to their first side again.
                _hasMoved = false;
                DrawAgain();
                return;
            }
            PressAt(at);
        }

        /// <summary>Picks what stands at this point of the picture, or opens its list.</summary>
        internal void PressAt(Vector2 at)
        {
            string key = TacSimChartNames.At(at, _names, _marks);
            var dot = key == null ? null : _shared.Find(one => one.Lead.Id == key);
            if (dot == null || _state?.Frame == null) return;
            if (Opens(dot)) Open(dot);
            else _pick(WayOf(dot.Lead));
        }

        /// <summary>What a press on this body alone picks: where the chart is of, its one place, or the body, whose card has the list of its places.</summary>
        private static Action<TacSimChartPick> WayOf(TacSimChartStar star)
        {
            if (star.IsHere) return pick => pick.PickHere();
            string id = star.Id;
            if (star.Places.Count != 1) return pick => pick.PickBody(id, whole: true);
            string venue = star.Places[0].Venue;
            return pick => pick.PickPort(venue);
        }

        /// <summary>More than one body, or one with several places. "Here" is one place, whatever else is on it: the ship lies there.</summary>
        private static bool Opens(TacSimChartDot dot) => dot.IsShared || !dot.IsHere && dot.Lead.Places.Count > 1;

        private void Open(TacSimChartDot dot)
        {
            _ways.Clear();
            _listOf = dot.Lead.Id;
            var rows = new List<TacSimKitChoice>();
            string on = null, head;
            var picked = _state.Pick;
            if (dot.IsShared)
            {
                head = $"{dot.Stars.Count} bodies share this dot";
                foreach (var star in dot.Stars)
                {
                    rows.Add(new TacSimKitChoice(star.Id, star.Name, star.IsHere ? HereWords.Substring(0, 1).ToLowerInvariant() + HereWords.Substring(1) : TacSimChartWords.Places(star.Ports, star.Sites)));
                    _ways[star.Id] = WayOf(star);
                    if (star.IsPicked || star.IsHere && picked?.Kind == TacSimChartPicks.Here) on = star.Id;
                }
            }
            else
            {
                head = $"{dot.Lead.Places.Count} places at {dot.Lead.Name}";
                foreach (var place in dot.Lead.Places.OrderBy(one => one.Route == null).ThenBy(one => one.IsSite))
                {
                    string venue = place.Venue, kind = place.IsSite ? "site" : "port";
                    rows.Add(new TacSimKitChoice(venue, place.Name, place.Route == null ? $"{kind} · no route" : kind));
                    _ways[venue] = pick => pick.PickPort(venue);
                }
                on = picked?.Port;
            }
            var within = new Rect(0f, PictureTop, _size, _size);
            var name = _names.Find(one => one.Mark.Key == dot.Lead.Id);
            var beside = name != null ? name.Box : new Rect(dot.At, Vector2.zero);
            beside.y += PictureTop;
            const float gap = 6f;
            _menu.Open(new Vector2(beside.xMax + gap, beside.y), within, head, rows, on);
            // It covers its own name only where it has room nowhere beside it.
            var size = _menu.Root.sizeDelta;
            foreach (var at in new[] { new Vector2(beside.xMax + gap, beside.y), new Vector2(beside.x, beside.yMax + gap), new Vector2(beside.x, beside.y - gap - size.y), new Vector2(beside.x - gap - size.x, beside.y) })
            {
                var box = new Rect(Mathf.Max(within.xMin, Mathf.Min(at.x, within.xMax - size.x)), Mathf.Max(within.yMin, Mathf.Min(at.y, within.yMax - size.y)), size.x, size.y);
                if (box.Overlaps(beside)) continue;
                _menu.Stand(box.x, box.y, size);
                break;
            }
        }

        // ---- Drawing --------------------------------------------------------------------------------------------

        public void Draw(TacSimChartState state, Vector2 size)
        {
            // A list of the last chart can hold a place that is not in this one.
            if (_state != null && _state.Frame != state.Frame) _menu.Leave();
            bool isOther = _size != size.x;
            (_state, _size, _height) = (state, size.x, size.y);
            _isStale = true;
            Follow();
            if (!isOther || !_menu.IsOpen) return;
            // In a window of another size its dot has moved, and in a larger one it can stand for one body alone.
            if (_shared.Find(dot => dot.Lead.Id == _listOf) is { } open && Opens(open)) Open(open);
            else _menu.Leave();
        }

        private void Draw()
        {
            _isStale = false;
            var canvas = _root.GetComponentInParent<Canvas>();
            float scale = canvas != null && canvas.rootCanvas.scaleFactor > 0.01f ? canvas.rootCanvas.scaleFactor : 1f;
            if (scale != _scale)
            {
                // The letters stand on whole pixels, so their widths go by the scale. And the engine draws a text anew for new words or a new box
                // alone: at another scale the old letters would only be made larger.
                _widths.Clear();
                foreach (var text in _root.GetComponentsInChildren<Text>()) text.SetVerticesDirty();
            }
            _scale = scale;
            LayOutPills();
            TacSimPanelColumn.Stand(_picture, 0f, PictureTop, _size, _size);
            // The mask cuts off what lies outside, and leaves the line of the frame. What is in it is as large as the picture, so that all places count from its corner.
            TacSimPanelColumn.Stand(_room, 1f, 1f, _size - 2f, _size - 2f);
            foreach (var layer in new[] { (RectTransform)_lines.transform, _shapes.Into, _namesLayer, (RectTransform)_chevrons.transform }) TacSimPanelColumn.Stand(layer, -1f, -1f, _size, _size);
            var frame = _state?.Frame;
            _shapes.Begin();
            _signs.Begin();
            TacSimPanelColumn.Stand(_signs.Into, 0f, 0f, _size, _height);
            HasQuest = false;
            if (frame == null)
            {
                (_shared, _marks, _names, _ship) = (new List<TacSimChartDot>(), new List<TacSimChartMark>(), new List<TacSimChartName>(), new TacSimChartShip());
                _lines.Show(Array.Empty<TacSimChartLines.Line>());
            }
            else
            {
                _ship = TacSimChartShip.Of(_state.Trade, frame, Time.unscaledTime, TacSimOwnTime.Now);
                _shared = TacSimChartNames.Share(Stars(frame));
                DrawSky(frame);
            }
            _shapes.End();
            WriteNames();
            WriteUnder(frame);
            _signs.End();
        }

        private void LayOutPills()
        {
            float x = 0f, right = _size;
            foreach (var (id, on) in new[] { (Routes, _showsRoutes), (Rings, _showsRings), (Tilt, _isTilted) })
            {
                var pill = _pills[id];
                if (pill.IsOn != on) pill.IsOn = on;
                float wide = pill.WordWidth + 2f * PillPad;
                TacSimPanelColumn.Stand(pill.Root, x, 0f, wide, TacSimKitPills.Height);
                x += wide + PillGap;
            }
            foreach (string id in new[] { Refresh, ToStart, In, Out })
            {
                var pill = _pills[id];
                float wide = id == In || id == Out ? SignPill : pill.WordWidth + 2f * PillPad;
                TacSimPanelColumn.Stand(pill.Root, right - wide, 0f, wide, TacSimKitPills.Height);
                right -= wide + PillGap;
            }
        }

        private Vector2 InPicture(Vector2 uv) => new Vector2(uv.x * _size, (1f - uv.y) * _size);
        private Vector2 PlaceOf(TacSimSolarChartFrame frame, SolarChartBody body, out Vector2 foot)
        {
            var at = InPicture(frame.ProjectBodyToUv(body, _zoom, _pan, _tilt, _turn, out foot));
            foot = InPicture(foot);
            return at;
        }

        private IEnumerable<TacSimChartStar> Stars(TacSimSolarChartFrame frame)
        {
            string here = frame.PrimaryBodyId(frame.FindHereBody()?.Id);
            bool Is(string one, string other) => one != null && string.Equals(one, other, StringComparison.OrdinalIgnoreCase);
            foreach (var body in frame.Bodies)
            {
                if (!string.IsNullOrEmpty(body.ParentId)) continue;
                yield return new TacSimChartStar
                {
                    Id = body.Id, Name = frame.NameOf(body.Id), At = PlaceOf(frame, body, out _), FromSun = body.RadiusAu, Places = frame.PlacesAt(body.Id),
                    IsHere = Is(here, body.Id), IsQuest = Is(_state.QuestBody, body.Id), IsPicked = Is(_state.Pick?.RingBody, body.Id), IsAhead = _ship.IsUnderWay && Is(_ship.To, body.Id),
                };
            }
        }

        private void DrawSky(TacSimSolarChartFrame frame)
        {
            var lines = new List<TacSimChartLines.Line>();
            foreach (var body in frame.Bodies)
                if (string.IsNullOrEmpty(body.ParentId) && body.RadiusAu > 0.01)
                    lines.Add(new TacSimChartLines.Line(Enumerable.Range(0, OrbitParts + 1).Select(i => InPicture(frame.ProjectEclipticToUv(body.RadiusAu, i % OrbitParts * 360.0 / OrbitParts, 0.0, _zoom, _pan, _tilt, _turn, out _))).ToArray(),
                        TacSimPalette.Raised(0.10f), 1f));
            if (_showsRings)
                foreach (int minutes in TacSimSolarChartFrame.LagRingMinutes)
                    lines.Add(new TacSimChartLines.Line(frame.ComputeLagRingUv(minutes, _zoom, _pan, _tilt, _turn).Select(InPicture).ToArray(), TacSimPalette.Track, 1f, 4f, 4f));

            var sun = InPicture(frame.ProjectEclipticToUv(0.0, 0.0, 0.0, _zoom, _pan, _tilt, _turn, out _));
            var dots = new List<TacSimChartLines.Line> { TacSimChartLines.Line.Dot(sun, SunSize, TacSimPalette.TextSecondary) };
            _marks = new List<TacSimChartMark> { new TacSimChartMark { At = sun, Reach = SunSize } };
            foreach (var dot in _shared)
            {
                if (_isTilted)
                {
                    PlaceOf(frame, frame.FindBody(dot.Lead.Id), out var foot);
                    if (Vector2.Distance(foot, dot.At) > 1.5f)
                    {
                        lines.Add(new TacSimChartLines.Line(new[] { foot, dot.At }, TacSimPalette.Raised(0.14f), 1f));
                        dots.Add(TacSimChartLines.Line.Dot(foot, 2f, TacSimPalette.Raised(0.14f)));
                    }
                }
                _marks.Add(DrawDot(dot, dots));
            }
            HasQuest = _shared.Exists(dot => dot.IsQuest);

            var arrow = _ship.IsUnderWay ? DrawFlight(lines) : null;
            if (arrow != null) _marks.Add(arrow);
            // A route begins where the chart is of, and a ship under way is not there.
            if (_showsRoutes && _ship.Here != TacSimChartShip.Heres.Nobody && !_ship.IsUnderWay) DrawRoutes(frame, lines);
            lines.AddRange(dots);
            _lines.Show(lines);

            _names = TacSimChartNames.Place(_marks, _size, WidthOf, SideBefore());
            foreach (var mark in _marks.Where(one => one.HasDiamond))
            {
                var place = TacSimChartNames.DiamondOf(mark, _names.Find(name => name.Mark == mark)?.Side);
                _shapes.Put(TacSimBarParts.Of(TacSimBarParts.Shape.Diamond), place.center, new Vector2(12f, 12f), TacSimPalette.Amber);
            }
        }

        /// <summary>While the picture is turned a name stays at its side as long as that is free. Else it would jump there and back.</summary>
        private Func<string, TacSimChartSide?> SideBefore()
        {
            if (!_hasMoved) return null;
            var before = _names.Where(name => name.Mark.Key != null).ToDictionary(name => name.Mark.Key, name => name.Side);
            return key => key != null && before.TryGetValue(key, out var side) ? side : (TacSimChartSide?)null;
        }

        private TacSimChartMark DrawDot(TacSimChartDot dot, List<TacSimChartLines.Line> into)
        {
            float reach;
            if (dot.IsHere && _ship.Here != TacSimChartShip.Heres.Nobody)
            {
                PutHere(into, dot.At, HereRing, HereSize);
                reach = HereRing;
            }
            else reach = PutBody(into, dot.At, dot.Ports > 0);
            if (dot.IsAhead)
            {
                into.Add(TacSimChartLines.Line.Ring(dot.At, PickRing, TacSimPalette.Cyan, RingWidth, AheadDashes));
                reach = PickRing;
            }
            if (dot.IsPicked) into.Add(TacSimChartLines.Line.Ring(dot.At, reach = reach > PortSize ? WideRing : PickRing, TacSimPalette.Cyan, RingWidth));
            bool hasRing = reach > PortSize;
            var (rank, keeps) = TacSimChartNames.RankOf(dot);
            return new TacSimChartMark
            {
                Key = dot.Lead.Id, At = dot.At, Reach = reach + (hasRing ? RingWidth / 2f : 0f), Gap = hasRing ? Mathf.Max(11f, reach + TacSimChartNames.FromRing) : TacSimChartNames.FromDot,
                Name = dot.Lead.Name, Second = SecondOf(dot), Opens = Opens(dot), HasDiamond = dot.IsQuest, Rank = rank, Keeps = keeps, FromSun = dot.Lead.FromSun,
            };
        }

        private static float PutBody(List<TacSimChartLines.Line> into, Vector2 at, bool hasPort)
        {
            float radius = hasPort ? PortSize : NoPortSize;
            into.Add(TacSimChartLines.Line.Dot(at, radius, hasPort ? TacSimPalette.Text : TacSimPalette.TextOff));
            return radius;
        }

        private static void PutHere(List<TacSimChartLines.Line> into, Vector2 at, float ring, float dot)
        {
            into.Add(TacSimChartLines.Line.Ring(at, ring, TacSimPalette.Cyan, RingWidth));
            into.Add(TacSimChartLines.Line.Dot(at, dot, TacSimPalette.Cyan));
        }

        private string HereWords => _ship.Here switch
        {
            TacSimChartShip.Heres.You => "You are here",
            TacSimChartShip.Heres.Ship => "The ship lies here",
            _ => "The chart starts here",
        };

        /// <summary>The line under the name of a dot: what the player looks for there, or else how much there is. Null for a body with nothing.</summary>
        private string SecondOf(TacSimChartDot dot)
        {
            if (dot.IsAhead && _ship.Ahead.Length > 0) return $"{_ship.Ahead}, the {_ship.AheadKind} ahead";
            if (dot.IsHere) return dot.Ports > 1 && _ship.Here != TacSimChartShip.Heres.Nobody ? $"{HereWords} · {dot.Ports} ports" : HereWords;
            var places = dot.Stars.SelectMany(star => star.Places).ToList();
            var picked = dot.IsPicked ? places.Find(place => place.Venue == _state.Pick.Port) : null;
            if (picked != null) return places.Count > 1 ? $"{picked.Name} · {places.Count - 1} more" : picked.Name;
            return places.Count == 0 ? null : places.Count == 1 && !places[0].IsSite ? places[0].Name : TacSimChartWords.Places(dot.Ports, dot.Sites);
        }

        // ---- Routes, and the way of the ship ------------------------------------------------------------------------

        /// <summary>The dot of a body or of its planet. A line ends at a dot, also where the body lies a little beside it.</summary>
        private TacSimChartDot DotOf(string body) => body == null ? null : _shared.Find(dot => dot.Stars.Exists(star => string.Equals(star.Id, body, StringComparison.OrdinalIgnoreCase)));

        private void DrawRoutes(TacSimSolarChartFrame frame, List<TacSimChartLines.Line> lines)
        {
            var picked = _state.Pick?.Place?.Route;
            var drawn = new HashSet<(TacSimChartDot, TacSimChartDot)>();
            void Legs(SolarChartRoute route, Color ink, float width, float dash)
            {
                foreach (var leg in route.Legs)
                {
                    TacSimChartDot from = DotOf(frame.PrimaryBodyId(leg.From)), to = DotOf(frame.PrimaryBodyId(leg.To));
                    if (from != null && to != null && from != to && drawn.Add((from, to))) lines.Add(new TacSimChartLines.Line(new[] { from.At, to.At }, ink, width, dash, dash > 0f ? RouteGap : 0f));
                }
            }
            // The picked one first, since a leg that is part of two routes is drawn once.
            if (picked != null) Legs(picked, TacSimPalette.Cyan, PickedWidth, 0f);
            foreach (var route in frame.Routes)
                if (route != picked) Legs(route, TacSimPalette.QuietRule, 1f, RouteDash);
        }

        /// <summary>
        /// The straight way of the ship, whole as far as it has flown. Without one of its ends, or between two bodies on one dot, there is only the
        /// line under the picture.
        /// </summary>
        private TacSimChartMark DrawFlight(List<TacSimChartLines.Line> lines)
        {
            TacSimChartDot from = DotOf(_ship.From), to = DotOf(_ship.To);
            if (from == null || to == null || Vector2.Distance(from.At, to.At) < ShortestFlight) return null;
            var at = Vector2.Lerp(from.At, to.At, _ship.Part);
            if (_showsRoutes)
            {
                lines.Add(new TacSimChartLines.Line(new[] { at, to.At }, TacSimPalette.QuietRule, 1f, RouteDash, RouteGap));
                lines.Add(new TacSimChartLines.Line(new[] { from.At, at }, TacSimPalette.Cyan, PickedWidth));
            }
            var way = to.At - from.At;
            _shapes.Put(TacSimChartArrow.Shape, at, TacSimChartArrow.Size, Color.white, Mathf.Atan2(-way.y, way.x) * Mathf.Rad2Deg - 90f);
            return new TacSimChartMark { Key = TacSimChartNames.Ship, At = at, Reach = ShipReach, Gap = 11f, Name = _ship.Name, Second = _ship.Left, Rank = 1, Keeps = true, FromSun = -1.0 };
        }

        // ---- Names ----------------------------------------------------------------------------------------------

        private sealed class NamePlate
        {
            public RectTransform Root;
            public Text Name, Second;
        }

        private Text Word(Transform into, int size, TacSimFace face, Color ink)
        {
            var text = TacSimBarParts.Word(into, _font, string.Empty, size, face == TacSimFace.Strong ? FontStyle.Bold : FontStyle.Normal, TextAnchor.MiddleLeft, ink);
            TacSimFonts.Wear(text, face);
            TacSimKitWords.OpenLines(text);
            return text;
        }

        private float WidthOf(Text like, string words)
        {
            if (string.IsNullOrEmpty(words)) return 0f;
            if (_widths.TryGetValue((like, words), out float wide)) return wide;
            like.text = words;
            wide = Mathf.Ceil(like.preferredWidth);
            like.text = string.Empty;
            return _widths[(like, words)] = wide;
        }

        private float WidthOf(TacSimChartMark mark) => Mathf.Max(WidthOf(_ofName, mark.Name) + (mark.Opens ? ChevronGap + ChevronWide : 0f), WidthOf(_ofSecond, mark.Second));

        private void WriteNames()
        {
            while (_plates.Count < _names.Count)
            {
                var root = TacSimLogPanel.Framed(_namesLayer, "SkyName", 2f, TacSimPalette.PanelSolid, TacSimBarParts.Clear);
                root.GetComponent<Image>().raycastTarget = false;
                _plates.Add(new NamePlate
                {
                    Root = root, Name = Word(root, 12, TacSimFace.Strong, TacSimPalette.TextSecondary), Second = Word(root, 11, TacSimFace.Body, TacSimPalette.TextMuted),
                });
            }
            var chevrons = new List<TacSimChartLines.Line>();
            for (int i = 0; i < _plates.Count; i++)
            {
                var plate = _plates[i];
                TacSimKitWords.Switch(plate.Root, i < _names.Count);
                if (i >= _names.Count) continue;
                var name = _names[i];
                var mark = name.Mark;
                TacSimPanelColumn.Stand(plate.Root, name.Box.x, name.Box.y, name.Box.width, name.Box.height);
                var dot = _shared.Find(one => one.Lead.Id == mark.Key);
                bool isPicked = dot == null || dot.IsPicked, isHere = dot != null && dot.IsHere && _ship.Here != TacSimChartShip.Heres.Nobody;
                Color ink = TacSimPalette.TextSecondary, under = TacSimPalette.TextMuted;
                if (isHere) ink = TacSimPalette.Text;
                if (isPicked) (ink, under) = (TacSimPalette.Cyan, TacSimPalette.CyanLight);
                Write(plate.Name, mark.Name, ink);
                Write(plate.Second, mark.Second ?? string.Empty, under);
                float wide = WidthOf(_ofName, mark.Name);
                TacSimPanelColumn.Stand(plate.Name.rectTransform, TacSimChartNames.PlatePad, 0f, wide, TacSimChartNames.NameLine);
                TacSimPanelColumn.Stand(plate.Second.rectTransform, TacSimChartNames.PlatePad, TacSimChartNames.NameLine, name.Box.width - 2f * TacSimChartNames.PlatePad, TacSimChartNames.SecondLine);
                if (!mark.Opens) continue;
                var at = new Vector2(name.Box.x + TacSimChartNames.PlatePad + wide + ChevronGap, name.Box.y + (TacSimChartNames.NameLine - ChevronHigh) / 2f + 0.5f);
                chevrons.Add(new TacSimChartLines.Line(new[] { at, at + new Vector2(ChevronWide / 2f, ChevronHigh), at + new Vector2(ChevronWide, 0f) }, TacSimPalette.TextMuted, 1.5f));
            }
            _chevrons.Show(chevrons);
        }

        private static void Write(Text text, string words, Color ink)
        {
            if (text.text != words) text.text = words;
            if (!text.color.Equals(ink)) text.color = ink;
        }

        // ---- The legend, and the lines under it -----------------------------------------------------------------

        private bool IsIn(Vector2 at) => at.x >= 0f && at.y >= 0f && at.x <= _size && at.y <= _size;

        /// <summary>The signs that are in the picture now, with the width of each and how it is drawn.</summary>
        private IEnumerable<(string Words, float Wide, Action<Vector2> Sign)> Entries(List<TacSimChartLines.Line> signs)
        {
            void Way(Vector2 at, Color ink, float width, float dash)
            {
                var half = new Vector2(11f, 0f);
                signs.Add(new TacSimChartLines.Line(new[] { at - half, at + half }, ink, width, dash, dash > 0f ? RouteGap : 0f));
            }
            bool Any(Func<TacSimChartDot, bool> has) => _shared.Exists(dot => IsIn(dot.At) && has(dot));
            bool hasHere = _ship.Here != TacSimChartShip.Heres.Nobody;
            if (_marks.Exists(mark => mark.Key == TacSimChartNames.Ship && IsIn(mark.At))) yield return ("The ship", 12f, at => _signs.Put(TacSimChartArrow.Shape, at, TacSimChartArrow.Size, Color.white));
            if (hasHere && Any(dot => dot.IsHere))
                yield return (HereWords, 18f, at => PutHere(signs, at, 7f, 3f));
            if (Any(dot => dot.IsAhead))
                yield return ($"The {_ship.AheadKind} ahead", 20f, at =>
                {
                    signs.Add(TacSimChartLines.Line.Ring(at, 8f, TacSimPalette.Cyan, RingWidth, AheadDashes));
                    PutBody(signs, at, _shared.Exists(dot => dot.IsAhead && dot.Ports > 0));
                });
            if (Any(dot => dot.Ports > 0 && !(dot.IsHere && hasHere))) yield return ("Has a port", 10f, at => PutBody(signs, at, true));
            if (Any(dot => dot.Ports == 0 && !(dot.IsHere && hasHere))) yield return ("No port", 8f, at => PutBody(signs, at, false));
            bool HasWay(bool isWhole) => _lines.Lines.Any(line => line.Points.Length == 2 && line.IsWhole == isWhole && line.Ink.Equals(isWhole ? TacSimPalette.Cyan : TacSimPalette.QuietRule));
            if (_ship.IsUnderWay && HasWay(true)) yield return ("Flown so far", 22f, at => Way(at, TacSimPalette.Cyan, PickedWidth, 0f));
            if (Any(dot => dot.IsQuest)) yield return ("The quest’s place", 11f, at => _signs.Put(TacSimBarParts.Of(TacSimBarParts.Shape.Diamond), at, new Vector2(12f, 12f), TacSimPalette.Amber));
            if (_ship.IsUnderWay) yield break;
            if (HasWay(false)) yield return ("A route from here", 22f, at => Way(at, TacSimPalette.QuietRule, 1f, RouteDash));
            else if (HasWay(true)) yield return ("The route there", 22f, at => Way(at, TacSimPalette.Cyan, PickedWidth, 0f));
        }

        /// <summary>The lines that hold now, at most so many. What the ship does stands first, and how the picture is drawn goes first.</summary>
        private List<string> SaysOf(TacSimSolarChartFrame frame, int room)
        {
            var says = new List<string>();
            if (_ship.IsUnderWay) says.Add(_ship.Says);
            else if (_state.IsOnPad && _ship.Here != TacSimChartShip.Heres.Nobody) says.Add(TacSimChartSkyWords.OnPad(frame));
            if (TacSimChartSkyWords.Shared(_shared.Where(dot => IsIn(dot.At)).ToList(), words => WidthOf(_ofLine, words) <= _size) is { } shared) says.Add(shared);
            string scale = TacSimChartSkyWords.Scale(frame.ScaleR0Au, _isTilted);
            says.Add(scale);
            if (_showsRings) says.Add(TacSimChartSkyWords.Rings(TacSimSolarChartFrame.LagRingMinutes, TacSimIcRate.Now, _ship.Here == TacSimChartShip.Heres.Nobody ? frame.NameOf(frame.PrimaryBodyId(frame.FindHereBody()?.Id)) : null));
            if (says.Count > room) says.Remove(scale);
            return says.Take(Mathf.Max(0, room)).ToList();
        }

        private void WriteUnder(TacSimSolarChartFrame frame)
        {
            float x = 0f, y = PictureTop + _size + LegendGap;
            int used = 0;
            var signs = new List<TacSimChartLines.Line>();
            if (frame != null)
                foreach (var (words, wide, sign) in Entries(signs).ToList())
                {
                    if (used == _legendWords.Count) _legendWords.Add(Word(_root, 12, TacSimFace.Body, TacSimPalette.TextMuted));
                    var text = _legendWords[used++];
                    Write(text, words, TacSimPalette.TextMuted);
                    float all = wide + SignGap + WidthOf(_ofLine, words);
                    if (x > 0f && x + all > _size) (x, y) = (0f, y + LegendLine);
                    // Their middle on a whole pixel, as a line of one pixel is then.
                    sign(new Vector2(x + wide / 2f, y + LegendLine / 2f));
                    TacSimPanelColumn.Stand(text.rectTransform, x + wide + SignGap, y, all - wide - SignGap, LegendLine);
                    x += all + EntryGap;
                }
            _signLines.Show(signs);
            for (int i = used; i < _legendWords.Count; i++) TacSimKitWords.Switch(_legendWords[i], false);
            for (int i = 0; i < used; i++) TacSimKitWords.Switch(_legendWords[i], true);

            y += LegendLine + UnderLegend;
            var says = frame == null ? new List<string>() : SaysOf(frame, Mathf.FloorToInt((_height - y) / SayLine));
            for (int i = 0; i < Mathf.Max(says.Count, _says.Count); i++)
            {
                if (i == _says.Count) _says.Add(Word(_root, 12, TacSimFace.Body, TacSimPalette.TextMuted));
                TacSimKitWords.Switch(_says[i], i < says.Count);
                if (i >= says.Count) continue;
                bool isFlight = i == 0 && _ship.IsUnderWay;
                _says[i].fontSize = isFlight ? 13 : 12;
                Write(_says[i], says[i], isFlight ? TacSimPalette.Text : TacSimPalette.TextMuted);
                TacSimPanelColumn.Stand(_says[i].rectTransform, 0f, y + i * SayLine, _size, SayLine);
            }
        }
    }
}
