using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Core;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>A good in the bar of the hold.</summary>
    internal readonly struct TacSimHoldBarPart
    {
        internal readonly string Key, Words;
        internal readonly long Kg;

        internal TacSimHoldBarPart(string key, string words, long kg) => (Key, Words, Kg) = (key, words, kg);
    }

    /// <summary>
    /// The hold as one bar, cut by good, in the order of the list. Three fills take turns, so that two neighbors never look the same. A good stands under its
    /// part where that is wide enough, and the list has every one. A press on a part opens the row of its good.
    /// </summary>
    internal sealed class TacSimHoldBar
    {
        internal const float High = 14f, Between = 2f, Least = 3f, NamedFrom = 150f;
        internal const string PartName = "HoldBar_";
        private const float NamesTop = 19f, NameLine = 16f, InName = 8f;

        private sealed class Part
        {
            public Button Press;
            public Image Fill, Tick;
            public Text Name;
            public string Key;
        }

        private readonly Font _font;
        private readonly Action<string> _open;
        private readonly RectTransform _root;
        private readonly List<Part> _parts = new List<Part>();

        /// <param name="open">A press on the part of the good with this key.</param>
        internal TacSimHoldBar(Transform into, Font font, Action<string> open)
        {
            (_font, _open) = (font, open);
            _root = TacSimKitChoices.Root(into, "HoldBar");
            var track = TacSimBarParts.Box(_root, "HoldBarTrack").gameObject.AddComponent<Image>();
            track.color = TacSimPalette.Track;
            track.raycastTarget = false;
            TacSimBarParts.Place(track.rectTransform, new Vector2(0f, 1f), Vector2.one, new Vector2(0f, -High), Vector2.zero);
        }

        internal RectTransform Root => _root;
        /// <summary>Where each part begins and how wide it is.</summary>
        internal IReadOnlyList<(string Key, float X, float Width)> Places { get; private set; } = Array.Empty<(string, float, float)>();
        /// <summary>The names that stand under it.</summary>
        internal IEnumerable<string> Names => _parts.Where(part => part.Name.gameObject.activeInHierarchy).Select(part => part.Name.text);
        internal Button PressOf(string key) => _parts.Find(part => part.Key == key && part.Press.gameObject.activeSelf)?.Press;

        /// <summary>
        /// The parts of a bar of this width. Each has its share of the limit and no less than <see cref="Least"/>. What the smallest ones take too much the
        /// largest ones give, so that the last one never ends behind the bar.
        /// </summary>
        internal static List<(float X, float Width)> Cut(IReadOnlyList<long> kg, long limitKg, float width)
        {
            long all = Math.Max(limitKg, kg.Sum());
            var places = new List<(float X, float Width)>();
            if (all <= 0L || kg.Count == 0) return places;
            var wide = kg.Select(one => Mathf.Max(Least, Mathf.Round(one / (float)all * width) - Between)).ToArray();
            // Behind the last one is no other part.
            wide[wide.Length - 1] += Between;
            float over = wide.Sum() + Between * (kg.Count - 1) - width;
            while (over > 0f)
            {
                int most = Array.IndexOf(wide, wide.Max());
                float gives = Mathf.Min(over, wide[most] - Least);
                if (gives <= 0f) break;
                // Not all of it from one: two of the same size stay alike.
                gives = Mathf.Min(gives, Mathf.Max(1f, Mathf.Ceil(over / kg.Count)));
                wide[most] -= gives;
                over -= gives;
            }
            float x = 0f;
            foreach (float one in wide)
            {
                places.Add((x, one));
                x += one + Between;
            }
            return places;
        }

        internal void Draw(IReadOnlyList<TacSimHoldBarPart> goods, long limitKg, float x, float y, float width)
        {
            TacSimKitChoices.Place(_root, x, y, width, NamesTop + NameLine);
            var places = Cut(goods.Select(good => good.Kg).ToList(), limitKg, width);
            while (_parts.Count < goods.Count) _parts.Add(Make(_parts.Count));
            var shown = new List<(string, float, float)>();
            for (int i = 0; i < _parts.Count; i++)
            {
                var part = _parts[i];
                bool on = i < places.Count;
                TacSimKitWords.Switch(part.Press, on);
                bool named = on && places[i].Width >= NamedFrom;
                TacSimKitWords.Switch(part.Name, named);
                TacSimKitWords.Switch(part.Tick, named);
                if (!on)
                {
                    part.Key = null;
                    continue;
                }
                var (from, wide) = places[i];
                part.Key = goods[i].Key;
                part.Press.name = PartName + part.Key;
                shown.Add((part.Key, from, wide));
                TacSimPanelColumn.Stand((RectTransform)part.Press.transform, from, 0f, wide, High);
                TacSimPanelColumn.Stand(part.Fill.rectTransform, 0f, 0f, wide, High);
                if (!named) continue;
                TacSimPanelColumn.Stand(part.Tick.rectTransform, from, NamesTop, 1f, NameLine);
                part.Name.text = TacSimKitWords.Cut(goods[i].Words, wide - InName, words =>
                {
                    part.Name.text = words;
                    return Mathf.Ceil(part.Name.preferredWidth);
                });
                TacSimPanelColumn.Stand(part.Name.rectTransform, from + InName, NamesTop, wide - InName, NameLine);
            }
            Places = shown;
        }

        private Part Make(int at)
        {
            var part = new Part();
            part.Press = TacSimBarParts.Flat(_root, PartName, () =>
            {
                if (part.Key != null) _open(part.Key);
            });
            part.Fill = TacSimBarParts.Box(part.Press.transform, "Fill").gameObject.AddComponent<Image>();
            part.Fill.raycastTarget = false;
            // Light, hatched, and a good deal darker: the light one follows it.
            part.Fill.color = at % 3 == 1 ? Color.white : at % 3 == 2 ? TacSimPalette.TextOff : TacSimPalette.TextSecondary;
            if (at % 3 == 1)
            {
                part.Fill.sprite = TacSimKitBar.Hatch(mirrored: false, dark: false);
                part.Fill.type = Image.Type.Tiled;
            }
            part.Tick = TacSimBarParts.Box(_root, "Tick").gameObject.AddComponent<Image>();
            part.Tick.color = TacSimPalette.ControlBorder;
            part.Tick.raycastTarget = false;
            part.Name = TacSimBarParts.Word(_root, _font, string.Empty, 12, FontStyle.Normal, TextAnchor.UpperLeft, TacSimPalette.TextSecondary);
            TacSimKitWords.OpenLines(part.Name);
            return part;
        }
    }
}
