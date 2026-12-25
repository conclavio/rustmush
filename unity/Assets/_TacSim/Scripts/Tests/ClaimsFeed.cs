using System;
using System.Linq;
using TacSim.Core;
using TacSim.UI;

namespace TacSim.Tests
{
    /// <summary>
    /// `claims` and `rigs` of `port.operations` for the tests of the cards and maps that read them (doc 53 unit CL.38b). The twin
    /// is `web/src/lib/fixtures/claims.ts`.
    /// </summary>
    internal static class ClaimsFeed
    {
        /// <summary>A claim of the player's: <paramref name="worked"/> of <paramref name="floor"/> tonnes, and the gates that go with them.</summary>
        public static JsonNode Own(string venue, string port, string block, int worked, int floor)
        {
            bool renews = worked >= floor;
            return JsonNode.Parse($@"{{
                ""block"":""{block}"", ""site"":""{venue}_port"", ""venue"":""{venue}"", ""port_name"":""{port}"", ""record_unreadable"":false, ""paper"":null,
                ""claim"":{{""is_own"":true,""player_held"":true,""lapsing"":false,""record_unreadable"":false,""term_end_ic"":90000000,""worked_t"":{worked},""floor_t"":{floor},""holder"":{{""name"":""Digger""}}}},
                ""can_renew"":{(renews ? "true" : "false")}, ""renew_blocked_text"":{(renews ? "null" : $@"""worked {worked} of {floor} t this term""")},
                ""can_release"":true, ""release_blocked_text"":null, ""can_contest"":null, ""contest_blocked_text"":null }}");
        }

        /// <summary>The section with these claims. The server counts none while a block does not read.</summary>
        public static JsonNode With(params JsonNode[] rows)
        {
            var list = BookFeed.List(rows);
            var head = JsonNode.Parse($@"{{ ""claims_held"":{(rows.Any(row => row.Bool("record_unreadable")) ? "null" : rows.Length.ToString())}, ""max_claims"":{Math.Max(2, rows.Length)}, ""record_unreadable"":false, ""stakes"":[], ""sites"":[],
                ""stake_fee_minor"":400000, ""stake_fee_text"":""4000.00cr"", ""renew_fee_minor"":200000, ""renew_fee_text"":""2000.00cr"" }}");
            foreach (var part in head.AsObject()) list[part.Key] = part.Value;
            return list;
        }

        public static TacSimClaimsFacts Facts(params JsonNode[] rows) => TacSimFieldDesk.ClaimFacts(With(rows));

        /// <summary>The player's rigs, each by its mark with where it is: `bay`, `ground` or `away`.</summary>
        public static JsonNode RigsAt(params (string mark, string kind)[] places) => BookFeed.List(places
            .Select(rig => JsonNode.Parse($@"{{""mark"":""{rig.mark}"",""is_reached_by_tv"":true,""loans"":[],""posture"":""guard"",""where"":{{""kind"":""{rig.kind}""}}}}")).ToArray());

        /// <summary>The rocks of Kirkwood Gap that the player has pinged, as the space stage reads them from `space.holotank`.</summary>
        public static void Ping(TacSim.World.TacSimTradeAndShipState trade, params (string id, string spectral, double km, string tenure, string holder, string reserves)[] rocks) =>
            trade.ReadOrbitalAssay(rocks.Select(rock => new TacSim.Space.OrbitalRadarBlip(rock.id, $"ROCK {rock.id}", rock.km, 0, rock.km, isRock: true, isHostile: false, isFriendly: false,
                isTorpedo: false, isLocked: false, spectralClass: rock.spectral, tenureKind: rock.tenure, tenureHolder: rock.holder, reserves: JsonNode.Parse(rock.reserves))), "Kirkwood Gap 3:1", "frontier");

        /// <summary>Opens the ground chart with these claims.</summary>
        public static void Give(TacSimGroundChartModal chart, params JsonNode[] rows)
        {
            chart.SetOpen(true);
            BookFeed.Give(chart.FollowFeeds, chart.ReadFeeds, ("claims", With(rows)));
        }

        /// <summary>Tells the surface stage where the rigs are, as the window does from the feed.</summary>
        public static void Place(TacSim.Surface.SurfaceMiningController surface, params (string mark, string kind)[] places)
        {
            var rigs = RigsAt(places);
            surface.ReadRigPlaces(mark => TacSimFieldDesk.RigPlace(rigs, mark));
        }
    }
}
