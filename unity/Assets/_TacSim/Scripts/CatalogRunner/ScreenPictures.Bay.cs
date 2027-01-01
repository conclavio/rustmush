#if UNITY_EDITOR || TACSIM_CATALOG_RUNNER
using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Core;
using TacSim.UI;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>The pictures of the ship bay. Those of the core shop stand behind them, in a file of their own.</summary>
    internal static partial class ScreenPictures
    {
        // A method, since the order of static fields over two files is not defined.
        private static ScreenPicture[] BayPictures() => new[]
        {
            Section("trade-bay", TacSimWorksSection.ShipBay, "Order 1", Take("port.industry", "port_industry_bay.json", "bay", "orders")),
            SectionIn(BayRoom, "trade-bay-workshop", TacSimWorksSection.ShipBay, "Press again to send", Workshop,
                stage => TickRow(stage, "unjam:cannon"), stage => TickRow(stage, "replace:machine_gun"), PressBay(TacSimBayTable.OrderId)),
            Section("bay-elsewhere", TacSimWorksSection.ShipBay, "Walk to the Dockmaster's Office", Elsewhere),
            SectionIn(BayRoom, "bay-under-way", TacSimWorksSection.ShipBay, "OTHER WORK, IN THE ORDER OF THE WORKSHOP", stage => SetBay(stage, ShipUnderWork(), RigOfTheWorkshop())),
            Section("bay-field", TacSimWorksSection.ShipBay, "Waits under a field", stage => SetBay(stage, RigUnderAField())),
            Section("bay-whole", TacSimWorksSection.ShipBay, TacSimBayTable.NothingToDo, stage => SetBay(stage, WholeShipElsewhere())),
            Section("bay-aboard", TacSimWorksSection.ShipBay, "Hulls are berthed from a port's workshop.", RigAboard),
            Section("bay-away", TacSimWorksSection.ShipBay, "Order 1 job", stage => SetBay(stage, RigAway()), stage => TickRow(stage, "unjam:cannon")),
            SectionIn(BayRoom, "bay-salvaged", TacSimWorksSection.ShipBay, "At your risk", stage => SetBay(stage, SalvagedRig())),
            SectionIn(BayRoom, "bay-for-sale", TacSimWorksSection.ShipBay, BayForSale, stage =>
            {
                WithoutAQuest(stage);
                SetBay(stage, ShipForSale());
            }),
            SectionIn(BayRoom, "bay-armor", TacSimWorksSection.ShipBay, "Order 2 jobs", ArmorCanBeOrdered, stage => TickRow(stage, "armor:hull"), stage => TickRow(stage, "armor:left_track")),
            SectionIn(BayRoom, "bay-scrap", TacSimWorksSection.ShipBay, "breaks the hull up for good", stage => Carriers(stage, 2), PressBay(TacSimBayTable.ScrapId)),
            SectionIn(BayRoom, "bay-stow", TacSimWorksSection.ShipBay, "STOW THE RIG IN", stage => Carriers(stage, 3), PressBay(TacSimBayView.StowInId)),
            Section("bay-none", TacSimWorksSection.ShipBay, TacSimBayView.NoHull, stage => SetBay(stage)),
        }.Concat(CorePictures()).ToArray();

        private const string BayRoom = "room.c14_dockmaster";
        // Sentences of the server for frames that are made: `order_gate`, `HELD_OPEN` and `UNDER_SALE` in `port/bay_work/mod.rs`, `ready` in `port/bay_work/strip.rs`.
        private const string BayOrders = "Orders for that hull are taken in the workshop it stands in.", BayDone = "That is done in the workshop the hull stands in.", BayHeld = "That hull is held for work in progress; +bay/cancel it first.";
        private const string BayForSale = "That hull is up for sale; nothing comes off or goes on until she is sold or the sale is withdrawn or lapses.", BayBerthFirst = "Parts come off and hulls are broken up in a workshop; berth her first.";

        /// <summary>A section of the tab Works &amp; yard.</summary>
        private static ScreenPicture Section(string id, TacSimWorksSection section, string words, Action<ScreenStage> before, params Action<ScreenStage>[] then) =>
            SectionIn(null, id, section, words, before, then);

        /// <param name="room">A room of Ceres Freeport where the player stands, or null for the Exchange Hall.</param>
        private static ScreenPicture SectionIn(string room, string id, TacSimWorksSection section, string words, Action<ScreenStage> before, params Action<ScreenStage>[] then) => new ScreenPicture
        {
            Id = id, At = "trade Industry", Words = words, Before = before, Go = new Action<ScreenStage>[]
            {
                stage =>
                {
                    if (room != null) stage.StandIn("neighborhood.ceres_freeport", room);
                },
                stage => stage.Hud.OpenWorks(section),
            }.Concat(then).ToArray(),
        };

        /// <summary>A press on the row of a job.</summary>
        internal static void TickRow(ScreenStage stage, string selector)
        {
            ScreenStage.AMoment();
            stage.Hud.Works.Host.Into.GetComponentsInChildren<Button>().First(one => one.transform.parent.name == TacSimBayTable.JobKey + selector).onClick.Invoke();
        }

        private static Action<ScreenStage> PressBay(string act) => stage =>
        {
            ScreenStage.AMoment();
            stage.PressAct(act);
        };

        private static void SetBay(ScreenStage stage, params JsonNode[] rows)
        {
            var list = JsonNode.NewArray();
            foreach (var row in rows) list.Add(row);
            stage.Server.Frames["port.industry"]["bay"] = RecordedPortServer.Object(("rows", list), ("total", JsonNode.FromLong(rows.Length)), ("truncated", JsonNode.FromBool(false)));
        }

        private static JsonNode RigOfTheWorkshop() => RecordedPortServer.Sample("port_industry_workshop.json")["bay"]["rows"][0];

        /// <summary>
        /// The recorded rig. The workshop has the new part here, so that two jobs can be ordered together, and the carrier that it came off is a Dray-P, which
        /// alone has a bay.
        /// </summary>
        private static JsonNode RigWithTwoJobs()
        {
            var rig = RigOfTheWorkshop();
            foreach (var job in rig["quote"]["jobs"].AsArray())
            {
                if (job.Str("selector") != "replace:machine_gun") continue;
                job["can_order"] = JsonNode.FromBool(true);
                job["order_blocked_text"] = JsonNode.Null;
            }
            rig["quote"]["total"]["order_blocked_text"] = rig["quote"]["jobs"][0]["order_blocked_text"];
            return rig;
        }

        private static void Workshop(ScreenStage stage)
        {
            OffTheCarrier(stage);
            SetBay(stage, RigWithTwoJobs(), ThinShip());
        }

        /// <summary>
        /// The ship of the player is the carrier that the recorded rig came off: a Dray-P with two bays, 86 t and 103.2 m³. Its hold has what the sentences of
        /// that record say: no rounds and no fittings.
        /// </summary>
        /// <param name="lots">What is in the hold, or nothing for some alloys and metals.</param>
        internal static void OffTheCarrier(ScreenStage stage, params JsonNode[] lots)
        {
            var trade = stage.Server.Frames["port.trade"];
            foreach (var (key, value) in new[] { ("hull_id", "#411"), ("class", "Dray-P"), ("unit", "tacsim.unit.dray_p") }) trade["ship"][key] = JsonNode.FromString(value);
            FullHoldFeed.Load(trade, 86, lots.Length > 0 ? lots : new[] { FullHoldFeed.Held("structural_alloys", 12, 45_000), FullHoldFeed.Held("metals", 3, 20_000) });
            trade["ship"]["stowage"]["cargo_limit_l"] = JsonNode.FromLong(103_200);
        }

        private static void WithoutAQuest(ScreenStage stage) => stage.Server.Frames["tacsim.quests"] = JsonNode.Parse(@"{""schema"":1,""active"":[],""available"":[],""completed"":[]}");

        /// <summary>The ship as the list has it beside its first hull: without what the server works out for that one alone.</summary>
        private static JsonNode ThinShip()
        {
            var ship = WholeShip();
            ship["hull_id"] = JsonNode.FromString("#411");
            ship["class"] = JsonNode.FromString("Dray-P");
            foreach (string key in new[] { "sections", "components", "magazines", "quote", "scrap", "bale_return", "stow_targets", "can_order", "can_cancel", "can_berth" }) ship[key] = JsonNode.Null;
            return ship;
        }

        private static void ShutBay(JsonNode of, string act, string why)
        {
            of[$"can_{act}"] = JsonNode.FromBool(false);
            of[$"{act}_blocked_text"] = JsonNode.FromString(why);
        }

        private static void OpenBay(JsonNode of, string act) => (of[$"can_{act}"], of[$"{act}_blocked_text"]) = (JsonNode.FromBool(true), JsonNode.Null);

        /// <summary>No work can be ordered, and nothing comes off and nothing is broken up, each for one reason.</summary>
        private static JsonNode ShutAll(JsonNode row, string order, string workshop)
        {
            ShutBay(row, "order", order);
            foreach (var job in row["quote"]["jobs"].AsArray())
            {
                ShutBay(job, "order", order);
                job["fits"] = JsonNode.Null;
            }
            if (row["quote"]["total"].IsObject) ShutBay(row["quote"]["total"], "order", order);
            foreach (var part in row["components"].AsArray()) ShutBay(part, "strip", workshop);
            ShutBay(row["scrap"], "scrap", workshop);
            row["scrap"]["credit_minor"] = row["scrap"]["credit_text"] = JsonNode.Null;
            ShutBay(row["bale_return"], "return", workshop);
            row["bale_return"]["credit_minor"] = row["bale_return"]["credit_text"] = JsonNode.Null;
            foreach (var carrier in row["stow_targets"].AsArray() ?? new List<JsonNode>()) ShutBay(carrier, "stow", workshop);
            return row;
        }

        /// <summary>The player is in the Exchange Hall, and the rig in the workshop: the two sentences of the server for that (`order_gate` and `strip_gate` in `port/bay_work`).</summary>
        private static void Elsewhere(ScreenStage stage)
        {
            OffTheCarrier(stage);
            SetBay(stage, ShutAll(RigOfTheWorkshop(), BayOrders, BayDone), ThinShip());
        }

        /// <summary>A ship of one's own that lacks nothing, seen from the Exchange Hall. Made, as <see cref="WholeShip"/> is.</summary>
        internal static JsonNode WholeShipElsewhere() => ShutAll(WholeShip(), BayOrders, BayDone);

        private static JsonNode BayJob(string kind, string on, string target, int credits, int icSecs, string more = "") => JsonNode.Parse($@"{{""selector"":""{kind}:{target}"",""target"":""{target}"",""text"":""{kind} {target}"",""job"":{{""kind"":""{kind}"",""{on}"":""{target}""{more}}},
            ""needs_facility"":""carrier bay"",""cost_minor"":{credits * 100},""cost_text"":""{credits}.00cr"",""part_minor"":0,""part_text"":""0.00cr"",""duration_ic_secs"":{icSecs},""points"":{(kind == "armor" ? 100 : 0)},""can_order"":true,""order_blocked_text"":null,""fits"":null}}");

        /// <summary>Made: a Dray whose hull gets armor and whose power plant is mended, with other work beside it, and some loose material.</summary>
        internal static JsonNode ShipUnderWork()
        {
            var ship = WholeShip();
            (ship["condition"], ship["needs_repair"]) = (JsonNode.FromString("damaged"), JsonNode.FromBool(true));
            var sections = ship["sections"].AsArray();
            (sections[0]["points"], sections[2]["points"]) = (JsonNode.FromLong(760), JsonNode.FromLong(150));
            ship["components"][0]["condition"] = JsonNode.FromString("damaged");
            (ship["magazines"][0]["rounds"], ship["magazines"][2]["rounds"]) = (JsonNode.FromLong(1_600), JsonNode.FromLong(1));
            ship["bale"] = JsonNode.Parse(@"{""alloys_kg"":450,""fittings_kg"":220}");
            var jobs = JsonNode.NewArray();
            jobs.Add(BayJob("armor", "section", "hull", 288, 8_640));
            jobs.Add(BayJob("armor", "section", "drive", 120, 3_600));
            jobs.Add(BayJob("magazine", "mount", "pdc_dorsal", 12, 1_800, @",""good"":""ammo_pd"",""rounds"":400"));
            jobs.Add(BayJob("magazine", "mount", "decoys", 6, 900, @",""good"":""decoy_canister"",""rounds"":3"));
            ship["quote"]["jobs"] = jobs;
            // As `build_quote_json` of the server does: a total whenever there is work, and what the work takes.
            ship["quote"]["total"] = JsonNode.Parse($@"{{""fee_minor"":{jobs.AsArray().Sum(job => job.Long("cost_minor") + job.Long("part_minor"))},""duration_ic_secs"":{jobs.AsArray().Sum(job => job.Long("duration_ic_secs"))},""can_order"":true,""order_blocked_text"":null}}");
            ship["quote"]["draws"] = JsonNode.Parse(@"[{""good"":""structural_alloys"",""good_label"":""structural alloy stock"",""units"":1,""source"":""hold""},{""good"":""industrial_parts"",""good_label"":""yard fittings, crated"",""units"":1,""source"":""hold""},
                {""good"":""ammo_pd"",""good_label"":""point-defense rounds"",""units"":400,""source"":""stores""},{""good"":""decoy_canister"",""good_label"":""decoy canister, crated"",""units"":3,""source"":""stores""}]");
            ship["quote"]["bale_after"] = JsonNode.Parse(@"{""alloys_kg"":820,""fittings_kg"":640}");
            ShutAll(ship, BayHeld, BayHeld);
            ship["last_order"] = BayOrder("workshop", 95_000, left: 7_100, paused: null, BayJob("armor", "section", "hull", 288, 8_640), BayJob("mend", "component", "power", 662, 3_600));
            OpenBay(ship, "cancel");
            return ship;
        }

        private static JsonNode BayOrder(string place, int feeMinor, int left, int? paused, params JsonNode[] jobs)
        {
            var order = JsonNode.Parse($@"{{""seq"":1,""status"":""open"",""right"":""title"",""facility_class"":""{place}"",""fee_minor"":{feeMinor},""started_ic"":300,""due_ic"":{300 + left},""remaining_ic_secs"":{paused ?? left},""paused_remaining_ic_secs"":{(paused is { } rest ? rest.ToString() : "null")},""closed_ic"":null,""note"":null,""settling"":false}}");
            order["jobs"] = JsonNode.NewArray();
            foreach (var job in jobs) order["jobs"].Add(job);
            order["job_count"] = JsonNode.FromLong(jobs.Length);
            return order;
        }

        /// <summary>Made: the recorded rig in the bay of its carrier, on the ground away from port, where a field holds up the work (`paused` of an order).</summary>
        internal static JsonNode RigUnderAField()
        {
            var rig = ShutAll(RigAway(), BayHeld, BayHeld);
            rig["last_order"] = BayOrder("carrier bay", 0, left: 5_400, paused: 5_400, BayJob("unjam", "component", "cannon", 0, 14_400));
            OpenBay(rig, "cancel");
            ShutBay(rig, "berth", BayHeld);
            return rig;
        }

        private static JsonNode InTheBay(bool away)
        {
            var rig = RigOfTheWorkshop();
            rig["berthed"] = rig["stow_targets"] = JsonNode.Null;
            rig["facility"] = JsonNode.Parse($@"{{""facility_id"":""#429"",""workshop_name"":null,""room_entry"":null,""class"":""carrier bay"",""away"":{(away ? "true" : "false")},""multiplier_permille"":{(away ? 1000 : 1200)}}}");
            if (away) rig["port"] = rig["port_name"] = rig["venue"] = JsonNode.Null;
            ShutBay(rig, "berth", "Hulls are berthed from a port's workshop.");
            return rig;
        }

        /// <summary>Made: so a rig stands after each trip, in the bay of its carrier at a port, and the player in the Exchange Hall.</summary>
        private static void RigAboard(ScreenStage stage)
        {
            OffTheCarrier(stage);
            SetBay(stage, AboardAtCeres());
        }

        internal static JsonNode AboardAtCeres() => ShutAll(InTheBay(away: false), "Orders for that hull are taken in the carrier bay it stands in.", BayBerthFirst);

        /// <summary>Made: the same away from port, where the crew does the work in twice the time and nobody is paid (`build_quote_json` of the server).</summary>
        internal static JsonNode RigAway()
        {
            var rig = ShutAll(InTheBay(away: true), string.Empty, BayBerthFirst);
            OpenBay(rig, "order");
            const string rounds = "The work draws 24 of 105 mm HE rounds from the carrier's hold, which carries 0.", plates = "The work draws 1 of yard fittings, crated from the carrier's hold, which carries 0.";
            const string workshop = "OWP-ES-01's machine_gun is destroyed: a workshop must replace it — the Dockmaster's Office at Ceres Freeport, or the Refit Hall at Stickney Yards.";
            foreach (var job in rig["quote"]["jobs"].AsArray())
            {
                job["cost_minor"] = job["cost_text"] = job["part_minor"] = job["part_text"] = JsonNode.Null;
                string kind = job["job"].Str("kind");
                if (kind != "replace") job["duration_ic_secs"] = JsonNode.FromLong(2 * job.Long("duration_ic_secs"));
                if (kind == "unjam") OpenBay(job, "order");
                else ShutBay(job, "order", kind == "armor" ? plates : kind == "rearm" ? rounds : workshop);
            }
            var all = rig["quote"]["total"];
            all["fee_minor"] = all["fee_text"] = JsonNode.Null;
            all["duration_ic_secs"] = JsonNode.FromLong(185_040);
            ShutBay(all, "order", plates);
            return rig;
        }

        /// <summary>Made: the rig is held in custody by who salvaged it. What may come off is the server's to say (`permits` in `port/bay_work/strip.rs`).</summary>
        private static JsonNode SalvagedRig()
        {
            var rig = RigOfTheWorkshop();
            rig["right"] = JsonNode.Parse(@"{""kind"":""salvor"",""text"":""salvage custody (repair at your own risk)""}");
            rig["standing"] = JsonNode.FromString("salvor");
            foreach (var part in rig["components"].AsArray()) ShutBay(part, "strip", "Your right over that hull does not reach taking parts off it.");
            ShutBay(rig["scrap"], "scrap", "Only the hull's title holder may scrap it.");
            rig["scrap"]["credit_minor"] = rig["scrap"]["credit_text"] = JsonNode.Null;
            return rig;
        }

        /// <summary>Made: a damaged ship that its owner has put up for sale.</summary>
        internal static JsonNode ShipForSale()
        {
            var ship = ShipUnderWork();
            ship["last_order"] = ship["bale"] = JsonNode.Null;
            ShutBay(ship, "cancel", "That hull has no open order.");
            ship["under_sale"] = JsonNode.FromBool(true);
            return ShutAll(ship, BayForSale, BayForSale);
        }

        /// <summary>The recorded rig with all that its armor takes in the hold, so that the four armor jobs are on. One of the alloys is sold and lies there still.</summary>
        private static void ArmorCanBeOrdered(ScreenStage stage)
        {
            OffTheCarrier(stage, FullHoldFeed.Held("structural_alloys", 2, 45_000, goingOut: 1), FullHoldFeed.Held("industrial_parts", 20, 52_000));
            SetBay(stage, RigWithArmor());
        }

        internal static JsonNode RigWithArmor()
        {
            var rig = RigOfTheWorkshop();
            foreach (var job in rig["quote"]["jobs"].AsArray())
                if (job["job"].Str("kind") == "armor") OpenBay(job, "order");
            return rig;
        }

        /// <summary>The recorded rig beside two or three carriers of the player. The second of them has no place (`BAY_FULL` in `port/bay_work/mod.rs`).</summary>
        private static void Carriers(ScreenStage stage, int count)
        {
            OffTheCarrier(stage);
            SetBay(stage, RigWithCarriers(count));
        }

        internal static JsonNode RigWithCarriers(int count)
        {
            var rig = RigOfTheWorkshop();
            rig["stow_targets"] = JsonNode.Parse(@"[{""hull_id"":""#411"",""hull_name"":""Salt Moth"",""can_stow"":true,""stow_blocked_text"":null},{""hull_id"":""#520"",""hull_name"":""Drift Barge 31"",""can_stow"":false,""stow_blocked_text"":""Her bay will not take her: every slot is taken.""},
                {""hull_id"":""#533"",""hull_name"":""Ashlar Wake"",""can_stow"":true,""stow_blocked_text"":null}]");
            var some = JsonNode.NewArray();
            foreach (var carrier in rig["stow_targets"].AsArray().Take(count)) some.Add(carrier);
            rig["stow_targets"] = some;
            return rig;
        }

        /// <summary>
        /// A Dray at its berth in Ceres, with nothing to mend. No sample has one, so it is made: the recorded row with the sections, the part and the
        /// magazines of a Dray (`content/units/dray.json`, `content/space/fits.json`).
        /// </summary>
        internal static JsonNode WholeShip()
        {
            var ship = RigOfTheWorkshop();
            foreach (var (key, value) in JsonNode.Parse(@"{""hull_id"":""#200"",""hull_name"":""Salt Moth"",""mark"":""FPC-D-0401"",""class"":""Dray"",""unit"":""tacsim.unit.dray"",""docked"":true,""condition"":""operational"",""needs_repair"":false,
                ""berthed"":null,""stow_targets"":null,""can_berth"":false,""berth_blocked_text"":""There is no such hull here."",
                ""sections"":[{""section"":""hull"",""condition"":""intact"",""points"":1000,""points_max"":1000},{""section"":""hold"",""condition"":""intact"",""points"":570,""points_max"":570},{""section"":""drive"",""condition"":""intact"",""points"":250,""points_max"":250}],
                ""components"":[{""component"":""power"",""section"":""drive"",""condition"":""intact"",""rounds"":null,""rounds_max"":null,""part"":null,""can_strip"":false,""strip_blocked_text"":""That part is not one the bay stocks; it does not come off.""}],
                ""magazines"":[{""mount"":""pdc_dorsal"",""good"":""ammo_pd"",""good_label"":""point-defense rounds"",""rounds"":2000,""rounds_max"":2000},{""mount"":""pdc_ventral"",""good"":""ammo_pd"",""good_label"":""point-defense rounds"",""rounds"":2000,""rounds_max"":2000},{""mount"":""decoys"",""good"":""decoy_canister"",""good_label"":""decoy canister, crated"",""rounds"":4,""rounds_max"":4}],
                ""quote"":{""jobs"":[],""total"":null,""draws"":[],""bale_after"":null,""berth_cost_minor"":null,""berth_cost_text"":null}}").AsObject()) ship[key] = value;
            return ship;
        }
    }
}
#endif
