#if UNITY_EDITOR || TACSIM_CATALOG_RUNNER
using System;
using TacSim.Core;
using TacSim.UI;
using static TacSim.Tests.WorksFrames;

namespace TacSim.Tests
{
    /// <summary>The pictures of the orders at the works, of the strip and the band over the recipes, and of the Co-op yard. All orders are made, and the works of Ceres is (<see cref="WorksFrames"/>).</summary>
    internal static partial class ScreenPictures
    {
        // A method, since the order of static fields over two files is not defined.
        private static ScreenPicture[] WorksOrdersPictures() => new[]
        {
            AtTheDesk("works-orders", TacSimWorksSection.Orders, "Confirm cancel", stage => WorksHas(stage.Server, EachState()), Act("order:176:cancel")),
            AtTheDesk("works-orders-goods", TacSimWorksSection.Orders, "held for you, 9 min left", stage =>
            {
                HoldHas(stage, FullHoldFeed.Held("metal_ore", 32, 0));
                WorksHas(stage.Server,
                Short(Order(178, "ball_762", 2, fee: 1_076_000), Lack(Alloy, AlloyLabel, 0, 2, why: "Nobody sells structural alloy stock here."), Lack(Carbon, CarbonLabel, 1, 2, "private", 6_000), Lack("volatiles", "water ice, processed", 0, 2, "unlisted", 10_000)),
                Short(Order(172, "metals", 5, fee: 44_500), Lack(Ore, OreLabel, 18, 50, why: "No port on the lane sells metal ore, run-of-mine.", brings: 32)));
            }),
            AtTheDesk("works-orders-settling", TacSimWorksSection.Orders, TacSimWorksOrders.Settling, stage => WorksHas(stage.Server,
                Put(Ready(Order(176, "structural_alloys", 4, fee: 158_800), 27, "That order is still settling."), ("settling", JsonNode.FromBool(true))), Ready(Order(166, "metals", 5, fee: 44_500), 20))),
            AtTheDesk("works-orders-finished", TacSimWorksSection.Orders, "Hide finished orders", stage => WorksHas(stage.Server, Order(176, "structural_alloys", 4, fee: 158_800),
                Put(Closed(Order(131, "dray", 1, front: "yard", fee: 2_445_900), "collected"), ("commission", JsonNode.Parse(@"{""record_unreadable"":false,""mark"":""FPC-D-0403"",""is_ship"":true,""is_done"":true,""hull_id"":""#44"",""hull_name"":""Gray Heron""}"))),
                Closed(Order(129, "metals", 10, fee: 89_000), "collected"), Closed(Order(127, "fittings", 2, fee: 53_000), "canceled"), Closed(Order(120, "carbon_feedstock", 12, fee: 212_400), "seized")), Act(TacSimWorksOrdersView.FinishedId)),
            AtTheDesk("works-orders-move-failed", TacSimWorksSection.Orders, "the goods could not be moved", stage => WorksHas(stage.Server, Ready(Order(166, "metals", 5, fee: 44_500), 20), Order(165, "structural_alloys", 1, fee: 39_700)),
                stage => stage.Game.SimulateServerSystemLineForTests("Order 166: the goods could not be moved; nothing moved.")),
            AtTheDesk("works-orders-elsewhere", TacSimWorksSection.Orders, "what you do with it is done there", stage => WorksHas(stage.Server, AtStickney(Ready(Order(173, "pd_box", 8, fee: 240_000), 3)), AtStickney(Running(Order(171, "fittings", 2, fee: 53_000), 2, 12)),
                AtStickney(Short(Order(170, "carbon_feedstock", 2, fee: 35_400), Lack(Carbon, CarbonLabel, 0, 10))))),
            AtTheDesk("works-strip-two", TacSimWorksSection.Refining, "2 OF 3", stage =>
            {
                WorksHas(stage.Server, Ready(Order(176, "structural_alloys", 4, fee: 158_800), 27), Short(Order(174, "fittings", 1), Lack(Alloy, AlloyLabel, 0, 5, "open", 45_000), Lack(Carbon, CarbonLabel, 0, 1, "unlisted", 6_000)), OreForTheQuest(32));
                stage.Server.Frames["tacsim.quests"] = Quest("supply", pending: 5);
                HoldHas(stage, FullHoldFeed.Held("metal_ore", 32, 0));
            }),
            AtTheDesk("works-quest-order", TacSimWorksSection.Refining, "Quote 5 runs", stage =>
            {
                WorksHas(stage.Server);
                stage.Server.Frames["tacsim.quests"] = Quest("order");
            }),
            AtTheDesk("works-quest-supply", TacSimWorksSection.Orders, "Deliver 32 t", stage =>
            {
                WorksHas(stage.Server, OreForTheQuest(32));
                stage.Server.Frames["tacsim.quests"] = Quest("supply", pending: 5);
                HoldHas(stage, FullHoldFeed.Held("metal_ore", 32, 0));
            }),
            AtTheDesk("works-quest-collect", TacSimWorksSection.Orders, "collect 20 t of metals", stage =>
            {
                WorksHas(stage.Server, Ready(Order(172, "metals", 5, fee: 44_500), 27));
                stage.Server.Frames["tacsim.quests"] = Quest("collect", pending: 5);
            }),
            AtTheDesk("trade-refit", TacSimWorksSection.CoopYard, "Press again to send: refits the Salt Moth as a Dray-P", stage => Refit(stage.Server, "tacsim.unit.dray", "Dray", null, "The Salt Moth is already a standard Dray."), Act("refit:prospector")),
            AtTheDesk("refit-cargo", TacSimWorksSection.CoopYard, "hold must be empty", stage =>
            {
                HoldHas(stage, FullHoldFeed.Held("metals", 3, 20_000));
                Refit(stage.Server, "tacsim.unit.dray", "Dray", "The Salt Moth's hold must be empty but for her tank and stores before the yard refits her.", "The Salt Moth is already a standard Dray.");
            }),
            AtTheDesk("refit-dray-p", TacSimWorksSection.CoopYard, "Rig 1 is still in", stage => Refit(stage.Server, "tacsim.unit.dray_p", "Dray-P", "Rig 1 is still in the Salt Moth's bay; return it to Occator first.", "Rig 1 is still in the Salt Moth's bay; return it to Occator first.")),
            AtTheDesk("refit-away", TacSimWorksSection.CoopYard, "The Co-op refits the", null),
        };

        private static void HoldHas(ScreenStage stage, params JsonNode[] goods) => FullHoldFeed.Load(stage.Server.Frames["port.trade"], 100, goods);

        /// <summary>The order of the quest: 50 t of ore, of which so much is in the hold.</summary>
        private static JsonNode OreForTheQuest(int inHold) => Short(Order(172, "metals", 5, fee: 44_500), Lack(Ore, OreLabel, 18, 50, why: "No port on the lane sells metal ore, run-of-mine.", brings: inHold));

        private static JsonNode[] EachState() => new[]
        {
            Order(176, "structural_alloys", 4, fee: 158_800), Running(Order(175, "fittings", 2, fee: 53_000), 2, 12), AtStickney(Ready(Order(173, "ball_762", 8, fee: 4_304_000), 3)),
            Short(Order(170, "carbon_feedstock", 1, fee: 17_700), Lack(Carbon, CarbonLabel, 4, 5, "open", 6_000)),
            Put(Order(168, "volatiles", 20, fee: 178_000), ("fee_risen", JsonNode.FromBool(true)), ("live_fee_minor", JsonNode.FromLong(210_000))),
            Ready(Order(166, "metals", 5, fee: 44_500), 27), Ready(Order(161, "carbon_feedstock", 12, fee: 212_400), 0), OfLarkline(Order(169, "metals", 10, fee: 89_000)),
        };

        private static Action<ScreenStage> Act(string id) => stage =>
        {
            ScreenStage.AMoment();
            stage.PressAct(id);
        };

        /// <summary>A section of the works at Ceres.</summary>
        private static ScreenPicture AtTheDesk(string id, TacSimWorksSection section, string words, Action<ScreenStage> before, params Action<ScreenStage>[] then)
        {
            var go = new Action<ScreenStage>[then.Length + 1];
            go[0] = stage => stage.Hud.OpenWorks(section);
            then.CopyTo(go, 1);
            return new ScreenPicture
            {
                Id = id, At = "trade Industry", Words = words, Go = go, Before = stage =>
                {
                    WorksFrames.AtCeres(stage.Server);
                    before?.Invoke(stage);
                },
            };
        }
    }
}
#endif
