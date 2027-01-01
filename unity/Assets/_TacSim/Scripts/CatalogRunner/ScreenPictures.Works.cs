#if UNITY_EDITOR || TACSIM_CATALOG_RUNNER
using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;

namespace TacSim.Tests
{
    /// <summary>
    /// The pictures of the catalog of the works and of the quote. The recorded answer of the works is one of Stickney Yards. What a picture shows at
    /// Ceres is made from it: the same rows without those of the heavy yard, which is how the server answers there.
    /// </summary>
    internal static partial class ScreenPictures
    {
        private const string Gallery = "Yard Observation Gallery", Spine = "Yard Maintenance Spine";

        // A method, since the order of static fields over two files is not defined.
        private static ScreenPicture[] WorksPictures() => new[]
        {
            // Board 9a-1: a quote that is short of a good, and a recipe of the quest.
            Catalog("trade-works", "2 t of metal concentrate are missing.", stage =>
            {
                WorksAtCeres(stage, FullHoldFeed.Held("metal_ore", 32, 0, source: "mined"), FullHoldFeed.Held("metals", 3, 20_000));
                WorksQuest(stage, "ceres", "supply", 5);
                QuoteOf(stage, "structural_alloys", 1, 39_700);
            }, null, AsksFor("structural_alloys")),
            // Board 9a-3: eight inputs, five of them missing, and the booking waits for its second press.
            Catalog("trade-works-quote", "Press again to send: books one Mk2 biped hull", stage =>
            {
                WorksAtStickney(stage, FullHoldFeed.Held("structural_alloys", 40, 45_000), FullHoldFeed.Held("industrial_parts", 16, 52_000), FullHoldFeed.Held("tacsim.part.core.line", 1, null));
                QuoteOf(stage, "biped_mk2", 1, 611_500);
            }, TacSimWorksSection.HeavyYard, AsksFor("biped_mk2"), Books),
            Catalog("works-rest", TacSimWorksQuote.Pick, stage => WorksAtStickney(stage, FullHoldFeed.Held("metal_ore", 35, 0, source: "mined"))),
            Catalog("works-ten-runs", "882 cr when the work starts", stage =>
            {
                WorksAtCeres(stage, FullHoldFeed.Held("metal_ore", 100, 0, source: "mined"));
                QuoteOf(stage, "metals", 10, 88_200);
            }, null, stage =>
            {
                stage.Hud.Works.State.Ask("metals", 10);
                stage.Hud.Works.Draw();
            }),
            Catalog("works-asking", TacSimWorksQuote.Asks, stage => WorksAtCeres(stage, FullHoldFeed.Held("metals", 3, 20_000)), null, stage => stage.Server.Silent = true, AsksFor("structural_alloys")),
            Catalog("works-refused", "Ceres Freeport sells you no such order now.", stage =>
            {
                WorksAtCeres(stage, FullHoldFeed.Held("metals", 3, 20_000));
                QuoteOf(stage, "structural_alloys", 1, 39_700, "Ceres Freeport sells you no such order now.");
            }, null, AsksFor("structural_alloys")),
            Catalog("works-org", "From the treasury of Larkline", stage =>
            {
                WorksAtStickney(stage, FullHoldFeed.Held("structural_alloys", 40, 45_000), FullHoldFeed.Held("industrial_parts", 12, 52_000));
                ForOrganizations(stage);
                stage.Server.Frames["port.industry recipe"] = RecordedPortServer.Sample("port_industry_recipe.json");
                stage.Server.Frames["port.industry recipe"]["recipes"]["yard"]["rows"][0]["fund"]["organizations"]["rows"].Add(JsonNode.Parse(
                    @"{""can_fund"":false,""fund_blocked_text"":""No house sells a hauler power plant now."",""organization_id"":31,""organization_name"":""Larkline""}"));
            }, TacSimWorksSection.LightYard, AsksFor("dray"), stage => stage.PressNamed(TacSimWorksQuoteCard.ForName), stage => stage.PressNamed($"{TacSimWorksQuoteCard.ForName}List_31")),
            Catalog("works-no-ship", "847 cr held now, back when the order is done", stage =>
            {
                WorksAtStickney(stage);
                var ship = stage.Server.Frames["port.trade"]["ship"];
                (ship["port"], ship["port_name"]) = (JsonNode.FromString("ceres_port"), JsonNode.FromString("Ceres Freeport"));
                QuoteOf(stage, "structural_alloys", 1, 39_700);
            }, null, stage => stage.Hud.OpenWorks(recipe: "structural_alloys")),
            new ScreenPicture
            {
                Id = "works-aboard", Room = "bridge", At = "trade Industry", Words = "You are aboard. The works takes orders from the port.", Before = stage =>
                {
                    WorksAtCeres(stage);
                    // So the server answers aboard: no port, no front, and the name of the port where the ship lies.
                    Nowhere(stage, "Ceres Freeport");
                    foreach (string key in new[] { "venue", "port_name", "locker", "berth" }) stage.Server.Frames["port.trade"][key] = JsonNode.Null;
                    stage.Server.Frames["port.trade"]["listings"] = JsonNode.NewArray();
                },
                Go = Ways(OpensCatalog(TacSimWorksSection.Refining)),
            },
            Catalog("works-heavy-away", "The heavy yard is at Stickney Yards.", stage => WorksAtCeres(stage), TacSimWorksSection.HeavyYard),
            // A port without works and yard, such as Aitken Highport.
            Catalog("works-no-front", "The works are at Ceres Freeport and Stickney Yards.", stage =>
            {
                WorksAt(stage, "luna", "Aitken Highport");
                StandsIn(stage, "Cabeus Exchange", "neighborhood.aitken_highport", "room.l07_exchange");
                foreach (string section in new[] { "facilities", "recipes" })
                    foreach (string front in new[] { "works", "yard" }) stage.Server.Frames["port.industry"][section][front] = JsonNode.Null;
            }),
            Catalog("works-booked", "Order 173 is booked.", stage =>
            {
                WorksAtCeres(stage, FullHoldFeed.Held("metals", 3, 20_000));
                QuoteOf(stage, "structural_alloys", 1, 39_700);
            }, null, AsksFor("structural_alloys"), Books, stage =>
            {
                stage.Server.Frames["port.industry"]["orders"]["rows"].AsArray().Insert(0, WorksFrames.Short(WithoutBill(OrderAtWorks(stage, 173, "structural_alloys", 1)), WorksFrames.Lack("metals", "metal concentrate", 0, 5, "open", 21_000, 2, brings: 3)));
                stage.Server.Frames["port.industry"]["open_contract_count"] = JsonNode.FromLong(1);
                Books(stage);
            }),
            // Nobody refused it, and its yard agent has not booked it yet. A second goes by with each step of a picture.
            Catalog("works-funded", "Sent to the treasury of Meridiani", stage =>
            {
                WorksAtStickney(stage);
                ForOrganizations(stage);
                stage.Server.Frames["port.industry recipe"] = RecordedPortServer.Sample("port_industry_recipe.json");
            }, TacSimWorksSection.LightYard, new Action<ScreenStage>[] { AsksFor("dray"), stage => stage.PressNamed(TacSimWorksQuoteCard.ForName), stage => stage.PressNamed($"{TacSimWorksQuoteCard.ForName}List_30"), Funds, Funds }
                .Concat(Enumerable.Repeat<Action<ScreenStage>>(_ => ScreenStage.AMoment(), (int)TacSimWorksState.BookingWait)).Append(stage => stage.Hud.Works.Draw()).ToArray()),
        };

        private static void Funds(ScreenStage stage) => PressTheAct(stage, $"{TacSimWorksState.FundId}30");

        /// <summary>The tab on a section.</summary>
        internal static Action<ScreenStage> OpensCatalog(TacSimWorksSection? section) => stage => stage.Hud.OpenWorks(section);

        private static ScreenPicture Catalog(string id, string words, Action<ScreenStage> before, TacSimWorksSection? section = null, params Action<ScreenStage>[] then) => new ScreenPicture
        {
            Id = id, At = "trade Industry", Words = words, Before = before, Go = new[] { OpensCatalog(section ?? TacSimWorksSection.Refining) }.Concat(then).ToArray(),
        };

        internal static Action<ScreenStage> AsksFor(string recipe) => stage => PressTheAct(stage, TacSimWorksCatalog.KeyOf + recipe);

        private static void Books(ScreenStage stage) => PressTheAct(stage, TacSimWorksState.BookId);

        private static void PressTheAct(ScreenStage stage, string id)
        {
            ScreenStage.AMoment();
            stage.PressAct(id);
        }

        // ---- The frames -------------------------------------------------------------------------------------------------

        private static void WorksAt(ScreenStage stage, string venue, string name)
        {
            var (industry, trade) = (stage.Server.Frames["port.industry"], stage.Server.Frames["port.trade"]);
            foreach (var at in new[] { industry, trade }) (at["venue"], at["port_name"]) = (JsonNode.FromString(venue), JsonNode.FromString(name));
            industry["port"] = JsonNode.FromString($"{venue}_port");
            var ship = trade["ship"];
            (ship["port"], ship["port_name"]) = (JsonNode.FromString($"{venue}_port"), JsonNode.FromString(name));
            foreach (var good in trade["market_bulletins"]["by_good"].AsObject().Values)
                foreach (var quote in good.AsArray()) quote["is_current_port"] = JsonNode.FromBool(quote.Str("venue") == venue);
            industry["orders"] = BookedOrders();
            industry["open_contract_count"] = JsonNode.FromLong(0);
        }

        private static JsonNode BookedOrders() => JsonNode.Parse(@"{""record_unreadable"":false,""rows"":[],""total"":0,""truncated"":false}");

        /// <summary>The player stands at Ceres, where the works has the same recipes and the yard only the light ones.</summary>
        internal static void WorksAtCeres(ScreenStage stage, params JsonNode[] hold)
        {
            AtCeres(stage);
            WorksAt(stage, "ceres", "Ceres Freeport");
            FullHoldFeed.Load(stage.Server.Frames["port.trade"], 100, hold);
            var industry = stage.Server.Frames["port.industry"];
            var yard = industry["facilities"]["yard"];
            (yard["is_heavy_yard"], yard["capabilities"]) = (JsonNode.FromBool(false), JsonNode.Parse(@"[""tacsim.yard""]"));
            industry["recipes"]["yard"]["rows"].AsArray().RemoveAll(row => row.Bool("requires_heavy_yard"));
        }

        /// <summary>The player stands at Stickney, where the recorded answer of the works is from.</summary>
        internal static void WorksAtStickney(ScreenStage stage, params JsonNode[] hold)
        {
            WorksAt(stage, "stickney", "Stickney Yards");
            FullHoldFeed.Load(stage.Server.Frames["port.trade"], 100, hold);
            StandsIn(stage, "Materials Exchange", "neighborhood.stickney_yards", "room.p08_exchange");
        }

        /// <summary>The room in which the client starts is that of another port.</summary>
        private static void StandsIn(ScreenStage stage, string name, string pack, string entry)
        {
            var room = stage.Parts["rooms"]["exchange"];
            room["name"] = JsonNode.FromString(name);
            (room["ambient"]["atlas"]["pack"], room["ambient"]["atlas"]["entry"]) = (JsonNode.FromString(pack), JsonNode.FromString(entry));
        }

        /// <summary>The answer of the works to a player who is in no port: every section is empty, and aboard it names the port where the ship lies.</summary>
        internal static void Nowhere(ScreenStage stage, string aboard)
        {
            var industry = stage.Server.Frames["port.industry"];
            foreach (string key in new[] { "venue", "port", "port_name" }) industry[key] = JsonNode.Null;
            industry["aboard_docked_port_name"] = aboard == null ? JsonNode.Null : JsonNode.FromString(aboard);
            foreach (string section in new[] { "facilities", "recipes" }) industry[section] = JsonNode.Parse(@"{""works"":null,""yard"":null}");
        }

        /// <summary>Meridiani may order, and Larkline may not now.</summary>
        internal static void ForOrganizations(ScreenStage stage)
        {
            var facilities = stage.Server.Frames["port.industry"]["facilities"] = RecordedPortServer.Sample("port_industry_organizations.json")["facilities"];
            foreach (string front in new[] { "works", "yard" })
                facilities[front]["organizations"]["rows"].Add(JsonNode.Parse(@"{""organization_id"":31,""organization_name"":""Larkline"",""may_order"":false,""order_blocked_text"":""Larkline has 16 open orders, which is as many as it may have."",""booking_fee_minor"":null,""booking_fee_text"":null}"));
        }

        /// <summary>What the server answers about so many runs of a recipe: its recorded row, with a bill for these runs.</summary>
        /// <param name="feeMinor">For all of them. It is not that of one run times the runs.</param>
        /// <param name="refused">Why it takes no such order, and then there is no quote.</param>
        internal static void QuoteOf(ScreenStage stage, string recipe, int runs, long feeMinor, string refused = null)
        {
            var industry = stage.Server.Frames["port.industry"];
            var answer = RecordedPortServer.Sample("port_industry_recipe.json");
            foreach (string key in new[] { "venue", "port", "port_name" }) answer[key] = industry[key];
            foreach (string front in new[] { "works", "yard" })
            {
                var rows = JsonNode.NewArray();
                foreach (var one in industry["recipes"][front]["rows"].AsArray().Where(row => row.Str("recipe") == recipe))
                {
                    var row = one.Clone();
                    row["quote_blocked_text"] = refused == null ? JsonNode.Null : JsonNode.FromString(refused);
                    if (refused == null)
                    {
                        var bill = row["inputs"].Clone();
                        foreach (var good in bill.AsArray()) good["units"] = JsonNode.FromLong(good.Long("units") * runs);
                        row["quote"] = JsonNode.Parse($@"{{""quantity"":{runs},""work_units"":{row.Long("work_units") * runs},""ic_days"":1,""fee_minor"":{feeMinor},""fee_text"":""{feeMinor / 100}.00cr"",""booking_fee_minor"":{row.Long("booking_fee_minor")},""booking_fee_text"":""""}}");
                        row["quote"]["bill"] = bill;
                    }
                    rows.Add(row);
                }
                answer["recipes"][front] = RecordedPortServer.Object(("rows", rows), ("total", JsonNode.FromLong(rows.Count)), ("truncated", JsonNode.FromBool(false)));
            }
            stage.Server.Frames["port.industry recipe"] = answer;
        }

        /// <summary>An order of the player at the works of this port, out of the recorded one.</summary>
        internal static JsonNode OrderAtWorks(ScreenStage stage, int id, string recipe, int runs)
        {
            var (order, industry) = (RecordedPortServer.Sample("port_industry.json")["orders"]["rows"][0].Clone(), stage.Server.Frames["port.industry"]);
            (order["id"], order["recipe"], order["quantity"]) = (JsonNode.FromLong(id), JsonNode.FromString(recipe), JsonNode.FromLong(runs));
            foreach (string key in new[] { "venue", "port", "port_name" }) order[key] = industry[key];
            return order;
        }

        /// <summary>The recorded order is of another recipe, and so is its bill.</summary>
        private static JsonNode WithoutBill(JsonNode order) => WorksFrames.Put(order, ("bill", JsonNode.NewArray()));

        /// <summary>The tracked quest waits for five runs of milling at a port.</summary>
        /// <param name="at">`order`, `supply`, `working` or `collect`. With an order it is 172.</param>
        internal static void WorksQuest(ScreenStage stage, string port, string at, int ordered)
        {
            stage.Server.Frames["tacsim.quests"] = QuestOfTheWorks(port, at, ordered);
            if (ordered == 0) return;
            var order = OrderAtWorks(stage, 172, "metals", ordered);
            // The ore that it still lacks is in the hold of the picture.
            if (at == "supply") WorksFrames.Short(WithoutBill(order), WorksFrames.Lack(WorksFrames.Ore, WorksFrames.OreLabel, Math.Max(0, ordered * 10 - 32), ordered * 10, why: "No port on the lane sells metal ore, run-of-mine.", brings: Math.Min(32, ordered * 10)));
            stage.Server.Frames["port.industry"]["orders"]["rows"].Add(order);
            stage.Server.Frames["port.industry"]["open_contract_count"] = JsonNode.FromLong(1);
        }

        internal static JsonNode QuestOfTheWorks(string port, string at, int ordered, int have = 0) => JsonNode.Parse($@"{{""schema"":1,""available"":[],""completed"":[],""active"":[{{""key"":""tacsim.quests.guided_onboarding/quest.dov_milling"",
            ""title"":""Make Your Ore Worth More"",""category"":""optional"",""turn_in_name"":""Dov Akintola"",""checkpoints"":[{{""id"":""mill"",""title"":""Have 5 runs of metal ore milled"",""checked"":false,""live_ready"":false,
            ""objective"":{{""kind"":""works_order"",""market"":""{port}"",""recipe"":""metals"",""runs"":5}},""progress"":{{""have"":{have},""need"":5,""pending"":{ordered},""stage"":""{at}""}}}}]}}]}}");
    }
}
#endif
