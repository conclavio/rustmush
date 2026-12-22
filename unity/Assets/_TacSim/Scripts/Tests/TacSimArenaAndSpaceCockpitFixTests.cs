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
            var sent = new List<string>();
            hud.OnCommandSubmitted += sent.Add;
            hud.ShowDetailModal("CLERK", "Yes?", npcName: "Clerk");
            Assert.IsTrue(FocusedAfterEnter(hud, "_npcSayInput", "hello"));
            hud.ShowDetailModal("CO-OP", "Enter name:", commandPrefix: "+coop/enroll");
            Assert.IsTrue(FocusedAfterEnter(hud, "_npcSayInput", "Kestrel"));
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
            space.ApplyCockpitFeed(JsonNode.Parse(@"{ ""seated"": true, ""hull_pct"": 90, ""delta_v_mps"": 500, ""thrust_permille"": 100,
                ""yaw_deg"": 90, ""pitch_deg"": 0, ""emcon"": """ + emcon + @""",
                ""fire"": { ""lock_id"": ""raider"", ""lock"": { ""id"": ""raider"", ""label"": ""Raider"", ""range_m"": 20000, ""facet"": ""front"" },
                    ""mounts"": [{ ""id"": ""laser_1"", ""family"": ""laser"", ""state"": ""past_reach"", ""ready_in_ms"": 0, ""mode"": ""offense"" }] } }"));
            Assert.IsTrue(space.IsInActiveSpaceBubble());
            return space;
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
                space.ApplyCockpitFeed(JsonNode.Parse(@"{ ""seated"": true, ""hull_pct"": 90, ""delta_v_mps"": 500, ""crits"": [""drive""],
                    ""yaw_deg"": " + row.Int("yaw_deg", 0) + @", ""pitch_deg"": " + row.Int("pitch_deg", 0)
                    + (free ? " }" : @", ""fire"": { ""mounts"": [] } }")));
                if (free)
                    hud.Overlays.ObserveSpaceSysLine("Decoupled from corridor leg `ceres -> stickney` into 3D heliocentric free flight.");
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
            CollectionAssert.AreEqual(new[] { "+helm/thrust 500,-1000,0,0", "+helm/thrust 500,0,0,1000", "+helm/thrust 500,-1000,0,0" }, sent);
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
            space.ApplyCockpitFeed(JsonNode.Parse(@"{ ""active"": false }"));
            space.ApplyHolotankFeed(JsonNode.Parse(@"{ ""refused"": true }"));
            space.ApplyCockpitFeed(JsonNode.Parse(@"{ ""seated"": true, ""hull_pct"": 90, ""delta_v_mps"": 500, ""crits"": [""drive""] }"));
            Assert.IsFalse(space.IsInActiveSpaceBubble());
            hud.Overlays.ObserveSpaceSysLine("Decoupled from corridor leg `ceres -> stickney` into 3D heliocentric free flight.");
            CollectionAssert.IsSubsetOf(new[] { "BURN +5", "BRK -5" }, Labels());
        }

        /// <summary>The web client's cockpitTwins.test.ts reads the same table.</summary>
        [TestCase(true)]
        [TestCase(false)]
        public void B116_TheCustomsBannerFollowsTheLinesThatTheServerPrints(bool asNarration)
        {
            var coord = _root.AddComponent<TacSimGameCoordinator>();
            coord.EnsureSubsystems();
            void Hear(string line)
            {
                if (asNarration) coord.SimulateServerNarrativeForTests(new MushNarrativeEvent { Kind = "emit", Text = line, RichMarkup = line });
                else coord.SimulateServerSystemLineForTests(line);
            }
            var rows = JsonNode.Parse(WebFixture("space", "picket_lines.json"));
            string hail = null, granted = null;
            for (int i = 0; i < rows.Count; i++)
            {
                string text = rows[i].Str("line", "");
                if (hail == null && text.StartsWith("[RADIO")) hail = text;
                if (granted == null && text.EndsWith("customs clearance granted.")) granted = text;
            }
            for (int i = 0; i < rows.Count; i++)
            {
                string line = rows[i].Str("line", ""), banner = rows[i].Str("banner", "");
                foreach (bool before in new[] { true, false })
                {
                    Hear(before ? hail : granted);
                    Assert.AreEqual(before, coord.Hud.Overlays.IsSpacePicketAlertVisible);
                    Hear(line);
                    Assert.AreEqual(banner == "up" || (banner != "down" && before), coord.Hud.Overlays.IsSpacePicketAlertVisible, line);
                }
                Assert.AreEqual(banner != "none", TacSimSpaceCombatTactics.TryParseSpaceCombatEvent(line, out var ev), line);
                if (line.StartsWith("[SPACE] Drive")) Assert.AreEqual("CONTACT", ev.Tag);
            }
        }

        [Test]
        public void B116_TheBannerIsNotRaisedByWhatAPlayerSays_AndOneLineHeardTwiceIsOneRow()
        {
            var coord = _root.AddComponent<TacSimGameCoordinator>();
            coord.EnsureSubsystems();
            const string hail = "[RADIO +0.020s light-lag (6000 m)] Republic Customs Corvette: \"Heave-to under 10 m/s";
            coord.SimulateServerNarrativeForTests(new MushNarrativeEvent { Kind = "emit", Actor = new MushObjRef { Id = "#9", Name = "Kestrel" }, Text = hail });
            Assert.IsFalse(coord.Hud.Overlays.IsSpacePicketAlertVisible);
            coord.SimulateServerNarrativeForTests(new MushNarrativeEvent { Kind = "emit", Text = hail });
            coord.SimulateServerSystemLineForTests(hail);
            Assert.IsTrue(coord.Hud.Overlays.IsSpacePicketAlertVisible);
            Assert.AreEqual("ALL (1)", coord.Hud.Overlays.GetSpaceLogFilterLabelForTests(0));
        }

        [Test]
        public void B116_TheBannersOwnButtonsLeaveItUpUntilTheServerAnswers()
        {
            var coord = _root.AddComponent<TacSimGameCoordinator>();
            coord.EnsureSubsystems();
            var overlays = coord.Hud.Overlays;
            var sent = new List<string>();
            overlays.OnCommandRequested += sent.Add;
            void Click(string field) => ((Button)typeof(TacSimMissionOverlays)
                .GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(overlays)).onClick.Invoke();
            coord.SimulateServerNarrativeForTests(new MushNarrativeEvent { Kind = "emit", Text = "[RADIO +0.020s light-lag (6000 m)] Republic Customs Corvette: \"Heave-to under 10 m/s" });
            Click("_spacePicketSubmitBtn");
            coord.SimulateServerSystemLineForTests("You hold no bridge station on this ship.");
            Assert.IsTrue(overlays.IsSpacePicketAlertVisible, "A refused submit clears nothing");
            Click("_spacePicketRunBtn");
            Click("_spacePicketRunBtn");
            Assert.IsTrue(overlays.IsSpacePicketAlertVisible, "The ship has run only when the server says so");
            coord.SimulateServerSystemLineForTests("[PICKET] You refuse inspection. Republic Customs Corvette `customs_1` is logging the run.");
            Assert.IsFalse(overlays.IsSpacePicketAlertVisible);
            CollectionAssert.AreEqual(new[] { "+helm/submit", "+helm/run" }, sent);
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
        public void B117_TheTallyCountsOnlyWhatTheCrewFired()
        {
            var coord = _root.AddComponent<TacSimGameCoordinator>();
            coord.EnsureSubsystems();
            foreach (string line in new[]
            {
                "PDC auto-intercept disabled.",
                "PDC auto-intercept enabled.",
                "Braking approach ordered toward disabled derelict `hulk_7`.",
                "Laser battery fired on `raider` (1 combat event(s)).",
                "    point-defense rounds, boxed: 0 t"
            })
                coord.SimulateServerSystemLineForTests(line);
            StringAssert.EndsWith(" 1 FIRED", coord.Hud.Overlays.SpaceCombatTallySnapshot);
            Assert.AreEqual("LASER BATTERY FIRED", coord.Hud.FloatingCallouts.LastShownText, "The gauges page is no intercept");
            Assert.IsTrue(coord.Hud.Overlays.ClickCopySpaceLogForTests());
            StringAssert.StartsWith("Naval Engagement · 1 Fired | ", coord.Hud.Overlays.LastCopiedSpaceEngagementLog);
        }

        private static void AssertGuidance(TacSimHudController hud, bool live, string reason)
        {
            foreach (string key in new[] { "prograde", "retro", "intercept", "match" })
                Assert.AreEqual(live, hud.GetHelmOpsButtonInteractableForTests(key), key);
            if (live)
                StringAssert.DoesNotContain("GUIDANCE", hud.HelmStatusSnapshot);
            else
                StringAssert.Contains(reason, hud.HelmStatusSnapshot);
        }

        [Test]
        public void B007_TheGuidanceButtonsFollowFreeFlight()
        {
            var coord = _root.AddComponent<TacSimGameCoordinator>();
            coord.EnsureSubsystems();
            var space = coord.SpaceStage;
            void Cockpit(string more)
            {
                space.ApplyCockpitFeed(JsonNode.Parse(@"{ ""seated"": true, ""hull_pct"": 90, ""delta_v_mps"": 500" + more + " }"));
                coord.Hud.UpdateHelmStatus(space.ThrottlePermille, space.EmconPosture, space);
            }

            Cockpit("");
            AssertGuidance(coord.Hud, false, "DECOUPLE FOR GUIDANCE");
            coord.SimulateServerSystemLineForTests("Decoupled from corridor leg `ceres -> stickney` into 3D heliocentric free flight at pos=(0, 0, 0) km.");
            AssertGuidance(coord.Hud, true, null);
            coord.SimulateServerSystemLineForTests("Autopilot engaged for Ceres Freeport (`ceres`): burn 12 t reaction mass, 3 crew-days, transit 450s (0.5 IC days).");
            AssertGuidance(coord.Hud, false, "DECOUPLE FOR GUIDANCE");
            coord.SimulateServerSystemLineForTests("Autopilot engaged for orbital cluster Kirkwood (`kirkwood`): burn 12 t reaction mass, 3 crew-days, transit 450s (0.5 IC days).");
            AssertGuidance(coord.Hud, true, null);
            Cockpit(@", ""mining"": { ""cluster"": ""kirkwood"" }");
            AssertGuidance(coord.Hud, false, "NO GUIDANCE AT CLUSTER");
            // A client that came back after a reconnect asks to decouple and is told that the ship already flies free.
            coord.Hud.Overlays.ResetSessionState();
            Cockpit("");
            AssertGuidance(coord.Hud, false, "DECOUPLE FOR GUIDANCE");
            coord.SimulateServerSystemLineForTests("Ship is already decoupled in free flight.");
            AssertGuidance(coord.Hud, true, null);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void B007_ADockByHandEndsFreeFlight(bool ownDock)
        {
            var coord = _root.AddComponent<TacSimGameCoordinator>();
            coord.EnsureSubsystems();
            var space = coord.SpaceStage;
            void Cockpit()
            {
                space.ApplyCockpitFeed(JsonNode.Parse(@"{ ""seated"": true, ""hull_pct"": 90, ""delta_v_mps"": 500 }"));
                coord.Hud.UpdateHelmStatus(space.ThrottlePermille, space.EmconPosture, space);
            }
            void Room(bool docked) => coord.SimulateServerRoomViewForTests(new MushRoomView
            {
                Id = "#10",
                Name = "Bridge",
                TacSim = new TacSimRoomAmbient { Mode = "interior", HullName = "Phoenix", RoomTemplateId = "bridge", Docked = docked, Port = docked ? "ceres" : null }
            });

            Room(false);
            coord.SimulateServerSystemLineForTests("Decoupled from corridor leg `ceres -> stickney` into 3D heliocentric free flight at pos=(0, 0, 0) km.");
            Room(false);
            Cockpit();
            AssertGuidance(coord.Hud, true, null);
            // The pilot who docks reads the line. The rest of the crew learn it from the room.
            if (ownDock)
                coord.SimulateServerSystemLineForTests("[DOCKING] Hard dock and magnetic collar seal confirmed at Ceres Freeport on frame 900 (dz=0 mm, vz=0 mm/s, spent 12 kg RCS propellant; berth transitioned to `Berth::Docked`).");
            else
                Room(true);
            Assert.AreEqual("DECOUPLE", coord.Hud.Overlays.SpaceDecoupleButtonLabelSnapshot);
            coord.TradeState.ApplyPortTradeFeed(JsonNode.Parse(@"{ ""enabled"": true, ""ship"": { ""docked"": false, ""voyage"": { ""status"": ""under_way"" } } }"));
            Room(false);
            Cockpit();
            AssertGuidance(coord.Hud, false, "DECOUPLE FOR GUIDANCE");
        }

        [Test]
        public void B007_NoGuidanceOrderIsOfferedInABubble()
        {
            var space = SpaceFight("combat");
            var hud = BuildHud(null, space);
            var sent = new List<string>();
            hud.Overlays.OnCommandRequested += sent.Add;
            hud.Overlays.SetHelmSeatedVisible(true);
            hud.Overlays.RefreshSpaceFireCard();
            StringAssert.Contains("PAST REACH", hud.Overlays.SpaceLockSummaryText);
            StringAssert.Contains("OPENING", hud.Overlays.SpaceLockSummaryText);
            Assert.AreEqual(string.Empty, hud.Overlays.SpaceAdvisoryButtonLabelSnapshot);
            Assert.IsFalse(hud.Overlays.ClickSpaceAdvisoryActionForTests());
            CollectionAssert.IsEmpty(sent);

            hud.UpdateHelmStatus(space.ThrottlePermille, space.EmconPosture, space);
            AssertGuidance(hud, false, "NO GUIDANCE IN BUBBLE");
        }
    }
}
