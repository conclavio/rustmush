using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using TacSim.Arena;
using TacSim.Core;
using TacSim.Net;
using TacSim.Space;
using TacSim.UI;
using TacSim.World;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace TacSim.Tests
{
    /// <summary>Faults of the arena and space cockpit from docs/design/53a, by their B number.</summary>
    [TestFixture]
    public sealed class TacSimArenaAndSpaceCockpitFixTests
    {
        private GameObject _root;

        [SetUp]
        public void SetUp() => _root = new GameObject("CockpitFixTests");

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(_root);
            var es = Object.FindAnyObjectByType<EventSystem>();
            if (es != null) Object.DestroyImmediate(es.gameObject);
        }

        /// <summary>The frame a real server wrote, shared with the web client's tests.</summary>
        private static string ServerCockpitFrame() => WebFixture("cockpit", "cockpit_frame.json");

        /// <summary>A file that the web client's tests read too.</summary>
        private static string WebFixture(string folder, string name)
        {
            string dir = TestContext.CurrentContext.TestDirectory;
            while (!string.IsNullOrEmpty(dir))
            {
                string path = Path.Combine(dir, "web", "src", "lib", "fixtures", folder, name);
                if (File.Exists(path)) return File.ReadAllText(path);
                dir = Path.GetDirectoryName(dir);
            }
            Assert.Fail($"{name} was not found above the test directory");
            return string.Empty;
        }

        private TacSimHudController BuildHud(OocArenaController arena, SpaceFlightController space)
        {
            var hud = _root.AddComponent<TacSimHudController>();
            hud.BuildHud();
            hud.Overlays.BindControllers(null, arena, space);
            return hud;
        }

        [Test]
        public void B441_ThrottleKeysInTheArenaSendOneCommandEach()
        {
            var arena = _root.AddComponent<OocArenaController>();
            var hud = BuildHud(arena, null);
            arena.ApplyLiveCockpitFrame(JsonNode.Parse(ServerCockpitFrame()));
            hud.Overlays.RefreshArenaHud();
            Assert.IsTrue(hud.Overlays.IsArenaLiveCombatActive);

            var sent = new List<string>();
            arena.OnLiveCockpitVerbRequested += sent.Add;
            hud.Overlays.OnArenaCockpitVerbRequested += sent.Add;
            for (int slot = 0; slot < 4; slot++)
            {
                sent.Clear();
                KeyCode key = KeyCode.Alpha1 + slot;
                Assert.IsTrue(arena.HandleArenaCombatHotkey(key), $"{key} must still set the throttle");
                Assert.IsFalse(hud.TriggerContextActionSlot(slot), $"{key} must not also press the action bar");
                Assert.AreEqual(1, sent.Count, $"{key} sent: {string.Join(" | ", sent)}");
                StringAssert.StartsWith("SPEED", sent[0].ToUpperInvariant());
            }

            sent.Clear();
            Assert.IsFalse(arena.HandleArenaCombatHotkey(KeyCode.Alpha6));
            Assert.IsTrue(hud.TriggerContextActionSlot(5), "Key 6 is not a throttle key and keeps its slot");
            Assert.AreEqual(1, sent.Count);
        }

        [Test]
        public void B442_NoKeyPressesTheButtonThatWasClickedLast()
        {
            var ensure = typeof(TacSimHudController).GetMethod("EnsureEventSystem", BindingFlags.Static | BindingFlags.NonPublic);
            Assert.IsFalse(((EventSystem)ensure.Invoke(null, null)).sendNavigationEvents);
        }

        /// <summary>Types a line into the private field and presses Enter. Unity takes the focus away after the submit.</summary>
        private static bool FocusedAfterEnter(object owner, string fieldName, string line)
        {
            var input = (InputField)owner.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(owner);
            input.DeactivateInputField();
            input.text = line;
            input.onSubmit.Invoke(line);
            // Unity gives a field the focus it asked for in LateUpdate.
            typeof(InputField).GetMethod("LateUpdate", BindingFlags.Instance | BindingFlags.NonPublic)?.Invoke(input, null);
            return input.isFocused;
        }

        [Test]
        public void B442_AFieldThatSentALineIsReadyForTheNextOne()
        {
            var hud = BuildHud(null, null);
            hud.ShowLoginOverlay(false);
            var sent = new List<string>();
            hud.OnCommandSubmitted += sent.Add;
            hud.ShowDetailModal("CLERK", "Yes?", npcName: "Clerk");
            Time.unscaledTime += TacSimKitDesk.HoldSeconds;
            Assert.IsTrue(FocusedAfterEnter(hud, "_npcSayInput", "hello"));
            hud.ShowDetailModal("CO-OP", "Enter name:", commandPrefix: "+coop/enroll");
            Time.unscaledTime += TacSimKitDesk.HoldSeconds;
            Assert.IsTrue(FocusedAfterEnter(hud, "_npcSayInput", "Kestrel"));
            Time.unscaledTime += TacSimKitField.RepeatSeconds;
            Assert.IsFalse(FocusedAfterEnter(hud, "_npcSayInput", ""), "Enter on an empty field leaves it");
            CollectionAssert.AreEqual(new[] { "say Clerk, hello", "+coop/enroll Kestrel" }, sent);

            sent.Clear();
            hud.SocialModal.OnCommandRequested += sent.Add;
            hud.SocialModal.ApplyComsysPanel(JsonNode.Parse(@"{ ""channels"": [ { ""name"": ""Trade"", ""alias"": ""tr"" } ] }"));
            hud.SocialModal.SetOpen(true, SocialModalTab.Channels);
            sent.Clear();
            Assert.IsTrue(FocusedAfterEnter(hud.SocialModal, "_chanSpeakInput", "ore for sale"));
            CollectionAssert.AreEqual(new[] { "tr ore for sale" }, sent);
        }

        [Test]
        public void B123_OnlyAnIncomingTorpedoRaisesTheAlarm()
        {
            var coord = _root.AddComponent<TacSimGameCoordinator>();
            coord.EnsureSubsystems();
            var onPanel = typeof(TacSimGameCoordinator).GetMethod("HandleServerPanelUpdated", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.IsNotNull(onPanel);
            void Holotank(string torpedoes) => onPanel.Invoke(coord, new object[]
            {
                "space.holotank",
                JsonNode.Parse(@"{ ""range_km"": 100, ""contacts"": [
                    { ""id"": ""self"", ""you"": true, ""x_km"": 0, ""y_km"": 0, ""z_km"": 0 },
                    { ""id"": ""raider"", ""relation"": ""hostile"", ""x_km"": 40, ""y_km"": 0, ""z_km"": 0 } ],
                    ""torpedoes"": [" + torpedoes + "] }")
            });
            const string own = @"{ ""id"": ""t1"", ""friendly"": true, ""x_km"": 5, ""y_km"": 0, ""z_km"": 0, ""tti_s"": 30 }";
            const string hostile = @"{ ""id"": ""t2"", ""x_km"": 30, ""y_km"": 0, ""z_km"": 0, ""tti_s"": 20 }";

            Holotank(own);
            Assert.AreEqual(1, coord.SpaceStage.OutboundTorpedoCount);
            StringAssert.DoesNotContain("INCOMING", coord.Hud.FloatingCallouts.LastShownText);

            Holotank(own + "," + hostile);
            Assert.AreEqual("INCOMING TORPEDO (1)", coord.Hud.FloatingCallouts.LastShownText);
        }

        [Test]
        public void B134_RuleTermsAreReadWhereTheServerPutsThem()
        {
            var arena = _root.AddComponent<OocArenaController>();
            arena.ApplyLiveCockpitFrame(JsonNode.Parse(ServerCockpitFrame()));
            var rule = arena.State.Rules.First(r => r.Action == "fire");
            Assert.AreEqual("cannon", rule.Weapon);
            Assert.AreEqual("lock", rule.Target);
            Assert.AreEqual(60, rule.MinPercent);
        }

        [Test]
        public void B134_AutoFireOddsFollowTheRuleOnTheServer()
        {
            var arena = _root.AddComponent<OocArenaController>();
            var hud = BuildHud(arena, null);
            arena.ApplyLiveCockpitFrame(JsonNode.Parse(ServerCockpitFrame().Replace("\"min_permille\": 600", "\"min_permille\": 400")));
            hud.Overlays.RefreshArenaHud();
            Assert.AreEqual(40, hud.Overlays.AutoFireOddsThresholdPct);
        }

        [Test]
        public void B449_AContactWithNoReadingStaysUnknown()
        {
            var arena = _root.AddComponent<OocArenaController>();
            arena.ApplyLiveCockpitFrame(JsonNode.Parse(ServerCockpitFrame()));
            ArenaContactState Contact(string id) => arena.State.Contacts.First(c => c.Designator == id);

            Assert.AreEqual("unknown", Contact("X3").HealthWord);
            Assert.AreEqual("?", Contact("X3").Party);
            Assert.AreEqual("unknown", Contact("RB").HealthWord);
            Assert.AreEqual("R", Contact("RB").Party);
            Assert.AreEqual("crippled", Contact("BA").HealthWord);
            Assert.AreEqual(1, arena.State.BlueAliveCount, "Only BA is known to be blue");
        }

        [Test]
        public void B449_AContactIsPaintedAgainWhenItsSideBecomesKnown()
        {
            var arena = _root.AddComponent<OocArenaController>();
            string Frame(string party) => @"{ ""seated"": true, ""match"": 7, ""callsign"": ""R1"", ""party"": ""R"", ""contacts"": [
                { ""designator"": ""X3"", ""cell"": [14, 7], ""party"": " + party + @", ""health"": null } ] }";
            TacSim.World.SpawnedGroundVehicleRig Rig() =>
                ((Dictionary<string, TacSim.World.SpawnedGroundVehicleRig>)typeof(OocArenaController)
                    .GetField("_contactRigs", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(arena))["X3"];
            string Paint() => Rig().GroundIffRingRenderer.sharedMaterial.name;

            arena.ApplyLiveCockpitFrame(JsonNode.Parse(Frame("null")));
            string unknownPaint = Paint();
            Assert.IsFalse(Rig().HealthBarRoot.activeSelf, "No reading draws no health bar");
            StringAssert.DoesNotContain("Blue", unknownPaint);
            arena.ApplyLiveCockpitFrame(JsonNode.Parse(Frame("\"B\"")));
            Assert.AreNotEqual(unknownPaint, Paint());
        }

        [Test]
        public void B452_EachFacingCountsEverySection()
        {
            var arena = _root.AddComponent<OocArenaController>();
            string Frame(int hullFront) => @"{ ""seated"": true, ""match"": 7, ""callsign"": ""R1"", ""party"": ""R"", ""sections"": [
                { ""id"": ""hull"", ""internals"": 60, ""internals_max"": 60, ""facets"": [
                    { ""id"": ""front"", ""armor"": " + hullFront + @", ""armor_max"": 80 }, { ""id"": ""rear"", ""armor"": 15, ""armor_max"": 30 } ] },
                { ""id"": ""turret"", ""internals"": 30, ""internals_max"": 30, ""facets"": [
                    { ""id"": ""front"", ""armor"": 20, ""armor_max"": 20 }, { ""id"": ""rear"", ""armor"": 10, ""armor_max"": 10 } ] } ] }";
            string hit = string.Empty;
            arena.OnPlayerArmorDamaged += (facet, delta, inside) => hit = $"{facet} {delta}";

            arena.ApplyLiveCockpitFrame(JsonNode.Parse(Frame(80)));
            Assert.AreEqual(100, arena.State.ArmorFrontPct);
            Assert.AreEqual(63, arena.State.ArmorRearPct, 1);

            arena.ApplyLiveCockpitFrame(JsonNode.Parse(Frame(30)));
            Assert.AreEqual(50, arena.State.ArmorFrontPct, "30 of 80 on the hull and 20 of 20 on the turret");
            Assert.AreEqual("FRONT 50", hit, "A hit on the hull front must reach the alert although the turret front is whole");
        }

        private SpaceFlightController SpaceFight(string emcon = "standard")
        {
            var space = _root.AddComponent<SpaceFlightController>();
            space.BuildSpaceStage(null);
            // The ship drifts along +x at 200 m/s with its nose on yaw 90.
            space.ApplyHolotankFeed(JsonNode.Parse(@"{ ""range_km"": 100, ""contacts"": [
                { ""id"": ""self"", ""you"": true, ""x_km"": 0, ""y_km"": 0, ""z_km"": 0, ""vx_kms"": 0.2, ""vy_kms"": 0, ""vz_kms"": 0 },
                { ""id"": ""raider"", ""relation"": ""hostile"", ""locked"": true, ""x_km"": 20, ""y_km"": 0, ""z_km"": 0, ""vx_kms"": 0.7, ""vy_kms"": 0, ""vz_kms"": 0 } ] }"));
            space.ApplyCockpitWithOrders(JsonNode.Parse(@"{ ""seated"": true, ""mode"": ""bubble"", ""hull_pct"": 90, ""delta_v_mps"": 500, ""thrust_permille"": 100,
                ""yaw_deg"": 90, ""pitch_deg"": 0, ""emcon"": """ + emcon + @""",
                ""fire"": { ""lock_id"": ""raider"", ""lock"": { ""id"": ""raider"", ""label"": ""Raider"", ""range_m"": 20000, ""facet"": ""front"" },
                    ""mounts"": [{ ""id"": ""laser_1"", ""family"": ""laser"", ""state"": ""past_reach"", ""ready_in_ms"": 0, ""mode"": ""offense"" }] } }"));
            Assert.IsTrue(space.IsInActiveSpaceBubble());
            return space;
        }

        [Test]
        public void AButtonOfSeveralOrdersIsNotThere_WhenOneOfThemIsNot()
        {
            var battle = TacSimSpaceCombatTactics.BuildSpaceDoctrinePresetCommands("combat_ready");
            var space = _root.AddComponent<SpaceFlightController>();
            space.BuildSpaceStage(null);
            PortGateButton Gate(params (string, string)[] refused)
            {
                space.ApplyBridgeState(JsonNode.NewObject().WithOrders(refused));
                return space.OrderGate(battle);
            }
            Assert.IsTrue(Gate().Interactable);
            var off = Gate(("+helm/emcon", "No sensors."), ("+tac/scan", "No scan."));
            Assert.AreEqual((true, false, "No sensors."), (off.Offered, off.Interactable, off.Reason));
            // A station without sensors on a docked ship: the server has no row for the defense guns there.
            Assert.IsFalse(Gate(("+helm/emcon", "No sensors."), ("+tac/pdc", null)).Offered);
        }

        /// <summary>The web client's cockpitTwins.test.ts reads the same table.</summary>
        [Test]
        public void B006_ThePushButtonsSendTheOrdersOfTheTableThatTheWebReads()
        {
            var space = SpaceFight();
            var hud = BuildHud(null, space);
            hud.Overlays.SetHelmSeatedVisible(true);
            var sent = new List<string>();
            hud.Overlays.OnCommandRequested += sent.Add;
            var rows = JsonNode.Parse(WebFixture("space", "maneuver_orders.json"));
            Assert.Greater(rows.Count, 0);
            for (int i = 0; i < rows.Count; i++)
            {
                var row = rows[i];
                bool free = row.Bool("free_flight", false);
                var v = row["velocity_kms"];
                string Part(int axis) => (v.IsArray ? v[axis].AsDouble() : 0.0).ToString(System.Globalization.CultureInfo.InvariantCulture);
                string own = @"{ ""id"": ""self"", ""you"": true, ""x_km"": 0, ""y_km"": 0, ""z_km"": 0, ""vx_kms"": " + Part(0)
                    + @", ""vy_kms"": " + Part(1) + @", ""vz_kms"": " + Part(2) + " }";
                space.ApplyHolotankFeed(JsonNode.Parse(@"{ ""range_km"": 100, ""contacts"": [" + own + (free ? "" :
                    @", { ""id"": ""raider"", ""relation"": ""hostile"", ""x_km"": 20, ""y_km"": 0, ""z_km"": 0 }") + "] }"));
                space.ApplyCockpitWithOrders(JsonNode.Parse(@"{ ""seated"": true, ""hull_pct"": 90, ""delta_v_mps"": 500, ""crits"": [""drive""],
                    ""yaw_deg"": " + row.Int("yaw_deg", 0) + @", ""pitch_deg"": " + row.Int("pitch_deg", 0)
                    + ", " + Bridge(row.Str("guidance", "manual"), null) + (free ? @", ""mode"": ""free_flight"" }" : @", ""mode"": ""bubble"", ""fire"": { ""mounts"": [] } }")));
                hud.Overlays.RefreshSpaceFireCard();
                Assert.AreEqual(!free, space.IsInActiveSpaceBubble(), row.ToString());

                string label = row.Str("button", "") switch
                {
                    "ahead" => free ? "BURN +5" : "AHEAD 50%",
                    "brake" => free ? "BRK -5" : "BRAKE 50%",
                    "port" => "EVADE",
                    "starboard" => "EVD STB",
                    "up" => "EVADE UP",
                    _ => "EVADE DN"
                };
                sent.Clear();
                _root.GetComponentsInChildren<RectTransform>(true).Single(t => t.name == "SpaceManeuverAndSalvageRow")
                    .GetComponentsInChildren<Button>(true).Single(b => b.GetComponentInChildren<Text>(true).text == label).onClick.Invoke();
                CollectionAssert.AreEqual(new[] { row.Str("order", "") }, sent, $"{i}: {label}");
            }
        }

        [Test]
        public void B006_TheEvadeAndBrakeButtonsPushTheWayTheirLabelsSay()
        {
            var hud = BuildHud(null, SpaceFight());
            var sent = new List<string>();
            hud.Overlays.OnCommandRequested += sent.Add;
            Assert.IsTrue(hud.Overlays.ClickSpaceEvadeStbdForTests());
            Assert.IsTrue(hud.Overlays.ClickSpaceEvadeUpForTests());
            Assert.IsTrue(hud.Overlays.ClickSpaceBrakeBurnForTests());
            CollectionAssert.AreEqual(new[] { "+helm/thrust 500,starboard", "+helm/thrust 500,up", "+helm/thrust 500,-1000,0,0" }, sent);
            Assert.AreEqual("+helm/thrust 0", TacSimSpaceCombatTactics.BuildBubbleBrakeCommand(Vector3.zero), "A ship at rest has nothing to brake");
        }

        [Test]
        public void B006_TheAheadAndBrakeLabelsSayWhatIsSent()
        {
            var space = SpaceFight();
            var hud = BuildHud(null, space);
            hud.Overlays.SetHelmSeatedVisible(true);
            string[] Labels() => _root.GetComponentsInChildren<RectTransform>(true)
                .Single(t => t.name == "SpaceManeuverAndSalvageRow").GetComponentsInChildren<Text>(true).Select(t => t.text).ToArray();

            hud.Overlays.RefreshSpaceFireCard();
            CollectionAssert.IsSubsetOf(new[] { "AHEAD 50%", "BRAKE 50%" }, Labels());
            CollectionAssert.DoesNotContain(Labels(), "BURN +5");

            // Out of the fight the card stays up for a damaged system.
            space.ApplyCockpitWithOrders(JsonNode.Parse(@"{ ""active"": false }"));
            space.ApplyHolotankFeed(JsonNode.Parse(@"{ ""refused"": true }"));
            space.ApplyCockpitWithOrders(JsonNode.Parse(@"{ ""seated"": true, ""mode"": ""free_flight"", ""hull_pct"": 90, ""delta_v_mps"": 500, ""crits"": [""drive""] }"));
            Assert.IsFalse(space.IsInActiveSpaceBubble());
            CollectionAssert.IsSubsetOf(new[] { "BURN +5", "BRK -5" }, Labels());
        }

        private static string PicketFrame(string picket) => @"{ ""seated"": true, ""hull_pct"": 90, ""delta_v_mps"": 500,
            ""fire"": { ""mounts"": [] }" + (picket == null ? "" : @", ""picket"": " + picket) + " }";

        private static Button OverlayButton(TacSimMissionOverlays overlays, string field) =>
            (Button)typeof(TacSimMissionOverlays).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(overlays);

        [Test]
        public void B116_TheCustomsBannerFollowsTheCockpitFeed()
        {
            var space = SpaceFight();
            var hud = BuildHud(null, space);
            var overlays = hud.Overlays;
            overlays.SetHelmSeatedVisible(true);
            var sent = new List<string>();
            overlays.OnCommandRequested += sent.Add;
            void Frame(string picket)
            {
                // The server lists the two orders while a hail stands, and refuses them once one is given.
                bool hailed = picket != null && picket.Contains("true"), given = picket != null && !picket.Contains("null");
                string reason = !hailed ? null : "Customs has your answer.";
                var frame = JsonNode.Parse(PicketFrame(picket));
                space.ApplyCockpitWithOrders(hailed && !given ? frame : frame.WithOrders(("+helm/submit", reason), ("+helm/run", reason)));
                overlays.RefreshSpaceFireCard();
            }
            string Words() => ((Text)typeof(TacSimMissionOverlays)
                .GetField("_spacePicketAlertText", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(overlays)).text;

            // No line was heard: the client connected after the hail.
            Frame(@"{ ""hailed"": true, ""pending"": null }");
            Assert.IsTrue(overlays.IsSpacePicketAlertVisible);
            StringAssert.Contains("Heave to under 10 m/s", Words());
            OverlayButton(overlays, "_spacePicketSubmitBtn").onClick.Invoke();
            OverlayButton(overlays, "_spacePicketRunBtn").onClick.Invoke();
            OverlayButton(overlays, "_spacePicketRunBtn").onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "+helm/submit", "+helm/run" }, sent);
            Assert.IsTrue(overlays.IsSpacePicketAlertVisible, "The ship is clear only when the server says so");

            Frame(@"{ ""hailed"": true, ""pending"": ""submit"" }");
            StringAssert.Contains("Inspection ordered", Words());
            Assert.IsFalse(overlays.IsSpacePicketSubmitInteractable);
            Assert.IsFalse(overlays.IsSpacePicketRunInteractable);
            Frame(@"{ ""hailed"": true, ""pending"": ""run"" }");
            StringAssert.Contains("Run ordered", Words());

            Frame(@"{ ""hailed"": false, ""pending"": null }");
            Assert.IsFalse(overlays.IsSpacePicketAlertVisible);
            Assert.IsFalse(overlays.IsSpaceRowTacSubmitPicketInteractable);
            Assert.IsFalse(overlays.IsSpaceRowTacRunPicketInteractable);

            Frame(null);
            Assert.IsFalse(overlays.IsSpacePicketAlertVisible);

            Frame(@"{ ""hailed"": true, ""pending"": null }");
            space.ApplyCockpitWithOrders(JsonNode.Parse(@"{ ""active"": false }"));
            Assert.IsFalse(space.PicketHailed, "A client that left the ship holds no picket");
        }

        [Test]
        public void B215_CoolantDecoyAndRepairAreOfferedOnlyInABubble()
        {
            var space = SpaceFight();
            var overlays = BuildHud(null, space).Overlays;
            overlays.SetHelmSeatedVisible(true);
            var sent = new List<string>();
            overlays.OnCommandRequested += sent.Add;
            void Frame(params (string order, string reason)[] refused)
            {
                space.ApplyCockpitWithOrders(JsonNode.Parse(@"{ ""seated"": true, ""hull_pct"": 90, ""heat_permille"": 900, ""propellant_kg"": 4000,
                    ""decoys_remaining"": 4, ""active_decoy_ms"": 0, ""crits"": [""drive""] }")
                    .WithOrders(refused));
                overlays.RefreshSpaceFireCard();
            }
            Frame(("+helm/coolant", null), ("+tac/decoy", null), ("+helm/repair", null));
            Assert.IsFalse(overlays.IsSpaceCoolantInteractable);
            Assert.IsFalse(overlays.IsSpaceDecoyInteractable);
            Assert.IsFalse(overlays.IsSpaceCritRepairInteractable);
            Assert.IsFalse(overlays.TryTriggerSpaceCoolant() || overlays.TryTriggerSpaceDecoy() || overlays.TryTriggerSpaceCritRepair("drive"));
            CollectionAssert.IsEmpty(sent);
            foreach (string field in new[] { "_spaceCoolantBtn", "_spaceDecoyBtn", "_spaceCritRepairBtn" })
                Assert.IsFalse(OverlayButton(overlays, field).gameObject.activeSelf, field);
            Frame();
            Assert.AreEqual("BLOWDOWN!", OverlayButton(overlays, "_spaceCoolantBtn").GetComponentInChildren<Text>().text);
            Assert.IsTrue(overlays.IsSpaceCoolantInteractable && overlays.IsSpaceDecoyInteractable && overlays.IsSpaceCritRepairInteractable);
        }

        [Test]
        public void B215_MiningBloomHasItsOwnFigure()
        {
            var space = SpaceFight();
            var overlays = BuildHud(null, space).Overlays;
            overlays.SetHelmSeatedVisible(true);
            space.ApplyCockpitWithOrders(JsonNode.Parse(WebFixture("space", "space_cluster_cockpit.json").Replace("\"bloom_permille\": 0", "\"bloom_permille\": 900")));
            Assert.AreEqual(900, space.MiningBloomPermille);
            overlays.UpdateOrbitalTargetReadout("A", null, "A", string.Empty, null, 400.0, 0.2);
            StringAssert.Contains("Mining Bloom: 90%", overlays.OrbitalCollarSnapshot);
            Assert.AreEqual(0, space.HeatPermille);
        }

        [Test]
        public void B220_TheDamageComesFromItsOwnListAndNoSubsystemIsRepairedTwice()
        {
            var space = SpaceFight();
            var overlays = BuildHud(null, space).Overlays;
            overlays.SetHelmSeatedVisible(true);
            void Frame(string rest)
            {
                space.ApplyCockpitWithOrders(JsonNode.Parse(@"{ ""seated"": true, ""hull_pct"": 90, ""propellant_kg"": 4000, " + rest + " }"));
                overlays.RefreshSpaceFireCard();
            }
            Frame(@"""bubble_active"": false, ""crits"": [], ""damaged_subsystems"": [""drive""], ""patches"": []");
            StringAssert.Contains("DRIVE", overlays.SpaceEngineeringSummarySnapshot);
            StringAssert.DoesNotContain("NOMINAL", overlays.SpaceEngineeringSummarySnapshot);
            Frame(@"""bubble_active"": true, ""crits"": [""radiator"", ""pdc""], ""damaged_subsystems"": [""radiator"", ""drive"", ""pdc""],
                ""patches"": [{ ""subsystem"": ""radiator"", ""remaining_ms"": 12300 }, { ""subsystem"": ""drive"", ""remaining_ms"": 0 }]");
            StringAssert.Contains("RADIATOR (PATCHING 13s), DRIVE (PATCHED), PDC", overlays.SpaceEngineeringSummarySnapshot);
            Assert.AreEqual("+helm/repair pdc", overlays.SpaceCritRepairCommandSnapshot);
            Assert.IsFalse(overlays.TryTriggerSpaceCritRepair("radiator"));
            Frame(@"""bubble_active"": true, ""crits"": [], ""damaged_subsystems"": [], ""patches"": []");
            StringAssert.Contains("SYS NOMINAL", overlays.SpaceEngineeringSummarySnapshot);
        }

        [Test]
        public void B220_AnOldFaultOutsideAFightSoundsNoAlarm()
        {
            var space = SpaceFight();
            var alarms = new List<string>();
            space.OnSpaceCriticalAlarm += alarms.Add;
            void Frame(int hullPct, string rest) => space.ApplyCockpitWithOrders(JsonNode.Parse(@"{ ""seated"": true, ""hull_pct"": " + hullPct + ", " + rest + " }"));
            const string docked = @"""bubble_active"": false, ""crits"": [], ""damaged_subsystems"": [""sensor""], ""patches"": []";
            Frame(90, docked);
            CollectionAssert.IsEmpty(alarms, "on boarding a ship with an old fault");
            Frame(90, @"""bubble_active"": true, ""crits"": [""sensor""], ""damaged_subsystems"": [""sensor""], ""patches"": []");
            Assert.AreEqual(1, alarms.Count, "a fault in a fight");
            Frame(90, @"""bubble_active"": true, ""crits"": [], ""damaged_subsystems"": [""sensor""], ""patches"": [{ ""subsystem"": ""sensor"", ""remaining_ms"": 0 }]");
            Frame(90, docked);
            Assert.AreEqual(1, alarms.Count, "as the fight ends");
            Frame(20, docked);
            Assert.AreEqual(2, alarms.Count, "the old fault does not hide a failing hull");
        }

        [Test]
        public void B137_TheEmconKeyCyclesFromThePostureOfTheFeed()
        {
            var space = SpaceFight();
            foreach (var (held, next) in new[] { ("STD", "combat"), ("COMBAT", "ghost"), ("GHOST", "passive"), ("PASSIVE", "standard") })
            {
                space.ApplyCockpitWithOrders(JsonNode.Parse(@"{ ""hull_pct"": 90, ""emcon"": """ + held + @""" }"));
                Assert.AreEqual(next, TacSimSpaceCombatTactics.NextSpaceEmconPosture(space.EmconPosture), held);
            }
        }

        /// <summary>A driven unit with two ready guns that holds the contact locked.</summary>
        private static string LockFrame(string designator, string relation, bool wreck = false) => @"{
            ""seated"": true, ""match"": 7, ""callsign"": ""R1"", ""party"": ""R"", ""mode"": ""skirmish"", ""power"": ""online"",
            ""lock_designator"": """ + designator + @""", ""lock_percent"": 70, ""lock_range_m"": 200, ""heat"": 0, ""heat_max"": 100,
            ""weapons"": [
                { ""id"": ""cannon"", ""ready"": true, ""rounds"": 8, ""rounds_max"": 12, ""percent"": 70, ""heat_per_shot"": 10, ""bands_cm"": [15000, 30000, 45000] },
                { ""id"": ""mg"", ""ready"": true, ""rounds"": 80, ""rounds_max"": 120, ""percent"": 60, ""heat_per_shot"": 5, ""bands_cm"": [15000, 30000, 45000] } ],
            ""contacts"": [{ ""designator"": """ + designator + @""", ""class"": ""line_tank"", ""relation"": """ + relation
                + @""", ""friendly"": false, ""reads_dead"": " + (wreck ? "true" : "false") + @", ""cell"": [12, 8], ""range_m"": 200, ""bearing_deg"": 10 }] }";

        [Test]
        public void B115_EachFireControlAsksOnceAboutANeutralAndThenFires()
        {
            var coord = _root.AddComponent<TacSimGameCoordinator>();
            coord.EnsureSubsystems();
            var arena = coord.ArenaStage;
            var overlays = coord.Hud.Overlays;
            var sent = new List<string>();
            var said = new List<string>();
            arena.OnLiveCockpitVerbRequested += sent.Add;
            arena.OnFireHeldBack += said.Add;
            void Click(string field) => ((Button)typeof(TacSimMissionOverlays)
                .GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(overlays)).onClick.Invoke();
            bool Live(string field) => ((Button)typeof(TacSimMissionOverlays)
                .GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(overlays)).interactable;
            void Palette(string query)
            {
                coord.Hud.CommandPalette.SetActiveStage(TacSimActiveStage.SimulatorArena);
                coord.Hud.CommandPalette.SetOpen(true);
                coord.Hud.CommandPalette.SetQuery(query);
                Assert.IsTrue(coord.Hud.CommandPalette.ExecuteSelected(), query);
            }
            var controls = new Dictionary<string, (System.Action press, string[] orders)>
            {
                ["Space"] = (() => arena.HandleArenaCombatHotkey(KeyCode.Space), new[] { "fire" }),
                ["G"] = (() => arena.HandleArenaCombatHotkey(KeyCode.G), new[] { "fire all" }),
                ["fire button"] = (() => Click("_fireMainBtn"), new[] { "fire" }),
                ["volley button"] = (() => Click("_hullVolleyBtn"), new[] { "fire all" }),
                ["fire best"] = (() => Click("_targetFireBestBtn"), new[] { "fire" }),
                ["slot 2"] = (() => overlays.ClickWeaponSlotButtonForTests(1), new[] { "fire mg" }),
                ["frame fire"] = (() => coord.Hud.UnitFrames.TriggerTargetAction(0), new[] { "fire" }),
                ["frame volley"] = (() => coord.Hud.UnitFrames.TriggerTargetAction(2), new[] { "fire all" }),
                ["palette fire"] = (() => Palette("Fire Main Weapon"), new[] { "fire" }),
                ["palette volley"] = (() => Palette("Volley All Weapons"), new[] { "fire all" }),
            };
            void Frame(string frame)
            {
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(frame));
                overlays.RefreshArenaHud();
                coord.SyncMmorpgHudFramesForTests(TacSimActiveStage.SimulatorArena);
                sent.Clear();
                said.Clear();
            }

            int n = 0;
            foreach (var control in controls)
            {
                string id = "N" + ++n;
                Frame(LockFrame(id, "neutral"));
                foreach (string button in new[] { "_fireMainBtn", "_hullVolleyBtn", "_targetFireBestBtn" })
                    Assert.IsTrue(Live(button), button);
                control.Value.press();
                CollectionAssert.IsEmpty(sent, control.Key + " must not fire on the first press");
                CollectionAssert.AreEqual(new[] { id + " is neutral. Nothing was fired: press again to fire on them." }, said, control.Key);
                Assert.AreEqual(said[0], coord.Hud.FloatingCallouts.LastShownText);
                // The next frame of the same lock keeps the answer.
                Frame(LockFrame(id, "neutral"));
                control.Value.press();
                CollectionAssert.AreEqual(control.Value.orders, sent, control.Key + " must fire on the second press");
                CollectionAssert.IsEmpty(said, control.Key);
            }
        }

        [Test]
        public void B115_ANewLockIsAskedAboutAgain_AndAFriendlyOrAWreckIsRefusedWithTheReason()
        {
            var arena = _root.AddComponent<OocArenaController>();
            var sent = new List<string>();
            var said = new List<string>();
            arena.OnLiveCockpitVerbRequested += sent.Add;
            arena.OnFireHeldBack += said.Add;
            void Press(string frame)
            {
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(frame));
                arena.HandleArenaCombatHotkey(KeyCode.Space);
            }

            Press(LockFrame("N1", "neutral"));
            arena.ApplyLiveCockpitFrame(JsonNode.Parse(LockFrame("N2", "neutral")));
            Press(LockFrame("N1", "neutral"));
            Assert.AreEqual(2, said.Count, "N1 was let go between the presses");
            Press(LockFrame("R2", "ally"));
            Press(LockFrame("R2", "ally"));
            Press(LockFrame("B1", "hostile", wreck: true));
            CollectionAssert.IsEmpty(sent);
            CollectionAssert.AreEqual(new[] { "R2 is friendly. Nothing was fired.", "R2 is friendly. Nothing was fired.", "B1 is a wreck. Nothing was fired." }, said.Skip(2));
            Press(LockFrame("B2", "hostile"));
            CollectionAssert.AreEqual(new[] { "fire" }, sent);
        }

        [Test]
        public void B117_NoLineOfAnOrderCountsAsAResult()
        {
            var coord = _root.AddComponent<TacSimGameCoordinator>();
            coord.EnsureSubsystems();
            foreach (string line in new[]
            {
                "PDC auto-intercept disabled.",
                "PDC auto-intercept enabled.",
                "Braking approach ordered toward disabled derelict `hulk_7`.",
                "[COMBAT] A laser shot from your ship hit Raider.",
                "    point-defense rounds, boxed: 0 t"
            })
                coord.SimulateServerSystemLineForTests(line);
            Assert.AreEqual(string.Empty, coord.Hud.Overlays.SpaceCombatTallySnapshot);
            Assert.AreEqual("ALL", coord.Hud.Overlays.GetSpaceLogFilterLabelForTests(0), "The log reads no line (CL.8e)");
            Assert.AreEqual(string.Empty, coord.Hud.FloatingCallouts.LastShownText);
        }

        private static string CombatRow(int seq, string kind, string arm, bool own, string target, string stoppedBy = "", int count = 1)
        {
            string Ship(string id) => $@"{{ ""id"": ""{id}"", ""name"": ""{id}"", ""you"": {(id == "self" ? "true" : "false")} }}";
            string by = stoppedBy.Length > 0 ? $@"""{stoppedBy}""" : "null";
            return $@"{{ ""seq"": {seq}, ""kind"": ""{kind}"", ""arm"": ""{arm}"", ""count"": {count}, ""shooter"": {Ship(own ? "self" : "raider")}, ""target"": {Ship(target)}, ""section"": null, ""stopped_by"": {by}, ""text"": ""row {seq}"" }}";
        }

        private static JsonNode CombatFrame(string ship, params string[] rows) =>
            JsonNode.Parse($@"{{ ""callsign"": ""{ship}"", ""mode"": ""bubble"", ""combat"": [ {string.Join(", ", rows)} ] }}");

        [Test]
        public void CL8c_EachCombatRowIsCountedOnceAndAHitShowsTheMark()
        {
            var coord = _root.AddComponent<TacSimGameCoordinator>();
            coord.EnsureSubsystems();
            var overlays = coord.Hud.Overlays;
            var brackets = coord.Hud.TacticalBrackets;
            var onPanel = typeof(TacSimGameCoordinator).GetMethod("HandleServerPanelUpdated", BindingFlags.Instance | BindingFlags.NonPublic);
            void Send(JsonNode frame) => onPanel.Invoke(coord, new object[] { "space.cockpit", frame });
            string[] rows =
            {
                CombatRow(10, "launch", "torpedo", true, "raider", count: 2),
                CombatRow(11, "launch", "railgun", true, "raider"),
                CombatRow(12, "launch", "torpedo", false, "self"),
                CombatRow(13, "intercept", "torpedo", false, "self", "laser"),
                CombatRow(14, "intercept", "torpedo", true, "raider"),
                CombatRow(15, "hit", "torpedo", false, "self"),
                CombatRow(16, "hit", "laser", true, "raider", count: 2),
                CombatRow(17, "hit", "railgun", true, "raider"),
                CombatRow(18, "disabled", "railgun", true, "raider")
            };

            Send(CombatFrame("Lark"));
            Send(CombatFrame("Lark", rows.Take(6).ToArray()));
            Assert.IsFalse(brackets.IsHitmarkerVisible, "A hit on the player's own ship is no hit mark");
            Assert.AreEqual("red_alert_klaxon", coord.Audio.LastPlayedSfxKindForTests);
            // Lost frames leave no gap, and a row that comes again is not counted again.
            Send(CombatFrame("Lark", rows.Skip(3).Take(5).ToArray()));
            Assert.AreEqual(ArenaHitmarkerKind.Hit, brackets.ActiveHitmarkerKind);
            Send(CombatFrame("Lark", rows.Skip(3).ToArray()));
            Send(CombatFrame("Lark", rows.Skip(3).ToArray()));
            Assert.AreEqual(ArenaHitmarkerKind.Kill, brackets.ActiveHitmarkerKind);
            StringAssert.EndsWith(" 3 FIRED · 1 SALVO · 3 HITS · 1 STOPPED · 1 DISABLED · 1 TAKEN", overlays.SpaceCombatTallySnapshot);
            Assert.IsTrue(overlays.ClickCopySpaceLogForTests());
            StringAssert.StartsWith("Naval Engagement · 3 Fired · 1 Salvo · 3 Hits · ", overlays.LastCopiedSpaceEngagementLog);
            StringAssert.Contains("[DISABLED] row 18", overlays.LastCopiedSpaceEngagementLog);
        }

        [Test]
        public void CL8c_TheRowsOfTheFirstFrameAreCountedAndMakeNoFlash()
        {
            var coord = _root.AddComponent<TacSimGameCoordinator>();
            coord.EnsureSubsystems();
            // The server's own frame: a laser hit, a salvo of torpedoes, and a railgun hit on the player's ship.
            var frame = JsonNode.Parse(WebFixture("space", "space_cockpit.json"));
            Assert.AreEqual(0, coord.Hud.Overlays.TakeSpaceCombatRows(frame).Count);
            StringAssert.EndsWith(" 2 TAKEN", coord.Hud.Overlays.SpaceCombatTallySnapshot);
            StringAssert.Contains(frame["combat"][2].Str("text"), coord.Hud.Overlays.SpaceCombatLogSnapshot);
        }

        private static void AssertGuidance(TacSimHudController hud, bool live, string reason, bool? againstTheLock = null)
        {
            foreach (string key in new[] { "prograde", "retro", "intercept", "match" })
            {
                bool want = key == "intercept" || key == "match" ? againstTheLock ?? live : live;
                Assert.AreEqual(want, hud.GetHelmOpsButtonInteractableForTests(key), key);
            }
            if (live)
                StringAssert.DoesNotContain("GUIDANCE", hud.HelmStatusSnapshot);
            else
                StringAssert.Contains(reason, hud.HelmStatusSnapshot);
        }

        /// <summary>The bridge of a helmsman, with the server's answer for `intercept` and `match` (Q-53-15).</summary>
        private static string Bridge(string guidance, string blocked)
        {
            string can = blocked == null ? "true" : "false";
            string why = blocked == null ? "null" : @"""" + blocked + @"""";
            return @"""bridge"": { ""seat"": ""helm"", ""assigned"": true, ""guidance"": """ + guidance + @""", ""autopilot"": null,
                ""can_intercept"": " + can + @", ""intercept_blocked_text"": " + why + @", ""can_match"": " + can + @", ""match_blocked_text"": " + why + " }";
        }

        /// <summary>The frame says what the ship does, to all the crew and after a reconnect. No line of text does.</summary>
        [Test]
        public void B007_TheGuidanceButtonsFollowTheModeOfTheCockpitFrame()
        {
            var coord = _root.AddComponent<TacSimGameCoordinator>();
            coord.EnsureSubsystems();
            var onPanel = typeof(TacSimGameCoordinator).GetMethod("HandleServerPanelUpdated", BindingFlags.Instance | BindingFlags.NonPublic);
            void Cockpit(string mode, string blocked = "No.") => onPanel.Invoke(coord, new object[]
            {
                "space.cockpit",
                JsonNode.Parse(@"{ ""seated"": true, ""hull_pct"": 90, ""delta_v_mps"": 500, ""mode"": """ + mode + @""", " + Bridge("manual", blocked) + " }")
                    .WithOrders(mode == "free_flight" ? System.Array.Empty<(string, string)>() : new (string, string)[] { ("+helm/guidance", null) })
            });
            string Decouple() => coord.Hud.Overlays.SpaceDecoupleButtonLabelSnapshot;

            Cockpit("passage");
            AssertGuidance(coord.Hud, false, "DECOUPLE FOR GUIDANCE");
            coord.SimulateServerSystemLineForTests("Ship is already decoupled in free flight.");
            AssertGuidance(coord.Hud, false, "DECOUPLE FOR GUIDANCE");
            Cockpit("free_flight", null);
            AssertGuidance(coord.Hud, true, null);
            Assert.AreEqual("DECOUPLED", Decouple());
            coord.SimulateServerSystemLineForTests("Autopilot engaged for Ceres Freeport (`ceres`): burn 12 t reaction mass, 3 crew-days, transit 450s (0.5 IC days).");
            AssertGuidance(coord.Hud, true, null);
            Cockpit("cluster");
            AssertGuidance(coord.Hud, false, "NO GUIDANCE AT CLUSTER");
            Cockpit("bubble", "Guidance needs a locked contact.");
            AssertGuidance(coord.Hud, false, " | Guidance needs a locked contact.");
            Cockpit("bubble", null);
            AssertGuidance(coord.Hud, false, string.Empty, againstTheLock: true);
            StringAssert.DoesNotContain("Guidance", coord.Hud.HelmStatusSnapshot);
            Cockpit("free_flight", null);
            Cockpit("docked");
            AssertGuidance(coord.Hud, false, string.Empty);
            Assert.AreEqual("DECOUPLE", Decouple());
        }

        [Test]
        public void B007_TheAdviceBesideTheLockSendsItsOrderWhenTheFrameOpensIt()
        {
            var space = SpaceFight("combat");
            var hud = BuildHud(null, space);
            var sent = new List<string>();
            hud.Overlays.OnCommandRequested += sent.Add;
            hud.Overlays.SetHelmSeatedVisible(true);
            hud.Overlays.RefreshSpaceFireCard();
            StringAssert.Contains("PAST REACH", hud.Overlays.SpaceLockSummaryText);
            StringAssert.Contains("OPENING", hud.Overlays.SpaceLockSummaryText);
            Assert.AreEqual("INTERCEPT", hud.Overlays.SpaceAdvisoryButtonLabelSnapshot);
            Assert.IsFalse(hud.Overlays.ClickSpaceAdvisoryActionForTests(), "The frame has not opened it");
            CollectionAssert.IsEmpty(sent);

            string Frame(string guidance) => @"{ ""seated"": true, ""mode"": ""bubble"", ""hull_pct"": 90, ""delta_v_mps"": 500, ""emcon"": ""combat"", "
                + Bridge(guidance, null) + @", ""fire"": { ""lock_id"": ""raider"", ""lock"": { ""id"": ""raider"", ""label"": ""Raider"", ""range_m"": 12000, ""facet"": ""front"" }, ""mounts"": [] } }";
            space.ApplyCockpitWithOrders(JsonNode.Parse(Frame("intercept")).WithOrders(("+helm/guidance", null)));
            hud.Overlays.RefreshSpaceFireCard();
            Assert.AreEqual("intercept", space.GuidanceMode);
            Assert.IsTrue(hud.Overlays.ClickSpaceAdvisoryActionForTests());
            // The raider now flies at the ship.
            space.ApplyHolotankFeed(JsonNode.Parse(@"{ ""range_km"": 100, ""contacts"": [
                { ""id"": ""self"", ""you"": true, ""x_km"": 0, ""y_km"": 0, ""z_km"": 0, ""vx_kms"": 0, ""vy_kms"": 0, ""vz_kms"": 0 },
                { ""id"": ""raider"", ""relation"": ""hostile"", ""locked"": true, ""x_km"": 12, ""y_km"": 0, ""z_km"": 0, ""vx_kms"": -0.3, ""vy_kms"": 0, ""vz_kms"": 0 } ] }"));
            hud.Overlays.RefreshSpaceFireCard();
            Assert.AreEqual("MATCH VEL", hud.Overlays.SpaceAdvisoryButtonLabelSnapshot);
            Assert.IsTrue(hud.Overlays.ClickSpaceAdvisoryActionForTests());
            CollectionAssert.AreEqual(new[] { "+helm/guidance intercept", "+helm/guidance match" }, sent);

            hud.UpdateHelmStatus(space.ThrottlePermille, space.EmconPosture, space);
            AssertGuidance(hud, false, string.Empty, againstTheLock: true);

            // She coasts, and the order against her lock can still be ended with the thrust.
            foreach (var (guidance, live) in new[] { ("intercept", true), ("match", true), ("manual", false) })
            {
                space.ApplyCockpitWithOrders(JsonNode.Parse(Frame(guidance).Replace(@"""hull_pct""", @"""thrust_permille"": 0, ""hull_pct""")));
                hud.UpdateHelmStatus(space.ThrottlePermille, space.EmconPosture, space);
                hud.Overlays.RefreshSpaceFireCard();
                Assert.AreEqual(live, hud.GetHelmOpsButtonInteractableForTests("0%"), guidance);
                Assert.AreEqual(live, OverlayButton(hud.Overlays, "_spaceManeuverCutThrustBtn").interactable, guidance);
            }
        }

        [Test]
        public void B315_AnImmobilizedHullOffersNoHeadingOrFlankButton()
        {
            var arena = _root.AddComponent<OocArenaController>();
            var hud = BuildHud(arena, null);
            var sent = new List<string>();
            arena.OnLiveCockpitVerbRequested += sent.Add;
            void Frame(bool immobile)
            {
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(LockFrame("B1", "hostile")
                    .Replace(@"""heat"": 0", @"""immobile"": " + (immobile ? "true" : "false") + @", ""heat"": 0")));
                hud.Overlays.RefreshArenaHud();
            }
            foreach (string field in new[] { "_mobHdgNBtn", "_mobHdgEBtn", "_mobHdgSBtn", "_mobHdgWBtn", "_mobFlkLBtn", "_mobFlkRBtn", "_mobBreakBtn", "_mobAngleBtn", "_targetFaceBtn" })
            {
                Frame(immobile: false);
                Assert.IsTrue(OverlayButton(hud.Overlays, field).interactable, field);
                Frame(immobile: true);
                Assert.IsFalse(OverlayButton(hud.Overlays, field).interactable, field);
                sent.Clear();
                OverlayButton(hud.Overlays, field).onClick.Invoke();
                CollectionAssert.IsEmpty(sent, field);
            }
        }

        [Test]
        public void B320_AnAbortNeverReachesTheNextDockingRun()
        {
            var coord = _root.AddComponent<TacSimGameCoordinator>();
            coord.EnsureSubsystems();
            var space = coord.SpaceStage;
            JsonNode Run(int n) => JsonNode.Parse(WebFixture("space", "space_docking.json").Replace("dock.412.1", "dock.412." + n));
            void Hud()
            {
                coord.Hud.UpdateHelmStatus(space.ThrottlePermille, space.EmconPosture, space);
                coord.Hud.UpdateDockingHud(space.ActiveDockingSession, space.GuidanceAssistEnabled);
            }

            // Pressed at the last moment of a run: the next one starts clean.
            space.StartDockingWithOrders(Run(1));
            Hud();
            Assert.IsTrue(coord.Hud.GetDockingButtonInteractableForTests("abort"));
            Assert.IsTrue(space.TriggerDockingAbort());
            Assert.IsTrue(space.TriggerDockingDampenerToggle());
            space.StartDockingWithOrders(JsonNode.Parse(@"{ ""closed"": true, ""outcome"": ""clamped"" }"));
            space.StartDockingWithOrders(Run(2));
            Assert.IsFalse(space.HasPendingDockingAbort);
            Assert.IsFalse(space.HasPendingDampenerToggle);

            // While the server checks the tape there is nothing to abort.
            typeof(SpaceFlightController).GetField("_tapeSubmittedAwaitingServer", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(space, true);
            Hud();
            Assert.IsFalse(coord.Hud.GetDockingButtonInteractableForTests("abort"));
            Assert.IsFalse(space.TriggerDockingAbort());
            Assert.IsFalse(space.ProcessDockingHotkeys(keyXDown: false, keyBackspaceDown: true));
            Assert.IsFalse(space.HasPendingDockingAbort);
            space.StartDockingWithOrders(Run(3));
            Hud();
            Assert.IsTrue(coord.Hud.GetDockingButtonInteractableForTests("abort"));
        }

        /// <summary>The palette's rows at the helm, for a query.</summary>
        private static List<string> HelmPalette(TacSimHudController hud, string query)
        {
            hud.CommandPalette.SetActiveStage(TacSimActiveStage.ShipHelmSeated);
            hud.CommandPalette.SetOpen(false);
            hud.CommandPalette.SetOpen(true);
            hud.CommandPalette.SetQuery(query);
            return hud.CommandPalette.GetFilteredSubtitlesSnapshot();
        }

        [Test]
        public void B314_TabInAMiningClusterOrdersNoBurnForARock()
        {
            var coord = _root.AddComponent<TacSimGameCoordinator>();
            coord.EnsureSubsystems();
            var space = coord.SpaceStage;
            coord.Player.IsSeatedAtHelm = true;
            coord.SyncStageDirectorForTests(isAboardShip: true);
            var sent = new List<string>();
            coord.OnCommandDispatched += sent.Add;
            string cluster = WebFixture("space", "space_cluster_holotank.json");
            space.ApplyHolotankFeed(JsonNode.Parse(cluster));
            space.ApplyCockpitWithOrders(JsonNode.Parse(
                WebFixture("space", "space_cluster_cockpit.json").Replace(@"""matched_rock"": null", @"""matched_rock"": ""A""")));
            Assert.IsTrue(space.IsVelocityMatchedToRock("A"));

            sent.Clear();
            coord.CycleTargetForTest(1);
            coord.CycleTargetForTest(-1);
            Assert.IsEmpty(sent, "A burn for another rock costs 12 m/s and drops the match");

            space.ApplyHolotankFeed(JsonNode.Parse(cluster.Replace(@"""contacts"": [", @"""contacts"": [ { ""id"": ""raider_b314"", ""kind"": ""ship"", ""x_km"": 15, ""y_km"": 0, ""z_km"": 0 },")));
            coord.CycleTargetForTest(1);
            Assert.IsEmpty(sent);
            Assert.AreEqual(TacSimSpaceOrders.NoSuchOrder, coord.Hud.FloatingCallouts.LastShownText, "A cluster takes no lock");
            space.AllowOrders();
            coord.CycleTargetForTest(1);
            CollectionAssert.AreEqual(new[] { "+tac/lock raider_b314" }, sent);
        }

        [Test]
        public void B321_NoApproachIsOfferedToTheRockThatIsMatchedAlready()
        {
            var coord = _root.AddComponent<TacSimGameCoordinator>();
            coord.EnsureSubsystems();
            var space = coord.SpaceStage;
            space.ApplyHolotankFeed(JsonNode.Parse(WebFixture("space", "space_cluster_holotank.json")));
            void Matched(string rock) => space.ApplyCockpitWithOrders(JsonNode.Parse(
                WebFixture("space", "space_cluster_cockpit.json").Replace(@"""matched_rock"": null", @"""matched_rock"": " + rock)));

            Matched("null");
            CollectionAssert.Contains(HelmPalette(coord.Hud, "approach"), "+helm/approach A");
            Matched(@"""A""");
            Assert.IsTrue(space.IsVelocityMatchedToRock("A"));
            CollectionAssert.DoesNotContain(HelmPalette(coord.Hud, "approach"), "+helm/approach A");
            CollectionAssert.Contains(HelmPalette(coord.Hud, "approach"), "+helm/approach B");

            coord.Hud.FloatingCallouts.ResetSessionState();
            Assert.IsTrue(space.TryHandleOrbital3DClick("A"));
            Assert.AreEqual("ALREADY MATCHED TO ROCK A", coord.Hud.FloatingCallouts.LastShownText);
            coord.Hud.FloatingCallouts.ResetSessionState();
            Assert.IsTrue(space.TryHandleOrbital3DClick("B"));
            Assert.AreNotEqual("ALREADY MATCHED TO ROCK B", coord.Hud.FloatingCallouts.LastShownText);

            // The directory's own APPROACH button.
            var directory = coord.Hud.OpsDirectory;
            var sent = new List<string>();
            directory.OnCommandRequested += sent.Add;
            int Row(string label)
            {
                directory.UpdateLiveRoom(null, TacSimActiveStage.ShipHelmSeated);
                directory.SetOpen(true);
                return Enumerable.Range(0, directory.VisibleDirectoryRowCount).First(i => directory.GetDirectoryRowLabel(i).Contains(label));
            }
            Matched(@"""A""");
            Assert.IsFalse(directory.TriggerDirectoryRowAction(Row("ROCK A")));
            Assert.IsTrue(directory.TriggerDirectoryRowAction(Row("ROCK B")));
            CollectionAssert.AreEqual(new[] { "+helm/approach B" }, sent);
            Matched("null");
            Assert.IsTrue(directory.TriggerDirectoryRowAction(Row("ROCK A")));
            CollectionAssert.AreEqual(new[] { "+helm/approach B", "+helm/approach A" }, sent);
            // The match can come while the list is open.
            int drawn = Row("ROCK A");
            Matched(@"""A""");
            directory.TriggerDirectoryRowAction(drawn);
            Assert.AreEqual(2, sent.Count);
        }

        [Test]
        public void B324_TheChartForgetsAWreckWhenThePilotGoesAshore()
        {
            var coord = _root.AddComponent<TacSimGameCoordinator>();
            coord.EnsureSubsystems();
            var space = coord.SpaceStage;
            string Chart()
            {
                // The chart asks for its frame each time it opens.
                coord.Hud.SolarMap.ApplyChartFrame(TacSimSolarChartFrame.FromJson(JsonNode.Parse(WebFixture("chart", "sky_chart.json"))));
                return coord.Hud.SolarMap.DepartButtonLabelSnapshot;
            }
            void Wrecked()
            {
                space.ApplyCockpitWithOrders(JsonNode.Parse(@"{ ""seated"": true, ""hull_pct"": 0, ""disabled"": true, ""hull_status"": ""disabled"" }"));
                Assert.IsTrue(space.IsHullWrecked);
                Assert.AreEqual("HULL WRECKED", Chart());
            }

            void Bridge() => coord.SimulateServerRoomViewForTests(new MushRoomView
            {
                Id = "#10",
                Name = "Bridge",
                TacSim = new TacSimRoomAmbient { Mode = "interior", HullName = "Phoenix", RoomTemplateId = "bridge" }
            });
            var ws = (MushWsClient)typeof(TacSimGameCoordinator).GetField("_ws", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(coord);
            ws.InjectSyntheticEnvelope(MushProtocol.ParseEnvelope(@"{""seq"":1,""ts"":1,""t"":""hello"",""d"":{""server"":""t"",""panels"":[""space.cockpit""]}}"));
            ws.PumpMainThread();
            int CockpitsAsked()
            {
                int asked = 0;
                while (ws.TryDequeueOutbound(out string wire))
                    if (wire.Contains("panel_subscribe") && wire.Contains("space.cockpit")) asked++;
                return asked;
            }

            Bridge();
            CockpitsAsked();
            Wrecked();
            coord.SimulateServerRoomViewForTests(new MushRoomView
            {
                Id = "#11",
                Name = "Arrivals",
                Atlas = new AtlasRoomAmbient { Pack = "neighborhood.ceres_freeport", Entry = "room.c03_arrivals" }
            });
            Assert.IsFalse(space.IsHullWrecked, "The server sends no cockpit frame to people ashore");
            Assert.AreNotEqual("HULL WRECKED", Chart());
            Assert.AreEqual(0, CockpitsAsked());

            // The server sends none at boarding, so the client asks how the hull is. It asks once.
            Bridge();
            Assert.AreEqual(1, CockpitsAsked());
            Bridge();
            Assert.AreEqual(0, CockpitsAsked());

            Wrecked();
            space.ApplyCockpitWithOrders(JsonNode.Parse(@"{ ""active"": false }"));
            Assert.IsFalse(space.IsHullWrecked);
        }

        [Test]
        public void B325_ThePaletteListsOnlyTheSpaceOrdersOfTheShipsState()
        {
            var space = _root.AddComponent<SpaceFlightController>();
            space.BuildSpaceStage(null);
            var hud = BuildHud(null, space);
            hud.CommandPalette.BindWorldSources(null, null, null, space);
            string[] pdc = { "+tac/pdc offense", "+tac/pdc manual", "+tac/pdc point", "+tac/pdc auto" };

            space.ApplyCockpitWithOrders(JsonNode.Parse(@"{ ""seated"": true, ""hull_pct"": 90, ""delta_v_mps"": 500 }").WithOrders(("+tac/pdc", null)));
            var free = HelmPalette(hud, "");
            CollectionAssert.IsEmpty(free.Intersect(pdc));
            CollectionAssert.Contains(free, "+helm/decouple");

            space.ApplyCockpitWithOrders(JsonNode.Parse(@"{ ""seated"": true, ""mode"": ""bubble"", ""hull_pct"": 90, ""delta_v_mps"": 500, ""fire"": { ""mounts"": [] } }").WithOrders(("+helm/decouple", null)));
            var fight = HelmPalette(hud, "");
            CollectionAssert.IsSubsetOf(pdc, fight);
            CollectionAssert.DoesNotContain(fight, "+helm/decouple");
        }

        [Test]
        public void B327_ATwelveOnTwelveRosterScrollsInsideItsPanel()
        {
            var arena = _root.AddComponent<OocArenaController>();
            var hud = BuildHud(arena, null);
            hud.ReplayHud.BindArena(arena);
            string roster = string.Join(",", Enumerable.Range(0, 24).Select(i =>
                @"{ ""callsign"": """ + (i < 12 ? "R" : "B") + (i % 12 + 1) + @""", ""team"": """ + (i < 12 ? "red" : "blue") + @""" }"));
            string poses = string.Join(",", Enumerable.Range(0, 24).Select(i => $"[{10 + i}, 10, 90]"));
            arena.HandleReplayPanelFrame(JsonNode.Parse(@"{ ""schema"": { ""id"": ""arena.replay"", ""shape"": ""replay"", ""version"": 1 },
                ""match"": 510, ""arena"": ""proving_ground"", ""cell_cm"": 1000, ""width"": 64, ""height"": 64, ""end_ms"": 5000,
                ""outcome"": ""red"", ""reason"": ""elimination"", ""mode"": ""skirmish"",
                ""roster"": [" + roster + @"], ""keyframes"": [[0, [" + poses + @"]]], ""shots"": [], ""destroyed"": [] }"));
            var scroll = (ScrollRect)typeof(TacSimReplayControlsHud)
                .GetField("_rosterScroll", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(hud.ReplayHud);
            // The headless stubs lay nothing out: there, give the list its size on the card, 64 percent of 466 px less the header.
            if (scroll.viewport.rect.height <= 0f) scroll.viewport.sizeDelta = new Vector2(0f, 262f);
            float seen = scroll.viewport.rect.height;
            hud.ReplayHud.RefreshView();
            Assert.AreEqual(24, hud.ReplayHud.VisibleRosterRowCount);
            Assert.IsNotNull(scroll.viewport.GetComponent<RectMask2D>());
            Assert.Greater(scroll.content.sizeDelta.y, seen);

            // The last unit is followed: its row comes into view. A redraw leaves the list where the player scrolls it.
            arena.SelectReplayFocusUnit(23);
            hud.ReplayHud.RefreshView();
            Assert.AreEqual(scroll.content.sizeDelta.y - seen, scroll.content.anchoredPosition.y, 0.1f);
            scroll.content.anchoredPosition = new Vector2(0f, 40f);
            hud.ReplayHud.RefreshView();
            Assert.AreEqual(40f, scroll.content.anchoredPosition.y, 0.1f);
            arena.SelectReplayFocusUnit(0);
            hud.ReplayHud.RefreshView();
            Assert.AreEqual(0f, scroll.content.anchoredPosition.y, 0.1f);
        }

        [TestCase(KeyCode.Space, "fire")]
        [TestCase(KeyCode.G, "fire all")]
        public void B328_AFireKeyCountsTheReloadDownAndSaysHowLong(KeyCode key, string order)
        {
            var arena = _root.AddComponent<OocArenaController>();
            var sent = new List<string>();
            var said = new List<string>();
            arena.OnLiveCockpitVerbRequested += sent.Add;
            arena.OnFireHeldBack += said.Add;
            arena.ApplyLiveCockpitFrame(JsonNode.Parse(LockFrame("B1", "hostile").Replace(@"""ready"": true", @"""ready"": false, ""ready_in_ms"": 200")));

            arena.State.WeaponsReadAtMs -= 100;
            Assert.IsFalse(arena.HandleArenaCombatHotkey(key));
            CollectionAssert.IsEmpty(sent);
            CollectionAssert.AreEqual(new[] { "Reloading: ready in 0.1 s. Nothing was fired." }, said);

            arena.State.WeaponsReadAtMs -= 150;
            Assert.IsTrue(arena.HandleArenaCombatHotkey(key));
            CollectionAssert.AreEqual(new[] { order }, sent);
            Assert.AreEqual(1, said.Count);
        }

        [Test]
        public void B329_TheStudioKeyIsNamedAsItIs()
        {
            var hud = BuildHud(null, null);
            Assert.IsTrue(hud.GetComponentsInChildren<Text>(true).Any(t => t.text.Contains("<b>[Shift+F8]</b> Content Studio")));
            hud.CommandPalette.SetOpen(true);
            hud.CommandPalette.SetQuery("open content studio");
            Assert.AreEqual("Open Content Studio [Shift+F8]", hud.CommandPalette.SelectedEntryTitle);
        }

        [Test]
        public void B464_ANeutralShipIsHailedFromTheOverviewAndNotFiredOn()
        {
            var space = _root.AddComponent<SpaceFlightController>();
            space.BuildSpaceStage(null);
            var hud = BuildHud(null, space);
            var overview = hud.TacticalOverview;
            overview.BindControllers(space, null, null);
            var hailed = new List<string>();
            var fired = new List<string>();
            overview.OnSpaceFriendlyHailClicked += hailed.Add;
            overview.OnSpaceRowSecondaryAct += (id, _) => fired.Add(id);
            void Contact(string id, string relation)
            {
                space.ApplyHolotankFeed(JsonNode.Parse(@"{ ""range_km"": 100, ""contacts"": [
                    { ""id"": ""self"", ""you"": true, ""x_km"": 0, ""y_km"": 0, ""z_km"": 0 },
                    { ""id"": """ + id + @""", ""kind"": ""ship"", ""locked"": true, ""relation"": """ + relation + @""", ""x_km"": 20, ""y_km"": 0, ""z_km"": 0 } ] }"));
                space.ApplyCockpitWithOrders(JsonNode.Parse(@"{ ""seated"": true, ""hull_pct"": 90, ""delta_v_mps"": 500,
                    ""fire"": { ""mounts"": [{ ""id"": ""laser_1"", ""family"": ""laser"", ""state"": ""ready"", ""ready_in_ms"": 0, ""mode"": ""offense"" }] } }"));
                overview.SyncOverview(TacSimActiveStage.ShipHelmSeated, false, forceImmediate: true);
            }

            Contact("hauler", "neutral");
            Assert.AreEqual("HAIL", overview.GetRowActionLabelForTests(0));
            overview.ClickRowSecondaryByIndex(0);
            CollectionAssert.AreEqual(new[] { "hauler" }, hailed);
            CollectionAssert.IsEmpty(fired);

            Contact("raider", "hostile");
            Assert.AreEqual("BEAM", overview.GetRowActionLabelForTests(0));
            overview.ClickRowSecondaryByIndex(0);
            CollectionAssert.AreEqual(new[] { "raider" }, fired);
        }

        [Test]
        public void B465_TheTypedLineIsSentAndNoEntryThatOnlySpellsIt()
        {
            var hud = BuildHud(null, null);
            var palette = hud.CommandPalette;
            var sent = new List<string>();
            palette.OnCommandRequested += sent.Add;
            const string History = "Simulator Match History (Replay IDs)";
            void Type(string line)
            {
                palette.SetOpen(true);
                palette.SetQuery(line);
            }

            Type("north");
            CollectionAssert.DoesNotContain(palette.GetFilteredTitlesSnapshot(), History);
            Assert.AreEqual("Send as typed: north", palette.SelectedEntryTitle);
            Assert.IsTrue(palette.ExecuteSelected());
            CollectionAssert.AreEqual(new[] { "north" }, sent);

            // An entry that holds the words comes first. The typed line is the last row in sight, however many match.
            Type("a");
            Assert.Greater(palette.FilteredMatchCount, 10);
            Assert.AreEqual("Send as typed: a", palette.GetFilteredTitlesSnapshot()[9]);
            Type("simulator match history");
            Assert.AreEqual(History, palette.SelectedEntryTitle);
            CollectionAssert.Contains(palette.GetFilteredTitlesSnapshot(), "Send as typed: simulator match history");
        }

        /// <summary>The arena as a pilot has it: the ground, then the frame that a real server wrote.</summary>
        private OocArenaController LiveArena()
        {
            // The HUD and the arena each clear the children of their own object.
            var go = new GameObject("Arena");
            go.transform.SetParent(_root.transform, false);
            var arena = go.AddComponent<OocArenaController>();
            arena.BuildArenaTerrain(TacSimAssetCatalog.LoadOrDefault(), TacSimTerrainDecoder.LoadStaticArena("proving_ground"));
            arena.ApplyLiveCockpitFrame(JsonNode.Parse(ServerCockpitFrame()));
            return arena;
        }

        [Test]
        public void B467_AReplayStartsWithNoneOfTheLiveContacts()
        {
            var arena = LiveArena();
            var rigs = new List<Transform>();
            foreach (var contact in arena.State.Contacts)
            {
                Assert.IsTrue(arena.TryGetContactRig(contact.Designator, out var rig), contact.Designator);
                rigs.Add(rig.Root.transform);
            }
            Assert.Greater(rigs.Count, 1);
            CollectionAssert.IsSubsetOf(rigs, _root.GetComponentsInChildren<Transform>(true));
            arena.ExitArena();
            foreach (var contact in arena.State.Contacts)
                Assert.IsFalse(arena.TryGetContactRig(contact.Designator, out _), contact.Designator);
            CollectionAssert.IsEmpty(_root.GetComponentsInChildren<Transform>(true).Intersect(rigs), "The vehicles must be gone from the scene");
        }

        [Test]
        public void B468_AMatchWithNoObjectiveHasNoCaptureZone()
        {
            var arena = LiveArena();
            Assert.AreEqual("skirmish", arena.State.Mode);
            Assert.IsFalse(_root.GetComponentsInChildren<Transform>(true).Any(t => t.name == "HoldCaptureZone"));
            Assert.IsFalse(arena.IsDynamicObjectiveRingVisible);
            Assert.IsFalse(arena.TryGetActiveObjectiveWorldPos(out _, out _));
            Assert.IsFalse(arena.TryGetActiveObjectiveBearingDeg(out _, out _, out _));

            var sent = new List<string>();
            arena.OnLiveCockpitVerbRequested += sent.Add;
            var spots = arena.TerrainGrid.KeySpots;
            arena.ExecuteCockpitAction("order all advance");
            var last = spots[spots.Count - 1];
            arena.ApplyLiveCockpitFrame(JsonNode.Parse(ServerCockpitFrame().Replace(@"""objective"": null",
                $@"""objective"": {{ ""cell"": [{last.CellX}, {last.CellY}], ""letter"": ""{last.Letter}"", ""radius_cells"": 6 }}")));
            arena.ExecuteCockpitAction("order all advance");
            CollectionAssert.AreEqual(new[] { "order all advance " + spots[0].Letter, "order all advance " + last.Letter }, sent);
            Assert.IsTrue(arena.TryGetActiveObjectiveWorldPos(out _, out string letter));
            Assert.AreEqual(last.Letter, letter);
        }

        [Test]
        public void B468_AReplayOfAHoldMatchShowsTheZoneThatDecidedIt()
        {
            var arena = _root.AddComponent<OocArenaController>();
            var hud = BuildHud(arena, null);
            hud.Minimap.BindWorldSources(null, null, null, null, arena);
            void Watch(string mode)
            {
                arena.HandleReplayPanelFrame(JsonNode.Parse(WebFixture("replay", "replay.json")
                    .Replace(@"""fixture_yard""", @"""tacsim.arena.proving_ground""").Replace(@"""mode"": ""skirmish""", $@"""mode"": ""{mode}""")));
                Assert.AreEqual(mode, arena.ActiveReplayDoc.Mode);
            }
            void Shows(bool zone)
            {
                hud.Minimap.SyncMinimap(TacSimActiveStage.SimulatorArena, Vector3.zero, 0f, rightCornerOccupied: true, forceRedraw: true);
                Assert.AreEqual(zone, hud.Minimap.LastArenaMinimapHasObjective);
                Assert.AreEqual(zone, arena.IsDynamicObjectiveRingVisible);
            }

            Watch("skirmish");
            Shows(false);
            Watch("hold");
            Shows(true);
            Assert.AreEqual("The Crossroads", arena.ActiveReplayDoc.HoldSpot.Name);
            Assert.AreEqual(6, arena.ActiveReplayDoc.HoldRadiusCells);
            // The match's own ground comes after the tape, and the beacons are built again.
            arena.ApplyLiveArenaMap(JsonNode.Parse(WebFixture("cockpit", "arena_map.json")
                .Replace(@"""width"": 96", @"""width"": 256").Replace(@"""height"": 64", @"""height"": 256")));
            Assert.AreEqual(256, arena.TerrainGrid.Width);
            Assert.IsNull(arena.TerrainGrid.HoldSpot, "The map names no zone");
            Shows(true);
            Watch("skirmish");
            Shows(false);
        }

        [Test]
        public void B468_StaffWhoWatchARunningHoldMatchSeeItsZone()
        {
            var arena = _root.AddComponent<OocArenaController>();
            var hud = BuildHud(arena, null);
            hud.Minimap.BindWorldSources(null, null, null, null, arena);
            void Shows(string objective, bool zone)
            {
                arena.HandleObserverPanelFrame(JsonNode.Parse(
                    @"{ ""match"": 77, ""now_ms"": 18000, ""tempo"": ""brisk"", ""cell_cm"": 1000, ""width"": 256, ""height"": 256, ""in_flight"": 0, " +
                    objective + @"""units"": [[""RA"", ""R"", 12, 14, 90, 501, ""p""]] }"));
                Assert.IsTrue(arena.IsLiveObserverActive);
                hud.Minimap.SyncMinimap(TacSimActiveStage.SimulatorArena, Vector3.zero, 0f, rightCornerOccupied: true, forceRedraw: true);
                Assert.AreEqual(zone, hud.Minimap.LastArenaMinimapHasObjective);
                Assert.AreEqual(zone, arena.IsDynamicObjectiveRingVisible);
            }

            Shows(@"""objective"": null, ", false);
            Shows(@"""objective"": { ""cell"": [128, 96], ""letter"": ""B"", ""radius_cells"": 6 }, ", true);
            var spot = arena.ActiveReplayDoc.HoldSpot;
            Assert.AreEqual(("B", 128, 96, 6), (spot.Letter, spot.CellX, spot.CellY, arena.ActiveReplayDoc.HoldRadiusCells));
            Shows(string.Empty, false);
        }

        [Test]
        public void B468_AReplayOfTheHoldMatchJustPlayedStartsWithANeutralZone()
        {
            var hud = BuildHud(null, null);
            var arena = LiveArena();
            hud.Minimap.BindWorldSources(null, null, null, null, arena);
            void ZoneIs(string owner)
            {
                var zone = _root.GetComponentsInChildren<Transform>(true).Single(t => t.name == "DynamicObjectiveZone");
                foreach (var part in zone.GetComponentsInChildren<MeshRenderer>(true).Where(r => r.name.StartsWith("Objective")))
                    StringAssert.EndsWith("_" + owner, part.sharedMaterial.name, part.name);
                hud.Minimap.SyncMinimap(TacSimActiveStage.SimulatorArena, Vector3.zero, 0f, rightCornerOccupied: true, forceRedraw: true);
                Assert.IsTrue(arena.IsDynamicObjectiveRingVisible);
                Assert.AreEqual(owner, hud.Minimap.LastArenaMinimapHoldOwner);
            }
            Color LabelColor() => _root.GetComponentsInChildren<TMPro.TextMeshPro>(true).Single(t => t.text.Contains("HOLD ZONE")).color;

            var blue = arena.State.Contacts.Single(c => c.Party == "B");
            arena.ApplyLiveCockpitFrame(JsonNode.Parse(ServerCockpitFrame().Replace(@"""objective"": null",
                $@"""objective"": {{ ""cell"": [{blue.CellX}, {blue.CellY}], ""letter"": ""B"", ""radius_cells"": 1 }}")));
            arena.SyncArenaTacticalVisuals();
            ZoneIs("BLUE");
            Color blueLabel = LabelColor();

            arena.ExitArena();
            arena.OnRequestArenaMapSubscribe += () => Assert.Fail("The ground of this match is there already");
            arena.HandleReplayPanelFrame(JsonNode.Parse(WebFixture("replay", "replay.json")
                .Replace(@"""fixture_yard""", @"""tacsim.arena.proving_ground""").Replace(@"""mode"": ""skirmish""", @"""mode"": ""hold""")));
            Assert.AreEqual(arena.State.MatchId, arena.ActiveReplayDoc.MatchId);
            ZoneIs("NEUTRAL");
            Assert.AreNotEqual(blueLabel, LabelColor());
        }
    }
}
