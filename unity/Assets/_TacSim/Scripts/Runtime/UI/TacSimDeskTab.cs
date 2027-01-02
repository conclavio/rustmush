using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Net;
using UnityEngine;

namespace TacSim.UI
{
    /// <summary>
    /// A tab of the trade window that is a desk with a sidebar: its sections, the one desk that every act of the tab goes through, and what the server has
    /// against them. So one act has one state wherever it stands. It knows nothing of what the sections are about: each page puts itself in, and what the
    /// whole tab reads hangs on the events. No class derives from it, since `tools/tacsim-shot` finds its fields by the type.
    /// </summary>
    internal sealed class TacSimDeskTab
    {
        private readonly TacSimHudController _hud;
        private readonly TradeTerminalTab _tab;
        private readonly IReadOnlyList<string> _sections;
        private string _room;

        /// <param name="bodyName">The name of the body in the scene.</param>
        /// <param name="sections">Their ids. It opens on the first one, and after that on the one that was open last.</param>
        internal TacSimDeskTab(TacSimHudController hud, TradeTerminalTab tab, string bodyName, Font font, IReadOnlyList<string> sections)
        {
            (_hud, _tab, _sections) = (hud, tab, sections);
            Body = (RectTransform)new GameObject(bodyName, typeof(RectTransform)).transform;
            hud.Terminal.Seat(Body);
            Body.gameObject.SetActive(false);
            Out = lines =>
            {
                foreach (string line in lines.Split('\n')) hud.SendCommand(line);
            };
            Acts = new TacSimKitDesk(Send, () => hud.WhyNothingGoes, () => IsSeen);
            Refusals = new TacSimActRefusals(Acts.IsOut, Draw);
            Host = new TacSimDeskHost(hud, Body, font, Acts) { Sides = () => Sides() };
            Host.OnTurned += () => OpenSection = Host.Section;
            Host.Turn(sections[0]);
            // The line of an act came or went, and a row of another part can read the same act.
            Acts.OnChanged += Draw;
        }

        internal RectTransform Body { get; }
        /// <summary>The desk of every act in the tab. An act says itself which section it waits for (<see cref="TacSimAct.Reads"/>).</summary>
        internal TacSimKitDesk Acts { get; }
        internal TacSimDeskHost Host { get; }
        /// <summary>What the server says against the acts of the tab, at once and late.</summary>
        internal TacSimActRefusals Refusals { get; }
        /// <summary>The id of the act that went out last, or null. What the server says late without a name is about that one.</summary>
        internal string LastAct { get; private set; }
        /// <summary>The store of the connection, for a page that reads a section of its own. Null without one.</summary>
        internal PortFeedStore Feeds { get; private set; }

        /// <summary>The id of the open section, such as `Overview`. `tools/tacsim-shot` reads it by this name.</summary>
        public string OpenSection { get; private set; } = string.Empty;

        /// <summary>Every section has its page. Until then the window does not offer the tab.</summary>
        internal bool Stands => _sections.All(section => Host.PageOf(section) != null);

        /// <summary>The window offers the tab. `tools/tacsim-shot` reads it by this name.</summary>
        internal bool IsOffered { get; private set; }

        /// <summary>The window asks it at each draw whether it offers the tab.</summary>
        internal bool Offer() => IsOffered = Stands;

        /// <summary>It is the open tab of an open window, and the help does not stand in its place. A first press does not live on elsewhere.</summary>
        internal bool IsSeen => _hud.Terminal.IsSeen && _hud.ActiveTradeTab == _tab && Body.gameObject.activeSelf;
        /// <summary>It is the open tab of an open window, also while another window lies over it. Then it asks for what it shows.</summary>
        internal bool IsOpen { get; private set; }

        /// <summary>The sidebar as it is now, with what is counted. It is asked at each draw.</summary>
        internal Func<IReadOnlyList<TacSimKitSideGroup>> Sides { get; set; } = Array.Empty<TacSimKitSideGroup>;
        /// <summary>How the lines of an act go out. Without another way each one is sent at once.</summary>
        internal Action<string> Out { get; set; }

        /// <summary>The feeds brought something: take it in. The window draws the open tab right after.</summary>
        internal event Action OnRead;
        /// <summary>In every frame, also while the tab is closed (<see cref="IsOpen"/>): ask for what the whole tab reads.</summary>
        internal event Action OnFollow;
        /// <summary>Ask the server again for what the whole tab reads.</summary>
        internal event Action OnAsk;
        /// <summary>The player came to another room. What can be done with a thing goes by that, and no hint says it.</summary>
        internal event Action OnRoom;
        /// <summary>Another character plays.</summary>
        internal event Action OnReset;

        internal void Put(string section, ITacSimDeskPage page) => Host.Put(section, page);

        /// <summary>Opens a section, without a draw. Null leaves the one that was open last.</summary>
        internal void Turn(string section)
        {
            if (section != null) Host.Turn(section);
        }

        // ---- What it sends and hears ------------------------------------------------------------------------------------

        /// <summary>The way out of the desk. Each act has its refusal under its own row, so the act is noted before anything goes.</summary>
        private void Send(string lines)
        {
            Refusals.Forget(LastAct);
            LastAct = Acts.Pressing;
            Refusals.Went(LastAct, lines);
            Out(lines);
        }

        /// <summary>A line of the client went to the server, from wherever.</summary>
        internal void Sent(string line) => Refusals.Sent(line);
        internal void Hear(in TacSimLogLine line) => Refusals.Hear(line);

        // ---- The frame --------------------------------------------------------------------------------------------------

        /// <summary>In every frame. It asks for nothing while it is not the open tab.</summary>
        internal void FollowFeeds(bool isOpen, PortFeedStore feeds)
        {
            (Feeds, IsOpen) = (feeds, isOpen);
            Host.SetSeen(isOpen);
            OnFollow?.Invoke();
        }

        internal void Read() => OnRead?.Invoke();

        internal void Draw() => Host.Draw();

        /// <summary>In each frame while the tab is open.</summary>
        internal void Follow() => Host.Follow();

        /// <summary>Asks again for all that the open section shows: `Refresh`, and after something changed the hold or the place of the player.</summary>
        internal void AskAgain()
        {
            OnAsk?.Invoke();
            Host.Ask();
        }

        internal void ApplyRoom(string room)
        {
            if (room == _room) return;
            _room = room;
            OnRoom?.Invoke();
        }

        internal bool Leaves() => Host.Leaves();

        /// <summary>Another character plays. The next one begins at the first section.</summary>
        internal void Reset()
        {
            OnReset?.Invoke();
            Refusals.Forget();
            Acts.Forget();
            LastAct = null;
            Host.Reset(_sections[0]);
        }
    }
}
