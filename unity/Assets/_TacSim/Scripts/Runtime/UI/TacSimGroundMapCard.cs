using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// The map of the ground in the left column, in the two sizes that the server sends: around the rig, and the whole site. The large one gives the ground
    /// and the place of the ship alone, since its distances are from the pad. What was read, and every distance, is of the map around the rig in both.
    /// A press drives the rig to the cell under it.
    /// </summary>
    internal sealed class TacSimGroundMapCard : ITacSimGroundPart
    {
        internal const string SizesName = "GroundMapSize", Near = "near", Whole = "whole", Asking = "asking", KeysWords = "W A S D drive", ShipKey = "ship", OwnKey = "rig:own", SwatchName = "GroundMapSwatch";
        /// <summary>A scanned field is so wide: 32 cells of the site, with its own cell in the middle.</summary>
        private const float FieldMeters = 320f;
        private const float NearBar = 100f, WholeBar = 500f;
        private const float Pad = 14f, FootHeight = 40f, LowFoot = 34f, ButtonHeight = TacSimKitButton.InTable, ButtonGap = 6f, LegendLine = 16f, SizesWidth = 158f, NorthWidth = 24f, Swatch = 10f;
        /// <summary>With the log opened the card is lower than this, and its legend gives its room to the picture.</summary>
        private const float LeastWithLegend = 300f;

        private readonly TacSimHudController _hud;
        private readonly TacSimGroundMap _map;
        private readonly CanvasGroup _old;
        private readonly Text _title, _north, _keys, _under, _refused, _nothing;
        private readonly TacSimKitSegments _sizes;
        private readonly TacSimKitButton _camera, _back;
        private readonly RectTransform _rule;
        private readonly List<(TacSimGroundClass Ground, Image Swatch, Text Word)> _legend = new List<(TacSimGroundClass, Image, Text)>();
        private (int X, int Y)? _over;
        private bool _hasLegend, _keysWork;
        private (Vector2 Meters, float Heading) _turned;

        internal TacSimGroundMapCard(TacSimHudController hud, RectTransform into, Font font)
        {
            _hud = hud;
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
            _sizes = new TacSimKitSegments(_map.Head, SizesName, font, size => Ground.ShowsWhole = size == Whole, shares: true);
            foreach (var ground in new[] { TacSimGroundClass.Loose, TacSimGroundClass.Rock, TacSimGroundClass.Ice, TacSimGroundClass.Other, TacSimGroundClass.Shut })
            {
                var swatch = TacSimLogPanel.Framed(_map.Foot, SwatchName, 2f, TacSimGroundMap.ColorOf(ground), TacSimPalette.ControlBorder).GetComponent<Image>();
                swatch.raycastTarget = false;
                var word = Word(_map.Foot, 12, TacSimFace.Body, TacSimPalette.TextMuted);
                word.text = TacSimGroundMapData.WordOf(ground);
                _legend.Add((ground, swatch, word));
            }
            _keys = Word(_map.Foot, 12, TacSimFace.Body, TacSimPalette.TextMuted);
            _keys.text = KeysWords;
            _under = Word(_map.Foot, 12, TacSimFace.Body, TacSimPalette.Text);
            _refused = Word(_map.Foot, 12, TacSimFace.Body, TacSimPalette.Text, TextAnchor.UpperLeft);
            _nothing = Word(_map.Root, 13, TacSimFace.Body, TacSimPalette.TextSecondary, TextAnchor.MiddleCenter);
            foreach (var text in new[] { _under, _refused, _nothing }) text.horizontalOverflow = HorizontalWrapMode.Wrap;
            TacSimKitWords.OpenLines(_refused);
            var rule = TacSimBarParts.Box(_map.Foot, "GroundMapRefused").gameObject.AddComponent<Image>();
            (rule.color, rule.raycastTarget) = (TacSimPalette.Red, false);
            _rule = rule.rectTransform;
            _camera = new TacSimKitButton(_map.Foot, "GroundCamera", font, Ground.Acts, ButtonHeight, ownLine: false);
            _back = new TacSimKitButton(_map.Foot, "GroundBack", font, Ground.Acts, ButtonHeight, ownLine: false);

            _map.OnCell += (x, y) => Surface?.DriveTo(x, y);
            _map.OnOver += cell =>
            {
                if (_over == cell) return;
                _over = cell;
                DrawFoot();
            };
            // The rig stands on what it works, and its arrow covers that mark.
            _map.OnThing += key => Ground.Point(key == OwnKey ? Ground.State.Here?.Target : key);
            Ground.OnPointed += () =>
            {
                if (!_map.Root.gameObject.activeInHierarchy || _map.Data == null) return;
                DrawPicture();
                DrawFoot();
            };
        }

        private TacSimGround Ground => _hud.Ground;
        private Surface.SurfaceMiningController Surface => _hud.SurfaceStage;
        internal TacSimGroundMap Map => _map;

        /// <summary>The large picture is the one that stands there.</summary>
        internal bool IsWhole => Ground.ShowsWhole && Ground.Whole != null;
        private TacSimGroundMapData Data => IsWhole ? Ground.Whole : Ground.Near;

        /// <summary>Why the newest answer has no map, whole. It stands over the foot while an older picture is there, and in the middle without one.</summary>
        private string Refused => Ground.ShowsWhole && Ground.WholeRefused != null ? Ground.WholeRefused : Ground.Refused;

        public void Draw(Rect at)
        {
            _hasLegend = at.height >= LeastWithLegend;
            string refused = Data != null ? Refused : null;
            float line = string.IsNullOrEmpty(refused) ? 0f : 6f + LegendLine * TacSimKitWords.Lines(_refused, refused, at.width - 2f * Pad - 8f);
            TacSimKitWords.Switch(_refused, line > 0f);
            TacSimKitWords.Switch(_rule, line > 0f);
            float foot = (_hasLegend ? FootHeight : LowFoot) + line;
            _map.LayOut(at.x, at.y, at.width, at.height, foot);
            TacSimKitWords.Stand(_refused.rectTransform, Pad + 8f, 2f, at.width - 2f * Pad - 8f, line);
            TacSimKitWords.Stand(_rule, Pad, 2f, 2f, Mathf.Max(0f, line - 4f));

            DrawHead(at.width);
            DrawPicture();
            bool isEmpty = Data == null;
            TacSimKitWords.Switch(_nothing, isEmpty);
            if (isEmpty) _nothing.text = string.IsNullOrEmpty(Refused) ? TacSimGroundState.AskingForMap : Refused;
            TacSimKitWords.Stand(_nothing.rectTransform, 2f * Pad, TacSimGroundMap.HeadHeight, at.width - 4f * Pad, at.height - TacSimGroundMap.HeadHeight - foot);

            float right = at.width - Pad, top = foot - ButtonHeight - (_hasLegend ? 7f : 4f);
            foreach (var (button, act) in new[] { (_back, Ground.BackToTheShip), (_camera, Ground.ToggleCamera) })
            {
                float wide = button.WidthFor(act);
                button.Show(act, wide);
                button.Root.anchoredPosition = new Vector2(right - wide, -top);
                right -= wide + ButtonGap;
            }
            _legendRoom = right + ButtonGap - 2f * Pad;
            _legendTop = foot - (_hasLegend ? FootHeight : LowFoot);
            DrawFoot();
        }

        private float _legendRoom, _legendTop;

        private static string Side(float meters) => meters >= 1_000f ? string.Format(CultureInfo.InvariantCulture, "{0:0.0} km", meters / 1_000f) : string.Format(CultureInfo.InvariantCulture, "{0:0} m", meters);

        private void DrawHead(float width)
        {
            var near = Ground.Near;
            bool asks = Ground.ShowsWhole && !IsWhole && Ground.WholeRefused == null;
            float sizes = width - Pad - NorthWidth - 6f - SizesWidth;
            string site = Ground.Site?.Site ?? string.Empty;
            int? side = near?.SideOfSite ?? Ground.Whole?.SideOfSite;
            // How wide the picture is stands on the first size, and for the second one behind the name.
            string behind = asks ? Asking : IsWhole && side is { } cells ? Side(cells * TacSimGroundMapData.MetersOfCell) : null;
            string says = Join(site, behind).ToUpperInvariant();
            _title.text = TacSimKitWords.Cut(says, sizes - Pad - 6f, words =>
            {
                _title.text = words;
                return Mathf.Ceil(_title.preferredWidth);
            });
            TacSimKitWords.Stand(_title.rectTransform, Pad, 0f, sizes - Pad - 6f, TacSimGroundMap.HeadHeight);
            _sizes.Show(new[]
            {
                new TacSimKitChoice(Near, near == null ? "near" : Side(near.Shown.width)),
                new TacSimKitChoice(Whole, "whole site"),
            }, Ground.ShowsWhole ? Whole : Near);
            _sizes.LayOut(sizes, 2f, SizesWidth, TacSimKitSegments.Low);
            TacSimKitWords.Stand(_north.rectTransform, width - Pad - NorthWidth, 0f, NorthWidth, TacSimGroundMap.HeadHeight);
        }

        // ---- What stands on it -------------------------------------------------------------------------------

        private void DrawPicture()
        {
            var data = Data;
            bool isOld = Refused != null;
            _old.alpha = isOld ? TacSimKitRows.OldAlpha : 1f;
            var own = Own();
            if (own is { } at) _turned = at;
            string step = StepTarget;
            Surface?.NameStep(step);
            _map.Show(data, data == null ? Array.Empty<TacSimMapThing>() : (IReadOnlyList<TacSimMapThing>)Things(data, Ground.Site, Ground.Ship, Ground.Slot, own, step), IsWhole ? WholeBar : NearBar, Ground.PointedAt, Blocks(data, Ground.Site));
        }

        /// <summary>The reading that the next step of the quest names, as `K67`, or null. A step that would lead away from a drill that asks names none.</summary>
        private string StepTarget =>
            Ground.Step is { Step: TacSimPadStep.Drive } step ? Ground.Site?.Rows.FirstOrDefault(row => !row.IsWorkedOut && step.Command.EndsWith($" drive {row.Target} go", StringComparison.Ordinal))?.Target : null;

        /// <summary>The picked rig as it goes, or null while it is not on the ground or the map of another one still stands.</summary>
        private (Vector2 Meters, float Heading)? Own()
        {
            bool isMoving = Ground.Site?.Addressed == Ground.Slot && Surface?.RoverMetersNow != null;
            if (isMoving) return (Surface.RoverMetersNow.Value, Surface.HeadingNow);
            return Ground.Rig?.Cell is { } cell ? (TacSimGroundMapData.OfSiteCell(cell.X, cell.Y), 0f) : ((Vector2, float)?)null;
        }

        /// <summary>All things of the map, the first names first: the rig, the ship, what the step names, other rigs of the player, the readings, and what else lies there.</summary>
        internal static List<TacSimMapThing> Things(TacSimGroundMapData data, TacSimSiteView site, Vector2? ship, int slot, (Vector2 Meters, float Heading)? own, string step)
        {
            var things = new List<TacSimMapThing>();
            if (own is { } at) things.Add(new TacSimMapThing { Key = OwnKey, Meters = at.Meters, Heading = at.Heading, Rank = 0 });
            if (ship is { } pad) things.Add(new TacSimMapThing { Key = ShipKey, Meters = pad, Mark = new TacSimGroundMark(TacSimGroundSign.Ship), Name = "ship", Rank = 1, Keeps = true });
            foreach (var rig in site?.Rigs ?? Array.Empty<TacSimSiteView.Rig>())
                if (rig.Slot != slot && rig.Cell is { } cell)
                    things.Add(new TacSimMapThing { Key = $"rig:{rig.Slot}", Meters = TacSimGroundMapData.OfSiteCell(cell.X, cell.Y), Mark = new TacSimGroundMark(TacSimGroundSign.OwnRig), Name = $"Rig {rig.Slot}", Rank = 3 });
            foreach (var row in site?.Rows ?? Array.Empty<TacSimSiteView.Row>())
                if (row.Cell is { } cell)
                    things.Add(new TacSimMapThing
                    {
                        // The square of a field is its mark, in its true size.
                        Key = row.Target, Meters = TacSimGroundMapData.OfSiteCell(cell.X, cell.Y), Mark = row.IsField ? default : TacSimGroundMarks.Of(row), Name = row.Target, Square = row.IsField ? FieldMeters : (float?)null,
                        Rank = row.Target == step ? 2 : 4, Keeps = row.Target == step, IsOfQuest = row.Target == step,
                    });
            for (int i = 0; i < data.Others.Count; i++) things.Add(new TacSimMapThing { Key = $"other:{i}", Meters = data.Others[i].At, Mark = new TacSimGroundMark(TacSimGroundSign.OtherRig), Rank = 5, StaysAtEdge = false });
            for (int i = 0; i < data.Lefts.Count; i++) things.Add(new TacSimMapThing { Key = $"left:{i}", Meters = data.Lefts[i].At, Mark = new TacSimGroundMark(data.Lefts[i].IsCrate ? TacSimGroundSign.Crate : TacSimGroundSign.Remains), Rank = 5, StaysAtEdge = false });
            for (int i = 0; i < data.Pits.Count; i++) things.Add(new TacSimMapThing { Key = $"pit:{i}", Meters = data.Pits[i].At, Mark = TacSimGroundMarks.Of(data.Pits[i]), Rank = 6, StaysAtEdge = false });
            return things;
        }

        internal static List<TacSimMapBlock> Blocks(TacSimGroundMapData data, TacSimSiteView site)
        {
            var blocks = new List<TacSimMapBlock>();
            if (data == null) return blocks;
            for (char letter = 'A'; letter <= 'P'; letter++)
                if (data.RectOf(letter.ToString()) is { } meters) blocks.Add(new TacSimMapBlock { Letter = letter.ToString(), Meters = meters, Claim = ClaimOf(site, letter.ToString()), ClaimWord = site?.Claims.FirstOrDefault(claim => claim.Letter == letter.ToString())?.State });
            return blocks;
        }

        /// <summary>`yours`, `claimed by Aster` or `held by Aster`, or null. It says nothing about who may mine there.</summary>
        private static string ClaimOf(TacSimSiteView site, string letter) =>
            site?.Claims.FirstOrDefault(claim => claim.Letter == letter) is not { } claim ? null : claim.IsYours ? "yours" : claim.Holder.Length == 0 ? claim.State : $"{claim.State} by {claim.Holder}";

        // ---- The foot ----------------------------------------------------------------------------------------

        /// <summary>What is under the pointer, or null: the thing, in the words of its row, or the ground where the server told it, with the block.</summary>
        internal string Under
        {
            get
            {
                if (Data is not { } data) return null;
                string key = Ground.PointedAt;
                if (key != null)
                {
                    if (Ground.Site?.RowOf(key) is { } row) return Join($"{row.Target} {row.Words}", row.IsHere ? "here" : $"{row.M} m {row.Dir}");
                    if (key == ShipKey) return Ground.ShipName.Length > 0 ? Ground.ShipName : "ship";
                    if (key.StartsWith("rig:", StringComparison.Ordinal) && key != OwnKey && int.TryParse(key.Substring(4), out int slot)) return Join($"Rig {slot}", TacSimGroundWords.Chip(Ground.RigNow(slot)).Words);
                    string what = Of("other:", data.Others.Count, i => data.Others[i].IsSounding ? "other rig, sounding" : "other rig") ?? Of("left:", data.Lefts.Count, i => data.Lefts[i].IsCrate ? "crate" : "wreck or remains")
                        ?? Of("pit:", data.Pits.Count, i => TacSimGroundMarks.WordOf(TacSimGroundMarks.Of(data.Pits[i]).Sign));
                    if (what != null) return Join(what, Cell());
                }
                return Cell() is { } cell ? Join(_over is { } over && data.GroundOfSiteCell(over.X, over.Y) is { } ground ? TacSimGroundMapData.WordOf(ground) : null, cell) : null;

                string Of(string kind, int count, Func<int, string> words) => key.StartsWith(kind, StringComparison.Ordinal) && int.TryParse(key.Substring(kind.Length), out int i) && i < count ? words(i) : null;
                string Cell()
                {
                    if (_over is not { } at) return null;
                    string block = data.BlockOf(at), claim = ClaimOf(Ground.Site, block);
                    return Join($"({at.X}, {at.Y})", claim == null ? null : $"block {block}, {claim}");
                }
            }
        }

        private static string Join(params string[] parts) => string.Join(" · ", parts.Where(part => !string.IsNullOrEmpty(part)));

        /// <summary>Why the keys do nothing now is on the line of what goes on. Here they only dim.</summary>
        private bool KeysWork
        {
            get
            {
                string order = $"+tv/{Ground.Slot} drive 0,0 go";
                return Surface?.TakesDriveKeys == true && _hud.WhyNothingGoes == null && _hud.Trade?.Rigs is { } rigs && rigs.Refuses(order) == null && rigs.FieldRefuses(order) == null;
            }
        }

        private void DrawFoot()
        {
            string under = Under;
            TacSimKitWords.Switch(_under, under != null);
            _under.text = under ?? string.Empty;
            TacSimKitWords.Stand(_under.rectTransform, Pad, _legendTop + 1f, _legendRoom, (_hasLegend ? FootHeight : LowFoot) - 3f);
            bool isShown = under == null && _hasLegend;
            float x = Pad, y = _legendTop + 3f;
            foreach (var (ground, swatch, word) in _legend)
            {
                // Loose ground, rock and ice always stand there. The others only while the picture has them.
                bool has = isShown && (ground is TacSimGroundClass.Loose or TacSimGroundClass.Rock or TacSimGroundClass.Ice || Data?.Has(ground) == true);
                if (ground == TacSimGroundClass.Other && Data?.Has(TacSimGroundClass.Crater) == true && isShown)
                {
                    // Both have one tone, so they have one swatch. The line under the pointer tells them apart.
                    string crater = TacSimGroundMapData.WordOf(TacSimGroundClass.Crater);
                    (word.text, has) = (has ? $"{TacSimGroundMapData.WordOf(ground)}, {crater}" : crater, true);
                }
                else word.text = TacSimGroundMapData.WordOf(ground);
                float wide = Swatch + 4f + Mathf.Ceil(word.preferredWidth);
                if (has && x + wide > Pad + _legendRoom)
                {
                    // The keys have the end of the second row.
                    if (y > _legendTop + 3f) has = false;
                    else (x, y) = (Pad, y + LegendLine);
                }
                TacSimKitWords.Switch(swatch, has);
                TacSimKitWords.Switch(word, has);
                if (!has) continue;
                TacSimKitWords.Stand(swatch.rectTransform, x, y + 3f, Swatch, Swatch);
                TacSimKitWords.Stand(word.rectTransform, x + Swatch + 4f, y, wide - Swatch - 4f, LegendLine);
                x += wide + 9f;
            }
            _keysWork = KeysWork;
            _keys.color = _keysWork ? TacSimPalette.TextSecondary : TacSimPalette.TextOff;
            float keys = Mathf.Ceil(_keys.preferredWidth);
            if (y <= _legendTop + 3f) (x, y) = (Pad, y + LegendLine);
            bool fits = isShown && x + keys <= Pad + _legendRoom;
            TacSimKitWords.Switch(_keys, fits);
            TacSimKitWords.Stand(_keys.rectTransform, x, y, keys, LegendLine);
        }

        // ---- The part ----------------------------------------------------------------------------------------

        public void Follow()
        {
            if (_map.Data == null) return;
            if (_map.HasOwn && Own() is { } own && own != _turned)
            {
                _turned = own;
                _map.Turn(own.Meters, own.Heading);
            }
            if (KeysWork != _keysWork) DrawFoot();
        }

        public void SetShown(bool on) => TacSimKitWords.Switch(_map.Root, on);
        public bool Leaves() => false;

        public void Reset()
        {
            _over = null;
            _map.Show(null, Array.Empty<TacSimMapThing>(), 0f);
        }

        public string Words => string.Join("\n", new[]
        {
            _title.text, _map.Data == null ? _nothing.text : _map.Words, string.Join(" ", _map.Letters), _refused.gameObject.activeSelf ? _refused.text : null,
            Under ?? string.Join(" ", _legend.Where(one => one.Word.gameObject.activeSelf).Select(one => one.Word.text).Append(_keys.gameObject.activeSelf ? KeysWords : null)), _camera.Says, _back.Says,
        }.Where(line => !string.IsNullOrEmpty(line)));
    }
}
