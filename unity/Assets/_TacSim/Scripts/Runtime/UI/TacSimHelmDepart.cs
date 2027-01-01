using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Net;
using TacSim.World;

namespace TacSim.UI
{
    /// <summary>
    /// The button `Depart` at the helm: on or off, why, and what the player can do about it. Reasons, second press and command are those of the page
    /// Departure (<see cref="TacSimDepartureActs"/>). It is a clearance (`+ship/undock`) and no order of the plan.
    /// </summary>
    internal sealed class TacSimHelmDepart
    {
        internal const string Label = "Depart", NoDestination = "No destination picked", BerthOpen = "The port has not said yet where the ship lies.", OpenDeparture = "Open the departure", OpenPlan = "Open the plan", StaysFiled = "The departure on the plan stays filed.";

        internal TacSimAct Depart { get; private set; }
        /// <summary>What stands behind its deed while it waits: all that moves by itself.</summary>
        internal string Then { get; private set; }
        /// <summary>The act that brings what the ship lacks, or null.</summary>
        internal TacSimAct Helps { get; private set; }
        internal List<(string Plain, TacSimKitLine.Tone Tone)> Why { get; } = new List<(string, TacSimKitLine.Tone)>();
        internal (string Words, Action Open)? Link { get; private set; }

        /// <param name="trip">The trip of the helm, or null.</param>
        /// <param name="isNextOfQuest">The flight of this trip is what the quest wants now.</param>
        internal static TacSimHelmDepart Of(TacSimHudController hud, TacSimHelmTrip trip, bool isNextOfQuest)
        {
            var it = new TacSimHelmDepart();
            var trade = hud.Trade;
            string stop = hud.ShipStop;
            void Departure() => it.Link = (OpenDeparture, () => hud.SendCommand("ui:open_sailing"));
            void Plan() => it.Link = (OpenPlan, () => hud.SendCommand("ui:open_plan"));
            if (trip == null && stop == null && TacSimHelmTrip.IsBerthOpen(trade))
            {
                it.Depart = new TacSimAct { Id = TacSimDepartureActs.UndockId, Label = Label, Reason = BerthOpen };
                return it;
            }
            if (trip == null)
            {
                // Nobody lets a passenger fly the ship, and the server says so. Before it has answered, it is true all the same that nothing is picked.
                string nobody = trade.Passages.PlacesState is PortSectionState.Loading or PortSectionState.NoAnswer ? null : trade.Passages.WhyNoPlaces;
                it.Depart = new TacSimAct { Id = TacSimDepartureActs.UndockId, Label = stop ?? Label, Reason = stop != null ? null : nobody ?? NoDestination };
                if (stop == null && nobody == null) Departure();
                return it;
            }

            var passage = trip.Passage;
            var acts = TacSimDepartureActs.Of(hud, trip.Venue, trip.Name, passage, isNextOfQuest: false);
            it.Depart = acts.Main;
            it.Depart.IsOfQuest = isNextOfQuest;
            // The word of a wreck stands on the button, and nothing is to be said of the trip then.
            if (stop != null) return it;
            it.Depart.Label = $"{Label} for {trip.Name}";
            if (acts.Left != acts.Add) it.Helps = HelpOf(hud, acts.Left);

            bool isFiled = hud.SailingPlan.DepartsFor.Length > 0;
            if (trip.Source == TacSimHelmTrip.From.Plan)
            {
                // A departure by hand fulfills no step of the plan, so the filed one would still stand there at the other port.
                (it.Depart.Command, it.Depart.Names) = (null, null);
                it.Why.Add(PlanSays(hud.SailingPlan));
                Plan();
                return it;
            }

            it.Then = TacSimTripActs.Joined(acts.Then(acts.Main), isFiled ? StaysFiled : null);
            bool isNoHour = hud.IsNoHourTyped(trip.Venue), isTooSoon = passage.IsMet == false;
            if (isFiled) Plan();
            if (isNoHour || isTooSoon)
            {
                // The field of the hour is on the page Departure, and here the server says what is wrong with it.
                if (isNoHour) it.Why.Add((TacSimHudController.NoHourTyped, TacSimKitLine.Tone.Reason));
                else it.Why.AddRange(TacSimTripActs.WhyNot(trade, passage).Where(line => line.Plain != passage.Advice));
                if (passage.IsOld) it.Why.Add((TacSimDepartureActs.InAMoment, TacSimKitLine.Tone.Reason));
                Departure();
            }
            else it.Why.AddRange(acts.Why);
            return it;
        }

        /// <summary>The same without the act that helps, where that stands for itself.</summary>
        internal TacSimHelmDepart WithoutHelp()
        {
            Helps = null;
            return this;
        }

        /// <summary>Why the filed plan goes no further, or what is due on it next, in the words of the server.</summary>
        internal static (string Plain, TacSimKitLine.Tone Tone) PlanSays(TacSimSailingPlan plan) => plan.StandsStill ?? (plan.NextDue, TacSimKitLine.Tone.Reason);

        /// <summary>The hold is a page of a window that is not open at the helm, and a step ashore goes out once.</summary>
        private static TacSimAct HelpOf(TacSimHudController hud, TacSimAct act)
        {
            if (act == null) return null;
            act.Kind = TacSimKitKind.Leads;
            if (act.Id == TacSimDepartureActs.HoldId) act.Local = () => hud.SendCommand(TacSimShops.OpenHold);
            else if (act.Command != null) act.GoesOnce = true;
            return act;
        }
    }
}
