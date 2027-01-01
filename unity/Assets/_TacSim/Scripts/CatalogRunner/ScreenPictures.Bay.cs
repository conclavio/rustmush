#if UNITY_EDITOR || TACSIM_CATALOG_RUNNER
using System;
using System.Linq;
using TacSim.Core;
using TacSim.UI;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>The pictures of the ship bay and the core shop.</summary>
    internal static partial class ScreenPictures
    {
        // A method, since the order of static fields over two files is not defined.
        private static ScreenPicture[] BayPictures() => new[]
        {
            Section("trade-bay", TacSimWorksSection.ShipBay, "Order 1", Take("port.industry", "port_industry_bay.json", "bay", "orders")),
            SectionIn("room.c14_dockmaster", "trade-bay-workshop", TacSimWorksSection.ShipBay, "Press again to send", Workshop,
                stage => TickRow(stage, "unjam:cannon"), stage => TickRow(stage, "replace:machine_gun"), PressBay(TacSimBayTable.OrderId)),
            Section("bay-elsewhere", TacSimWorksSection.ShipBay, "That is done in the workshop the hull stands in.", Elsewhere),
            Section("bay-whole", TacSimWorksSection.ShipBay, TacSimBayTable.NothingToDo, stage => SetBay(stage, WholeShip())),
            Section("bay-none", TacSimWorksSection.ShipBay, TacSimBayView.NoHull, stage => SetBay(stage)),
            SectionIn("room.c01_berth_gallery", "trade-cores", TacSimWorksSection.CoreShop, "Reserved Mind core, Class II", Cores),
            Section("cores-away", TacSimWorksSection.CoreShop, "Fittings are signed at the Basin fitting shop.", CoresAway),
        };

        /// <summary>A section of the tab Works &amp; yard, while the other lanes have not put theirs in.</summary>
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
                stage =>
                {
                    DeskStandIn.Fill(stage.Hud);
                    stage.Hud.OpenWorks(section);
                },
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

        private static void Workshop(ScreenStage stage) => SetBay(stage, RigWithTwoJobs(), ThinShip());

        /// <summary>The ship as the list has it beside its first hull: without what the server works out for that one alone.</summary>
        private static JsonNode ThinShip()
        {
            var ship = WholeShip();
            foreach (string key in new[] { "sections", "components", "magazines", "quote", "scrap", "bale_return", "stow_targets", "can_order", "can_cancel", "can_berth" }) ship[key] = JsonNode.Null;
            return ship;
        }

        /// <summary>The player is in the Exchange Hall, and the rig in the workshop: the two sentences of the server for that (`order_gate` and `strip_gate` in `port/bay_work`).</summary>
        private static void Elsewhere(ScreenStage stage)
        {
            const string order = "Orders for that hull are taken in the workshop it stands in.", workshop = "That is done in the workshop the hull stands in.";
            var rig = RigOfTheWorkshop();
            void Shut(JsonNode of, string act, string why)
            {
                of[$"can_{act}"] = JsonNode.FromBool(false);
                of[$"{act}_blocked_text"] = JsonNode.FromString(why);
            }
            Shut(rig, "order", order);
            foreach (var job in rig["quote"]["jobs"].AsArray())
            {
                Shut(job, "order", order);
                job["fits"] = JsonNode.Null;
            }
            Shut(rig["quote"]["total"], "order", order);
            foreach (var part in rig["components"].AsArray()) Shut(part, "strip", workshop);
            Shut(rig["scrap"], "scrap", workshop);
            rig["scrap"]["credit_minor"] = rig["scrap"]["credit_text"] = JsonNode.Null;
            Shut(rig["bale_return"], "return", workshop);
            foreach (var carrier in rig["stow_targets"].AsArray()) Shut(carrier, "stow", workshop);
            SetBay(stage, rig);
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
