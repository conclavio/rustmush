using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>What a person or an offer is for the player.</summary>
    public enum TacSimMark
    {
        None,
        /// <summary>Has a quest to give.</summary>
        Offer,
        /// <summary>Takes a quest that is done.</summary>
        TurnIn,
        /// <summary>The quest of this person is in hand and not done.</summary>
        InHand,
        /// <summary>Wants a passage.</summary>
        Passenger,
        /// <summary>Can be hired.</summary>
        Crew,
        /// <summary>Cannot be used now.</summary>
        Blocked,
        /// <summary>Any other offer.</summary>
        Dot
    }

    /// <summary>
    /// The small box with a letter that stands beside a person or an offer. Each mark has a letter or a shape of its own, so that
    /// nobody has to go by the color.
    /// </summary>
    internal static class TacSimMarkBox
    {
        internal const float Size = 22f;

        /// <param name="size">22 beside a name in a list, and 30 beside the title of a panel.</param>
        internal static RectTransform Make(Transform parent, Font font, float size = Size)
        {
            var box = TacSimBarParts.Box(parent, "Mark");
            box.anchorMin = box.anchorMax = box.pivot = Vector2.up;
            box.sizeDelta = new Vector2(size, size);
            var fill = box.gameObject.AddComponent<Image>();
            TacSimUiTheme.ApplySlotChrome(fill, TacSimPalette.PanelSolid);
            fill.raycastTarget = false;
            var letter = TacSimBarParts.Word(box, font, string.Empty, size < 30f ? 13 : 17, FontStyle.Bold, TextAnchor.MiddleCenter, TacSimPalette.Text);
            TacSimFonts.Wear(letter, TacSimFace.Readout);
            TacSimBarParts.Place(letter.rectTransform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            var dot = TacSimBarParts.Box(box, "Dot").gameObject.AddComponent<Image>();
            dot.sprite = TacSimBarParts.Of(TacSimBarParts.Shape.Dot);
            dot.color = TacSimPalette.TextMuted;
            dot.raycastTarget = false;
            var middle = new Vector2(0.5f, 0.5f);
            TacSimBarParts.Place(dot.rectTransform, middle, middle, new Vector2(-4f, -4f), new Vector2(4f, 4f));
            Show(box, TacSimMark.None);
            return box;
        }

        /// <param name="ink">Another color than that of the mark: a panel has one color for its line, its kicker and its mark. Null for the mark of a quest that is not done.</param>
        internal static void Show(RectTransform box, TacSimMark mark, Color? ink = null)
        {
            box.gameObject.SetActive(mark != TacSimMark.None);
            var (says, color) = mark switch
            {
                TacSimMark.Offer => ("!", TacSimPalette.Amber),
                TacSimMark.TurnIn => ("?", TacSimPalette.Amber),
                TacSimMark.InHand => ("?", TacSimPalette.TextMuted),
                TacSimMark.Passenger => ("$", TacSimPalette.Green),
                TacSimMark.Crew => ("#", TacSimPalette.Cyan),
                TacSimMark.Blocked => ("×", TacSimPalette.Red),
                _ => (string.Empty, new Color(0f, 0f, 0f, 0f)),
            };
            if (ink is { } other && mark != TacSimMark.None) color = other;
            var letter = box.GetComponentInChildren<Text>(true);
            letter.text = says;
            letter.color = color;
            box.Find("Dot").gameObject.SetActive(mark == TacSimMark.Dot);
            // The one that is not done has the letter of the one that is, so its line is dashed.
            box.GetComponent<TacSimChrome>().Wear(new TacSimSkin(new Color(0f, 0f, 0f, 0f), color), dashed: mark == TacSimMark.InHand);
        }
    }
}
