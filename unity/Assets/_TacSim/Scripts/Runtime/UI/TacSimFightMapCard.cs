using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// The map of a fight in the left column: the ground as the server told it, 500 m or 1 km around the machine or all of it, with the named places, the zone, the way to
    /// the goal, the contacts and the reach of the sight. A press on a contact locks it, on a place or on free ground it drives there. While no ground has come, the
    /// card says so and has none of the one that the view draws in the meantime.
    /// </summary>
    internal sealed class TacSimFightMapCard : ITacSimGroundPart
    {
        internal const string SizesName = "FightMapSize", Near = "near", Far = "far", All = "all", OwnKey = "own", ZoneKey = "zone", GoalKey = "goal", NotLoaded = "not loaded", NoSight = "no sight";
        private const float NearM = 500f, FarM = 1_000f, Pad = 14f, FootHeight = 40f, LowFoot = 22f, FootLine = 17f, SizesWidth = 224f, NorthWidth = 24f, MoreWidth = 56f;
        /// <summary>With the log opened the card is lower than this, and the names of the places give their room to the picture.</summary>
        private const float LeastWithNames = 300f;
        /// <summary>Where the machine drives to, when that is no named place.</summary>
        internal static readonly TacSimGroundMark GoalMark = new TacSimGroundMark(TacSimGroundSign.Pocket);

        private readonly TacSimFight _fight;
        private readonly TacSimGroundMap _map;
        private readonly CanvasGroup _old;
        private readonly Text _title, _north, _nothing, _under;
        private readonly Text[] _names;
        private readonly TacSimKitSegments _sizes;
        private (int X, int Y)? _over;
        private float _wide, _foot;
        private (Vector2 At, float Heading) _turned;
        private string _size = Far;

        internal TacSimFightMapCard(TacSimFight fight, RectTransform into, Font font)
        {
            _fight = fight;
            _map = new TacSimGroundMap(into, font);
            _old = _map.Picture.gameObject.AddComponent<CanvasGroup>();
            Text Word(Transform on, int size, TacSimFace face, Color ink, TextAnchor align = TextAnchor.MiddleLeft)
            {
                var text = TacSimBarParts.Word(on, font, string.Empty, size, TacSimFonts.IsBold(face) ? FontStyle.Bold : FontStyle.Normal, align, ink);
                TacSimFonts.Wear(text, face);
                return text;
            }
            _title = Word(_map.Head, 11, TacSimFace.Label, TacSimPalette.TextMuted);
            _north = Word(_map.Head, 11, TacSimFace.Label, TacSimPalette.TextMuted, TextAnchor.MiddleRight);
            _north.text = "N ↑";
            _sizes = new TacSimKitSegments(_map.Head, SizesName, font, size =>
            {
                _size = size;
                _fight.Touch();
            }, shares: true);
            _names = new[] { Word(_map.Foot, 12, TacSimFace.Body, TacSimPalette.TextMuted), Word(_map.Foot, 12, TacSimFace.Body, TacSimPalette.TextMuted) };
            _under = Word(_map.Foot, 12, TacSimFace.Body, TacSimPalette.Text);
            _nothing = Word(_map.Root, 13, TacSimFace.Body, TacSimPalette.TextSecondary, TextAnchor.MiddleCenter);

            _map.PressThing = Press;
            _map.OnCell += (x, y) => _fight.TakesVerb($"drive {x},{y}");
            _map.OnOver += cell =>
            {
                if (_over == cell) return;
                _over = cell;
                DrawFoot();
            };
            _map.OnThing += _fight.Point;
            _fight.OnPointed += () =>
            {
                if (!_map.Root.gameObject.activeInHierarchy || Ground == null) return;
                DrawPicture();
                DrawFoot();
            };
        }

        internal TacSimGroundMap Map => _map;
        private TacSimFightFrame Frame => _fight.Frame;
        private TacSimFightMapData Ground => _fight.Ground;

        /// <summary>
        /// A press on a mark is for what it marks, as a press in the view is: the same act, with its reason on the line of alerts when it is off. One on the own machine
        /// and on the lock does nothing, and never drives to the ground under it.
        /// </summary>
        private bool Press(string key)
        {
            if (Frame == null || key == OwnKey) return true;
            if (Frame.Contacts.FirstOrDefault(one => one.Id == key) is { } contact)
            {
                if (contact.Id != Frame.LockId) _fight.TakesVerb($"lock {contact.Name}");
                return true;
            }
            if (Ground?.Places.Any(place => place.Letter == key) != true) return false;
            _fight.TakesVerb($"drive {key}");
            return true;
        }

        // ---- What stands on it -------------------------------------------------------------------------------

        /// <summary>`Proving ground`, from the name that the server has for it.</summary>
        internal static string NameOf(string surface)
        {
            string name = TacSimFightWords.Inside((surface ?? string.Empty).Split('.').Last());
            return name.Length == 0 ? "Map" : char.ToUpperInvariant(name[0]) + name.Substring(1);
        }

        /// <summary>What the picture shows: so many meters around the machine, or the whole of what is loaded as a square.</summary>
        internal static Rect ViewOf(TacSimFightMapData ground, string size, Vector2? own)
        {
            var (middle, side) = size == All ? (ground.Shown.center, Mathf.Max(ground.Shown.width, ground.Shown.height)) : (own ?? ground.Shown.center, size == Near ? NearM : FarM);
            return new Rect(middle.x - side / 2f, middle.y - side / 2f, side, side);
        }

        private static string Distance(Vector2? own, Vector2 to)
        {
            if (!(own is { } at)) return null;
            float meters = Vector2.Distance(at, to);
            return meters >= 1_000f ? string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:0.0} km", meters / 1_000f) : $"{Mathf.RoundToInt(meters)} m";
        }

        private static string Join(params string[] parts) => string.Join(" · ", parts.Where(part => !string.IsNullOrEmpty(part)));

        /// <summary>
        /// All of them, the first names first: the machine, the lock, the zone and the goal, the places, and then the contacts. A friend and a wreck outside the picture
        /// are not there, all others stand at its edge with their distance.
        /// </summary>
        internal static List<TacSimMapThing> Things(TacSimFightFrame frame, TacSimFightMapData ground, IReadOnlyList<TacSimFightFrame.Contact> contacts, Vector2? own, float? heading)
        {
            var things = new List<TacSimMapThing>();
            if (own is { } at) things.Add(new TacSimMapThing { Key = OwnKey, Meters = at, Heading = heading ?? 0f, Rank = 0 });
            foreach (var place in ground.Places)
                things.Add(new TacSimMapThing { Key = place.Letter, Meters = place.At, Pill = place.Letter, IsLit = frame.Goal == place.Cell, NameAtEdge = Join(place.Letter, Distance(own, place.At)), Rank = frame.Goal == place.Cell || frame.Objective?.Cell == place.Cell ? 2 : 3, Keeps = frame.Objective?.Cell == place.Cell });
            if (frame.Objective is { } zone && ground.On(zone.Cell) == null)
            {
                var middle = TacSimFightMapData.Middle(zone.Cell);
                things.Add(new TacSimMapThing { Key = ZoneKey, Meters = middle, Name = "zone", NameAtEdge = Join("zone", Distance(own, middle)), Rank = 2, Keeps = true });
            }
            if (frame.Goal is { } goal && ground.On(goal) == null)
            {
                var to = TacSimFightMapData.Middle(goal);
                things.Add(new TacSimMapThing { Key = GoalKey, Meters = to, Mark = GoalMark, Name = "goal", NameAtEdge = Join("goal", Distance(own, to)), Rank = 2 });
            }
            foreach (var one in contacts)
                if (one.At is { } there)
                    things.Add(new TacSimMapThing
                    {
                        Key = one.Id, Meters = there, Contact = TacSimContactMarks.Of(one), Name = one.Name, NameAtEdge = Join(one.Name, one.RangeM is { } range ? $"{range} m" : Distance(own, there)),
                        Rank = one.Id == frame.LockId ? 1 : one.IsWreck ? 8 : one.Side switch { TacSimFightSide.Hostile => 4, TacSimFightSide.NotToldApart => 5, TacSimFightSide.Friend => 6, _ => 7 },
                        Keeps = one.Id == frame.LockId, IsRinged = one.Id == frame.LockId, StaysAtEdge = !one.IsWreck && one.Side != TacSimFightSide.Friend,
                    });
            return things;
        }

        internal static TacSimMapMore More(TacSimFightFrame frame, TacSimFightMapData ground, string size, Vector2? own)
        {
            Rect? zone = null;
            if (frame.Objective is { } held)
            {
                var middle = TacSimFightMapData.Middle(held.Cell);
                zone = new Rect(middle.x - held.Side / 2f, middle.y - held.Side / 2f, held.Side, held.Side);
            }
            return new TacSimMapMore
            {
                View = ViewOf(ground, size, own), Zone = zone,
                Ways = own is { } at && frame.Goal is { } goal ? new[] { (at, TacSimFightMapData.Middle(goal), TacSimPalette.Cyan) } : Array.Empty<(Vector2, Vector2, Color)>(),
                Ring = own is { } from && frame.SightM > 0 ? (from, (float)frame.SightM.Value, $"sight {frame.SightM} m") : ((Vector2, float, string)?)null,
            };
        }

        // ---- Drawing -----------------------------------------------------------------------------------------

        public void Draw(Rect at)
        {
            if (Frame == null) return;
            bool hasNames = at.height >= LeastWithNames;
            (_wide, _foot) = (at.width, hasNames ? FootHeight : LowFoot);
            _map.LayOut(at.x, at.y, at.width, at.height, _foot);
            DrawHead();
            DrawPicture();
            TacSimKitWords.Switch(_nothing, Ground == null);
            _nothing.text = TacSimFightWords.AskingForMap;
            TacSimKitWords.Stand(_nothing.rectTransform, 2f * Pad, TacSimGroundMap.HeadHeight, at.width - 4f * Pad, at.height - TacSimGroundMap.HeadHeight - _foot);
            DrawFoot();
        }

        private void DrawHead()
        {
            bool has = Ground != null;
            float sizes = _wide - Pad - NorthWidth - 6f - SizesWidth, room = (has ? sizes : _wide - Pad) - Pad - 6f;
            _title.text = TacSimKitWords.Cut(NameOf(Ground?.Surface).ToUpperInvariant(), room, words =>
            {
                _title.text = words;
                return Mathf.Ceil(_title.preferredWidth);
            });
            TacSimKitWords.Stand(_title.rectTransform, Pad, 0f, room, TacSimGroundMap.HeadHeight);
            TacSimKitWords.Switch(_sizes.Root, has);
            TacSimKitWords.Switch(_north, has);
            if (!has) return;
            _sizes.Show(new[] { new TacSimKitChoice(Near, "500 m"), new TacSimKitChoice(Far, "1 km"), new TacSimKitChoice(All, Ground.IsWindow ? "all loaded" : "whole field") }, _size);
            _sizes.LayOut(sizes, 2f, SizesWidth, TacSimKitSegments.Low);
            TacSimKitWords.Stand(_north.rectTransform, _wide - Pad - NorthWidth, 0f, NorthWidth, TacSimGroundMap.HeadHeight);
        }

        private void DrawPicture()
        {
            var (ground, own) = (Ground, _fight.At);
            _old.alpha = _fight.Acts.WhyNot != null ? TacSimKitRows.OldAlpha : 1f;
            if (ground == null)
            {
                _map.Show(null, Array.Empty<TacSimMapThing>(), 0f);
                return;
            }
            _turned = (own ?? default, _fight.HeadingDeg ?? 0f);
            var more = More(Frame, ground, _size, own);
            _map.Show(ground, Things(Frame, ground, _fight.Contacts, own, _fight.HeadingDeg), more.View.Value.width <= NearM ? 100f : more.View.Value.width <= FarM ? 200f : 500f, _fight.PointedAt, more: more);
        }

        // ---- The foot ----------------------------------------------------------------------------------------

        /// <summary>What is under the pointer: a contact, a place, or the ground with its square. Null for nothing.</summary>
        internal string Under
        {
            get
            {
                if (!(Ground is { } ground) || Frame == null) return null;
                string key = _fight.PointedAt;
                if (key != null)
                {
                    if (Frame.Contacts.FirstOrDefault(one => one.Id == key) is { } one)
                        return Join(one.Name, TacSimFightWords.Machine(one.UnitType), one.IsWreck ? "wreck" : TacSimContacts.WordOf(one.Side), one.RangeM is { } range ? $"{range} m" : null);
                    if (ground.Places.FirstOrDefault(place => place.Letter == key) is { } there) return Join(there.Letter, there.Name, Distance(_fight.At, there.At));
                }
                return _over is { } cell ? Join(ground.WordAt(cell.X, cell.Y) ?? NotLoaded, TacSimFightWords.Square(cell)) : null;
            }
        }

        /// <summary>The names of the places on as many lines as there are, each name whole, and the reach of the sight behind them.</summary>
        private void DrawFoot()
        {
            string under = Under;
            TacSimKitWords.Switch(_under, under != null);
            _under.text = under ?? string.Empty;
            TacSimKitWords.Stand(_under.rectTransform, Pad, 0f, _wide - 2f * Pad, _foot - 3f);
            bool isHigh = _foot >= FootHeight;
            string sight = Frame?.SightM is { } reach ? reach > 0 ? $"sight {reach} m" : NoSight : null;
            var left = (isHigh && Ground != null ? Ground.Places.Select(place => $"{place.Letter} {place.Name}") : Array.Empty<string>()).Append(sight).Where(words => words != null).ToList();
            const string between = "    ";
            for (int i = 0; i < _names.Length; i++)
            {
                string line = string.Empty;
                while ((i == 0 || isHigh) && left.Count > 0)
                {
                    string longer = line.Length == 0 ? left[0] : line + between + left[0];
                    _names[i].text = longer;
                    // The last line keeps room to say that there are more. The pointer on a place has its name.
                    float more = i == _names.Length - 1 && left.Count > 1 ? MoreWidth : 0f;
                    if (line.Length > 0 && _names[i].preferredWidth > _wide - 2f * Pad - more) break;
                    line = longer;
                    left.RemoveAt(0);
                }
                if (i == _names.Length - 1 && isHigh && left.Count > 0) line += $"{between}{left.Count} more";
                _names[i].text = line;
                TacSimKitWords.Switch(_names[i], under == null && line.Length > 0);
                TacSimKitWords.Stand(_names[i].rectTransform, Pad, i * FootLine + (isHigh ? 1f : 0f), _wide - 2f * Pad, isHigh ? FootLine : _foot - 3f);
            }
        }

        // ---- The part ----------------------------------------------------------------------------------------

        public void Follow()
        {
            if (Ground == null || _map.Ground == null || !_map.HasOwn || !(_fight.At is { } at)) return;
            var now = (at, _fight.HeadingDeg ?? 0f);
            if (now == _turned) return;
            _turned = now;
            _map.Turn(at, now.Item2);
        }

        public void SetShown(bool on) => TacSimKitWords.Switch(_map.Root, on);
        public bool Leaves() => false;

        public void Reset()
        {
            (_over, _size) = (null, Far);
            _map.Show(null, Array.Empty<TacSimMapThing>(), 0f);
        }

        public string Words => string.Join("\n", new[] { _title.text, _map.Ground == null ? _nothing.text : _map.Words }.Concat(Under is { } under ? new[] { under } : _names.Where(one => one.gameObject.activeSelf).Select(one => one.text)).Where(line => !string.IsNullOrEmpty(line)));
    }
}
