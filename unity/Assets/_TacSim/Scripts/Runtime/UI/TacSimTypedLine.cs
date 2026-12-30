using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace TacSim.UI
{
    /// <summary>The keys that begin a line in the log, and what kind of line it is that the player typed.</summary>
    public static class TacSimTypedLine
    {
        private static readonly Func<KeyCode, bool> Held = Input.GetKey, Down = Input.GetKeyDown;

        public static bool ShiftHeld => Either(Held, KeyCode.LeftShift, KeyCode.RightShift);
        public static bool CtrlOrAltHeld => Either(Held, KeyCode.LeftControl, KeyCode.RightControl) || Either(Held, KeyCode.LeftAlt, KeyCode.RightAlt);

        /// <summary>`+`, `/` or `@`, or nothing. `@` and `+` stand on keys that fly and drive too, which Shift tells apart.</summary>
        /// <param name="typed">The characters of this frame, for keyboards that have the three elsewhere.</param>
        public static string BeginsWith(string typed, Func<KeyCode, bool> down, bool shift)
        {
            typed ??= string.Empty;
            if (down(KeyCode.Plus) || down(KeyCode.KeypadPlus) || shift && down(KeyCode.Equals) || typed.IndexOf('+') >= 0) return "+";
            if (!shift && down(KeyCode.Slash) || typed.IndexOf('/') >= 0) return "/";
            if (down(KeyCode.At) || shift && down(KeyCode.Alpha2) || typed.IndexOf('@') >= 0) return "@";
            return string.Empty;
        }

        /// <summary>
        /// Whether a line begins in this frame. The field has the focus only when the frame ends, and nobody knows whether the HUD
        /// or the cockpit reads the keys first. So each of them asks this, and the key does nothing else.
        /// </summary>
        public static bool Begins => !CtrlOrAltHeld && BeginsWith(Input.inputString, Down, ShiftHeld).Length > 0;

        private static bool Either(Func<KeyCode, bool> held, KeyCode left, KeyCode right) => held(left) || held(right);

        // ---- What kind of line it is --------------------------------------------------------------------------

        public const string Page = "page";
        public const string Whisper = "whisper";

        /// <summary>The commands that say something (`mush-core::commands::speech`). The server answers them with the speech itself.</summary>
        private static readonly string[] Speaks = { "say", "pose", "semipose", "@emit", "think" };

        /// <summary>
        /// Whether the line says something to somebody. All other lines are commands, and the server answers them in the tab System.
        /// </summary>
        /// <param name="channels">The words with which this player speaks on a channel.</param>
        public static bool IsSpeech(string line, IEnumerable<string> channels = null)
        {
            line = (line ?? string.Empty).Trim();
            if (line.Length > 1 && "\":;\\".IndexOf(line[0]) >= 0 || PrivateTalk(line).kind != null) return true;
            var (verb, words) = Split(line);
            return words.Length > 0 && Speaks.Concat(channels ?? Array.Empty<string>()).Contains(verb, StringComparer.OrdinalIgnoreCase);
        }

        /// <summary>`page` or `whisper` when the line speaks to one person, with the words that they read, and else null.</summary>
        public static (string kind, string words) PrivateTalk(string line)
        {
            var (verb, rest) = Split((line ?? string.Empty).Trim());
            string kind = verb.ToLowerInvariant() switch
            {
                Page or "p" => Page,
                Whisper => Whisper,
                _ => null,
            };
            // Without both a name and words the server only says how to write it.
            int at = rest.IndexOf('=');
            string words = rest.Substring(at + 1).Trim();
            return kind == null || at <= 0 || words.Length == 0 ? (null, null) : (kind, words);
        }

        private static (string verb, string words) Split(string line)
        {
            int end = line.IndexOf(' ');
            return end < 0 ? (line, string.Empty) : (line.Substring(0, end), line.Substring(end + 1).Trim());
        }
    }
}
