using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TacSim.Core;
using TacSim.Net;
using TacSim.World;

namespace TacSim.UI
{
    /// <summary>One of the two fits of a Dray: what it has, and whether the yard makes the ship that.</summary>
    internal sealed class TacSimCoopFit
    {
        /// <summary>The word of the command, such as `prospector`.</summary>
        public string To;
        public string Name, About;
        /// <summary>`100 t and 120 m³`, and `2 rigs` or `sealed`.</summary>
        public string Hold, Bay;
        /// <summary>The ship is fitted so now. Then the card has neither a button nor a reason.</summary>
        public bool IsFittedNow;
        /// <summary>Null where there is nothing to press.</summary>
        public TacSimAct Refit;
    }

    /// <summary>The Co-op yard: the ship, its two fits, and what stands over both of them.</summary>
    internal sealed class TacSimCoopYard
    {
        internal const string Asking = "Asking the yard.", NotTold = "What the yard would do with this ship is not told to you.", NoYard = "No yard refits a Dray on this world.", Unknown = "What the yard would do with this ship is unknown.";
        /// <summary>
        /// The room where refits are signed. The server names it in words, and only in the last of its checks, so the way there goes by this one. A test
        /// holds it to the programme of the Co-op at Ceres in the lane.
        /// </summary>
        internal const string OfficeEntry = "room.c05_registry", OfficeName = "the Registry & Co-op Desk";
        private const string Standard = "standard", Prospector = "prospector", UnitOfStandard = "tacsim.unit.dray", UnitOfProspector = "tacsim.unit.dray_p";

        /// <summary>`Salt Moth · Dray · FPC-D-0401`, or null without a ship.</summary>
        public string Ship;
        /// <summary>One line over both cards: that the yard is asked, that there is no answer or no ship, or the one reason for a ship of another class.</summary>
        public string Over;
        /// <summary>The server refused the question itself.</summary>
        public bool IsRefused;
        public List<TacSimCoopFit> Fits;

        internal static string IdOf(string to) => $"refit:{to}";

        /// <param name="view">The section `hulls` of `port.fleet`.</param>
        internal static TacSimCoopYard Of(PortSectionView view)
        {
            var yard = new TacSimCoopYard { Fits = new List<TacSimCoopFit> { FitOf(Standard, "dray"), FitOf(Prospector, "dray_p") } };
            if (view.Data == null)
            {
                (yard.Over, yard.IsRefused) = (view.State == PortSectionState.Loading ? Asking : view.Notice, view.State == PortSectionState.Refused);
                return yard;
            }
            var ship = TacSimMindBerth.Commanded(view.Data, view.Frame, out string none);
            if (ship == null)
            {
                yard.Over = none;
                return yard;
            }
            yard.Ship = string.Join(" · ", new[] { "hull_name", "class", "mark" }.Select(key => TacSimBayDesk.Said(ship, key)).Where(words => words.Length > 0 && words != TacSimFeedWords.Unknown));
            string unit = ship.Str("unit", null);
            var now = yard.Fits.Find(fit => unit == (fit.To == Standard ? UnitOfStandard : UnitOfProspector));
            if (now != null) now.IsFittedNow = true;
            if (TacSimBayDesk.IsNullIn(ship, "refit")) yard.Over = NotTold;
            else if (!(TacSimBayDesk.ListOf(ship["refit"]) is { } choices)) yard.Over = Unknown;
            else if (choices.Count == 0) yard.Over = NoYard;
            else
            {
                foreach (var fit in yard.Fits.Where(fit => !fit.IsFittedNow))
                    if (choices.Find(row => row.Str("to") == fit.To) is { } choice) fit.Refit = ActOf(choice, fit, now, TacSimBayDesk.Said(ship, "hull_name", "ship"));
                // The yard takes none of its class, and says the same of both fits.
                if (now == null && yard.Fits.All(fit => fit.Refit is { IsOn: false }) && yard.Fits.Select(fit => fit.Refit.Reason).Distinct().Count() == 1)
                {
                    yard.Over = yard.Fits[0].Refit.Reason;
                    foreach (var fit in yard.Fits) fit.Refit = null;
                }
            }
            return yard;
        }

        private static TacSimCoopFit FitOf(string to, string unit)
        {
            long slots = TacSimReference.At("units", unit, "bay") is { IsObject: true } bay ? bay.Long("slots") : 0L;
            return new TacSimCoopFit
            {
                To = to, Name = to == Standard ? "Standard Dray" : "Dray-P, prospector", About = to == Standard ? "The bay is sealed, and the hold has its full size." : $"A bay for {slots} rigs aft of the hold, which is smaller then.",
                Hold = HoldOf(unit), Bay = slots > 0 ? $"{slots} {(slots == 1 ? "rig" : "rigs")}" : "sealed",
            };
        }

        /// <summary>`86 t and 103.2 m³`, as the content of the server has it.</summary>
        private static string HoldOf(string unit) => $"{Figure(TacSimReference.Long("units", unit, "cargo_kg"))} t and {Figure(TacSimReference.Long("units", unit, "cargo_l"))} m³";
        private static string Figure(long thousandths) => (thousandths / 1_000m).ToString("#,##0.###", CultureInfo.InvariantCulture);

        private static TacSimAct ActOf(JsonNode choice, TacSimCoopFit fit, TacSimCoopFit now, string ship)
        {
            bool isStandard = fit.To == Standard;
            string sizes = TacSimKitWords.WithUnits(now != null ? $"{fit.Hold}, now {now.Hold}" : fit.Hold);
            string names = $"refits the {ship} as a {(isStandard ? "standard Dray, without a bay" : $"Dray-P, with a bay for {fit.Bay}")}. The hold then takes {sizes}. It takes no money and no time.";
            var act = TacSimAct.From(isStandard ? "Refit to standard Dray" : "Refit to Dray-P", PortGateButton.From(choice, "can_refit"), $"+coop/refit {fit.To}", names);
            act.Id = IdOf(fit.To);
            return act;
        }
    }
}
