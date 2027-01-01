#if UNITY_EDITOR || TACSIM_CATALOG_RUNNER
using System;
using TacSim.Core;
using TacSim.UI;

namespace TacSim.Tests
{
    /// <summary>The pictures of the core shop. <see cref="BayPictures"/> puts them behind its own.</summary>
    internal static partial class ScreenPictures
    {
        private static ScreenPicture[] CorePictures() => new[]
        {
            SectionIn(CoreRoom, "trade-cores", TacSimWorksSection.CoreShop, "Reserved Mind core, Class II", Cores),
            Section("cores-away", TacSimWorksSection.CoreShop, "Fittings are signed at the Basin fitting shop.", CoresAway),
            SectionIn(CoreRoom, "cores-working", TacSimWorksSection.CoreShop, "Making you a Class I core: paid; the shop is at work", CoresWorking),
            SectionIn(CoreRoom, "cores-two", TacSimWorksSection.CoreShop, "1 from you · 1 to you", stage =>
            {
                Cores(stage);
                stage.Server.Frames["port.industry"]["core_shop"] = TwoCores(stage.Server.Frames["port.industry"]["core_shop"]);
                stage.Server.Frames["port.operations"]["end_user"]["status"] = JsonNode.FromString("registered");
                var third = stage.Server.Frames["port.industry"]["core_shop"]["classes"][2];
                (third["can_buy"], third["buy_blocked_text"]) = (JsonNode.FromBool(true), JsonNode.Null);
            }),
            Section("cores-none", TacSimWorksSection.CoreShop, "You hold no core.", CoresNone),
            SectionIn(CoreRoom, "cores-offer", TacSimWorksSection.CoreShop, "It replaces the offer to Core Buyer for 90 cr.", Cores, PressCore("core:pick:#902"), FillOffer, PressCore(TacSimCoreTable.OfferId)),
        };

        private const string CoreRoom = "room.c01_berth_gallery";

        private static Action<ScreenStage> PressCore(string act) => stage =>
        {
            ScreenStage.AMoment();
            stage.PressAct(act);
        };

        private static void FillOffer(ScreenStage stage)
        {
            var view = (TacSimCoreView)stage.Hud.Works.Host.PageOf(nameof(TacSimWorksSection.CoreShop));
            (view.Buyer.Input.text, view.Price.Input.text) = ("Vex", "95");
            // The act beside the core has put the keys there.
            view.Buyer.Leave();
        }

        /// <summary>Made: a core of Class I beside the recorded one, which the shop buys, a second hull at the shop, which it does not fit, and the offer of another player.</summary>
        internal static JsonNode TwoCores(JsonNode shop)
        {
            shop["cores"].Add(JsonNode.Parse(@"{""core_id"":""#77"",""core_name"":""Line Mind core"",""class"":""I"",""fit_ic_hours"":1,""can_offer"":true,""offer_blocked_text"":null,""can_sell"":true,""sell_blocked_text"":null,""sale_credit_minor"":150000,""sale_credit_text"":""1500.00cr""}"));
            shop["fit"]["hulls"].Add(JsonNode.Parse(@"{""hull_id"":""#412"",""hull_name"":""Dunnage"",""can_fit"":false,""fit_blocked_text"":""That hull is in the Co-op yard.""}"));
            shop["offers"]["rows"].Add(JsonNode.Parse(@"{""object_id"":""#41"",""core_id"":""#90"",""hull_id"":""#41"",""hull_name"":""Ashlar Wake"",""role"":""buyer"",""counterparty"":{""id"":""#9"",""kind"":""object"",""name"":""Vex""},
                ""lapses_ic"":1037244,""price_minor"":900000,""can_accept"":true,""accept_blocked_text"":null,""accept_command"":""+core/accept #41 price=900000 made=1"",""can_withdraw"":null,""withdraw_blocked_text"":null}"));
            shop["offers"]["total"] = JsonNode.FromLong(2);
            return shop;
        }

        /// <summary>Made: the counter makes a core for the player, and takes nothing else (`hardware/counter.rs`).</summary>
        private static void CoresWorking(ScreenStage stage)
        {
            Cores(stage);
            var shop = stage.Server.Frames["port.industry"]["core_shop"];
            shop["work_under_way"] = JsonNode.Parse(@"{""kind"":""buy"",""class"":""I"",""core_id"":null,""hull_id"":null,""work_text"":""making you a Class I core"",""stage_text"":""paid; the shop is at work""}");
            void Busy(JsonNode of, string act) => (of[$"can_{act}"], of[$"{act}_blocked_text"]) = (JsonNode.FromBool(false), JsonNode.FromString("The counter is already working for you; +core reads where it stands."));
            foreach (var row in shop["classes"].AsArray()) Busy(row, "buy");
            Busy(shop["fit"]["hulls"][0], "fit");
            Busy(shop["cores"][0], "sell");
        }

        /// <summary>Made: no core, and a registration that the Registry has suspended. The own ship can still be offered with its core. No quest is tracked.</summary>
        private static void CoresNone(ScreenStage stage)
        {
            CoresAway(stage);
            stage.Server.Frames["port.industry"]["core_shop"]["cores"] = JsonNode.NewArray();
            stage.Server.Frames["port.industry"]["core_shop"]["offers"]["rows"] = JsonNode.NewArray();
            stage.Server.Frames["port.operations"]["end_user"]["status"] = JsonNode.FromString("suspended");
            stage.Server.Frames["port.fleet"]["hulls"]["rows"][0]["standing"] = JsonNode.FromString("title");
            stage.Server.Frames["tacsim.quests"] = JsonNode.Parse(@"{""schema"":1,""active"":[],""available"":[],""completed"":[]}");
        }

        private static void Cores(ScreenStage stage)
        {
            stage.Take("port.industry", "port_industry_core_shop.json", "core_shop");
            stage.Take("port.operations", "port_operations_end_user.json", "end_user");
            // The time that an offer has left goes by the hour of its own answer.
            stage.Server.Frames["port.industry"]["now_ic"] = JsonNode.FromLong(173_244);
        }

        /// <summary>The player is in the Exchange Hall: the two sentences of the server for that (`hardware/counter.rs`, `hardware/sale`).</summary>
        private static void CoresAway(ScreenStage stage)
        {
            Cores(stage);
            var shop = stage.Server.Frames["port.industry"]["core_shop"];
            shop["fit"]["hulls"] = JsonNode.NewArray();
            shop["fit"]["can_fit"] = JsonNode.FromBool(false);
            shop["fit"]["fit_blocked_text"] = JsonNode.FromString("Fittings are signed at the Basin fitting shop.");
            shop["cores"][0]["sell_blocked_text"] = JsonNode.FromString("The fitting shop buys cores only across its own counter.");
        }
    }
}
#endif
