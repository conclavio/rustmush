using System;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>What a text is for. Each has one file of IBM Plex under `Fonts/Resources/Plex`.</summary>
    public enum TacSimFace
    {
        /// <summary>All that is read as a sentence.</summary>
        Body,
        /// <summary>A name, a button, or a word that stands out.</summary>
        Strong,
        /// <summary>The hint in an empty box, and words that are not the game's own.</summary>
        Slanted,
        /// <summary>A small caption in capitals, with some air between its letters.</summary>
        Label,
        /// <summary>The name of a window, a place or a card.</summary>
        Title,
        /// <summary>Code, and what the player types as a command.</summary>
        Code,
        /// <summary>A figure that changes in its place, so that it does not jump.</summary>
        Number,
        /// <summary>One large figure.</summary>
        Readout,
        /// <summary>The name of a room on a map.</summary>
        Place
    }

    /// <summary>
    /// The typefaces of the client. Every text of the interface is made here, so that its face follows from its size, its
    /// style and its words. A weight is a file of its own: with <see cref="FontStyle.Bold"/> on the regular file the engine
    /// would only draw thicker lines. Without the files the client keeps the built-in font and its styles.
    /// </summary>
    public static class TacSimFonts
    {
        private const string BuiltIn = "LegacyRuntime.ttf";
        private const int TitleFrom = 17;
        private const int CaptionTo = 12;
        private const int LongestCaption = 32;

        /// <summary>The air after each letter of a caption, in parts of its size.</summary>
        internal const float CaptionTracking = 0.08f;
        /// <summary>
        /// The height of a line in parts of its size: in Plex, and in the built-in font that the heights of the windows were
        /// made for. Lines keep their old height, or the last one of many texts would be cut off.
        /// </summary>
        internal const float PlexLine = 1.3f;
        internal const float BuiltInLine = 1.15f;

        /// <summary>The files, in the order of <see cref="TacSimFace"/>.</summary>
        internal static readonly string[] Files =
        {
            "IBMPlexSans-Regular", "IBMPlexSans-SemiBold", "IBMPlexSans-Italic", "IBMPlexSansCondensed-SemiBold", "IBMPlexSansCondensed-SemiBold",
            "IBMPlexMono-Regular", "IBMPlexMono-Medium", "IBMPlexMono-SemiBold", "IBMPlexSansCondensed-Medium"
        };

        private static readonly Font[] Faces = new Font[Files.Length];
        private static readonly bool[] Missing = new bool[Files.Length];
        private static Func<string, Font> _load = FromResources;

        private static Font FromResources(string file) => Resources.Load<Font>("Plex/" + file);

        /// <summary>For the tests: where the files come from, or null for the client's own.</summary>
        internal static void LoadFrom(Func<string, Font> load)
        {
            _load = load ?? FromResources;
            Array.Clear(Faces, 0, Faces.Length);
            Array.Clear(Missing, 0, Missing.Length);
        }

        /// <summary>The typeface, or null when its file is not there.</summary>
        public static Font Of(TacSimFace face)
        {
            int at = (int)face;
            if (Faces[at] == null && !Missing[at])
            {
                Faces[at] = _load(Files[at]);
                Missing[at] = Faces[at] == null;
            }
            return Faces[at];
        }

        /// <summary>The font of plain text, also without the files.</summary>
        public static Font Base
        {
            get
            {
                var font = Of(TacSimFace.Body);
                if (font == null) font = Resources.GetBuiltinResource<Font>(BuiltIn);
                return font != null ? font : Font.CreateDynamicFontFromOSFont("Consolas", 14);
            }
        }

        /// <summary>A text of the interface. What it does with long lines, with markup and with the mouse is left as the engine has it.</summary>
        /// <param name="otherwise">The font when the files are not there.</param>
        public static Text CreateText(Transform parent, string name, Font otherwise, string content, int size, FontStyle style, TextAnchor align, Color color)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(TacSimText));
            go.transform.SetParent(parent, false);
            var text = go.GetComponent<TacSimText>();
            text.font = otherwise != null ? otherwise : Base;
            text.text = content;
            text.fontSize = size;
            text.alignment = align;
            text.color = color;
            Dress(text, style);
            return text;
        }

        /// <summary>Gives a text the face for its size and its words, also for words that it gets later. Use this in place of a new <see cref="Text.fontStyle"/>.</summary>
        public static void Dress(Text text, FontStyle style)
        {
            if (!Wear(text, FaceOf(text, style))) text.fontStyle = style;
            else if (text is TacSimText ours) ours.Asked = style;
        }

        internal static TacSimFace FaceOf(Text text, FontStyle style)
        {
            bool onButton = text.transform.parent != null && text.transform.parent.GetComponent<Button>() != null;
            return FaceFor(text.text, text.fontSize, style, onButton);
        }

        /// <summary>Whether all letters of the face are bold.</summary>
        internal static bool IsBold(TacSimFace face) => face == TacSimFace.Strong || face == TacSimFace.Label || face == TacSimFace.Title || face == TacSimFace.Readout;

        /// <summary>Gives a text this face. False, and nothing changed, when its file is not there.</summary>
        public static bool Wear(Text text, TacSimFace face)
        {
            var font = Of(face);
            if (font == null) return false;
            text.font = font;
            text.fontStyle = FontStyle.Normal;
            if (!(text is TacSimText ours)) return true;
            ours.Face = face;
            ours.Asked = null;
            ours.lineSpacing = BuiltInLine / PlexLine;
            ours.LineSlack = PlexLine - BuiltInLine;
            ours.Tracking = face == TacSimFace.Label ? CaptionTracking : 0f;
            return true;
        }

        /// <summary>For a box that takes code or a command. Its hint stays plain.</summary>
        public static void WearCode(InputField box, bool code = true)
        {
            if (box != null && box.textComponent != null) Wear(box.textComponent, code ? TacSimFace.Code : TacSimFace.Body);
        }

        /// <summary>The words of a button are never a caption: they would look like the caption over a list.</summary>
        internal static TacSimFace FaceFor(string words, int size, FontStyle style, bool onButton)
        {
            if (style == FontStyle.Italic) return TacSimFace.Slanted;
            if (style == FontStyle.Normal) return TacSimFace.Body;
            if (size >= TitleFrom) return TacSimFace.Title;
            return !onButton && size <= CaptionTo && IsCaption(words) ? TacSimFace.Label : TacSimFace.Strong;
        }

        /// <summary>Short, on one line, and all in capitals.</summary>
        internal static bool IsCaption(string words)
        {
            if (string.IsNullOrEmpty(words) || words.Length > LongestCaption) return false;
            int capitals = 0;
            foreach (char letter in words)
            {
                if (letter == '\n' || letter == '<' || char.IsLower(letter)) return false;
                if (char.IsUpper(letter)) capitals++;
            }
            return capitals > 1;
        }
    }
}
