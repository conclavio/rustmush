using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.World;
using Ref = TacSim.World.TacSimReference;

[assembly: TacSim.Tests.HasPassages]

namespace TacSim.Tests
{
    /// <summary>
    /// `port.passage` for tests of a window without a server (doc 53 unit CL.34). It answers for the hold that the ship has,
    /// as the server does, and what a voyage takes is what the test says. The twin is `web/src/lib/fixtures/passages.ts`.
    /// </summary>
    internal static class PassageFeed
    {
        /// <summary>What each voyage takes. Any other is a short hop: only an empty tank or an empty locker is too little for it.</summary>
        private static readonly Dictionary<string, (int Burn, int Days, long Secs)> Needs = new Dictionary<string, (int, int, long)>();
        /// <summary>The tank that is enough once the fuel for it is aboard, of a server that counts what that weighs.</summary>
        private static readonly Dictionary<string, int> Filled = new Dictionary<string, int>();
        private static readonly Dictionary<string, string> Refused = new Dictionary<string, string>();
        private static JsonNode _places = JsonNode.Null;
        private static Func<string, bool> _clears = _ => true;

        public static void Reset()
        {
            Needs.Clear();
            Filled.Clear();
            Refused.Clear();
            _places = JsonNode.Null;
            _clears = _ => true;
            TacSimOwnTime.ZoneMinutesForTests = 0;
            Ref.MoreRoutesForTests.Clear();
            TacSimPassages.AnswersForTests = Answer;
        }

        public static void Need(string port, int burn, int days, long secs = 86_400) => Needs[port] = (burn, days, secs);
        public static void NeedOnceFilled(string port, int tank) => Filled[port] = tank;
        /// <summary>There is no such passage, in the server's words.</summary>
        public static void Refuse(string port, string line) => Refused[port] = line;
        /// <summary>What the server says of the places, by the port. Without it the server is an older one.</summary>
        public static void Tell(JsonNode places) => _places = places;
        /// <summary>The atlas has these passages too, both ways. Without them there is no loop of three ports.</summary>
        public static void Lists(params (string, string)[] pairs)
        {
            foreach (var (one, other) in pairs) Ref.MoreRoutesForTests.UnionWith(new[] { (one, other), (other, one) });
        }
        public static void ClearsOnlyFor(params string[] ports) => _clears = ports.Contains;

        /// <summary>The orders of the last plan that was sent to be checked, as the commands of single orders.</summary>
        public static List<string> Checked(IEnumerable<string> sent)
        {
            const string Check = "+ship/order check ";
            string last = sent.LastOrDefault(line => line.StartsWith(Check));
            return last == null ? new List<string>() : last.Substring(Check.Length).Split(new[] { "; " }, StringSplitOptions.None).Select(order => "+ship/order " + order).ToList();
        }

        private static JsonNode Answer(TacSimTradeAndShipState trade, JsonNode query)
        {
            string to = query.Str("to");
            string at = (new[] { trade.AboardDockedPortHint, trade.ShipDockedPort, trade.ActiveVenue }.FirstOrDefault(name => !string.IsNullOrEmpty(name)) ?? "elsewhere").ToLowerInvariant();
            string from = TacSimTradeAndShipState.ResolveCanonicalVenuePortId(at);
            if (string.IsNullOrEmpty(from)) from = at;
            var ports = JsonNode.NewArray();
            foreach (string id in Ref.PortIds.Where(id => id != from && _clears(id) && !trade.HasActiveVoyage))
            {
                string via = string.Join(",", new[] { from, id }.OrderBy(name => name)) == "ceres,stickney" ? @"{ ""via"": ""kirkwood_depot"", ""via_label"": ""Kirkwood Depot"" }" : string.Empty;
                ports.Add(JsonNode.Parse($@"{{ ""venue"": ""{id}"", ""port_name"": ""{Ref.PortName(id)}"", ""is_site"": false, ""via_options"": [{via}] }}"));
                if (_places.IsObject) ports[ports.Count - 1]["about"] = _places[id];
            }
            var frame = JsonNode.Parse($@"{{ ""from"": {{ ""venue"": ""{from}"" }}, ""refused_text"": null, ""ask_again_utc"": null, ""passage"": null }}");
            frame["destinations"] = ports;
            if (to == null) return frame;
            if (to == from || Refused.ContainsKey(to))
            {
                frame["refused_text"] = JsonNode.FromString(to == from ? "She lies there already." : Refused[to]);
                return frame;
            }
            var (fastBurn, fastDays, fastSecs) = Needs.TryGetValue(to, out var need) ? need : (1, 1, 86_400);
            // A longer voyage burns less and takes more stores. The server's own law is another.
            (int Burn, int Days, long Secs) To(string arrive)
            {
                if (arrive == null) return (fastBurn, fastDays, fastSecs);
                long takes = long.Parse(arrive.Trim('+', 'h')) * 86_400L;
                return ((int)Math.Ceiling(fastBurn * (double)fastSecs / takes), (int)Math.Ceiling(fastDays * (double)takes / fastSecs), takes);
            }
            var (burn, days, secs) = To(query.Str("arrive"));
            var arrivals = new[] { null, "+4h", "+6h", "+8h", "+10h" }.Where(arrive => arrive == null || To(arrive).Secs > fastSecs).Select(arrive =>
                $@"{{ ""arrive"": {(arrive == null ? "null" : $@"""{arrive}""")}, ""fits"": false, ""total_ic_secs"": {To(arrive).Secs}, ""burn_t"": {To(arrive).Burn}, ""crew_days"": {To(arrive).Days},
                    ""tank_short_t"": {Math.Max(0, To(arrive).Burn - trade.TankTonnes)}, ""stores_short_crew_days"": {Math.Max(0, To(arrive).Days - trade.StoresCrewDays)} }}");
            int tank = trade.TankTonnes, stores = trade.StoresCrewDays;
            int needed = burn > tank && Filled.TryGetValue(to, out int filled) ? filled : burn;
            int fuelShort = Math.Max(0, needed - tank), storesShort = Math.Max(0, days - stores);
            string blocked = fuelShort > 0 ? @"""The tank is short.""" : storesShort > 0 ? @"""The locker is short.""" : "null";
            frame["passage"] = JsonNode.Parse($@"{{
                ""to"": {{ ""venue"": ""{to}"", ""port_name"": ""{(Ref.HasPort(to) ? Ref.PortName(to) : to)}"" }},
                ""burn_t"": {burn}, ""crew_days"": {days}, ""total_ic_secs"": {secs},
                ""tank_t"": {tank}, ""tank_needed_t"": {needed}, ""payload_kg"": {trade.HoldMassKg + tank * 1000}, ""tank_short_t"": {fuelShort},
                ""stores_crew_days"": {stores}, ""stores_needed_crew_days"": {days}, ""stores_short_crew_days"": {storesShort},
                ""arrivals"": [{string.Join(",", arrivals)}], ""throttle_that_fits"": null, ""duty_estimate_text"": null, ""plan_blocked_text"": null,
                ""can_depart"": {(blocked == "null" ? "true" : "false")}, ""depart_blocked_text"": {blocked} }}");
            return frame;
        }
    }

    /// <summary>Every test of a window has passages, and none has what another test said of them.</summary>
    [AttributeUsage(AttributeTargets.Assembly)]
    internal sealed class HasPassagesAttribute : Attribute, ITestAction
    {
        public ActionTargets Targets => ActionTargets.Test;
        public void BeforeTest(NUnit.Framework.Interfaces.ITest test) => PassageFeed.Reset();
        public void AfterTest(NUnit.Framework.Interfaces.ITest test)
        {
            TacSimPassages.AnswersForTests = null;
            TacSimOwnTime.ZoneMinutesForTests = null;
        }
    }
}
