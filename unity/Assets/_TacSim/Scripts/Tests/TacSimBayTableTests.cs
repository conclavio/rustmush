using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using UnityEngine;
using UnityEngine.UI;
using static TacSim.Tests.TacSimOnPage;

namespace TacSim.Tests
{
    /// <summary>The ship bay of the tab Works &amp; yard: what its rows say of the recorded hulls and of made ones, and what a press does.</summary>
    [TestFixture]
    internal sealed class TacSimBayTableTests
    {
        private const string Order = "Orders for that hull are taken in the workshop it stands in.", InWorkshop = "That is done in the workshop the hull stands in.";

        private static JsonNode Rig() => RecordedPortServer.Sample("port_industry_workshop.json")["bay"]["rows"][0];
        private static JsonNode UnderWay() => RecordedPortServer.Sample("port_industry_bay.json")["bay"]["rows"][0];
        private static JsonNode Job(JsonNode row, string selector) => row["quote"]["jobs"].AsArray().Find(job => job.Str("selector") == selector);
        private static void Shut(JsonNode of, string act, string why) => (of[$"can_{act}"], of[$"{act}_blocked_text"]) = (JsonNode.FromBool(false), JsonNode.FromString(why));
        private static void Open(JsonNode of, string act) => (of[$"can_{act}"], of[$"{act}_blocked_text"]) = (JsonNode.FromBool(true), JsonNode.Null);

        private static TacSimBaySheet Of(JsonNode row, params string[] ticks) => TacSimBayTable.Of(row, new TacSimBayAsks { Ticks = ticks.ToList() });

        private static string Line(TacSimKitTableRow row)
        {
            if (row.Group != null) return $"== {row.Group}";
            if (row.Says != null) return row.Says;
            var words = new List<string>();
            if (row.Tick is { } tick) words.Add(TacSimKitTick.WordsOf(tick));
            foreach (var cell in (row.Cells ?? Array.Empty<TacSimKitCell>()).Where(cell => cell != null)) words.Add(string.Join(" ", new[] { cell.Parts == null ? cell.Words : string.Concat(cell.Parts.Select(part => part.Words)), cell.Unit, cell.Second, cell.Third }.Where(one => !string.IsNullOrEmpty(one))));
            foreach (var act in row.Acts ?? Array.Empty<TacSimAct>()) words.Add($"[{act.Label}{(act.Price == null ? string.Empty : $" {act.Price}")}{(act.IsOn ? string.Empty : " off")}{(act.Reason == null ? string.Empty : $": {act.Reason}")}]");
            if (row.Under != null) words.Add($"! {row.Under}");
            return string.Join(" | ", words);
        }

        internal static List<string> Lines(IEnumerable<TacSimKitTableRow> rows) => rows.Select(Line).ToList();
        private static IEnumerable<TacSimKitTableRow> Rows(TacSimBaySheet sheet) => sheet.Work.Concat(sheet.Parts);
        /// <summary>The rows of both columns.</summary>
        private static List<string> Lines(JsonNode row, params string[] ticks) => Lines(Rows(Of(row, ticks)));
        private static IEnumerable<TacSimAct> Acts(TacSimBaySheet sheet) =>
            Rows(sheet).SelectMany(row => row.Acts ?? Array.Empty<TacSimAct>()).Concat(sheet.Place).Concat(new[] { sheet.Order, sheet.All, sheet.Scrap, sheet.UnderWay?.Cancel }.Where(act => act != null));
        private static TacSimAct Act(TacSimBaySheet sheet, string id) => Acts(sheet).FirstOrDefault(act => act.Id == id);

        // ---- The recorded rig -------------------------------------------------------------------------------------------

        [Test]
        public void TheRecordedRig_HasAllOfItsWork_InTheOrderOfTheServer()
        {
            const string fittings = "The work draws 1 of yard fittings, crated from the carrier's hold, which carries 0.";
            var sheet = Of(Rig());
            Assert.AreEqual(("OWP-ES-01", "rig · unarmed, needs repair", "Berthed at Ceres Freeport, worked on in the Dockmaster's Office, labor at 1.2 times the base rate. Your right: title (everything).", (string)null, "Work, in the order of the workshop"),
                (sheet.Title, sheet.Tells, sheet.Stands, sheet.Held, sheet.WorkLabel));
            CollectionAssert.AreEqual(new[]
            {
                $"{fittings}\nIt holds up the 4 jobs under it.",
                "[-] | Armor the hull | 1,380 cr | 29 min (11.5 game hours)", "[-] | Armor the left track | 144 cr | 3 min (1.2 game hours)", "[-] | Armor the right track | 144 cr | 3 min (1.2 game hours)", "[-] | Armor the turret | 1,116 cr | 23 min (9.3 game hours)",
                "[ ] | Unjam the cannon | 240 cr | 5 min (2.0 game hours)",
                "[-] | Replace the machine gun | 480 cr + part 2,500 cr | 10 min (4.0 game hours) | ! The workshop has no coaxial machine gun in its stores; +market/list the yard, or bring one in the hold.",
                "Machine gun from the hold, intact 10 min (4.0 game hours) | [Fit 480 cr]", "Machine gun from the hold, damaged 10 min (4.0 game hours) | [Fit 480 cr]",
                "[-] | Rearm the cannon, 24 rounds | 7.20 cr | 1 min (30 game minutes) | ! The work draws 24 of 105 mm HE rounds from the carrier's hold, which carries 0.",
                "All the work | 6,011.20 cr | 1 h 14 min (1.2 game days)",
                "== All the work takes from the hold of the Salt Moth", "24 of 105 mm HE rounds", "1 of yard fittings, crated", "2 of structural alloy stock", "It leaves 9 kg of alloys and 336 kg of fittings of loose material.",
            }, Lines(sheet.Work));
            CollectionAssert.AreEqual(new[] { "Engine 120 of 120", "Hull 200 of 1,350", "Left track 100 of 220", "Right track 100 of 220", "Turret 150 of 1,080" }, sheet.Sections.Select(one => $"{one.Name} {one.Figure}"));
            Assert.AreEqual(200f / 1350f, sheet.Sections[1].Share);
        }

        [Test]
        public void TheLeftColumn_HasItsParts_AndScrapStandsByItself()
        {
            var sheet = Of(Rig());
            CollectionAssert.AreEqual(new[]
            {
                "== Parts",
                "Power plant intact · on the hull a new one 22,000 cr | [Take off]", "Cannon jammed · 0 of 24 rounds · on the turret a new one 28,000 cr | [Take off]",
                "Core intact · on the turret | [Take off off: That part is not one the bay stocks; it does not come off.]",
                "Machine gun destroyed · 600 of 600 rounds · on the turret a new one 2,500 cr | [Take off off: The machine_gun is destroyed: there is nothing left to take off.]",
                "Visual sight intact · on the turret a new one 9,000 cr | [Take off]",
                "== Loose material", "Her bale holds nothing to return.",
            }, Lines(sheet.Parts));
            Assert.AreEqual(("Give the rig up", "The workshop breaks the rig up and pays for it. Nothing brings it back."), (sheet.GiveUp, sheet.ScrapDoes));
            // It is berthed, and the line under the name says where.
            CollectionAssert.AreEqual(new[] { "Stow in Salt Moth" }, sheet.Place.Select(act => act.Label));
            CollectionAssert.IsEmpty(sheet.PlaceWhy);
        }

        [Test]
        public void EachActHasItsCommand_AndSaysWhatItDoes()
        {
            var sheet = Of(Rig(), "unjam:cannon");
            (string Command, string Names) Says(TacSimAct act) => (act.Command, act.Names);
            Assert.AreEqual(("+bay/order #588=unjam:cannon", "orders unjam the cannon for 240 cr, about 5 min (2.0 game hours). The rig is held until it is done."), Says(sheet.Order));
            Assert.AreEqual(("Order 1 job", "240 cr"), (sheet.Order.Label, sheet.Order.Price));
            Assert.AreEqual(("+bay/fit #588=machine_gun lot#000000000000264a", "fits the machine gun from the hold (damaged) for 480 cr, about 10 min (4.0 game hours). The rig is held until it is done."), Says(Act(sheet, "bay:fit:machine_gun lot#000000000000264a")));
            Assert.AreEqual(("+bay/strip #588=cannon", "takes the cannon off into the hold."), Says(Act(sheet, "bay:strip:cannon")));
            Assert.AreEqual(("+bay/stow #588=#411", (string)null), Says(Act(sheet, "bay:stow:#411")));
            var scrap = Act(sheet, TacSimBayTable.ScrapId);
            Assert.AreEqual(("+bay/scrap #588", "breaks the hull up for good, for 33,010 cr."), Says(scrap));
            Assert.AreEqual((TacSimKitKind.Destructive, "Confirm scrap"), (scrap.Kind, scrap.Asks));
            // No lot number stands in a word of the client.
            StringAssert.DoesNotContain("lot#", string.Join("\n", Lines(Rows(sheet))));
        }

        // ---- The two orders ---------------------------------------------------------------------------------------------

        [Test]
        public void NothingIsTickedByItself_AndTheButtonSaysWhatIsMissing()
        {
            var sheet = Of(Rig());
            Assert.AreEqual(("Order", (string)null, TacSimBayTable.TickFirst), (sheet.Order.Label, sheet.Order.Command, sheet.Order.Reason));
            Assert.IsFalse(sheet.Work.Any(row => row.Tick == TacSimTick.On));
            Assert.AreEqual(("Order all", "6,011.20 cr", (string)null), (sheet.All.Label, sheet.All.Price, sheet.All.Command));
            StringAssert.StartsWith("The workshop has no coaxial machine gun", sheet.All.Reason);
            Assert.AreEqual("One order at a time. The rig is held until it is done.", sheet.OneAtATime);
        }

        [Test]
        public void TwoTicks_MakeOneOrder_WhichNamesThem()
        {
            var rig = Rig();
            Open(Job(rig, "rearm:cannon"), "order");
            var order = Of(rig, "rearm:cannon", "unjam:cannon").Order;
            // In the order of the workshop, and not in that of the presses.
            Assert.AreEqual(("Order 2 jobs", "247.20 cr", "+bay/order #588=unjam:cannon,rearm:cannon", "orders unjam the cannon and rearm the cannon, 24 rounds for 247.20 cr, about 6 min (2.5 game hours). The rig is held until it is done."),
                (order.Label, order.Price, order.Command, order.Names));
        }

        [Test]
        public void TwoMagazinesWithOneGood_HaveNoSum_AndNoOrderTogether()
        {
            JsonNode Load(string mount) => TacSimBayRows.Job($"magazine:{mount}", 1, $@"""job"":{{""kind"":""magazine"",""mount"":""{mount}"",""good"":""ammo_pd"",""rounds"":200}}");
            var row = TacSimBayRows.Row(@"""class"":""Dray""", Load("pdc_dorsal"), Load("pdc_ventral"));
            StringAssert.Contains("Rearm the upper point-defense guns, 200 rounds", string.Join("\n", Lines(row)));
            Assert.AreEqual("1 cr", Of(row, "magazine:pdc_dorsal").Order.Price);
            var both = Of(row, "magazine:pdc_dorsal", "magazine:pdc_ventral").Order;
            Assert.AreEqual(((string)null, (string)null, "What these cost together is unknown, because two of them load the same rounds. Order one of them alone, or all the work."), (both.Command, both.Price, both.Reason));
        }

        [Test]
        public void ATickThatLeftTheList_OrCanNoLongerBeOrdered_IsGone()
        {
            var ticks = new List<string> { "unjam:cannon", "mend:drive", "armor:hull" };
            var asks = new TacSimBayAsks { Ticks = ticks };
            TacSimBayTable.Of(Rig(), asks);
            CollectionAssert.AreEqual(new[] { "unjam:cannon" }, ticks);
            TacSimBayTable.Of(UnderWay(), asks);
            CollectionAssert.IsEmpty(ticks);
        }

        [Test]
        public void WhatHasNoPrice_CannotBeTicked_AndSaysSo()
        {
            var rig = Rig();
            Job(rig, "unjam:cannon").RemoveKey("cost_minor");
            CollectionAssert.Contains(Lines(rig), "[-] | Unjam the cannon | unknown | 5 min (2.0 game hours) | ! The server did not say how much it is.");
            rig = Rig();
            Open(rig["quote"]["total"], "order");
            rig["quote"]["total"]["fee_minor"] = JsonNode.Null;
            Assert.AreEqual(((string)null, (string)null, "The server did not say how much it is."), (Of(rig).All.Command, Of(rig).All.Price, Of(rig).All.Reason));
        }

        [Test]
        public void TickedArmorWork_ShowsWhatItBringsBack_WithItsFigure()
        {
            var rig = Rig();
            Assert.IsFalse(Of(rig).Sections.Any(one => one.CanTick), "none of it can be ordered");
            Open(Job(rig, "armor:hull"), "order");
            CollectionAssert.AreEqual(new[] { "Hull" }, Of(rig).Sections.Where(one => one.CanTick).Select(one => one.Name), "the place for the words is there before the tick");
            Assert.IsNull(Of(rig).Sections[1].More);
            var hull = Of(rig, "armor:hull").Sections[1];
            Assert.AreEqual((1f, "with the ticked work 1,350"), (hull.More, hull.MoreWords));
            Assert.IsNull(Of(rig, "armor:hull").Sections[2].More, "of another section");
            Job(rig, "armor:hull").RemoveKey("points");
            Assert.IsNull(Of(rig, "armor:hull").Sections[1].MoreWords);
        }

        // ---- The states -------------------------------------------------------------------------------------------------

        [Test]
        public void WhileWorkIsUnderWay_OnlyCancelIsOn_AndOneReasonIsEnough()
        {
            var sheet = Of(UnderWay());
            var order = sheet.UnderWay;
            Assert.AreEqual(("Order 1 · armor the bow and fit the drive with a part", "In a workshop, for 950 cr.", "About 5 min left (2.0 game hours)", "That hull is held for work in progress; +bay/cancel it first."), (order.Title, order.Line, order.Time, order.Why));
            StringAssert.DoesNotContain(order.Why, string.Join("\n", Lines(Rows(sheet))) + sheet.Stands);
            Assert.IsTrue(sheet.Order == null && sheet.All == null && sheet.WorkLabel == null && !sheet.WantsTheWay);
            var cancel = Act(sheet, TacSimBayTable.CancelId);
            Assert.AreEqual(("+bay/cancel #3", "cancels order 1. Its 950 cr go back to whoever paid them.", "Confirm cancel", TacSimKitKind.Destructive), (cancel.Command, cancel.Names, cancel.Asks, cancel.Kind));
            // Loose material is told without a sum.
            CollectionAssert.Contains(Lines(sheet.Parts), "450 kg of alloys and 220 kg of fittings The next armor work takes from it first.");
            var free = UnderWay();
            free["last_order"]["fee_minor"] = JsonNode.FromLong(0);
            Assert.AreEqual("cancels order 1.", Act(Of(free), TacSimBayTable.CancelId).Names);
            Assert.AreEqual("In a workshop, no fee.", Of(free).UnderWay.Line);
        }

        /// <summary>Who booked it may cancel it with no right and no place, and is told of nothing else. `withhold` of the server leaves the order and its flag.</summary>
        [Test]
        public void WhoBookedTheOrder_MayCancelIt_WithoutARightAndAPlace()
        {
            var row = UnderWay();
            foreach (string key in new[] { "right", "facility", "facility_blocked_text", "can_order", "order_blocked_text", "bale", "bale_return", "scrap", "can_berth" }) row[key] = JsonNode.Null;
            var sheet = Of(row);
            Assert.AreEqual("+bay/cancel #3", sheet.UnderWay?.Cancel?.Command);
            Assert.IsNull(sheet.UnderWay.Why);
            CollectionAssert.AreEqual(new[] { (TacSimBayTable.NoRight, false) }, sheet.Warnings);
            CollectionAssert.AreEqual(new[] { "bay:cancel" }, Acts(sheet).Select(act => act.Id));
        }

        /// <summary>The bar goes by the game clock and the times of the jobs, and never by the two hours of the order, which move with a field.</summary>
        [Test]
        public void TheBarOfTheWork_GoesByTheTimesOfItsJobs()
        {
            TacSimBayOrder At(JsonNode row, double passed = 0d) => TacSimBayTable.Of(row, new TacSimBayAsks { Passed = passed }).UnderWay;
            Assert.AreEqual(100f / 7_200f, At(UnderWay()).Share.Value, 0.0001f);
            Assert.AreEqual(0.5f, At(UnderWay(), 3_500d).Share.Value, 0.0001f);
            Assert.AreEqual((1f, "Finishing"), (At(UnderWay(), 9_000d).Share, At(UnderWay(), 9_000d).Time));
            var paused = UnderWay();
            paused["last_order"]["paused_remaining_ic_secs"] = JsonNode.FromLong(5_400);
            foreach (double passed in new[] { 0d, 5_000d }) Assert.AreEqual(0.25f, At(paused, passed).Share.Value, 0.0001f);
            void HasNone(string why, Action<JsonNode> change)
            {
                var row = UnderWay();
                change(row["last_order"]);
                Assert.IsNull(At(row).Share, why);
                Assert.IsNotNull(At(row).Cancel, why);
            }
            HasNone("a job without a time", order => order["jobs"][1].RemoveKey("duration_ic_secs"));
            HasNone("more time left than the jobs take", order => order["remaining_ic_secs"] = JsonNode.FromLong(7_300));
            HasNone("no time left told", order => order["remaining_ic_secs"] = JsonNode.Null);
            HasNone("no jobs told", order => order["jobs"] = JsonNode.Null);
            var silent = UnderWay();
            silent["last_order"]["jobs"] = JsonNode.Null;
            Assert.AreEqual(("Order 1", "What is done is not told to you. In a workshop, for 950 cr."), (At(silent).Title, At(silent).Line));
        }

        [Test]
        public void TheTimeLeft_CountsDown_AndAPausedOrderStandsStill()
        {
            string At(JsonNode row, double passed) => TacSimBayTable.Of(row, new TacSimBayAsks { Passed = passed }).UnderWay.Time;
            Assert.AreEqual("About 3 min left (1.1 game hours)", At(UnderWay(), 3_100d));
            Assert.AreEqual("Finishing", At(UnderWay(), 7_100d));
            var paused = UnderWay();
            paused["last_order"]["paused_remaining_ic_secs"] = JsonNode.FromLong(5_400);
            foreach (double passed in new[] { 0d, 5_000d }) Assert.AreEqual("Waits under a field with 4 min left (1.5 game hours)", At(paused, passed));
            var untold = UnderWay();
            untold["last_order"]["remaining_ic_secs"] = JsonNode.Null;
            Assert.AreEqual("How long it takes still is unknown", At(untold, 0d));
        }

        /// <summary>It stands at the end of the right column, also where no work can be told.</summary>
        [Test]
        public void TheLastOrder_ThatIsClosed_StandsAtTheEnd()
        {
            void Closes(JsonNode row)
            {
                row["last_order"] = UnderWay()["last_order"];
                (row["last_order"]["status"], row["last_order"]["note"]) = (JsonNode.FromString("canceled"), JsonNode.FromString("the one who booked it took it back"));
                Shut(row, "cancel", "That hull has no open order.");
            }
            foreach (var row in new[] { Rig(), ScreenPictures.WholeShip() })
            {
                Closes(row);
                var sheet = Of(row);
                Assert.IsNull(sheet.UnderWay);
                CollectionAssert.AreEqual(new[] { "== The last order", "Order 1 · armor the bow and fit the drive with a part. In a workshop, for 950 cr, canceled: the one who booked it took it back." }, Lines(sheet.Work).Skip(sheet.Work.Count - 2));
            }
            var away = UnderWay();
            Closes(away);
            away["last_order"]["status"] = JsonNode.FromString("done");
            CollectionAssert.AreEqual(new[] { "== The last order", "Order 1 · armor the bow and fit the drive with a part. In a workshop, for 950 cr, done." }, Lines(Of(away).Work));
        }

        [Test]
        public void AJobOnThePartOfTheOpenOrder_IsNotListedAgain()
        {
            var row = Rig();
            row["last_order"] = UnderWay()["last_order"];
            row["last_order"]["jobs"] = JsonNode.Parse(@"[{""job"":{""kind"":""armor"",""section"":""hull""}},{""job"":{""kind"":""unjam"",""component"":""cannon""}}]");
            Shut(row, "order", "That hull is held for work in progress; +bay/cancel it first.");
            string all = string.Join("\n", Lines(Of(row).Work));
            Assert.AreEqual(TacSimBayTable.OtherWork, Of(row).WorkLabel);
            foreach (string gone in new[] { "Armor the hull", "Unjam the cannon", "Rearm the cannon", "All the work" }) StringAssert.DoesNotContain(gone, all);
            StringAssert.Contains("Armor the turret | 1,116 cr", all);
            // One who is not told its jobs is not told either that these are others (`ORDER_TOLD` in `bay.rs`).
            var hidden = row.Clone();
            hidden["last_order"]["jobs"] = JsonNode.Null;
            Assert.AreEqual((TacSimBayTable.Work, true), (Of(hidden).WorkLabel, Lines(Of(hidden).Work).Exists(line => line.StartsWith("Armor the hull"))));
            StringAssert.Contains(TacSimBayTable.NotToldWhat, Of(hidden).UnderWay.Line);
            Assert.IsNull(Of(row).Order);
            Assert.IsFalse(Of(row).Work.Any(one => one.Tick != null || one.Open != null), "no box of it can be ticked");
            row["quote"]["jobs"] = JsonNode.NewArray();
            Assert.IsNull(Of(row).WorkLabel);
            CollectionAssert.IsEmpty(Of(row).Work);
        }

        [Test]
        public void ForAPlayerElsewhere_TheSentenceStandsOnceOverAllOfIt_AndEveryActIsOff()
        {
            var rig = Rig();
            Shut(rig, "order", Order);
            foreach (var job in rig["quote"]["jobs"].AsArray())
            {
                Shut(job, "order", Order);
                job["fits"] = JsonNode.Null;
            }
            Shut(rig["quote"]["total"], "order", Order);
            foreach (var part in rig["components"].AsArray()) Shut(part, "strip", InWorkshop);
            Shut(rig["scrap"], "scrap", InWorkshop);
            rig["scrap"]["credit_minor"] = JsonNode.Null;
            Shut(rig["stow_targets"][0], "stow", InWorkshop);
            Shut(rig["bale_return"], "return", InWorkshop);
            var sheet = Of(rig);
            Assert.AreEqual(Order, sheet.Held);
            var lines = Lines(Rows(sheet));
            Assert.AreEqual(0, lines.Count(line => line.Contains(Order)));
            Assert.AreEqual(((string)null, (string)null), (sheet.Order.Reason, sheet.All.Reason), "it stands over the table already");
            CollectionAssert.Contains(lines, "[-] | Armor the hull | 1,380 cr | 29 min (11.5 game hours)", "prices stay to be read");
            CollectionAssert.DoesNotContain(lines, "== Loose material", "nobody has said that there is any");
            CollectionAssert.Contains(lines, $"{InWorkshop}\nIt holds for the 5 parts under it.");
            Assert.AreEqual(1, lines.Count(line => line.Contains(InWorkshop)));
            Assert.AreEqual((InWorkshop, (string)null), (sheet.Scrap.Reason, sheet.Scrap.Price));
            CollectionAssert.IsEmpty(sheet.PlaceWhy, "said twice already");
            Assert.IsFalse(Acts(sheet).Any(act => act.IsOn));
            Assert.IsFalse(sheet.Work.Any(row => row.Open != null));
            Assert.IsTrue(sheet.WantsTheWay);
            // Loose material that the workshop would buy is no third place for the sentence.
            rig["bale"] = JsonNode.Parse(@"{""alloys_kg"":1450,""fittings_kg"":220}");
            CollectionAssert.Contains(Lines(Of(rig).Parts), "1,450 kg of alloys and 220 kg of fittings The next armor work takes from it first. | [Sell off]");
        }

        [Test]
        public void ASentenceOfTwoJobs_ThatDoNotFollowEachOther_StandsUnderEach()
        {
            var rig = Rig();
            Open(Job(rig, "armor:left_track"), "order");
            Open(Job(rig, "armor:turret"), "order");
            var lines = Lines(rig);
            Assert.AreEqual(2, lines.Count(line => line.EndsWith("| ! The work draws 1 of yard fittings, crated from the carrier's hold, which carries 0.")));
            Assert.IsFalse(lines.Any(line => line.Contains("It holds up")));
        }

        [Test]
        public void AwayFromPort_TheCrewDoesTheWork_WithoutAFee()
        {
            var rig = Rig();
            rig["berthed"] = rig["port"] = rig["port_name"] = JsonNode.Null;
            rig["facility"] = JsonNode.Parse(@"{""facility_id"":""#9"",""class"":""carrier bay"",""away"":true,""multiplier_permille"":1000,""workshop_name"":null,""room_entry"":null}");
            foreach (var job in rig["quote"]["jobs"].AsArray()) job["cost_minor"] = job["part_minor"] = JsonNode.Null;
            var sheet = Of(rig, "unjam:cannon");
            StringAssert.StartsWith("In a carrier bay away from port: the crew does the work, no fee, twice the time.", sheet.Stands);
            CollectionAssert.Contains(Lines(sheet.Work), "[x] | Unjam the cannon | no fee | 5 min (2.0 game hours)");
            StringAssert.Contains("[-] | Replace the machine gun | only in a workshop | 10 min", string.Join("\n", Lines(sheet.Work)));
            Assert.AreEqual(((string)null, "orders unjam the cannon without a fee, about 5 min (2.0 game hours). The rig is held until it is done."), (sheet.Order.Price, sheet.Order.Names));
        }

        [Test]
        public void AShipAwayFromPort_HasOnlyTheSentence_AndNoAct()
        {
            const string nowhere = "That hull is in no bay and no workshop.";
            var ship = ScreenPictures.WholeShip();
            ship["facility"] = ship["quote"] = JsonNode.Null;
            ship["facility_blocked_text"] = JsonNode.FromString(nowhere);
            Shut(ship, "order", nowhere);
            Shut(ship["scrap"], "scrap", nowhere);
            var sheet = Of(ship);
            Assert.AreEqual(((string)null, $"{nowhere} Your right: title (everything).", (string)null), (sheet.Held, sheet.Stands, sheet.WorkLabel));
            CollectionAssert.IsEmpty(Acts(sheet));
            CollectionAssert.IsEmpty(sheet.Work);
            CollectionAssert.AreEqual(new[] { "== Parts", "== Magazines" }, Lines(sheet.Parts).Where(line => line.StartsWith("==")));
            StringAssert.DoesNotContain(nowhere, string.Join("\n", Lines(sheet.Parts)));
            // While its order is open, the order stands all the same.
            Assert.IsNotNull(Act(Of(UnderWay()), TacSimBayTable.CancelId));
        }

        /// <summary>So a rig stands after each trip: the three sentences of its frame stand whole, and the way to a workshop is not known.</summary>
        [Test]
        public void ARigInTheBayOfItsCarrier_AtAPort_HasEachSentenceWhole()
        {
            const string berthFirst = "Parts come off and hulls are broken up in a workshop; berth her first.";
            var rig = ScreenPictures.AboardAtCeres();
            var opened = new List<string>();
            var sheet = TacSimBayTable.Of(rig, new TacSimBayAsks { Aboard = (_, _) => (5, 5), OpenGood = (good, _) => opened.Add(good) });
            StringAssert.StartsWith("In a carrier bay at Ceres Freeport, labor at 1.2 times the base rate.", sheet.Stands);
            Assert.AreEqual("Orders for that hull are taken in the carrier bay it stands in.", sheet.Held);
            CollectionAssert.AreEqual(new[] { "Berth" }, sheet.Place.Select(act => act.Label));
            CollectionAssert.AreEqual(new[] { "Hulls are berthed from a port's workshop." }, sheet.PlaceWhy);
            CollectionAssert.Contains(Lines(sheet.Parts), $"{berthFirst}\nIt holds for the 5 parts under it.");
            Assert.AreEqual(berthFirst, sheet.Scrap.Reason);
            StringAssert.Contains("Armor the hull | 1,380 cr", string.Join("\n", Lines(sheet.Work)));
            // Nobody has said off which carrier it came, so there is no figure, and the way to the Exchange all the same.
            CollectionAssert.Contains(Lines(sheet.Work), "== All the work takes from the hold");
            var fittings = sheet.Work.Find(row => row.Key == "bay:takes:hold:industrial_parts");
            Assert.IsNull(fittings.Cells[1]);
            fittings.Cells[0].Parts[1].Open();
            CollectionAssert.AreEqual(new[] { "industrial_parts" }, opened);
            Assert.IsNull(rig["facility"].Str("room_entry", null));
        }

        // ---- What the work takes ----------------------------------------------------------------------------------------

        private static string TakesOf(JsonNode rig, string good, Func<string, string, (long, long)?> aboard)
        {
            var row = TacSimBayTable.Of(rig, new TacSimBayAsks { Aboard = aboard }).Work.Find(one => one.Key == $"bay:takes:hold:{good}");
            return $"{row.Cells[1]?.Words}{(row.Cells[1]?.Ink == TacSimKitInk.Loss ? " !" : string.Empty)}";
        }

        /// <summary>`missing` is never said where the server can count enough: it counts what is sold too.</summary>
        [Test]
        public void WhatIsAboard_IsSaidOfTheHoldThatTheClientKnows()
        {
            string asked = null;
            string With(long all, long free) => TakesOf(Rig(), "ammo_he_105", (hull, _) =>
            {
                asked = hull;
                return (all, free);
            });
            Assert.AreEqual("23 aboard, missing !", With(23, 23));
            Assert.AreEqual("24 aboard", With(24, 24));
            Assert.AreEqual("24 aboard, not all of it free", With(24, 23));
            Assert.AreEqual("0 aboard, missing !", With(0, 0));
            Assert.AreEqual("#411", asked);
            Assert.AreEqual(string.Empty, TakesOf(Rig(), "ammo_he_105", (_, _) => null));
            // One that a yard built never came off a carrier.
            var built = Rig();
            built["berthed"]["carrier_id"] = JsonNode.Null;
            Assert.AreEqual(string.Empty, TakesOf(built, "ammo_he_105", (_, _) => (24, 24)));
            CollectionAssert.Contains(Lines(Of(built).Work), "== All the work takes from the hold");
        }

        [Test]
        public void WhatComesFromTheStores_HasNoFigure_AndNoWayToTheExchange()
        {
            var rig = Rig();
            rig["quote"]["draws"][1]["source"] = JsonNode.FromString("stores");
            var sheet = TacSimBayTable.Of(rig, new TacSimBayAsks { Aboard = (_, _) => (0, 0) });
            CollectionAssert.Contains(Lines(sheet.Work), "1 of yard fittings, crated | from the workshop's stores");
            Assert.IsNull(sheet.Work.Find(row => row.Key == "bay:takes:stores:industrial_parts").Cells[0].Parts[1].Open);
            rig = Rig();
            rig["quote"]["draws"] = JsonNode.Null;
            CollectionAssert.Contains(Lines(rig), "What all the work takes from the hold is unknown.");
        }

        [Test]
        public void AwayFromPort_NoGoodHasAWayToTheExchange()
        {
            var sheet = Of(ScreenPictures.RigAway());
            var takes = sheet.Work.Where(row => row.Set == TacSimBayTable.TakesSet).ToList();
            Assert.AreEqual(3, takes.Count);
            Assert.IsFalse(takes.Any(row => row.Cells[0].Parts.Any(part => part.Open != null)));
        }

        /// <summary>When the hold and the stores lack the rounds of a ship, the server leaves them out of its list (`build_quote_json`).</summary>
        [Test]
        public void RoundsThatTheListLacks_AreNamed_WithTheirWay()
        {
            var ship = ScreenPictures.WholeShip();
            JsonNode Load(string mount) => TacSimBayRows.Job($"magazine:{mount}", 1, $@"""job"":{{""kind"":""magazine"",""mount"":""{mount}"",""good"":""ammo_pd"",""rounds"":200}}");
            foreach (string mount in new[] { "pdc_dorsal", "pdc_ventral" }) ship["quote"]["jobs"].Add(Load(mount));
            ship["quote"]["total"] = JsonNode.Parse(@"{""fee_minor"":null,""duration_ic_secs"":3600,""can_order"":false,""order_blocked_text"":""There are no rounds.""}");
            var opened = new List<(string, string)>();
            var sheet = TacSimBayTable.Of(ship, new TacSimBayAsks { OpenGood = (good, label) => opened.Add((good, label)) });
            Assert.AreEqual(1, Lines(sheet.Work).Count(line => line == "Not in this list: point-defense rounds"), "once for both mounts");
            CollectionAssert.Contains(Lines(sheet.Work), "== All the work takes");
            sheet.Work.Find(row => row.Key == "bay:lacks:ammo_pd").Cells[0].Parts[1].Open();
            CollectionAssert.AreEqual(new[] { ("ammo_pd", "point-defense rounds") }, opened);
            ship["quote"]["draws"] = JsonNode.Parse(@"[{""good"":""ammo_pd"",""good_label"":""point-defense rounds"",""units"":4,""source"":""stores""}]");
            StringAssert.DoesNotContain("Not in this list", string.Join("\n", Lines(ship)));
            // The rounds of a rig come from the hold alone, and the server tells them always.
            var rig = Rig();
            rig["quote"]["draws"] = JsonNode.NewArray();
            StringAssert.DoesNotContain("Not in this list", string.Join("\n", Lines(rig)));
        }

        [Test]
        public void AWholeShip_SaysThatNothingNeedsDoing_AndNothingMore()
        {
            var sheet = Of(ScreenPictures.WholeShip());
            Assert.IsTrue(sheet.IsWhole);
            CollectionAssert.IsEmpty(sheet.Work);
            CollectionAssert.AreEqual(new[] { "Upper point-defense guns 2,000 of 2,000 rounds loaded with point-defense rounds", "Lower point-defense guns 2,000 of 2,000 rounds loaded with point-defense rounds", "Decoys 4 of 4 canisters" },
                Lines(sheet.Parts).SkipWhile(line => line != "== Magazines").Skip(1).Take(3));
            StringAssert.StartsWith("Docked at Ceres Freeport, worked on in the Dockmaster's Office", sheet.Stands);
            Assert.IsTrue(sheet.Order == null && sheet.All == null && sheet.OneAtATime == null);
            // The server refuses both for a ship.
            CollectionAssert.IsEmpty(sheet.Place);
            CollectionAssert.IsEmpty(sheet.PlaceWhy);
        }

        /// <summary>That nobody takes an order from here is no news for a ship that needs none. What holds the whole ship is.</summary>
        [Test]
        public void AWholeShip_SaysOnlyWhatHoldsAllOfIt()
        {
            var ship = ScreenPictures.WholeShipElsewhere();
            var sheet = Of(ship);
            Assert.AreEqual(((string)null, true, true, InWorkshop), (sheet.Held, sheet.IsWhole, sheet.WantsTheWay, sheet.Scrap.Reason));
            ship["settling"] = JsonNode.FromBool(true);
            Assert.AreEqual(Order, Of(ship).Held);
            ship = ScreenPictures.WholeShipElsewhere();
            ship["scrapped_ic"] = JsonNode.FromLong(5);
            Assert.AreEqual((Order, false), (Of(ship).Held, Of(ship).IsWhole));
        }

        [Test]
        public void NothingToOrder_AndNoRight_LeaveTheRightColumnEmpty()
        {
            var rig = Rig();
            rig["right"] = JsonNode.Null;
            var sheet = Of(rig, "unjam:cannon");
            Assert.IsTrue(sheet.WorkLabel == null && sheet.Order == null && sheet.All == null && !sheet.WantsTheWay);
            CollectionAssert.IsEmpty(sheet.Work);
            CollectionAssert.AreEqual(new[] { (TacSimBayTable.NoRight, false) }, sheet.Warnings);
        }

        [Test]
        public void TheReasonsOfThePlace_StandOnce_AndNotWhatIsSaidAlready()
        {
            const string full = "Her bay will not take her: every slot is taken.";
            var rig = ScreenPictures.RigWithCarriers(2);
            CollectionAssert.AreEqual(new[] { full }, Of(rig).PlaceWhy);
            CollectionAssert.AreEqual(new[] { "+bay/stow #588=#411" }, Of(rig).Place.Where(act => act.IsOn).Select(act => act.Command));
            Shut(rig["stow_targets"][0], "stow", full);
            CollectionAssert.AreEqual(new[] { full }, Of(rig).PlaceWhy, "once for both");
            Shut(rig, "order", full);
            CollectionAssert.IsEmpty(Of(rig).PlaceWhy);
            // In the list of three each row has its own, and the button that opens it is on.
            CollectionAssert.IsEmpty(Of(ScreenPictures.RigWithCarriers(3)).PlaceWhy);
        }

        [Test]
        public void TheWarnings_StandOverTheTable()
        {
            var row = Rig();
            row["right"] = JsonNode.Parse(@"{""kind"":""salvor"",""text"":""salvage custody (repair at your own risk)""}");
            CollectionAssert.AreEqual(new[] { (TacSimBayTable.AtRisk, true) }, Of(row).Warnings);
            row["right"] = JsonNode.Null;
            CollectionAssert.AreEqual(new[] { (TacSimBayTable.NoRight, false) }, Of(row).Warnings);
            row = Rig();
            row["held_for"] = JsonNode.Parse(@"{""id"":""#2"",""kind"":""object"",""name"":""Alice""}");
            row["settling"] = row["record_unreadable"] = JsonNode.FromBool(true);
            CollectionAssert.AreEqual(new[] { "The rig is held for Alice.", "The stores of the bay are still settling the last work.", "The record of the bay cannot be read." }, Of(row).Warnings.Select(one => one.Words));
            // A listed hull: the sentence of the server alone.
            const string listed = "That hull is up for sale; nothing comes off or goes on until she is sold or the sale is withdrawn or lapses.";
            row = Rig();
            row["under_sale"] = JsonNode.FromBool(true);
            Shut(row, "order", listed);
            Assert.AreEqual((listed, 0), (Of(row).Held, Of(row).Warnings.Count));
        }

        [Test]
        public void LooseMaterial_ThatPaysNothing_SaysSoBeforeThePress()
        {
            var row = Rig();
            row["bale"] = JsonNode.Parse(@"{""alloys_kg"":1450,""fittings_kg"":220}");
            Open(row["bale_return"], "return");
            row["bale_return"]["credit_minor"] = JsonNode.FromLong(61_000);
            var sell = Act(Of(row), TacSimBayTable.ReturnId);
            Assert.AreEqual(("+bay/return #588", "sells 1,450 kg of alloys and 220 kg of fittings for 610 cr.", "610 cr", true), (sell.Command, sell.Names, sell.Price, sell.IsIncome));
            row["bale_return"]["credit_minor"] = JsonNode.FromLong(0);
            sell = Act(Of(row), TacSimBayTable.ReturnId);
            Assert.AreEqual(("sells the loose material. The workshop pays by the whole tonne. It takes this material and pays nothing.", "0 cr", false), (sell.Names, sell.Price, sell.IsIncome));
        }

        /// <summary>A field that is not there is no act, no zero and no empty list.</summary>
        [Test]
        public void WhatTheServerLeftOut_IsUnknown()
        {
            var row = JsonNode.Parse(@"{""hull_id"":""#9"",""hull_name"":""Dunnage"",""class"":""rig""}");
            var sheet = Of(row);
            Assert.AreEqual(("Dunnage", "rig · condition unknown"), (sheet.Title, sheet.Tells));
            Assert.AreEqual("Where the work would be done is unknown. What right you hold is unknown.", sheet.Stands);
            Assert.AreEqual("How its sections are is unknown.", sheet.NoSections);
            Assert.AreEqual(TacSimBayTable.Work, sheet.WorkLabel);
            CollectionAssert.AreEqual(new[] { "What the work costs is unknown.", "What was ordered last is unknown." }, Lines(sheet.Work));
            CollectionAssert.AreEqual(new[] { "== Parts", "Its parts are unknown.", "== Magazines", "Its magazines are unknown." }, Lines(sheet.Parts));
            CollectionAssert.AreEqual(new[] { "The server did not say whether you can.", "Which carriers can take it is unknown." }, sheet.PlaceWhy);
            Assert.IsFalse(Act(sheet, TacSimBayTable.BerthId).IsOn);
            Assert.IsNull(sheet.Order);
            row = Rig();
            row["sections"][0].RemoveKey("points");
            Assert.AreEqual(((string)null, (float?)null), (Of(row).Sections[0].Figure, Of(row).Sections[0].Share));
        }

        /// <summary>Each of these ids is in the content of the server, and none is shown as it is.</summary>
        [TestCase("left_track", "left track")]
        [TestCase("pdc_dorsal", "upper point-defense guns")]
        [TestCase("power_plant", "power plant")]
        [TestCase("primary_weapon", "main mount")]
        [TestCase("turret.cannon", "turret cannon")]
        [TestCase("some_new_part", "some new part")]
        [TestCase(null, "unknown")]
        public void APart_HasAPlainName(string id, string name) => Assert.AreEqual(name, TacSimPartLabels.Of(id));

        [Test]
        public void EveryKindOfWork_HasItsWords()
        {
            string Does(string job, string text = "") => TacSimBayTable.DoesOf(JsonNode.Parse($@"{{""job"":{job},""text"":""{text}""}}"));
            Assert.AreEqual("rebuild the left track", Does(@"{""kind"":""rebuild"",""section"":""left_track""}"));
            Assert.AreEqual("mend the visual sight", Does(@"{""kind"":""mend"",""component"":""visual_sensor""}"));
            Assert.AreEqual("mend the point defense", Does(@"{""kind"":""crit"",""crit"":""PdcOffline""}"));
            Assert.AreEqual("recharge the laser, 40 rounds", Does(@"{""kind"":""rearm"",""component"":""laser"",""rounds"":40,""good"":null}"));
            Assert.AreEqual("rearm the decoys, 3 canisters", Does(@"{""kind"":""magazine"",""mount"":""decoys"",""rounds"":3,""good"":""decoy_canister""}"));
            Assert.AreEqual("polish left track", Does(@"{""kind"":""polish"",""section"":null}", "polish left_track"));
        }

        /// <summary>The words of the client call no hull a person, and pick nothing.</summary>
        [Test]
        public void NoWordOfTheClient_CallsAHullAPerson()
        {
            string source = string.Concat(new[] { "TacSimBayTable.cs", "TacSimBayView.cs", "TacSimBayHull.cs", "TacSimBayWork.cs", "TacSimBayOrderCard.cs", "TacSimCoreTable.cs", "TacSimCoreView.cs", "TacSimPartLabels.cs", "TacSimOperationsDesk.cs", "TacSimOperationsDesk.Table.cs", "TacSimOperationsView.cs", "TacSimOperationCard.cs", "TacSimOperationPicks.cs" }.Select(file => RecordedPortServer.TextInRepository($"unity/Assets/_TacSim/Scripts/Runtime/UI/{file}")));
            var words = System.Text.RegularExpressions.Regex.Matches(source, "\"[^\"\\n]*\"").Cast<System.Text.RegularExpressions.Match>().Select(one => one.Value).ToList();
            Assert.Greater(words.Count, 200);
            CollectionAssert.IsEmpty(words.Where(one => System.Text.RegularExpressions.Regex.IsMatch(one, @"\b(she|her|hers|he|his|best|cheapest|IC)\b")));
        }

        // ---- On the screen ----------------------------------------------------------------------------------------------

        private static void With(Action<ScreenStage, TacSimBayView> check, params JsonNode[] rows) => WithStage(stage => ScreenPicturesSet(stage, rows), check);

        private static void ScreenPicturesSet(ScreenStage stage, JsonNode[] rows)
        {
            var list = JsonNode.NewArray();
            foreach (var row in rows) list.Add(row);
            stage.Server.Frames["port.industry"]["bay"] = RecordedPortServer.Object(("rows", list), ("total", JsonNode.FromLong(rows.Length)), ("truncated", JsonNode.FromBool(false)));
        }

        private static void WithStage(Action<ScreenStage> before, Action<ScreenStage, TacSimBayView> check)
        {
            using var stage = new ScreenStage(new ScreenPicture { Id = "bay-table", Before = before });
            stage.Hud.BindWsClient(stage.Server.Client);
            stage.Pass(ScreenStage.SettleMs);
            ((RectTransform)stage.Hud.Terminal.Root.transform.parent).sizeDelta = new Vector2(1600f, 900f);
            stage.Hud.Terminal.LayOut(new Vector2(1600f, 900f));
            stage.Hud.OpenWorks(TacSimWorksSection.ShipBay);
            stage.Pass(ScreenStage.SettleMs);
            stage.Server.Commands.Clear();
            ScreenStage.AMoment();
            check(stage, (TacSimBayView)stage.Hud.Works.Host.PageOf("ShipBay"));
        }

        private static void Press(ScreenStage stage, string act)
        {
            ScreenStage.AMoment();
            stage.PressAct(act);
        }

        /// <summary>What went out. A line is on its way for a moment, so this waits for it.</summary>
        private static List<string> Sent(ScreenStage stage)
        {
            stage.Pass(1d);
            return stage.Server.Commands.Where(line => line.StartsWith("+bay")).ToList();
        }

        [Test]
        public void ATickAndTwoPresses_SendOneOrder_AndTheBayIsReadAgain() => With((stage, view) =>
        {
            ScreenPictures.TickRow(stage, "unjam:cannon");
            StringAssert.Contains("Order 1 job", view.Words);
            Press(stage, TacSimBayTable.OrderId);
            StringAssert.Contains("Press again to send: orders unjam the cannon for 240 cr, about 5 min (2.0 game hours). The rig is held until it is done.", view.Words);
            CollectionAssert.IsEmpty(Sent(stage));
            stage.Server.Asked.Clear();
            Press(stage, TacSimBayTable.OrderId);
            // Both orders and the box say that it is on its way, and no other job can be ticked meanwhile.
            Assert.IsTrue(view.Sheet.Order.IsOut && view.Sheet.All.IsOut);
            Assert.AreEqual(TacSimTick.Sent, view.Sheet.Work.Find(row => row.Key == "bay:job:unjam:cannon").Tick);
            stage.Pass(ScreenStage.SettleMs);
            CollectionAssert.AreEqual(new[] { "+bay/order #588=unjam:cannon" }, Sent(stage));
            CollectionAssert.Contains(stage.Server.Asked, @"port.industry {""sections"":[""bay""]}");
            Assert.IsFalse(view.Sheet.Order.IsOut);
        }, Rig());

        [Test]
        public void AnotherTick_IsAnotherOrder_AndTheFirstPressIsGone()
        {
            var rig = Rig();
            Open(Job(rig, "rearm:cannon"), "order");
            With((stage, view) =>
            {
                ScreenPictures.TickRow(stage, "unjam:cannon");
                Press(stage, TacSimBayTable.OrderId);
                ScreenPictures.TickRow(stage, "rearm:cannon");
                StringAssert.DoesNotContain("Press again", view.Words);
                Press(stage, TacSimBayTable.OrderId);
                CollectionAssert.IsEmpty(Sent(stage));
                Press(stage, TacSimBayTable.OrderId);
                stage.Pass(ScreenStage.SettleMs);
                CollectionAssert.AreEqual(new[] { "+bay/order #588=unjam:cannon,rearm:cannon" }, Sent(stage));
                // A press on a ticked row takes the tick away again.
                ScreenPictures.TickRow(stage, "rearm:cannon");
                CollectionAssert.AreEqual(new[] { "unjam:cannon" }, view.Ticks);
            }, rig);
        }

        /// <summary>The server words of a refusal stand in the foot, and the ticks stay.</summary>
        [Test]
        public void ARefusedOrder_SaysWhyInTheFoot_AndKeepsItsTicks() => With((stage, view) =>
        {
            ScreenPictures.TickRow(stage, "unjam:cannon");
            Press(stage, TacSimBayTable.OrderId);
            Press(stage, TacSimBayTable.OrderId);
            stage.Hud.Works.Hear(TacSimLogLine.OfServer("error", "The hold cannot give that up now.", "The hold cannot give that up now."));
            stage.Hud.Works.Draw();
            StringAssert.Contains("The hold cannot give that up now.", view.Work.Foot.Words);
            stage.Pass(ScreenStage.SettleMs);
            CollectionAssert.AreEqual(new[] { "unjam:cannon" }, view.Ticks);
            ScreenPictures.TickRow(stage, "unjam:cannon");
            StringAssert.DoesNotContain("The hold cannot give that up now.", view.Work.Foot.Words, "it was said of that job");
        }, Rig());

        [Test]
        public void ARefusedOrder_IsNotSaidOfAnotherHull()
        {
            const string why = "Your account cannot cover that work.";
            With((stage, view) =>
            {
                ScreenPictures.TickRow(stage, "unjam:cannon");
                Press(stage, TacSimBayTable.OrderId);
                Press(stage, TacSimBayTable.OrderId);
                stage.Hud.Works.Hear(TacSimLogLine.OfServer("error", why, why));
                StringAssert.Contains(why, view.Work.Foot.Words);
                stage.Pass(ScreenStage.SettleMs);
                StringAssert.Contains(why, view.Work.Foot.Words);
                ScreenStage.AMoment();
                stage.PressNamed("BayHull0_#200");
                stage.Pass(ScreenStage.SettleMs);
                StringAssert.DoesNotContain(why, view.Words);
                ScreenStage.AMoment();
                stage.PressNamed("BayHull0_#588");
                stage.Pass(ScreenStage.SettleMs);
                StringAssert.DoesNotContain(why, view.Words);
            }, Rig(), ScreenPictures.WholeShip());
        }

        [Test]
        public void AnotherHull_IsAskedForByItsNumber_AndStartsWithoutTicks()
        {
            var ship = ScreenPictures.WholeShip();
            var thin = ship.Clone();
            foreach (string key in new[] { "sections", "components", "magazines", "quote", "scrap", "bale_return" }) thin[key] = JsonNode.Null;
            WithStage(stage =>
            {
                ScreenPicturesSet(stage, new[] { ship });
                stage.Server.Frames["port.industry hull_id"] = stage.Server.Frames["port.industry"].Clone();
                ScreenPicturesSet(stage, new[] { Rig(), thin });
            }, (stage, view) =>
            {
                StringAssert.Contains("OWP-ES-01 · rig", view.Words);
                ScreenPictures.TickRow(stage, "unjam:cannon");
                Press(stage, TacSimBayTable.ScrapId);
                stage.Server.Asked.Clear();
                ScreenStage.AMoment();
                stage.PressNamed("BayHull0_#200");
                CollectionAssert.IsEmpty(view.Ticks);
                StringAssert.Contains("Loading...", view.Words);
                // The row of the list fills the head and nothing else.
                StringAssert.Contains("Dray · FPC-D-0401", view.Words);
                Assert.IsFalse(view.Left.Root.gameObject.activeSelf);
                stage.Pass(ScreenStage.SettleMs);
                CollectionAssert.AreEqual(new[] { @"port.industry {""hull_id"":""#200"",""sections"":[""bay""]}" }, stage.Server.Asked);
                StringAssert.Contains("Dray · FPC-D-0401 · operational, needs no repair", view.Words);
                StringAssert.Contains("Nothing needs doing.", view.Words);
                // The first press on the rig does not scrap the ship.
                CollectionAssert.IsEmpty(Sent(stage));
                StringAssert.DoesNotContain("Press again", view.Words);
                // Nor does it wait for the player on the way back.
                ScreenStage.AMoment();
                stage.PressNamed("BayHull0_#588");
                StringAssert.Contains("Nothing brings it back.", view.Words);
                StringAssert.DoesNotContain("Press again", view.Words);
            });
        }

        [Test]
        public void NoHull_IsOneSentence_AndALostAnswerIsNot() => WithStage(stage => ScreenPicturesSet(stage, Array.Empty<JsonNode>()), (stage, view) =>
        {
            Assert.AreEqual(TacSimBayView.NoHull, view.Words);
            stage.Server.Refusal = "You ask too fast.";
            view.Ask();
            stage.Pass(ScreenStage.SettleMs);
            StringAssert.Contains("This may be out of date. You ask too fast.", view.Words);
            stage.Server.Refusal = null;
            stage.Server.Frames["port.industry"]["bay"].RemoveKey("rows");
            view.Ask();
            stage.Pass(ScreenStage.SettleMs);
            StringAssert.Contains(TacSimFeedWords.UnknownList, view.Words);
            StringAssert.DoesNotContain(TacSimBayView.NoHull, view.Words);
        });

        [Test]
        public void TheWayToTheWorkshop_GoesByTheEntryOfItsRoom() => With((stage, view) =>
        {
            var walk = view.Work.WalkOf("walk:room.c14_dockmaster");
            Assert.AreEqual("Walk to the Dockmaster's Office", walk?.Says);
            stage.StandIn("neighborhood.ceres_freeport", "room.c14_dockmaster");
            stage.Pass(ScreenStage.SettleMs);
            stage.Hud.Works.Draw();
            Assert.IsNull(view.Work.WalkOf("walk:room.c14_dockmaster"));
            // At another port nobody can walk there.
            stage.StandIn("neighborhood.stickney_yards", "room.p02_pressure");
            stage.Pass(ScreenStage.SettleMs);
            stage.Hud.Works.Draw();
            Assert.IsNull(view.Work.WalkOf("walk:room.c14_dockmaster"));
        }, Rig());

        [Test]
        public void WhileAnotherSectionStands_TheBayIsNotAsked() => With((stage, view) =>
        {
            stage.Hud.OpenWorks(TacSimWorksSection.Refining);
            stage.Pass(ScreenStage.SettleMs);
            stage.Server.Asked.Clear();
            stage.Server.Change("port.industry/bay");
            stage.Pass(ScreenStage.SettleMs);
            CollectionAssert.IsEmpty(stage.Server.Asked.Where(ask => ask.Contains(@"""bay""")));
            stage.Hud.OpenWorks(TacSimWorksSection.ShipBay);
            stage.Pass(ScreenStage.SettleMs);
            Assert.AreEqual(1, stage.Server.Asked.Count(ask => ask.Contains(@"""bay""")));
        }, Rig());

        private static RectTransform PageOf(ScreenStage stage) => (RectTransform)stage.Hud.Works.Host.Into.Find(TacSimBayView.PageName);

        private static Rect On(ScreenStage stage, Transform part) => TacSimOnPage.On(PageOf(stage), part);
        private static Rect On(ScreenStage stage, string name) => TacSimOnPage.On(PageOf(stage), name);

        /// <summary>The page with the band of the quest, as the player has it most of the time.</summary>
        private static void PutBand(ScreenStage stage, float band)
        {
            var host = stage.Hud.Works.Host;
            host.PutBand(new DeskStandIn.Band(host.BandInto) { High = _ => band });
            stage.Hud.Works.Draw();
        }

        /// <summary>The two columns beside each other, each with a head and a foot that stand, and the two feet on the lower edge.</summary>
        [TestCase(0f)]
        [TestCase(44f)]
        public void TheTwoColumns_StandBesideEachOther(float band) => With((stage, view) =>
        {
            PutBand(stage, band);
            var size = stage.Hud.Works.Host.Size;
            Rect left = On(stage, TacSimBayHull.ListName), right = On(stage, TacSimBayWork.ListName);
            Assert.AreEqual((0f, 330f, 356f, size.x - 356f), (left.x, left.width, right.x, right.width));
            Assert.GreaterOrEqual(left.height, 200f);
            Assert.GreaterOrEqual(right.height, 200f);
            Rect order = On(stage, view.Work.Foot.ButtonOf(TacSimBayTable.OrderId).Root), all = On(stage, view.Work.Foot.ButtonOf(TacSimBayTable.AllId).Root), scrap = On(stage, view.Left.Foot.ButtonOf(TacSimBayTable.ScrapId).Root);
            Assert.LessOrEqual(right.yMax, order.y);
            Assert.AreEqual(order.y, all.y);
            Assert.LessOrEqual(all.xMax, size.x);
            Assert.LessOrEqual(left.yMax, scrap.y);
            // Under the buttons is the place for the reasons.
            Assert.LessOrEqual(order.yMax + TacSimKitFoot.UnderButtons + TacSimKitFoot.ReasonPlace, size.y);
            Assert.LessOrEqual(scrap.yMax + TacSimKitFoot.UnderButtons + TacSimKitFoot.ReasonPlace, size.y);
            StringAssert.Contains("Hull 200 of 1,350", view.Left.Meters);
        }, Rig());

        /// <summary>The sentence of the second press stands over the button, and the button stays under the mouse.</summary>
        [Test]
        public void ThePressOnAFoot_MovesNoButton() => With((stage, view) =>
        {
            PutBand(stage, 44f);
            float Scrap() => On(stage, view.Left.Foot.ButtonOf(TacSimBayTable.ScrapId).Root).y;
            float Order() => On(stage, view.Work.Foot.ButtonOf(TacSimBayTable.OrderId).Root).y;
            var (scrap, high) = (Scrap(), On(stage, TacSimBayHull.ListName).height);
            Press(stage, TacSimBayTable.ScrapId);
            StringAssert.Contains("Press again to send: breaks the hull up for good, for 33,010 cr.", view.Words);
            Assert.AreEqual(scrap, Scrap());
            Assert.Less(On(stage, TacSimBayHull.ListName).height, high);
            ScreenPictures.TickRow(stage, "unjam:cannon");
            float order = Order();
            Press(stage, TacSimBayTable.OrderId);
            StringAssert.Contains("Press again to send: orders unjam the cannon", view.Words);
            Assert.AreEqual(order, Order());
        }, Rig());

        /// <summary>The sentence of the second press can be read whole, also of the last part, and the other list stays where it is.</summary>
        [Test]
        public void TheLastPart_ComesUpWithItsSentence_OnceForEachFirstPress() => With((stage, view) =>
        {
            PutBand(stage, 44f);
            view.Left.List.Show("bay:part:visual_sensor");
            float was = view.Left.List.Down, other = view.Work.List.Down;
            Press(stage, "bay:strip:visual_sensor");
            StringAssert.Contains("Press again to send: takes the visual sight off into the hold.", view.Left.List.Shown);
            Assert.GreaterOrEqual(view.Left.List.Down, was);
            Assert.LessOrEqual(view.Left.List.Deed.Value.Needs, On(stage, TacSimBayHull.ListName).height);
            Assert.AreEqual(other, view.Work.List.Down);
            // The player scrolls away, and the next draw leaves it there.
            view.Left.List.ToTop();
            stage.Hud.Works.Draw();
            Assert.AreEqual(0f, view.Left.List.Down);
        }, Rig());

        [Test]
        public void TheFit_AtTheEndOfTheJobs_ComesUpWithItsSentence() => With((stage, view) =>
        {
            PutBand(stage, 44f);
            const string fit = "bay:fit:machine_gun lot#000000000000264a";
            view.Work.List.Show(fit);
            Press(stage, fit);
            StringAssert.Contains("Press again to send: fits the machine gun from the hold (damaged) for 480 cr", view.Work.List.Shown);
            Assert.LessOrEqual(view.Work.List.Deed.Value.Needs, On(stage, TacSimBayWork.ListName).height);
            Press(stage, fit);
            CollectionAssert.AreEqual(new[] { "+bay/fit #588=machine_gun lot#000000000000264a" }, Sent(stage));
        }, Rig());

        /// <summary>The words under a bar have their place before the tick, so nothing moves, and the next tick is taken at once.</summary>
        [Test]
        public void ATickOfArmor_MovesNothing_AndTheNextOneIsNotHeld() => With((stage, view) =>
        {
            float Part() => view.Left.List.ContentHeight;
            float[] Jobs() => view.Work.List.Table.Standing.Select(row => row.Top).ToArray();
            var (part, jobs) = (Part(), Jobs());
            void Tick(string selector) => view.Work.List.Table.OpenOf(TacSimBayTable.JobKey + selector).onClick.Invoke();
            ScreenStage.AMoment();
            Tick("armor:hull");
            StringAssert.Contains("Hull 200 of 1,350 with the ticked work 1,350", view.Left.Meters);
            Tick("armor:left_track");
            CollectionAssert.AreEqual(new[] { "armor:hull", "armor:left_track" }, view.Ticks);
            Assert.AreEqual(part, Part());
            CollectionAssert.AreEqual(jobs, Jobs());
            Assert.AreEqual(5, MetersOf(stage).Count);
        }, ScreenPictures.RigWithArmor());

        /// <summary>The bars from top to bottom. None lies over the next one.</summary>
        private static List<Rect> MetersOf(ScreenStage stage)
        {
            var meters = PageOf(stage).GetComponentsInChildren<Transform>().Where(one => one.name == TacSimKitMeter.Name).Select(one => On(stage, one)).OrderBy(one => one.y).ToList();
            for (int i = 1; i < meters.Count; i++) Assert.LessOrEqual(meters[i - 1].yMax, meters[i].y);
            return meters;
        }

        /// <summary>A rig can have nine sections, and a Dray magazines with long names. All of it stands within the left column, a row each.</summary>
        [Test]
        public void TheLongestNames_AndNineSections_StandInTheLeftColumn()
        {
            var ship = ScreenPictures.WholeShip();
            string[] ids = { "hull", "turret", "left_track", "right_track", "engine", "left_shoulder", "right_shoulder", "forward_bulkhead", "hold" };
            ship["sections"] = JsonNode.Parse($"[{string.Join(",", ids.Select(id => $@"{{""section"":""{id}"",""condition"":""breached"",""points"":1200,""points_max"":12000}}"))}]");
            string[] mounts = { "pdc_dorsal", "pdc_ventral", "pdc_port", "pdc_stbd" };
            ship["magazines"] = JsonNode.Parse($"[{string.Join(",", mounts.Select(mount => $@"{{""mount"":""{mount}"",""good"":""ammo_pd"",""good_label"":""point-defense rounds"",""rounds"":2000,""rounds_max"":2000}}"))}]");
            With((stage, view) =>
            {
                Assert.AreEqual(9, view.Left.Meters.Split('\n').Length);
                foreach (string id in ids) StringAssert.Contains($"{TacSimPartLabels.Name(id)} 1,200 of 12,000 breached", view.Left.Meters);
                var meters = MetersOf(stage);
                Assert.IsTrue(meters.All(one => one.xMax <= TacSimBayHull.Width));
                foreach (string name in new[] { "Lower point-defense guns", "Starboard point-defense guns" }) StringAssert.Contains(name, view.Left.List.Shown);
                Assert.GreaterOrEqual(view.Left.List.Table.PlaceOf("bay:parts").Value.Top, 0f);
                Assert.Greater(view.Left.List.ContentHeight, 9 * 43f + view.Left.List.Table.Standing.Count * 30f);
            }, ship);
        }

        [Test]
        public void TheWarnings_StandOverBothColumns()
        {
            var rig = Rig();
            rig["right"] = JsonNode.Parse(@"{""kind"":""salvor"",""text"":""salvage custody (repair at your own risk)""}");
            With((stage, view) =>
            {
                Assert.AreEqual(1, Count(view.Words, TacSimBayTable.AtRisk));
                var line = On(stage, PageOf(stage).GetComponentsInChildren<Text>().First(text => text.text == TacSimBayTable.AtRisk).transform.parent);
                Assert.AreEqual((0f, stage.Hud.Works.Host.Size.x), (line.x, line.width));
                Assert.Less(line.yMax, On(stage, TacSimBayHull.ListName).y);
            }, rig);
        }

        // ---- The order under way ----------------------------------------------------------------------------------------

        /// <summary>Of a hull in no bay, and for one who has no right to it, the order that they booked has its card, and `Cancel` goes out.</summary>
        [TestCase(true)]
        [TestCase(false)]
        public void TheOrderUnderWay_CanBeCanceled_FromItsCard(bool hasRight)
        {
            var row = UnderWay();
            if (!hasRight) row["right"] = JsonNode.Null;
            With((stage, view) =>
            {
                StringAssert.StartsWith("Work under way\nOrder 1", view.Work.Card.Words);
                StringAssert.Contains("In a workshop, for 950 cr.", view.Work.Card.Words);
                Assert.AreEqual(1, Count(view.Words, "That hull is held for work in progress; +bay/cancel it first."));
                var cancel = view.Work.Card.ButtonOf(TacSimBayTable.CancelId);
                float at = On(stage, cancel.Root).y;
                Press(stage, TacSimBayTable.CancelId);
                StringAssert.Contains("Press again to send: cancels order 1. Its 950 cr go back to whoever paid them.", view.Work.Card.Words);
                Assert.AreEqual(at, On(stage, cancel.Root).y, "the button stays under the mouse");
                CollectionAssert.IsEmpty(Sent(stage));
                Press(stage, TacSimBayTable.CancelId);
                CollectionAssert.AreEqual(new[] { "+bay/cancel #3" }, Sent(stage));
            }, row);
        }

        /// <summary>The time and the bar are drawn each second while an order is open, and only then.</summary>
        [Test]
        public void OnlyWhileAnOrderIsOpen_ThePageIsDrawnEachSecond()
        {
            int Draws(JsonNode row)
            {
                int drawn = 0;
                With((stage, view) =>
                {
                    int before = view.Left.List.Drawings;
                    for (int i = 0; i < 3; i++)
                    {
                        WorksOrdersStage.Wait(1.1f);
                        view.Follow();
                    }
                    drawn = view.Left.List.Drawings - before;
                }, row);
                return drawn;
            }
            Assert.AreEqual(3, Draws(ScreenPictures.ShipUnderWork()));
            Assert.AreEqual(0, Draws(Rig()));
        }

        [Test]
        public void BesideTheCard_TheOtherWorkHasNoBoxes_AndNoFoot() => With((stage, view) =>
        {
            StringAssert.Contains(TacSimBayTable.OtherWork.ToUpperInvariant(), view.Words);
            StringAssert.Contains("Rearm the upper point-defense guns, 400 rounds", view.Work.List.Shown);
            StringAssert.DoesNotContain("Armor the hull |", string.Join("\n", view.Work.List.Table.Shown));
            Assert.IsNull(view.Work.Foot.ButtonOf(TacSimBayTable.OrderId));
            Assert.IsNull(view.Work.Foot.ButtonOf(TacSimBayTable.AllId));
            Assert.LessOrEqual(On(stage, TacSimBayOrderCard.Name).yMax, On(stage, TacSimBayWork.ListName).y);
            Assert.AreEqual(1, Count(view.Words, "That hull is held for work in progress; +bay/cancel it first."));
        }, ScreenPictures.ShipUnderWork());

        /// <summary>The time left runs from when the answer came, also while another hull stands there. Nobody asks for it again on the way back.</summary>
        [Test]
        public void TheTimeLeft_GoesOn_WhileAnotherHullStandsThere() => WithStage(stage =>
        {
            ScreenPicturesSet(stage, new[] { Rig() });
            stage.Server.Frames["port.industry hull_id"] = stage.Server.Frames["port.industry"].Clone();
            ScreenPicturesSet(stage, new[] { ScreenPictures.ShipUnderWork(), Rig() });
        }, (stage, view) =>
        {
            float Share() => view.Sheet.UnderWay.Share.Value;
            void Pick(string hull)
            {
                ScreenStage.AMoment();
                stage.PressNamed("BayHull0_" + hull);
                stage.Pass(ScreenStage.SettleMs);
            }
            float first = Share();
            WorksOrdersStage.Wait(100f);
            stage.Hud.Works.Draw();
            float share = Share();
            Assert.Greater(share, first);
            stage.Server.Asked.Clear();
            Pick("#588");
            Assert.IsNull(view.Sheet.UnderWay);
            Pick("#200");
            Assert.GreaterOrEqual(Share(), share);
            Assert.IsFalse(stage.Server.Asked.Exists(ask => !ask.Contains("hull_id") && ask.Contains("\"bay\"")), "the answer is the one of before");
            // A newer answer about the first hull that comes while the other one stands there runs from then on.
            Pick("#588");
            stage.Server.Change("port.industry/bay");
            stage.Pass(ScreenStage.SettleMs);
            WorksOrdersStage.Wait(100f);
            Pick("#200");
            Assert.Greater(Share(), first + 0.1f);
        });

        /// <summary>The server puts the ship that the player acts from first. The same work has the same name on each hull, and nobody ticked it for that one.</summary>
        [Test]
        public void WhenAnotherHullComesFirst_TheTicksAndTheFirstPressAreGone()
        {
            var other = Rig();
            (other["hull_id"], other["hull_name"]) = (JsonNode.FromString("#777"), JsonNode.FromString("OTHER-RIG"));
            With((stage, view) =>
            {
                ScreenPictures.TickRow(stage, "unjam:cannon");
                Press(stage, TacSimBayTable.OrderId);
                StringAssert.Contains("Press again", view.Words);
                // The same hull first again: what the player did stays.
                stage.Server.Change("port.industry/bay");
                stage.Pass(ScreenStage.SettleMs);
                CollectionAssert.AreEqual(new[] { "unjam:cannon" }, view.Ticks);
                ScreenPicturesSet(stage, new[] { other, Rig() });
                stage.Server.Change("port.industry/bay");
                stage.Pass(ScreenStage.SettleMs);
                Assert.AreEqual("OTHER-RIG", view.Sheet.Title);
                CollectionAssert.IsEmpty(view.Ticks);
                StringAssert.DoesNotContain("Press again", view.Words);
                Assert.AreEqual(TacSimKitState.Off, view.Work.Foot.ButtonOf(TacSimBayTable.OrderId).State);
                CollectionAssert.IsEmpty(Sent(stage));
            }, Rig(), other);
        }

        /// <summary>The server sends a total whenever there is work, so both orders stand in the foot, off, and the reason stands over the work alone.</summary>
        [Test]
        public void AShipForSale_HasBothOrdersInItsFoot_Off_WithOneReason() => With((stage, view) =>
        {
            foreach (string id in new[] { TacSimBayTable.OrderId, TacSimBayTable.AllId }) Assert.AreEqual(TacSimKitState.Off, view.Work.Foot.ButtonOf(id).State, id);
            Assert.AreEqual("426 cr", view.Sheet.All.Price);
            StringAssert.Contains("All the work | 426 cr", string.Join("\n", Lines(view.Sheet.Work)));
            CollectionAssert.Contains(Lines(view.Sheet.Work), "== All the work takes from the hold of the Salt Moth");
            Assert.AreEqual(1, Count(view.Words, "That hull is up for sale;"), view.Words);
        }, ScreenPictures.ShipForSale());

        // ---- Before, without and after an answer ------------------------------------------------------------------------

        private static void WithAnswer(Action<RecordedPortServer> before, double ms, Action<ScreenStage, TacSimBayView> check)
        {
            using var stage = new ScreenStage(new ScreenPicture { Id = "bay-answer", Before = it => ScreenPicturesSet(it, new[] { Rig() }) });
            stage.Hud.BindWsClient(stage.Server.Client);
            stage.Pass(ScreenStage.SettleMs);
            before(stage.Server);
            stage.Hud.OpenWorks(TacSimWorksSection.ShipBay);
            stage.Pass(ms);
            check(stage, (TacSimBayView)stage.Hud.Works.Host.PageOf("ShipBay"));
        }

        /// <summary>One list over the whole page, with one way to ask again, and nothing beside it.</summary>
        [TestCase("loading", "Loading...", 0)]
        [TestCase("no answer", "No answer from the game.", 1)]
        [TestCase("refused", "You ask too fast.", 1)]
        public void WithoutData_OneListStandsOverTheWholePage(string state, string words, int again) => WithAnswer(server =>
        {
            if (state == "refused") server.Refusal = "You ask too fast.";
            else server.Silent = true;
        }, state == "no answer" ? 12_000 : ScreenStage.SettleMs, (stage, view) =>
        {
            Assert.AreEqual(1, Count(view.Words, words), view.Words);
            Assert.AreEqual(again, Count(view.Words, TacSimKitList.TryAgain));
            Assert.IsFalse(view.Left.Root.gameObject.activeSelf);
            Assert.AreEqual(stage.Hud.Works.Host.Size.x, On(stage, TacSimBayWork.ListName).width);
            foreach (string gone in new[] { TacSimBayHull.Sections, "Give the", "Order", "Work" }) StringAssert.DoesNotContain(gone.ToUpperInvariant(), view.Words.ToUpperInvariant());
        });

        [Test]
        public void AllTheWork_GoesOutOnTheSecondPress_WithItsPriceInTheSentence()
        {
            var rig = Rig();
            (rig["quote"]["total"]["can_order"], rig["quote"]["total"]["order_blocked_text"]) = (JsonNode.FromBool(true), JsonNode.Null);
            With((stage, view) =>
            {
                Press(stage, TacSimBayTable.AllId);
                CollectionAssert.IsEmpty(Sent(stage));
                StringAssert.Contains("Press again to send: orders all the work for 6,011.20 cr", view.Words);
                Press(stage, TacSimBayTable.AllId);
                CollectionAssert.AreEqual(new[] { "+bay/order #588=all" }, Sent(stage));
            }, rig);
        }

        /// <summary>A rig of its own in the bay of its carrier, to a player in the workshop: one press berths it, since it costs nothing.</summary>
        [Test]
        public void ARigAboard_IsBerthedByOnePress()
        {
            var rig = ScreenPictures.AboardAtCeres();
            Open(rig, "berth");
            With((stage, view) =>
            {
                Press(stage, TacSimBayTable.BerthId);
                CollectionAssert.AreEqual(new[] { $"+bay/berth {rig.Str("hull_id")}" }, Sent(stage));
            }, rig);
        }

        /// <summary>An answer that may be out of date is said once over the page, and nobody spends on its figures. To read and to tick goes on.</summary>
        [Test]
        public void AnOldAnswer_IsSaidOnce_AndNoActGoesOut() => With((stage, view) =>
        {
            stage.Server.Refusal = "You ask too fast.";
            view.Ask();
            stage.Pass(ScreenStage.SettleMs);
            Assert.AreEqual(1, Count(view.Words, "This may be out of date. You ask too fast."));
            Assert.AreEqual(1, Count(view.Words, TacSimKitList.TryAgain));
            ScreenPictures.TickRow(stage, "unjam:cannon");
            Assert.AreEqual(0, Acts(view.Sheet).Count(act => act.IsOn));
            Assert.AreEqual(TacSimKitState.Off, view.Work.Foot.ButtonOf(TacSimBayTable.OrderId).State);
            stage.Server.Refusal = null;
            view.Ask();
            stage.Pass(ScreenStage.SettleMs);
            StringAssert.DoesNotContain("out of date", view.Words);
            Assert.AreEqual(TacSimKitState.Rest, view.Work.Foot.ButtonOf(TacSimBayTable.OrderId).State);
        }, Rig());

        /// <summary>While a newer answer is only on its way nothing is wrong, and no button blinks.</summary>
        [Test]
        public void WhileANewerAnswerIsOnItsWay_TheActsStayOn() => With((stage, view) =>
        {
            stage.Server.Change("port.industry/bay");
            Assert.IsTrue(stage.Hud.Works.Feeds.View(TacSimBayDesk.Feed, TacSimBayDesk.Section).Old, "else this proves nothing");
            stage.Hud.Works.Draw();
            Assert.Greater(Acts(view.Sheet).Count(act => act.IsOn), 2);
        }, Rig());

        [Test]
        public void ALostConnection_IsSaidOnce_AlsoBesideACard()
        {
            foreach (var row in new[] { Rig(), ScreenPictures.ShipUnderWork(), ScreenPictures.WholeShip(), UnderWay() })
                With((stage, view) =>
                {
                    stage.SetConnection(MushWsConnectionState.Reconnecting, 5.0);
                    stage.Pass(100d);
                    stage.Hud.Works.Draw();
                    string why = stage.Hud.WhyNothingGoes;
                    Assert.IsNotNull(why);
                    Assert.AreEqual(1, Count(view.Words, why), view.Words);
                }, row);
        }

        // ---- Into a bay, and out of it ----------------------------------------------------------------------------------

        [Test]
        public void TwoCarriers_HaveAButtonEach_AndThreeAList()
        {
            With((stage, view) =>
            {
                StringAssert.Contains("Stow in Salt Moth\nStow in Drift Barge 31", string.Join("\n", view.Words.Split('\n').Where(line => line.StartsWith("Stow")).OrderByDescending(line => line)));
                Assert.AreEqual(1, Count(view.Words, "Her bay will not take her: every slot is taken."));
                Press(stage, "bay:stow:#411");
                CollectionAssert.AreEqual(new[] { "+bay/stow #588=#411" }, Sent(stage));
            }, ScreenPictures.RigWithCarriers(2));
            With((stage, view) =>
            {
                StringAssert.DoesNotContain("Salt Moth\nStow", view.Words);
                Press(stage, TacSimBayView.StowInId);
                CollectionAssert.AreEqual(new[] { "STOW THE RIG IN", "Salt Moth", "Drift Barge 31 | Her bay will not take her: every slot is taken.", "Ashlar Wake" }, view.Menu.Shown.Split('\n'));
                CollectionAssert.IsEmpty(Sent(stage));
                stage.PressNamed("BayStow_bay:stow:#533");
                CollectionAssert.AreEqual(new[] { "+bay/stow #588=#533" }, Sent(stage));
                Assert.IsFalse(view.Menu.IsOpen);
            }, ScreenPictures.RigWithCarriers(3));
        }

        [Test]
        public void TheListOfCarriers_ClosesBeforeTheWindow_AndWithTheSection() => With((stage, view) =>
        {
            Press(stage, TacSimBayView.StowInId);
            Assert.IsTrue(stage.Hud.Works.Leaves());
            Assert.IsFalse(view.Menu.IsOpen);
            Assert.IsFalse(stage.Hud.Works.Leaves());
            Press(stage, TacSimBayView.StowInId);
            stage.Hud.OpenWorks(TacSimWorksSection.Refining);
            Assert.IsFalse(view.Menu.IsOpen);
            stage.Hud.OpenWorks(TacSimWorksSection.ShipBay);
            stage.Pass(ScreenStage.SettleMs);
            Press(stage, TacSimBayView.StowInId);
            stage.Hud.CloseTradeTerminal();
            stage.Pass(ScreenStage.SettleMs);
            stage.Hud.OpenWorks(TacSimWorksSection.ShipBay);
            stage.Pass(ScreenStage.SettleMs);
            Assert.IsFalse(view.Menu.IsOpen, "it does not stand there by itself");
        }, ScreenPictures.RigWithCarriers(3));

        /// <summary>A refusal of `Stow` stands under its button, whole.</summary>
        [Test]
        public void ARefusedStow_SaysWhyUnderThePills() => With((stage, view) =>
        {
            Press(stage, "bay:stow:#411");
            stage.Hud.Works.Hear(TacSimLogLine.OfServer("error", "Her carrier is not docked at this port.", "Her carrier is not docked at this port."));
            Assert.AreEqual(1, Count(view.Words, "Her carrier is not docked at this port."));
        }, Rig());

        // ---- The ways ---------------------------------------------------------------------------------------------------

        /// <summary>Over jobs and over a whole ship of one's own, and nowhere without a right, beside an open order, or for a hull whose workshop is no room of this port.</summary>
        [Test]
        public void TheWayToTheWorkshop_StandsOnlyWhereItHelps()
        {
            const string way = "Walk to the Dockmaster's Office";
            int Ways(JsonNode row, Action<JsonNode> change = null)
            {
                int ways = 0;
                change?.Invoke(row);
                With((stage, view) => ways = Count(view.Words, way), row);
                return ways;
            }
            Assert.AreEqual(1, Ways(Rig()));
            Assert.AreEqual(1, Ways(ScreenPictures.WholeShipElsewhere()));
            Assert.AreEqual(0, Ways(Rig(), row => row["right"] = JsonNode.Null));
            Assert.AreEqual(0, Ways(ScreenPictures.ShipUnderWork()));
            Assert.AreEqual(0, Ways(Rig(), row => row["facility"]["room_entry"] = JsonNode.FromString("room.p11_refit")));
            Assert.AreEqual(0, Ways(ScreenPictures.AboardAtCeres()));
        }

        /// <summary>The way stands at the right end of the column, in the line of its label.</summary>
        [Test]
        public void TheWay_StandsBesideTheLabel_OrUnderIt() => With((stage, view) =>
        {
            var way = On(stage, view.Work.WalkOf("walk:room.c14_dockmaster").Root);
            Assert.LessOrEqual(way.xMax, stage.Hud.Works.Host.Size.x);
            Assert.LessOrEqual(way.yMax, On(stage, TacSimBayWork.ListName).y);
        }, Rig());

        /// <summary>The search has the name that the board has, not the code, so that its listing is found. Nothing is sent.</summary>
        [Test]
        public void AGoodThatTheWorkTakes_OpensTheExchange_WithItsName() => With((stage, view) =>
        {
            const string row = "bay:takes:hold:ammo_he_105";
            view.Work.List.Show(row);
            ScreenStage.AMoment();
            view.Work.List.Table.LinkOf(row, "105 mm HE rounds").onClick.Invoke();
            Assert.AreEqual(TradeTerminalTab.Exchange, stage.Hud.ActiveTradeTab);
            Assert.AreEqual("105 mm HE rounds", stage.Hud.Exchange.Search);
            stage.Pass(ScreenStage.SettleMs);
            StringAssert.Contains("105 mm HE rounds", stage.Hud.Exchange.Words);
            CollectionAssert.IsEmpty(stage.Server.Commands.Where(line => line.StartsWith("+") || line.StartsWith("@")));
        }, Rig());

        // ---- What is aboard ---------------------------------------------------------------------------------------------

        private static string Aboard(Action<ScreenStage> before)
        {
            string says = null;
            WithStage(stage =>
            {
                ScreenPicturesSet(stage, new[] { Rig() });
                before(stage);
            }, (stage, view) => says = view.Sheet.Work.Find(row => row.Key == "bay:takes:hold:structural_alloys").Cells[1]?.Words);
            return says;
        }

        /// <summary>Only the hold of the ship that the client knows has a figure, and only while somebody has told what is in it.</summary>
        [Test]
        public void TheFigure_ComesFromTheHoldOfTheKnownCarrier()
        {
            JsonNode Alloys(int count, int goingOut = 0, int? loose = null) => FullHoldFeed.Held("structural_alloys", count, 45_000, goingOut: goingOut, loose: loose);
            Assert.AreEqual("12 aboard", Aboard(stage => ScreenPictures.OffTheCarrier(stage, Alloys(12))));
            Assert.AreEqual("2 aboard, not all of it free", Aboard(stage => ScreenPictures.OffTheCarrier(stage, Alloys(2, goingOut: 1))));
            Assert.AreEqual("2 aboard, not all of it free", Aboard(stage => ScreenPictures.OffTheCarrier(stage, Alloys(2, loose: 1))));
            Assert.AreEqual("1 aboard, missing", Aboard(stage => ScreenPictures.OffTheCarrier(stage, Alloys(1))));
            Assert.AreEqual("0 aboard, missing", Aboard(stage => ScreenPictures.OffTheCarrier(stage, FullHoldFeed.Held("metals", 3, 20_000))));
            Assert.IsNull(Aboard(_ => { }), "another carrier than the ship of the client");
            Assert.IsNull(Aboard(stage =>
            {
                ScreenPictures.OffTheCarrier(stage, Alloys(12));
                stage.Server.Frames["port.trade"]["ship"]["stowage"] = JsonNode.Null;
            }), "nobody has told what is in there, which is not 0");
            Assert.IsNull(Aboard(stage =>
            {
                ScreenPictures.OffTheCarrier(stage, Alloys(12));
                var ship = stage.Server.Frames["port.trade"]["ship"];
                (ship["docked"], ship["port"], ship["port_name"]) = (JsonNode.FromBool(false), JsonNode.Null, JsonNode.Null);
            }), "the ship is not docked here");
        }

        /// <summary>When the last try to read the hold failed, its figures are those of before: `missing` would have the player buy twice. The way to the Exchange stays.</summary>
        [Test]
        public void WhileTheHoldCannotBeRead_NothingIsSaidToBeMissing() => WithStage(stage =>
        {
            ScreenPicturesSet(stage, new[] { Rig() });
            ScreenPictures.OffTheCarrier(stage, FullHoldFeed.Held("metals", 3, 20_000));
        }, (stage, view) =>
        {
            void Read(string refusal)
            {
                stage.Server.Refusal = refusal;
                stage.Server.Change("port.trade/ship");
                stage.Pass(ScreenStage.SettleMs);
                stage.Hud.Works.Draw();
            }
            TacSimKitCell[] Cells() => view.Sheet.Work.Find(row => row.Key == "bay:takes:hold:structural_alloys").Cells;
            Assert.AreEqual("0 aboard, missing", Cells()[1].Words);
            Read("You ask too fast.");
            Assert.IsNotNull(stage.Hud.Trade.ShipView.Trouble, "else this proves nothing");
            Assert.IsNull(Cells()[1]);
            StringAssert.DoesNotContain("missing", view.Words);
            Assert.IsNotNull(Cells()[0].Parts[1].Open);
            Read(null);
            Assert.AreEqual("0 aboard, missing", Cells()[1].Words);
        });

        [Test]
        public void TheFoot_IsAsHighWithATickAsWithout() => With((stage, view) =>
        {
            float Top() => view.Work.Foot.ButtonOf(TacSimBayTable.OrderId).Root.anchoredPosition.y;
            float before = Top();
            ScreenPictures.TickRow(stage, "unjam:cannon");
            Assert.AreEqual(before, Top());
        }, Rig());

        [Test]
        public void AnotherCharacter_FindsNoTickAndNoHullOfTheLast() => With((stage, view) =>
        {
            ScreenPictures.TickRow(stage, "unjam:cannon");
            stage.Hud.Works.Reset();
            CollectionAssert.IsEmpty(view.Ticks);
            Assert.IsNull(view.Sheet);
        }, Rig());
    }
}
