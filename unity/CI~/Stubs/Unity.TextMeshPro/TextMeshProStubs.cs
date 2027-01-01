// Stubs for the `Unity.TextMeshPro` assembly.

namespace TMPro
{
    public enum TextAlignmentOptions { TopLeft, Top, TopRight, Left, Center, Right, BottomLeft, Bottom, BottomRight }
    public enum FontStyles { Normal = 0, Bold = 1, Italic = 2 }
    public enum TextWrappingModes { NoWrap = 0, Normal = 1, PreserveWhitespace = 2, PreserveWhitespaceNoWrap = 3 }
    public enum TextOverflowModes { Overflow = 0, Ellipsis = 1, Masking = 2, Truncate = 3 }
    public class TMP_FontAsset : UnityEngine.ScriptableObject { }
    public class TMP_Settings : UnityEngine.ScriptableObject
    {
        public static TMP_FontAsset defaultFontAsset { get; set; }
    }
    public class TMP_Text : UnityEngine.UI.MaskableGraphic
    {
        public string text { get; set; } = string.Empty;
        public float fontSize { get; set; } = 24f;
        public FontStyles fontStyle { get; set; }
        public TextAlignmentOptions alignment { get; set; }
        public bool enableWordWrapping { get; set; }
        public TextWrappingModes textWrappingMode { get; set; }
        public TextOverflowModes overflowMode { get; set; }
        public bool richText { get; set; } = true;
        // As `Text` has it in its own stub.
        public virtual float preferredWidth => 8f * text.Length;
    }
    public class TextMeshPro : TMP_Text { }
    public class TextMeshProUGUI : TMP_Text { }
}
