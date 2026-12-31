using System;
using System.Collections.Generic;

namespace TacSim.UI
{
    /// <summary>
    /// The side panels of the HUD, of which one stands at a time. It tells the one that is open what happens in the client: a line of the
    /// server, a command that goes out, another room, a key.
    /// </summary>
    internal sealed class TacSimSidePanels
    {
        private readonly List<TacSimSidePanel> _all = new List<TacSimSidePanel>();
        private bool _onFoot = true;

        internal void Add(TacSimSidePanel panel) => _all.Add(panel);

        /// <summary>The open one, or null.</summary>
        internal TacSimSidePanel Shown => _all.Find(panel => panel.IsOpen);

        /// <summary>How far down a panel begins: under the figures of the ship on foot. Everywhere else those are not there.</summary>
        internal float Top => _onFoot ? TacSimFrameLayout.PanelTop : TacSimFrameLayout.RightAreaTop;

        /// <summary>Whether the open page shows something of this feed.</summary>
        internal bool Wants(TacSimPanelFeeds feed) => Shown?.Page is { } page && (page.Feeds & feed) != 0;

        /// <summary>Something that a page can show is here. It costs nothing while no panel is open.</summary>
        internal void Redraw() => Shown?.Redraw();

        /// <summary>The room where the body of the player stands, or null while nobody knows it. The game sets it.</summary>
        internal Func<string> RoomOfBody = () => null;

        /// <summary>
        /// The server shows another room. A page about the room where it was opened has no more to say, unless the player stands there: the
        /// body goes through a door before the server says so, and the page can be about the new room already.
        /// </summary>
        /// <param name="nowIn">Where the body stands now, or null when nobody knows it.</param>
        internal void LeaveRoom(string nowIn)
        {
            if (Shown is { Page: { EndsWithRoom: true } } panel && (string.IsNullOrEmpty(nowIn) || nowIn != panel.OpenedIn)) panel.Close();
        }

        internal void Hear(in TacSimLogLine line) => Shown?.Page?.Hear?.Invoke(line);

        internal void Sent(string command) => Shown?.Page?.Sent?.Invoke(command);

        /// <summary>Esc: the field of the open panel had the keys, and lets go of them. The words stay.</summary>
        internal bool LeavesField() => Shown is { } panel && panel.LeavesField();

        /// <summary>Enter: the open panel has a field, which gets the keys.</summary>
        internal bool TakesEnter() => Shown is { } panel && panel.TakesEnter();

        /// <summary>In each frame, after the keys were heard.</summary>
        internal void Follow(bool onFoot)
        {
            _onFoot = onFoot;
            Shown?.Follow();
        }

        /// <summary>Another character plays, or nobody.</summary>
        internal void Reset()
        {
            foreach (var panel in _all.ToArray()) panel.Forget();
        }

        internal void CloseOthers(TacSimSidePanel panel)
        {
            // One that closes can open another by itself. It does not get its way.
            for (int i = 0; i < _all.Count && _all.Find(one => one != panel && one.IsOpen) is { } other; i++) other.Close();
        }
    }
}
