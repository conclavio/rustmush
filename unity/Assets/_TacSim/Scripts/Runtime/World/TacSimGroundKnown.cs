using System;
using TacSim.Core;
using UnityEngine;

namespace TacSim.World
{
    /// <summary>
    /// What the client knows of the ground where the ship stands: the newest map around the rig that the player looks at, and the newest one of the whole
    /// site. They are of one feed and have nothing else in common: the distances of the second are from the pad, so it gives the picture of the whole
    /// site and the place of the ship, and never a row, a distance or a step of a quest.
    /// </summary>
    internal sealed class TacSimGroundKnown
    {
        /// <summary>The newest map around the picked rig, or null before the first one.</summary>
        internal TacSimSiteView Site { get; private set; }
        internal TacSimGroundMapData Near { get; private set; }
        internal TacSimGroundMapData Whole { get; private set; }
        /// <summary>Why the newest answer for the picked rig has no map, in the server's words, or null.</summary>
        internal string Refused { get; private set; }
        /// <summary>The same of the whole site.</summary>
        internal string WholeRefused { get; private set; }
        /// <summary>Counts what was read, so that a part sees that there is something new.</summary>
        internal int Changes { get; private set; }

        private Vector2? _shipNear;
        /// <summary>
        /// The ship on its pad, in meters, or null while nobody has told. The map around a rig has it to the cell, and only while the pad is in sight: that
        /// place holds then, also under a rig that stands on it. The map of the whole site has it to 80 m.
        /// </summary>
        internal Vector2? Ship => _shipNear ?? Whole?.Ship;

        private (int Rig, string Family)? _wanted;
        /// <summary>The wish has not gone out yet, and how many questions are on their way.</summary>
        private bool _waits;
        private int _sent;

        /// <summary>The player looks at this rig and this ore now.</summary>
        internal void Wants(int rig, string family)
        {
            // The same once more is no other view.
            if (_wanted == (rig, family ?? string.Empty)) return;
            (_wanted, _waits) = ((rig, family ?? string.Empty), true);
        }
        /// <summary>That question has gone out.</summary>
        internal void HasAsked() => (_waits, _sent) = (false, _sent + 1);

        /// <summary>
        /// Takes a map around a rig. False for the answer to a question from before the player picked another rig or another ore, while the newer answer
        /// is still to come: the answers come in the order of the questions, so the last one counts, whatever it is of.
        /// </summary>
        internal bool TakeNear(JsonNode frame)
        {
            var site = frame["site"];
            bool isOfAnother = _wanted is { } wanted && (site["addressed"].IsNumber && site.Int("addressed") != wanted.Rig
                || wanted.Family.Length > 0 && site.Str("family_word", wanted.Family) != wanted.Family);
            if (isOfAnother && (_waits || _sent > 1))
            {
                _sent = Math.Max(0, _sent - 1);
                return false;
            }
            _sent = 0;
            string was = Site?.Site;
            Site = TacSimSiteView.Read(frame);
            Near = TacSimGroundMapData.Read(frame);
            Refused = null;
            if (was != null && was != Site.Site) (Whole, _shipNear) = (null, null);
            _shipNear = Near?.Ship ?? _shipNear;
            Changes++;
            return true;
        }

        private bool _asksWhole;
        internal void AsksWhole() => _asksWhole = true;
        /// <summary>The player has the map of the whole site before them, so each status of a rig asks for it again.</summary>
        internal bool ShowsWhole { get; set; }

        internal void TakeWhole(JsonNode frame)
        {
            _asksWhole = false;
            Whole = TacSimGroundMapData.Read(frame) ?? Whole;
            WholeRefused = null;
            Changes++;
        }

        /// <summary>A frame without a site: the newest map stands, and it is old. It does not say which question it answers, and both get the same one.</summary>
        internal void TakeRefusal(string title)
        {
            Refused = title;
            if (_asksWhole) WholeRefused = title;
            _asksWhole = false;
            Changes++;
        }

        /// <summary>The ship is at another place, or another character plays.</summary>
        internal void Forget()
        {
            (Site, Near, Whole, Refused, WholeRefused, _shipNear, _wanted, _asksWhole) = (null, null, null, null, null, null, null, false);
            (_waits, _sent) = (false, 0);
            ShowsWhole = false;
            Changes++;
        }
    }

    /// <summary>
    /// When the client asks for `site.map`. The server lets a connection ask for 30 things at once and for 10 in a second after that, of all feeds
    /// together (`mush-session`, `flood_burst` and `flood_rate`), and what is more it does not answer. Orders have an allowance of their own. So each of
    /// the three uses asks at most once in a second while it wants the same thing, and four times while the player picks. What comes too early waits, and
    /// the last wish counts. With a status of each of four rigs in each frame that is three questions in a second.
    /// </summary>
    internal sealed class TacSimSiteAsks
    {
        internal enum Use { Near, Quest, Whole }
        internal const float Again = 1f, AnotherAfter = 0.25f;

        private sealed class One
        {
            internal (string View, int Rig, string Family) Sent, Wanted;
            internal float SentAt = float.NegativeInfinity;
            internal bool Waits;
        }
        private readonly One[] _uses = { new One(), new One(), new One() };
        private readonly Action<Use, string, int, string> _send;

        internal TacSimSiteAsks(Action<Use, string, int, string> send) => _send = send;

        internal void Want(Use use, string view, int rig, string family)
        {
            var one = _uses[(int)use];
            one.Wanted = (view, rig, family ?? string.Empty);
            one.Waits = true;
            Step();
        }

        /// <summary>In each frame.</summary>
        internal void Step()
        {
            float now = Time.unscaledTime;
            for (int i = 0; i < _uses.Length; i++)
            {
                var one = _uses[i];
                if (!one.Waits || now - one.SentAt < (one.Wanted == one.Sent ? Again : AnotherAfter)) continue;
                one.Waits = false;
                (one.Sent, one.SentAt) = (one.Wanted, now);
                _send((Use)i, one.Wanted.View, one.Wanted.Rig, one.Wanted.Family);
            }
        }

        /// <summary>The connection is gone, or the ground is another one.</summary>
        internal void Forget()
        {
            for (int i = 0; i < _uses.Length; i++) _uses[i] = new One();
        }
    }
}
