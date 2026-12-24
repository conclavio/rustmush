// The tools of the Content Studio window: what the Tools panel shows for each, and how it reads their boxes.
using System;
using System.Collections.Generic;
using System.Globalization;

namespace TacSim.UI
{
    /// <summary>One box of a tool.</summary>
    internal sealed class StudioToolField
    {
        public string Label = string.Empty;
        /// <summary>The text that the box starts with.</summary>
        public Func<string> Start = () => string.Empty;
        /// <summary>What the Next button of the box goes through; null for a box without one.</summary>
        public Func<IReadOnlyList<string>> Choices;
        /// <summary>The tool takes one of the choices and nothing else.</summary>
        public bool OnlyChoices;
        /// <summary>The tool runs with this box empty.</summary>
        public bool Optional;
    }

    /// <summary>One tool of the window: a name, its boxes, and what a press of Run does.</summary>
    internal sealed class StudioTool
    {
        public string Label = string.Empty;
        public string Note = string.Empty;
        public StudioToolField[] Fields = Array.Empty<StudioToolField>();
        /// <summary>Gives the text of the result box, or null when the status line says what happened.</summary>
        public Func<StudioToolInput, string> Run;
        /// <summary>The first press lists the changes and the second applies them, as for a repair button.</summary>
        public bool AsksFirst;
        /// <summary>
        /// The changes that <see cref="AsksFirst"/> lists. Null lists what the tool does to the open document.
        /// </summary>
        public Func<StudioToolInput, string> Changes;
        /// <summary>Where the view of the tab says why a press changed nothing.</summary>
        public Func<string> Says;
    }

    /// <summary>A box holds what its tool cannot take. The message is for the author.</summary>
    internal sealed class StudioToolProblem : Exception
    {
        public StudioToolProblem(string message) : base(message) { }
    }

    /// <summary>What the boxes of a tool hold when Run is pressed.</summary>
    internal sealed class StudioToolInput
    {
        private readonly StudioToolField[] _fields;
        private readonly string[] _values;

        public StudioToolInput(StudioToolField[] fields, string[] values)
        {
            _fields = fields;
            _values = values;
            for (int i = 0; i < fields.Length; i++)
            {
                values[i] = (values[i] ?? string.Empty).Trim();
                if (values[i].Length == 0)
                {
                    if (!fields[i].Optional) throw new StudioToolProblem($"Fill in \"{fields[i].Label}\" first.");
                }
                else if (fields[i].OnlyChoices && !Contains(fields[i].Choices(), values[i]))
                {
                    throw new StudioToolProblem($"\"{fields[i].Label}\" takes one of: {string.Join(", ", fields[i].Choices())}.");
                }
            }
        }

        private static bool Contains(IReadOnlyList<string> choices, string value)
        {
            for (int i = 0; i < choices.Count; i++)
                if (string.Equals(choices[i], value, StringComparison.Ordinal)) return true;
            return false;
        }

        /// <summary>All the boxes as one text, to tell one press from another.</summary>
        public string Key => string.Join("\n", _values);

        public string Text(int i) => _values[i];

        /// <summary>The text of a box, or null when it is empty.</summary>
        public string TextOrNull(int i) => _values[i].Length > 0 ? _values[i] : null;

        public bool Yes(int i) => _values[i] == "yes";

        public int? IntOrNull(int i)
        {
            if (_values[i].Length == 0) return null;
            if (int.TryParse(_values[i], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int v)) return v;
            throw new StudioToolProblem($"\"{_fields[i].Label}\" takes a whole number.");
        }

        public int Int(int i) => IntOrNull(i) ?? 0;

        /// <summary>The place in a list, which an author counts from 1.</summary>
        public int Index(int i)
        {
            int v = Int(i);
            if (v < 1) throw new StudioToolProblem($"\"{_fields[i].Label}\" counts from 1.");
            return v - 1;
        }

        public double? NumberOrNull(int i)
        {
            if (_values[i].Length == 0) return null;
            if (double.TryParse(_values[i], NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && !double.IsNaN(v) && !double.IsInfinity(v)) return v;
            throw new StudioToolProblem($"\"{_fields[i].Label}\" takes a number.");
        }

        public double Number(int i) => NumberOrNull(i) ?? 0.0;

        public char Glyph(int i)
        {
            if (_values[i].Length == 1) return _values[i][0];
            throw new StudioToolProblem($"\"{_fields[i].Label}\" takes one character.");
        }
    }
}
