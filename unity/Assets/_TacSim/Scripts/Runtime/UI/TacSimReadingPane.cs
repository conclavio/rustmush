using System;
using System.Collections.Generic;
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
        private const int MaxLines = 120;

        private readonly Text _text;
        private readonly string _intro;
        private readonly List<string> _lines = new List<string>();
        private bool _asking;
        private bool _open;

        public TacSimReadingPane(GameObject viewport, Text text, string intro)
        {
            _text = text;
            _intro = intro;
            TacSimEconomyPanels.MakeScrolling(viewport, text);
            Clear();
        }

        public string Shown => _text.text;

        public void Clear() => Say(_intro);

        /// <summary>Shows words of the client in place of an answer.</summary>
        public void Say(string words)
        {
            _open = false;
            _lines.Clear();
            _text.text = words;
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
                _lines.Clear();
                _text.rectTransform.anchoredPosition = Vector2.zero;
            }
            if (!_open || string.IsNullOrWhiteSpace(richLine)) return;
            _lines.Add(richLine);
            if (_lines.Count > MaxLines) _lines.RemoveAt(0);
            _text.text = string.Join("\n", _lines);
        }
    }
}
