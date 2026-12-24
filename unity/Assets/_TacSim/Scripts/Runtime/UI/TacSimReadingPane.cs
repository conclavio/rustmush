using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// A pane for what a player only reads: a press asks for it, and the server's answer shows as it came. The pane keeps
    /// that answer until its next press. No line says that an answer is over, so the next command of any kind ends it.
    /// A window that draws a list from a feed says it here too, because the pane scrolls and holds a long text.
    /// </summary>
    public sealed class TacSimReadingPane
    {
        /// <summary>One Text draws some 16,000 characters and no more, so a long answer goes on in a further block.</summary>
        private const int BlockChars = 12000;

        /// <summary>
        /// More than a page of an archive can hold (four chunks of 16 KiB, some 500 events). The answer comes first, so
        /// what is left out after that is no part of it.
        /// </summary>
        private const int MaxLines = 1000;

        private readonly Func<Transform, Text> _newText;
        private readonly RectTransform _content;
        private readonly string _intro;
        private readonly List<Text> _blocks = new List<Text>();
        private int _lines;
        private string _said;
        private bool _asking;
        private bool _open;

        public TacSimReadingPane(GameObject viewport, Func<Transform, Text> newText, string intro)
        {
            _newText = newText;
            _intro = intro;
            _content = AddColumn(viewport, 0f, rowsHaveOwnHeight: false);
            Clear();
        }

        /// <summary>
        /// A column in <paramref name="viewport"/> that scrolls. Its rows are as wide as it is, and as high as they say
        /// themselves or as their text needs.
        /// </summary>
        internal static RectTransform AddColumn(GameObject viewport, float spacing, bool rowsHaveOwnHeight)
        {
            var column = new GameObject("Column", typeof(RectTransform)).AddComponent<VerticalLayoutGroup>();
            column.transform.SetParent(viewport.transform, false);
            column.spacing = spacing;
            column.childControlWidth = true;
            column.childControlHeight = !rowsHaveOwnHeight;
            column.childForceExpandWidth = true;
            column.childForceExpandHeight = false;
            var content = column.GetComponent<RectTransform>();
            TacSimEconomyPanels.MakeScrolling(viewport, content);
            return content;
        }

        public string Shown => string.Join("\n", _blocks.Select(b => b.text));

        /// <summary>
        /// It shows an answer that the player asked for, or waits for one. A window that also draws a feed here leaves it
        /// alone until <see cref="Clear"/>.
        /// </summary>
        public bool Reads { get; private set; }

        public void Clear() => Say(_intro);

        /// <summary>
        /// Shows words of the client in place of an answer. The same words again change nothing, so a window can draw as
        /// often as it likes.
        /// </summary>
        public void Say(string words)
        {
            _open = false;
            Reads = false;
            if (words == _said) return;
            Empty();
            _said = words;
            foreach (string line in words.Split('\n')) Add(line);
        }

        /// <summary>For a further text that the player opens in the same pane.</summary>
        public void ToTop() => _content.anchoredPosition = Vector2.zero;

        /// <summary>Sends the command, and shows what is answered to it.</summary>
        public void Ask(string command, Action<string> send)
        {
            if (string.IsNullOrEmpty(command)) return;
            Reads = true;
            _asking = true;
            send?.Invoke(command);
            _asking = false;
        }

        /// <summary>A line of the open window's log. `begins` marks the echo of a command, which begins an answer.</summary>
        public void Show(string richLine, bool begins)
        {
            if (begins)
            {
                _open = _asking;
                if (!_open) return;
                Empty();
                ToTop();
            }
            if (_open && !string.IsNullOrWhiteSpace(richLine)) Add(richLine);
        }

        /// <summary>
        /// The same for the strip that all desks of a window share. A command that was asked somewhere else empties it, so
        /// that an old answer does not stand there as the answer to the last press. A query that a window sends by itself
        /// has an echo without words, and it empties nothing.
        /// </summary>
        public void ShowLast(string richLine, bool begins)
        {
            if (begins && !_asking && !string.IsNullOrEmpty(richLine)) Clear();
            else Show(richLine, begins);
        }

        private void Add(string richLine)
        {
            if (_lines >= MaxLines) return;
            _lines++;
            var block = _blocks[_blocks.Count - 1];
            if (block.text.Length > 0 && block.text.Length + richLine.Length > BlockChars) block = AddBlock();
            block.text = block.text.Length == 0 ? richLine : block.text + "\n" + richLine;
        }

        private void Empty()
        {
            _lines = 0;
            _said = null;
            foreach (var block in _blocks) UnityEngine.Object.DestroyImmediate(block.gameObject);
            _blocks.Clear();
            AddBlock();
        }

        private Text AddBlock()
        {
            var block = _newText(_content);
            TacSimEconomyPanels.LetGrow(block);
            _blocks.Add(block);
            return block;
        }
    }
}
