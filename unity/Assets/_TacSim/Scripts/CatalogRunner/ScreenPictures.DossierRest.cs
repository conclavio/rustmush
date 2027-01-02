#if UNITY_EDITOR || TACSIM_CATALOG_RUNNER
using System;
using System.Linq;
using TacSim.Core;
using TacSim.UI;

namespace TacSim.Tests
{
    /// <summary>The dossier: the pages `Rigs` and `Sheet`.</summary>
    internal static partial class ScreenPictures
    {
        // As `NO_BAY` in `port/tv.rs` and the handler of the question for a sheet write them.
        internal const string RestNoBay = "The Salt Moth has no vehicle bay; +coop/refit prospector at the Registry & Co-op Desk in Ceres Freeport fits one.", RestNoSheet = "That character has no sheet.";

        // A method, since the order of static fields over two files is not defined.
        private static ScreenPicture[] DossierRestPictures() => new[]
        {
            RestPage("sheet-ground", TacSimDossierPage.Rigs, "14 of 20 rounds", stage => RigsOfOneShip(stage, OneRigOut), "simulator", Seat),
            RestPage("rigs-two", TacSimDossierPage.Rigs, "in the bay", stage =>
            {
                RigsOfOneShip(stage, rigs =>
                {
                    OneRigOut(rigs);
                    RestPuts(rigs["bay"]["slots"][1], @"{""holder"":""own"",""mark"":""OWP-ES-02"",""tv_id"":""#565""}");
                    rigs["rows"].Add(RestRig(rigs, @"{""tv_id"":""#565"",""mark"":""OWP-ES-02"",""slot"":2,""where"":{""kind"":""bay"",""text"":""in the bay""},""charge_pct"":64,""hopper_kg"":0,""hopper_capacity_kg"":0,""posture"":""guard"",
                        ""fee_minor"":250000,""deposit_minor"":1500000,""remaining_term_ic_secs"":1900000}"));
                });
                // The ship is on the pad where the rig drives.
                RestPuts(stage.Parts["rooms"]["bridge"]["ambient"]["tacsim"], @"{""unit"":""tacsim.unit.dray_p"",""class"":""Dray-P"",""port"":""ahuna_port"",""settled_pad"":true}");
                RestPuts(stage.Server.Frames["port.trade"]["ship"], @"{""berth_state"":""settled"",""docked"":false,""port"":""ahuna_port"",""port_name"":""Ahuna Flank""}");
            }, "bridge"),
            RestPage("rigs-past-term", TacSimDossierPage.Rigs, "Past its term: you owe 1,400 cr at your next lease or return.", stage => RigsOfOneShip(stage, PastItsTerm)),
            RestPage("rigs-none", TacSimDossierPage.Rigs, "A lease costs from 1,400 cr for 7 days (168 game days), with a deposit.", stage => RigsOfOneShip(stage, NoRigs)),
            RestPage("rigs-no-bay", TacSimDossierPage.Rigs, RestNoBay, stage => RigsOfOneShip(stage, rigs =>
            {
                NoRigs(rigs);
                (rigs["bay"], rigs["bay_blocked_text"]) = (JsonNode.Null, JsonNode.FromString(RestNoBay));
            })),
            RestPage("sheet-page", TacSimDossierPage.Sheet, "A hauler who counts every gram", stage => RigsOfOneShip(stage, OneRigOut)),
            RestPage("sheet-missing", TacSimDossierPage.Sheet, TacSimSheetPage.HowToGetOne, stage =>
            {
                RigsOfOneShip(stage, OneRigOut);
                AnswersTheSheetWith(stage, $@"{{""t"":""sys"",""d"":[{{""text"":""{RestNoSheet}"",""tag"":""error""}}]}}");
            }),
            Sheet("unit-sections", "SHEET & CHASSIS", "RulesetAndUnit", "SECTIONS & FACETS"),
        };

        private static ScreenPicture RestPage(string id, TacSimDossierPage page, string words, Action<ScreenStage> before, string room = "exchange", Action<ScreenStage> first = null) => new ScreenPicture
        {
            Id = id, At = $"sheet {page}", Words = words, Room = room,
            Before = stage =>
            {
                DossierStandIn.Use();
                before(stage);
            },
            // In a fight the window opens on the rigs by itself.
            Go = new[] { first, Named("Nav_Sheet"), first == null ? Named(TacSimWindowFrame.TabName + page) : null }.Where(go => go != null).ToArray(),
        };

        /// <summary>The server answers the question for the sheet with this event, or with nothing.</summary>
        internal static void AnswersTheSheetWith(ScreenStage stage, string reply)
        {
            var answer = stage.Server.Other;
            stage.Server.Other = sent => sent["d"]["q"].Str("t") != "sheet" ? answer(sent)
                : reply == null ? null : new[] { RecordedPortServer.Object(("t", JsonNode.FromString("reply")), ("d", RecordedPortServer.Object(("id", sent["d"]["id"]), ("event", JsonNode.Parse(reply))))) };
        }

        internal static void RestPuts(JsonNode into, string fields)
        {
            foreach (var field in JsonNode.Parse(fields).AsObject()) into[field.Key] = field.Value;
        }

        /// <summary>The recorded rigs, and one ship in all three recorded worlds: the Salt Moth that the player stands in on the bridge.</summary>
        internal static void RigsOfOneShip(ScreenStage stage, Action<JsonNode> change)
        {
            const string own = "#200";
            string One(string json) => json.Replace("Passenger Moth", "Salt Moth").Replace("\"#449\"", $"\"{own}\"").Replace("\"#411\"", $"\"{own}\"");
            foreach (string feed in new[] { "port.fleet", "port.operations" }) stage.Server.Frames[feed] = JsonNode.Parse(One(stage.Server.Frames[feed].ToJson()));
            stage.Server.Frames["port.fleet"]["commanded_hull_id"] = JsonNode.FromString(own);
            stage.Server.Frames["port.trade"]["ship"]["hull_id"] = JsonNode.FromString(own);
            change(stage.Server.Frames["port.operations"]["rigs"]);
        }

        private static void OneRigOut(JsonNode rigs) { }

        private static void NoRigs(JsonNode rigs)
        {
            (rigs["rows"], rigs["total"]) = (JsonNode.NewArray(), JsonNode.FromLong(0));
            RestPuts(rigs["bay"]["slots"][0], @"{""holder"":""empty"",""mark"":null,""tv_id"":null}");
        }

        /// <summary>Another rig of the player, made from the recorded one.</summary>
        internal static JsonNode RestRig(JsonNode rigs, string more)
        {
            var row = rigs["rows"][0].Clone();
            RestPuts(row, more);
            return row;
        }

        /// <summary>Made: a lease past its term, a rig in the bay that no lease names, and a second ship with a rig that the player owns in its first place too.</summary>
        private static void PastItsTerm(JsonNode rigs)
        {
            RestPuts(rigs["rows"][0], @"{""where"":{""kind"":""bay"",""text"":""in the bay""},""past_term"":true,""terms_due"":1,""owed_minor"":140000,""owed_text"":""1400.00cr"",""remaining_term_ic_secs"":0,""term_ends_ic"":3000,""leased_at_ic"":-14512200}");
            RestPuts(rigs["bay"]["slots"][1], @"{""holder"":""unlisted"",""mark"":""OWP-TV-07""}");
            rigs["rows"].Add(RestRig(rigs, @"{""tv_id"":""#790"",""mark"":""OWP-TN-03"",""slot"":1,""hull_id"":""#500"",""hull_name"":""Long Haul"",""where"":{""kind"":""bay"",""text"":""in the bay""},""standing"":""title"",""status"":null,""lease_id"":null,""past_term"":null,
                ""lease_ended"":null,""fee_minor"":null,""deposit_minor"":null,""owed_minor"":null,""remaining_term_ic_secs"":null,""term_ends_ic"":null,""terms_due"":null,""charge_pct"":38,""hopper_kg"":4200}"));
        }
    }
}
#endif
