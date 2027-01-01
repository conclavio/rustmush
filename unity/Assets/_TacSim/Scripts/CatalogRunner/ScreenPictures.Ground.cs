#if UNITY_EDITOR || TACSIM_CATALOG_RUNNER
using System;
using System.Linq;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;

namespace TacSim.Tests
{
    /// <summary>The pictures of a rig on the ground: its card, the map and the view.</summary>
    internal static partial class ScreenPictures
    {
        private static ScreenPicture[] GroundPictures() => new[]
        {
            new ScreenPicture { Id = "quarry-site", Room = "underWay", At = "PlanetarySurface", Words = "HOPPER:", Go = Ways(OnTheGround) },
            // The step is to sound the best field of carbon, which is a pocket here.
            Rig("rig-map-near", "at M165", stage => JsonNode.Parse(ScreenStage.Fixture("site/ground_site.json")["rest"].ToJson().Replace("metals", "carbon")), also: stage => Quests(stage, done: 2, active: QuestFrames.InHand(QuestFrames.Tour, QuestFrames.Mining, 1))),
            Rig("rig-map-whole", "500 m", Ordinary("rest"), also: stage => Claimed(stage.Server.Frames["site.map"]), then: LooksAtTheWholeSite),
            Rig("rig-map-wide", "500 m", stage => Of512("drive"), stage => Of512("site"), then: LooksAtTheWholeSite),
            // The pointer is on a row of the readings, so the foot has its words.
            Rig("rig-log-open", "M167 rich · 80 m E", Ordinary("rest"), then: stage =>
            {
                stage.Hud.ToggleCommsExpanded();
                stage.Hud.Ground.Point("M167");
            }),
            Rig("rig-posture", "it goes home", Ordinary("rest"), then: stage => stage.PressNamed(TacSimRigCard.PostureName)),
            Rig("rig-untold", "unknown", stage => Untold(ScreenStage.Fixture("site/ground_site.json")["rest"])),
            Rig("rig-drives", "out, driving", stage => OnItsWay(ScreenStage.Fixture("site/ground_site.json")["rest"])),
            Rig("rig-trial", "at hole N241", stage => ScreenStage.Fixture("site/ground_trial.json")["ask"]),
            new ScreenPicture { Id = "ground-raiders", At = "ground", Words = "Raiders: Skulk Syndicate, led by Varga Teodor", Go = Ways(Named("Nav_Map"), Pick("ahuna"), OnePress(TacSimChartActs.GroundId)) },
        };

        private static void OnTheGround(ScreenStage stage) => stage.Push("site.map", ScreenStage.AroundTheRig("site/site_map.json"));

        private static JsonNode Of512(string view) => RecordedPortServer.InRepository($"unity/Assets/_TacSim/Scripts/Tests/Fixtures~/site_map_512_{view}.json");
        private static Func<ScreenStage, JsonNode> Ordinary(string name) => stage => ScreenStage.Fixture("site/ground_site.json")[name];

        /// <summary>The screen of a rig, with this map around it. The places whose parts are not built yet have a box with their name.</summary>
        private static ScreenPicture Rig(string id, string words, Func<ScreenStage, JsonNode> near, Func<ScreenStage, JsonNode> whole = null, Action<ScreenStage> also = null, Action<ScreenStage> then = null) => new ScreenPicture
        {
            Id = id, Room = "bridge", At = "PlanetarySurface", Words = words,
            Before = stage =>
            {
                var (around, all) = (near(stage), (whole ?? Ordinary("whole"))(stage));
                // Both maps are of one moment, so the rigs in them do the same.
                if (whole == null) all["site"]["rigs"] = around["site"]["rigs"].Clone();
                stage.OnSite(around, all);
                also?.Invoke(stage);
            },
            Go = then == null ? Ways(Opens) : Ways(Opens, then),
        };

        private static void Opens(ScreenStage stage)
        {
            InTheBayOfThePad(stage);
            GroundStandIn.Fill(stage.Hud);
            // The mouse of this computer is no part of the picture.
            stage.Hud.SurfaceStage.HasNoPointer = true;
            OpensTheGround(stage);
        }

        private static void OpensTheGround(ScreenStage stage)
        {
            // The hour of the recorded map, and not that of the other samples.
            stage.Hud.Trade.Rigs.Clock.Clear();
            stage.Hud.Trade.Rigs.Clock.Read(7_978, 0);
            stage.Push("site.map", stage.Server.Frames["site.map"]);
        }

        private static void LooksAtTheWholeSite(ScreenStage stage) => stage.PressNamed("GroundMapSize_whole");

        /// <summary>The player stands in the bay of their ship on a landing pad, with one rig out and one in the bay.</summary>
        private static void InTheBayOfThePad(ScreenStage stage)
        {
            var bay = stage.Parts["rooms"]["bridge"].Clone();
            bay["name"] = JsonNode.FromString("Salt Moth — Vehicle Bay");
            bay["ambient"]["tacsim"].MergeObjectDelta(JsonNode.Parse(
                @"{""unit"":""tacsim.unit.dray_p"",""room"":""bay"",""class"":""Dray-P"",""port"":""ahuna_port"",""settled_pad"":true,""rigs"":[{""slot"":1,""state"":""out""},{""slot"":2,""state"":""bay""}]}"));
            stage.Tell("room", bay);
        }

        private static void Claimed(JsonNode frame) => frame["site"]["claims"] = JsonNode.Parse(
            @"[{""letter"":""M"",""state"":""held"",""holder"":""Salt Moth Cooperative"",""yours"":true},{""letter"":""F"",""state"":""held"",""holder"":""Aster Vane"",""yours"":false}]");

        /// <summary>A server that says neither charge nor hopper nor room.</summary>
        private static JsonNode Untold(JsonNode frame)
        {
            var rig = frame["site"]["rigs"].AsArray().Single(row => row.Int("slot") == 1);
            foreach (string key in new[] { "charge_pct", "hopper_kg", "hopper_capacity_kg" }) rig[key] = JsonNode.Null;
            frame["site"]["hold"] = JsonNode.Null;
            return frame;
        }

        /// <summary>The rig is on its way to M167, 80 m to the east, and has little charge.</summary>
        private static JsonNode OnItsWay(JsonNode frame)
        {
            var rig = frame["site"]["rigs"].AsArray().Single(row => row.Int("slot") == 1);
            rig["charge_pct"] = JsonNode.FromLong(22);
            rig["doing"] = JsonNode.Parse(@"{""kind"":""drive"",""started_ic"":7900,""due_ic"":11900}");
            rig["leg"] = JsonNode.Parse(@"{""started_ic"":7900,""waypoints"":[{""x_cm"":18500,""y_cm"":22500,""at_s"":0},{""x_cm"":26500,""y_cm"":22500,""at_s"":4000}]}");
            frame["site"]["clock"] = JsonNode.Parse(@"{""now_ic"":8900,""rate"":24}");
            return frame;
        }
    }
}
#endif
