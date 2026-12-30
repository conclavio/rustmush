using System;
using System.Collections.Generic;

namespace TacSim.UI
{
    /// <summary>The color of the line around a panel, of its kicker and of its mark.</summary>
    internal enum TacSimPanelAccent
    {
        /// <summary>A talk, a question, a desk.</summary>
        Cyan,
        /// <summary>The quest, and the Journal.</summary>
        Amber,
        /// <summary>Ready, or done.</summary>
        Green,
        /// <summary>Something stands in the way.</summary>
        Red,
        /// <summary>A thing to look at.</summary>
        Plain
    }

    /// <summary>What a page shows of the port feeds. The client follows them for as long as the page stands.</summary>
    [Flags]
    internal enum TacSimPanelFeeds { None = 0, License = 1, Rigs = 2, Charter = 4, Hulls = 8, Board = 16 }

    /// <summary>The head of a panel, which does not scroll. All its words are plain text.</summary>
    internal sealed class TacSimPanelHead
    {
        public TacSimPanelAccent Accent;
        /// <summary>The kicker is written in capitals. The title and the line take as many lines as they need, and are never cut.</summary>
        public string Kicker, Title, Line;
        /// <summary>The box beside the title, or a green disk with a check when it is done.</summary>
        public TacSimMark Mark;
        public bool IsDone;
        /// <summary>For the tour alone: the step that is on, from 1, of how many, and whether all of them are over.</summary>
        public (int At, int Of, bool IsOver)? Ticks;
        /// <summary>Where the button at the upper left leads back to, such as "Journal".</summary>
        public string BackTo;
        public Action Back;
        /// <summary>The words of the pill for the next page of the same person, such as "Quest 1 of 2".</summary>
        public string Next;
        public Action GoNext;
        public IReadOnlyList<(string Word, int Count)> Tabs;
        public int Tab;
        public Action<int> PickTab;
    }

    /// <summary>What stands in a side panel now. The owner makes it anew each time that the panel is drawn.</summary>
    internal sealed class TacSimPanelPage
    {
        /// <summary>
        /// What the page is about. While it is the same, the scroll, a waiting press and the words of the field stay. With another one the
        /// panel begins at its top, no press waits, the field is empty, and for a moment no act can be pressed.
        /// </summary>
        public string Key;
        /// <summary>Whom it is with, or null.</summary>
        public string PersonId;
        public TacSimPanelHead Head;
        /// <summary>
        /// They write the blocks. The body scrolls. The acts are for a talk alone: they stand under the body, and scroll when they have no
        /// room. The foot stands.
        /// </summary>
        public Action<TacSimPanelColumn> Body, Acts, Foot;
        /// <summary>A talk: the newest line is at the foot of the body.</summary>
        public bool HangsFromFoot;
        /// <summary>The field under the foot, or null.</summary>
        public TacSimKitFieldLook Field;
        public TacSimPanelFeeds Feeds;
        /// <summary>The page is about the room where <see cref="TacSimSidePanel.Show"/> was called, so it closes when the player leaves that.</summary>
        public bool EndsWithRoom;
        /// <summary>Hears each line of the server while the page stands.</summary>
        public Action<TacSimLogLine> Hear;
        /// <summary>
        /// Hears each command that leaves the client while the page stands, also one that no button sends: a step through a door, or a look at
        /// a plaque. One that nothing takes, since there is no connection, is not heard.
        /// </summary>
        public Action<string> Sent;
    }
}
