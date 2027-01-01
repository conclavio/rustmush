using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>The panel of the helm of a ship under way, of one that is cleared, and of one that is held, on the recorded server.</summary>
    [TestFixture]
    internal sealed class TacSimHelmVoyageTests
    {
        private readonly List<string> _sent = new List<string>();

        [SetUp]
        public void SetUp()
        {
            _sent.Clear();
            TacSimOwnTime.ZoneMinutesForTests = -420;
        }

        [TearDown]
        public void TearDown()
        {
            (TacSimOwnTime.ZoneMinutesForTests, TacSimOwnTime.NowForTests) = (null, null);
            TacSimSecondPress.DropWaiting();
        }

        /// <param name="set">Changes what the server says before the player gets there.</param>
        private void With(string id, Action<ScreenStage> check, Action<ScreenStage> set = null)
        {
            var picture = ScreenPictures.All.First(one => one.Id == id);
            using var stage = new ScreenStage(picture);
            set?.Invoke(stage);
            stage.Pass(ScreenStage.SettleMs);
            foreach (var go in picture.Go)
            {
                go(stage);
                stage.Pass(ScreenStage.SettleMs);
            }
            stage.Hud.OnCommandSubmitted += _sent.Add;
            Redraw(stage);
            check(stage);
        }

        private static void Redraw(ScreenStage stage)
        {
            stage.Hud.FollowHelm();
            stage.Hud.Helm.Draw();
        }

        /// <summary>The clock of a picture counts the frames.</summary>
        private static void Wait(int seconds) => Time.frameCount += seconds * 60;

        private static JsonNode Voyage(ScreenStage stage) => stage.Server.Frames["port.trade"]["ship"]["voyage"];
        private static JsonNode Hull(ScreenStage stage) => stage.Server.Frames["port.fleet"]["hulls"]["rows"].AsArray().First(row => row.Bool("is_commanded"));
        private static TacSimHelmVoyage Page(ScreenStage stage) => (TacSimHelmVoyage)stage.Hud.Helm.PageOf(stage.Hud.HelmState.Board);
        private static string[] Lines(ScreenStage stage) => stage.Hud.Helm.Words.Split('\n');

        /// <summary>The trade feed says it anew, with so many seconds left.</summary>
        private static void Left(ScreenStage stage, long seconds)
        {
            Voyage(stage)["eta_real_seconds"] = JsonNode.FromLong(seconds);
            stage.Game.TradeState.ApplyPortTradeFeed(stage.Server.Frames["port.trade"].Clone());
            stage.Hud.FollowHelm();
        }

        private static IEnumerable<string> Pieces(TacSimKitFlightBar bar) => bar.Root.GetComponentsInChildren<Image>().Select(image => image.name)
            .Where(name => name.StartsWith(TacSimKitFlightBar.OverName) || name.StartsWith(TacSimKitFlightBar.AheadName) || name == TacSimKitFlightBar.MarkName);

        // ---- Under way ----------------------------------------------------------------------------------------------

        [Test]
        public void OnACoast() => With("helm-voyage", stage =>
        {
            TacSimOwnTime.NowForTests = 1_798_280_940L; // 03:29 of the player, 10:29 UTC
            Left(stage, 27_690);
            Redraw(stage);
            Assert.AreEqual(TacSimHelmBoard.Voyage, stage.Hud.HelmState.Board);
            CollectionAssert.AreEqual(new[]
            {
                "Under way", "Ceres Freeport to Stickney Yards", "Arrives in", "7 h 41 min", "about 11:10 (18:10 UTC) today (7.7 game days)",
                "Coast, brakes in 7 h 21 min", "speed 559.9 km/s", TacSimHelmVoyage.DriveIsOff,
            }, Lines(stage));
            StringAssert.Contains("Coast", Page(stage).Bar.Shown);
        });

        /// <summary>A burn has its throttle beside the speed. A frame of the cockpit can be from before the coast, so a coast has none.</summary>
        [TestCase(10, 1000, "Burn, drive off in ", "100%")]
        [TestCase(10, 875, "Burn, drive off in ", "87.5%")]
        [TestCase(10, 0, "Burn, drive off in ", null)]
        [TestCase(500, 1000, "Coast, brakes in ", null)]
        [TestCase(980, 1000, "Brake", "100%")]
        public void TheDriveAndTheThrottle(int permille, int thrust, string drive, string throttle) => With("helm-voyage", stage =>
        {
            var lines = Lines(stage);
            StringAssert.StartsWith(drive, lines[5]);
            Assert.AreEqual(throttle == null ? null : $"throttle {throttle}", lines.FirstOrDefault(line => line.StartsWith("throttle")));
            CollectionAssert.Contains(lines, "speed 3,047 m/s");
            Assert.AreEqual(drive.StartsWith("Coast"), lines.Contains(TacSimHelmVoyage.DriveIsOff));
        }, stage => ScreenPictures.Coasting(stage, permille, mps: 3_047, thrust: thrust));

        /// <summary>A leg without a coast turns from its burn to its brake.</summary>
        [Test]
        public void WithoutACoastItTurns() => With("helm-voyage", stage =>
        {
            StringAssert.StartsWith("Burn, turns in ", Lines(stage)[5]);
            StringAssert.Contains("Burn | Brake", Page(stage).Bar.Shown);
        }, stage => Voyage(stage)["phases"] = JsonNode.Parse(@"[{""kind"":""burn"",""until_ic_secs"":345600},{""kind"":""brake"",""until_ic_secs"":691200}]"));

        /// <summary>One field is missing, and every other part stands as it does with it.</summary>
        [TestCase("origin", "Ceres Freeport to Stickney Yards", "To Stickney Yards")]
        [TestCase("destination", "Ceres Freeport to Stickney Yards", "Under way")]
        [TestCase("speed", "speed 559.9 km/s", null)]
        [TestCase("drive", "Coast, brakes in 7 h 21 min", null)]
        [TestCase("hour", "7 h 41 min", "unknown")]
        public void EachPartHasItsOwnField(string gone, string says, string instead)
        {
            string[] whole = null, less = null;
            With("helm-voyage", stage => whole = Lines(stage));
            With("helm-voyage", stage =>
            {
                less = Lines(stage);
                Assert.IsTrue(Page(stage).Bar.Root.gameObject.activeSelf, "the flight is there in every case");
                CollectionAssert.Contains(Pieces(Page(stage).Bar), TacSimKitFlightBar.MarkName);
            }, stage =>
            {
                if (gone == "origin" || gone == "destination") Voyage(stage)[gone] = JsonNode.Null;
                else if (gone == "drive") Voyage(stage)["phases"] = JsonNode.Null;
                else if (gone == "hour") Voyage(stage)["eta_real_seconds"] = Voyage(stage)["eta_ic_days"] = JsonNode.Null;
                else stage.Server.Frames["space.cockpit"] = ScreenPictures.Cockpit("passage", 0, 0);
            });
            CollectionAssert.Contains(whole, says);
            CollectionAssert.DoesNotContain(less, says);
            if (instead != null) CollectionAssert.Contains(less, instead);
            // What goes with the field: the hour, the days and the time up to the brake stand on the time, and what a coast means on the drive.
            var with = gone == "hour" ? whole.Where(line => line.StartsWith("about ") || line.StartsWith("Coast, brakes in ")) : gone == "drive" ? new[] { TacSimHelmVoyage.DriveIsOff } : Enumerable.Empty<string>();
            if (gone == "hour") CollectionAssert.IsSubsetOf(new[] { TacSimHelmWords.UnknownTime, "Coast" }, less);
            CollectionAssert.IsSubsetOf(whole.Except(with).Where(line => line != says), less);
        }

        /// <summary>The clock of the game stands, so the server sends the game days and no real time. Header and panel say the same.</summary>
        [Test]
        public void WhileTheClockOfTheGameStands_TheGameDaysStandThere_InThePanelAsInTheHeader() => With("helm-voyage-legs", stage =>
        {
            CollectionAssert.AreEqual(new[] { "Arrives in", "3.2 game days", TacSimHelmWords.UnknownHour }, Lines(stage).Skip(2).Take(3));
            Assert.AreEqual("arrives in 3.2 game days", TacSimHelmWords.ArrivalOf(stage.Hud.Trade, TacSim.Time.unscaledTime), "the header");
            CollectionAssert.Contains(Lines(stage), "Coast", "nobody knows when it brakes");
            CollectionAssert.Contains(Lines(stage), "Leg 1 to Kirkwood: passed · Leg 2 to Stickney Yards: arrival time unknown");
            Assert.IsFalse(Lines(stage).Any(line => System.Text.RegularExpressions.Regex.IsMatch(line, @"\d (h|min)\b")), stage.Hud.Helm.Words);
        }, stage => (Voyage(stage)["eta_real_seconds"], Voyage(stage)["eta_ic_days"]) = (JsonNode.Null, JsonNode.FromString("3.2")));

        [Test]
        public void NothingIsKnown_AndNoFigureIsMadeUp() => With("helm-voyage-untold", stage =>
        {
            CollectionAssert.AreEqual(new[] { "Under way", "Under way", "Arrives in", "unknown", TacSimHelmWords.UnknownTime }, Lines(stage));
            CollectionAssert.AreEqual(new[] { TacSimKitFlightBar.AheadName + "0" }, Pieces(Page(stage).Bar), "one plain piece, and nobody knows where the ship is on it");
        });

        [Test]
        public void UnderAnHourItCountsEachSecond_AndNothingMoves() => With("helm-voyage", stage =>
        {
            var panel = stage.Hud.Helm.Into;
            Text Figure() => panel.GetComponentsInChildren<Text>().Single(text => text.fontSize == 30);
            (Vector2, Vector2, float, float) Places() => (panel.anchoredPosition, panel.sizeDelta, Figure().rectTransform.anchoredPosition.y, Page(stage).Bar.Root.anchoredPosition.y);
            Left(stage, 3_601);
            Redraw(stage);
            var was = Places();
            foreach (string says in new[] { "1 h 00 min", "59:59", "59:58" })
            {
                Wait(1);
                stage.Hud.FollowHelm();
                Assert.AreEqual(says, Figure().text);
                Assert.AreEqual(was, Places(), says);
            }
            Left(stage, 492);
            Assert.AreEqual(("8:12", was), (Figure().text, Places()));
        });

        [Test]
        public void PastItsHourItIsDue_AndNeverCountsBelowZero() => With("helm-voyage", stage =>
        {
            TacSimOwnTime.NowForTests = 1_798_280_940L;
            Left(stage, 2);
            Wait(2);
            stage.Hud.FollowHelm();
            CollectionAssert.AreEqual(new[] { "Arrives in", "due now", "was due about 03:29 (10:29 UTC) today", "Brake" }, Lines(stage).Skip(2).Take(4));
            Wait(600);
            TacSimOwnTime.NowForTests += 600L;
            stage.Hud.FollowHelm();
            CollectionAssert.AreEqual(new[] { "due now", "was due about 03:29 (10:29 UTC) today" }, Lines(stage).Skip(3).Take(2));
            CollectionAssert.DoesNotContain(Pieces(Page(stage).Bar), TacSimKitFlightBar.AheadName + "2", "all of the flight is light");
        });

        /// <summary>A long flight has its whole time, and its day is that of the player's calendar.</summary>
        [Test]
        public void ADayOn_AtThePlayersMidnight() => With("helm-voyage", stage =>
        {
            TacSimOwnTime.NowForTests = 1_798_268_370L; // 23:59:30 of the player the day before, 06:59:30 UTC
            Left(stage, 120);
            StringAssert.Contains(" tomorrow (", Lines(stage)[4]);
            TacSimOwnTime.NowForTests += 60L;
            Wait(60);
            stage.Hud.FollowHelm();
            CollectionAssert.AreEqual(new[] { "1:00", "about 00:01 (07:01 UTC) today (0.0 game days)" }, Lines(stage).Skip(3).Take(2));
            Left(stage, 2L * 86_400L + 9L * 3_600L + 1_800L);
            Assert.AreEqual("2 d 9 h", Lines(stage)[3]);
            StringAssert.EndsWith("(57.5 game days)", Lines(stage)[4]);
        });

        /// <summary>Ten minutes of a fight take nothing from the time that is left, and the answer after it has the new hour.</summary>
        [Test]
        public void AnEncounterStopsTheTime() => With("helm-voyage", stage =>
        {
            Left(stage, 3_000);
            stage.Game.SpaceStage.ApplyCockpitFeed(ScreenPictures.Cockpit("bubble", 20, 0));
            stage.Hud.FollowHelm();
            Assert.AreEqual(TacSimHelmBoard.Old, stage.Hud.HelmState.Board);
            stage.Game.TradeState.HoldVoyageClock(true);
            Wait(600);
            stage.Game.SpaceStage.ApplyCockpitFeed(ScreenPictures.Cockpit("passage", 20, 0));
            stage.Game.TradeState.HoldVoyageClock(false);
            stage.Hud.FollowHelm();
            Assert.AreEqual((TacSimHelmBoard.Voyage, "50:00", 3_000L), (stage.Hud.HelmState.Board, Lines(stage)[3], stage.Hud.Trade.GetRemainingRealSeconds(TacSim.Time.unscaledTime)));
            Left(stage, 3_540);
            Assert.AreEqual(("59:00", 3_540L), (Lines(stage)[3], stage.Hud.Trade.GetRemainingRealSeconds(TacSim.Time.unscaledTime)));
        });

        // ---- The legs -----------------------------------------------------------------------------------------------

        [Test]
        public void TwoLegs() => With("helm-voyage-legs", stage =>
        {
            CollectionAssert.IsSubsetOf(new[] { "Under way · leg 2 of 2", "4 h 00 min", "Coast, brakes in 3 h 03 min", "Leg 1 to Kirkwood: passed · Leg 2 to Stickney Yards: arrives in 4 h 00 min" }, Lines(stage));
            Assert.AreEqual(6, Pieces(Page(stage).Bar).Select(name => name.Split('_').Last()).Distinct().Count(name => name != TacSimKitFlightBar.MarkName));
        });

        /// <summary>A ship that staff sent has no plan of its own. Only what the drive does is missing.</summary>
        [Test]
        public void AShipThatStaffSent() => With("helm-voyage-legs", stage =>
        {
            CollectionAssert.AreEqual(new[] { "Under way · leg 2 of 2", "Ceres Freeport to Stickney Yards", "Arrives in", "4 h 00 min" }, Lines(stage).Take(4));
            CollectionAssert.AreEqual(new[] { "Leg 1 to Kirkwood: passed · Leg 2 to Stickney Yards: arrives in 4 h 00 min" }, Lines(stage).Skip(5));
            // The first leg took 190,000 of 691,200 s, and half of the flight is over.
            CollectionAssert.AreEquivalent(new[] { "Over_0", "Over_1", "Ahead_1", "Mark" }, Pieces(Page(stage).Bar));
        }, stage =>
        {
            Voyage(stage)["phases"] = JsonNode.Null;
            stage.Server.Frames["space.cockpit"] = ScreenPictures.Cockpit("passage", 0, 0);
        });

        /// <summary>`hulls` is of the ship that the player commands. The legs of that one are not those of the ship under them.</summary>
        [TestCase(false)]
        [TestCase(true)]
        public void TheLegsOfAnotherShipAreNotThere(bool isNotRead) => With("helm-voyage-legs", stage =>
        {
            CollectionAssert.Contains(Lines(stage), "4 h 00 min");
            Assert.IsFalse(Lines(stage).Any(line => line.StartsWith("Leg ")));
        }, stage =>
        {
            if (isNotRead) stage.Server.Frames["port.fleet"]["hulls"] = JsonNode.Null;
            else Hull(stage)["hull_id"] = JsonNode.FromString("#449");
        });

        // ---- A wreck on the line or in the collar -------------------------------------------------------------------

        [Test]
        public void ATowGoesOn_AndIsLetGoWithTwoPresses() => With("helm-voyage-tow", stage =>
        {
            CollectionAssert.Contains(Lines(stage), "On the line: Drifter");
            Assert.AreEqual("Let go", Lines(stage).Last(), "no line to attach, and no claim");
            ScreenStage.AMoment();
            stage.PressAct(TacSimHelmTow.LetGoId);
            stage.Hud.FollowHelm();
            CollectionAssert.IsEmpty(_sent);
            StringAssert.Contains($"Press again to send: {TacSimServerAct.Of(TacSimHelmTow.LetGoLine).Says}", stage.Words);
            stage.PressAct(TacSimHelmTow.LetGoId);
            CollectionAssert.AreEqual(new[] { "+helm/tow release" }, _sent);
            stage.Game.SpaceStage.ApplyCockpitFeed(ScreenPictures.Cockpit("passage", 559_900, 0));
            Redraw(stage);
            StringAssert.DoesNotContain("Drifter", stage.Hud.Helm.Words);
            StringAssert.DoesNotContain("Let go", stage.Hud.Helm.Words);
        });

        private const string InTheCollar = @",""tow"":null,""clamp"":{""hull_id"":""#812"",""name"":""Drifter"",""contact_id"":null}", BothOrders = @",{""order"":""+helm/tow"",""can_give"":true},{""order"":""+helm/tow release"",""can_give"":true}";

        [Test]
        public void TheCollarHoldsForAMinute() => With("helm-voyage", stage =>
        {
            void Frame()
            {
                stage.Game.SpaceStage.ApplyCockpitFeed(ScreenPictures.Cockpit("passage", 559_900, 0, InTheCollar, BothOrders));
                Redraw(stage);
            }
            Frame();
            CollectionAssert.IsSubsetOf(new[] { "In the collar: Drifter 1:00 to attach the line", TacSimHelmTow.AlsoClaims, "Tow", "Let go" }, stage.Words.Split('\n').Concat(Lines(stage)).ToArray());
            Wait(18);
            stage.Hud.FollowHelm();
            CollectionAssert.Contains(Lines(stage), "In the collar: Drifter 0:42 to attach the line");
            Frame();
            CollectionAssert.Contains(Lines(stage), "In the collar: Drifter 0:42 to attach the line", "the same wreck counts on");
            ScreenStage.AMoment();
            stage.PressAct(TacSimHelmTow.TowId);
            CollectionAssert.AreEqual(new[] { "+helm/tow" }, _sent);
            Wait(60);
            stage.Hud.FollowHelm();
            CollectionAssert.Contains(Lines(stage), "In the collar: Drifter", "nobody knows why it still holds, and no time is made up");
        });

        /// <summary>After a new start of the client nobody knows when the collar took hold. The reason why there is no line for it is the server's.</summary>
        [Test]
        public void AfterANewStartItIsAboutAMinute() => With("helm-voyage", stage =>
        {
            CollectionAssert.Contains(Lines(stage), "In the collar: Drifter about a minute to attach the line");
            StringAssert.Contains("The wreck is too heavy for this ship.", stage.Words);
        }, stage =>
        {
            var frame = ScreenPictures.Cockpit("passage", 559_900, 0, InTheCollar, @",{""order"":""+helm/tow"",""can_give"":false,""refusal"":0},{""order"":""+helm/tow release"",""can_give"":true}");
            frame["order_refusals"] = JsonNode.Parse(@"[""The wreck is too heavy for this ship.""]");
            stage.Server.Frames["space.cockpit"] = frame;
        });

        // ---- Cleared, held, and no word at all ----------------------------------------------------------------------

        private static JsonNode Pending(ScreenStage stage) => Hull(stage)["voyage"]["pending"];

        /// <summary>The plan of the clearance: the whole way, and the burn and the brake are each half of what is no coast.</summary>
        [Test]
        public void ClearedToLeave() => With("helm-cleared", stage =>
        {
            Assert.AreEqual(TacSimHelmBoard.Cleared, stage.Hud.HelmState.Board);
            CollectionAssert.AreEqual(new[] { "Cleared to leave", "Ceres Freeport to Stickney Yards", "Arrives in", "8 h 00 min" }, Lines(stage).Take(4));
            StringAssert.EndsWith("(8.0 game days)", Lines(stage)[4]);
            Assert.AreEqual(TacSimHelmVoyage.LetsGo, Lines(stage).Last());
            CollectionAssert.AreEqual(new[] { "Ahead_0", "Ahead_1", "Ahead_2" }, Pieces(Page(stage).Bar).Where(name => name != "Mark").OrderBy(name => name));
            var coast = Page(stage).Bar.Root.GetComponentsInChildren<Image>().Single(image => image.name == "Ahead_1").rectTransform;
            Assert.AreEqual(Mathf.Round(744f * 636_480f / 691_200f), coast.sizeDelta.x, 1f);
        });

        [TestCase("legs", 1)]
        [TestCase("coast", 1)]
        [TestCase("law", 1)]
        [TestCase("no coast", 2)]
        public void ClearedWithAnotherPlan(string what, int pieces) => With("helm-cleared", stage =>
        {
            CollectionAssert.Contains(Lines(stage), "8 h 00 min");
            Assert.AreEqual(pieces, Pieces(Page(stage).Bar).Count(name => name.StartsWith("Ahead_")));
        }, stage =>
        {
            var plan = Pending(stage)["plan"];
            if (what == "legs") plan["leg_count"] = JsonNode.FromLong(2);
            else if (what == "law") plan["law"] = JsonNode.FromString("coast");
            else plan["coast_ic_secs"] = what == "coast" ? JsonNode.Null : JsonNode.FromLong(0);
        });

        [TestCase(false)]
        [TestCase(true)]
        public void ClearedWithoutThatAnswer(bool isOfAnotherShip) => With("helm-cleared", stage =>
        {
            CollectionAssert.AreEqual(new[] { "Cleared to leave", "Cleared for Stickney Yards" }, Lines(stage));
            Assert.IsFalse(Page(stage).Bar.Root.gameObject.activeSelf);
        }, stage =>
        {
            if (isOfAnotherShip) Hull(stage)["hull_id"] = JsonNode.FromString("#449");
            else Pending(stage)["plan"] = JsonNode.Null;
        });

        [Test]
        public void HeldByTheServer() => With("helm-held", stage =>
        {
            Assert.AreEqual(TacSimHelmBoard.Held, stage.Hud.HelmState.Board);
            CollectionAssert.AreEqual(new[]
            {
                "Held", "Held at Ceres Freeport, cleared for Stickney Yards", "The Salt Moth's clearance for Stickney Yards is held: the passage cannot begin yet. Staff have been told.", TacSimHelmVoyage.Stays,
            }, Lines(stage));
            CollectionAssert.IsEmpty(stage.Hud.Helm.Into.GetComponentsInChildren<Button>());
        });

        /// <summary>The clearance of `Depart` is no order of a plan, and the server holds it all the same. The plan of another ship is none of this one.</summary>
        [TestCase(false)]
        [TestCase(true)]
        public void HeldWithoutAPlanOfThisShip_NoPlanIsNamed(bool isOfAnotherShip) => With("helm-held", stage =>
        {
            Assert.AreEqual(isOfAnotherShip, stage.Hud.SailingPlan.Steps.Count > 0);
            Assert.AreEqual(TacSimHelmStopped.NoAct, Lines(stage).Last());
            StringAssert.DoesNotContain("plan", stage.Hud.Helm.Words.ToLowerInvariant());
        }, stage =>
        {
            if (isOfAnotherShip) Hull(stage)["hull_id"] = JsonNode.FromString("#449");
            else Hull(stage)["orders_plan"] = JsonNode.Null;
        });

        /// <summary>At a landing site there is no berth, and every flight home from one begins here.</summary>
        [TestCase("helm-cleared", TacSimHelmVoyage.LiftsOff)]
        [TestCase("helm-held", "Held on the pad, cleared for Stickney Yards")]
        public void FromAPad_NoBerthIsNamed(string id, string says) => With(id, stage =>
        {
            CollectionAssert.Contains(Lines(stage), says);
            StringAssert.DoesNotContain("berth", stage.Hud.Helm.Words.ToLowerInvariant());
        }, stage =>
        {
            stage.Server.Frames["port.trade"]["ship"]["berth_state"] = JsonNode.FromString("settled");
            if (id == "helm-held") stage.Server.Frames["port.trade"]["ship"]["port_name"] = JsonNode.Null;
        });

        [Test]
        public void HeldWithoutTheReason() => With("helm-held", stage =>
            CollectionAssert.AreEqual(new[] { "Held", "Held at Ceres Freeport, cleared for Stickney Yards", TacSimHelmVoyage.Stays }, Lines(stage)), stage => Pending(stage)["held_text"] = JsonNode.Null);

        [Test]
        public void NobodyHasSaidWhereTheShipIs() => With("helm-voyage", stage =>
        {
            Assert.AreEqual(TacSimHelmBoard.Unknown, stage.Hud.HelmState.Board);
            CollectionAssert.AreEqual(new[] { TacSimHelmVoyage.NoPlace }, Lines(stage));
        }, stage =>
        {
            stage.Server.Frames["port.trade"]["ship"]["berth_state"] = JsonNode.Null;
            stage.Server.Frames["port.trade"]["ship"]["voyage"] = JsonNode.Null;
            stage.Server.Frames["space.cockpit"] = JsonNode.Parse(@"{""active"":false}");
        });

        /// <summary>No panel for a ship says she or her, and none has amber: nothing here is a step of a quest.</summary>
        [Test]
        public void TheClientsOwnWords([Values("helm-voyage", "helm-voyage-legs", "helm-voyage-tow", "helm-voyage-collar", "helm-cleared", "helm-held", "helm-wreck")] string id) => With(id, stage =>
        {
            foreach (string word in new[] { " she ", " her ", " he ", "spent" }) StringAssert.DoesNotContain(word, stage.Hud.Helm.Words);
            Assert.IsFalse(stage.Hud.Helm.Into.GetComponentsInChildren<Graphic>().Any(part => part.color.Equals(TacSimPalette.Amber)));
        });
    }
}
