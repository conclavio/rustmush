#if UNITY_EDITOR || TACSIM_CATALOG_RUNNER
using System;
using System.Linq;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using TacSim.World;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>The pictures of the operations, of the posture, and of what left the tab: the bench and the seal in the window of the minds, and the launch with a mind in the vehicle bay.</summary>
    internal static partial class ScreenPictures
    {
        // A method, since the order of static fields over two files is not defined.
        private static ScreenPicture[] OperationsPictures() => new[]
        {
            // The number 1 is the one of the sample that the player declared and did not activate.
            OfSection("trade-operations", TacSimWorksSection.Operations, "1 d 6 h (30 game days).", null, stage => stage.Hud.OperationsPage.Turn("1"),
                stage => { stage.Hud.OperationsPage.PickTerm("notice"); stage.Type("how long", "30"); }),
            OfSection("operations-notice", TacSimWorksSection.Operations, "You read its notice alone", null, stage => stage.Hud.OperationsPage.Turn("5")),
            OfSection("operations-drop", TacSimWorksSection.Operations, "Press again to send: drops", null, stage => stage.Hud.OperationsPage.Turn("1"), OneAct("op:1:drop")),
            OfSection("operations-terms", TacSimWorksSection.Operations, "Who gets the bond", null, stage => stage.Hud.OperationsPage.Turn("1"), Named($"{TacSimOperationsView.TermList}_Box")),
            OfSection("operations-declare", TacSimWorksSection.Operations, "cannot have the sign =", null, stage => stage.Type("what the operation is for", "hold = the relay")),
            OfSection("operations-bond", TacSimWorksSection.Operations, "100 cr on account #43, reserved when you activate it.", null, TermOfOwn("bond"), stage => { stage.Hud.OperationsPage.PickWho("43"); stage.Type("how much", "100"); }),
            OfSection("operations-people", TacSimWorksSection.Operations, "account #47", stage =>
            {
                // Made: the sample has the bond on an account that the player's list of accounts does not have, and then no account of an organization fits it.
                var bond = OperationIn(stage, 1)["terms"]["bond"];
                (bond["account_id"], bond["amount_text"]) = (JsonNode.FromLong(43), JsonNode.FromString("400.00cr"));
            }, TermOfOwn("bond.forfeit"), Settles, Named($"{TacSimOperationsView.WhoList}_Box")),
            OfSection("operations-units", TacSimWorksSection.Operations, "takes unit #88 out of", null, stage => stage.Hud.OperationsPage.Turn("1"), Named($"{TacSimOperationCard.SegmentsName}_{TacSimOperationCard.OfUnits}"),
                stage => stage.Type("or its number", "88"), OneAct(TacSimOperationsDesk.TakeId)),
            // Made: no sample has one that stopped. The word is one of `PauseReason::label`.
            OfSection("operations-settling", TacSimWorksSection.Operations, "It has stopped, and staff know of it", stage => OperationIn(stage, 3)["paused_text"] = JsonNode.FromString("unfunded"), stage => stage.Hud.OperationsPage.Turn("3")),
            OfSection("operations-none", TacSimWorksSection.Operations, TacSimOperationsDesk.NoOperations, stage => stage.Server.Frames["campaign"]["operations"] = JsonNode.Parse(@"{""rows"":[],""total"":0,""truncated"":false}")),
            OfSection("operations-other", TacSimWorksSection.Operations, "Only its declarer and staff read its other terms.", null, stage => stage.Hud.OperationsPage.Turn("4")),
            OfSection("trade-posture", TacSimWorksSection.Posture, "While the crew has no link, a mind flies the ship on Return.", TheShipIsTheSaltMoth),
            OfSection("trade-captives", TacSimWorksSection.Posture, "Press again to send: releases Birch, who stays aboard", stage =>
            {
                stage.Take("port.fleet", "port_fleet_captives.json", "captives");
                stage.Server.Frames["port.fleet"]["hulls"]["rows"][0]["may_set_posture"] = JsonNode.FromBool(false);
                stage.Server.Frames["port.fleet"]["hulls"]["rows"][0]["set_posture_blocked_text"] = JsonNode.FromString("A posture is an order to a ship in the world. Set the Salt Moth's from aboard her.");
                TheShipIsTheSaltMoth(stage);
            }, OneAct("release:#893")),
            new ScreenPicture { Id = "trade-bench", At = "minds Bench", Words = "Win rate 19 of 30", Go = Ways(Named("Nav_Menu"), Named("Menu_Minds"), Press("PROVING BENCH"), Press("REPORT")) },
            new ScreenPicture
            {
                Id = "trade-mind-berth", At = "minds HoldingsAndSealing", Words = "is sealed aboard", Before = Take("port.fleet", "port_fleet_held.json", "hulls"),
                Go = Ways(Named("Nav_Menu"), Named("Menu_Minds"), Press("HOLDINGS")),
            },
            InTheBayOnThePad("bay-launch-mind", @"{""slot"":1,""state"":""out""},{""slot"":2,""state"":""bay""}", "Press again to send: launches rig 2", OneAct(TacSimMindLaunch.IdOf(2))),
            InTheBayOnThePad("bay-launch-minds", @"{""slot"":1,""state"":""bay""},{""slot"":2,""state"":""bay""}", "draft:scout"),
        };

        private static JsonNode OperationIn(ScreenStage stage, long id) => stage.Server.Frames["campaign"]["operations"]["rows"].AsArray().First(row => row.Long("id") == id);
        private static Action<ScreenStage> TermOfOwn(string field) => stage =>
        {
            stage.Hud.OperationsPage.Turn("1");
            stage.Hud.OperationsPage.PickTerm(field);
        };
        /// <summary>The parties are asked for when somebody is to be picked.</summary>
        private static void Settles(ScreenStage stage) => stage.Pass(ScreenStage.SettleMs);

        /// <summary>The sample of the fleet calls it otherwise than that of the trade, which the head of the window reads.</summary>
        private static void TheShipIsTheSaltMoth(ScreenStage stage) => stage.Server.Frames["port.fleet"] = JsonNode.Parse(stage.Server.Frames["port.fleet"].ToJson().Replace("Passenger Moth", "Salt Moth"));

        private static ScreenPicture OfSection(string id, TacSimWorksSection section, string words, Action<ScreenStage> before, params Action<ScreenStage>[] then) => new ScreenPicture
        {
            Id = id, At = "trade Industry", Words = words, Before = before, Go = new Action<ScreenStage>[] { stage => stage.Hud.OpenWorks(section) }.Concat(then).ToArray(),
        };

        private static ScreenPicture InTheBayOnThePad(string id, string rigs, string words, params Action<ScreenStage>[] then) => new ScreenPicture
        {
            Id = id, Room = "bridge", At = "detail", Words = words, Before = stage => stage.Server.Frames.Remove("site.map"),
            Go = new Action<ScreenStage>[] { stage => StandInTheBay(stage, rigs), stage => stage.Type("filed:12", "draft:scout") }.Concat(then).ToArray(),
        };

        internal static void StandInTheBay(ScreenStage stage, string rigs, string berth = "true")
        {
            var bay = stage.Parts["rooms"]["bridge"].Clone();
            bay["name"] = JsonNode.FromString("Salt Moth — Vehicle Bay");
            bay["ambient"]["tacsim"].MergeObjectDelta(JsonNode.Parse($@"{{""unit"":""tacsim.unit.dray_p"",""room"":""bay"",""class"":""Dray-P"",""port"":""ahuna_port"",""settled_pad"":{berth},""rigs"":{(rigs == null ? "null" : $"[{rigs}]")}}}"));
            stage.Tell("room", bay);
            stage.Pass(ScreenStage.SettleMs);
            UseNew(stage, InteractableKind.VehicleBayRig);
        }
    }
}
#endif
