using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using UnityEngine;
using UnityEngine.UI;
using Time = TacSim.Time;

namespace TacSim.Tests
{
    /// <summary>The list behind `Ops`: its groups by the orders of the server, and the two presses of `Decouple` and the third one that the server asks for.</summary>
    [TestFixture]
    internal sealed class TacSimOpsMenuTests
    {
        private HelmRig _rig;
        private TacSimHudController Hud => _rig.Hud;
        private TacSimOpsMenu Ops => _rig.Hud.Ops;

        [SetUp]
        public void SetUp() => _rig = new HelmRig();

        [TearDown]
        public void TearDown() => _rig.Dispose();

        private void Open()
        {
            _rig.Press(TacSimQuickBar.LastName);
            Assert.IsTrue(Ops.IsOpen);
        }

        private const string Deed = "takes her off her passage, and the course must be set again";
        private const string Drift = "She cannot stop at any port from here: she needs 41 t of fuel and has 12 t. She would drift. To decouple all the same, type: +helm/decouple go";

        // ---- The groups --------------------------------------------------------------------------------------------------

        [Test]
        public void OnAVoyage_ItHasAllFourGroups()
        {
            _rig.Sails();
            Hud.IsBridgeViewed = true;
            Open();
            Assert.AreEqual(string.Join("\n", "EMISSIONS", "Ghost / Passive / [Standard] / Combat", "SEATS", "[Command] / Helm / Tactical", "Electronic warfare / Engineering / Flight ops", "Leave the seat",
                "VIEW", "Holotank:", "Reset the view", "[Auto] / Solar system / Around the ship", "COURSE", "Decouple"), Ops.Words);
        }

        [Test]
        public void AtABerth_ThereIsNoCourse_AlsoWithTheOldRowsOfThePassage()
        {
            _rig.Sails();
            _rig.Lies("docked");
            _rig.Game.SpaceStage.EndFlight();
            _rig.Frame();
            Assert.AreEqual(TacSim.World.TacSimHelmBoard.Arrived, Hud.HelmState.Board);
            Open();
            StringAssert.Contains("SEATS", Ops.Words);
            StringAssert.DoesNotContain("Decouple", Ops.Words);
            Assert.IsFalse(Hud.PressBridgeKey(KeyCode.U));
            CollectionAssert.IsEmpty(_rig.Sent.Where(line => line.StartsWith("+helm/decouple")));
        }

        [Test]
        public void AWreck_HasSeatsAndView()
        {
            _rig.Lies("elsewhere");
            _rig.Flies("adrift", orders: new[] { "+helm/station" });
            Open();
            StringAssert.StartsWith("SEATS\n", Ops.Words);
            StringAssert.DoesNotContain("EMISSIONS", Ops.Words);
            StringAssert.DoesNotContain("COURSE", Ops.Words);
            StringAssert.Contains("VIEW", Ops.Words);
        }

        [Test]
        public void AnOrderThatIsOff_HasTheReasonOfTheServerOnce_UnderItsGroup()
        {
            const string why = "Only the ship's captain or command station may assign bridge stations.", dead = "The drive is down.";
            _rig.Lies("under_way", HelmRig.UnderWay);
            _rig.Flies("passage", bridge: @"{""seat"":""ew"",""assigned"":false}", orders: new[] { "+helm/station=" + why, "+helm/emcon?", "+helm/decouple=" + dead });
            Open();
            StringAssert.Contains($"Combat\n{PortGateButtonNotSaid}\nSEATS", Ops.Words);
            StringAssert.Contains($"[Electronic warfare] / Engineering / Flight ops\n{why}\nVIEW", Ops.Words);
            StringAssert.DoesNotContain("Leave the seat", Ops.Words, "there is nothing to leave");
            StringAssert.EndsWith($"COURSE\nDecouple\n{dead}", Ops.Words);
            foreach (string name in new[] { "Ops_Emissions_ghost", "Ops_Seats1_helm", "Ops_Decouple" }) Assert.IsFalse(_rig.Part(name).GetComponent<Button>().interactable, name);
            // The key says it too.
            Hud.HandleEscape();
            Assert.IsTrue(Hud.PressBridgeKey(KeyCode.U));
            StringAssert.EndsWith(dead, Ops.Words);
            CollectionAssert.IsEmpty(_rig.Sent);
        }

        private const string PortGateButtonNotSaid = TacSim.Net.PortGateButton.NotSaid;

        [Test]
        public void WithoutAFrame_ThereIsTheViewAlone()
        {
            _rig.Lies("docked");
            _rig.Frame();
            Open();
            StringAssert.StartsWith("VIEW\n", Ops.Words);
        }

        [Test]
        public void EmissionsSeatsAndView_SendOneLineAtOnePress()
        {
            _rig.Sails();
            Hud.IsBridgeViewed = true;
            Open();
            foreach (string name in new[] { "Ops_Emissions_ghost", "Ops_Emissions_standard", "Ops_Seats2_ew", "Ops_Seats2_flight_ops", "Ops_Seats1_command", "Ops_LeaveSeat", "Ops_ResetView" }) _rig.Press(name);
            _rig.Press("Ops_Holotank_ui:holo_solar");
            CollectionAssert.AreEqual(new[] { "+helm/emcon ghost", "+helm/station ew", "+helm/station flight_ops", "+helm/station off", "ui:holo_reset", "ui:holo_solar" }, _rig.Sent,
                "the emissions and the seat that are in force send nothing");
            Assert.IsTrue(Ops.IsOpen);
            StringAssert.Contains("Auto / [Solar system] / Around the ship", Ops.Words);
        }

        [Test]
        public void EmissionsThatNobodyTold_HaveNonePicked()
        {
            _rig.Lies("under_way", HelmRig.UnderWay);
            _rig.Flies("passage", @",""hull_pct"":91", orders: HelmRig.OnAPassage);
            Open();
            StringAssert.Contains("Ghost / Passive / Standard / Combat", Ops.Words);
            _rig.Press("Ops_Emissions_standard");
            CollectionAssert.AreEqual(new[] { "+helm/emcon standard" }, _rig.Sent);
        }

        // ---- Decouple ----------------------------------------------------------------------------------------------------

        private string FootOf() => Ops.Words.Substring(Ops.Words.IndexOf("COURSE", System.StringComparison.Ordinal));
        private float UpTo(RectTransform part) => Ops.Panel.sizeDelta.y + part.anchoredPosition.y;

        [Test]
        public void TheFirstU_OpensTheListWithDecoupleWaiting_AndTheSecondSendsIt()
        {
            _rig.Sails();
            Assert.IsTrue(Hud.PressBridgeKey(KeyCode.U));
            Assert.IsTrue(Ops.IsOpen);
            CollectionAssert.IsEmpty(_rig.Sent);
            Assert.AreEqual($"COURSE\nPress again to send: {Deed}\nConfirm", FootOf());
            _rig.AMoment();
            Assert.IsTrue(Hud.PressBridgeKey(KeyCode.U));
            CollectionAssert.AreEqual(new[] { "+helm/decouple" }, _rig.Sent);
            Assert.AreEqual("COURSE\nSent", FootOf());
            _rig.AMoment();
            Hud.PressBridgeKey(KeyCode.U);
            Assert.AreEqual(1, _rig.Sent.Count, "it is on its way");
        }

        /// <summary>In the clean view the bar and its list are off the screen. The question stands over the scene there, and nothing waits unseen.</summary>
        [Test]
        public void InTheCleanView_TheFirstUAsksOverTheScene_AndTheListStaysClosed()
        {
            _rig.Sails();
            var out_ = new System.Collections.Generic.List<string>();
            _rig.Game.OnCommandDispatched += out_.Add;
            Hud.ApplyHudDensityPreset(TacSimHudDensityPreset.Cinematic);
            _rig.Frame();
            Assert.IsTrue(Hud.PressBridgeKey(KeyCode.U));
            CollectionAssert.IsEmpty(out_);
            string question = $"Press again to send: {Deed} (+helm/decouple)";
            CollectionAssert.Contains(Hud.GetComponentsInChildren<Text>().Select(text => text.text).ToList(), question, "it can be read on the screen");
            _rig.AMoment();
            Assert.IsTrue(Hud.PressBridgeKey(KeyCode.U));
            CollectionAssert.AreEqual(new[] { "+helm/decouple" }, out_);
            Hud.ApplyHudDensityPreset(TacSimHudDensityPreset.Standard);
            _rig.Frame();
            Assert.IsFalse(Ops.IsOpen, "it does not stand open by itself after the clean view");
            Assert.IsFalse(Ops.Panel.gameObject.activeInHierarchy);
        }

        /// <summary>A press that waits in the list does not count in the clean view, where its sentence is gone.</summary>
        [Test]
        public void APressThatWaits_DoesNotOutliveTheListInTheCleanView()
        {
            _rig.Sails();
            var out_ = new System.Collections.Generic.List<string>();
            _rig.Game.OnCommandDispatched += out_.Add;
            Hud.PressBridgeKey(KeyCode.U);
            Hud.ApplyHudDensityPreset(TacSimHudDensityPreset.Cinematic);
            _rig.Frame();
            Hud.PressBridgeKey(KeyCode.U);
            CollectionAssert.IsEmpty(out_);
            // Back in the normal view the list asks anew as well.
            Hud.ApplyHudDensityPreset(TacSimHudDensityPreset.Standard);
            _rig.Frame();
            Hud.PressBridgeKey(KeyCode.U);
            CollectionAssert.IsEmpty(out_);
            Assert.AreEqual($"COURSE\nPress again to send: {Deed}\nConfirm", FootOf());
        }

        [Test]
        public void TheButton_KeepsItsPlaceAndWidth_WhileItsSentenceStandsOverIt()
        {
            _rig.Sails();
            Open();
            var button = Ops.Decouple.Root;
            (float, Vector2) Now() => (UpTo(button), button.sizeDelta);
            var rest = Now();
            float high = Ops.Panel.sizeDelta.y;
            _rig.Press("Ops_Decouple");
            Assert.Greater(Ops.Panel.sizeDelta.y, high);
            Assert.AreEqual(rest, Now());
            StringAssert.Contains($"Press again to send: {Deed}", Ops.Words);
            _rig.Press("Ops_Decouple");
            CollectionAssert.AreEqual(new[] { "+helm/decouple" }, _rig.Sent);
            Assert.AreEqual(rest, Now());
            // It falls back by itself.
            Time.unscaledTime += 6f;
            _rig.Frame();
            _rig.Press("Ops_Decouple");
            Time.unscaledTime += TacSimSecondPress.WindowSeconds + 0.1f;
            TacSimSecondPress.Tick();
            Hud.FollowHelm();
            Assert.AreEqual("COURSE\nDecouple", FootOf());
        }

        [Test]
        public void TheWarningOfTheServer_TakesThePlace_AndOneMorePressSendsWhatItOffers()
        {
            _rig.Sails();
            Hud.PressBridgeKey(KeyCode.U);
            _rig.AMoment();
            Hud.PressBridgeKey(KeyCode.U);
            _rig.Sent.Clear();
            float place = UpTo(Ops.Decouple.Root);
            Ops.Hear("Something else.", new[] { "+ship/order clear" });
            Assert.AreEqual("COURSE\nSent", FootOf());
            Time.unscaledTime += 1f;
            Ops.Hear(Drift, new[] { "+helm/decouple go" });
            Assert.AreEqual($"COURSE\n{Drift}\nDecouple", FootOf(), "the line of the server stands whole");
            Assert.AreEqual(place, UpTo(Ops.Decouple.Root));
            // A hand that taps on at once does not send it.
            Hud.PressBridgeKey(KeyCode.U);
            CollectionAssert.IsEmpty(_rig.Sent);
            _rig.AMoment();
            _rig.Press("Ops_Decouple");
            CollectionAssert.AreEqual(new[] { "+helm/decouple go" }, _rig.Sent);
            _rig.AMoment();
            Hud.PressBridgeKey(KeyCode.U);
            Assert.AreEqual(1, _rig.Sent.Count, "it goes once");
        }

        /// <summary>The gate of the client would ask twice again for an act of the server's list.</summary>
        [Test]
        public void TheOfferedOrder_PassesTheGateOfTheClient_AtThatOnePress()
        {
            _rig.Sails();
            var out_ = new System.Collections.Generic.List<string>();
            _rig.Game.OnCommandDispatched += out_.Add;
            Hud.PressBridgeKey(KeyCode.U);
            _rig.AMoment();
            Hud.PressBridgeKey(KeyCode.U);
            CollectionAssert.AreEqual(new[] { "+helm/decouple" }, out_);
            Ops.Hear(Drift, new[] { "+helm/decouple go" });
            _rig.AMoment();
            Hud.PressBridgeKey(KeyCode.U);
            CollectionAssert.AreEqual(new[] { "+helm/decouple", "+helm/decouple go" }, out_);
        }

        [Test]
        public void AnOfferAfterTenSeconds_OrOneThatNobodyAskedForHere_ChangesNothing()
        {
            _rig.Sails();
            Open();
            Ops.Hear(Drift, new[] { "+helm/decouple go" });
            Assert.AreEqual("COURSE\nDecouple", FootOf());
            _rig.Press("Ops_Decouple");
            _rig.Press("Ops_Decouple");
            Time.unscaledTime += TacSimOpsMenu.AnswerSeconds + 0.1f;
            Ops.Hear(Drift, new[] { "+helm/decouple go" });
            _rig.Frame();
            Assert.AreEqual("COURSE\nDecouple", FootOf());
        }

        /// <summary>The line comes over the wire with its offer as a span of its own.</summary>
        [Test]
        public void TheLineOfTheGame_ReachesTheList()
        {
            using var stage = new ScreenStage(ScreenPictures.All.First(one => one.Id == "helm-ops-drift"));
            stage.Hud.BindWsClient(stage.Server.Client);
            stage.Pass(ScreenStage.SettleMs);
            foreach (var way in ScreenPictures.All.First(one => one.Id == "helm-ops-drift").Go)
            {
                way(stage);
                stage.Pass(ScreenStage.SettleMs);
            }
            StringAssert.Contains("She would drift. To decouple all the same, type: +helm/decouple go\nDecouple", stage.Hud.Ops.Words);
        }

        // ---- Open and closed ---------------------------------------------------------------------------------------------

        [Test]
        public void Esc_ClosesItFirst_AndAWaitingPressWaitsNoLonger()
        {
            _rig.Sails();
            Hud.PressBridgeKey(KeyCode.U);
            Hud.HandleEscape();
            Assert.AreEqual((false, false), (Ops.IsOpen, Hud.PanelBar.Menu.IsOpen));
            _rig.AMoment();
            Hud.PressBridgeKey(KeyCode.U);
            CollectionAssert.IsEmpty(_rig.Sent, "it waits anew");
            Hud.HandleEscape();
            Hud.HandleEscape();
            Assert.IsTrue(Hud.PanelBar.Menu.IsOpen);
        }

        [Test]
        public void APressBesideIt_AnEntryOfTheBar_AWindow_AndAnotherBoard_CloseIt()
        {
            _rig.Sails();
            Time.unscaledTime += 5f;
            Open();
            _rig.Press("Ops_Beside");
            Assert.IsFalse(Ops.IsOpen);
            Time.unscaledTime += 5f;
            Open();
            Assert.IsTrue(Hud.TriggerContextActionSlot(1));
            Assert.IsFalse(Ops.IsOpen);
            Hud.SolarMap.SetOpen(false);
            _rig.Frame();
            Open();
            Hud.CommandPalette.SetOpen(true);
            _rig.Frame();
            Assert.IsFalse(Ops.IsOpen);
            Hud.CommandPalette.SetOpen(false);
            _rig.Frame();
            Open();
            _rig.Docks();
            Assert.IsFalse(Ops.IsOpen);
            Open();
            Hud.ApplyHudDensityPreset(TacSimHudDensityPreset.Cinematic);
            Assert.IsFalse(Ops.IsOpen);
        }

        /// <summary>A side panel holds the keys at the helm, and a click still opens the list.</summary>
        [Test]
        public void BesideASidePanel_ItOpens_AndItsKeysAreDim()
        {
            _rig.Sails();
            Hud.QuestionPanel.Show(() => new TacSimPanelPage { Key = "a", Head = new TacSimPanelHead { Title = "A question" } });
            _rig.Frame();
            Open();
            _rig.Frame();
            Assert.IsTrue(Ops.IsOpen);
            var caps = Ops.Panel.GetComponentsInChildren<Text>().Where(text => text.text is "K" or "U").ToList();
            Assert.AreEqual(2, caps.Count);
            Assert.IsTrue(caps.All(text => text.color.Equals(TacSimPalette.TextOff)));
            Hud.QuestionPanel.Close();
            _rig.Frame();
            Assert.IsTrue(caps.All(text => text.color.Equals(TacSimPalette.Text)));
        }

        [Test]
        public void ItStandsOverTheBar_AtTheEndOfItsButton_AndNeverLeftOfTheBar()
        {
            _rig.Sails();
            Open();
            var root = (RectTransform)Ops.Panel.parent;
            var button = (RectTransform)_rig.Part(TacSimQuickBar.LastName);
            Assert.AreEqual(button.offsetMax.x, root.anchoredPosition.x + root.sizeDelta.x, 0.01f);
            Assert.AreEqual(8f, root.anchoredPosition.y - root.sizeDelta.y, 0.01f, "8 over the upper edge of the bar");
            Assert.AreEqual(380f, root.sizeDelta.x);
            Assert.Less(Hud.QuickBarTop + 8f + root.sizeDelta.y, 900f);
            Hud.QuestionPanel.Show(() => new TacSimPanelPage { Key = "a", Head = new TacSimPanelHead { Title = "A question" } });
            _rig.Frame();
            Assert.GreaterOrEqual(root.anchoredPosition.x, 0f);
        }

        [Test]
        public void K_StepsTheEmissionsOn_AsBefore()
        {
            _rig.Sails();
            var sent = new System.Collections.Generic.List<string>();
            _rig.Game.OnCommandDispatched += sent.Add;
            Assert.IsTrue(Hud.PressBridgeKey(KeyCode.K));
            CollectionAssert.AreEqual(new[] { "+helm/emcon combat" }, sent);
        }

        /// <summary>The client says "the ship". The sentence of the second press is the server's.</summary>
        [Test]
        public void NoWordOfTheClient_IsAboutAPerson_OrPicksForThePlayer()
        {
            _rig.Sails();
            Hud.IsBridgeViewed = true;
            Open();
            string words = string.Join("\n", Ops.Words, Hud.ShipCard.Words, Hud.PlaceWords, _rig.Entries, TacSimShipCard.NotAnswered, TacSimShipCard.NothingTold, TacSim.World.TacSimHelmWords.Where(default, null));
            Assert.IsFalse(Regex.IsMatch(words, @"\b(she|her|hers|he|him|his|best)\b", RegexOptions.IgnoreCase), words);
        }
    }
}
