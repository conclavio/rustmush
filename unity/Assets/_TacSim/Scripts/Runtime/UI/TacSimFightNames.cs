using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Arena;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// The names over the scene of a fight: each contact with its mark and its distance, and each named place with its letter. They say what was told and no more: no
    /// chance to hit and no health. None takes the mouse: a press goes to the machine or to the pole under it.
    /// </summary>
    internal sealed class TacSimFightNames
    {
        internal const string LayerName = "FightNames", PlateName = "FightName";
        internal const float High = 20f;
        private const float Pad = 6f, Mark = 12f, Pill = 16f, Gap = 5f;

        /// <summary>One name: what it says, and where it stands.</summary>
        internal sealed class One
        {
            internal string Key = string.Empty, Words = string.Empty;
            internal TacSimContactSign Sign;
            /// <summary>The letter of a place. It is lit while the machine drives there.</summary>
            internal string Letter;
            internal bool IsLit, IsLock;
            /// <summary>A contact stands over its machine, which moves between two frames, and a place on its cell.</summary>
            internal string Contact;
            internal (int X, int Y)? Cell;
        }

        private sealed class Plate
        {
            internal RectTransform Root, Pill;
            internal TacSimChrome Chrome, PillChrome;
            internal TacSimChartLines Lines;
            internal Text Words, Letter;
            internal float Wide;
            internal One Of;
            internal Vector2? At;
            internal bool IsSeen;
        }

        private readonly TacSimHudController _hud;
        private readonly Font _font;
        private readonly RectTransform _layer;
        private readonly List<Plate> _plates = new List<Plate>();
        private int _count;

        /// <summary>For tests, whose camera sees nothing: where the foot of a name stands, from the middle of the screen.</summary>
        internal Func<string, Vector2?> PlaceForTests;

        internal TacSimFightNames(TacSimHudController hud, Transform parent, Font font)
        {
            (_hud, _font) = (hud, font);
            _layer = TacSimBarParts.Box(parent, LayerName);
            TacSimBarParts.Place(_layer, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            var group = _layer.gameObject.AddComponent<CanvasGroup>();
            (group.blocksRaycasts, group.interactable) = (false, false);
            // Every card lies over it.
            _layer.SetAsFirstSibling();
            TacSimKitWords.Switch(_layer, false);
        }

        private TacSimFight Fight => _hud.Fight;
        private OocArenaController Arena => _hud.ArenaStage;

        // ---- What they say -----------------------------------------------------------------------------------

        private static string Join(params string[] parts) => string.Join(" · ", parts.Where(part => !string.IsNullOrEmpty(part)));
        private static string Meters(float meters) => $"{Mathf.RoundToInt(meters)} m";

        /// <summary>All of them, the first ones first: the contacts as in the list, then where the machine drives to and the zone, then the other places by their distance.</summary>
        internal static List<One> Of(TacSimFight fight, (int X, int Y)? goal)
        {
            var (frame, ground, own) = (fight.Frame, fight.Ground, fight.At);
            var names = new List<One>();
            if (frame == null) return names;
            foreach (var one in fight.Contacts)
                names.Add(new One { Key = one.Id, Contact = one.Name, Sign = TacSimContactMarks.Of(one), IsLock = one.Id == frame.LockId, Words = Join(one.Name, one.IsWreck ? "wreck" : null, one.RangeM is { } range ? Meters(range) : null) });

            string Far((int X, int Y) cell) => own is { } at ? Meters(Vector2.Distance(at, TacSimFightMapData.Middle(cell))) : null;
            var zone = frame.Objective;
            var places = (ground?.Places ?? Array.Empty<TacSimFightMapData.Place>()).Select(place =>
            {
                bool isZone = zone != null && zone.Cell == place.Cell;
                return new One { Key = place.Letter, Letter = place.Letter, Cell = place.Cell, IsLit = goal == place.Cell, Words = Join((isZone ? "keep " : string.Empty) + place.Name, Far(place.Cell)) };
            }).ToList();
            if (zone != null && places.All(place => place.Cell != zone.Cell)) places.Add(new One { Key = "zone", Cell = zone.Cell, IsLit = goal == zone.Cell, Words = Join("zone to keep", Far(zone.Cell)) });
            if (goal is { } to && places.All(place => place.Cell != to)) places.Add(new One { Key = "goal", Cell = to, IsLit = true, Words = Join("goal", Far(to)) });
            names.AddRange(places.OrderBy(place => place.IsLit ? 0 : zone != null && place.Cell == zone.Cell ? 1 : 2).ThenBy(place => own is { } at ? Vector2.Distance(at, TacSimFightMapData.Middle(place.Cell.Value)) : 0f));
            return names;
        }

        // ---- Drawing -----------------------------------------------------------------------------------------

        internal void Draw()
        {
            var names = Of(Fight, Arena?.GoalInView);
            _count = names.Count;
            while (_plates.Count < names.Count) _plates.Add(Make());
            for (int i = 0; i < _plates.Count; i++)
            {
                if (i < names.Count) Write(_plates[i], names[i]);
                else
                {
                    (_plates[i].Of, _plates[i].IsSeen) = (null, false);
                    TacSimKitWords.Switch(_plates[i].Root, false);
                }
            }
            Follow();
        }

        private Plate Make()
        {
            var root = TacSimLogPanel.Framed(_layer, PlateName, 4f, TacSimPalette.PanelFill, TacSimBarParts.Clear);
            root.GetComponent<Image>().raycastTarget = false;
            var pill = TacSimLogPanel.Framed(root, "FightNamePill", Pill / 2f, TacSimPalette.Raised(0.16f), TacSimPalette.ControlBorder);
            pill.GetComponent<Image>().raycastTarget = false;
            var plate = new Plate
            {
                Root = root, Pill = pill, Chrome = root.GetComponent<TacSimChrome>(), PillChrome = pill.GetComponent<TacSimChrome>(), Lines = TacSimChartLines.Make(root, "FightNameMark"),
                Words = TacSimBarParts.Word(root, _font, string.Empty, 12, FontStyle.Bold, TextAnchor.MiddleLeft, TacSimPalette.Text),
                Letter = TacSimBarParts.Word(pill, _font, string.Empty, 11, FontStyle.Bold, TextAnchor.MiddleCenter, TacSimPalette.Text),
            };
            TacSimKitWords.Stand((RectTransform)plate.Lines.transform, Pad, 0f, Mark, High);
            TacSimKitWords.Stand(plate.Letter.rectTransform, 0f, 0f, Pill, Pill);
            return plate;
        }

        private static void Write(Plate plate, One one)
        {
            bool isSame = plate.Of?.Key == one.Key;
            plate.Of = one;
            // Another thing has this plate now, so what was seen of the last one counts no more.
            if (!isSame) plate.IsSeen = false;
            plate.Words.text = one.Words;
            plate.Words.color = one.IsLock || one.IsLit ? TacSimPalette.Text : TacSimPalette.TextSecondary;
            plate.Chrome.Wear(new TacSimSkin(TacSimPalette.PanelFill, one.IsLock ? TacSimPalette.Text : TacSimBarParts.Clear));
            bool isPlace = one.Letter != null;
            TacSimKitWords.Switch(plate.Pill, isPlace);
            TacSimKitWords.Switch(plate.Lines, !isPlace);
            float left = Pad + (isPlace ? Pill : Mark) + Gap, wide = Mathf.Ceil(plate.Words.preferredWidth);
            if (isPlace)
            {
                TacSimKitWords.Stand(plate.Pill, Pad - 2f, (High - Pill) / 2f, Pill, Pill);
                plate.Letter.text = one.Letter;
                plate.PillChrome.Wear(new TacSimSkin(one.IsLit ? TacSimPalette.Text : TacSimPalette.Raised(0.16f), one.IsLit ? TacSimPalette.Text : TacSimPalette.ControlBorder));
                plate.Letter.color = one.IsLit ? TacSimPalette.OnLight : TacSimPalette.Text;
            }
            else
            {
                var lines = new List<TacSimChartLines.Line>();
                var middle = new Vector2(Mark / 2f, High / 2f);
                if (one.Sign != TacSimContactSign.None) TacSimContactMarks.Draw(lines, middle, one.Sign, TacSimContactMarks.InkOf(one.Sign));
                // The same mark as on the map.
                else TacSimGroundMarks.Draw(lines, middle, TacSimFightMapCard.GoalMark, TacSimPalette.Text);
                plate.Lines.Show(lines);
            }
            TacSimKitWords.Stand(plate.Words.rectTransform, left, 0f, wide, High);
            plate.Wide = left + wide + Pad;
        }

        // ---- Where they stand --------------------------------------------------------------------------------

        /// <summary>In each frame, after the camera: the names go with what they name.</summary>
        internal void Follow()
        {
            var canvas = _hud.HudSize;
            var camera = Camera.main;
            foreach (var plate in _plates.Take(_count)) plate.At = Foot(plate.Of, canvas, camera);
            TacSimClearNames.Keep(_plates.Take(_count), plate => plate.At is { } at ? new Rect(at.x - plate.Wide / 2f, at.y, plate.Wide, High) : (Rect?)null, plate => plate.IsSeen, (plate, isClear) => plate.IsSeen = isClear, _hud.Room?.Covered(canvas));
            foreach (var plate in _plates.Take(_count))
            {
                if (plate.At == null) plate.IsSeen = false;
                TacSimKitWords.Switch(plate.Root, plate.IsSeen);
                if (!plate.IsSeen) continue;
                var at = plate.At.Value;
                TacSimKitWords.Stand(plate.Root, Mathf.Round(canvas.x / 2f + at.x - plate.Wide / 2f), Mathf.Round(canvas.y / 2f - at.y - High), plate.Wide, High);
            }
        }

        /// <summary>The middle of the lower edge of a name, from the middle of the screen, or null for one that is behind the camera or out of the picture.</summary>
        private Vector2? Foot(One one, Vector2 canvas, Camera camera)
        {
            if (PlaceForTests != null) return PlaceForTests(one.Key);
            if (camera == null || Arena == null) return null;
            var foot = one.Contact != null ? On(Arena.OverContact(one.Contact)) : one.Cell is { } cell ? OnPole(On(Arena.InView(cell, PoleM + 1f)), On(Arena.InView(cell, 2f)), canvas.y / 2f - UnderBar) : null;
            return foot is { } at && Mathf.Abs(at.x) <= canvas.x / 2f && Mathf.Abs(at.y) <= canvas.y / 2f ? at : (Vector2?)null;

            Vector2? On(Vector3? world)
            {
                if (!(world is { } place)) return null;
                var seen = camera.WorldToScreenPoint(place);
                return seen.z <= 0.1f ? (Vector2?)null : new Vector2((seen.x / Screen.width - 0.5f) * canvas.x, (seen.y / Screen.height - 0.5f) * canvas.y);
            }
        }

        /// <summary>The height of the pole of a place in the view, and how far under the upper edge of the screen its name keeps, where the bar with the windows is.</summary>
        private const float PoleM = 28f, UnderBar = 92f;

        /// <summary>On top of the pole, or further down on it while the machine is so near that the top is out of the picture.</summary>
        internal static Vector2? OnPole(Vector2? top, Vector2? foot, float highest)
        {
            if (!(top is { } up) || up.y <= highest) return top;
            return foot is { } down && down.y < highest ? Vector2.Lerp(down, up, (highest - down.y) / (up.y - down.y)) : (Vector2?)null;
        }

        internal void SetShown(bool on) => TacSimKitWords.Switch(_layer, on);

        internal void Reset()
        {
            _count = 0;
            foreach (var plate in _plates)
            {
                (plate.Of, plate.IsSeen) = (null, false);
                TacSimKitWords.Switch(plate.Root, false);
            }
        }

        /// <summary>What is seen now, a line each, for the tests.</summary>
        internal IEnumerable<string> Seen => _layer.gameObject.activeSelf ? _plates.Take(_count).Where(plate => plate.IsSeen).Select(plate => (plate.Of.Letter == null ? string.Empty : $"{plate.Of.Letter} ") + plate.Of.Words) : Array.Empty<string>();
    }
}
