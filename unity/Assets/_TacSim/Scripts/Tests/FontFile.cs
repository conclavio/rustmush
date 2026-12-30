using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace TacSim.Tests
{
    /// <summary>
    /// What a font file says of its letters. CI has no engine that draws, so the tests measure words with this. The engine
    /// rounds each letter to whole pixels, and so does <see cref="Width"/>.
    /// </summary>
    internal sealed class FontFile
    {
        internal const string Folder = "unity/Assets/_TacSim/Fonts/Resources/Plex/";

        private readonly byte[] _bytes;
        private readonly Dictionary<string, int> _tables = new Dictionary<string, int>();
        private readonly Dictionary<int, int> _glyphs = new Dictionary<int, int>();
        private readonly int _perEm;
        private readonly int _widths;

        /// <summary>The height of a line in parts of the size.</summary>
        public float Line { get; }
        public int Weight { get; }

        public FontFile(string name)
        {
            string file = Folder + name + ".ttf";
            _bytes = File.ReadAllBytes(Path.Combine(RecordedPortServer.Root(file), file));
            for (int i = 0; i < Word(4); i++)
                _tables[new string(_bytes.Skip(12 + 16 * i).Take(4).Select(b => (char)b).ToArray())] = Long(20 + 16 * i);
            _perEm = Word(_tables["head"] + 18);
            int lines = _tables["hhea"];
            _widths = Word(lines + 34);
            Line = (Signed(lines + 4) - Signed(lines + 6) + Signed(lines + 8)) / (float)_perEm;
            Weight = Word(_tables["OS/2"] + 4);
            ReadGlyphs();
        }

        private int Word(int at) => _bytes[at] << 8 | _bytes[at + 1];
        private int Signed(int at) => (short)Word(at);
        private int Long(int at) => Word(at) << 16 | Word(at + 2);

        /// <summary>From the table of the characters of the Basic Multilingual Plane, which every font has.</summary>
        private void ReadGlyphs()
        {
            int map = _tables["cmap"];
            int table = Enumerable.Range(0, Word(map + 2)).Select(i => map + Long(map + 8 + 8 * i)).First(at => Word(at) == 4);
            int two = Word(table + 6);
            for (int i = 0; i < two; i += 2)
            {
                int end = Word(table + 14 + i), start = Word(table + 16 + two + i), delta = Word(table + 16 + 2 * two + i);
                int offsetAt = table + 16 + 3 * two + i, offset = Word(offsetAt);
                for (int letter = start; letter <= end && letter != 0xFFFF; letter++)
                {
                    int glyph = offset == 0 ? letter : Word(offsetAt + offset + 2 * (letter - start));
                    if (glyph != 0) glyph = (glyph + delta) & 0xFFFF;
                    if (glyph != 0) _glyphs[letter] = glyph;
                }
            }
        }

        public bool Has(char letter) => _glyphs.ContainsKey(letter);

        /// <summary>How far a letter moves the next one, in parts of the size.</summary>
        public float Advance(char letter)
        {
            if (!_glyphs.TryGetValue(letter, out int glyph)) throw new ArgumentException($"the font has no '{letter}'");
            return Word(_tables["hmtx"] + 4 * Math.Min(glyph, _widths - 1)) / (float)_perEm;
        }

        public float Width(string words, int size) => words.Sum(letter => (float)Math.Round(Advance(letter) * size));
    }
}
