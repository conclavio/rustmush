using System;
using System.Linq;
using System.Text;
using TacSim.Core;
using TacSim.Net;
using UnityEngine;

namespace TacSim.UI
{
    /// <summary>
    /// A traveler who has booked passage with the player, from `passengers` of `port.fleet`: the button in the talk window that
    /// invites them aboard, and the word that a fare is agreed.
    /// </summary>
    internal sealed class TacSimBookedPassenger
    {
        private const string Accept = "+passage/accept ";

        private readonly TacSimHudController _hud;
        private readonly PortFeedPane _feed = new PortFeedPane(TacSimJobsDesk.FleetFeed, "passengers");
        /// <summary>Whose fare the player has just accepted, as the command names them, or null.</summary>
        private string _accepted;

        public TacSimBookedPassenger(TacSimHudController hud) => _hud = hud;

        public void Forget() => _accepted = null;

        public void LineSent(string line)
        {
            if (line.StartsWith(Accept, StringComparison.OrdinalIgnoreCase))
                _accepted = line.Substring(Accept.Length).Split('=')[0].Trim();
        }

        public void Follow(PortFeedStore feeds) => _feed.Follow(_accepted != null || _hud.TalksTo != null, feeds);

        /// <summary>Tells the player what comes next, once the fare that they accepted is held.</summary>
        public void Read()
        {
            if (_accepted == null) return;
            var row = Booked(booked => booked.Str("npc_id") == _accepted && booked.Bool("fare_reserved"));
            if (row == null) return;
            _accepted = null;
            _hud.FloatingCallouts?.ShowCallout($"Fare agreed. {TacSimJobsDesk.Invite(row).Names} before you leave.", new Color(1f, 0.86f, 0.36f, 1f), 4f);
        }

        /// <summary>The invitation to <paramref name="name"/>, when they are booked, with the server's reason while it is off.</summary>
        public void AddInvite(string name, Action<TacSimBayAct, bool> add, StringBuilder words)
        {
            var row = Booked(booked => TacSimHudController.NpcNamesMatch(booked.Str("npc_name"), name));
            if (row == null) return;
            var act = TacSimJobsDesk.Invite(row);
            if (!act.Gate.Offered) return;
            add(act, act.Gate.Interactable && !_feed.Awaits("passengers"));
            if (!act.Gate.Interactable && !string.IsNullOrEmpty(act.Gate.Reason))
                words.Append($"\n<color=#FFDF9E>{MushProtocol.EscapeUnityRichText($"{act.Names}: {act.Gate.Reason}")}</color>");
        }

        public void Invite(TacSimBayAct act)
        {
            _hud.SendCommand(act.Command);
            _feed.Refresh();
            _hud.DrawPerson();
        }

        private JsonNode Booked(Func<JsonNode, bool> isThem) =>
            TacSimFeedWords.Rows(_feed.View("passengers").Data).FirstOrDefault(row => row.Str("phase") == "booked" && isThem(row));
    }
}
