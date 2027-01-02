using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Core;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// The middle column of the page `Pilot and look`: the six bodies, and under them one of three groups of what the picked body can have. The bodies stand
    /// still, and the group scrolls where it has no room. Every press picks at once and sends nothing.
    /// </summary>
    internal sealed class TacSimLookChoices
    {
        internal const float Wide = 388f;
        internal const string BodyName = "Body", OutfitName = "Outfit", GearName = "Gear_", GroupsName = "LookGroups", HairName = "HairColor", TipsName = "Tips", SuitName = "Suit", TrimName = "Trim";
        internal const string HairGroup = "hair", GearGroup = "gear", ColorGroup = "colors";
        private const float LabelHigh = 20f, GroupsY = 114f, GroupY = 156f, Air = 4f, ForBar = 14f, Before = 18f, GearHigh = 34f;

        private static readonly TacSimKitChoice[] Groups = { new TacSimKitChoice(HairGroup, "Hair and face"), new TacSimKitChoice(GearGroup, "Gear and outfit"), new TacSimKitChoice(ColorGroup, "Suit colors") };
        private static readonly PlayerAvatarPreset[] Bodies = (PlayerAvatarPreset[])Enum.GetValues(typeof(PlayerAvatarPreset));
        private static readonly Color[] HairColors = Of(TacSimAvatarProfile.HairSwatches), SuitColors = Of(TacSimAvatarProfile.PrimarySwatches), TrimColors = Of(TacSimAvatarProfile.AccentSwatches);
        private static Color[] Of(AvatarColorSwatch[] colors) => colors.Select(one => one.Color).ToArray();

        private sealed class GearRow
        {
            public Button Button;
            public TacSimKitTick Tick;
            public Text Words;
        }

        private readonly TacSimLookDraft _look;
        private readonly Action _draw;
        private readonly Font _font;
        private readonly TacSimPagePen _head, _pen;
        private readonly Grid _bodies, _outfits;
        private readonly TacSimKitSegments _groups;
        private readonly RectTransform _view, _content;
        private readonly ScrollRect _scroll;
        private readonly TacSimKitCycle _face, _hair, _bangs, _eyes;
        private readonly TacSimKitSwatches _hairColor, _tips, _suit, _trim;
        private readonly Dictionary<AvatarGearFlags, GearRow> _gear = new Dictionary<AvatarGearFlags, GearRow>();
        private bool _hasTurned;

        /// <param name="draw">The player turned to another group. A press that changes the look is told by the look.</param>
        internal TacSimLookChoices(RectTransform into, Font font, TacSimLookDraft look, Action draw)
        {
            (_look, _draw, _font) = (look, draw, font);
            _head = new TacSimPagePen(into, font);
            _bodies = new Grid(into, BodyName, font, at => look.PickBody(Bodies[at]));
            _groups = new TacSimKitSegments(into, GroupsName, font, Turn, shares: true);
            _view = TacSimKitChoices.Root(into, "LookGroup");
            _view.gameObject.AddComponent<Image>().color = TacSimBarParts.Clear;
            _view.gameObject.AddComponent<RectMask2D>();
            _content = TacSimKitChoices.Root(_view, "Content");
            _scroll = TacSimKitScroll.Make(_view, _content);
            _pen = new TacSimPagePen(_content, font);
            _face = new TacSimKitCycle(_content, "Face", font, look.TurnFace);
            _hair = new TacSimKitCycle(_content, "Hair", font, look.TurnHair);
            _bangs = new TacSimKitCycle(_content, "Bangs", font, look.TurnBangs);
            _eyes = new TacSimKitCycle(_content, "Eyes", font, look.TurnEyes);
            _hairColor = new TacSimKitSwatches(_content, HairName, font, look.PickHairColor);
            _tips = new TacSimKitSwatches(_content, TipsName, font, at => look.PickTips(at + 1), "As the roots");
            _outfits = new Grid(_content, OutfitName, font, at =>
            {
                _hasTurned = false;
                look.PickOutfit(at);
            });
            _suit = new TacSimKitSwatches(_content, SuitName, font, at => PickColor(look.PickSuit, TacSimAvatarProfile.PrimarySwatches[at]));
            _trim = new TacSimKitSwatches(_content, TrimName, font, at => PickColor(look.PickTrim, TacSimAvatarProfile.AccentSwatches[at]));
        }

        /// <summary>Which of the three groups is open.</summary>
        internal string Group { get; private set; } = HairGroup;
        /// <summary>The rows that step. The one of the bangs is not there for a body without them.</summary>
        internal TacSimKitCycle Face => _face;
        internal TacSimKitCycle Hair => _hair;
        internal TacSimKitCycle Bangs => _bangs;
        /// <summary>How high the open group is, and how far down it is scrolled.</summary>
        internal float GroupHigh => _content.sizeDelta.y;
        internal float Down => _content.anchoredPosition.y;

        private void Turn(string group)
        {
            Group = group;
            _content.anchoredPosition = Vector2.zero;
            _draw();
        }

        /// <summary>A color of the player's own. Only the last outfit wears it, so the look turns to that one, and says so.</summary>
        private void PickColor(Action<string> pick, AvatarColorSwatch color)
        {
            if (!TacSimLookWords.WearsOwnColors(_look.Draft)) _hasTurned = true;
            pick(color.Hex);
        }

        /// <summary>The window closed, or another character plays.</summary>
        internal void Forget() => _hasTurned = false;

        internal void Draw(float x, float height)
        {
            var look = _look.Draft;
            if (!TacSimLookWords.WearsOwnColors(look)) _hasTurned = false;
            _head.Begin();
            Head(_head, "Body", TacSimAvatarProfile.GetArchetypeLabel(look.Archetype), null, x, 0f);
            _bodies.Show(Bodies.Select(TacSimAvatarProfile.GetArchetypeLabel).ToList(), Array.IndexOf(Bodies, look.Archetype), x, LabelHigh);
            _groups.Show(Groups, Group);
            _groups.LayOut(x, GroupsY, Wide);
            _head.End();

            float room = Mathf.Max(0f, height - GroupY + Air);
            TacSimKitChoices.Place(_view, x - Air, GroupY - Air, Air + Wide + ForBar, room);
            _pen.Begin();
            bool isHair = Group == HairGroup, isGear = Group == GearGroup, isColors = Group == ColorGroup, hasTips = TacSimAvatarProfile.HasHairTips(look.Archetype);
            foreach (var cycle in new[] { _face, _hair, _eyes }) TacSimKitWords.Switch(cycle.Root, isHair);
            TacSimKitWords.Switch(_bangs.Root, isHair && TacSimAvatarProfile.GetMaxBangsIndex(look.Archetype) > 0);
            TacSimKitWords.Switch(_hairColor.Root, isHair);
            TacSimKitWords.Switch(_tips.Root, isHair && hasTips);
            TacSimKitWords.Switch(_outfits.Root, isGear);
            TacSimKitWords.Switch(_suit.Root, isColors);
            TacSimKitWords.Switch(_trim.Root, isColors);
            foreach (var row in _gear.Values) TacSimKitWords.Switch(row.Button, false);
            float y = Air + (isHair ? DrawHair(look, hasTips) : isGear ? DrawGear(look) : DrawColors(look));
            if (!isHair && TacSimLookWords.WearsOwnColors(look)) y += _pen.Text(_hasTurned ? TacSimLookWords.TurnedToOwnColors : TacSimLookWords.OwnColors, Air, y, Wide, ink: TacSimPalette.TextMuted) + 6f;
            y += _pen.Text(TacSimLookWords.Differs(_look.Differs), Air, y, Wide, ink: TacSimPalette.TextMuted);
            _pen.End();
            TacSimKitScroll.Fit(_scroll, Air + Wide + ForBar, y, room);
        }

        /// <summary>The label of a choice with the name of what is picked, so that no choice is known by its color alone.</summary>
        /// <returns>The height with the air under it.</returns>
        private static float Head(TacSimPagePen pen, string label, string picked, string rest, float x, float y)
        {
            pen.Label(label, x, y);
            float at = x + pen.WidthOf(label.ToUpperInvariant(), 11, TacSimFace.Label) + 9f;
            pen.Text(picked, at, y - 2f, Wide, face: TacSimFace.Strong);
            if (rest != null) pen.Text(rest, at + pen.WidthOf(picked, face: TacSimFace.Strong) + 6f, y - 2f, Wide, ink: TacSimPalette.TextMuted);
            return 24f;
        }

        private static string Place(int at, int count) => $"· {at + 1} of {count}";

        private float DrawHair(TacSimAvatarProfile look, bool hasTips)
        {
            var body = look.Archetype;
            float y = Air;
            _pen.Hairline(Air, y, Wide);
            void Row(TacSimKitCycle cycle, string label, string value, int at, int last, string aside = null)
            {
                cycle.Root.anchoredPosition = new Vector2(Air, -y);
                y += cycle.Show(label, value, at, last + 1, Wide, aside);
            }
            Row(_face, "Face and skin", TacSimAvatarProfile.GetFaceLabel(body, look.Face), look.Face, TacSimAvatarProfile.GetMaxFaceIndex(body));
            Row(_hair, "Hairstyle", TacSimAvatarProfile.GetHairLabel(body, look.Hair), look.Hair, TacSimAvatarProfile.GetMaxHairIndex(body));
            int bangs = TacSimAvatarProfile.GetMaxBangsIndex(body);
            if (bangs > 0) Row(_bangs, "Bangs", TacSimAvatarProfile.GetBangsLabel(body, look.Bangs), look.Bangs, bangs, TacSimLookWords.BangsAside(look));
            Row(_eyes, "Eyes", TacSimAvatarProfile.EyeNames[look.Eyes], look.Eyes, TacSimAvatarProfile.MaxEyeIndex);
            y += Before;
            var colors = TacSimAvatarProfile.HairSwatches;
            y += Head(_pen, "Hair color", colors[look.HairColor].Name, Place(look.HairColor, colors.Length), Air, y);
            y += Colors(_hairColor, HairColors, look.HairColor, y);
            if (!hasTips) return y;
            bool asRoots = look.HairTip == 0;
            y += Head(_pen, "Tips", asRoots ? "as the roots" : colors[look.HairTip - 1].Name, asRoots ? null : Place(look.HairTip - 1, colors.Length), Air, y);
            return y + Colors(_tips, HairColors, look.HairTip - 1, y);
        }

        private float DrawGear(TacSimAvatarProfile look)
        {
            float y = Air + 14f;
            y += Head(_pen, "Outfit", TacSimAvatarProfile.OutfitNames[look.Outfit], null, Air, y) - 4f;
            y += _outfits.Show(TacSimAvatarProfile.OutfitNames, look.Outfit, Air, y) + Before;
            _pen.Label("Gear", Air, y);
            y += LabelHigh;
            _pen.Hairline(Air, y, Wide);
            foreach (var piece in TacSimLookWords.GearOf(look.Archetype))
            {
                var row = RowOf(piece);
                row.Words.text = TacSimAvatarProfile.GetGearLabel(look.Archetype, piece);
                row.Tick.Show(look.HasGear(piece) ? TacSimTick.On : TacSimTick.Off);
                TacSimKitWords.Switch(row.Button, true);
                TacSimPanelColumn.Stand((RectTransform)row.Button.transform, Air, y, Wide, GearHigh - 1f);
                _pen.Hairline(Air, y + GearHigh - 1f, Wide);
                y += GearHigh;
            }
            return y + 12f;
        }

        private GearRow RowOf(AvatarGearFlags piece)
        {
            if (_gear.TryGetValue(piece, out var row)) return row;
            row = new GearRow { Button = TacSimBarParts.Flat(_content, GearName + piece, () => _look.TurnGear(piece)) };
            row.Tick = new TacSimKitTick(row.Button.transform);
            TacSimPanelColumn.Stand(row.Tick.Root, 2f, (GearHigh - TacSimKitTick.Size) / 2f, TacSimKitTick.Size, TacSimKitTick.Size);
            row.Words = TacSimBarParts.Word(row.Button.transform, _font, string.Empty, 13, FontStyle.Normal, TextAnchor.MiddleLeft, TacSimPalette.Text);
            TacSimFonts.Wear(row.Words, TacSimFace.Body);
            TacSimPanelColumn.Stand(row.Words.rectTransform, 30f, 0f, Wide - 30f, GearHigh - 1f);
            _gear.Add(piece, row);
            return row;
        }

        /// <summary>Whether a piece of gear is ticked, or null while it has no row.</summary>
        internal bool? IsTicked(AvatarGearFlags piece) => _gear.TryGetValue(piece, out var row) && row.Button.gameObject.activeInHierarchy ? row.Tick.State == TacSimTick.On : (bool?)null;

        private float DrawColors(TacSimAvatarProfile look)
        {
            float y = Air + 14f;
            void Row(TacSimKitSwatches row, string label, AvatarColorSwatch[] colors, Color[] inks, string hex)
            {
                // Every other outfit has colors of its own, and then these two are kept but not worn.
                bool isWorn = TacSimLookWords.WearsOwnColors(look);
                int? at = isWorn ? TacSimLookWords.PlaceOf(colors, hex) : null;
                y += Head(_pen, label, !isWorn ? "as the outfit" : at is { } place ? colors[place].Name : $"#{hex.ToUpperInvariant()}", at is { } one ? Place(one, colors.Length) : null, Air, y);
                y += Colors(row, inks, at, y);
            }
            Row(_suit, "Suit", TacSimAvatarProfile.PrimarySwatches, SuitColors, look.PrimaryHex);
            Row(_trim, "Visor and trim", TacSimAvatarProfile.AccentSwatches, TrimColors, look.AccentHex);
            return y;
        }

        private static float Colors(TacSimKitSwatches row, Color[] colors, int? picked, float y)
        {
            row.Root.anchoredPosition = new Vector2(Air, -y);
            return row.Show(colors, picked, Wide) + 20f;
        }

        /// <summary>Six choices in two rows of three, of which one is picked.</summary>
        private sealed class Grid
        {
            private const int InRow = 3;
            private const float High = TacSimKitButton.Wide, Between = 6f;
            private readonly string _name;
            private readonly Font _font;
            private readonly Action<int> _pick;
            private readonly List<TacSimLogButton> _buttons = new List<TacSimLogButton>();

            internal Grid(RectTransform into, string name, Font font, Action<int> pick)
            {
                (_name, _font, _pick) = (name, font, pick);
                Root = TacSimKitChoices.Root(into, name);
            }

            internal RectTransform Root { get; }

            /// <returns>Its height.</returns>
            internal float Show(IReadOnlyList<string> words, int picked, float x, float y)
            {
                float wide = (Wide - (InRow - 1) * Between) / InRow, high = Mathf.Ceil(words.Count / (float)InRow) * (High + Between) - Between;
                TacSimKitChoices.Place(Root, x, y, Wide, high);
                for (int i = 0; i < words.Count; i++)
                {
                    if (i == _buttons.Count)
                    {
                        int at = i;
                        var made = new TacSimLogButton(Root, $"{_name}_{at}", _font, string.Empty, 13, FontStyle.Bold, TacSimLogButton.Look.Pill);
                        made.Button.onClick.AddListener(() => _pick(at));
                        _buttons.Add(made);
                    }
                    var button = _buttons[i];
                    if (button.Word.text != words[i]) button.Say(words[i]);
                    if (button.IsOn != (i == picked)) button.IsOn = i == picked;
                    float from = Mathf.Round(i % InRow * (wide + Between)), to = Mathf.Round(i % InRow * (wide + Between) + wide);
                    TacSimPanelColumn.Stand(button.Root, from, i / InRow * (High + Between), to - from, High);
                }
                return high;
            }
        }
    }
}
