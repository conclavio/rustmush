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
        private bool _asking;
        private bool _open;

        public TacSimReadingPane(GameObject viewport, Func<Transform, Text> newText, string intro)
        {
            _newText = newText;
            _intro = intro;
            var column = new GameObject("Answer", typeof(RectTransform)).AddComponent<VerticalLayoutGroup>();
            column.transform.SetParent(viewport.transform, false);
            column.childControlWidth = true;
            column.childControlHeight = true;
            column.childForceExpandWidth = true;
            column.childForceExpandHeight = false;
            _content = column.GetComponent<RectTransform>();
            TacSimEconomyPanels.MakeScrolling(viewport, _content);
            Clear();
        }

        public string Shown => string.Join("\n", _blocks.Select(b => b.text));

        public void Clear() => Say(_intro);

        /// <summary>Shows words of the client in place of an answer.</summary>
        public void Say(string words)
        {
            _open = false;
            Empty();
            _blocks[0].text = words;
        }

        /// <summary>Sends the command, and shows what is answered to it.</summary>
        public void Ask(string command, Action<string> send)
        {
            if (string.IsNullOrEmpty(command)) return;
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
                _content.anchoredPosition = Vector2.zero;
            }
            if (!_open || string.IsNullOrWhiteSpace(richLine) || _lines >= MaxLines) return;
            _lines++;
            var block = _blocks[_blocks.Count - 1];
            if (block.text.Length > 0 && block.text.Length + richLine.Length > BlockChars) block = AddBlock();
            block.text = block.text.Length == 0 ? richLine : block.text + "\n" + richLine;
        }

        private void Empty()
        {
            _lines = 0;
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
