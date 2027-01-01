using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using UnityEngine;
using UnityEngine.UI;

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
            foreach (var cell in (row.Cells ?? Array.Empty<TacSimKitCell>()).Where(cell => cell != null)) words.Add(string.Join(" ", new[] { cell.Words, cell.Unit, cell.Second }.Where(one => !string.IsNullOrEmpty(one))));
            foreach (var act in row.Acts ?? Array.Empty<TacSimAct>()) words.Add($"[{act.Label}{(act.Price == null ? string.Empty : $" {act.Price}")}{(act.IsOn ? string.Empty : " off")}{(act.Reason == null ? string.Empty : $": {act.Reason}")}]");
            if (row.Under != null) words.Add($"! {row.Under}");
            return string.Join(" | ", words);
        }

        internal static List<string> Lines(IEnumerable<TacSimKitTableRow> rows) => rows.Select(Line).ToList();
        private static List<string> Lines(JsonNode row, params string[] ticks) => Lines(Of(row, ticks).Rows);
        private static TacSimAct Act(TacSimBaySheet sheet, string id) => sheet.Rows.SelectMany(row => row.Acts ?? Array.Empty<TacSimAct>()).FirstOrDefault(act => act.Id == id);

        // ---- The recorded rig -------------------------------------------------------------------------------------------

        [Test]
        public void TheRecordedRig_HasAllOfItsWork_InTheOrderOfTheServer()
        {
            const string fittings = "The work draws 1 of yard fittings, crated from the carrier's hold, which carries 0.";
            var sheet = Of(Rig());
            Assert.AreEqual(("OWP-ES-01, rig: unarmed, needs repair", "Berthed at Ceres Freeport, worked on in the Dockmaster's Office, labor at 1.2 times the base rate. Your right: title (everything).", (string)null),
                (sheet.Condition, sheet.Stands, sheet.Held));
            CollectionAssert.AreEqual(new[]
            {
                "== Work, in the order of the workshop",
                $"{fittings}\nIt holds up the 4 jobs under it.",
                "[-] | Armor the hull | 1,380 cr | 29 min (11.5 game hours)", "[-] | Armor the left track | 144 cr | 3 min (1.2 game hours)", "[-] | Armor the right track | 144 cr | 3 min (1.2 game hours)", "[-] | Armor the turret | 1,116 cr | 23 min (9.3 game hours)",
                "[ ] | Unjam the cannon | 240 cr | 5 min (2.0 game hours)",
                "[-] | Replace the machine gun | 480 cr + part 2,500 cr | 10 min (4.0 game hours) | ! The workshop has no coaxial machine gun in its stores; +market/list the yard, or bring one in the hold.",
                "Machine gun from the hold, intact | 10 min (4.0 game hours) | [Fit 480 cr]", "Machine gun from the hold, damaged | 10 min (4.0 game hours) | [Fit 480 cr]",
                "[-] | Rearm the cannon, 24 rounds | 7.20 cr | 1 min (30 game minutes) | ! The work draws 24 of 105 mm HE rounds from the carrier's hold, which carries 0.",
                "All the work | 6,011.20 cr | 1 h 14 min (1.2 game days)",
                "It takes 24 of 105 mm HE rounds from the hold. It takes 1 of yard fittings, crated from the hold. It takes 2 of structural alloy stock from the hold. It leaves 9 kg of alloys and 336 kg of fittings of loose material.",
            }, Lines(sheet.Rows).Take(13));
            CollectionAssert.AreEqual(new[] { "Engine 120 of 120", "Hull 200 of 1,350", "Left track 100 of 220", "Right track 100 of 220", "Turret 150 of 1,080" }, sheet.Sections.Select(one => $"{one.Name} {one.Figure}"));
            Assert.AreEqual(200f / 1350f, sheet.Sections[1].Share);
        }

        [Test]
        public void TheRestOfTheRig_HasItsParts_AndScrapStandsLast()
        {
            var lines = Lines(Rig());
            CollectionAssert.AreEqual(new[]
            {
                "== Parts",
                "Power plant | Intact On the hull. A new one costs 22,000 cr. | [Take off]", "Cannon | Jammed, 0 of 24 rounds On the turret. A new one costs 28,000 cr. | [Take off]",
                "Core | Intact On the turret. | [Take off off: That part is not one the bay stocks; it does not come off.]",
                "Machine gun | Destroyed, 600 of 600 rounds On the turret. A new one costs 2,500 cr. | [Take off off: The machine_gun is destroyed: there is nothing left to take off.]",
                "Visual sight | Intact On the turret. A new one costs 9,000 cr. | [Take off]",
                "== Loose material", "Her bale holds nothing to return.",
                "== Berth", "Into the bay of the Salt Moth. | [Stow in Salt Moth]",
                "== Scrap", "The workshop breaks the rig up and pays for it. Nothing brings it back. | [Scrap 33,010 cr]",
            }, lines.Skip(13));
            // It is berthed, and the line over the table says where.
            Assert.IsNull(Act(Of(Rig()), TacSimBayTable.BerthId));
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
            StringAssert.DoesNotContain("lot#", string.Join("\n", Lines(sheet.Rows)));
        }

        // ---- The two orders ---------------------------------------------------------------------------------------------

        [Test]
        public void NothingIsTickedByItself_AndTheButtonSaysWhatIsMissing()
        {
            var sheet = Of(Rig());
            Assert.AreEqual(("Order", (string)null, TacSimBayTable.TickFirst), (sheet.Order.Label, sheet.Order.Command, sheet.Order.Reason));
            Assert.IsFalse(sheet.Rows.Any(row => row.Tick == TacSimTick.On));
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
            Assert.IsFalse(Of(rig).CanTickArmor, "none of it can be ordered");
            Open(Job(rig, "armor:hull"), "order");
            Assert.IsTrue(Of(rig).CanTickArmor);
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
            Assert.AreEqual("That hull is held for work in progress; +bay/cancel it first.", sheet.Held);
            CollectionAssert.AreEqual(new[] { "== Work under way", "Order 1 950 cr | Armor the bow and fit the drive with a part In a workshop, about 5 min left (2.0 game hours) | [Cancel]" }, Lines(sheet.Rows).Take(2));
            StringAssert.DoesNotContain(sheet.Held, string.Join("\n", Lines(sheet.Rows)));
            Assert.IsTrue(sheet.Order == null && sheet.All == null);
            var cancel = Act(sheet, TacSimBayTable.CancelId);
            Assert.AreEqual(("+bay/cancel #3", "cancels order 1. Its 950 cr go back to whoever paid them.", "Confirm cancel", TacSimKitKind.Destructive), (cancel.Command, cancel.Names, cancel.Asks, cancel.Kind));
            // Loose material is told without a sum.
            StringAssert.Contains("450 kg of alloys and 220 kg of fittings The next armor work takes from it first.", string.Join("\n", Lines(sheet.Rows)));
            var free = UnderWay();
            free["last_order"]["fee_minor"] = JsonNode.FromLong(0);
            Assert.AreEqual("cancels order 1.", Act(Of(free), TacSimBayTable.CancelId).Names);
        }

        [Test]
        public void TheTimeLeft_CountsDown_AndAPausedOrderStandsStill()
        {
            string At(JsonNode row, double passed) => Lines(TacSimBayTable.Of(row, new TacSimBayAsks { Passed = passed }).Rows)[1];
            StringAssert.Contains("about 3 min left (1.1 game hours)", At(UnderWay(), 3_100d));
            StringAssert.Contains("In a workshop, finishing", At(UnderWay(), 7_100d));
            var paused = UnderWay();
            paused["last_order"]["paused_remaining_ic_secs"] = JsonNode.FromLong(5_400);
            foreach (double passed in new[] { 0d, 5_000d }) StringAssert.Contains("waits under a field with 4 min left (1.5 game hours)", At(paused, passed));
            var untold = UnderWay();
            untold["last_order"]["remaining_ic_secs"] = JsonNode.Null;
            StringAssert.Contains("how long it takes still is unknown", At(untold, 0d));
        }

        [Test]
        public void AJobOnThePartOfTheOpenOrder_IsNotListedAgain()
        {
            var row = Rig();
            row["last_order"] = UnderWay()["last_order"];
            row["last_order"]["jobs"] = JsonNode.Parse(@"[{""job"":{""kind"":""armor"",""section"":""hull""}},{""job"":{""kind"":""unjam"",""component"":""cannon""}}]");
            Shut(row, "order", "That hull is held for work in progress; +bay/cancel it first.");
            var lines = Lines(row);
            CollectionAssert.Contains(lines, "== Other work");
            string all = string.Join("\n", lines);
            foreach (string gone in new[] { "[-] | Armor the hull", "[-] | Unjam the cannon", "[-] | Rearm the cannon", "All the work" }) StringAssert.DoesNotContain(gone, all);
            StringAssert.Contains("Armor the turret", all);
            Assert.IsNull(Of(row).Order);
            row["quote"]["jobs"] = JsonNode.NewArray();
            CollectionAssert.DoesNotContain(Lines(row), "== Other work");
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
            var lines = Lines(sheet.Rows);
            Assert.AreEqual(0, lines.Count(line => line.Contains(Order)));
            Assert.AreEqual(((string)null, (string)null), (sheet.Order.Reason, sheet.All.Reason), "it stands over the table already");
            CollectionAssert.Contains(lines, "[-] | Armor the hull | 1,380 cr | 29 min (11.5 game hours)", "prices stay to be read");
            CollectionAssert.DoesNotContain(lines, "== Loose material", "nobody has said that there is any");
            CollectionAssert.Contains(lines, $"{InWorkshop}\nIt holds for the 5 parts under it.");
            CollectionAssert.Contains(lines, $"The workshop breaks the rig up and pays for it. Nothing brings it back. | [Scrap off: {InWorkshop}]");
            Assert.IsFalse(sheet.Rows.SelectMany(row => row.Acts ?? Array.Empty<TacSimAct>()).Concat(new[] { sheet.Order, sheet.All }).Any(act => act.IsOn));
            Assert.IsFalse(sheet.Rows.Any(row => row.Open != null));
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
            CollectionAssert.Contains(Lines(sheet.Rows), "[x] | Unjam the cannon | no fee | 5 min (2.0 game hours)");
            StringAssert.Contains("[-] | Replace the machine gun | only in a workshop | 10 min", string.Join("\n", Lines(sheet.Rows)));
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
            Assert.AreEqual((nowhere, "Your right: title (everything)."), (sheet.Held, sheet.Stands));
            Assert.IsNull(sheet.Order);
            Assert.IsFalse(sheet.Rows.Any(row => row.Acts != null));
            CollectionAssert.AreEqual(new[] { "== Parts", "== Magazines" }, Lines(sheet.Rows).Where(line => line.StartsWith("==")));
            // While its order is open, the order stands all the same.
            Assert.IsNotNull(Act(Of(UnderWay()), TacSimBayTable.CancelId));
        }

        [Test]
        public void AWholeShip_SaysThatNothingNeedsDoing_AndNothingMore()
        {
            var sheet = Of(ScreenPictures.WholeShip());
            CollectionAssert.AreEqual(new[] { "== Work, in the order of the workshop", "Nothing needs doing." }, Lines(sheet.Rows).Take(2));
            CollectionAssert.AreEqual(new[] { "Upper point-defense guns | 2,000 of 2,000 rounds Loaded with point-defense rounds.", "Lower point-defense guns | 2,000 of 2,000 rounds Loaded with point-defense rounds.", "Decoys | 4 of 4 canisters" },
                Lines(sheet.Rows).SkipWhile(line => line != "== Magazines").Skip(1).Take(3));
            StringAssert.StartsWith("Docked at Ceres Freeport, worked on in the Dockmaster's Office", sheet.Stands);
            Assert.IsTrue(sheet.Order == null && sheet.All == null && sheet.OneAtATime == null);
            // The server refuses both for a ship.
            CollectionAssert.DoesNotContain(Lines(sheet.Rows), "== Berth");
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
            Assert.AreEqual("Dunnage, rig: condition unknown", sheet.Condition);
            Assert.AreEqual("Where the work would be done is unknown. What right you hold is unknown.", sheet.Stands);
            Assert.AreEqual("How its sections are is unknown.", sheet.NoSections);
            CollectionAssert.AreEqual(new[] { "== Work, in the order of the workshop", "What the work costs is unknown.", "== Parts", "Its parts are unknown.", "== Magazines", "Its magazines are unknown.", "What was ordered last is unknown.", "== Berth",
                "A workshop takes the rig out of the bay of its carrier. | [Berth off: The server did not say whether you can.]", "Which carriers can take it is unknown." }, Lines(sheet.Rows));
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
            string source = string.Concat(new[] { "TacSimBayTable.cs", "TacSimBayView.cs", "TacSimCoreTable.cs", "TacSimCoreView.cs", "TacSimPartLabels.cs" }.Select(file => RecordedPortServer.TextInRepository($"unity/Assets/_TacSim/Scripts/Runtime/UI/{file}")));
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
            Assert.AreEqual(TacSimTick.Sent, view.Sheet.Rows.Find(row => row.Key == "bay:job:unjam:cannon").Tick);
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
            StringAssert.Contains("The hold cannot give that up now.", view.Foot.Words);
            stage.Pass(ScreenStage.SettleMs);
            CollectionAssert.AreEqual(new[] { "unjam:cannon" }, view.Ticks);
            ScreenPictures.TickRow(stage, "unjam:cannon");
            StringAssert.DoesNotContain("The hold cannot give that up now.", view.Foot.Words, "it was said of that job");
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
                StringAssert.Contains(why, view.Foot.Words);
                stage.Pass(ScreenStage.SettleMs);
                StringAssert.Contains(why, view.Foot.Words);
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
                StringAssert.Contains("Loading...", view.List.Shown);
                stage.Pass(ScreenStage.SettleMs);
                CollectionAssert.AreEqual(new[] { @"port.industry {""hull_id"":""#200"",""sections"":[""bay""]}" }, stage.Server.Asked);
                StringAssert.Contains("Salt Moth, Dray, FPC-D-0401: operational, needs no repair", view.Words);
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
            var walk = view.Foot.ButtonOf("walk:room.c14_dockmaster");
            Assert.AreEqual("Walk to the Dockmaster's Office", walk?.Says);
            stage.StandIn("neighborhood.ceres_freeport", "room.c14_dockmaster");
            stage.Pass(ScreenStage.SettleMs);
            stage.Hud.Works.Draw();
            Assert.IsNull(view.Foot.ButtonOf("walk:room.c14_dockmaster"));
            // At another port nobody can walk there.
            stage.StandIn("neighborhood.stickney_yards", "room.p02_pressure");
            stage.Pass(ScreenStage.SettleMs);
            stage.Hud.Works.Draw();
            Assert.IsNull(view.Foot.ButtonOf("walk:room.c14_dockmaster"));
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

        /// <summary>The pills, the bars, the table and the foot stand under each other within the page, also while the band of the quest takes its place.</summary>
        [TestCase(0f)]
        [TestCase(44f)]
        public void ThePartsStandUnderEachOther(float band) => With((stage, view) =>
        {
            var host = stage.Hud.Works.Host;
            host.PutBand(new DeskStandIn.Band(host.BandInto) { High = _ => band });
            stage.Hud.Works.Draw();
            var page = host.Into.Find(TacSimBayView.PageName);
            float Low(string name) => -((RectTransform)page.Find(name)).offsetMin.y;
            float High(string name) => -((RectTransform)page.Find(name)).offsetMax.y;
            Assert.Less(Low("Meter"), High("BayList"));
            Assert.GreaterOrEqual(Low("BayList") - High("BayList"), 200f);
            var order = view.Foot.ButtonOf(TacSimBayTable.OrderId);
            float top = -order.Root.anchoredPosition.y;
            Assert.LessOrEqual(Low("BayList"), top);
            // Under the buttons is the place for the reasons.
            Assert.LessOrEqual(top + order.Height + TacSimKitFoot.ReasonPlace, host.Size.y);
            StringAssert.Contains("Hull 200 of 1,350", view.Meters);
        }, Rig());

        /// <summary>The sentence of the second press can be read whole, also of the last row.</summary>
        [Test]
        public void TheLastRow_ComesUpWithItsSentence_OnceForEachFirstPress() => With((stage, view) =>
        {
            view.List.Show(TacSimBayTable.ScrapId);
            float was = view.List.Down;
            Press(stage, TacSimBayTable.ScrapId);
            StringAssert.Contains("Press again to send: breaks the hull up for good, for 33,010 cr.", view.List.Shown);
            Assert.Greater(view.List.Down, was);
            var list = (RectTransform)stage.Hud.Works.Host.Into.Find(TacSimBayView.PageName).Find("BayList");
            Assert.LessOrEqual(view.List.Deed.Value.Needs, list.sizeDelta.y);
            // The player scrolls away, and the next draw leaves it there.
            view.List.ToTop();
            stage.Hud.Works.Draw();
            Assert.AreEqual(0f, view.List.Down);
        }, Rig());

        [Test]
        public void TheFoot_IsAsHighWithATickAsWithout() => With((stage, view) =>
        {
            float Top() => view.Foot.ButtonOf(TacSimBayTable.OrderId).Root.anchoredPosition.y;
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
