using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using TacSim.Arena;
using TacSim.Core;
using TacSim.Net;
using TacSim.Space;
using TacSim.Surface;
using TacSim.UI;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    public sealed class TacSimDoc48EconomyTests
    {
        [TearDown]
        public void TurnTradeLoopsOff() => TacSimFeatureSwitches.SetTradeLoopsForTests(false);

        private static Transform FindPath(Transform root, string slashPath)
        {
            var cur = root;
            foreach (string seg in slashPath.Split('/'))
            {
                if (cur == null) return null;
                cur = cur.Find(seg);
            }
            return cur;
        }

        private static Button FindButton(Transform root, string labelOrName)
        {
            var buttons = root.GetComponentsInChildren<Button>(true);
            for (int i = 0; i < buttons.Length; i++)
            {
                if (buttons[i].gameObject.name == labelOrName || buttons[i].gameObject.name == "Btn_" + labelOrName)
                    return buttons[i];
                var txt = buttons[i].GetComponentInChildren<Text>();
                if (txt != null && txt.text == labelOrName)
                    return buttons[i];
            }
            return null;
        }

        [Test]
        public void Track6_Doc48_Full24WeekHistory_PerTabIsolation_AndStaleHistoryClearing()
        {
            // Full 25-line server `+market/history` output (header + 24 IC weeks; `48d H-39`).
            var full25Lines = new List<string>
            {
                "<color=#BBD8EE>House prices of Structural Alloys here, by IC week, newest first (24):</color>",
                "<color=#BBD8EE>  this IC week: ask 420.00 cr, bid 360.00 cr</color>",
                "<color=#BBD8EE>  last IC week: ask 400.00 cr, bid 345.00 cr</color>",
            };
            for (int w = 2; w < 24; w++)
            {
                string bid = w == 23 ? "none" : $"{330 - w}.00 cr";
                full25Lines.Add($"<color=#BBD8EE>  {w} IC weeks ago: ask {380 - w}.00 cr, bid {bid}</color>");
            }
            Assert.AreEqual(25, full25Lines.Count);

            var rootGo = new GameObject("TestDoc48History");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();
                hud.ShowLoginOverlay(false);
                hud.BindTradeState(new TacSimTradeAndShipState());

                var emitted = new List<string>();
                hud.OnCommandSubmitted += emitted.Add;

                hud.OpenTradeAndSailingModal("FREEPORT COMMODITY EXCHANGE", openSailingTab: false);
                hud.SwitchTradeTerminalTab(TradeTerminalTab.History, autoQuery: true);
                CollectionAssert.Contains(emitted, "+market/history tacsim:volatiles");

                // Ingest all 25 lines -> buffer must hold >= 28 lines so header + week 0 are NOT evicted (`48d H-39`).
                foreach (string ln in full25Lines)
                    hud.AppendModalResponseLine(ln);

                Assert.AreEqual("Structural Alloys", hud.EconomyPanels.LatestHistory.GoodLabel);
                Assert.AreEqual(24, hud.EconomyPanels.LatestHistory.RowsNewestFirst.Count);
                Assert.AreEqual("420.00 cr", hud.EconomyPanels.LatestHistory.LatestAsk);
                Assert.AreEqual("360.00 cr", hud.EconomyPanels.LatestHistory.LatestBid);
                StringAssert.Contains("·", hud.EconomyPanels.LatestHistory.BidSparkline);

                // Room speech must NOT pollute trade/economy tab echo buffers (`U-M14`).
                hud.AppendModalResponseLine("<b>Margit</b> says, \"Try the metals bid today.\"", playerText: true);
                var histOut = typeof(TacSimEconomyPanels).GetField("_historyOutputText", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(hud.EconomyPanels) as Text;
                StringAssert.DoesNotContain("Margit", histOut.text);

                // Jobs tab has its own separate echo buffer — switching tabs must NOT show History text in Jobs (`U-M14`).
                hud.SwitchTradeTerminalTab(TradeTerminalTab.Jobs, autoQuery: true);
                CollectionAssert.Contains(emitted, "+market/jobs");
                hud.AppendModalResponseLine("<color=#BBD8EE>Job #9: Haul 10t metals to stickney</color>");
                var jobsOut = typeof(TacSimEconomyPanels).GetField("_jobsOutputText", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(hud.EconomyPanels) as Text;
                StringAssert.Contains("Job #9", jobsOut.text);
                StringAssert.DoesNotContain("Structural Alloys", jobsOut.text);

                // Switching back to History & receiving `"No price history"` must clear stale `LatestHistory` (`U-M14`).
                hud.SwitchTradeTerminalTab(TradeTerminalTab.History, autoQuery: false);
                hud.AppendModalResponseLine("<color=#BBD8EE>No price history is kept here for that good.</color>", resetPreviousResponses: true);
                Assert.AreEqual(0, hud.EconomyPanels.LatestHistory.RowsNewestFirst.Count);
            }
            finally
            {
                Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void Track6_Doc48_EscortHullDbref_SurveyAcceptGo_DecoupledHaulGood_AndCanonicalPortsDock()
        {
            using var ws = new MushWsClient();
            var rootGo = new GameObject("TestDoc48JobsAndPorts");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();
                hud.BindWsClient(ws);
                hud.ShowLoginOverlay(false);

                var tradeState = new TacSimTradeAndShipState();
                hud.BindTradeState(tradeState);

                var emitted = new List<string>();
                hud.OnCommandSubmitted += emitted.Add;

                // 1. Verify all 12 canonical lane venue words (`ceres_phobos.json`, G7) — NO `"aitken"` code (`48d H-40`).
                var portButtons = FindPath(rootGo.transform, "TacSimCanvas/GameplayHud/TradeAndSailingTerminal/SailingTabBody/CorridorPortBar/CorridorPortButtons");
                Assert.IsNotNull(portButtons);
                Assert.AreEqual(TacSimHudController.CorridorDestinations.Length, portButtons.childCount);
                Assert.AreEqual(-1, TacSimHudController.CorridorDestinationIndex("aitken"));

                var lunaBtn = FindButton(portButtons, "Aitken Highport (Luna)");
                Assert.IsNotNull(lunaBtn);
                lunaBtn.onClick.Invoke();
                Assert.AreEqual("luna", tradeState.SelectedDestinationPort);

                // Dynamic 6-DOF Dock button emits `+helm/dock luna` instead of hardcoded `+helm/dock ceres` (`48d H-40`).
                hud.RefreshContextualQuickActions("interior:bridge", isSeatedAtHelm: true);
                emitted.Clear();
                var dockBtn = FindButton(rootGo.transform, "6-DOF Dock");
                Assert.IsNotNull(dockBtn);
                dockBtn.onClick.Invoke();
                CollectionAssert.AreEqual(new[] { "+helm/dock luna" }, emitted);

                // 2. Without active `#<dbref>`, `Post Escort` MUST NOT send hardcoded `"ship"` (`48d C-21`).
                hud.OpenTradeAndSailingModal("EXCHANGE", openSailingTab: false);
                hud.SwitchTradeTerminalTab(TradeTerminalTab.Jobs, autoQuery: false);
                emitted.Clear();
                var postEscortBtn = FindButton(hud.EconomyPanels.JobsTabBody.transform, "Post Escort");
                Assert.IsNotNull(postEscortBtn);
                postEscortBtn.onClick.Invoke();
                postEscortBtn.onClick.Invoke();
                Assert.AreEqual(0, emitted.Count, "Post Escort must never emit `+escort/post ship ...` without a #<dbref>");

                // Hydrate `port.trade` with real `ship.hull_id = "#42"` -> two-click confirm previews then emits `+escort/post #42 ... go` (`48d C-21`, `U-M15`).
                ws.InjectSyntheticEnvelope(MushProtocol.ParseEnvelope(@"{
                    ""seq"": 1, ""ts"": 1000, ""t"": ""panel"",
                    ""d"": {
                        ""feed"": ""port.trade"",
                        ""kind"": ""keyframe"",
                        ""data"": {
                            ""enabled"": true,
                            ""venue"": ""ceres"",
                            ""ship"": { ""hull_id"": ""#42"", ""hull_name"": ""Slack Water"", ""port"": ""ceres"" }
                        }
                    }
                }"));
                ws.PumpMainThread();
                Assert.AreEqual("#42", hud.ActiveHullRef);

                emitted.Clear();
                postEscortBtn.onClick.Invoke(); // Click 1: preview without `go`
                Assert.AreEqual(1, emitted.Count);
                Assert.AreEqual("+escort/post #42 to=luna fee=250", emitted[0]);
                postEscortBtn.onClick.Invoke(); // Click 2: commit with `go`
                Assert.AreEqual(2, emitted.Count);
                Assert.AreEqual("+escort/post #42 to=luna fee=250 go", emitted[1]);

                // 3. `Accept Survey` uses real survey ID (`ahuna-a`, NOT `"1"`) and emits preview then `go` (`48d H-42`, `U-M15`).
                emitted.Clear();
                var acceptSurveyBtn = FindButton(hud.EconomyPanels.JobsTabBody.transform, "Accept Survey");
                Assert.IsNotNull(acceptSurveyBtn);
                acceptSurveyBtn.onClick.Invoke();
                Assert.AreEqual("+survey/accept ahuna-a", emitted[0]);
                acceptSurveyBtn.onClick.Invoke();
                Assert.AreEqual("+survey/accept ahuna-a go", emitted[1]);

                // 4. `Post Haul` is decoupled from History tab's `SelectedHistoryGood` (`U-M15`).
                hud.SwitchTradeTerminalTab(TradeTerminalTab.History, autoQuery: false);
                var metalsHistoryBtn = FindButton(hud.EconomyPanels.HistoryTabBody.transform, "Metals");
                metalsHistoryBtn.onClick.Invoke();
                Assert.AreEqual("metals", hud.EconomyPanels.SelectedHistoryGood);
                Assert.AreEqual("volatiles", hud.EconomyPanels.SelectedHaulGood, "History selection must not silently mutate Jobs haul good");

                hud.SwitchTradeTerminalTab(TradeTerminalTab.Jobs, autoQuery: false);
                emitted.Clear();
                var postHaulBtn = FindButton(hud.EconomyPanels.JobsTabBody.transform, "Post Haul");
                postHaulBtn.onClick.Invoke();
                postHaulBtn.onClick.Invoke();
                Assert.AreEqual("+haul/post 10 volatiles to=luna fee=250 go", emitted[1]);
            }
            finally
            {
                Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void ArenaCockpitOverlays_EmitValidVerbs_AvoidCommsOverlap_AndEscapeRichText()
        {
            var rootGo = new GameObject("TestArenaOverlays");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();
                hud.ShowLoginOverlay(false);

                var arenaGo = new GameObject("Arena");
                arenaGo.transform.SetParent(rootGo.transform, false);
                var arena = arenaGo.AddComponent<OocArenaController>();
                arena.BuildArenaTerrain(null, TacSimTerrainDecoder.LoadStaticArena("proving_ground"));

                var spaceGo = new GameObject("Space");
                spaceGo.transform.SetParent(rootGo.transform, false);
                var space = spaceGo.AddComponent<SpaceFlightController>();
                space.BuildSpaceStage(null);

                var surfaceGo = new GameObject("Surface");
                surfaceGo.transform.SetParent(rootGo.transform, false);
                var surface = surfaceGo.AddComponent<SurfaceMiningController>();

                hud.Overlays.BindControllers(surface, arena, space);

                var verbs = new List<string>();
                hud.Overlays.OnArenaCockpitVerbRequested += verbs.Add;

                // Activate arena with radiating ECM (`EmconSilent == false`) and malicious RichText callsign/banner.
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""match"": 88, ""seated"": true, ""callsign"": ""<color=red>R1</color>"",
                    ""party"": ""R"", ""unit_type"": ""tacsim.unit.line_tank"", ""power"": ""online"",
                    ""weapons_free"": true,
                    ""weapons"": [{ ""id"": ""<size=99>ac10</size>"", ""ready"": true, ""ready_in_ms"": 0, ""rounds"": 10, ""rounds_max"": 20, ""percent"": 75 }]
                }"));
                arena.State.EmconSilent = false;
                arena.State.MatchBanner = "<size=999>EVIL BANNER</size>";
                hud.Overlays.RefreshArenaHud();

                // `U-C05`: ALL STOP emits `"speed 0"`, EMCON toggles `"emcon off"` / `"emcon on"`, SQUAD: ADVANCE emits `"order all advance <spot>"`.
                var stopBtn = FindButton(rootGo.transform, "ALL STOP [X]");
                var emconBtn = FindButton(rootGo.transform, "Btn_EMCON: ON");
                var advBtn = FindButton(rootGo.transform, "Btn_SQUAD: ADVANCE");
                Assert.IsNotNull(stopBtn);
                Assert.IsNotNull(emconBtn);
                Assert.IsNotNull(advBtn);

                stopBtn.onClick.Invoke();
                emconBtn.onClick.Invoke();
                arena.State.EmconSilent = true;
                emconBtn.onClick.Invoke();
                advBtn.onClick.Invoke();
                hud.Overlays.SelectAdvanceSpot("B");
                advBtn.onClick.Invoke();

                CollectionAssert.AreEqual(
                    new[] { "speed 0", "emcon off", "emcon on", "order all advance A", "order all advance B" },
                    verbs);

                // `U-M17`: OrbitalMiningAndTacBar and ArenaSquadOrderBar never overlap CommsDrawer (`14..436`) or OwnPlatformCard (`-430..-16`).
                var orbitalRt = FindPath(rootGo.transform, "TacSimCanvas/GameplayHud/OrbitalMiningAndTacBar").GetComponent<RectTransform>();
                var squadRt = FindPath(rootGo.transform, "TacSimCanvas/GameplayHud/ArenaBattleCockpitHud/ArenaSquadOrderBar").GetComponent<RectTransform>();
                Assert.GreaterOrEqual(orbitalRt.offsetMin.x, 452f);
                Assert.GreaterOrEqual(squadRt.offsetMin.x, 452f);
                Assert.LessOrEqual(squadRt.offsetMax.x, -446f);

                // `U-M01` + `48d M-37`: RichText injection neutralized across Arena, Space, and Docking HUDs.
                var armorTxt = typeof(TacSimMissionOverlays).GetField("_arenaOwnArmorText", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(hud.Overlays) as Text;
                var wpnTxt = typeof(TacSimMissionOverlays).GetField("_arenaWeaponText", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(hud.Overlays) as Text;
                var bannerTxt = typeof(TacSimMissionOverlays).GetField("_arenaBannerText", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(hud.Overlays) as Text;
                StringAssert.DoesNotContain("<color=red>", armorTxt.text);
                StringAssert.Contains("‹color=red›", armorTxt.text);
                StringAssert.DoesNotContain("<size=99>", wpnTxt.text);
                Assert.IsFalse(bannerTxt.supportRichText);

                string mountSummary = TacSimMissionOverlays.FormatSpaceMountRowSummary(new SpaceMountTelemetry
                {
                    Id = "<size=88>laser_1</size>",
                    Family = "laser",
                    Mode = "<color=red>offense</color>",
                    State = "ready"
                });
                StringAssert.DoesNotContain("<size=88>", mountSummary);
                StringAssert.DoesNotContain("<color=red>", mountSummary);

                var dockSession = DockingClientSession.FromFeed(JsonNode.Parse(@"{
                    ""session_id"": ""s1"", ""active"": true, ""target_label"": ""<color=red>Ceres</color>"",
                    ""dx_mm"": 0, ""dy_mm"": 0, ""dz_mm"": 1000, ""vx_mmps"": 0, ""vy_mmps"": 0, ""vz_mmps"": 200
                }"));
                hud.UpdateDockingHud(dockSession, assistOn: true);
                var dockTxt = typeof(TacSimHudController).GetField("_dockingTelemetryText", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(hud) as Text;
                StringAssert.DoesNotContain("<color=red>", dockTxt.text);
                StringAssert.Contains("‹color=red›", dockTxt.text);
            }
            finally
            {
                Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void HudModals_SingleFireCoopEnrol_ServerRequestTextCancel_QuickActions_PasswordClear_AndCardPool()
        {
            var rootGo = new GameObject("TestHudFixes");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();
                hud.ShowLoginOverlay(false);

                var emitted = new List<string>();
                hud.OnCommandSubmitted += emitted.Add;

                // 1. `U-H30`: `+coop/enroll` SubmitNpcInput clears input immediately so it never double-submits.
                hud.ShowDetailModal("CO-OP", "Enter name:", commandPrefix: "+coop/enroll", defaultInputValue: "Copper Kestrel 12");
                hud.SubmitNpcInput();
                hud.SubmitNpcInput();
                CollectionAssert.AreEqual(new[] { "+coop/enroll Copper Kestrel 12" }, emitted);
                Assert.AreEqual(string.Empty, hud.GetModalInputValue());

                // 2. `U-H31`: `ShowServerRequestModal` supports `RequestKind::Text` / `Target` input AND sends `"__cancel__"` on close.
                //    `MushProtocol.ParseRequest` already renders & escapes RichText spans once; modal must preserve rendered markup without double-escaping.
                var choices = new List<(ulong id, string choice)>();
                hud.OnRequestChoiceSubmitted += (r, c) => choices.Add((r.Id, c));

                var textReq = MushProtocol.ParseRequest(JsonNode.Parse(@"{
                    ""epoch"": ""e1"",
                    ""id"": 10,
                    ""kind"": ""text"",
                    ""prompt"": {
                        ""spans"": [
                            { ""text"": ""Enter memo for "", ""style"": { ""bold"": true, ""fg"": ""#66EEFF"" } },
                            { ""text"": ""<color=#ff0000><size=99>HACK</size></color>:"" }
                        ]
                    }
                }"));
                hud.ShowServerRequestModal(textReq);
                var modalBody = typeof(TacSimHudController).GetField("_modalBodyText", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(hud) as Text;
                StringAssert.Contains("<color=#66EEFF><b>Enter memo for </b></color>", modalBody.text, "Styled protocol prompt markup must render without double-escaping");
                StringAssert.DoesNotContain("‹color=#66EEFF›", modalBody.text, "Styled protocol markup must not be double-escaped");
                StringAssert.DoesNotContain("<color=#ff0000>", modalBody.text, "Untrusted span text must escape Unity rich-text tags (U-M01)");
                StringAssert.DoesNotContain("<size=99>", modalBody.text, "Untrusted span text must escape Unity rich-text tags (U-M01)");
                StringAssert.Contains("HACK", modalBody.text);
                var npcInput = typeof(TacSimHudController).GetField("_npcSayInput", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(hud) as InputField;
                Assert.IsTrue(npcInput.gameObject.activeSelf, "Text request must enable modal input field");
                npcInput.text = "Manifest verified";
                FindButton(rootGo.transform, "SUBMIT").onClick.Invoke();
                Assert.AreEqual(1, choices.Count);
                Assert.AreEqual((10UL, "Manifest verified"), choices[0]);

                var targetReq = new MushServerRequest { Id = 11, Epoch = "e1", Kind = "target", Prompt = "Select target:" };
                hud.ShowServerRequestModal(targetReq);
                Assert.IsTrue(npcInput.gameObject.activeSelf, "Target request must enable modal input field");
                hud.TryCloseTopmostModal(); // Simulate ESC
                Assert.AreEqual(2, choices.Count);
                Assert.AreEqual((11UL, "__cancel__"), choices[1]);

                // 3. `U-H30`: Priority-ordered single-layer Escape closes ONLY topmost modal per press.
                hud.Overlays.ShowArenaLobbyModal(true);
                hud.OpenTradeAndSailingModal("TRADE", openSailingTab: false);
                Assert.IsTrue(hud.Overlays.IsLobbyModalOpen);
                Assert.IsTrue(hud.TryCloseTopmostModal()); // Closes Trade only
                Assert.IsTrue(hud.Overlays.IsLobbyModalOpen, "Escape must close only one modal layer at a time");
                Assert.IsTrue(hud.TryCloseTopmostModal()); // Closes Lobby
                Assert.IsFalse(hud.Overlays.IsLobbyModalOpen);

                // 4. `U-H32`: Quick-action room wiring (`interior:bay`, `room.p11_service`, `room.c07_exchange`, `room.c05_registry`).
                emitted.Clear();
                hud.RefreshContextualQuickActions("interior:bay", isSeatedAtHelm: false);
                Assert.IsNull(FindButton(rootGo.transform, "Lease Rig"), "interior:bay must not expose invalid +tv/lease go");
                FindButton(rootGo.transform, "Rig Status").onClick.Invoke();
                CollectionAssert.AreEqual(new[] { "+tv" }, emitted);

                emitted.Clear();
                hud.RefreshContextualQuickActions("room.p11_service", isSeatedAtHelm: false);
                FindButton(rootGo.transform, "Shipyard").onClick.Invoke();
                FindButton(rootGo.transform, "Shipyard Bay").onClick.Invoke();
                CollectionAssert.AreEqual(new[] { "+yard", "+bay ship" }, emitted);

                emitted.Clear();
                hud.RefreshContextualQuickActions("room.c07_exchange", isSeatedAtHelm: false);
                FindButton(rootGo.transform, "Lease Rig Preview").onClick.Invoke();
                CollectionAssert.AreEqual(new[] { "+tv/lease" }, emitted);

                emitted.Clear();
                hud.RefreshContextualQuickActions("room.c05_registry", isSeatedAtHelm: false);
                FindButton(rootGo.transform, "Refit Dray-P").onClick.Invoke();
                CollectionAssert.AreEqual(new[] { "+coop/refit prospector" }, emitted);

                // 5. `U-M12`: Listing cards reuse pooled GameObjects across refreshes & disable BUY on full hold (`HOLD FULL`).
                var trade = new TacSimTradeAndShipState();
                hud.BindTradeState(trade);
                hud.OpenTradeAndSailingModal("EXCHANGE", openSailingTab: false);
                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": ""ceres"", ""balance_text"": ""5000.00cr"",
                    ""listings"": [{ ""id"": 101, ""side"": ""ask"", ""good"": ""metals"", ""good_label"": ""Metals"", ""available_qty"": 50, ""unit_price_minor"": 20000, ""price_text"": ""200.00cr"", ""vendor_name"": ""Freeport"" }],
                    ""ship"": { ""stowage"": { ""cargo_kg"": 100000, ""cargo_limit_kg"": 100000, ""cargo_l"": 120000, ""cargo_limit_l"": 120000, ""tank_kg"": 0, ""tank_limit_kg"": 80000, ""stores_days"": 0, ""stores_limit_days"": 120 } }
                }"));
                var listingsRoot = FindPath(rootGo.transform, "TacSimCanvas/GameplayHud/TradeAndSailingTerminal/ExchangeTabBody/ListingsViewport/ListingsContent");
                var cardBefore = listingsRoot.Find("Listing_101").gameObject;

                // Select MAX FIT / ALL while hold is 100% full -> button must say HOLD FULL and be non-interactable, reusing the SAME pooled card!
                FindButton(rootGo.transform, "MAX FIT / ALL").onClick.Invoke();
                var cardAfter = listingsRoot.Find("Listing_101").gameObject;
                Assert.AreSame(cardBefore, cardAfter, "Listing cards must be pooled/reused across refreshes");
                var buyBtn = cardAfter.GetComponentInChildren<Button>(true);
                Assert.IsFalse(buyBtn.interactable, "Full hold must disable BUY instead of clamping to BUY 1");
                Assert.AreEqual("HOLD FULL", buyBtn.GetComponentInChildren<Text>().text);

                // 6. `U-H12`: Password cleared on SubmitAuth & ShowLoginOverlay(true) resets HUD session state.
                var passInput = typeof(TacSimHudController).GetField("_passwordInput", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(hud) as InputField;
                passInput.text = "SuperSecret123!";
                string capturedPass = null;
                hud.OnAuthSubmitted += (_, _, p, _, _, _) => capturedPass = p;
                FindButton(rootGo.transform, "LOGIN TO MUSHD").onClick.Invoke();
                Assert.AreEqual("SuperSecret123!", capturedPass);
                Assert.AreEqual(string.Empty, passInput.text, "Plaintext password must be cleared immediately on submit");

                passInput.text = "LeftoverPass";
                hud.AppendLogLine("Sensitive previous session line");
                hud.ShowLoginOverlay(true, "Disconnected");
                Assert.AreEqual(string.Empty, passInput.text);
                var commsTxt = typeof(TacSimHudController).GetField("_commsLogText", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(hud) as Text;
                Assert.AreEqual(string.Empty, commsTxt.text, "ShowLoginOverlay(true) must clear previous session comms log");

                // Character selection in ShowCharacterPicker resets prior state BEFORE OnCharacterSelected runs,
                // so a [CONNECTED] banner appended during selection is preserved.
                hud.AppendLogLine("Stale previous character line");
                hud.SetActiveHullRef("#99");
                var authSession = new MushAuthSession
                {
                    Account = "captain",
                    Characters = new List<MushCharacterSlot>
                    {
                        new MushCharacterSlot { Key = "42", Name = "Vanguard" }
                    }
                };
                hud.OnCharacterSelected += (_, _, _) => hud.AppendLogLine("[CONNECTED] Attached as Vanguard");
                hud.ShowCharacterPicker(authSession);
                FindButton(rootGo.transform, "ENTER WORLD AS  VANGUARD  (#42)").onClick.Invoke();
                StringAssert.DoesNotContain("Stale previous character line", commsTxt.text);
                StringAssert.Contains("[CONNECTED] Attached as Vanguard", commsTxt.text);
                Assert.IsNull(hud.ActiveHullRef);
            }
            finally
            {
                Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void HudServerRequestModal_ConfirmCancelDistinctFromDecline_AndStyledPromptSingleEscape()
        {
            var rootGo = new GameObject("TestHudServerRequests");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();
                hud.ShowLoginOverlay(false);

                var submitted = new List<(ulong id, string kind, string choice)>();
                hud.OnRequestChoiceSubmitted += (r, c) => submitted.Add((r.Id, r.Kind, c));

                // 1. Styled confirm prompt: single escaping pass preserves protocol `<color>`/`<b>` tags while escaping untrusted text.
                var confirmReq = MushProtocol.ParseRequest(JsonNode.Parse(@"{
                    ""epoch"": ""ep-42"",
                    ""id"": 77,
                    ""kind"": ""confirm"",
                    ""prompt"": {
                        ""spans"": [
                            { ""text"": ""CONSENT CHECK: "", ""tag"": ""alert"", ""style"": { ""bold"": true } },
                            { ""text"": ""Allow <size=99><b>inject</b></size> scene turn?"" }
                        ]
                    }
                }"));
                Assert.IsNotNull(confirmReq);

                hud.ShowServerRequestModal(confirmReq);
                var modalBody = typeof(TacSimHudController).GetField("_modalBodyText", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(hud) as Text;
                Assert.IsNotNull(modalBody);
                StringAssert.Contains("<color=#FF7766><b>CONSENT CHECK: </b></color>", modalBody.text);
                StringAssert.DoesNotContain("‹color=#FF7766›", modalBody.text);
                StringAssert.DoesNotContain("<size=99>", modalBody.text);
                StringAssert.Contains("‹size=99›‹b›inject‹/b›‹/size›", modalBody.text);

                // Plain-string prompt with untrusted tags is also escaped once by ParseRequest.
                var plainReq = MushProtocol.ParseRequest(JsonNode.Parse(@"{
                    ""epoch"": ""ep-42"",
                    ""id"": 78,
                    ""kind"": ""confirm"",
                    ""prompt"": ""Proceed with <color=red>raw</color>?""
                }"));
                hud.ShowServerRequestModal(plainReq);
                StringAssert.DoesNotContain("<color=red>", modalBody.text);
                StringAssert.Contains("‹color=red›raw‹/color›", modalBody.text);
                hud.CloseDetailModal(cancelServerRequest: false);
                // The second prompt took the place of the first, which was canceled (B-476).
                CollectionAssert.AreEqual(new[] { (77UL, "confirm", "__cancel__") }, submitted);
                submitted.Clear();

                // 2. Confirm modal paths: Confirm -> "true", Decline/No -> "false", Close/Esc/CANCEL -> "__cancel__" (independent of "false").
                hud.ShowServerRequestModal(confirmReq);
                var confirmBtn = FindButton(rootGo.transform, "Confirm");
                Assert.IsNotNull(confirmBtn);
                confirmBtn.onClick.Invoke();
                Assert.AreEqual(1, submitted.Count);
                Assert.AreEqual((77UL, "confirm", "true"), submitted[0]);

                // Explicit No/Decline emits "false" (Confirm(false) disagreement).
                hud.ShowServerRequestModal(confirmReq);
                var declineBtn = FindButton(rootGo.transform, "Decline") ?? FindButton(rootGo.transform, "No");
                Assert.IsNotNull(declineBtn, "Confirm modal must provide an explicit Decline/No button distinct from Cancel");
                declineBtn.onClick.Invoke();
                Assert.AreEqual(2, submitted.Count);
                Assert.AreEqual((77UL, "confirm", "false"), submitted[1]);

                // Clicking CLOSE [ESC] emits explicit "__cancel__" (NOT "false").
                hud.ShowServerRequestModal(confirmReq);
                var modalPanel = FindPath(rootGo.transform, "TacSimCanvas/GameplayHud/ModalInspector");
                Assert.IsNotNull(modalPanel);
                var closeBtn = FindButton(modalPanel, "CLOSE [ESC]");
                Assert.IsNotNull(closeBtn);
                closeBtn.onClick.Invoke();
                Assert.AreEqual(3, submitted.Count);
                Assert.AreEqual((77UL, "confirm", "__cancel__"), submitted[2]);

                // Pressing Escape (TryCloseTopmostModal) emits explicit "__cancel__" (NOT "false").
                hud.ShowServerRequestModal(confirmReq);
                Assert.IsTrue(hud.TryCloseTopmostModal());
                Assert.AreEqual(4, submitted.Count);
                Assert.AreEqual((77UL, "confirm", "__cancel__"), submitted[3]);

                // Clicking modal CANCEL button emits explicit "__cancel__" once, and repeated CloseDetailModal does not double-emit.
                hud.ShowServerRequestModal(confirmReq);
                var cancelBtn = FindButton(modalPanel, "CANCEL");
                Assert.IsNotNull(cancelBtn);
                cancelBtn.onClick.Invoke();
                hud.CloseDetailModal(cancelServerRequest: true);
                Assert.AreEqual(5, submitted.Count);
                Assert.AreEqual((77UL, "confirm", "__cancel__"), submitted[4]);
            }
            finally
            {
                Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void MarketHistoryReply_KeepsHeadingAndAll24Weeks_AndResetsOnNextHeading()
        {
            var reply = new MarketHistoryReply();
            Assert.IsFalse(reply.Ingest("Ceres Freeport exchange is open."), "a line before any heading is not history");
            Assert.AreEqual(0, reply.Lines.Count);

            // Heading plus 24 week rows: 25 lines, one more than the shared echo log holds.
            Assert.IsTrue(reply.Ingest("<color=#BBD8EE>House prices of Volatiles here, by IC week, newest first (24):</color>"));
            Assert.IsTrue(reply.Ingest("  this IC week: ask 102.00 cr, bid 90.00 cr"));
            Assert.IsTrue(reply.Ingest("  last IC week: ask 101.00 cr, bid 89.00 cr"));
            for (int w = 2; w < 24; w++)
                Assert.IsTrue(reply.Ingest($"  {w} IC weeks ago: ask {100 - w}.00 cr, bid none"));
            Assert.AreEqual(25, reply.Lines.Count);

            var parsed = TacSimEconomyPanels.ParseMarketHistoryLines(reply.Lines);
            Assert.AreEqual("Volatiles", parsed.GoodLabel);
            Assert.AreEqual(24, parsed.RowsNewestFirst.Count);
            Assert.AreEqual("102.00 cr", parsed.LatestAsk);

            // Any other line ends the capture; a stray row after it is not appended.
            Assert.IsFalse(reply.Ingest("You have 41250.00 cr."));
            Assert.IsFalse(reply.Ingest("  this IC week: ask 1.00 cr, bid 1.00 cr"));
            Assert.AreEqual(25, reply.Lines.Count);

            // A second good's heading drops the first good's rows.
            Assert.IsTrue(reply.Ingest("House prices of Structural Alloys here, by IC week, newest first (1):"));
            Assert.IsTrue(reply.Ingest("  this IC week: ask 420.00 cr, bid 360.00 cr"));
            parsed = TacSimEconomyPanels.ParseMarketHistoryLines(reply.Lines);
            Assert.AreEqual("Structural Alloys", parsed.GoodLabel);
            Assert.AreEqual(1, parsed.RowsNewestFirst.Count);
            Assert.AreEqual("420.00 cr", parsed.LatestAsk);
        }

        [Test]
        public void PortTradeFeed_DecodesHelmHullId_ForEscortPost()
        {
            Assert.AreEqual("#123", TacSimTradeAndShipState.NormalizeHullRef("#123"));
            Assert.AreEqual("#123", TacSimTradeAndShipState.NormalizeHullRef(" 123 "));
            Assert.AreEqual(string.Empty, TacSimTradeAndShipState.NormalizeHullRef("ship"));
            Assert.AreEqual(string.Empty, TacSimTradeAndShipState.NormalizeHullRef("#-4"));
            Assert.AreEqual(string.Empty, TacSimTradeAndShipState.NormalizeHullRef(null));

            var trade = new TacSimTradeAndShipState();
            Assert.AreEqual(string.Empty, trade.ShipHullId);

            trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                ""enabled"": true,
                ""venue"": ""ceres"",
                ""ship"": { ""hull_id"": ""#123"", ""hull_name"": ""Salt Moth"" }
            }"));
            Assert.AreEqual("#123", trade.ShipHullId);

            // No helm hull: the server sends `ship: null`, and the id is cleared.
            trade.ApplyPortTradeFeed(JsonNode.Parse(@"{ ""enabled"": true, ""venue"": ""ceres"", ""ship"": null }"));
            Assert.AreEqual(string.Empty, trade.ShipHullId);
        }

        [Test]
        public void G7_CorridorDestinations_AreExactlyTheLanesTwelveVenueWords()
        {
            var expected = new[]
            {
                "ceres", "stickney", "luna", "deimos", "titan", "commons",
                "kerwan", "ahuna", "juling", "occator", "rheasilvia", "urvara",
            };
            var ports = TacSimHudController.CorridorDestinations;
            Assert.AreEqual(expected.Length, ports.Length);
            for (int i = 0; i < expected.Length; i++)
            {
                Assert.AreEqual(expected[i], ports[i].code);
                Assert.IsFalse(string.IsNullOrWhiteSpace(ports[i].label));
            }
            Assert.AreEqual("Aitken Highport (Luna)", ports[TacSimHudController.CorridorDestinationIndex("luna")].label);
            Assert.AreEqual(-1, TacSimHudController.CorridorDestinationIndex("aitken"));
        }

        [Test]
        public void G6_SurveyAcceptCommand_RefusesEmptyId_AndAppendsGoOnConfirm()
        {
            Assert.IsNull(TacSimEconomyPanels.BuildSurveyAcceptCommand(null, confirm: false));
            Assert.IsNull(TacSimEconomyPanels.BuildSurveyAcceptCommand("   ", confirm: true));
            Assert.AreEqual("+survey/accept 7", TacSimEconomyPanels.BuildSurveyAcceptCommand(" 7 ", confirm: false));
            Assert.AreEqual("+survey/accept 7 go", TacSimEconomyPanels.BuildSurveyAcceptCommand("7", confirm: true));
        }

        [Test]
        public void SplitPaneVendorShop_DefaultsBuy1_StepsPerRow_AndUpdatesLiveHoldPane()
        {
            var rootGo = new GameObject("SplitPaneVendorShopTestRoot");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();

                var trade = new TacSimTradeAndShipState();
                hud.BindTradeState(trade);
                Assert.AreEqual(1, trade.SelectedTradeQuantity, "Vendor shop must default to Buy 1");

                MarketListingRow boughtRow = null;
                int boughtQty = 0;
                MarketListingRow soldRow = null;
                int soldQty = 0;
                bool soldAll = false;
                hud.OnMarketBuyRequested += (r, q, _) => { boughtRow = r; boughtQty = q; };
                hud.OnMarketSellRequested += (r, q, all) => { soldRow = r; soldQty = q; soldAll = all; };

                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true,
                    ""venue"": ""ceres"",
                    ""balance_minor"": 100000,
                    ""balance_text"": ""1000.00cr"",
                    ""listings"": [
                        { ""id"": 63, ""side"": ""ask"", ""good"": ""metals"", ""good_label"": ""metal concentrate"", ""available_qty"": 50, ""unit_price_minor"": 20000, ""price_text"": ""200.00cr"", ""vendor_name"": ""Freeport Exchange"", ""funded"": true },
                        { ""id"": 18, ""side"": ""bid"", ""good"": ""industrial_parts"", ""good_label"": ""yard fittings, crated"", ""available_qty"": 25, ""unit_price_minor"": 60000, ""price_text"": ""600.00cr"", ""vendor_name"": ""Belt Co-op"", ""funded"": true }
                    ],
                    ""market_bulletins"": {
                        ""published_ic_day"": 42,
                        ""published_ic_secs"": 3628800,
                        ""age_ic_hours"": 3,
                        ""cadence"": ""daily"",
                        ""by_good"": {
                            ""metals"": [
                                { ""venue"": ""stickney"", ""port_id"": ""stickney"", ""port_name"": ""Stickney Yards"", ""best_bid_minor"": 28000, ""best_bid_text"": ""280.00cr"", ""best_bid_qty"": 4000, ""best_ask_minor"": null, ""best_ask_qty"": 0, ""is_current_port"": false },
                                { ""venue"": ""ceres"", ""port_id"": ""ceres"", ""port_name"": ""Ceres Freeport"", ""best_bid_minor"": null, ""best_bid_qty"": 0, ""best_ask_minor"": 20000, ""best_ask_text"": ""200.00cr"", ""best_ask_qty"": 50, ""is_current_port"": true }
                            ]
                        }
                    },
                    ""ship"": {
                        ""hull_id"": ""#411"",
                        ""hull_name"": ""Salt Moth"",
                        ""docked"": true,
                        ""port"": ""ceres_port"",
                        ""stowage"": {
                            ""cargo_kg"": 2000, ""cargo_limit_kg"": 100000,
                            ""cargo_l"": 4600, ""cargo_limit_l"": 120000,
                            ""tank_kg"": 15000, ""tank_limit_kg"": 80000,
                            ""stores_days"": 20, ""stores_limit_days"": 120,
                            ""items"": [
                                { ""good"": ""industrial_parts"", ""label"": ""yard fittings, crated"", ""category"": ""industrial_parts"", ""unit"": ""t"", ""stowage"": ""stow.bulk"", ""qty"": 2, ""movable_qty"": 2, ""unit_mass_kg"": 1000, ""unit_volume_l"": 2300, ""total_mass_kg"": 2000, ""total_volume_l"": 4600, ""avg_cost_minor"": 40000, ""avg_cost_text"": ""400.00cr"", ""total_cost_minor"": 80000, ""total_cost_text"": ""800.00cr"", ""cost_source"": ""purchased"" }
                            ],
                            ""supplies"": [
                                { ""good"": ""propellant"", ""label"": ""reaction mass"", ""category"": ""propellant"", ""unit"": ""t"", ""stowage"": ""stow.propellant"", ""qty"": 15, ""movable_qty"": 15, ""unit_mass_kg"": 1000, ""unit_volume_l"": 1000, ""total_mass_kg"": 15000, ""total_volume_l"": 15000, ""avg_cost_minor"": 4000, ""avg_cost_text"": ""40.00cr"", ""total_cost_minor"": 60000, ""total_cost_text"": ""600.00cr"", ""cost_source"": ""purchased"" }
                            ]
                        }
                    }
                }"));

                hud.OpenTradeAndSailingModal("FREEPORT EXCHANGE", openSailingTab: false);

                // Listing #63 defaults to BUY 1, shows Owned: 0 and live daily bulletin Stickney resale hint.
                StringAssert.Contains("[Owned: 0]", hud.FirstExchangeListingTextSnapshot);
                StringAssert.Contains("Stickney Yards", hud.FirstExchangeListingTextSnapshot);
                Assert.AreEqual(1, hud.GetListingEffectiveQuantityForTests(63UL));

                // Stepping listing #63 up twice moves ONLY listing #63 to 3, leaving listing #18 at 1.
                hud.StepListingQuantityForTests(63UL, +2);
                Assert.AreEqual(3, hud.GetListingEffectiveQuantityForTests(63UL));
                Assert.AreEqual(1, hud.GetListingEffectiveQuantityForTests(18UL));

                // Clicking listing #63's primary BUY button dispatches qty 3.
                var listingsRoot = FindPath(rootGo.transform, "TacSimCanvas/GameplayHud/TradeAndSailingTerminal/ExchangeTabBody/ListingsViewport/ListingsContent");
                var card63 = listingsRoot.Find("Listing_63").gameObject;
                var buyBtn = card63.GetComponentInChildren<Button>(true);
                StringAssert.Contains("BUY 3", buyBtn.GetComponentInChildren<Text>().text);
                buyBtn.onClick.Invoke();
                Assert.IsNotNull(boughtRow);
                Assert.AreEqual(63UL, boughtRow.ListingId);
                Assert.AreEqual(3, boughtQty);

                // MAX button clamps to liquid credits (1000cr / 200cr = 5).
                hud.SetListingMaxQuantityForTests(63UL);
                Assert.AreEqual(5, hud.GetListingEffectiveQuantityForTests(63UL));

                // Live right-pane Your Hold displays industrial_parts + propellant + provisions and offers inline SELL 1.
                Assert.AreEqual(3, hud.VisibleVendorHoldRowCount);
                StringAssert.Contains("industrial_parts=2", hud.VendorHoldSummarySnapshot);

                var holdContent = FindPath(rootGo.transform, "TacSimCanvas/GameplayHud/TradeAndSailingTerminal/ExchangeTabBody/VendorHoldPane/VendorHoldViewport/VendorHoldContent");
                var partsHoldRow = holdContent.Find("VendorHold_industrial_parts");
                Assert.IsNotNull(partsHoldRow);
                var holdBtns = partsHoldRow.GetComponentsInChildren<Button>(true);
                Assert.GreaterOrEqual(holdBtns.Length, 2);
                holdBtns[0].onClick.Invoke();
                Assert.IsNotNull(soldRow);
                Assert.AreEqual(18UL, soldRow.ListingId);
                Assert.AreEqual(1, soldQty);
                Assert.IsFalse(soldAll);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void InventoryManifestModal_ShowsWeightSpaceCostBasis_AndDailyPortOffers()
        {
            var rootGo = new GameObject("InventoryModalTestRoot");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();

                var trade = new TacSimTradeAndShipState();
                hud.BindTradeState(trade);

                string plottedPort = null;
                string soldGood = null;
                hud.InventoryModal.OnPlotCourseRequested += p => plottedPort = p;
                hud.InventoryModal.OnSellAtCurrentPortRequested += g => soldGood = g;

                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true,
                    ""venue"": ""ceres"",
                    ""balance_minor"": 250000,
                    ""balance_text"": ""2500.00cr"",
                    ""market_bulletins"": {
                        ""published_ic_day"": 14,
                        ""published_ic_secs"": 1209600,
                        ""age_ic_hours"": 4,
                        ""cadence"": ""daily"",
                        ""by_good"": {
                            ""metals"": [
                                { ""venue"": ""stickney"", ""port_id"": ""stickney"", ""port_name"": ""Stickney Yards"", ""best_bid_minor"": 28000, ""best_bid_text"": ""280.00cr"", ""best_bid_qty"": 4000, ""best_ask_minor"": null, ""best_ask_qty"": 0, ""is_current_port"": false },
                                { ""venue"": ""luna"", ""port_id"": ""luna"", ""port_name"": ""Aitken Highport"", ""best_bid_minor"": 27000, ""best_bid_text"": ""270.00cr"", ""best_bid_qty"": 840, ""best_ask_minor"": null, ""best_ask_qty"": 0, ""is_current_port"": false }
                            ],
                            ""carbon_ore"": [
                                { ""venue"": ""ceres"", ""port_id"": ""ceres"", ""port_name"": ""Ceres Freeport"", ""best_bid_minor"": 5000, ""best_bid_text"": ""50.00cr"", ""best_bid_qty"": 120, ""best_ask_minor"": null, ""best_ask_qty"": 0, ""is_current_port"": true }
                            ]
                        }
                    },
                    ""ship"": {
                        ""hull_id"": ""#411"",
                        ""hull_name"": ""Salt Moth"",
                        ""docked"": true,
                        ""port"": ""ceres_port"",
                        ""stowage"": {
                            ""cargo_kg"": 15000, ""cargo_limit_kg"": 100000,
                            ""cargo_l"": 10000, ""cargo_limit_l"": 120000,
                            ""tank_kg"": 20000, ""tank_limit_kg"": 80000,
                            ""stores_days"": 30, ""stores_limit_days"": 120,
                            ""items"": [
                                { ""good"": ""metals"", ""label"": ""metal concentrate"", ""category"": ""metals"", ""unit"": ""t"", ""stowage"": ""stow.bulk"", ""qty"": 10, ""unit_mass_kg"": 1000, ""unit_volume_l"": 400, ""total_mass_kg"": 10000, ""total_volume_l"": 4000, ""note"": ""Dense belt metal concentrate."", ""avg_cost_minor"": 20000, ""avg_cost_text"": ""200.00cr"", ""total_cost_minor"": 200000, ""total_cost_text"": ""2000.00cr"", ""cost_source"": ""purchased"" },
                                { ""good"": ""carbon_ore"", ""label"": ""carbon ore, run-of-mine"", ""category"": ""carbon_feedstock"", ""unit"": ""t"", ""stowage"": ""stow.ore"", ""qty"": 5, ""unit_mass_kg"": 1000, ""unit_volume_l"": 1200, ""total_mass_kg"": 5000, ""total_volume_l"": 6000, ""avg_cost_minor"": 0, ""avg_cost_text"": ""0.00cr"", ""total_cost_minor"": 0, ""total_cost_text"": ""0.00cr"", ""cost_source"": ""mined"" }
                            ],
                            ""supplies"": [
                                { ""good"": ""propellant"", ""label"": ""reaction mass"", ""category"": ""propellant"", ""unit"": ""t"", ""stowage"": ""stow.propellant"", ""qty"": 20, ""unit_mass_kg"": 1000, ""unit_volume_l"": 1000, ""total_mass_kg"": 20000, ""total_volume_l"": 20000, ""avg_cost_minor"": 4000, ""avg_cost_text"": ""40.00cr"", ""total_cost_minor"": 80000, ""total_cost_text"": ""800.00cr"", ""cost_source"": ""purchased"" }
                            ]
                        }
                    }
                }"));

                hud.InventoryModal.SetOpen(true);
                Assert.IsTrue(hud.InventoryModal.IsOpen);
                Assert.IsTrue(hud.HasHudCanvasModalOpen);
                Assert.AreEqual(4, hud.InventoryModal.VisibleItemCount, "Should display 2 cargo lots + propellant + synthesized provisions");
                Assert.AreEqual("metals", hud.InventoryModal.SelectedGoodId);
                StringAssert.Contains("IC Day 14", hud.InventoryModal.BulletinHeaderSnapshot);
                StringAssert.Contains("10.0 t", hud.InventoryModal.InspectorSummarySnapshot);
                StringAssert.Contains("4.0 m³", hud.InventoryModal.InspectorSummarySnapshot);
                StringAssert.Contains("200.00cr", hud.InventoryModal.InspectorSummarySnapshot);
                StringAssert.Contains("Stickney Yards", hud.InventoryModal.InspectorSummarySnapshot);
                Assert.AreEqual(2, hud.InventoryModal.VisiblePortOfferCount);

                // Clicking Stickney Yards row's PLOT COURSE button raises OnPlotCourseRequested("stickney").
                var offersRoot = FindPath(rootGo.transform, "TacSimCanvas/GameplayHud/InventoryManifestModal/InventorySplitBody/ItemInspectorPane/PortOffersViewport/PortOffersContent");
                var stickneyOffer = offersRoot.Find("PortOffer_stickney");
                Assert.IsNotNull(stickneyOffer);
                stickneyOffer.GetComponentInChildren<Button>(true).onClick.Invoke();
                Assert.AreEqual("stickney", plottedPort);

                // Re-open, filter to ORES, and verify SELL HERE at current port (Ceres).
                hud.InventoryModal.SetOpen(true);
                hud.InventoryModal.SelectCategoryFilter(InventoryCategoryFilter.Ores);
                Assert.AreEqual(1, hud.InventoryModal.VisibleItemCount);
                Assert.AreEqual("carbon_ore", hud.InventoryModal.SelectedGoodId);
                StringAssert.Contains("[MINED]", hud.InventoryModal.InspectorSummarySnapshot);

                var ceresOffer = offersRoot.Find("PortOffer_ceres");
                Assert.IsNotNull(ceresOffer);
                ceresOffer.GetComponentInChildren<Button>(true).onClick.Invoke();
                Assert.AreEqual("carbon_ore", soldGood);

                // Commodity icon helper resolves non-null sprites across distinct commodity families.
                Assert.IsNotNull(TacSimUiTheme.GetCommodityIcon("metals", out _));
                Assert.IsNotNull(TacSimUiTheme.GetCommodityIcon("volatiles", out _));
                Assert.IsNotNull(TacSimUiTheme.GetCommodityIcon("propellant", out _));
                Assert.IsNotNull(TacSimUiTheme.GetCommodityIcon("ammo_he_105", out _));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveA_Sanitizer_ClassifiesSilentUiQueries_AndStripsRawOfferTokensFromChatProse()
        {
            // Read-only UI hydration queries are silent; state mutations and chat are never silent.
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+works"));
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+yard"));
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+market/jobs haul"));
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+market/history tacsim:metals"));
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+ship/orders"));
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+debts"));
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+sortie/crew"));

            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+works/buy 1"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+debts/pay 1"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+market/buy #63=1 go max=20000"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+ship/undock stickney"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("say hello"));

            // Urgent refusals / voyage departures always remain visible in Comms.
            Assert.IsTrue(TacSimUiCommandSanitizer.ShouldAlwaysShowInComms("Clearance granted. Salt Moth is under way."));
            Assert.IsTrue(TacSimUiCommandSanitizer.ShouldAlwaysShowInComms("Refused: insufficient balance."));
            Assert.IsFalse(TacSimUiCommandSanitizer.ShouldAlwaysShowInComms("Works orders (0 open)."));

            // Raw HMAC passage quote tokens are stripped cleanly from graphical chat prose.
            const string rawPassage =
                "I can pay 300.00cr for passage to ceres aboard Phoenix, paid on arrival. If those exact terms suit you, confirm:\n" +
                "+passage/accept #801=30000.1796226491.6d7bbfd72b731839da1fbc99\n" +
                "(Or simply type: +passage/accept #801) Then invite me aboard before you file departure clearance.";
            Assert.IsTrue(TacSimUiCommandSanitizer.TrySanitizeChatProse(rawPassage, out string cleanPassage));
            StringAssert.Contains("300.00cr for passage to ceres", cleanPassage);
            StringAssert.Contains("Accept Passage button", cleanPassage);
            StringAssert.DoesNotContain("6d7bbfd72b731839da1fbc99", cleanPassage);
            StringAssert.DoesNotContain("+passage/accept", cleanPassage);

            // Normal conversational prose passes through unmodified.
            Assert.IsFalse(TacSimUiCommandSanitizer.TrySanitizeChatProse("Good morning, captain.", out string unchanged));
            Assert.AreEqual("Good morning, captain.", unchanged);
        }

        [Test]
        public void WaveB_InteractiveCards_JobsIndustryDebts_AndGraphicalPriceChart()
        {
            var rootGo = new UnityEngine.GameObject("WaveBInteractiveCardsTest");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.CharacterSheet.OnCommandRequested += cmd => emitted.Add(cmd);

                // 1. 24-Week Graphical Chart bars + Open Debt Cards with 1-click PAY NOW
                hud.EconomyPanels.IngestTabEchoLines(TradeTerminalTab.History, new[]
                {
                    "House prices of Volatiles here, by IC week, newest first (3):",
                    "  this IC week: ask 110.00 cr, bid 92.00 cr",
                    "  last IC week: ask 105.00 cr, bid 88.00 cr",
                    "  2 IC weeks ago: ask 100.00 cr, bid 84.00 cr",
                    "Your debts:",
                    "  #14  350.00cr to Ceres Port Watch (delinquent) — +debts/pay 14"
                });
                Assert.AreEqual(6, hud.EconomyPanels.RenderedChartBarCount, "3 weeks x (ask+bid) = 6 graphical chart bars");
                Assert.AreEqual(1, hud.EconomyPanels.ParsedDebtCount);
                var payDebtCardBtn = FindButton(hud.EconomyPanels.HistoryTabBody.transform, "PAY NOW");
                Assert.IsNotNull(payDebtCardBtn);
                payDebtCardBtn.onClick.Invoke();
                CollectionAssert.DoesNotContain(emitted, "+debts/pay 14");
                FindButton(hud.EconomyPanels.HistoryTabBody.transform, "CONFIRM PAY").onClick.Invoke();
                CollectionAssert.Contains(emitted, "+debts/pay 14");

                // 2. Jobs Board interactive cards with 1-click ACCEPT HAUL & HIRE CREW
                emitted.Clear();
                hud.EconomyPanels.IngestTabEchoLines(TradeTerminalTab.Jobs, new[]
                {
                    "Jobs on this board (2):",
                    "Haul: 10 t metals to Stickney Yards. Pays 600.00cr, bond 150.00cr.",
                    "  5 IC days from acceptance; posted by Freeport Exchange. Take it: +haul/accept 42",
                    "Tomas Lindholm (#802): unit operator; duties: scout; hiring port: ceres",
                    "Accept: +sortie/hire #802"
                });
                Assert.AreEqual(2, hud.EconomyPanels.ParsedJobCardCount);
                FindButton(hud.EconomyPanels.JobsTabBody.transform, "ACCEPT HAUL").onClick.Invoke();
                FindButton(hud.EconomyPanels.JobsTabBody.transform, "CONFIRM").onClick.Invoke();
                FindButton(hud.EconomyPanels.JobsTabBody.transform, "HIRE CREW").onClick.Invoke();
                FindButton(hud.EconomyPanels.JobsTabBody.transform, "CONFIRM").onClick.Invoke();
                CollectionAssert.Contains(emitted, "+haul/accept 42 go");
                CollectionAssert.Contains(emitted, "+sortie/hire #802");

                // 3. Industry Works/Shipyard active order cards with 1-click PAY BILL & COMMISSION
                emitted.Clear();
                hud.EconomyPanels.IngestTabEchoLines(TradeTerminalTab.Industry, new[]
                {
                    "The yard here: 2 slots, 1 free.",
                    "  Order 7: dray_p x1, booked, short 55 industrial_parts.",
                    "  Order 8: dray x1, delivered, ready to collect."
                });
                Assert.AreEqual(2, hud.EconomyPanels.ParsedIndustryOrderCount);
                FindButton(hud.EconomyPanels.IndustryTabBody.transform, "PAY BILL").onClick.Invoke();
                FindButton(hud.EconomyPanels.IndustryTabBody.transform, "CONFIRM").onClick.Invoke();
                FindButton(hud.EconomyPanels.IndustryTabBody.transform, "COMMISSION").onClick.Invoke();
                CollectionAssert.Contains(emitted, "+yard/buy 7");
                CollectionAssert.Contains(emitted, "+yard/collect 8");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveC_ShipDossierHoldCrateBar_DockedTurnaround_AndSolarMapPreflightDrawer()
        {
            var rootGo = new UnityEngine.GameObject("WaveCShipDossierAndMapPreflightTest");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();
                var trade = new TacSimTradeAndShipState();
                hud.BindTradeState(trade);

                var turnaroundCmds = new List<string>();
                hud.InventoryModal.OnTurnaroundCommandsRequested += cmds => turnaroundCmds.AddRange(cmds);
                string openedSystem = null;
                hud.InventoryModal.OnOpenShipSystemRequested += s => openedSystem = s;

                var mapTurnaroundCmds = new List<string>();
                hud.SolarMap.OnTurnaroundCommandsRequested += cmds => mapTurnaroundCmds.AddRange(cmds);

                // Hydrate ship with 2 cargo lots, partial fuel (20/80t), partial stores (2/120d), local fuel/stores asks, and live daily bulletin
                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true,
                    ""venue"": ""ceres"",
                    ""credits_minor"": 500000,
                    ""credits_text"": ""5000.00cr"",
                    ""listings"": [
                        { ""id"": 501, ""side"": ""ask"", ""good"": ""propellant"", ""good_label"": ""Reaction Mass"", ""available_qty"": 100, ""unit_price_minor"": 1200, ""price_text"": ""12.00cr"", ""vendor_name"": ""Occator Tankage"" },
                        { ""id"": 502, ""side"": ""ask"", ""good"": ""provisions"", ""good_label"": ""Voyage Provisions"", ""available_qty"": 100, ""unit_price_minor"": 1500, ""price_text"": ""15.00cr"", ""vendor_name"": ""Co-op Chandlery"" }
                    ],
                    ""market_bulletins"": {
                        ""published_ic_day"": 21,
                        ""age_ic_hours"": 2,
                        ""cadence"": ""daily"",
                        ""by_good"": {
                            ""metals"": [
                                { ""venue"": ""stickney"", ""port_id"": ""stickney"", ""port_name"": ""Stickney Yards"", ""best_bid_minor"": 31000, ""best_bid_text"": ""310.00cr"", ""best_bid_qty"": 50, ""is_current_port"": false }
                            ]
                        }
                    },
                    ""ship"": {
                        ""hull_id"": ""#99"",
                        ""hull_name"": ""Salt Moth"",
                        ""docked"": true,
                        ""port"": ""ceres"",
                        ""stowage"": {
                            ""cargo_kg"": 15000, ""cargo_limit_kg"": 100000,
                            ""cargo_l"": 7000, ""cargo_limit_l"": 120000,
                            ""tank_kg"": 20000, ""tank_limit_kg"": 80000,
                            ""stores_days"": 2, ""stores_limit_days"": 120,
                            ""items"": [
                                { ""good"": ""metals"", ""label"": ""Metal Concentrate"", ""qty"": 10, ""unit"": ""t"", ""unit_mass_kg"": 1000, ""total_mass_kg"": 10000, ""total_volume_l"": 4000 },
                                { ""good"": ""carbon_ore"", ""label"": ""Carbon Ore"", ""qty"": 5, ""unit"": ""t"", ""unit_mass_kg"": 1000, ""total_mass_kg"": 5000, ""total_volume_l"": 3000 }
                            ]
                        }
                    }
                }"));

                // 1. Visual Hold Bay Crate Bar shows 2 clickable crates and selects Carbon Ore on click
                hud.InventoryModal.SetOpen(true);
                Assert.AreEqual(2, hud.InventoryModal.HoldCrateSegmentCount);
                StringAssert.Contains("15/100t", hud.InventoryModal.HoldCrateBarSnapshot);
                Assert.IsTrue(hud.InventoryModal.ClickHoldCrateSegment(1));
                Assert.AreEqual("carbon_ore", hud.InventoryModal.SelectedGoodId);

                // 2. 1-Click Docked Turnaround computes fuel (+60t to 80t) & stores (+28d to 30d) atomic buys
                StringAssert.Contains("TURNAROUND:", hud.InventoryModal.TurnaroundStatusSnapshot);
                Assert.IsTrue(hud.InventoryModal.TriggerTurnaroundAll());
                Assert.AreEqual(2, turnaroundCmds.Count);
                Assert.AreEqual("+market/buy #501=60 go max=72000", turnaroundCmds[0]);
                Assert.AreEqual("+market/buy #502=28 go max=42000", turnaroundCmds[1]);

                // 3. Bulletin-aware destination payout uses live Stickney bulletin bid (310cr/t * 10t = 3100cr; Review B-139: unquoted carbon_ore is not fabricated from static fallback when live bulletins exist)
                Assert.IsTrue(trade.TryEstimateDestinationCargoPayout("stickney", out var payout));
                Assert.AreEqual(310000L, payout.EstimatedGrossMinor);

                // 4. Solar Map 3-icon Preflight Drawer shows shortfall for Stickney route (50t fuel, 5d stores) & inline turnaround buys exact route deficit (+30t fuel, +3d stores)
                hud.SolarMap.ApplyChartFrame(TacSim.Space.TacSimSolarChartFrame.FromJson(JsonNode.Parse(@"{
                    ""chart"": {
                        ""vantage"": { ""body"": ""ceres"", ""port"": ""Ceres Freeport"" },
                        ""bodies"": [
                            { ""id"": ""ceres"", ""label"": ""Ceres"", ""r_au"": 2.77, ""here"": true },
                            { ""id"": ""mars"", ""label"": ""Mars"", ""r_au"": 1.52 },
                            { ""id"": ""phobos"", ""label"": ""Phobos"", ""parent"": ""mars"", ""r_au"": 1.52 }
                        ],
                        ""routes"": [
                            {
                                ""to"": ""stickney"",
                                ""venue"": ""stickney"",
                                ""body"": ""phobos"",
                                ""loaded"": { ""total_s"": 356451, ""burn_t"": 50, ""crew_days"": 5 }
                            }
                        ]
                    }
                }")));
                hud.SolarMap.SelectBody("phobos", "stickney");
                Assert.IsFalse(hud.SolarMap.PreflightFuelReady);
                Assert.IsFalse(hud.SolarMap.PreflightStoresReady);
                StringAssert.Contains("✗ FUEL 20/50t (+30t)", hud.SolarMap.PreflightDrawerSnapshot);
                StringAssert.Contains("✗ STORES 2/5d (+3d)", hud.SolarMap.PreflightDrawerSnapshot);
                StringAssert.Contains("CARGO ~3100cr", hud.SolarMap.PreflightDrawerSnapshot);
                Assert.IsTrue(hud.SolarMap.HasInlineTurnaroundFix);
                Assert.IsTrue(hud.SolarMap.TriggerInlineTurnaroundFix());
                Assert.AreEqual(2, mapTurnaroundCmds.Count);
                Assert.AreEqual("+market/buy #501=30 go max=36000", mapTurnaroundCmds[0]);
                Assert.AreEqual("+market/buy #502=3 go max=4500", mapTurnaroundCmds[1]);

                // 5. Ship systems quick link raises OnOpenShipSystemRequested
                var worksQuickBtn = FindButton(rootGo.transform, "WORKS / YARD");
                Assert.IsNotNull(worksQuickBtn);
                worksQuickBtn.onClick.Invoke();
                Assert.AreEqual("industry", openedSystem);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveD_TradeDeltaFloatingCallouts_OrbitalCollarReticle_AndSurfacePipelineStrip()
        {
            var rootGo = new UnityEngine.GameObject("WaveDMiningAndDeltasTest");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();
                var trade = new TacSimTradeAndShipState();
                hud.BindTradeState(trade);

                // 1. P5: Initial hydration sets baseline without spamming floating callouts
                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true,
                    ""venue"": ""ceres"",
                    ""credits_minor"": 500000,
                    ""credits_text"": ""5000.00cr"",
                    ""ship"": {
                        ""hull_id"": ""#99"",
                        ""stowage"": {
                            ""cargo_kg"": 0, ""cargo_limit_kg"": 100000,
                            ""tank_kg"": 20000, ""tank_limit_kg"": 80000,
                            ""stores_days"": 5, ""stores_limit_days"": 120,
                            ""items"": []
                        }
                    }
                }"));
                Assert.AreEqual(0, trade.LastTradeDeltas.Count);
                Assert.AreEqual(0, hud.FloatingCallouts.ActivePopupCount);

                // Subsequent purchase emits Credit, Propellant, Provisions, and Cargo delta floating callouts
                var observed = new List<TradeStateDelta>();
                trade.OnTradeDeltasDetected += d => observed.AddRange(d);
                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true,
                    ""venue"": ""ceres"",
                    ""credits_minor"": 420000,
                    ""credits_text"": ""4200.00cr"",
                    ""ship"": {
                        ""hull_id"": ""#99"",
                        ""stowage"": {
                            ""cargo_kg"": 3000, ""cargo_limit_kg"": 100000,
                            ""tank_kg"": 30000, ""tank_limit_kg"": 80000,
                            ""stores_days"": 15, ""stores_limit_days"": 120,
                            ""items"": [
                                { ""good"": ""metals"", ""label"": ""Metal Concentrate"", ""qty"": 3, ""unit"": ""t"", ""unit_mass_kg"": 1000, ""total_mass_kg"": 3000 }
                            ]
                        }
                    }
                }"));
                Assert.AreEqual(4, observed.Count);
                Assert.IsTrue(observed.Exists(x => x.Kind == TradeStateDeltaKind.Credits && x.FormattedText.Contains("-800.00cr")));
                Assert.IsTrue(observed.Exists(x => x.Kind == TradeStateDeltaKind.Propellant && x.FormattedText == "+10t Propellant"));
                Assert.IsTrue(observed.Exists(x => x.Kind == TradeStateDeltaKind.Provisions && x.FormattedText == "+10d Provisions"));
                Assert.IsTrue(observed.Exists(x => x.Kind == TradeStateDeltaKind.Cargo && x.FormattedText == "+3t Metal Concentrate"));
                Assert.AreEqual(4, hud.FloatingCallouts.ActivePopupCount);

                // 2. P4: Orbital Mining Collar Reticle transitions closing -> in collar -> matched/extract
                var emitted = new List<string>();
                hud.Overlays.OnCommandRequested += cmd => emitted.Add(cmd);

                hud.Overlays.UpdateOrbitalTargetReadout("A", null, matchedRockId: null, approachingRockId: "A", rockRangeMeters: 8500.0, rockRelSpeedMps: 18.0);
                Assert.IsTrue(hud.Overlays.IsOrbitalCollarVisible);
                Assert.IsFalse(hud.Overlays.OrbitalCollarInEnvelope);
                Assert.AreEqual("MATCH VELOCITY", hud.Overlays.OrbitalCollarPrimaryLabel);
                StringAssert.Contains("8500 m", hud.Overlays.OrbitalCollarSnapshot);

                hud.Overlays.UpdateOrbitalTargetReadout("A", null, matchedRockId: null, approachingRockId: "A", rockRangeMeters: 1400.0, rockRelSpeedMps: 2.2);
                Assert.IsTrue(hud.Overlays.OrbitalCollarInEnvelope);
                StringAssert.Contains("IN COLLAR", hud.Overlays.OrbitalCollarSnapshot);
                Assert.IsTrue(hud.Overlays.TriggerOrbitalCollarPrimaryAction());
                Assert.AreEqual("space:helm_match", emitted[emitted.Count - 1]);

                hud.Overlays.UpdateOrbitalTargetReadout("A", null, matchedRockId: "A", approachingRockId: null, rockRangeMeters: 800.0, rockRelSpeedMps: 0.1);
                Assert.AreEqual("EXTRACT ORE", hud.Overlays.OrbitalCollarPrimaryLabel);
                Assert.IsTrue(hud.Overlays.TriggerOrbitalCollarPrimaryAction());
                Assert.AreEqual("space:mine_laser", emitted[emitted.Count - 1]);

                // 3. P4: Surface Prospecting 4-Stage Pipeline Strip highlights Scan -> Recover based on live hopper/readings
                var surfGo = new UnityEngine.GameObject("WaveDSurfaceTest");
                surfGo.transform.SetParent(rootGo.transform, false);
                var surf = surfGo.AddComponent<TacSim.Surface.SurfaceMiningController>();
                surf.BuildSurfaceStage(null, "occator_rim");
                surf.EnterSurfaceMode();
                hud.Overlays.BindControllers(surf, null, null);
                surf.ApplySiteMapFrame(JsonNode.Parse(@"{
                    ""width"": 4, ""height"": 4, ""cell_cm"": 1000, ""origin_cell"": [10, 10], ""you"": [2, 2],
                    ""rows"": [[["","", 4]], [["","", 4]], [["","", 4]], [["","", 4]]],
                    ""site"": { ""site"": ""Occator Rim"", ""addressed"": 1, ""marks"": { ""hull"": [1, 1] }, ""rigs"": [{""slot"":1,""cell"":[12,12],""charge_pct"":90,""hopper"":""2 of 6 t""}] }
                }"));
                hud.Overlays.RefreshSurfaceHud();
                Assert.AreEqual(3, hud.Overlays.SurfacePipelineStageIndex, "Hopper loaded (2t) should highlight stage 4 (RECOVER)");
                StringAssert.Contains("▸ 4. RECOVER", hud.Overlays.SurfacePipelineSnapshot);
                Assert.IsTrue(hud.Overlays.TriggerSurfacePipelineNextStage());
                Assert.AreEqual("surface:recover", emitted[emitted.Count - 1]);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveE_BulletinArbitragePlanner_AndInteractiveSailingPlanCards()
        {
            var rootGo = new UnityEngine.GameObject("WaveEArbitrageAndSailingTest");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();
                var trade = new TacSimTradeAndShipState();
                hud.BindTradeState(trade);
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.CharacterSheet.OnCommandRequested += cmd => emitted.Add(cmd);

                // 1. Live Daily Bulletin Arbitrage ranks top remote opportunities across commodities & ports
                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true,
                    ""venue"": ""ceres"",
                    ""credits_minor"": 300000,
                    ""credits_text"": ""3000.00cr"",
                    ""listings"": [
                        { ""id"": 701, ""side"": ""ask"", ""good"": ""metals"", ""good_label"": ""Metal Concentrate"", ""available_qty"": 15, ""unit_price_minor"": 20000, ""price_text"": ""200.00cr"", ""vendor_name"": ""Freeport Metals"" },
                        { ""id"": 702, ""side"": ""ask"", ""good"": ""volatiles"", ""good_label"": ""Volatiles & Ice"", ""available_qty"": 20, ""unit_price_minor"": 9000, ""price_text"": ""90.00cr"", ""vendor_name"": ""Occator Ice"" }
                    ],
                    ""market_bulletins"": {
                        ""published_ic_day"": 25,
                        ""age_ic_hours"": 2,
                        ""cadence"": ""daily"",
                        ""by_good"": {
                            ""metals"": [
                                { ""venue"": ""stickney"", ""port_id"": ""stickney"", ""port_name"": ""Stickney Yards"", ""best_bid_minor"": 27000, ""best_bid_text"": ""270.00cr"", ""best_bid_qty"": 40, ""is_current_port"": false }
                            ],
                            ""volatiles"": [
                                { ""venue"": ""luna"", ""port_id"": ""luna"", ""port_name"": ""Aitken Highport"", ""best_bid_minor"": 18000, ""best_bid_text"": ""180.00cr"", ""best_bid_qty"": 30, ""is_current_port"": false }
                            ]
                        }
                    },
                    ""ship"": {
                        ""hull_id"": ""#99"",
                        ""hull_name"": ""Salt Moth"",
                        ""docked"": true,
                        ""port"": ""ceres"",
                        ""stowage"": {
                            ""cargo_kg"": 0, ""cargo_limit_kg"": 100000,
                            ""cargo_l"": 0, ""cargo_limit_l"": 120000,
                            ""tank_kg"": 60000, ""tank_limit_kg"": 80000,
                            ""stores_days"": 40, ""stores_limit_days"": 120,
                            ""items"": []
                        }
                    }
                }"));

                var opps = trade.ComputeBulletinArbitrageOpportunities(maxResults: 3);
                Assert.AreEqual(2, opps.Count);
                Assert.IsTrue(opps[0].IsBulletinBacked);
                // Volatiles -> Luna: 20 units * 90cr/u = +1800cr profit > Metals -> Stickney: 15 units * 70cr/u = +1050cr
                Assert.AreEqual("luna", opps[0].DestinationPortId);
                Assert.AreEqual(20, opps[0].Quantity);
                Assert.AreEqual(180000L, opps[0].EstimatedProfitMinor);
                Assert.AreEqual("stickney", opps[1].DestinationPortId);
                Assert.AreEqual(15, opps[1].Quantity);

                // Exchange banner surfaces the #1 bulletin run and 1-click Plot -> Luna switches to Sailing Plan + plans route
                hud.OpenTradeAndSailingModal("Ceres Freeport", openSailingTab: false);
                Assert.IsTrue(hud.TriggerExchangeProfitLoadPlotForTests());
                CollectionAssert.Contains(emitted, "+ship/plan luna");

                // 2. Filed Sailing Plan Itinerary Cards parse exact +ship/orders output & dispatch Skip/Strike/Pause/Resume
                emitted.Clear();
                trade.IngestServerLine("The Salt Moth's sailing plan (DR-01), revision 4: running.", 1f, out _);
                trade.IngestServerLine("  1. buy 20t volatiles — next, at Ceres Freeport", 1f, out _);
                trade.IngestServerLine("  2. depart luna — pending", 1f, out _);
                trade.IngestServerLine("  3. sell 20t volatiles — done, at Aitken Highport", 1f, out _);
                trade.IngestServerLine("Next due: order 1 at Ceres Freeport", 1f, out _);
                hud.SwitchTradeTerminalTab(TradeTerminalTab.Sailing, autoQuery: false);

                Assert.AreEqual(3, hud.ParsedSailingOrderCount);
                Assert.AreEqual("running", hud.SailingPlanStateSnapshot);

                Assert.IsTrue(hud.TriggerStrikeSailingOrderForTests(2));
                CollectionAssert.DoesNotContain(emitted, "+ship/order del 2");
                Assert.IsTrue(hud.TriggerStrikeSailingOrderForTests(2));
                CollectionAssert.Contains(emitted, "+ship/order del 2");

                Assert.IsTrue(hud.TriggerToggleSailingPlanPauseForTests());
                CollectionAssert.Contains(emitted, "+ship/order pause");

                // Paused plan notice flips toggle CTA to +ship/order resume
                emitted.Clear();
                trade.IngestServerLine("The sailing plan is paused; nothing more runs until +ship/order resume.", 2f, out _);
                hud.SwitchTradeTerminalTab(TradeTerminalTab.Sailing, autoQuery: false);
                Assert.AreEqual("paused", hud.SailingPlanStateSnapshot);
                Assert.IsTrue(hud.TriggerToggleSailingPlanPauseForTests());
                CollectionAssert.Contains(emitted, "+ship/order resume");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveF_CoopBuyoutProgressMeter_AndActiveCrewPassengerRoster()
        {
            var rootGo = new UnityEngine.GameObject("WaveFCoopAndRosterTest");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();
                var trade = new TacSimTradeAndShipState();
                hud.BindTradeState(trade);
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.CharacterSheet.OnCommandRequested += cmd => emitted.Add(cmd);

                // 1. Partial Co-op Statement (74% funded) -> Buyout meter shows shortfall & blocks Buy Out
                trade.IngestServerLine("Statement: the Salt Moth (DR-01), First Captain program.", 1f, out _);
                trade.IngestServerLine("  Terms: stake 25,000.00cr; 150‰ of trading margin; buyout 25,000.00cr.", 1f, out _);
                trade.IngestServerLine("  Sales: 4; margin 6,000.00cr; Co-op share paid 900.00cr.", 1f, out _);
                trade.IngestServerLine("  Cash: 18,500.00cr available; the buyout is 25,000.00cr.", 1f, out _);
                trade.IngestServerLine("  Charter: in force.", 1f, out _);

                hud.CharacterSheet.SetOpen(true);
                hud.CharacterSheet.SelectTab(CharacterSheetTab.ShipCargo);
                Assert.AreEqual(74, hud.CharacterSheet.CoopProgressPct);
                Assert.IsFalse(hud.CharacterSheet.CoopCanBuyout);
                StringAssert.Contains("74%", hud.CharacterSheet.CoopBuyoutProgressSnapshot);
                StringAssert.Contains("6500.00cr remaining", hud.CharacterSheet.CoopBuyoutProgressSnapshot);
                Assert.IsFalse(hud.CharacterSheet.TriggerCoopBuyoutForTests());

                // 2. Funded Co-op Statement (100% funded) -> Enables 1-click +coop/buyout and +coop/release
                trade.IngestServerLine("Statement: the Salt Moth (DR-01), First Captain program.", 2f, out _);
                trade.IngestServerLine("  Terms: stake 25,000.00cr; 150‰ of trading margin; buyout 25,000.00cr.", 2f, out _);
                trade.IngestServerLine("  Sales: 9; margin 16,000.00cr; Co-op share paid 2,400.00cr.", 2f, out _);
                trade.IngestServerLine("  Cash: 27,500.00cr available; the buyout is 25,000.00cr.", 2f, out _);
                trade.IngestServerLine("  Charter: in force.", 2f, out _);
                hud.CharacterSheet.RefreshContents();

                Assert.AreEqual(100, hud.CharacterSheet.CoopProgressPct);
                Assert.IsTrue(hud.CharacterSheet.CoopCanBuyout);
                StringAssert.Contains("READY TO BUY OUT", hud.CharacterSheet.CoopBuyoutProgressSnapshot);
                // B-025: each asks again. The buyout shows what it pays, and the release names what it gives up.
                emitted.Clear();
                Assert.IsTrue(hud.CharacterSheet.TriggerCoopBuyoutForTests());
                Assert.AreEqual("CONFIRM: PAY 25,000.00cr", hud.CharacterSheet.CoopBuyoutLabelSnapshot);
                Assert.IsTrue(hud.CharacterSheet.TriggerCoopReleaseForTests());
                Assert.AreEqual("BUY OUT HULL", hud.CharacterSheet.CoopBuyoutLabelSnapshot);
                hud.CharacterSheet.RefreshContents();
                StringAssert.Contains("gives up Salt Moth, with the fuel and stores aboard", hud.CharacterSheet.CoopHeaderSnapshot);
                Assert.AreEqual(0, emitted.Count);
                Assert.IsTrue(hud.CharacterSheet.TriggerCoopReleaseForTests());
                CollectionAssert.AreEqual(new[] { "+coop/release" }, emitted);
                Assert.IsTrue(hud.CharacterSheet.TriggerCoopBuyoutForTests());
                hud.CharacterSheet.SetOpen(false);
                hud.CharacterSheet.SetOpen(true);
                Assert.IsTrue(hud.CharacterSheet.TriggerCoopBuyoutForTests());
                Assert.AreEqual(1, emitted.Count, "a press does not outlive the sheet");
                Assert.IsTrue(hud.CharacterSheet.TriggerCoopBuyoutForTests());
                CollectionAssert.AreEqual(new[] { "+coop/release", "+coop/buyout" }, emitted);

                // 3. Active Crew Contracts & Booked Passengers render interactive Roster Cards inside Jobs & Crew tab
                emitted.Clear();
                hud.EconomyPanels.IngestTabEchoLines(TradeTerminalTab.Jobs, new[]
                {
                    "Crew contract — NPC #802; employer #12; unit operator; duties: scout; hiring port: ceres.",
                    "Wage: 120.00cr an IC day to Ceres Port Watch, from the employer's account; 0.00cr in arrears.",
                    "Leila Mensah-Kovács: fare reserved; ready to board. Passage to stickney aboard Salt Moth; agreed fare 300.00cr."
                });
                Assert.AreEqual(1, hud.EconomyPanels.ParsedActiveCrewCount);
                Assert.AreEqual(1, hud.EconomyPanels.ParsedPassengerCount);

                FindButton(hud.EconomyPanels.JobsTabBody.transform, "BOARD").onClick.Invoke();
                FindButton(hud.EconomyPanels.JobsTabBody.transform, "UNSEAT").onClick.Invoke();
                FindButton(hud.EconomyPanels.JobsTabBody.transform, "DISCHARGE").onClick.Invoke();
                FindButton(hud.EconomyPanels.JobsTabBody.transform, "CONFIRM").onClick.Invoke();
                FindButton(hud.EconomyPanels.JobsTabBody.transform, "BOARD PASSENGER").onClick.Invoke();
                FindButton(hud.EconomyPanels.JobsTabBody.transform, "CANCEL").onClick.Invoke();
                FindButton(hud.EconomyPanels.JobsTabBody.transform, "CONFIRM").onClick.Invoke();

                CollectionAssert.Contains(emitted, "+sortie/board #802");
                CollectionAssert.Contains(emitted, "+sortie/unseat #802");
                CollectionAssert.Contains(emitted, "+sortie/discharge #802");
                CollectionAssert.Contains(emitted, "+passage/board Leila Mensah-Kovács");
                CollectionAssert.Contains(emitted, "+passage/cancel Leila Mensah-Kovács");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveG_ActiveContractsPortfolio_AndPersonalMarketDeskCards()
        {
            var rootGo = new UnityEngine.GameObject("WaveGContractsAndMarketDeskTest");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);

                // 1. Active Contracts Portfolio parses +haul, +escort, +survey, +salvage/jobs & dispatches 1-click CTAs
                hud.EconomyPanels.IngestTabEchoLines(TradeTerminalTab.Jobs, new[]
                {
                    "Your hauls, posted and taken:",
                    "  H-42  10 metals on hire from Ceres Freeport to Stickney Yards: aboard, held for the job",
                    "Your escorts:",
                    "  E-11  Salt Moth, escorted on Ceres to Stickney: posted, waiting for an escort",
                    "Occator survey commissions — one payment per entry; one active commission per account.",
                    "ahuna-a: Ahuna Flank, block A — 500.00cr, 28 IC days; yours: 64/256 pockets; reward escrowed; due IC 142.",
                    "Open retrieval jobs:",
                    "  R-7  Stray Rig — lies Occator Rim; to Ceres Freeport; fee 800.00cr; 14 IC days left"
                });
                Assert.AreEqual(4, hud.EconomyPanels.ParsedActiveContractCount);

                FindButton(hud.EconomyPanels.JobsTabBody.transform, "DELIVER HAUL").onClick.Invoke();
                FindButton(hud.EconomyPanels.JobsTabBody.transform, "CONFIRM").onClick.Invoke();
                FindButton(hud.EconomyPanels.JobsTabBody.transform, "WITHDRAW").onClick.Invoke();
                FindButton(hud.EconomyPanels.JobsTabBody.transform, "CONFIRM").onClick.Invoke();
                FindButton(hud.EconomyPanels.JobsTabBody.transform, "CANCEL SURVEY").onClick.Invoke();
                FindButton(hud.EconomyPanels.JobsTabBody.transform, "CONFIRM").onClick.Invoke();
                FindButton(hud.EconomyPanels.JobsTabBody.transform, "ACCEPT RETRIEVAL").onClick.Invoke();
                FindButton(hud.EconomyPanels.JobsTabBody.transform, "CONFIRM").onClick.Invoke();

                CollectionAssert.Contains(emitted, "+haul/deliver H-42 go");
                CollectionAssert.Contains(emitted, "+escort/withdraw E-11 go");
                CollectionAssert.Contains(emitted, "+survey/cancel ahuna-a go");
                CollectionAssert.Contains(emitted, "+salvage/accept R-7 go");

                // 2. Personal Market Desk parses +market/mine & +market/orders with 1-click WITHDRAW & ACCEPT QUOTE
                emitted.Clear();
                hud.EconomyPanels.IngestTabEchoLines(TradeTerminalTab.History, new[]
                {
                    "Your listings:",
                    "#301 Metal Concentrate — 10 × 240.00cr [ceres] at Captain",
                    "#302 Volatiles — wanted 15 × 95.00cr [ceres] by Captain",
                    "You hold 2 of the 12 listings a seller may.",
                    "#88 5 × 200.00cr = 1000.00cr — open until 999999"
                });
                Assert.AreEqual(2, hud.EconomyPanels.ParsedPersonalListingCount);
                Assert.AreEqual(1, hud.EconomyPanels.ParsedOpenQuoteCount);

                var withdrawBtn = FindButton(hud.EconomyPanels.HistoryTabBody.transform, "WITHDRAW");
                withdrawBtn.onClick.Invoke();
                CollectionAssert.DoesNotContain(emitted, "+market/withdraw 301");
                withdrawBtn.onClick.Invoke();
                FindButton(hud.EconomyPanels.HistoryTabBody.transform, "ACCEPT QUOTE").onClick.Invoke();
                CollectionAssert.DoesNotContain(emitted, "+market/accept #88");
                FindButton(hud.EconomyPanels.HistoryTabBody.transform, "CONFIRM ACCEPT").onClick.Invoke();
                CollectionAssert.Contains(emitted, "+market/withdraw 301");
                CollectionAssert.Contains(emitted, "+market/accept #88");

                // 3. Personal post formatter converts human credits into server minor units
                Assert.AreEqual("+market/post #99 price=250000 days=7", TacSimEconomyParsers.FormatPersonalPostCommand("#99", 2500m, 7));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveH_PortLockerDualPaneTransfer_AndCharterLockGuard()
        {
            var rootGo = new UnityEngine.GameObject("WaveHPortLockerTest");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();
                var trade = new TacSimTradeAndShipState();
                hud.BindTradeState(trade);
                var emitted = new List<string>();
                hud.InventoryModal.OnTransferCommandRequested += cmd => emitted.Add(cmd);

                // 1. Chartered hull blocks Hold -> Locker while allowing Locker -> Hold
                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true,
                    ""venue"": ""ceres"",
                    ""credits_minor"": 500000,
                    ""credits_text"": ""5000.00cr"",
                    ""ship"": {
                        ""hull_id"": ""#99"",
                        ""hull_name"": ""Salt Moth"",
                        ""docked"": true,
                        ""port"": ""ceres"",
                        ""stowage"": {
                            ""vault_id"": 401,
                            ""charter_locked"": true,
                            ""cargo_kg"": 5000, ""cargo_limit_kg"": 100000,
                            ""cargo_l"": 2000, ""cargo_limit_l"": 120000,
                            ""tank_kg"": 40000, ""tank_limit_kg"": 80000,
                            ""stores_days"": 20, ""stores_limit_days"": 120,
                            ""items"": [
                                { ""good"": ""metals"", ""label"": ""Metal Concentrate"", ""qty"": 5, ""unit"": ""t"", ""unit_mass_kg"": 1000, ""total_mass_kg"": 5000 }
                            ]
                        }
                    },
                    ""locker"": {
                        ""open"": true,
                        ""venue"": ""ceres"",
                        ""vault_id"": 502,
                        ""mass_kg"": 3000, ""mass_limit_kg"": 20000,
                        ""volume_l"": 1200, ""volume_limit_l"": 40000,
                        ""rate_minor"": 300, ""rate_text"": ""3.00cr"",
                        ""arrears_minor"": 0, ""arrears_text"": ""0.00cr"",
                        ""items"": [
                            { ""good"": ""structural_alloys"", ""label"": ""Structural Alloys"", ""qty"": 3, ""unit"": ""t"", ""unit_mass_kg"": 1000, ""total_mass_kg"": 3000 }
                        ]
                    }
                }"));

                hud.InventoryModal.SetOpen(true);
                hud.InventoryModal.SetLockerViewOpen(true);
                Assert.IsTrue(hud.InventoryModal.IsLockerViewOpen);
                Assert.AreEqual(1, hud.InventoryModal.VisibleLockerItemCount);
                StringAssert.Contains("CHARTER HOLD", hud.InventoryModal.LockerSummarySnapshot);
                Assert.IsFalse(hud.InventoryModal.TriggerTransferToLockerForTests("metals", 2));
                Assert.IsTrue(hud.InventoryModal.TriggerTransferToHoldForTests("structural_alloys", 2));
                CollectionAssert.Contains(emitted, "@inv/move 502/structural_alloys:2=401");

                // 2. Owned hull (charter_locked: false) unlocks Hold -> Locker transfer
                emitted.Clear();
                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true,
                    ""venue"": ""ceres"",
                    ""ship"": {
                        ""hull_id"": ""#99"",
                        ""stowage"": {
                            ""vault_id"": 401,
                            ""charter_locked"": false,
                            ""cargo_kg"": 5000, ""cargo_limit_kg"": 100000,
                            ""items"": [
                                { ""good"": ""metals"", ""label"": ""Metal Concentrate"", ""qty"": 5, ""unit"": ""t"", ""unit_mass_kg"": 1000, ""total_mass_kg"": 5000 }
                            ]
                        }
                    }
                }"));
                Assert.IsTrue(hud.InventoryModal.TriggerTransferToLockerForTests("metals", 4));
                CollectionAssert.Contains(emitted, "@inv/move 401/metals:4=502");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveI_StandingOrderLegBuilder_AndMultiLegArbitrageLoop()
        {
            TacSimFeatureSwitches.SetTradeLoopsForTests(true);
            var rootGo = new UnityEngine.GameObject("WaveIOrderBuilderTest");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();
                var trade = new TacSimTradeAndShipState();
                hud.BindTradeState(trade);
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);

                // 1. Canonical +ship/order leg builder enforces server rules (fill consumables only, all sell only)
                Assert.AreEqual("+ship/order buy propellant fill short=partial",
                    TacSimEconomyParsers.FormatSailingOrderLegCommand("buy", "propellant", 1, "fill", 0, "partial"));
                Assert.AreEqual(string.Empty,
                    TacSimEconomyParsers.FormatSailingOrderLegCommand("buy", "metals", 1, "fill", 0, "partial"));
                Assert.AreEqual("+ship/order sell metals all min=260 short=hold",
                    TacSimEconomyParsers.FormatSailingOrderLegCommand("sell", "metals", 10, "all", 260, "hold"));
                Assert.AreEqual("+ship/order depart stickney via=kirkwood",
                    TacSimEconomyParsers.FormatSailingOrderLegCommand("depart", destPortId: "stickney", viaKirkwood: true));
                Assert.AreEqual("+ship/order stop",
                    TacSimEconomyParsers.FormatSailingOrderLegCommand("stop"));

                // 2. 1-click Queue Full Loop from Daily Bulletin Arbitrage queues buy -> depart -> sell all
                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true,
                    ""venue"": ""ceres"",
                    ""credits_minor"": 300000,
                    ""listings"": [
                        { ""id"": 702, ""side"": ""ask"", ""good"": ""volatiles"", ""good_label"": ""Volatiles & Ice"", ""available_qty"": 20, ""unit_price_minor"": 9000, ""price_text"": ""90.00cr"", ""vendor_name"": ""Occator Ice"" }
                    ],
                    ""market_bulletins"": {
                        ""published_ic_day"": 25,
                        ""age_ic_hours"": 2,
                        ""cadence"": ""daily"",
                        ""by_good"": {
                            ""volatiles"": [
                                { ""venue"": ""luna"", ""port_id"": ""luna"", ""port_name"": ""Aitken Highport"", ""best_bid_minor"": 18000, ""best_bid_text"": ""180.00cr"", ""best_bid_qty"": 30, ""is_current_port"": false }
                            ]
                        }
                    },
                    ""ship"": {
                        ""hull_id"": ""#99"",
                        ""docked"": true,
                        ""port"": ""ceres"",
                        ""stowage"": { ""cargo_kg"": 0, ""cargo_limit_kg"": 100000, ""cargo_l"": 0, ""cargo_limit_l"": 120000, ""tank_kg"": 60000, ""tank_limit_kg"": 80000, ""stores_days"": 40, ""stores_limit_days"": 120, ""items"": [] }
                    }
                }"));
                TacSimSecondPressTests.ReadEmptyPlan(trade);
                hud.OpenTradeAndSailingModal("Ceres Freeport", openSailingTab: false);
                Assert.IsTrue(hud.TriggerExchangeProfitLoadQueueLoopForTests(includeConsumableFill: true));
                TacSimSecondPressTests.FileOrders(hud.BatchQueue);
                // Review B-171: Buy leg uses `short=hold` so 0-fill buys pause instead of sailing empty.
                CollectionAssert.Contains(emitted, "+ship/order buy volatiles 20 max=95 short=hold");
                CollectionAssert.Contains(emitted, "+ship/order buy propellant fill short=partial");
                CollectionAssert.Contains(emitted, "+ship/order buy provisions fill short=partial");
                CollectionAssert.Contains(emitted, "+ship/order depart luna");
                CollectionAssert.Contains(emitted, "+ship/order sell volatiles all min=162 short=partial");
                CollectionAssert.Contains(emitted, "+ship/orders");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveJ_BayOrdnancePanel_CoreShopCards_AndCreditLicenseBadges()
        {
            var rootGo = new UnityEngine.GameObject("WaveJBayCoreStandingTest");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();
                var trade = new TacSimTradeAndShipState();
                hud.BindTradeState(trade);
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);

                // 1. Bay & Ordnance report parses sections, magazine rounds, full-service quote & active order cancel
                hud.EconomyPanels.IngestTabEchoLines(TradeTerminalTab.Industry, new[]
                {
                    "Salt Moth (#99) stands in a workshop.",
                    "  Condition: operational.",
                    "    hull_front                   damaged       40/100",
                    "      autocannon_30mm            nominal 120/200 rounds",
                    "  all                                 120.00cr  4h00",
                    "  Order 5: workshop for 120.00cr, open, done in 3h30."
                });
                Assert.IsTrue(hud.EconomyPanels.LatestBayReport.HasReport);
                Assert.AreEqual("#99", hud.EconomyPanels.LatestBayReport.HullRef);
                Assert.IsTrue(hud.EconomyPanels.LatestBayReport.HasDamage);
                Assert.IsTrue(hud.EconomyPanels.LatestBayReport.HasShortAmmo);
                Assert.AreEqual("open", hud.EconomyPanels.LatestBayReport.ActiveOrderStatus);
                Assert.IsTrue(hud.EconomyPanels.TriggerBayCancelOrderForTests());
                CollectionAssert.Contains(emitted, "+bay/cancel #99");

                // 2. Governed Core Shop parses counter status, cores in hand, and private resale offers
                emitted.Clear();
                hud.EconomyPanels.IngestTabEchoLines(TradeTerminalTab.Industry, new[]
                {
                    "The Stickney Fitting Shop stands at Berth Gallery.",
                    "In your hands: Governed Core #412, a governed Class II core.",
                    "A governed Class I core: 1800.00cr, made in 12 IC hours from a certified die.",
                    "Core #510: Maren to Pilot, 2400.00cr; 14 days left to accept it."
                });
                Assert.IsTrue(hud.EconomyPanels.LatestCoreDesk.HasData);
                Assert.AreEqual(1, hud.EconomyPanels.LatestCoreDesk.CoresInHand.Count);
                Assert.AreEqual("#412", hud.EconomyPanels.LatestCoreDesk.CoresInHand[0].CoreRef);
                Assert.AreEqual(1, hud.EconomyPanels.LatestCoreDesk.Offers.Count);
                Assert.IsTrue(hud.EconomyPanels.TriggerCoreOrderForTests("I", confirm: true));
                Assert.IsTrue(hud.EconomyPanels.TriggerCoreAcceptOfferForTests("510", confirm: true));
                CollectionAssert.Contains(emitted, "+core/buy I go");
                CollectionAssert.Contains(emitted, "+core/accept #510=go");

                // 3. Character Sheet Pilot tab renders Credit Line & Prospecting License standing badges
                var sheet = rootGo.AddComponent<TacSimCharacterSheet>();
                sheet.BuildModal(rootGo.transform, null);
                sheet.BindTradeState(trade);
                var sheetCmds = new List<string>();
                sheet.OnCommandRequested += cmd => sheetCmds.Add(cmd);

                trade.IngestServerLine("Credit: 3200.00cr posted, 400.00cr held, 2800.00cr available.", 0f, out _);
                trade.IngestServerLine("Your prospecting license from the Freeport Registry, account #77: in force until Day 210 (94 IC days left), then 28 IC days' grace.", 0f, out _);
                sheet.RefreshContents();

                Assert.IsNotNull(sheet.LastAccountStanding);
                Assert.IsTrue(sheet.LastAccountStanding.HasCreditAccount);
                Assert.AreEqual("2800.00cr", sheet.LastAccountStanding.AvailableText);
                Assert.AreEqual("active", sheet.LastAccountStanding.LicenseState);
                Assert.AreEqual(94, sheet.LastAccountStanding.LicenseDaysLeft);
                StringAssert.Contains("CREDIT LINE:", sheet.PilotSummarySnapshot);
                StringAssert.Contains("PROSPECTING LICENSE:", sheet.PilotSummarySnapshot);
                Assert.IsTrue(sheet.TriggerCheckLicenseForTests());
                // The first press asks the server for its price, and the answer leaves the button waiting.
                Assert.IsTrue(sheet.TriggerBuyOrExtendLicenseForTests());
                CollectionAssert.AreEqual(new[] { "+license", "+license/buy" }, sheetCmds);
                sheet.RefreshContents();
                Assert.IsNotNull(FindButton(sheet.transform, "CONFIRM LICENSE"));
                Assert.IsTrue(sheet.TriggerBuyOrExtendLicenseForTests());
                CollectionAssert.AreEqual(new[] { "+license", "+license/buy", "+license/buy go" }, sheetCmds);
                Assert.IsNotNull(FindButton(sheet.transform, "EXTEND LIC"));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveK_SortieRosterLaunchBoard_AndPilotMedicalConditionStrip()
        {
            var rootGo = new UnityEngine.GameObject("WaveKSortieMedicalTest");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();
                var trade = new TacSimTradeAndShipState();
                hud.BindTradeState(trade);
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);

                // 1. Sortie Draft + Active Roster + Preflight Lights + 1-click Activate / Seat / Preflight / Launch All
                hud.EconomyPanels.IngestTabEchoLines(TradeTerminalTab.Jobs, new[]
                {
                    "Draft 4, revision 2, organizer #12 — +sortie/plan 12:4",
                    "Discard: +sortie/discard 4:2",
                    "Prepared detachment for draft 4, activation revision 3 (source draft revision 2, duty Mining).",
                    "Accepted unit/person reservations intact: yes.",
                    "Carrier surface berth: Freeport Commons; Pad Ramp A.",
                    "Slot 1: unit #201 — player #12.",
                    "  Unit currently aboard selected carrier: yes.",
                    "  Your Deploy authority: allowed now.",
                    "  Operator OperateCrew authority: allowed now.",
                    "  Unit condition: nominal; power yes; control yes; self movement yes; weapons yes.",
                    "Slot 2: unit #202 — NPC #802.",
                    "Arrange NPC station: +sortie/seat 4:3=2",
                    "Release: +sortie/deactivate 4:3"
                });
                Assert.IsTrue(hud.EconomyPanels.LatestSortieBoard.HasData);
                Assert.AreEqual(4, hud.EconomyPanels.LatestSortieBoard.ActiveDraftId);
                Assert.AreEqual(3, hud.EconomyPanels.LatestSortieBoard.ActivationRev);
                Assert.IsTrue(hud.EconomyPanels.LatestSortieBoard.ReservationsOk == true);
                Assert.IsTrue(hud.EconomyPanels.LatestSortieBoard.BerthReady == true);
                Assert.IsTrue(hud.EconomyPanels.TriggerSortieActivateForTests(4, "mining"));
                Assert.IsTrue(hud.EconomyPanels.TriggerSortiePreflightForTests());
                Assert.IsTrue(hud.EconomyPanels.TriggerSortieSeatForTests(2));
                Assert.IsTrue(hud.EconomyPanels.TriggerSortieLaunchAllForTests());
                CollectionAssert.Contains(emitted, "+sortie/activate 4:2=mining");
                CollectionAssert.Contains(emitted, "+sortie/preflight 4:3");
                CollectionAssert.Contains(emitted, "+sortie/seat 4:3=2");
                CollectionAssert.Contains(emitted, "+sortie/launch 4:3=all");

                // 2. Pilot Medical & Condition strip in Character Sheet Pilot tab
                var sheet = rootGo.AddComponent<TacSimCharacterSheet>();
                sheet.BuildModal(rootGo.transform, null);
                sheet.BindTradeState(trade);
                var sheetCmds = new List<string>();
                sheet.OnCommandRequested += cmd => sheetCmds.Add(cmd);

                trade.IngestServerLine("Crew: incapacitated, stranded on Ahuna Flank in #201; treatment begins at the next port you stand in.", 0f, out _);
                sheet.RefreshContents();
                Assert.IsNotNull(sheet.LastPilotCondition);
                Assert.AreEqual("incapacitated", sheet.LastPilotCondition.Severity);
                Assert.IsTrue(sheet.LastPilotCondition.CanRequestExtract);
                StringAssert.Contains("MEDICAL / CONDITION:", sheet.PilotSummarySnapshot);
                Assert.IsTrue(sheet.TriggerConditionCheckForTests());
                Assert.IsTrue(sheet.TriggerExtractForTests());
                CollectionAssert.Contains(sheetCmds, "+sortie/condition");
                CollectionAssert.Contains(sheetCmds, "+sortie/extract");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveL_InTransitLivingBridgeRelayLag_ActivityButtons_AndArrivalManifestHandoff()
        {
            var rootGo = new UnityEngine.GameObject("WaveLLivingBridgeTest");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();
                var trade = new TacSimTradeAndShipState();
                hud.BindTradeState(trade);
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);

                // 1. Light-delay relay lag calculation scales cleanly across corridor midpoint
                int midLag = TacSimTradeAndShipState.ComputeCorridorLightLagSeconds("ceres", "stickney", 0.5f);
                Assert.Greater(midLag, 250);
                StringAssert.Contains("m", TacSimTradeAndShipState.FormatLightLagText(midLag));
                Assert.AreEqual("+42s lag", TacSimTradeAndShipState.FormatLightLagText(42));

                // 2. Underway transit bar shows Origin -> Dest, Relay Lag, bulletin payout, and active Sim/Market buttons
                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true,
                    ""venue"": ""ceres"",
                    ""credits_minor"": 500000,
                    ""market_bulletins"": {
                        ""published_ic_day"": 26,
                        ""age_ic_hours"": 1,
                        ""cadence"": ""daily"",
                        ""by_good"": {
                            ""metals"": [
                                { ""venue"": ""stickney"", ""port_id"": ""stickney"", ""port_name"": ""Stickney Yards"", ""best_bid_minor"": 35000, ""best_bid_text"": ""350.00cr"", ""best_bid_qty"": 100, ""is_current_port"": false }
                            ]
                        }
                    },
                    ""ship"": {
                        ""hull_id"": ""#99"",
                        ""hull_name"": ""Salt Moth"",
                        ""docked"": false,
                        ""voyage"": {
                            ""status"": ""under_way"",
                            ""origin"": ""Ceres Freeport"",
                            ""destination"": ""Stickney Yards"",
                            ""leg"": 1,
                            ""legs"": 1,
                            ""eta_ic_days"": ""3.2"",
                            ""eta_real_seconds"": 5400,
                            ""progress_permille"": 500
                        },
                        ""stowage"": {
                            ""cargo_kg"": 10000, ""cargo_limit_kg"": 100000,
                            ""cargo_l"": 4000, ""cargo_limit_l"": 120000,
                            ""tank_kg"": 40000, ""tank_limit_kg"": 80000,
                            ""stores_days"": 30, ""stores_limit_days"": 120,
                            ""items"": [
                                { ""good"": ""metals"", ""label"": ""Metal Concentrate"", ""qty"": 10, ""unit"": ""t"", ""unit_mass_kg"": 1000, ""total_mass_kg"": 10000, ""total_volume_l"": 4000 }
                            ]
                        }
                    }
                }"));
                hud.RefreshContextualQuickActions("bridge", isSeatedAtHelm: true);
                hud.UpdateVoyageTransitBar(trade, isOrbitalCamera: false, unscaledTimeS: 10f);

                Assert.IsTrue(hud.IsHelmTransitActivityVisible);
                StringAssert.Contains("Ceres Freeport", hud.HelmPrimarySummarySnapshot);
                StringAssert.Contains("Stickney Yards", hud.HelmPrimarySummarySnapshot);
                StringAssert.Contains("Relay +", hud.HelmPrimarySummarySnapshot);
                StringAssert.Contains("~3500cr", hud.HelmPrimarySummarySnapshot);

                hud.TriggerHelmTransitSimForTests();
                hud.TriggerHelmTransitMarketPrepForTests();
                CollectionAssert.Contains(emitted, "ui:open_ship_sim");
                CollectionAssert.Contains(emitted, "ui:open_exchange");

                // 3. Arrival transition shows Cargo / Bids quick-button alongside Step Ashore
                emitted.Clear();
                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true,
                    ""venue"": ""stickney"",
                    ""credits_minor"": 500000,
                    ""ship"": {
                        ""hull_id"": ""#99"",
                        ""docked"": true,
                        ""port"": ""stickney"",
                        ""stowage"": {
                            ""cargo_kg"": 10000, ""cargo_limit_kg"": 100000,
                            ""cargo_l"": 4000, ""cargo_limit_l"": 120000,
                            ""tank_kg"": 20000, ""tank_limit_kg"": 80000,
                            ""stores_days"": 25, ""stores_limit_days"": 120,
                            ""items"": [
                                { ""good"": ""metals"", ""label"": ""Metal Concentrate"", ""qty"": 10, ""unit"": ""t"", ""unit_mass_kg"": 1000, ""total_mass_kg"": 10000, ""total_volume_l"": 4000 }
                            ]
                        }
                    }
                }"));
                hud.UpdateVoyageTransitBar(trade, isOrbitalCamera: false, unscaledTimeS: 20f);
                Assert.IsTrue(hud.IsHelmArrivalHandoffVisible);
                Assert.IsFalse(hud.IsHelmTransitActivityVisible);
                hud.TriggerHelmArrivalManifestForTests();
                CollectionAssert.Contains(emitted, "ui:open_ship_hold");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveM_MiningClaimsPortfolio_RegistryParser_AndGroundChartYieldPins()
        {
            var rootGo = new UnityEngine.GameObject("WaveMClaimsAtlasTest");
            try
            {
                var trade = new TacSimTradeAndShipState();
                var chart = rootGo.AddComponent<TacSimGroundChartModal>();
                chart.BuildModal(rootGo.transform, null);
                chart.BindTradeState(trade);
                var emitted = new List<string>();
                chart.OnCommandRequested += cmd => emitted.Add(cmd);

                // 1. Yield grade classifier maps wash glyphs & reading lines cleanly
                Assert.AreEqual("rich", TacSimClaimsParsers.ClassifySoundingYieldGrade("sounded rich carbon_ore pocket"));
                Assert.AreEqual("fair", TacSimClaimsParsers.ClassifySoundingYieldGrade("+"));
                Assert.AreEqual("lean", TacSimClaimsParsers.ClassifySoundingYieldGrade("lean trace"));

                // 2. Live +claim/list & +registry lines hydrate Ground Chart dossier & 1-click actions
                trade.IngestServerLine("Your claims (1 of 2):", 0f, out _);
                trade.IngestServerLine("  Ahuna Flank block C: term to Day 196; worked 40 of 40 t.", 0f, out _);
                trade.IngestServerLine("The Freeport Registry's claims at Ahuna Flank:", 0f, out _);
                trade.IngestServerLine("  Block C: Pilot; term to Day 196; epoch 1; carbon_ore; first reading Day 10; worked 40 of 40 t; uncontested.", 0f, out _);
                trade.IngestServerLine("  12 open, 2 commons, unclaimed.", 0f, out _);

                chart.ApplyGroundFrame(JsonNode.Parse(@"{
                    ""title"": ""Ceres Surface Survey"",
                    ""width"": 16,
                    ""height"": 8,
                    ""rows"": [],
                    ""ground"": {
                        ""body"": ""ceres"",
                        ""name"": ""Ceres"",
                        ""family"": ""carbon"",
                        ""family_word"": ""carbon"",
                        ""families"": [""carbon"", ""volatiles""],
                        ""ports"": [],
                        ""sites"": [
                            { ""letter"": ""A"", ""site"": ""Ahuna Flank"", ""venue"": ""ahuna"", ""lat_mdeg"": -10000, ""lon_mdeg"": 120000, ""best"": ""*"", ""best_line"": ""Rich carbon pocket"", ""passage"": ""passage 2 h 0 min, burn 4 t"" }
                        ],
                        ""lines"": []
                    }
                }"));

                Assert.IsTrue(chart.LatestClaimsPortfolio.HasData);
                Assert.AreEqual(1, chart.LatestClaimsPortfolio.Claims.Count);
                Assert.IsTrue(chart.LatestClaimsPortfolio.Claims[0].CanRenew);
                Assert.AreEqual("Ahuna Flank", chart.LatestClaimsPortfolio.RegistrySite);
                StringAssert.Contains("MY CLAIMS (1/2):", chart.DossierTextSnapshot);
                StringAssert.Contains("REGISTRY (Ahuna Flank):", chart.DossierTextSnapshot);

                chart.DispatchMyClaims();
                chart.DispatchSiteRegistry();
                chart.DispatchStakeBlock();
                Assert.IsTrue(chart.TriggerPlotClaimForTests(0));
                Assert.IsTrue(chart.TriggerRenewClaimForTests(0));
                CollectionAssert.Contains(emitted, "+claim/list");
                CollectionAssert.Contains(emitted, "+registry ahuna");
                CollectionAssert.Contains(emitted, "+claim/stake");
                CollectionAssert.Contains(emitted, "+ship/plan ahuna");
                CollectionAssert.Contains(emitted, "+claim/renew ahuna_flank C go");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveLU_ExchangeLivePnlAffordabilityAndSearchQuickFilters()
        {
            var rootGo = new GameObject("WaveLUExchangeTestRoot");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();

                var trade = new TacSimTradeAndShipState();
                hud.BindTradeState(trade);

                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true,
                    ""venue"": ""ceres"",
                    ""balance_minor"": 50000,
                    ""balance_text"": ""500.00cr"",
                    ""market_bulletins"": {
                        ""published_ic_day"": 18,
                        ""published_ic_secs"": 1555200,
                        ""age_ic_hours"": 2,
                        ""cadence"": ""daily"",
                        ""by_good"": {
                            ""metals"": [
                                { ""venue"": ""stickney"", ""port_id"": ""stickney"", ""port_name"": ""Stickney Yards"", ""best_bid_minor"": 28000, ""best_bid_text"": ""280.00cr"", ""best_bid_qty"": 500, ""best_ask_minor"": null, ""best_ask_qty"": 0, ""is_current_port"": false }
                            ],
                            ""volatiles"": [
                                { ""venue"": ""stickney"", ""port_id"": ""stickney"", ""port_name"": ""Stickney Yards"", ""best_bid_minor"": 9000, ""best_bid_text"": ""90.00cr"", ""best_bid_qty"": 400, ""best_ask_minor"": null, ""best_ask_qty"": 0, ""is_current_port"": false }
                            ]
                        }
                    },
                    ""listings"": [
                        { ""id"": 63, ""side"": ""ask"", ""good"": ""metals"", ""good_label"": ""Metal Concentrate"", ""vendor_name"": ""Ceres Ore Factor"", ""available_qty"": 25, ""unit"": ""t"", ""unit_price_minor"": 20000, ""price_text"": ""200.00cr"", ""funded"": true },
                        { ""id"": 64, ""side"": ""ask"", ""good"": ""volatiles"", ""good_label"": ""Water Ice"", ""vendor_name"": ""Freeport Ice Desk"", ""available_qty"": 20, ""unit"": ""t"", ""unit_price_minor"": 11000, ""price_text"": ""110.00cr"", ""funded"": true },
                        { ""id"": 71, ""side"": ""bid"", ""good"": ""industrial_parts"", ""good_label"": ""Industrial Parts"", ""vendor_name"": ""Ceres Yard Quartermaster"", ""available_qty"": 10, ""unit"": ""t"", ""unit_price_minor"": 60000, ""price_text"": ""600.00cr"", ""funded"": true },
                        { ""id"": 72, ""side"": ""bid"", ""good"": ""carbon_ore"", ""good_label"": ""Carbon Ore"", ""vendor_name"": ""Smelter Intake"", ""available_qty"": 20, ""unit"": ""t"", ""unit_price_minor"": 8000, ""price_text"": ""80.00cr"", ""funded"": true },
                        { ""id"": 73, ""side"": ""bid"", ""good"": ""structural_alloys"", ""good_label"": ""Structural Alloys"", ""vendor_name"": ""Lowball Salvager"", ""available_qty"": 8, ""unit"": ""t"", ""unit_price_minor"": 30000, ""price_text"": ""300.00cr"", ""funded"": true }
                    ],
                    ""ship"": {
                        ""hull_id"": ""#401"",
                        ""hull_name"": ""Salt Moth"",
                        ""docked"": true,
                        ""port"": ""ceres_port"",
                        ""stowage"": {
                            ""cargo_kg"": 9000, ""cargo_limit_kg"": 100000,
                            ""cargo_l"": 7000, ""cargo_limit_l"": 120000,
                            ""tank_kg"": 12000, ""tank_limit_kg"": 80000,
                            ""stores_days"": 15, ""stores_limit_days"": 120,
                            ""items"": [
                                { ""good"": ""industrial_parts"", ""label"": ""Industrial Parts"", ""unit"": ""t"", ""stowage"": ""stow.bulk"", ""qty"": 2, ""movable_qty"": 2, ""unit_mass_kg"": 1000, ""unit_volume_l"": 2300, ""total_mass_kg"": 2000, ""total_volume_l"": 4600, ""avg_cost_minor"": 45000, ""avg_cost_text"": ""450.00cr"", ""cost_source"": ""purchased"" },
                                { ""good"": ""carbon_ore"", ""label"": ""Carbon Ore"", ""unit"": ""t"", ""stowage"": ""stow.ore"", ""qty"": 4, ""movable_qty"": 4, ""unit_mass_kg"": 1000, ""unit_volume_l"": 1200, ""total_mass_kg"": 4000, ""total_volume_l"": 4800, ""avg_cost_minor"": 0, ""avg_cost_text"": ""0.00cr"", ""cost_source"": ""mined"" },
                                { ""good"": ""structural_alloys"", ""label"": ""Structural Alloys"", ""unit"": ""t"", ""stowage"": ""stow.bulk"", ""qty"": 3, ""movable_qty"": 3, ""unit_mass_kg"": 1000, ""unit_volume_l"": 300, ""total_mass_kg"": 3000, ""total_volume_l"": 900, ""avg_cost_minor"": 40000, ""avg_cost_text"": ""400.00cr"", ""cost_source"": ""purchased"" }
                            ]
                        }
                    }
                }"));

                hud.OpenTradeAndSailingModal("FREEPORT EXCHANGE", openSailingTab: false);
                Assert.AreEqual(5, hud.VisibleExchangeListingCardCount);

                // 1. Stepping Metals ask (#63) to qty 2 shows [Est. +160cr total]; selecting lot preset 5 (1000cr > 500cr balance) shows [Short 500cr] and [Est. +400cr total]
                hud.StepListingQuantityForTests(63UL, +1);
                var listingsRoot = FindPath(rootGo.transform, "TacSimCanvas/GameplayHud/TradeAndSailingTerminal/ExchangeTabBody/ListingsViewport/ListingsContent");
                string card63Combined = string.Join(" ", System.Array.ConvertAll(listingsRoot.Find("Listing_63").GetComponentsInChildren<Text>(true), t => t.text));
                StringAssert.Contains("[Est. +160cr total]", card63Combined);
                StringAssert.DoesNotContain("[Short ", card63Combined);

                hud.SelectCustomTradeQuantity(5);
                card63Combined = string.Join(" ", System.Array.ConvertAll(listingsRoot.Find("Listing_63").GetComponentsInChildren<Text>(true), t => t.text));
                StringAssert.Contains("[Short 500cr]", card63Combined);
                StringAssert.Contains("[Est. +400cr total]", card63Combined);
                hud.SelectCustomTradeQuantity(1);

                // 2. Standing bids show live P/L vs paid/mined cost basis
                var card71Combined = string.Join(" ", System.Array.ConvertAll(listingsRoot.Find("Listing_71").GetComponentsInChildren<Text>(true), t => t.text));
                StringAssert.Contains("[Est. +150cr profit]", card71Combined);
                hud.StepListingQuantityForTests(71UL, +1);
                card71Combined = string.Join(" ", System.Array.ConvertAll(listingsRoot.Find("Listing_71").GetComponentsInChildren<Text>(true), t => t.text));
                StringAssert.Contains("[Est. +300cr profit]", card71Combined);

                var card72Combined = string.Join(" ", System.Array.ConvertAll(listingsRoot.Find("Listing_72").GetComponentsInChildren<Text>(true), t => t.text));
                StringAssert.Contains("[Mined: +80cr net]", card72Combined);

                var card73Combined = string.Join(" ", System.Array.ConvertAll(listingsRoot.Find("Listing_73").GetComponentsInChildren<Text>(true), t => t.text));
                StringAssert.Contains("[Est. -100cr loss]", card73Combined);

                // 3. Vendor Hold pane shows live SELL ALL payout (+1200cr for 2t Industrial Parts @ 600cr) & net P/L
                var holdContent = FindPath(rootGo.transform, "TacSimCanvas/GameplayHud/TradeAndSailingTerminal/ExchangeTabBody/VendorHoldPane/VendorHoldViewport/VendorHoldContent");
                var partsHoldTexts = string.Join(" ", System.Array.ConvertAll(holdContent.Find("VendorHold_industrial_parts").GetComponentsInChildren<Text>(true), t => t.text));
                StringAssert.Contains("SELL ALL (+1200cr)", partsHoldTexts);
                StringAssert.Contains("(+300cr)", partsHoldTexts);

                // 4. Instant search filters by vendor/item/#id
                hud.SetExchangeSearchQuery("Smelter");
                Assert.AreEqual(1, hud.VisibleExchangeListingCardCount);
                Assert.AreEqual(72UL, hud.FirstExchangeListingIdSnapshot);

                hud.SetExchangeSearchQuery("does_not_exist_xyz");
                Assert.AreEqual(0, hud.VisibleExchangeListingCardCount);

                hud.ResetExchangeSearchFilters();
                Assert.AreEqual(5, hud.VisibleExchangeListingCardCount);

                // 5. Quick filter: IN HOLD isolates the 3 held commodities (listings 71, 72, 73)
                hud.SetExchangeOnlyInHold(true);
                Assert.AreEqual(3, hud.VisibleExchangeListingCardCount);

                // 6. Quick filter: PROFITABLE (with IN HOLD off) keeps Metals ask (#63, +80cr/u), Industrial Parts bid (#71, +150cr/u), and Mined Carbon Ore bid (#72), excluding Water Ice ask (#64, loss) and Structural Alloys bid (#73, loss)
                hud.SetExchangeOnlyInHold(false);
                hud.SetExchangeOnlyProfitable(true);
                Assert.AreEqual(3, hud.VisibleExchangeListingCardCount);
                Assert.IsNull(listingsRoot.Find("Listing_64")?.gameObject.activeSelf == true ? "64" : null);
                Assert.IsNull(listingsRoot.Find("Listing_73")?.gameObject.activeSelf == true ? "73" : null);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveLV_GroundMiningMultiPortPayoutAlertsAndNearestPocketDrive()
        {
            var rootGo = new GameObject("WaveLVGroundMiningTestRoot");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();

                var surfaceGo = new GameObject("WaveLVSurfaceStage");
                surfaceGo.transform.SetParent(rootGo.transform, false);
                var surface = surfaceGo.AddComponent<TacSim.Surface.SurfaceMiningController>();
                surface.BuildSurfaceStage(null, "ahuna_flank");
                var trade = new TacSimTradeAndShipState();
                hud.BindTradeState(trade);
                hud.Overlays.BindControllers(surface, null, null);
                surface.EnterSurfaceMode();

                // 1. Multi-port payout: Daily Port Bulletin has Titan paying 120cr for carbon_ore (beating Ceres 50cr and Stickney 60cr)
                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true,
                    ""venue"": """",
                    ""market_bulletins"": {
                        ""published_ic_day"": 20,
                        ""published_ic_secs"": 1728000,
                        ""age_ic_hours"": 1,
                        ""cadence"": ""daily"",
                        ""by_good"": {
                            ""carbon_ore"": [
                                { ""venue"": ""ceres"", ""port_id"": ""ceres"", ""port_name"": ""Ceres Freeport"", ""best_bid_minor"": 5000, ""best_bid_text"": ""50.00cr"", ""best_bid_qty"": 200, ""is_current_port"": false },
                                { ""venue"": ""stickney"", ""port_id"": ""stickney"", ""port_name"": ""Stickney Yards"", ""best_bid_minor"": 6000, ""best_bid_text"": ""60.00cr"", ""best_bid_qty"": 200, ""is_current_port"": false },
                                { ""venue"": ""titan"", ""port_id"": ""titan"", ""port_name"": ""Ligeia Terminal"", ""best_bid_minor"": 12000, ""best_bid_text"": ""120.00cr"", ""best_bid_qty"": 200, ""is_current_port"": false }
                            ]
                        }
                    },
                    ""ship"": {
                        ""hull_id"": ""#205"",
                        ""hull_name"": ""Dust Runner"",
                        ""docked"": true,
                        ""port"": ""ahuna"",
                        ""stowage"": {
                            ""cargo_kg"": 4000, ""cargo_limit_kg"": 100000,
                            ""tank_kg"": 40000, ""tank_limit_kg"": 80000,
                            ""stores_days"": 20, ""stores_limit_days"": 120,
                            ""items"": [
                                { ""good"": ""tacsim:carbon_ore"", ""label"": ""Carbon Ore"", ""qty"": 4 }
                            ]
                        }
                    }
                }"));

                Assert.IsTrue(trade.TryEstimateBestDestinationCargoPayout(out string bestPortId, out var bestPay));
                Assert.AreEqual("titan", bestPortId);
                Assert.AreEqual(48000L, bestPay.EstimatedGrossMinor);
                Assert.AreEqual("Ligeia Terminal", bestPay.DestinationLabel);

                // 2. Activate excursion with site.map containing rig at (128,128), lean pocket at (128,129), and rich pocket at (130,130)
                surface.ApplySiteMapFrame(JsonNode.Parse(@"{
                    ""width"": 16,
                    ""height"": 16,
                    ""rows"": [
                        ""................"",""................"",""................"",""................"",
                        ""................"",""................"",""................"",""................"",
                        ""................"",""................"",""................"",""................"",
                        ""................"",""................"",""................"",""................""
                    ],
                    ""site"": {
                        ""site"": ""Ahuna Flank"",
                        ""family"": ""carbon"",
                        ""grid"": { ""x0"": 120, ""y0"": 120, ""span"": 1 },
                        ""rigs"": [
                            { ""slot"": 1, ""mark"": ""1"", ""cell"": [128, 128], ""charge_pct"": 20, ""hopper"": ""6 of 6 t"", ""line"": ""Rig 1: on ground"" }
                        ],
                        ""readings"": [
                            { ""cell"": [128, 129], ""text"": ""lean carbon_ore trace"" },
                            { ""cell"": [130, 130], ""text"": ""rich carbon_ore vein"" }
                        ],
                        ""hold"": { ""room_t"": 96 }
                    }
                }"));
                surface.ApplyTvStatusFrame(JsonNode.Parse(@"{ ""slot"": 1, ""load_t"": 6, ""cap_t"": 6, ""charge_pct"": 20 }"));
                hud.Overlays.RefreshSurfaceHud();

                // Hopper Full + Low Battery alerts surface clearly
                StringAssert.Contains("[HOPPER FULL · LOW BATTERY]", hud.Overlays.SurfaceGaugesTextForTests);
                StringAssert.Contains("[HOPPER FULL — UNLOAD/RECOVER]", hud.Overlays.SurfaceReadingsTextForTests);
                StringAssert.Contains("[LOW BATTERY — RETURN TO PAD]", hud.Overlays.SurfaceReadingsTextForTests);

                // Nearest Rich Pocket ranks rich beacon (130,130) ahead of closer lean beacon (128,129) and dispatches drive
                Assert.IsTrue(hud.Overlays.IsSurfaceDriveNearestVisible);
                StringAssert.Contains("DRIVE RICH POCKET (28m NE)", hud.Overlays.SurfaceDriveNearestLabelForTests);
                int drivenX = -1, drivenY = -1;
                surface.OnTerrainCellDriveClicked += (x, y) => { drivenX = x; drivenY = y; };
                Assert.IsTrue(hud.Overlays.TriggerSurfaceDriveNearestForTests());
                Assert.AreEqual(130, drivenX);
                Assert.AreEqual(130, drivenY);

                // 3. After recovering rig (hopper=0t, charge=100%) -> Surface HUD recommends highest-paying port (Titan / Ligeia Terminal)
                surface.ApplyTvStatusFrame(JsonNode.Parse(@"{ ""slot"": 1, ""load_t"": 0, ""cap_t"": 6, ""charge_pct"": 100 }"));
                hud.Overlays.RefreshSurfaceHud();
                StringAssert.Contains("Est. ~480cr at Ligeia Terminal", hud.Overlays.SurfaceReadingsTextForTests);
                Assert.IsTrue(hud.Overlays.IsSurfaceReturnPortButtonVisible);
                string sentCmd = null;
                hud.Overlays.OnCommandRequested += c => sentCmd = c;
                Assert.IsTrue(hud.Overlays.TriggerSurfaceReturnPortForTests());
                Assert.AreEqual("+ship/plan titan", sentCmd);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveLW_SpaceAsteroidMiningCollarDronesHoldAndNextRockCycle()
        {
            var rootGo = new GameObject("WaveLWSpaceMiningTestRoot");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();

                var spaceGo = new GameObject("WaveLWSpaceStage");
                spaceGo.transform.SetParent(rootGo.transform, false);
                var space = spaceGo.AddComponent<TacSim.Space.SpaceFlightController>();
                space.BuildSpaceStage(null);

                var trade = new TacSimTradeAndShipState();
                hud.BindTradeState(trade);
                hud.Overlays.BindControllers(null, null, space);
                hud.Overlays.SetHelmSeatedVisible(true);

                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": """",
                    ""ship"": {
                        ""hull_id"": ""#301"", ""hull_name"": ""Belt Jack"", ""docked"": false,
                        ""stowage"": {
                            ""cargo_kg"": 60000, ""cargo_limit_kg"": 100000,
                            ""tank_kg"": 30000, ""tank_limit_kg"": 80000,
                            ""stores_days"": 25, ""stores_limit_days"": 120,
                            ""items"": [
                                { ""good"": ""metals"", ""label"": ""Metals"", ""qty"": 60 }
                            ]
                        }
                    }
                }"));

                space.ApplyHolotankFeed(JsonNode.Parse(@"{
                    ""range_km"": 50,
                    ""rocks"": [
                        { ""id"": ""A"", ""x_km"": 1.5, ""y_km"": 0, ""z_km"": 0 },
                        { ""id"": ""D"", ""x_km"": 4.0, ""y_km"": 0, ""z_km"": 0 },
                        { ""id"": ""B"", ""x_km"": 7.5, ""y_km"": 0, ""z_km"": 0 }
                    ]
                }"));
                space.ApplyCockpitFeed(JsonNode.Parse(@"{
                    ""seated"": true,
                    ""hull_pct"": 95,
                    ""delta_v_mps"": 320,
                    ""mining"": { ""approaching_rock"": ""A"", ""active_drones"": 0 }
                }"));
                hud.Overlays.UpdateOrbitalTargetReadout("A", null, null, "A", null, 5000.0, 30.0);

                // 1. Approaching rock A shows ETA (3000m / 30m/s = 100s = 1m 40s), Hold free, hides Drones until matched, and Next Rock cycles to D
                Assert.IsTrue(hud.Overlays.IsOrbitalCollarVisible);
                StringAssert.Contains("ETA 1m 40s", hud.Overlays.OrbitalCollarSnapshot);
                StringAssert.Contains("Hold: 40/100t free", hud.Overlays.OrbitalCollarSnapshot);
                Assert.IsFalse(hud.Overlays.IsOrbitalCollarDronesVisible);
                Assert.IsTrue(hud.Overlays.IsSpaceNextRockInteractable);
                StringAssert.Contains("NEXT: D", hud.Overlays.SpaceNextRockLabelForTests);

                var emitted = new List<string>();
                hud.Overlays.OnCommandRequested += c => emitted.Add(c);
                Assert.IsTrue(hud.Overlays.TriggerSpaceNextRockForTests());
                CollectionAssert.Contains(emitted, "space:rock:D");

                // 2. Matched to rock A with 2 active drones surfaces Drones: 2 and interactable Collar DRONES CTA
                space.ApplyCockpitFeed(JsonNode.Parse(@"{
                    ""seated"": true,
                    ""hull_pct"": 95,
                    ""delta_v_mps"": 320,
                    ""mining"": { ""matched_rock"": ""A"", ""active_drones"": 2 }
                }"));
                hud.Overlays.UpdateOrbitalTargetReadout("A", null, "A", null, null, 600.0, 0.2);

                StringAssert.Contains("Drones: 2", hud.Overlays.OrbitalCollarSnapshot);
                Assert.IsTrue(hud.Overlays.IsOrbitalCollarDronesVisible);
                Assert.IsTrue(hud.Overlays.IsOrbitalCollarDronesInteractable);
                emitted.Clear();
                Assert.IsTrue(hud.Overlays.TriggerOrbitalCollarDronesForTests());
                CollectionAssert.Contains(emitted, "space:mine_drones");

                // 3. Full cargo hold shows HOLD FULL warning on Collar HUD
                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": """",
                    ""ship"": {
                        ""hull_id"": ""#301"", ""hull_name"": ""Belt Jack"", ""docked"": false,
                        ""stowage"": {
                            ""cargo_kg"": 100000, ""cargo_limit_kg"": 100000,
                            ""tank_kg"": 30000, ""tank_limit_kg"": 80000,
                            ""stores_days"": 25, ""stores_limit_days"": 120,
                            ""items"": [
                                { ""good"": ""metals"", ""label"": ""Metals"", ""qty"": 100 }
                            ]
                        }
                    }
                }"));
                hud.Overlays.UpdateOrbitalTargetReadout("A", null, "A", null, null, 600.0, 0.2);
                StringAssert.Contains("HOLD FULL (100/100t)", hud.Overlays.OrbitalCollarSnapshot);

                // 4. Wrecked hull disables both Collar DRONES and Zero-G NEXT ROCK buttons
                space.ApplyCockpitFeed(JsonNode.Parse(@"{
                    ""seated"": true,
                    ""hull_pct"": 0,
                    ""delta_v_mps"": 320,
                    ""mining"": { ""matched_rock"": ""A"", ""active_drones"": 2 }
                }"));
                hud.Overlays.UpdateOrbitalTargetReadout("A", null, "A", null, null, 600.0, 0.2);
                Assert.IsFalse(hud.Overlays.IsOrbitalCollarDronesInteractable);
                Assert.IsFalse(hud.Overlays.IsSpaceNextRockInteractable);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveLX_InventoryPortfolioValuationBestPortAndSortingSearch()
        {
            var rootGo = new GameObject("WaveLXInventoryPortfolioTestRoot");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();

                var trade = new TacSimTradeAndShipState();
                hud.BindTradeState(trade);

                string plottedPort = null;
                hud.InventoryModal.OnPlotCourseRequested += p => plottedPort = p;

                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": ""ceres"",
                    ""balance_minor"": 150000, ""balance_text"": ""1500.00cr"",
                    ""market_bulletins"": {
                        ""published_ic_day"": 22, ""published_ic_secs"": 1900800, ""age_ic_hours"": 1, ""cadence"": ""daily"",
                        ""by_good"": {
                            ""metals"": [
                                { ""venue"": ""stickney"", ""port_id"": ""stickney"", ""port_name"": ""Stickney Yards"", ""best_bid_minor"": 28000, ""best_bid_text"": ""280.00cr"", ""best_bid_qty"": 1000, ""is_current_port"": false }
                            ],
                            ""carbon_ore"": [
                                { ""venue"": ""stickney"", ""port_id"": ""stickney"", ""port_name"": ""Stickney Yards"", ""best_bid_minor"": 9000, ""best_bid_text"": ""90.00cr"", ""best_bid_qty"": 500, ""is_current_port"": false },
                                { ""venue"": ""ceres"", ""port_id"": ""ceres"", ""port_name"": ""Ceres Freeport"", ""best_bid_minor"": 5000, ""best_bid_text"": ""50.00cr"", ""best_bid_qty"": 500, ""is_current_port"": true }
                            ],
                            ""structural_alloys"": [
                                { ""venue"": ""luna"", ""port_id"": ""luna"", ""port_name"": ""Aitken Highport"", ""best_bid_minor"": 50000, ""best_bid_text"": ""500.00cr"", ""best_bid_qty"": 100, ""is_current_port"": false }
                            ]
                        }
                    },
                    ""ship"": {
                        ""hull_id"": ""#509"", ""hull_name"": ""Ledger Finch"", ""docked"": true, ""port"": ""ceres"",
                        ""stowage"": {
                            ""cargo_kg"": 18000, ""cargo_limit_kg"": 100000,
                            ""cargo_l"": 11000, ""cargo_limit_l"": 120000,
                            ""tank_kg"": 20000, ""tank_limit_kg"": 80000,
                            ""stores_days"": 20, ""stores_limit_days"": 120,
                            ""items"": [
                                { ""good"": ""structural_alloys"", ""label"": ""Alloy Stock"", ""category"": ""alloys"", ""unit"": ""t"", ""stowage"": ""stow.bulk"", ""qty"": 2, ""unit_mass_kg"": 1000, ""total_mass_kg"": 2000, ""avg_cost_minor"": 48000, ""avg_cost_text"": ""480.00cr"", ""total_cost_minor"": 96000, ""cost_source"": ""purchased"" },
                                { ""good"": ""metals"", ""label"": ""Metal Concentrate"", ""category"": ""metals"", ""unit"": ""t"", ""stowage"": ""stow.bulk"", ""qty"": 10, ""unit_mass_kg"": 1000, ""total_mass_kg"": 10000, ""avg_cost_minor"": 20000, ""avg_cost_text"": ""200.00cr"", ""total_cost_minor"": 200000, ""cost_source"": ""purchased"" },
                                { ""good"": ""carbon_ore"", ""label"": ""Carbon Ore"", ""category"": ""ore"", ""unit"": ""t"", ""stowage"": ""stow.ore"", ""qty"": 6, ""unit_mass_kg"": 1000, ""total_mass_kg"": 6000, ""avg_cost_minor"": 0, ""avg_cost_text"": ""0.00cr"", ""total_cost_minor"": 0, ""cost_source"": ""mined"" }
                            ]
                        }
                    }
                }"));

                // Paid = 960 + 2000 + 0 = 2960cr; Best Value = 1000 (alloys@luna) + 2800 (metals@stickney) + 540 (carbon@stickney) = 4340cr; Net = +1380cr; Best Single Port = Stickney Yards (3340cr)
                hud.InventoryModal.SetOpen(true);
                StringAssert.Contains("2960.00cr", hud.InventoryModal.PortfolioSummarySnapshot);
                StringAssert.Contains("4340.00cr", hud.InventoryModal.PortfolioSummarySnapshot);
                StringAssert.Contains("+1380.00cr", hud.InventoryModal.PortfolioSummarySnapshot);
                StringAssert.Contains("Stickney Yards", hud.InventoryModal.PortfolioSummarySnapshot);
                Assert.IsTrue(hud.InventoryModal.IsPortfolioPlotButtonInteractable);
                Assert.IsTrue(hud.InventoryModal.TriggerPortfolioPlotBestPortForTests());
                Assert.AreEqual("stickney", plottedPort);

                // Reopen & verify sorting: Value (metals 2800cr), Profit (metals +800cr vs carbon +540cr vs alloys +40cr), Name (Alloy Stock), Mass (propellant 20t -> filter Cargo: metals 10t)
                hud.InventoryModal.SetOpen(true);
                hud.InventoryModal.SelectCategoryFilter(InventoryCategoryFilter.Cargo);
                Assert.AreEqual("structural_alloys", hud.InventoryModal.FirstVisibleGoodIdForTests);
                hud.InventoryModal.SelectSortMode(InventorySortMode.Value);
                Assert.AreEqual("metals", hud.InventoryModal.FirstVisibleGoodIdForTests);
                hud.InventoryModal.SelectSortMode(InventorySortMode.Name);
                Assert.AreEqual("structural_alloys", hud.InventoryModal.FirstVisibleGoodIdForTests);

                // Instant search filters down to carbon_ore across All category
                hud.InventoryModal.SelectCategoryFilter(InventoryCategoryFilter.All);
                hud.InventoryModal.SetSearchQuery("carbon");
                Assert.AreEqual(1, hud.InventoryModal.VisibleItemCount);
                Assert.AreEqual("carbon_ore", hud.InventoryModal.FirstVisibleGoodIdForTests);

                // Wrecked hull disables Plot Best Port button
                var spaceGo = new GameObject("WaveLXSpaceStage");
                spaceGo.transform.SetParent(rootGo.transform, false);
                var space = spaceGo.AddComponent<TacSim.Space.SpaceFlightController>();
                space.BuildSpaceStage(null);
                space.ApplyCockpitFeed(JsonNode.Parse(@"{ ""seated"": true, ""hull_pct"": 0 }"));
                hud.InventoryModal.BindSpaceStage(space);
                hud.InventoryModal.RefreshContents();
                Assert.IsFalse(hud.InventoryModal.IsPortfolioPlotButtonInteractable);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveLY_GroundChartWashMarketValuationSiteFiltersAndRoundTripFuel()
        {
            var rootGo = new GameObject("WaveLYGroundChartTestRoot");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();

                var trade = new TacSimTradeAndShipState();
                hud.BindTradeState(trade);

                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": ""ceres"",
                    ""market_bulletins"": {
                        ""published_ic_day"": 24, ""published_ic_secs"": 2073600, ""age_ic_hours"": 2, ""cadence"": ""daily"",
                        ""by_good"": {
                            ""carbon_ore"": [
                                { ""venue"": ""titan"", ""port_id"": ""titan"", ""port_name"": ""Ligeia Terminal"", ""best_bid_minor"": 11000, ""best_bid_text"": ""110.00cr"", ""best_bid_qty"": 500, ""is_current_port"": false }
                            ]
                        }
                    },
                    ""ship"": {
                        ""hull_id"": ""#612"", ""hull_name"": ""Core Scout"", ""docked"": true, ""port"": ""ceres"",
                        ""stowage"": {
                            ""cargo_kg"": 10000, ""cargo_limit_kg"": 100000,
                            ""tank_kg"": 10000, ""tank_limit_kg"": 80000,
                            ""stores_days"": 15, ""stores_limit_days"": 120,
                            ""items"": []
                        }
                    }
                }"));

                var chart = hud.GroundChart;
                chart.ApplyGroundFrame(JsonNode.Parse(@"{
                    ""title"": ""Ceres Surface Survey"",
                    ""width"": 16, ""height"": 8, ""rows"": [],
                    ""ground"": {
                        ""body"": ""ceres"", ""name"": ""Ceres"", ""family"": ""carbon"", ""family_word"": ""carbon"",
                        ""families"": [""carbon"", ""metals"", ""volatiles"", ""strategic""],
                        ""ports"": [],
                        ""sites"": [
                            { ""letter"": ""A"", ""site"": ""Ahuna Flank"", ""venue"": ""ahuna"", ""tenure"": ""open ground"", ""best"": ""*"", ""best_line"": ""Rich carbon pocket"", ""passage"": ""passage 4 h 0 min, burn 8 t"" },
                            { ""letter"": ""B"", ""site"": ""Occator Lease"", ""venue"": ""occator"", ""tenure"": ""claimed"", ""best"": ""+"", ""best_line"": ""Fair carbon seam"", ""passage"": ""passage 2 h 0 min, burn 3 t"" },
                            { ""letter"": ""C"", ""site"": ""Kerwan Floor"", ""venue"": ""kerwan"", ""tenure"": ""open commons"", ""best"": ""-"", ""best_line"": ""Lean carbon trace"", ""passage"": ""passage 3 h 0 min, burn 4 t"" }
                        ],
                        ""lines"": []
                    }
                }"));

                // 1. Wash market summary shows live daily bulletin bid (110.00cr/t @ Ligeia Terminal) and 90t free hold full-load estimate (9900cr)
                StringAssert.Contains("CARBON ORE:", chart.WashMarketSummaryForTests);
                StringAssert.Contains("110.00cr/t", chart.WashMarketSummaryForTests);
                StringAssert.Contains("Ligeia Terminal", chart.WashMarketSummaryForTests);
                StringAssert.Contains("Free Hold (90t) ≈ <b>9900cr</b>", chart.WashMarketSummaryForTests);

                // 2. Round-trip fuel check: 10t fuel vs 8t 1-way burn -> warns Est. Unladen RT Short
                chart.SelectSite("ahuna", "A");
                Assert.IsFalse(chart.IsSelectedSiteLowSupplies);
                Assert.IsTrue(chart.IsSelectedSiteRoundTripShort);
                StringAssert.Contains("Est. Unladen RT Short (10/16t — +6t+ to return)", chart.DossierTextSnapshot);

                // Selecting Kerwan (4t 1-way burn, 8t unladen est <= 10t fuel) shows the estimate and clears neither way
                chart.SelectSite("kerwan", "C");
                Assert.IsFalse(chart.IsSelectedSiteRoundTripShort);
                StringAssert.Contains("Est. ~8t+ RT; laden return higher", chart.DossierTextSnapshot);
                StringAssert.DoesNotContain("Way OK", chart.DossierTextSnapshot);

                // 3. Site filters: ALL (3), OPEN (2: ahuna + kerwan), RICH (1: ahuna)
                Assert.AreEqual(3, chart.VisibleSiteRowCountForTests);
                chart.SelectSiteFilter(GroundSiteFilter.Open);
                Assert.AreEqual(2, chart.VisibleSiteRowCountForTests);
                chart.SelectSiteFilter(GroundSiteFilter.Rich);
                Assert.AreEqual(1, chart.VisibleSiteRowCountForTests);
                Assert.AreEqual("ahuna", chart.FirstListedSiteVenueSnapshot);
                chart.SelectSiteFilter(GroundSiteFilter.All);
                Assert.AreEqual(3, chart.VisibleSiteRowCountForTests);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveLZ_SolarMapNetCargoProfitBestSellAndOutboundArbitrage()
        {
            var rootGo = new GameObject("WaveLZSolarMapTestRoot");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();

                var trade = new TacSimTradeAndShipState();
                hud.BindTradeState(trade);

                // Seed 10t Metals purchased @ 200cr + 5t mined Carbon Ore, plus local asks and Stickney vs Luna bulletins
                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": ""ceres"", ""credits_minor"": 100000, ""balance_text"": ""1000.00cr"",
                    ""listings"": [
                        { ""id"": 701, ""side"": ""ask"", ""good"": ""metals"", ""good_label"": ""Metal Concentrate"", ""available_qty"": 20, ""unit_price_minor"": 20000, ""price_text"": ""200.00cr"", ""vendor_name"": ""Occator Foundry"", ""funded"": true },
                        { ""id"": 702, ""side"": ""ask"", ""good"": ""volatiles"", ""good_label"": ""Water Ice"", ""available_qty"": 15, ""unit_price_minor"": 12000, ""price_text"": ""120.00cr"", ""vendor_name"": ""Freeport Ice"", ""funded"": true }
                    ],
                    ""market_bulletins"": {
                        ""published_ic_day"": 25, ""published_ic_secs"": 2160000, ""age_ic_hours"": 1, ""cadence"": ""daily"",
                        ""by_good"": {
                            ""metals"": [
                                { ""venue"": ""stickney"", ""port_id"": ""stickney"", ""port_name"": ""Stickney Yards"", ""best_bid_minor"": 30000, ""best_bid_text"": ""300.00cr"", ""best_bid_qty"": 200, ""is_current_port"": false },
                                { ""venue"": ""luna"", ""port_id"": ""luna"", ""port_name"": ""Aitken Basin"", ""best_bid_minor"": 23000, ""best_bid_text"": ""230.00cr"", ""best_bid_qty"": 100, ""is_current_port"": false }
                            ],
                            ""carbon_ore"": [
                                { ""venue"": ""stickney"", ""port_id"": ""stickney"", ""port_name"": ""Stickney Yards"", ""best_bid_minor"": 8000, ""best_bid_text"": ""80.00cr"", ""best_bid_qty"": 200, ""is_current_port"": false }
                            ]
                        }
                    },
                    ""ship"": {
                        ""hull_id"": ""#701"", ""hull_name"": ""Corridor Lark"", ""docked"": true, ""port"": ""ceres"",
                        ""stowage"": {
                            ""cargo_kg"": 15000, ""cargo_limit_kg"": 100000,
                            ""cargo_l"": 8000, ""cargo_limit_l"": 120000,
                            ""tank_kg"": 60000, ""tank_limit_kg"": 80000,
                            ""stores_days"": 20, ""stores_limit_days"": 120,
                            ""items"": [
                                { ""good"": ""metals"", ""label"": ""Metal Concentrate"", ""qty"": 10, ""unit"": ""t"", ""unit_mass_kg"": 1000, ""total_mass_kg"": 10000, ""avg_cost_minor"": 20000, ""total_cost_minor"": 200000, ""cost_source"": ""purchased"" },
                                { ""good"": ""carbon_ore"", ""label"": ""Carbon Ore"", ""qty"": 5, ""unit"": ""t"", ""unit_mass_kg"": 1000, ""total_mass_kg"": 5000, ""avg_cost_minor"": 0, ""total_cost_minor"": 0, ""cost_source"": ""mined"" }
                            ]
                        }
                    }
                }"));

                var chartFrame = TacSim.Space.TacSimSolarChartFrame.FromJson(JsonNode.Parse(@"{
                    ""chart"": {
                        ""vantage"": { ""body"": ""ceres"", ""port"": ""Ceres Freeport"" },
                        ""bodies"": [
                            { ""id"": ""ceres"", ""label"": ""Ceres"", ""r_au"": 2.77, ""here"": true },
                            { ""id"": ""earth"", ""label"": ""Earth"", ""r_au"": 1.00 },
                            { ""id"": ""luna"", ""label"": ""Luna"", ""parent"": ""earth"", ""r_au"": 1.00 },
                            { ""id"": ""mars"", ""label"": ""Mars"", ""r_au"": 1.52 },
                            { ""id"": ""phobos"", ""label"": ""Phobos"", ""parent"": ""mars"", ""r_au"": 1.52 }
                        ],
                        ""routes"": [
                            { ""to"": ""luna"", ""venue"": ""luna"", ""body"": ""luna"", ""loaded"": { ""total_s"": 500000, ""burn_t"": 55, ""crew_days"": 8 } },
                            { ""to"": ""stickney"", ""venue"": ""stickney"", ""body"": ""phobos"", ""loaded"": { ""total_s"": 356451, ""burn_t"": 50, ""crew_days"": 5 } }
                        ]
                    }
                }"));
                hud.SolarMap.ApplyChartFrame(chartFrame);
                hud.SolarMap.SelectBody("phobos", "stickney");

                // 1. Stickney wins [BEST SELL] (3000 + 400 = 3400cr gross, +1400cr net vs 2000cr cost basis) over Luna (2300cr gross, +300cr net)
                Assert.AreEqual("stickney", hud.SolarMap.BestSellRoutePortId);
                StringAssert.Contains("BEST SELL ~3400cr +1400cr net", hud.SolarMap.SidebarRoutesSummarySnapshot);
                StringAssert.Contains("~2300cr +300cr net", hud.SolarMap.SidebarRoutesSummarySnapshot);
                StringAssert.Contains("Est. ~3400cr", hud.SolarMap.DossierSnapshot);
                StringAssert.Contains("+1400cr net", hud.SolarMap.DossierSnapshot);
                StringAssert.Contains("[BEST SELL]", hud.SolarMap.DossierSnapshot);
                StringAssert.Contains("CARGO ~3400cr (+1400cr net)", hud.SolarMap.PreflightDrawerSnapshot);

                // 2. Outbound bulletin arbitrage surfaces Metal Concentrate (+100cr/t, 5t affordable with 1000cr -> est. +500cr)
                Assert.IsTrue(trade.TryFindBestOutboundArbitrageForPort("stickney", out var arb));
                Assert.AreEqual("metals", arb.GoodSlug);
                Assert.AreEqual(10000L, arb.UnitSpreadMinor);
                Assert.AreEqual(5, arb.LoadableQty);
                Assert.AreEqual(50000L, arb.EstTotalProfitMinor);
                Assert.AreEqual("+market/buy #701=5 go max=100000", arb.AtomicBuyCommand);
                StringAssert.Contains("Outbound trade:", hud.SolarMap.DossierSnapshot);
                StringAssert.Contains("+100cr/t, est. +500cr for 5t", hud.SolarMap.DossierSnapshot);

                // 3. Empty hold falls back to showing top outbound trade margin on preflight hold pill & sidebar route
                trade.CargoLots.Clear();
                trade.ApplyStowageAmbient(new TacSimStowageAmbient { CargoKg = 0, CargoLimitKg = 100000, CargoL = 0, CargoLimitL = 120000, TankKg = 60000, TankLimitKg = 80000, StoresDays = 20, StoresLimitDays = 120 });
                hud.SolarMap.SelectBody("phobos", "stickney");
                StringAssert.Contains("TRADE Metal Concentrate +100cr/t", hud.SolarMap.PreflightDrawerSnapshot);
                StringAssert.Contains("[+100cr/t Metal Concentrate]", hud.SolarMap.SidebarRoutesSummarySnapshot);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveMA_MultiPortBulletinSpreadMatrixFilterAndPlotGuards()
        {
            var rootGo = new GameObject("WaveMASpreadMatrixTestRoot");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();

                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);

                var trade = new TacSimTradeAndShipState();
                hud.BindTradeState(trade);

                // Seed multi-port daily bulletins: Metals (Ceres 200 -> Stickney 300, +100cr/t, buy here) and Industrial Parts (Stickney 400 -> Ceres 620, +220cr/t, remote corridor)
                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": ""ceres"", ""credits_minor"": 500000, ""balance_text"": ""5000.00cr"",
                    ""listings"": [
                        { ""id"": 801, ""side"": ""ask"", ""good"": ""metals"", ""good_label"": ""Metal Concentrate"", ""available_qty"": 50, ""unit_price_minor"": 20000, ""price_text"": ""200.00cr"", ""vendor_name"": ""Occator Foundry"", ""funded"": true }
                    ],
                    ""market_bulletins"": {
                        ""published_ic_day"": 27, ""published_ic_secs"": 2332800, ""age_ic_hours"": 1, ""cadence"": ""daily"",
                        ""by_good"": {
                            ""metals"": [
                                { ""venue"": ""ceres"", ""port_id"": ""ceres"", ""port_name"": ""Ceres Freeport"", ""best_ask_minor"": 20000, ""best_ask_text"": ""200.00cr"", ""best_ask_qty"": 80, ""is_current_port"": true },
                                { ""venue"": ""stickney"", ""port_id"": ""stickney"", ""port_name"": ""Stickney Yards"", ""best_bid_minor"": 30000, ""best_bid_text"": ""300.00cr"", ""best_bid_qty"": 60, ""is_current_port"": false }
                            ],
                            ""industrial_parts"": [
                                { ""venue"": ""stickney"", ""port_id"": ""stickney"", ""port_name"": ""Stickney Yards"", ""best_ask_minor"": 40000, ""best_ask_text"": ""400.00cr"", ""best_ask_qty"": 25, ""is_current_port"": false },
                                { ""venue"": ""ceres"", ""port_id"": ""ceres"", ""port_name"": ""Ceres Freeport"", ""best_bid_minor"": 62000, ""best_bid_text"": ""620.00cr"", ""best_bid_qty"": 40, ""is_current_port"": true }
                            ]
                        }
                    },
                    ""ship"": {
                        ""hull_id"": ""#810"", ""hull_name"": ""Spread Runner"", ""docked"": true, ""port"": ""ceres"",
                        ""stowage"": {
                            ""cargo_kg"": 20000, ""cargo_limit_kg"": 100000,
                            ""cargo_l"": 20000, ""cargo_limit_l"": 120000,
                            ""tank_kg"": 60000, ""tank_limit_kg"": 80000,
                            ""stores_days"": 30, ""stores_limit_days"": 120,
                            ""items"": []
                        }
                    }
                }"));

                hud.OpenTradeAndSailingModal("FREEPORT EXCHANGE", openSailingTab: false);
                hud.SelectExchangeListingFilter(TacSimHudController.ExchangeListingFilter.Spreads);

                // 1. Both corridors appear sorted by hold-scaled Est. Profit: Metals (60t * 100cr = +6000cr) vs Industrial Parts (25t * 220cr = +5500cr)
                Assert.AreEqual(2, hud.VisibleBulletinSpreadCardCount);
                StringAssert.Contains("Metal Concentrate", hud.FirstBulletinSpreadSummarySnapshot);
                StringAssert.Contains("+100cr/t (+50%)", hud.FirstBulletinSpreadSummarySnapshot);
                StringAssert.Contains("+6000cr", hud.FirstBulletinSpreadSummarySnapshot);

                // 2. Search narrows to Industrial Parts (remote corridor Stickney -> Ceres, +220cr/t, +55%)
                hud.SetExchangeSearchQuery("stickney");
                Assert.AreEqual(2, hud.VisibleBulletinSpreadCardCount);
                hud.SetExchangeSearchQuery("industrial");
                Assert.AreEqual(1, hud.VisibleBulletinSpreadCardCount);
                StringAssert.Contains("+220cr/t (+55%)", hud.FirstBulletinSpreadSummarySnapshot);

                // 3. Plot Sell button on remote corridor switches to Sailing & emits +ship/plan ceres
                Assert.IsTrue(hud.TriggerBulletinSpreadActionForTests(0, sellPort: true));
                CollectionAssert.Contains(emitted, "+ship/plan ceres");

                // 4. Reopen Spreads + toggle Buy From Here -> isolates Metals (buy at Ceres), and clicking FILTER BUY jumps to BuyAsks filtered to Metal Concentrate
                hud.OpenTradeAndSailingModal("FREEPORT EXCHANGE", openSailingTab: false);
                hud.SetExchangeSearchQuery(string.Empty);
                hud.SelectExchangeListingFilter(TacSimHudController.ExchangeListingFilter.Spreads);
                hud.SetExchangeSpreadsFromHereOnly(true);
                Assert.AreEqual(1, hud.VisibleBulletinSpreadCardCount);
                Assert.IsTrue(hud.TriggerBulletinSpreadActionForTests(0, sellPort: false));
                Assert.AreEqual(TacSimHudController.ExchangeListingFilter.BuyAsks, hud.ActiveExchangeListingFilter);
                Assert.AreEqual("Metal Concentrate", hud.ActiveExchangeSearchQuery);
                Assert.AreEqual(1, hud.VisibleExchangeListingCardCount);

                // 5. Wrecked hull disables Plot Buy / Plot Sell on spread cards
                var spaceGo = new GameObject("WaveMASpaceStage");
                spaceGo.transform.SetParent(rootGo.transform, false);
                var space = spaceGo.AddComponent<TacSim.Space.SpaceFlightController>();
                space.BuildSpaceStage(null);
                space.ApplyCockpitFeed(JsonNode.Parse(@"{ ""seated"": true, ""hull_pct"": 0 }"));
                hud.BindSpaceStage(space);
                hud.SetExchangeSearchQuery(string.Empty);
                hud.SetExchangeSpreadsFromHereOnly(false);
                hud.SelectExchangeListingFilter(TacSimHudController.ExchangeListingFilter.Spreads);
                Assert.IsFalse(hud.TriggerBulletinSpreadActionForTests(0, sellPort: true));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveMB_SailingPlanBurnAdjustedTripMarginRoundTripReserveAndEmptyHoldTip()
        {
            var rootGo = new GameObject("WaveMBSailingMarginTestRoot");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();

                var trade = new TacSimTradeAndShipState();
                hud.BindTradeState(trade);

                // Seed 10t Metals purchased @ 200cr -> Stickney bid 300cr (+1000cr net)
                // Fuel ask @ 10cr/t (50t = 500cr), Stores ask @ 20cr/d (5d = 100cr) -> Burn 600cr -> Net Trip +400cr!
                // Tank has 60t vs 50t one-way (100t round-trip) -> Round trip short (+40t at destination)
                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": ""ceres"", ""credits_minor"": 100000, ""balance_text"": ""1000.00cr"",
                    ""listings"": [
                        { ""id"": 901, ""side"": ""ask"", ""good"": ""propellant"", ""good_label"": ""Reaction Mass"", ""available_qty"": 200, ""unit_price_minor"": 1000, ""price_text"": ""10.00cr"", ""vendor_name"": ""Occator Tank"", ""funded"": true },
                        { ""id"": 902, ""side"": ""ask"", ""good"": ""provisions"", ""good_label"": ""Crew Provisions"", ""available_qty"": 100, ""unit_price_minor"": 2000, ""price_text"": ""20.00cr"", ""vendor_name"": ""Freeport Stores"", ""funded"": true },
                        { ""id"": 903, ""side"": ""ask"", ""good"": ""metals"", ""good_label"": ""Metal Concentrate"", ""available_qty"": 20, ""unit_price_minor"": 20000, ""price_text"": ""200.00cr"", ""vendor_name"": ""Occator Foundry"", ""funded"": true }
                    ],
                    ""market_bulletins"": {
                        ""published_ic_day"": 28, ""published_ic_secs"": 2419200, ""age_ic_hours"": 1, ""cadence"": ""daily"",
                        ""by_good"": {
                            ""metals"": [
                                { ""venue"": ""stickney"", ""port_id"": ""stickney"", ""port_name"": ""Stickney Yards"", ""best_bid_minor"": 30000, ""best_bid_text"": ""300.00cr"", ""best_bid_qty"": 200, ""is_current_port"": false }
                            ]
                        }
                    },
                    ""ship"": {
                        ""hull_id"": ""#905"", ""hull_name"": ""Margin Swift"", ""docked"": true, ""port"": ""ceres"",
                        ""stowage"": {
                            ""cargo_kg"": 10000, ""cargo_limit_kg"": 100000,
                            ""cargo_l"": 4000, ""cargo_limit_l"": 120000,
                            ""tank_kg"": 60000, ""tank_limit_kg"": 120000,
                            ""stores_days"": 20, ""stores_limit_days"": 120,
                            ""items"": [
                                { ""good"": ""metals"", ""label"": ""Metal Concentrate"", ""qty"": 10, ""unit"": ""t"", ""unit_mass_kg"": 1000, ""total_mass_kg"": 10000, ""avg_cost_minor"": 20000, ""total_cost_minor"": 200000, ""cost_source"": ""purchased"" }
                            ]
                        }
                    }
                }"));

                hud.SolarMap.ApplyChartFrame(TacSim.Space.TacSimSolarChartFrame.FromJson(JsonNode.Parse(@"{
                    ""chart"": {
                        ""vantage"": { ""body"": ""ceres"", ""port"": ""Ceres Freeport"" },
                        ""bodies"": [
                            { ""id"": ""ceres"", ""label"": ""Ceres"", ""r_au"": 2.77, ""here"": true },
                            { ""id"": ""mars"", ""label"": ""Mars"", ""r_au"": 1.52 },
                            { ""id"": ""phobos"", ""label"": ""Phobos"", ""parent"": ""mars"", ""r_au"": 1.52 }
                        ],
                        ""routes"": [
                            { ""to"": ""stickney"", ""venue"": ""stickney"", ""body"": ""phobos"", ""loaded"": { ""total_s"": 356451, ""burn_t"": 50, ""crew_days"": 5 } }
                        ]
                    }
                }")));

                trade.SelectedDestinationPort = "stickney";
                hud.OpenTradeAndSailingModal("FREEPORT EXCHANGE", openSailingTab: true);

                // 1. Round-trip reserve check shows Round trip short (+40t at destination), Cargo Net +1000cr, Burn ~600cr -> Net Trip +400cr
                StringAssert.Contains("Round trip short (60/100t — refuel +40t at destination)", hud.SailingOutputSnapshot);
                StringAssert.Contains("+1000cr net", hud.SailingOutputSnapshot);
                StringAssert.Contains("Burn ~600cr (50t fuel + 5d stores)", hud.SailingOutputSnapshot);
                StringAssert.Contains("Net Trip +400cr", hud.SailingOutputSnapshot);

                // 2. Fueling to 100t clears nothing, and empty hold surfaces EMPTY HOLD TIP for Metal Concentrate
                trade.CargoLots.Clear();
                trade.ApplyStowageAmbient(new TacSimStowageAmbient { CargoKg = 0, CargoLimitKg = 100000, CargoL = 0, CargoLimitL = 120000, TankKg = 100000, TankLimitKg = 120000, StoresDays = 20, StoresLimitDays = 120 });
                hud.RefreshTradeTerminal();
                StringAssert.Contains("[RUN +SHIP/PLAN]", hud.SailingOutputSnapshot);
                StringAssert.Contains("Empty hull: FUEL 100/50t", hud.SailingOutputSnapshot);
                StringAssert.DoesNotContain("[OK]", hud.SailingOutputSnapshot);
                StringAssert.DoesNotContain("ROUND-TRIP", hud.SailingOutputSnapshot);
                StringAssert.Contains("EMPTY HOLD TIP:", hud.SailingOutputSnapshot);
                StringAssert.Contains("Metal Concentrate @ 200cr", hud.SailingOutputSnapshot);
                StringAssert.Contains("+100cr/t, est. +500cr for 5t", hud.SailingOutputSnapshot);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveMC_MultiRigSurfaceFleetAlertsAndClaimRenewalUrgency()
        {
            var rootGo = new GameObject("WaveMCMultiRigClaimTestRoot");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();

                var trade = new TacSimTradeAndShipState();
                hud.BindTradeState(trade);

                var emitted = new List<string>();
                hud.GroundChart.OnCommandRequested += cmd => emitted.Add(cmd);

                // 1. Multi-rig surface excursion: Rig 1 healthy (80%, 2/6t) selected, Rig 2 full + low battery (18%, 6/6t)
                var surfaceGo = new GameObject("WaveMCSurfaceStage");
                surfaceGo.transform.SetParent(rootGo.transform, false);
                var surface = surfaceGo.AddComponent<TacSim.Surface.SurfaceMiningController>();
                hud.Overlays.BindControllers(surface, null, null);
                surface.EnterSurfaceMode();

                surface.ApplySiteMapFrame(JsonNode.Parse(@"{
                    ""width"": 10, ""height"": 10, ""rows"": ["".........."", ""..........""],
                    ""site"": {
                        ""site"": ""Ahuna Flank"", ""family"": ""carbon"", ""addressed"": 1,
                        ""grid"": { ""x0"": 0, ""y0"": 0, ""span"": 10, ""cell_cm"": 1000 },
                        ""hold"": { ""room_t"": 80 },
                        ""rigs"": [
                            { ""slot"": 1, ""mark"": ""#1"", ""cell"": [2, 2], ""charge_pct"": 80, ""hopper"": ""2 of 6 t"", ""line"": ""Rig 1"", ""run"": { ""text"": ""Drilling C4 carbon_ore (2/4)"" } },
                            { ""slot"": 2, ""mark"": ""#2"", ""cell"": [4, 4], ""charge_pct"": 18, ""hopper"": ""6 of 6 t"", ""line"": ""Rig 2"" }
                        ],
                        ""readings"": []
                    }
                }"));
                hud.Overlays.RefreshSurfaceHud();

                // Rig switcher buttons display hopper + FULL/LOW tags, and inactive Rig 2 surfaces an alert + Rig 1 active run
                Assert.AreEqual(1, hud.Overlays.InactiveRigAlertCountForTests);
                StringAssert.Contains("RIG 1 (80% · 2/6t)", hud.Overlays.SurfaceRigButtonLabelsSnapshot);
                StringAssert.Contains("RIG 2 (18% · 6/6t FULL/LOW)", hud.Overlays.SurfaceRigButtonLabelsSnapshot);
                StringAssert.Contains("[RIG 2 ALERT: HOPPER FULL · LOW BATTERY]", hud.Overlays.SurfaceReadingsTextForTests);
                StringAssert.Contains("ACTIVE RUN:", hud.Overlays.SurfaceReadingsTextForTests);
                StringAssert.Contains("Drilling C4 carbon_ore (2/4)", hud.Overlays.SurfaceReadingsTextForTests);

                // 2. Ground Chart claims portfolio sorts renewable claim first, marks [RENEW READY] + (need 25t), and exposes 1-click RENEW BLK C
                trade.IngestServerLine("Your claims (2 of 2):", 0f, out _);
                trade.IngestServerLine("  Kerwan Floor block A: term to Day 190; worked 15 of 40 t.", 0f, out _);
                trade.IngestServerLine("  Ahuna Flank block C: term to Day 196; worked 40 of 40 t.", 0f, out _);
                hud.GroundChart.ApplyGroundFrame(JsonNode.Parse(@"{
                    ""title"": ""Ceres Surface Survey"", ""width"": 8, ""height"": 4, ""rows"": [],
                    ""ground"": {
                        ""body"": ""ceres"", ""name"": ""Ceres"", ""family"": ""carbon"", ""family_word"": ""carbon"",
                        ""families"": [""carbon""], ""ports"": [],
                        ""sites"": [
                            { ""letter"": ""A"", ""site"": ""Ahuna Flank"", ""venue"": ""ahuna"", ""tenure"": ""claimed"", ""best"": ""*"", ""best_line"": ""Rich carbon pocket"", ""passage"": ""passage 2 h 0 min, burn 4 t"" }
                        ],
                        ""lines"": []
                    }
                }"));

                Assert.IsTrue(hud.GroundChart.IsRenewClaimButtonVisible);
                Assert.AreEqual("RENEW BLK C", hud.GroundChart.RenewClaimButtonLabelSnapshot);
                StringAssert.Contains("[RENEW READY]", hud.GroundChart.DossierTextSnapshot);
                StringAssert.Contains("(need 25t)", hud.GroundChart.DossierTextSnapshot);
                // Review B-85: Paid claim renewal requires 2-click confirm before emitting +claim/renew ... go
                Assert.IsFalse(hud.GroundChart.TriggerRenewClaimForTests());
                Assert.IsTrue(hud.GroundChart.IsRenewClaimArmed);
                Assert.AreEqual("CONFIRM RENEW C", hud.GroundChart.RenewClaimButtonLabelSnapshot);
                Assert.AreEqual(0, emitted.Count);
                Assert.IsTrue(hud.GroundChart.TriggerRenewClaimForTests());
                CollectionAssert.Contains(emitted, "+claim/renew ahuna_flank C go");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveMD_SpaceAsteroidClusterRockDossierSpectralValuationAndButtons()
        {
            var rootGo = new GameObject("WaveMDAsteroidClusterTestRoot");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();

                var trade = new TacSimTradeAndShipState();
                hud.BindTradeState(trade);
                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": """",
                    ""market_bulletins"": {
                        ""published_ic_day"": 29, ""published_ic_secs"": 2505600, ""age_ic_hours"": 1, ""cadence"": ""daily"",
                        ""by_good"": {
                            ""strategic_ore"": [
                                { ""venue"": ""stickney"", ""port_id"": ""stickney"", ""port_name"": ""Stickney Yards"", ""best_bid_minor"": 82000, ""best_bid_text"": ""820.00cr"", ""best_bid_qty"": 150, ""is_current_port"": false }
                            ],
                            ""carbon_ore"": [
                                { ""venue"": ""ceres"", ""port_id"": ""ceres"", ""port_name"": ""Ceres Freeport"", ""best_bid_minor"": 6500, ""best_bid_text"": ""65.00cr"", ""best_bid_qty"": 300, ""is_current_port"": false }
                            ]
                        }
                    },
                    ""ship"": {
                        ""hull_id"": ""#920"", ""hull_name"": ""Belt Prospector"", ""docked"": false,
                        ""stowage"": {
                            ""cargo_kg"": 10000, ""cargo_limit_kg"": 86000,
                            ""tank_kg"": 40000, ""tank_limit_kg"": 80000,
                            ""stores_days"": 25, ""stores_limit_days"": 120,
                            ""items"": []
                        }
                    }
                }"));

                var spaceGo = new GameObject("WaveMDSpaceStage");
                spaceGo.transform.SetParent(rootGo.transform, false);
                var space = spaceGo.AddComponent<TacSim.Space.SpaceFlightController>();
                space.BuildSpaceStage(null);
                hud.Overlays.BindControllers(null, null, space);
                hud.Overlays.SetHelmSeatedVisible(true);

                // Seed live cluster holotank with M-TYPE Rock A (1.5km), C-TYPE Rock B (4.2km), S-TYPE Rock C (0.8km)
                space.ApplyHolotankFeed(JsonNode.Parse(@"{
                    ""range_km"": 50,
                    ""contacts"": [
                        { ""id"": ""ship.920"", ""you"": true, ""x_km"": 0, ""y_km"": 0, ""z_km"": 0 },
                        { ""id"": ""A"", ""kind"": ""rock"", ""label"": ""ROCK A (M-TYPE)"", ""spectral"": ""M-TYPE"", ""x_km"": 1.5, ""y_km"": 0, ""z_km"": 0 },
                        { ""id"": ""B"", ""kind"": ""rock"", ""label"": ""ROCK B (C-TYPE)"", ""spectral"": ""C-TYPE"", ""x_km"": 4.2, ""y_km"": 0, ""z_km"": 0 },
                        { ""id"": ""C"", ""kind"": ""rock"", ""label"": ""ROCK C (S-TYPE)"", ""spectral"": ""S-TYPE"", ""x_km"": 0.8, ""y_km"": 0, ""z_km"": 0 }
                    ]
                }"));
                space.ApplyCockpitFeed(JsonNode.Parse(@"{
                    ""seated"": true, ""hull_pct"": 95, ""delta_v_mps"": 350,
                    ""mining"": { ""matched_rock"": ""A"", ""active_drones"": 1 }
                }"));
                hud.Overlays.UpdateOrbitalTargetReadout("A", null, "A", null, null, 1500.0, 1.0);

                // 1. Detected rocks sort nearest-first (C 0.8km -> A 1.5km -> B 4.2km) with spectral classes preserved
                var rocks = space.GetDetectedOrbitalRocks();
                Assert.AreEqual(3, rocks.Count);
                Assert.AreEqual("C", rocks[0].Id);
                Assert.AreEqual("S-TYPE", rocks[0].SpectralClass);
                Assert.AreEqual("A", rocks[1].Id);
                Assert.AreEqual("M-TYPE", rocks[1].SpectralClass);

                // 2. Rock A/B/C buttons display spectral short code + range, and Collar HUD displays M-TYPE live bulletin valuation (820cr/t @ Stickney Yards)
                StringAssert.Contains("ROCK A [M · 1.5km]", hud.Overlays.SpaceRockButtonsSnapshot);
                StringAssert.Contains("ROCK B [C · 4.2km]", hud.Overlays.SpaceRockButtonsSnapshot);
                StringAssert.Contains("ROCK C [S · 800m]", hud.Overlays.SpaceRockButtonsSnapshot);
                StringAssert.Contains("[M-TYPE: Metal + Strategic · Strategic Ore 820cr/t @ Stickney Yards]", hud.Overlays.OrbitalCollarSnapshot);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveME_HistoryBuySellSignalsAndWorksRefiningMargins()
        {
            var rootGo = new GameObject("WaveMEHistoryAndWorksTestRoot");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();

                var trade = new TacSimTradeAndShipState();
                hud.BindTradeState(trade);
                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": ""ceres"",
                    ""market_bulletins"": {
                        ""published_ic_day"": 30, ""published_ic_secs"": 2592000, ""age_ic_hours"": 1, ""cadence"": ""daily"",
                        ""by_good"": {
                            ""metals"": [
                                { ""venue"": ""stickney"", ""port_id"": ""stickney"", ""port_name"": ""Stickney Yards"", ""best_bid_minor"": 31000, ""best_bid_text"": ""310.00cr"", ""best_bid_qty"": 120, ""is_current_port"": false }
                            ],
                            ""metal_ore"": [
                                { ""venue"": ""ceres"", ""port_id"": ""ceres"", ""port_name"": ""Ceres Freeport"", ""best_bid_minor"": 7000, ""best_bid_text"": ""70.00cr"", ""best_bid_qty"": 200, ""is_current_port"": true }
                            ]
                        }
                    },
                    ""ship"": {
                        ""hull_id"": ""#930"", ""hull_name"": ""Refinery Tug"", ""docked"": true,
                        ""stowage"": {
                            ""cargo_kg"": 13000, ""cargo_limit_kg"": 100000,
                            ""tank_kg"": 50000, ""tank_limit_kg"": 80000,
                            ""stores_days"": 30, ""stores_limit_days"": 120,
                            ""items"": [
                                { ""good_id"": ""tacsim:metal_ore"", ""label"": ""Metal Ore"", ""quantity"": 10, ""unit"": ""t"", ""mass_kg"": 10000, ""cost_source"": ""mined"" },
                                { ""good_id"": ""tacsim:carbon_ore"", ""label"": ""Carbon Ore"", ""quantity"": 3, ""unit"": ""t"", ""mass_kg"": 3000, ""cost_source"": ""mined"" }
                            ]
                        }
                    }
                }"));

                // 1. 24-week history Buy Signal when latest ask drops sharply below 24w average
                hud.EconomyPanels.IngestTabEchoLines(TradeTerminalTab.History, new[]
                {
                    "House prices of Volatiles here, by IC week, newest first (4):",
                    "  this IC week: ask 80.00 cr, bid 70.00 cr",
                    "  last IC week: ask 100.00 cr, bid 85.00 cr",
                    "  2 IC weeks ago: ask 110.00 cr, bid 90.00 cr",
                    "  3 IC weeks ago: ask 110.00 cr, bid 95.00 cr"
                });
                Assert.AreEqual("buy", hud.EconomyPanels.LatestHistory.SignalKind);
                Assert.IsTrue(hud.EconomyPanels.LatestHistory.AskAverageMajor.HasValue);
                Assert.AreEqual(100.0, hud.EconomyPanels.LatestHistory.AskAverageMajor.Value, 0.01);
                // Review B-139: 4-week sample displays actual window length ("4w avg") instead of fixed "24w avg"
                StringAssert.Contains("BUY SIGNAL (-20% vs 4w avg)", hud.EconomyPanels.HistorySparkSummarySnapshot);
                StringAssert.Contains("Avg 100.00", hud.EconomyPanels.HistorySparkSummarySnapshot);

                // 2. Price history Sell Signal when latest bid surges above 4w average
                hud.EconomyPanels.IngestTabEchoLines(TradeTerminalTab.History, new[]
                {
                    "House prices of Metals here, by IC week, newest first (4):",
                    "  this IC week: ask 340.00 cr, bid 300.00 cr",
                    "  last IC week: ask 290.00 cr, bid 250.00 cr",
                    "  2 IC weeks ago: ask 280.00 cr, bid 230.00 cr",
                    "  3 IC weeks ago: ask 270.00 cr, bid 220.00 cr"
                });
                Assert.AreEqual("sell", hud.EconomyPanels.LatestHistory.SignalKind);
                StringAssert.Contains("SELL SIGNAL (+20% vs 4w avg)", hud.EconomyPanels.HistorySparkSummarySnapshot);
                StringAssert.Contains("Avg 250.00", hud.EconomyPanels.HistorySparkSummarySnapshot);

                // 3. Port Works refining margin & hold readiness
                Assert.IsTrue(trade.TryEvaluateWorksRecipeMargin("metals", out var millMargin));
                Assert.IsTrue(millMargin.InputsReadyInHold);
                Assert.AreEqual(70000L, millMargin.InputValueMinor);
                Assert.AreEqual(124000L, millMargin.OutputValueMinor);
                Assert.AreEqual(54000L, millMargin.ValueAddMinor);
                Assert.AreEqual("Stickney Yards", millMargin.BestSellPortName);

                hud.SwitchTradeTerminalTab(TradeTerminalTab.Industry, autoQuery: false);
                Assert.IsTrue(hud.EconomyPanels.IsIndustryMarginStripVisible);
                StringAssert.Contains("[REFINING MARGINS]", hud.EconomyPanels.IndustryRefiningMarginSnapshot);
                StringAssert.Contains("Mill Metals", hud.EconomyPanels.IndustryRefiningMarginSnapshot);
                StringAssert.Contains("+540cr", hud.EconomyPanels.IndustryRefiningMarginSnapshot);
                StringAssert.Contains("[READY IN HOLD]", hud.EconomyPanels.IndustryRefiningMarginSnapshot);
                StringAssert.Contains("Hold 3/5 carbon ore", hud.EconomyPanels.IndustryRefiningMarginSnapshot);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveMF_OrbitalOreHoldReturnBannerBestPortAndGuards()
        {
            var rootGo = new GameObject("WaveMFOreReturnTestRoot");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();

                var emitted = new List<string>();
                hud.Overlays.OnCommandRequested += cmd => emitted.Add(cmd);

                var trade = new TacSimTradeAndShipState();
                hud.BindTradeState(trade);
                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": """",
                    ""market_bulletins"": {
                        ""published_ic_day"": 31, ""published_ic_secs"": 2678400, ""age_ic_hours"": 1, ""cadence"": ""daily"",
                        ""by_good"": {
                            ""strategic_ore"": [
                                { ""venue"": ""stickney"", ""port_id"": ""stickney"", ""port_name"": ""Stickney Yards"", ""best_bid_minor"": 85000, ""best_bid_text"": ""850.00cr"", ""best_bid_qty"": 200, ""is_current_port"": false },
                                { ""venue"": ""ceres"", ""port_id"": ""ceres"", ""port_name"": ""Ceres Freeport"", ""best_bid_minor"": 60000, ""best_bid_text"": ""600.00cr"", ""best_bid_qty"": 200, ""is_current_port"": false }
                            ],
                            ""metal_ore"": [
                                { ""venue"": ""stickney"", ""port_id"": ""stickney"", ""port_name"": ""Stickney Yards"", ""best_bid_minor"": 6000, ""best_bid_text"": ""60.00cr"", ""best_bid_qty"": 200, ""is_current_port"": false },
                                { ""venue"": ""ceres"", ""port_id"": ""ceres"", ""port_name"": ""Ceres Freeport"", ""best_bid_minor"": 7000, ""best_bid_text"": ""70.00cr"", ""best_bid_qty"": 200, ""is_current_port"": false }
                            ]
                        }
                    },
                    ""ship"": {
                        ""hull_id"": ""#940"", ""hull_name"": ""Ore Hauler"", ""docked"": false,
                        ""stowage"": {
                            ""cargo_kg"": 80000, ""cargo_limit_kg"": 86000,
                            ""tank_kg"": 45000, ""tank_limit_kg"": 80000,
                            ""stores_days"": 25, ""stores_limit_days"": 120,
                            ""items"": [
                                { ""good_id"": ""tacsim:strategic_ore"", ""label"": ""Strategic Ore"", ""quantity"": 20, ""unit"": ""t"", ""mass_kg"": 20000, ""cost_source"": ""mined"" },
                                { ""good_id"": ""tacsim:metal_ore"", ""label"": ""Metal Ore"", ""quantity"": 60, ""unit"": ""t"", ""mass_kg"": 60000, ""cost_source"": ""mined"" }
                            ]
                        }
                    }
                }"));

                var spaceGo = new GameObject("WaveMFSpaceStage");
                spaceGo.transform.SetParent(rootGo.transform, false);
                var space = spaceGo.AddComponent<TacSim.Space.SpaceFlightController>();
                space.BuildSpaceStage(null);
                hud.Overlays.BindControllers(null, null, space);
                hud.Overlays.SetHelmSeatedVisible(true);

                space.ApplyCockpitFeed(JsonNode.Parse(@"{
                    ""seated"": true, ""hull_pct"": 98, ""delta_v_mps"": 400,
                    ""mining"": { ""matched_rock"": ""A"", ""active_drones"": 2 }
                }"));
                hud.Overlays.UpdateOrbitalTargetReadout("A", null, "A", null, null, 800.0, 0.2);

                // 1. Stickney wins: 20*850 + 60*60 = 17,000 + 3,600 = 20,600cr (vs Ceres 20*600 + 60*70 = 16,200cr)
                Assert.IsTrue(hud.Overlays.IsOrbitalOreReturnBarVisible);
                StringAssert.Contains("80/86t (93%)", hud.Overlays.OrbitalOreReturnSnapshot);
                StringAssert.Contains("20t Strategic Ore, 60t Metal Ore", hud.Overlays.OrbitalOreReturnSnapshot);
                StringAssert.Contains("Best Return: Stickney Yards (~20600cr)", hud.Overlays.OrbitalOreReturnSnapshot);
                Assert.IsTrue(hud.Overlays.IsOrbitalOreReturnPlanInteractable);
                StringAssert.Contains("PLAN RETURN -> STICKNEY YARDS", hud.Overlays.OrbitalOreReturnPlanLabelSnapshot);
                Assert.IsTrue(hud.Overlays.ClickOrbitalOreReturnPlanForTests());
                CollectionAssert.Contains(emitted, "+ship/plan stickney");

                // 2. 0 dV disables Plan Return
                space.ApplyCockpitFeed(JsonNode.Parse(@"{ ""seated"": true, ""hull_pct"": 98, ""delta_v_mps"": 0 }"));
                hud.Overlays.UpdateOrbitalTargetReadout("A", null, "A", null, null, 800.0, 0.2);
                Assert.IsFalse(hud.Overlays.IsOrbitalOreReturnPlanInteractable);
                Assert.AreEqual("0 dV", hud.Overlays.OrbitalOreReturnPlanLabelSnapshot);

                // 3. Wrecked hull disables Plan Return
                space.ApplyCockpitFeed(JsonNode.Parse(@"{ ""seated"": true, ""hull_pct"": 0, ""delta_v_mps"": 400 }"));
                hud.Overlays.UpdateOrbitalTargetReadout("A", null, "A", null, null, 800.0, 0.2);
                Assert.IsFalse(hud.Overlays.IsOrbitalOreReturnPlanInteractable);
                Assert.AreEqual("HULL WRECKED", hud.Overlays.OrbitalOreReturnPlanLabelSnapshot);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveMG_JobsBoardRouteSynergyYieldPerTonneAndHoldFitRanking()
        {
            var rootGo = new GameObject("WaveMGJobsSynergyTestRoot");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();

                var trade = new TacSimTradeAndShipState();
                trade.SelectedDestinationPort = "stickney";
                hud.BindTradeState(trade);
                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": ""ceres"",
                    ""ship"": {
                        ""hull_id"": ""#950"", ""hull_name"": ""Corridor Freighter"", ""docked"": true,
                        ""stowage"": {
                            ""cargo_kg"": 80000, ""cargo_limit_kg"": 100000,
                            ""tank_kg"": 50000, ""tank_limit_kg"": 80000,
                            ""stores_days"": 30, ""stores_limit_days"": 120,
                            ""items"": [
                                { ""good_id"": ""tacsim:metals"", ""label"": ""Metals"", ""quantity"": 80, ""unit"": ""t"", ""mass_kg"": 80000 }
                            ]
                        }
                    }
                }"));

                // Ship has 20t free hold and is heading to Stickney Yards.
                // 3 contracts:
                //  - #101: 10t to Vesta (non-synergy, 300cr -> 30cr/t)
                //  - #102: 30t to Stickney (synergy, OVER hold by +10t, 1200cr -> 40cr/t)
                //  - #103: 15t to Stickney (synergy, FITS hold 15/20t free, 900cr -> 60cr/t) -> MUST sort first!
                hud.EconomyPanels.IngestTabEchoLines(TradeTerminalTab.Jobs, new[]
                {
                    "Jobs on this board (3):",
                    "Haul: 10 t volatiles to Vesta. Pays 300.00cr, bond 50.00cr.",
                    "  4 IC days from acceptance; posted by Vesta Trade. Take it: +haul/accept 101",
                    "Haul: 30 t metals to Stickney Yards. Pays 1200.00cr, bond 200.00cr.",
                    "  5 IC days from acceptance; posted by Phobos Dock. Take it: +haul/accept 102",
                    "Haul: 15 t structural alloy stock to Stickney Yards. Pays 900.00cr, bond 150.00cr.",
                    "  5 IC days from acceptance; posted by Stickney Yard. Take it: +haul/accept 103"
                });

                StringAssert.Contains("[ROUTE SYNERGY] 2 contracts -> Stickney Yards (+2100cr stackable)", hud.EconomyPanels.JobsSynergySummarySnapshot);
                StringAssert.Contains("[ROUTE SYNERGY]", hud.EconomyPanels.FirstJobCardTextSnapshot);
                StringAssert.Contains("15 t structural alloy stock to Stickney Yards", hud.EconomyPanels.FirstJobCardTextSnapshot);
                StringAssert.Contains("60cr/t", hud.EconomyPanels.FirstJobCardTextSnapshot);
                StringAssert.Contains("Fits hold (15/20t free)", hud.EconomyPanels.FirstJobCardTextSnapshot);
                StringAssert.Contains("Over hold (+10t short)", hud.EconomyPanels.JobsCardsSummarySnapshot);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveMH_PortLockerValuationArrearsAlertAndCommodityFilter()
        {
            var rootGo = new GameObject("WaveMHLockerValuationTestRoot");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();

                var emitted = new List<string>();
                hud.InventoryModal.OnTransferCommandRequested += cmd => emitted.Add(cmd);

                var trade = new TacSimTradeAndShipState();
                hud.BindTradeState(trade);
                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": ""ceres"",
                    ""market_bulletins"": {
                        ""published_ic_day"": 32, ""published_ic_secs"": 2764800, ""age_ic_hours"": 1, ""cadence"": ""daily"",
                        ""by_good"": {
                            ""metals"": [
                                { ""venue"": ""stickney"", ""port_id"": ""stickney"", ""port_name"": ""Stickney Yards"", ""best_bid_minor"": 31000, ""best_bid_text"": ""310.00cr"", ""best_bid_qty"": 120, ""is_current_port"": false }
                            ],
                            ""carbon_ore"": [
                                { ""venue"": ""ceres"", ""port_id"": ""ceres"", ""port_name"": ""Ceres Freeport"", ""best_bid_minor"": 6500, ""best_bid_text"": ""65.00cr"", ""best_bid_qty"": 250, ""is_current_port"": true }
                            ]
                        }
                    },
                    ""ship"": {
                        ""hull_id"": ""#960"", ""hull_name"": ""Vault Trader"", ""docked"": true,
                        ""stowage"": {
                            ""vault_id"": 401, ""cargo_kg"": 15000, ""cargo_limit_kg"": 100000,
                            ""tank_kg"": 50000, ""tank_limit_kg"": 80000,
                            ""stores_days"": 30, ""stores_limit_days"": 120,
                            ""items"": [
                                { ""good_id"": ""tacsim:metal_ore"", ""label"": ""Metal Ore"", ""quantity"": 10, ""unit"": ""t"", ""mass_kg"": 10000 },
                                { ""good_id"": ""tacsim:volatiles"", ""label"": ""Volatiles"", ""quantity"": 5, ""unit"": ""t"", ""mass_kg"": 5000 }
                            ]
                        }
                    },
                    ""locker"": {
                        ""open"": true, ""venue"": ""ceres"", ""vault_id"": 501,
                        ""mass_kg"": 14000, ""mass_limit_kg"": 20000,
                        ""volume_l"": 6000, ""volume_limit_l"": 40000,
                        ""rate_minor"": 1400, ""rate_text"": ""14.00cr"",
                        ""arrears_minor"": 4200, ""arrears_text"": ""42.00cr"",
                        ""items"": [
                            { ""good_id"": ""tacsim:metals"", ""label"": ""Metals"", ""quantity"": 10, ""unit"": ""t"", ""mass_kg"": 10000 },
                            { ""good_id"": ""tacsim:carbon_ore"", ""label"": ""Carbon Ore"", ""quantity"": 4, ""unit"": ""t"", ""mass_kg"": 4000 }
                        ]
                    }
                }"));

                hud.InventoryModal.SetOpen(true);
                hud.InventoryModal.SetLockerViewOpen(true);

                // 1. Total locker valuation: 10*310 + 4*65 = 3,100 + 260 = 3,360cr (Best: Stickney Yards) + Arrears alert
                Assert.IsTrue(hud.InventoryModal.HasLockerArrearsWarning);
                StringAssert.Contains("Est. Value ~3360cr", hud.InventoryModal.LockerSummarySnapshot);
                StringAssert.Contains("Best: Stickney Yards", hud.InventoryModal.LockerSummarySnapshot);
                StringAssert.Contains("[ARREARS DUE: 42.00cr]", hud.InventoryModal.LockerSummarySnapshot);
                StringAssert.Contains("Metals · 10 t · ~3100cr @ Stickney Yards", hud.InventoryModal.LockerVaultRowsSnapshot);
                StringAssert.Contains("Carbon Ore · 4 t · ~260cr @ Ceres Freeport", hud.InventoryModal.LockerVaultRowsSnapshot);

                // 2. Check Debts button dispatches +debts
                Assert.IsTrue(hud.InventoryModal.TriggerLockerCheckDebtsForTests());
                CollectionAssert.Contains(emitted, "+debts");

                // 3. Dual-pane filter narrows both Ship Hold and Port Locker lists to matching commodities
                Assert.AreEqual(2, hud.InventoryModal.VisibleLockerFilteredHoldCount);
                Assert.AreEqual(2, hud.InventoryModal.VisibleLockerFilteredVaultCount);
                hud.InventoryModal.SetLockerSearchQuery("ore");
                Assert.AreEqual(1, hud.InventoryModal.VisibleLockerFilteredHoldCount);
                Assert.AreEqual(1, hud.InventoryModal.VisibleLockerFilteredVaultCount);
                StringAssert.Contains("Carbon Ore", hud.InventoryModal.LockerVaultRowsSnapshot);
                StringAssert.DoesNotContain("Metals", hud.InventoryModal.LockerVaultRowsSnapshot);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveMI_GroundMiningSiteOreMarketHopperValuationAndDossier()
        {
            var rootGo = new GameObject("WaveMISurfaceOreMarketTestRoot");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();

                var trade = new TacSimTradeAndShipState();
                hud.BindTradeState(trade);
                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": ""ceres"",
                    ""market_bulletins"": {
                        ""published_ic_day"": 33, ""published_ic_secs"": 2851200, ""age_ic_hours"": 1, ""cadence"": ""daily"",
                        ""by_good"": {
                            ""strategic_ore"": [
                                { ""venue"": ""stickney"", ""port_id"": ""stickney"", ""port_name"": ""Stickney Yards"", ""best_bid_minor"": 82000, ""best_bid_text"": ""820.00cr"", ""best_bid_qty"": 150, ""is_current_port"": false }
                            ],
                            ""carbon_ore"": [
                                { ""venue"": ""ceres"", ""port_id"": ""ceres"", ""port_name"": ""Ceres Freeport"", ""best_bid_minor"": 6500, ""best_bid_text"": ""65.00cr"", ""best_bid_qty"": 250, ""is_current_port"": true }
                            ]
                        }
                    },
                    ""ship"": {
                        ""hull_id"": ""#970"", ""hull_name"": ""Ceres Digger"", ""docked"": false,
                        ""stowage"": {
                            ""cargo_kg"": 10000, ""cargo_limit_kg"": 86000,
                            ""tank_kg"": 50000, ""tank_limit_kg"": 80000,
                            ""stores_days"": 30, ""stores_limit_days"": 120,
                            ""items"": []
                        }
                    }
                }"));

                var surfaceGo = new GameObject("WaveMISurfaceStage");
                surfaceGo.transform.SetParent(rootGo.transform, false);
                var surface = surfaceGo.AddComponent<TacSim.Surface.SurfaceMiningController>();
                hud.Overlays.BindControllers(surface, null, null);
                surface.EnterSurfaceMode();

                surface.ApplySiteMapFrame(JsonNode.Parse(@"{
                    ""width"": 10, ""height"": 10, ""rows"": ["".........."", ""..........""],
                    ""site"": {
                        ""site"": ""Occator Ridge"", ""family"": ""strategic"", ""addressed"": 1,
                        ""grid"": { ""x0"": 0, ""y0"": 0, ""span"": 10, ""cell_cm"": 1000 },
                        ""hold"": { ""room_t"": 76 },
                        ""rigs"": [
                            { ""slot"": 1, ""mark"": ""#1"", ""cell"": [2, 2], ""charge_pct"": 90, ""hopper"": ""4 of 6 t"", ""line"": ""Rig 1"" }
                        ],
                        ""readings"": []
                    }
                }"));
                hud.Overlays.RefreshSurfaceHud();

                // 1. Surface HUD displays live Strategic Ore 820cr/t @ Stickney Yards, 4t Hopper (~3280cr), and 76t Free Hold (~62320cr)
                StringAssert.Contains("SITE ORE MARKET: Strategic Ore 820cr/t @ Stickney Yards", hud.Overlays.SurfaceOreMarketSnapshot);
                StringAssert.Contains("Hopper (4t): ~3280cr", hud.Overlays.SurfaceOreMarketSnapshot);
                StringAssert.Contains("Free Hold (76t): ~62320cr", hud.Overlays.SurfaceOreMarketSnapshot);
                StringAssert.Contains("SITE ORE MARKET:", hud.Overlays.SurfaceReadingsTextForTests);

                // 2. Ground Chart dossier also displays live ORE MARKET valuation for the selected site's reading
                hud.GroundChart.ApplyGroundFrame(JsonNode.Parse(@"{
                    ""title"": ""Ceres Surface Survey"", ""width"": 8, ""height"": 4, ""rows"": [],
                    ""ground"": {
                        ""body"": ""ceres"", ""name"": ""Ceres"", ""family"": ""carbon"", ""family_word"": ""carbon"",
                        ""families"": [""carbon"", ""strategic""], ""ports"": [],
                        ""sites"": [
                            { ""letter"": ""A"", ""site"": ""Occator Ridge"", ""venue"": ""occator"", ""tenure"": ""open"", ""best"": ""*"", ""best_line"": ""Rich strategic_ore pocket"", ""passage"": ""passage 2 h 0 min, burn 4 t"" }
                        ],
                        ""lines"": []
                    }
                }"));
                StringAssert.Contains("ORE MARKET:", hud.GroundChart.DossierTextSnapshot);
                StringAssert.Contains("Strategic Ore 820cr/t @ Stickney Yards", hud.GroundChart.DossierTextSnapshot);
                StringAssert.Contains("Free Hold (76t): ~62320cr", hud.GroundChart.DossierTextSnapshot);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveMJ_PersonalMarketPostPricingAssistantAndUndercutPresets()
        {
            var rootGo = new GameObject("WaveMJPersonalPostTestRoot");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();

                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);

                var trade = new TacSimTradeAndShipState();
                hud.BindTradeState(trade);
                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": ""ceres"",
                    ""listings"": [
                        { ""id"": 501, ""side"": ""ask"", ""good"": ""tacsim:metals"", ""good_label"": ""Metals"", ""vendor_name"": ""House"", ""available_qty"": 50, ""unit_price_minor"": 25000, ""price_text"": ""250.00cr"" },
                        { ""id"": 502, ""side"": ""bid"", ""good"": ""tacsim:metals"", ""good_label"": ""Metals"", ""vendor_name"": ""Buyer"", ""available_qty"": 30, ""unit_price_minor"": 21000, ""price_text"": ""210.00cr"" }
                    ],
                    ""ship"": {
                        ""hull_id"": ""#980"", ""hull_name"": ""Market Maker"", ""docked"": true,
                        ""stowage"": {
                            ""cargo_kg"": 10000, ""cargo_limit_kg"": 100000,
                            ""tank_kg"": 50000, ""tank_limit_kg"": 80000,
                            ""stores_days"": 30, ""stores_limit_days"": 120,
                            ""items"": [
                                { ""good_id"": ""tacsim:metals"", ""label"": ""Metals"", ""quantity"": 10, ""unit"": ""t"", ""mass_kg"": 10000 }
                            ]
                        }
                    }
                }"));

                hud.EconomyPanels.SetPersonalPostOpen(true);
                Assert.IsTrue(hud.EconomyPanels.IsPersonalPostOpen);

                // 1. Bare goods slug ("metals") is rejected as a post target (Review B-58); valid 16-hex lot ID with metals pricing ref works
                hud.EconomyPanels.SetPersonalPostTargetAndPriceForTests("metals", 275m, 7);
                StringAssert.Contains("16-hex lot ID", hud.EconomyPanels.PersonalPostPricingHintSnapshot);
                Assert.IsFalse(hud.EconomyPanels.TriggerPersonalPostSubmitForTests());
                Assert.AreEqual(0, emitted.Count);

                // 2. Valid 16-hex lot ID + metals pricing ref flags Above best ask (+10%) and shows fee-net hold proceeds (~2613cr = 2750cr minus 1% listing + 3% cut + 1% levy)
                hud.EconomyPanels.SetPersonalPostPricingGoodRefForTests("metals");
                hud.EconomyPanels.SetPersonalPostTargetAndPriceForTests("lot#0123456789abcdef", 275m, 7);
                StringAssert.Contains("Best Ask 250.00cr", hud.EconomyPanels.PersonalPostPricingHintSnapshot);
                StringAssert.Contains("Best Bid 210.00cr", hud.EconomyPanels.PersonalPostPricingHintSnapshot);
                StringAssert.Contains("Above best ask (+10%)", hud.EconomyPanels.PersonalPostPricingHintSnapshot);
                StringAssert.Contains("Hold 10t ~2613cr", hud.EconomyPanels.PersonalPostPricingHintSnapshot);

                // 3. Undercut preset sets 247cr (-1% below 250cr), shows net proceeds (~2347cr), and emits +market/post lot#0123456789abcdef price=24700 days=7
                Assert.IsTrue(hud.EconomyPanels.ApplyPersonalPostPresetForTests("undercut"));
                Assert.AreEqual("247", hud.EconomyPanels.PersonalPostPriceTextForTests);
                StringAssert.Contains("Undercuts best ask (-1%)", hud.EconomyPanels.PersonalPostPricingHintSnapshot);
                StringAssert.Contains("Hold 10t ~2347cr", hud.EconomyPanels.PersonalPostPricingHintSnapshot);
                Assert.IsTrue(hud.EconomyPanels.TriggerPersonalPostSubmitForTests());
                CollectionAssert.Contains(emitted, "+market/post lot#0123456789abcdef price=24700 days=7");

                // 4. Match Bid preset sets 210cr -> Review B-79: warns to sell into bid to avoid 1% listing fee (never claims "Instant fill")
                Assert.IsTrue(hud.EconomyPanels.ApplyPersonalPostPresetForTests("match_bid"));
                Assert.AreEqual("210", hud.EconomyPanels.PersonalPostPriceTextForTests);
                StringAssert.DoesNotContain("Instant fill", hud.EconomyPanels.PersonalPostPricingHintSnapshot);
                StringAssert.Contains("sell into bid to avoid 1% listing fee", hud.EconomyPanels.PersonalPostPricingHintSnapshot);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveMK_CoopCharterBuyoutLiquidationAndCorridorRunForecast()
        {
            var rootGo = new GameObject("WaveMKCoopForecastTestRoot");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();

                var trade = new TacSimTradeAndShipState();
                hud.BindTradeState(trade);

                // Shortfall = 2,000.00cr (Cash 18,000 / Buyout 20,000), Lay = 150‰ (15%)
                trade.IngestServerLine("Statement: the Salt Moth (DR-01), First Captain program.", 1f, out _);
                trade.IngestServerLine("  Terms: stake 20,000.00cr; 150‰ of trading margin; buyout 20,000.00cr.", 1f, out _);
                trade.IngestServerLine("  Sales: 4; margin 5,000.00cr; Co-op share paid 750.00cr.", 1f, out _);
                trade.IngestServerLine("  Cash: 18,000.00cr available; the buyout is 20,000.00cr.", 1f, out _);
                trade.IngestServerLine("  Charter: in force.", 1f, out _);

                // 1. Hold carries 10t Metals (avg cost 200cr -> Stickney bid 300cr -> gross 3,000cr, margin 1,000cr, 15% lay = 150cr -> net 2,850cr >= 2,000cr shortfall -> +850cr surplus!)
                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": ""ceres"",
                    ""market_bulletins"": {
                        ""published_ic_day"": 34, ""published_ic_secs"": 2937600, ""age_ic_hours"": 1, ""cadence"": ""daily"",
                        ""by_good"": {
                            ""metals"": [
                                { ""venue"": ""ceres"", ""port_id"": ""ceres"", ""port_name"": ""Ceres Freeport"", ""best_ask_minor"": 20000, ""best_ask_text"": ""200.00cr"", ""best_ask_qty"": 20, ""is_current_port"": true },
                                { ""venue"": ""stickney"", ""port_id"": ""stickney"", ""port_name"": ""Stickney Yards"", ""best_bid_minor"": 30000, ""best_bid_text"": ""300.00cr"", ""best_bid_qty"": 20, ""is_current_port"": false }
                            ]
                        }
                    },
                    ""ship"": {
                        ""hull_id"": ""#990"", ""hull_name"": ""Salt Moth"", ""docked"": true,
                        ""stowage"": {
                            ""cargo_kg"": 10000, ""cargo_limit_kg"": 100000,
                            ""tank_kg"": 50000, ""tank_limit_kg"": 80000,
                            ""stores_days"": 30, ""stores_limit_days"": 120,
                            ""items"": [
                                { ""good_id"": ""tacsim:metals"", ""label"": ""Metals"", ""quantity"": 10, ""unit"": ""t"", ""mass_kg"": 10000, ""avg_cost_minor"": 20000, ""cost_source"": ""purchased"" }
                            ]
                        }
                    }
                }"));

                hud.CharacterSheet.SetOpen(true);
                hud.CharacterSheet.SelectTab(CharacterSheetTab.ShipCargo);
                StringAssert.Contains("Hold cargo closes buyout!", hud.CharacterSheet.CoopBuyoutForecastSnapshot);
                StringAssert.Contains("Stickney Yards (~2850cr net after 15% lay) leaves +850cr surplus", hud.CharacterSheet.CoopBuyoutForecastSnapshot);
                StringAssert.Contains("BUYOUT FORECAST:", hud.CharacterSheet.ShipOrdersSnapshot);

                // 2. Empty hold: 20t spread * 100cr = 2,000cr gross profit * 85% keeper = 1,700cr/run -> ~2 runs for 2,000cr shortfall
                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": ""ceres"",
                    ""ship"": {
                        ""hull_id"": ""#990"", ""hull_name"": ""Salt Moth"", ""docked"": true,
                        ""stowage"": {
                            ""cargo_kg"": 0, ""cargo_limit_kg"": 100000,
                            ""tank_kg"": 50000, ""tank_limit_kg"": 80000,
                            ""stores_days"": 30, ""stores_limit_days"": 120,
                            ""items"": []
                        }
                    }
                }"));
                hud.CharacterSheet.RefreshContents();
                StringAssert.Contains("~2 runs to buyout on Metal Concentrate (Ceres Freeport -> Stickney Yards) (~1700cr/run net after 15% lay)", hud.CharacterSheet.CoopBuyoutForecastSnapshot);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveML_FiledSailingPlanPnlForecastAndLiveBulletinLoopQueuer()
        {
            TacSimFeatureSwitches.SetTradeLoopsForTests(true);
            var rootGo = new GameObject("WaveMLSailingPlanPnlTestRoot");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();

                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);

                var trade = new TacSimTradeAndShipState();
                hud.BindTradeState(trade);
                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": ""ceres"",
                    ""market_bulletins"": {
                        ""published_ic_day"": 35, ""published_ic_secs"": 3024000, ""age_ic_hours"": 1, ""cadence"": ""daily"",
                        ""by_good"": {
                            ""metals"": [
                                { ""venue"": ""ceres"", ""port_id"": ""ceres"", ""port_name"": ""Ceres Freeport"", ""best_ask_minor"": 20000, ""best_ask_text"": ""200.00cr"", ""best_ask_qty"": 25, ""is_current_port"": true },
                                { ""venue"": ""stickney"", ""port_id"": ""stickney"", ""port_name"": ""Stickney Yards"", ""best_bid_minor"": 30000, ""best_bid_text"": ""300.00cr"", ""best_bid_qty"": 25, ""is_current_port"": false }
                            ]
                        }
                    },
                    ""ship"": {
                        ""hull_id"": ""#995"", ""hull_name"": ""Loop Freighter"", ""docked"": true,
                        ""stowage"": {
                            ""cargo_kg"": 0, ""cargo_limit_kg"": 100000,
                            ""tank_kg"": 50000, ""tank_limit_kg"": 80000,
                            ""stores_days"": 30, ""stores_limit_days"": 120,
                            ""items"": []
                        }
                    }
                }"));

                // 1. Feed filed 3-leg sailing plan (buy 20 metals @ Ceres -> depart stickney -> sell 20 metals @ Stickney)
                trade.IngestServerLine("The Loop Freighter's sailing plan (FPC-D-0401), revision 2: running.", 1f, out _);
                trade.IngestServerLine("  1. buy metals 20 — next", 1f, out _);
                trade.IngestServerLine("  2. depart stickney — pending", 1f, out _);
                trade.IngestServerLine("  3. sell metals 20 — pending", 1f, out _);
                hud.SwitchTradeTerminalTab(TradeTerminalTab.Sailing, autoQuery: false);

                // P/L forecast: Buy 20*200 = 4,000cr -> Sell 20*300 = 6,000cr (Est. +2,000cr net across 3 legs)
                StringAssert.Contains("Plan Forecast: Buy ~4000cr -> Sell ~6000cr (Est. +2000cr net across 3 legs)", hud.SailingPlanPnlSnapshot);

                // 2. Queue Top Loop button exposes live 25t Metal Concentrate -> Stickney Yards (+2500cr) and emits 3 legs + +ship/orders
                Assert.IsTrue(hud.IsTopBulletinLoopInteractable);
                StringAssert.Contains("Queue Top Loop: 25t Metal Concentrate -> Stickney Yards (+2500cr)", hud.TopBulletinLoopLabelSnapshot);
                emitted.Clear();
                Assert.IsTrue(hud.TriggerQueueTopBulletinLoopForTests());
                TacSimSecondPressTests.FileOrders(hud.BatchQueue);
                // B-133: the filed plan ends at Stickney, so the run sails back before it buys here.
                Assert.AreEqual("+ship/order depart ceres", emitted[0]);
                Assert.IsTrue(emitted[1].StartsWith("+ship/order buy metals 25"));
                Assert.IsTrue(emitted.Exists(c => c.StartsWith("+ship/order buy metals 25", System.StringComparison.Ordinal)));
                CollectionAssert.Contains(emitted, "+ship/order depart stickney");
                Assert.IsTrue(emitted.Exists(c => c.StartsWith("+ship/order sell metals all", System.StringComparison.Ordinal)));
                CollectionAssert.Contains(emitted, "+ship/orders");

                // 3. Wrecked hull disables Queue Top Loop button
                var spaceGo = new GameObject("WaveMLSpaceStage");
                spaceGo.transform.SetParent(rootGo.transform, false);
                var space = spaceGo.AddComponent<TacSim.Space.SpaceFlightController>();
                space.BuildSpaceStage(null);
                hud.BindSpaceStage(space);
                space.ApplyCockpitFeed(JsonNode.Parse(@"{ ""seated"": true, ""hull_pct"": 0 }"));
                hud.SwitchTradeTerminalTab(TradeTerminalTab.Sailing, autoQuery: false);
                Assert.IsFalse(hud.IsTopBulletinLoopInteractable);
                Assert.AreEqual("Hull Wrecked", hud.TopBulletinLoopLabelSnapshot);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveMM_SpaceMiningHoldUpsideFullHoldGuardAndTopOreRockRecommendation()
        {
            var rootGo = new GameObject("WaveMMSpaceMiningUpsideTestRoot");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();

                var emitted = new List<string>();
                hud.Overlays.OnCommandRequested += cmd => emitted.Add(cmd);

                var trade = new TacSimTradeAndShipState();
                hud.BindTradeState(trade);
                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": """",
                    ""market_bulletins"": {
                        ""published_ic_day"": 35, ""published_ic_secs"": 3024000, ""age_ic_hours"": 1, ""cadence"": ""daily"",
                        ""by_good"": {
                            ""strategic_ore"": [
                                { ""venue"": ""stickney"", ""port_id"": ""stickney"", ""port_name"": ""Stickney Yards"", ""best_bid_minor"": 82000, ""best_bid_text"": ""820.00cr"", ""best_bid_qty"": 12, ""is_current_port"": false }
                            ],
                            ""carbon_ore"": [
                                { ""venue"": ""ceres"", ""port_id"": ""ceres"", ""port_name"": ""Ceres Freeport"", ""best_bid_minor"": 6500, ""best_bid_text"": ""65.00cr"", ""best_bid_qty"": 300, ""is_current_port"": false }
                            ]
                        }
                    },
                    ""ship"": {
                        ""hull_id"": ""#955"", ""hull_name"": ""Belt Prospector"", ""docked"": false,
                        ""stowage"": {
                            ""cargo_kg"": 25000, ""cargo_limit_kg"": 100000,
                            ""tank_kg"": 40000, ""tank_limit_kg"": 80000,
                            ""stores_days"": 25, ""stores_limit_days"": 120,
                            ""items"": []
                        }
                    }
                }"));

                var spaceGo = new GameObject("WaveMMSpaceStage");
                spaceGo.transform.SetParent(rootGo.transform, false);
                var space = spaceGo.AddComponent<TacSim.Space.SpaceFlightController>();
                space.BuildSpaceStage(null);
                hud.Overlays.BindControllers(null, null, space);
                hud.Overlays.SetHelmSeatedVisible(true);

                space.ApplyHolotankFeed(JsonNode.Parse(@"{
                    ""range_km"": 50,
                    ""contacts"": [
                        { ""id"": ""ship.955"", ""you"": true, ""x_km"": 0, ""y_km"": 0, ""z_km"": 0 },
                        { ""id"": ""A"", ""kind"": ""rock"", ""label"": ""ROCK A (M-TYPE)"", ""spectral"": ""M-TYPE"", ""x_km"": 2.4, ""y_km"": 0, ""z_km"": 0 },
                        { ""id"": ""B"", ""kind"": ""rock"", ""label"": ""ROCK B (C-TYPE)"", ""spectral"": ""C-TYPE"", ""x_km"": 0.6, ""y_km"": 0, ""z_km"": 0 }
                    ]
                }"));

                // 1. Matched on lower-value C-TYPE Rock B (65cr/t, 75t free -> ~4875cr upside); Top Ore recommends M-TYPE Rock A (820cr/t)
                space.ApplyCockpitFeed(JsonNode.Parse(@"{
                    ""seated"": true, ""hull_pct"": 98, ""delta_v_mps"": 400,
                    ""mining"": { ""matched_rock"": ""B"", ""active_drones"": 0 }
                }"));
                hud.Overlays.UpdateOrbitalTargetReadout("B", null, "B", null, null, 600.0, 0.2);

                StringAssert.Contains("Free Hold Upside: ~4875cr", hud.Overlays.OrbitalCollarSnapshot);
                Assert.IsTrue(hud.Overlays.IsSpaceTopOreRockVisible);
                Assert.IsTrue(hud.Overlays.IsSpaceTopOreRockInteractable);
                Assert.AreEqual("TOP ORE: A (820cr/t)", hud.Overlays.SpaceTopOreRockButtonLabelSnapshot);
                StringAssert.Contains("TOP ORE: ROCK A (M-TYPE · Strategic Ore 820cr/t @ Stickney Yards)", hud.Overlays.SpaceTopOreRockSummarySnapshot);
                Assert.IsTrue(hud.Overlays.TriggerSpaceTopOreRockForTests());
                CollectionAssert.Contains(emitted, "space:rock:A");

                // 2. 0 dV disables Top Ore rock approach button
                space.ApplyCockpitFeed(JsonNode.Parse(@"{
                    ""seated"": true, ""hull_pct"": 98, ""delta_v_mps"": 0,
                    ""mining"": { ""matched_rock"": ""B"", ""active_drones"": 0 }
                }"));
                hud.Overlays.UpdateOrbitalTargetReadout("B", null, "B", null, null, 600.0, 0.2);
                Assert.IsFalse(hud.Overlays.IsSpaceTopOreRockInteractable);
                Assert.AreEqual("0 dV", hud.Overlays.SpaceTopOreRockButtonLabelSnapshot);

                // 3. Matched on Top Ore Rock A (M-TYPE, the bid takes 12t -> ~9840cr upside), Top Ore marks ACTIVE
                space.ApplyCockpitFeed(JsonNode.Parse(@"{
                    ""seated"": true, ""hull_pct"": 98, ""delta_v_mps"": 400,
                    ""mining"": { ""matched_rock"": ""A"", ""active_drones"": 1 }
                }"));
                hud.Overlays.UpdateOrbitalTargetReadout("A", null, "A", null, null, 800.0, 0.1);
                StringAssert.Contains("Free Hold Upside: ~9840cr", hud.Overlays.OrbitalCollarSnapshot);
                Assert.IsFalse(hud.Overlays.IsSpaceTopOreRockInteractable);
                Assert.AreEqual("TOP ORE: A (ACTIVE)", hud.Overlays.SpaceTopOreRockButtonLabelSnapshot);

                // 4. Full hold (100/100t) displays [HOLD FULL — RETURN TO PORT] and disables Collar extract & drone CTAs
                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": """",
                    ""ship"": {
                        ""hull_id"": ""#955"", ""hull_name"": ""Belt Prospector"", ""docked"": false,
                        ""stowage"": {
                            ""cargo_kg"": 100000, ""cargo_limit_kg"": 100000,
                            ""tank_kg"": 40000, ""tank_limit_kg"": 80000,
                            ""stores_days"": 25, ""stores_limit_days"": 120,
                            ""items"": [
                                { ""good"": ""strategic_ore"", ""label"": ""Strategic Ore"", ""qty"": 100 }
                            ]
                        }
                    }
                }"));
                hud.Overlays.UpdateOrbitalTargetReadout("A", null, "A", null, null, 800.0, 0.1);
                StringAssert.Contains("[HOLD FULL — RETURN TO PORT]", hud.Overlays.OrbitalCollarSnapshot);
                Assert.IsFalse(hud.Overlays.IsOrbitalCollarPrimaryInteractable);
                Assert.AreEqual("HOLD FULL — RETURN", hud.Overlays.OrbitalCollarPrimaryLabel);
                Assert.IsFalse(hud.Overlays.TriggerOrbitalCollarPrimaryAction());
                Assert.IsFalse(hud.Overlays.IsOrbitalCollarDronesInteractable);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveMN_GroundChartSiteYieldRankingFuelEfficiencyAndBestSitePlan()
        {
            var rootGo = new GameObject("WaveMNGroundChartYieldTestRoot");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();

                var emitted = new List<string>();
                hud.GroundChart.OnCommandRequested += cmd => emitted.Add(cmd);

                var trade = new TacSimTradeAndShipState();
                hud.BindTradeState(trade);
                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": ""ceres"",
                    ""market_bulletins"": {
                        ""published_ic_day"": 36, ""published_ic_secs"": 3110400, ""age_ic_hours"": 1, ""cadence"": ""daily"",
                        ""by_good"": {
                            ""strategic_ore"": [
                                { ""venue"": ""stickney"", ""port_id"": ""stickney"", ""port_name"": ""Stickney Yards"", ""best_bid_minor"": 80000, ""best_bid_text"": ""800.00cr"", ""best_bid_qty"": 200, ""is_current_port"": false }
                            ],
                            ""carbon_ore"": [
                                { ""venue"": ""ceres"", ""port_id"": ""ceres"", ""port_name"": ""Ceres Freeport"", ""best_bid_minor"": 6500, ""best_bid_text"": ""65.00cr"", ""best_bid_qty"": 300, ""is_current_port"": true }
                            ]
                        }
                    },
                    ""ship"": {
                        ""hull_id"": ""#960"", ""hull_name"": ""Ceres Prospector"", ""docked"": true,
                        ""stowage"": {
                            ""cargo_kg"": 20000, ""cargo_limit_kg"": 100000,
                            ""tank_kg"": 40000, ""tank_limit_kg"": 80000,
                            ""stores_days"": 30, ""stores_limit_days"": 120,
                            ""items"": []
                        }
                    }
                }"));

                hud.GroundChart.ApplyGroundFrame(JsonNode.Parse(@"{
                    ""title"": ""Ceres Ground Survey"",
                    ""width"": 10, ""height"": 5,
                    ""ground"": {
                        ""body"": ""ceres"", ""name"": ""Ceres"", ""family"": ""carbon"", ""family_word"": ""carbon"",
                        ""families"": [""volatiles"", ""metals"", ""strategic"", ""carbon""],
                        ""ports"": [],
                        ""sites"": [
                            { ""letter"": ""A"", ""site"": ""Freeport Commons"", ""venue"": ""commons"", ""lat_mdeg"": 10000, ""lon_mdeg"": 20000, ""tenure"": ""open"", ""passage"": ""12h, burn 4t"", ""here"": false, ""best"": ""*"", ""best_line"": ""carbon ore — rich"" },
                            { ""letter"": ""B"", ""site"": ""Occator Ridge"", ""venue"": ""occator"", ""lat_mdeg"": 25000, ""lon_mdeg"": 40000, ""tenure"": ""open"", ""passage"": ""1d, burn 10t"", ""here"": false, ""best"": ""+"", ""best_line"": ""strategic ore — fair"" }
                        ],
                        ""lines"": []
                    }
                }"));

                // 1. Best Ground Site picks Occator Ridge (800cr/t * 80t free = ~64000cr hold / 20t RT = 3200cr/fuel t)
                StringAssert.Contains("BEST SITE: [B] Occator Ridge (Strategic Ore · 800cr/t · ~64000cr hold · 3200cr/fuel t)", hud.GroundChart.BestGroundSiteSummarySnapshot);
                Assert.IsTrue(hud.GroundChart.IsBestSitePlanButtonVisible);
                Assert.IsTrue(hud.GroundChart.IsBestSitePlanButtonInteractable);
                Assert.AreEqual("PLAN BEST: OCCATOR RIDGE", hud.GroundChart.BestSitePlanButtonLabelSnapshot);

                // 2. Default order starts with A (commons); enabling BY YIELD promotes B (occator) to first row with [BEST] & cr/fuel t
                Assert.AreEqual("commons", hud.GroundChart.FirstListedSiteVenueSnapshot);
                hud.GroundChart.SetSortByBestYield(true);
                Assert.IsTrue(hud.GroundChart.SortByBestYield);
                Assert.AreEqual("occator", hud.GroundChart.FirstListedSiteVenueSnapshot);
                StringAssert.Contains("[BEST]", hud.GroundChart.FirstListedSiteLabelSnapshot);
                StringAssert.Contains("800cr/t", hud.GroundChart.FirstListedSiteLabelSnapshot);
                StringAssert.Contains("3200cr/fuel t", hud.GroundChart.FirstListedSiteLabelSnapshot);

                // 3. Triggering PLAN BEST selects Occator Ridge, surfaces RT fuel efficiency in Dossier, and emits +ship/plan occator
                Assert.IsTrue(hud.GroundChart.TriggerPlanBestSiteForTests());
                CollectionAssert.Contains(emitted, "+ship/plan occator");
                Assert.AreEqual("occator", hud.GroundChart.SelectedSiteVenue);
                StringAssert.Contains("~3200cr/fuel t (RT 20t)", hud.GroundChart.DossierTextSnapshot);

                // 4. Wrecked hull disables PLAN BEST button
                var spaceGo = new GameObject("WaveMNSpaceStage");
                spaceGo.transform.SetParent(rootGo.transform, false);
                var space = spaceGo.AddComponent<TacSim.Space.SpaceFlightController>();
                space.BuildSpaceStage(null);
                hud.BindSpaceStage(space);
                space.ApplyCockpitFeed(JsonNode.Parse(@"{ ""seated"": true, ""hull_pct"": 0 }"));
                hud.GroundChart.SelectSite("occator", "B");
                Assert.IsFalse(hud.GroundChart.IsBestSitePlanButtonInteractable);
                Assert.AreEqual("Hull Wrecked", hud.GroundChart.BestSitePlanButtonLabelSnapshot);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveMO_ExchangeBulkHoldLiquidationRealizedPnlAndHoldBackAlert()
        {
            var rootGo = new GameObject("WaveMOBulkLiquidationTestRoot");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();

                var soldCmds = new List<string>();
                hud.OnMarketSellRequested += (bid, qty, all) =>
                    soldCmds.Add(TacSimTradeAndShipState.FormatOneClickSellCommand(bid.ListingId, qty, all));

                var trade = new TacSimTradeAndShipState();
                hud.BindTradeState(trade);
                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": ""ceres"",
                    ""credits_minor"": 100000,
                    ""listings"": [
                        { ""id"": 801, ""side"": ""bid"", ""good"": ""strategic_ore"", ""good_label"": ""Strategic Ore"", ""available_qty"": 50, ""unit_price_minor"": 60000, ""price_text"": ""600.00cr"", ""vendor_name"": ""Freeport Ore Desk"", ""funded"": true },
                        { ""id"": 802, ""side"": ""bid"", ""good"": ""metals"", ""good_label"": ""Metal Concentrate"", ""available_qty"": 50, ""unit_price_minor"": 30000, ""price_text"": ""300.00cr"", ""vendor_name"": ""Ceres Foundry"", ""funded"": true }
                    ],
                    ""market_bulletins"": {
                        ""published_ic_day"": 38, ""published_ic_secs"": 3283200, ""age_ic_hours"": 1, ""cadence"": ""daily"",
                        ""by_good"": {
                            ""strategic_ore"": [
                                { ""venue"": ""ceres"", ""port_id"": ""ceres"", ""port_name"": ""Ceres Freeport"", ""best_bid_minor"": 60000, ""best_bid_text"": ""600.00cr"", ""best_bid_qty"": 50, ""is_current_port"": true },
                                { ""venue"": ""stickney"", ""port_id"": ""stickney"", ""port_name"": ""Stickney Yards"", ""best_bid_minor"": 85000, ""best_bid_text"": ""850.00cr"", ""best_bid_qty"": 200, ""is_current_port"": false }
                            ],
                            ""metals"": [
                                { ""venue"": ""ceres"", ""port_id"": ""ceres"", ""port_name"": ""Ceres Freeport"", ""best_bid_minor"": 30000, ""best_bid_text"": ""300.00cr"", ""best_bid_qty"": 50, ""is_current_port"": true }
                            ]
                        }
                    },
                    ""ship"": {
                        ""hull_id"": ""#970"", ""hull_name"": ""Freeport Merchant"", ""docked"": true, ""port"": ""ceres_port"",
                        ""stowage"": {
                            ""cargo_kg"": 30000, ""cargo_limit_kg"": 100000,
                            ""tank_kg"": 50000, ""tank_limit_kg"": 80000,
                            ""stores_days"": 30, ""stores_limit_days"": 120,
                            ""items"": [
                                { ""good"": ""strategic_ore"", ""label"": ""Strategic Ore"", ""qty"": 10, ""movable_qty"": 10, ""cost_source"": ""mined"" },
                                { ""good"": ""metals"", ""label"": ""Metal Concentrate"", ""qty"": 20, ""movable_qty"": 20, ""cost_source"": ""purchased"", ""avg_cost_minor"": 20000, ""total_cost_minor"": 400000 }
                            ]
                        }
                    }
                }"));
                hud.OpenTradeAndSailingModal("CERES EXCHANGE", openSailingTab: false);

                // 1. Gross = 10*600 + 20*300 = 12000cr; Basis = 0 (mined) + 4000cr = 4000cr -> Net +8000cr; Hold-Back flags Strategic Ore (+2500cr @ Stickney Yards)
                Assert.IsTrue(hud.IsExchangeSellCargoVisible);
                StringAssert.Contains("All 2 lots: +12000cr", hud.ExchangeHoldLiquidationSummarySnapshot);
                StringAssert.Contains("Net +8000cr", hud.ExchangeHoldLiquidationSummarySnapshot);
                StringAssert.Contains("HOLD BACK: Strategic Ore +2500cr @ Stickney Yards", hud.ExchangeHoldLiquidationSummarySnapshot);

                // 2. Sell All uses 2-click armed guard: 1st click arms (no sells emitted), 2nd click dispatches both +market/sell commands
                Assert.IsTrue(hud.IsExchangeSellAllVisible);
                Assert.IsTrue(hud.IsExchangeSellAllInteractable);
                Assert.AreEqual("SELL ALL 2 LOTS (+12000cr)", hud.ExchangeSellAllButtonLabelSnapshot);
                Assert.IsTrue(hud.TriggerExchangeSellAllForTests());
                Assert.IsTrue(hud.IsExchangeSellAllArmed);
                Assert.AreEqual("CONFIRM SELL ALL (2)", hud.ExchangeSellAllButtonLabelSnapshot);
                Assert.AreEqual(0, soldCmds.Count);

                Assert.IsTrue(hud.TriggerExchangeSellAllForTests());
                Assert.IsFalse(hud.IsExchangeSellAllArmed);
                // Review B-154 / B-150: Lot 0 dispatches immediately; lot 1 waits for server "Queued." -> "Done."
                Assert.AreEqual(1, soldCmds.Count);
                CollectionAssert.Contains(soldCmds, "+market/sell 801=all");
                Assert.AreEqual(BatchObserveOutcome.Queued, hud.BatchQueue.ObserveServerLine("Queued."));
                Assert.AreEqual(1, soldCmds.Count);
                Assert.AreEqual(BatchObserveOutcome.Advanced, hud.BatchQueue.ObserveServerLine("Done."));
                Assert.AreEqual(2, soldCmds.Count);
                CollectionAssert.Contains(soldCmds, "+market/sell 802=all");

                // 3. Wrecked hull disables Sell All button
                var spaceGo = new GameObject("WaveMOSpaceStage");
                spaceGo.transform.SetParent(rootGo.transform, false);
                var space = spaceGo.AddComponent<TacSim.Space.SpaceFlightController>();
                space.BuildSpaceStage(null);
                hud.BindSpaceStage(space);
                space.ApplyCockpitFeed(JsonNode.Parse(@"{ ""seated"": true, ""hull_pct"": 0 }"));
                hud.OpenTradeAndSailingModal("CERES EXCHANGE", openSailingTab: false);
                Assert.IsFalse(hud.IsExchangeSellAllInteractable);
                Assert.AreEqual("HULL WRECKED", hud.ExchangeSellAllButtonLabelSnapshot);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveMP_MultiPortBulletinTwoLegRoundTripTradeLoopFinderAndQueuer()
        {
            var rootGo = new GameObject("WaveMPRoundTripLoopTestRoot");
            // Trade loops ship switched off (53a B-002); this keeps the finder working for unit CL.7.
            TacSimFeatureSwitches.SetTradeLoopsForTests(true);
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();

                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);

                var trade = new TacSimTradeAndShipState();
                hud.BindTradeState(trade);
                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": ""ceres"",
                    ""credits_minor"": 500000,
                    ""market_bulletins"": {
                        ""published_ic_day"": 39, ""published_ic_secs"": 3369600, ""age_ic_hours"": 1, ""cadence"": ""daily"",
                        ""by_good"": {
                            ""metals"": [
                                { ""venue"": ""ceres"", ""port_id"": ""ceres"", ""port_name"": ""Ceres Freeport"", ""best_ask_minor"": 20000, ""best_ask_text"": ""200.00cr"", ""best_ask_qty"": 25, ""is_current_port"": true },
                                { ""venue"": ""stickney"", ""port_id"": ""stickney"", ""port_name"": ""Stickney Yards"", ""best_bid_minor"": 30000, ""best_bid_text"": ""300.00cr"", ""best_bid_qty"": 25, ""is_current_port"": false }
                            ],
                            ""industrial_parts"": [
                                { ""venue"": ""stickney"", ""port_id"": ""stickney"", ""port_name"": ""Stickney Yards"", ""best_ask_minor"": 40000, ""best_ask_text"": ""400.00cr"", ""best_ask_qty"": 20, ""is_current_port"": false },
                                { ""venue"": ""ceres"", ""port_id"": ""ceres"", ""port_name"": ""Ceres Freeport"", ""best_bid_minor"": 55000, ""best_bid_text"": ""550.00cr"", ""best_bid_qty"": 20, ""is_current_port"": true }
                            ]
                        }
                    },
                    ""ship"": {
                        ""hull_id"": ""#980"", ""hull_name"": ""Round-Trip Dray"", ""docked"": true,
                        ""stowage"": {
                            ""cargo_kg"": 0, ""cargo_limit_kg"": 100000,
                            ""tank_kg"": 60000, ""tank_limit_kg"": 80000,
                            ""stores_days"": 40, ""stores_limit_days"": 120,
                            ""items"": []
                        }
                    }
                }"));
                hud.OpenTradeAndSailingModal("CERES EXCHANGE", openSailingTab: false);
                hud.SelectExchangeListingFilter(TacSimHudController.ExchangeListingFilter.Spreads);

                // 1. Round-trip pairs Outbound 25t Metal Concentrate (+2500cr) + Return 20t Industrial Parts (+3000cr) = Total +5500cr
                Assert.IsTrue(hud.IsBulletinRoundTripVisible);
                Assert.IsTrue(hud.IsBulletinRoundTripInteractable);
                StringAssert.Contains("ROUND-TRIP LOOP: Ceres Freeport -> Stickney Yards -> Ceres Freeport", hud.BulletinRoundTripSummarySnapshot);
                StringAssert.Contains("Out 25t Metal Concentrate (+2500cr)", hud.BulletinRoundTripSummarySnapshot);
                StringAssert.Contains("Back 20t Yard Fittings, Crated (+3000cr)", hud.BulletinRoundTripSummarySnapshot);
                StringAssert.Contains("Total +5500cr", hud.BulletinRoundTripSummarySnapshot);
                Assert.AreEqual("QUEUE ROUND-TRIP (+5500cr)", hud.BulletinRoundTripButtonLabelSnapshot);

                TacSimSecondPressTests.ReadEmptyPlan(trade);
                // 2. Two-click confirm on Queue Round-Trip: first click arms without submitting, second click emits legs
                Assert.IsTrue(hud.TriggerQueueBulletinRoundTripForTests());
                Assert.AreEqual(0, emitted.Count);
                Assert.AreEqual("CONFIRM ROUND-TRIP (+5500cr)", hud.BulletinRoundTripButtonLabelSnapshot);
                Assert.IsTrue(hud.TriggerQueueBulletinRoundTripForTests());
                TacSimSecondPressTests.FileOrders(hud.BatchQueue);
                Assert.IsTrue(emitted.Exists(c => c.StartsWith("+ship/order buy metals 25", System.StringComparison.Ordinal)));
                CollectionAssert.Contains(emitted, "+ship/order depart stickney");
                Assert.IsTrue(emitted.Exists(c => c.StartsWith("+ship/order sell metals all", System.StringComparison.Ordinal)));
                Assert.IsTrue(emitted.Exists(c => c.StartsWith("+ship/order buy industrial_parts 20", System.StringComparison.Ordinal)));
                CollectionAssert.Contains(emitted, "+ship/order depart ceres");
                Assert.IsTrue(emitted.Exists(c => c.StartsWith("+ship/order sell industrial_parts all", System.StringComparison.Ordinal)));
                CollectionAssert.Contains(emitted, "+ship/orders");

                // 3. Wrecked hull disables Queue Round-Trip button
                var spaceGo = new GameObject("WaveMPSpaceStage");
                spaceGo.transform.SetParent(rootGo.transform, false);
                var space = spaceGo.AddComponent<TacSim.Space.SpaceFlightController>();
                space.BuildSpaceStage(null);
                hud.BindSpaceStage(space);
                space.ApplyCockpitFeed(JsonNode.Parse(@"{ ""seated"": true, ""hull_pct"": 0 }"));
                hud.OpenTradeAndSailingModal("CERES EXCHANGE", openSailingTab: false);
                hud.SelectExchangeListingFilter(TacSimHudController.ExchangeListingFilter.Spreads);
                Assert.IsFalse(hud.IsBulletinRoundTripInteractable);
                Assert.AreEqual("Hull Wrecked", hud.BulletinRoundTripButtonLabelSnapshot);
            }
            finally
            {
                TacSimFeatureSwitches.SetTradeLoopsForTests(false);
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveMQ_SpaceMiningOreFamilySelectorAndFull4DroneSortie()
        {
            var rootGo = new GameObject("WaveMQOreFamilyAnd4DronesTestRoot");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();

                var emitted = new List<string>();
                hud.Overlays.OnCommandRequested += cmd => emitted.Add(cmd);

                var trade = new TacSimTradeAndShipState();
                hud.BindTradeState(trade);
                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": """",
                    ""market_bulletins"": {
                        ""published_ic_day"": 40, ""published_ic_secs"": 3456000, ""age_ic_hours"": 1, ""cadence"": ""daily"",
                        ""by_good"": {
                            ""strategic_ore"": [
                                { ""venue"": ""stickney"", ""port_id"": ""stickney"", ""port_name"": ""Stickney Yards"", ""best_bid_minor"": 82000, ""best_bid_text"": ""820.00cr"", ""best_bid_qty"": 200, ""is_current_port"": false }
                            ],
                            ""metal_ore"": [
                                { ""venue"": ""ceres"", ""port_id"": ""ceres"", ""port_name"": ""Ceres Freeport"", ""best_bid_minor"": 6000, ""best_bid_text"": ""60.00cr"", ""best_bid_qty"": 300, ""is_current_port"": false }
                            ]
                        }
                    },
                    ""ship"": {
                        ""hull_id"": ""#990"", ""hull_name"": ""Belt Prospector"", ""docked"": false,
                        ""stowage"": {
                            ""cargo_kg"": 10000, ""cargo_limit_kg"": 100000,
                            ""tank_kg"": 40000, ""tank_limit_kg"": 80000,
                            ""stores_days"": 25, ""stores_limit_days"": 120,
                            ""items"": []
                        }
                    }
                }"));

                var spaceGo = new GameObject("WaveMQSpaceStage");
                spaceGo.transform.SetParent(rootGo.transform, false);
                var space = spaceGo.AddComponent<TacSim.Space.SpaceFlightController>();
                space.BuildSpaceStage(null);
                hud.Overlays.BindControllers(null, null, space);
                hud.Overlays.SetHelmSeatedVisible(true);

                space.ApplyHolotankFeed(JsonNode.Parse(@"{
                    ""range_km"": 50,
                    ""contacts"": [
                        { ""id"": ""ship.990"", ""you"": true, ""x_km"": 0, ""y_km"": 0, ""z_km"": 0 },
                        { ""id"": ""A"", ""kind"": ""rock"", ""label"": ""ROCK A (M-TYPE)"", ""spectral"": ""M-TYPE"", ""x_km"": 0.6, ""y_km"": 0, ""z_km"": 0 }
                    ]
                }"));
                space.ApplyCockpitFeed(JsonNode.Parse(@"{
                    ""seated"": true, ""hull_pct"": 98, ""delta_v_mps"": 400,
                    ""mining"": { ""matched_rock"": ""A"", ""active_drones"": 0 }
                }"));
                hud.Overlays.UpdateOrbitalTargetReadout("A", null, "A", null, null, 600.0, 0.1);

                // 1. Multi-family M-TYPE rock lists Metal Ore (60cr/t) & Strategic Ore (820cr/t) [BEST], plus TARGET STRATEGIC ORE and 4x DRONES buttons
                StringAssert.Contains("Metal Ore (60cr/t)", hud.Overlays.OrbitalMineFamilyOptionsSnapshot);
                StringAssert.Contains("Strategic Ore (820cr/t) [BEST]", hud.Overlays.OrbitalMineFamilyOptionsSnapshot);
                Assert.IsTrue(hud.Overlays.IsOrbitalCollarTargetBestVisible);
                Assert.AreEqual("TARGET STRATEGIC ORE", hud.Overlays.OrbitalCollarTargetBestLabelSnapshot);
                Assert.IsTrue(hud.Overlays.IsOrbitalCollarFullDronesVisible);
                Assert.IsTrue(hud.Overlays.IsOrbitalCollarFullDronesInteractable);

                // 2. Clicking Target Best switches Collar primary CTA to EXTRACT STRATEGIC ORE and resolves canonical +mine/laser A strategic_elements & +mine/drones A 4 strategic_elements
                Assert.IsTrue(hud.Overlays.TriggerOrbitalCollarTargetBestForTests());
                Assert.AreEqual("strategic_elements", hud.Overlays.SelectedOrbitalMineFamily);
                Assert.AreEqual("EXTRACT STRATEGIC ORE", hud.Overlays.OrbitalCollarPrimaryLabel);
                StringAssert.Contains("Target: Strategic Ore (820cr/t)", hud.Overlays.OrbitalCollarSnapshot);

                Assert.IsTrue(hud.Overlays.TriggerOrbitalCollarPrimaryAction());
                CollectionAssert.Contains(emitted, "space:mine_laser:strategic_elements");
                Assert.AreEqual(
                    "+mine/laser A strategic_elements",
                    TacSim.Core.TacSimGameCoordinator.ResolveOrbitalMiningCommand("space:mine_laser:strategic_elements", "A", true, "A", out _));

                Assert.IsTrue(hud.Overlays.TriggerOrbitalCollarFullDronesForTests());
                CollectionAssert.Contains(emitted, "space:mine_drones:4:strategic_elements");
                Assert.AreEqual(
                    "+mine/drones A 4 strategic_elements",
                    TacSim.Core.TacSimGameCoordinator.ResolveOrbitalMiningCommand("space:mine_drones:4:strategic_elements", "A", true, "A", out _));

                // 3. Full hold disables 4x DRONES
                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": """",
                    ""ship"": {
                        ""hull_id"": ""#990"", ""hull_name"": ""Belt Prospector"", ""docked"": false,
                        ""stowage"": {
                            ""cargo_kg"": 100000, ""cargo_limit_kg"": 100000,
                            ""tank_kg"": 40000, ""tank_limit_kg"": 80000,
                            ""stores_days"": 25, ""stores_limit_days"": 120,
                            ""items"": [{ ""good"": ""strategic_ore"", ""label"": ""Strategic Ore"", ""qty"": 100 }]
                        }
                    }
                }"));
                hud.Overlays.UpdateOrbitalTargetReadout("A", null, "A", null, null, 600.0, 0.1);
                Assert.IsFalse(hud.Overlays.IsOrbitalCollarFullDronesInteractable);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveMR_SolarMapOrbitalMiningClustersDossierOreEconomicsAndAutopilot()
        {
            var rootGo = new GameObject("WaveMRSolarClustersTestRoot");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();

                var emitted = new List<string>();
                hud.SolarMap.OnCommandRequested += cmd => emitted.Add(cmd);

                var trade = new TacSimTradeAndShipState();
                hud.BindTradeState(trade);
                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": ""ceres"",
                    ""market_bulletins"": {
                        ""published_ic_day"": 41, ""published_ic_secs"": 3542400, ""age_ic_hours"": 1, ""cadence"": ""daily"",
                        ""by_good"": {
                            ""strategic_ore"": [
                                { ""venue"": ""stickney"", ""port_id"": ""stickney"", ""port_name"": ""Stickney Yards"", ""best_bid_minor"": 82000, ""best_bid_text"": ""820.00cr"", ""best_bid_qty"": 200, ""is_current_port"": false }
                            ],
                            ""carbon_ore"": [
                                { ""venue"": ""ceres"", ""port_id"": ""ceres"", ""port_name"": ""Ceres Freeport"", ""best_bid_minor"": 6500, ""best_bid_text"": ""65.00cr"", ""best_bid_qty"": 300, ""is_current_port"": true }
                            ]
                        }
                    },
                    ""ship"": {
                        ""hull_id"": ""#995"", ""hull_name"": ""Belt Prospector"", ""docked"": true, ""port"": ""ceres"",
                        ""stowage"": {
                            ""cargo_kg"": 20000, ""cargo_limit_kg"": 100000,
                            ""tank_kg"": 50000, ""tank_limit_kg"": 80000,
                            ""stores_days"": 30, ""stores_limit_days"": 120,
                            ""items"": []
                        }
                    }
                }"));

                hud.SolarMap.ApplyChartFrame(TacSim.Space.TacSimSolarChartFrame.FromJson(JsonNode.Parse(@"{
                    ""chart"": {
                        ""vantage"": { ""body"": ""ceres"", ""port"": ""Ceres Freeport"" },
                        ""bodies"": [
                            { ""id"": ""ceres"", ""label"": ""Ceres"", ""r_au"": 2.77, ""here"": true },
                            { ""id"": ""pallas"", ""label"": ""Pallas"", ""r_au"": 2.77 },
                            { ""id"": ""titan"", ""label"": ""Titan"", ""r_au"": 9.5 }
                        ],
                        ""routes"": []
                    }
                }")));

                // 1. Ranks Kirkwood 3:1 Gap first (Open Claims M-TYPE Strategic Ore 820cr/t, 80t free = ~65600cr hold)
                StringAssert.StartsWith("[BELT] Kirkwood 3:1 Gap (Frontier · S / M / C · Strategic Ore 820cr/t · ~65600cr hold)", hud.SolarMap.OrbitalClustersSummarySnapshot);
                StringAssert.Contains("[BELT] Ceres Halo (Core · C / S / C", hud.SolarMap.OrbitalClustersSummarySnapshot);

                // 2. Selecting Kirkwood populates cluster dossier; while docked at berth, Autopilot disables with BELT: UNDOCK FIRST
                hud.SolarMap.SelectOrbitalCluster("kirkwood_gap_3_1");
                StringAssert.Contains("[ORBITAL CLUSTER] KIRKWOOD 3:1 GAP", hud.SolarMap.DossierSnapshot);
                StringAssert.Contains("Strategic Ore", hud.SolarMap.DossierSnapshot);
                StringAssert.Contains("820cr/t", hud.SolarMap.DossierSnapshot);
                StringAssert.Contains("Full Hold (80t): ~<b>65600cr</b>", hud.SolarMap.DossierSnapshot);
                Assert.IsTrue(hud.SolarMap.IsClusterAutopilotVisible);
                Assert.IsFalse(hud.SolarMap.IsClusterAutopilotInteractable);
                Assert.AreEqual("BELT: UNDOCK FIRST", hud.SolarMap.ClusterAutopilotButtonLabelSnapshot);

                // 3. Undocked in space enables Autopilot and emits +helm/autopilot kirkwood_gap_3_1
                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": """",
                    ""ship"": {
                        ""hull_id"": ""#995"", ""hull_name"": ""Belt Prospector"", ""docked"": false,
                        ""stowage"": {
                            ""cargo_kg"": 20000, ""cargo_limit_kg"": 100000,
                            ""tank_kg"": 50000, ""tank_limit_kg"": 80000,
                            ""stores_days"": 30, ""stores_limit_days"": 120,
                            ""items"": []
                        }
                    }
                }"));
                hud.SolarMap.SelectOrbitalCluster("kirkwood_gap_3_1");
                Assert.IsTrue(hud.SolarMap.IsClusterAutopilotInteractable);
                Assert.AreEqual("AUTOPILOT: KIRKWOOD 3:1 GAP", hud.SolarMap.ClusterAutopilotButtonLabelSnapshot);
                Assert.IsTrue(hud.SolarMap.TriggerClusterAutopilotForTests());
                CollectionAssert.Contains(emitted, "+helm/autopilot kirkwood_gap_3_1");

                // 4. Wrecked hull disables Cluster Autopilot
                var spaceGo = new GameObject("WaveMRSpaceStage");
                spaceGo.transform.SetParent(rootGo.transform, false);
                var space = spaceGo.AddComponent<TacSim.Space.SpaceFlightController>();
                space.BuildSpaceStage(null);
                hud.BindSpaceStage(space);
                space.ApplyCockpitFeed(JsonNode.Parse(@"{ ""seated"": true, ""hull_pct"": 0 }"));
                hud.SolarMap.SelectOrbitalCluster("kirkwood_gap_3_1");
                Assert.IsFalse(hud.SolarMap.IsClusterAutopilotInteractable);
                Assert.AreEqual("BELT: HULL WRECKED", hud.SolarMap.ClusterAutopilotButtonLabelSnapshot);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveMS_GroundMiningFleetExtractionEstimatorDrillGuardAndClaimsWorkSummary()
        {
            var rootGo = new GameObject("WaveMSFleetEstimatorAndClaimsTestRoot");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();

                var trade = new TacSimTradeAndShipState();
                hud.BindTradeState(trade);
                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": ""ceres"",
                    ""market_bulletins"": {
                        ""published_ic_day"": 42, ""published_ic_secs"": 3628800, ""age_ic_hours"": 1, ""cadence"": ""daily"",
                        ""by_good"": {
                            ""strategic_ore"": [
                                { ""venue"": ""stickney"", ""port_id"": ""stickney"", ""port_name"": ""Stickney Yards"", ""best_bid_minor"": 80000, ""best_bid_text"": ""800.00cr"", ""best_bid_qty"": 200, ""is_current_port"": false }
                            ],
                            ""carbon_ore"": [
                                { ""venue"": ""ceres"", ""port_id"": ""ceres"", ""port_name"": ""Ceres Freeport"", ""best_bid_minor"": 10000, ""best_bid_text"": ""100.00cr"", ""best_bid_qty"": 10, ""is_current_port"": true }
                            ]
                        }
                    },
                    ""ship"": {
                        ""hull_id"": ""#998"", ""hull_name"": ""Ceres Prospector"", ""docked"": true,
                        ""stowage"": {
                            ""cargo_kg"": 20000, ""cargo_limit_kg"": 100000,
                            ""tank_kg"": 50000, ""tank_limit_kg"": 80000,
                            ""stores_days"": 30, ""stores_limit_days"": 120,
                            ""items"": []
                        }
                    }
                }"));

                var surfaceGo = new GameObject("WaveMSSurfaceStage");
                surfaceGo.transform.SetParent(rootGo.transform, false);
                var surface = surfaceGo.AddComponent<TacSim.Surface.SurfaceMiningController>();
                hud.Overlays.BindControllers(surface, null, null);
                surface.EnterSurfaceMode();

                // 1. Multi-rig fleet: Rig 1 healthy (80%, 2/6t) addressed, Rig 2 full (18%, 6/6t) -> Fleet Hoppers 8/12t (~6400cr) · ~12 loads to fill 80t hold; Drill enabled
                surface.ApplySiteMapFrame(JsonNode.Parse(@"{
                    ""width"": 10, ""height"": 10, ""rows"": ["".........."", ""..........""],
                    ""site"": {
                        ""site"": ""Occator Ridge"", ""family"": ""strategic"", ""addressed"": 1,
                        ""grid"": { ""x0"": 0, ""y0"": 0, ""span"": 10, ""cell_cm"": 1000 },
                        ""hold"": { ""room_t"": 80 },
                        ""rigs"": [
                            { ""slot"": 1, ""mark"": ""#1"", ""cell"": [2, 2], ""charge_pct"": 80, ""hopper"": ""2 of 6 t"", ""line"": ""Rig 1"" },
                            { ""slot"": 2, ""mark"": ""#2"", ""cell"": [4, 4], ""charge_pct"": 18, ""hopper"": ""6 of 6 t"", ""line"": ""Rig 2"" }
                        ],
                        ""readings"": []
                    }
                }"));
                hud.Overlays.RefreshSurfaceHud();

                StringAssert.Contains("FLEET HOPPERS: 8/12t (~6400cr) · ~12 loads to fill 80t hold", hud.Overlays.SurfaceFleetExtractionSnapshot);
                StringAssert.Contains("Hopper (2t): ~1600cr", hud.Overlays.SurfaceOreMarketSnapshot);

                // B-041: a bid for 1 t pays for no more, in the hopper of one rig and in those of the fleet.
                var full = trade.BulletinByGood["strategic_ore"][0].BidQuantity;
                trade.BulletinByGood["strategic_ore"][0].BidQuantity = 1;
                hud.Overlays.RefreshSurfaceHud();
                StringAssert.Contains("FLEET HOPPERS: 8/12t (~800cr)", hud.Overlays.SurfaceFleetExtractionSnapshot);
                StringAssert.Contains("Hopper (2t): ~800cr", hud.Overlays.SurfaceOreMarketSnapshot);
                surface.ApplySiteMapFrame(JsonNode.Parse(@"{
                    ""width"": 10, ""height"": 10, ""rows"": ["".........."", ""..........""],
                    ""site"": {
                        ""site"": ""Occator Ridge"", ""family"": ""strategic"", ""addressed"": 1,
                        ""grid"": { ""x0"": 0, ""y0"": 0, ""span"": 10, ""cell_cm"": 1000 },
                        ""hold"": { ""room_t"": 80 },
                        ""rigs"": [ { ""slot"": 1, ""mark"": ""#1"", ""cell"": [2, 2], ""charge_pct"": 80, ""hopper"": ""0 of 6 t"", ""line"": ""Rig 1"" } ],
                        ""readings"": []
                    }
                }"));
                hud.Overlays.RefreshSurfaceHud();
                StringAssert.Contains("Full 6t Hopper: ~800cr", hud.Overlays.SurfaceOreMarketSnapshot);
                trade.BulletinByGood["strategic_ore"][0].BidQuantity = full;
                Assert.IsTrue(hud.Overlays.IsSurfaceDrillInteractable);

                // 2. Switching to Rig 2 (hopper full + low battery) disables CORE / DRILL button
                surface.ApplySiteMapFrame(JsonNode.Parse(@"{
                    ""width"": 10, ""height"": 10, ""rows"": ["".........."", ""..........""],
                    ""site"": {
                        ""site"": ""Occator Ridge"", ""family"": ""strategic"", ""addressed"": 2,
                        ""grid"": { ""x0"": 0, ""y0"": 0, ""span"": 10, ""cell_cm"": 1000 },
                        ""hold"": { ""room_t"": 80 },
                        ""rigs"": [
                            { ""slot"": 1, ""mark"": ""#1"", ""cell"": [2, 2], ""charge_pct"": 80, ""hopper"": ""2 of 6 t"", ""line"": ""Rig 1"" },
                            { ""slot"": 2, ""mark"": ""#2"", ""cell"": [4, 4], ""charge_pct"": 18, ""hopper"": ""6 of 6 t"", ""line"": ""Rig 2"" }
                        ],
                        ""readings"": []
                    }
                }"));
                hud.Overlays.RefreshSurfaceHud();
                Assert.IsFalse(hud.Overlays.IsSurfaceDrillInteractable);

                // 3. Claims portfolio work-floor summary computes 2 held, 1 renew ready, 25t remaining floor (~1000cr: the bid takes 10t @ 100cr/t carbon)
                trade.IngestServerLine("Your claims (2 of 2):", 0f, out _);
                trade.IngestServerLine("  Kerwan Floor block A: term to Day 190; worked 15 of 40 t.", 0f, out _);
                trade.IngestServerLine("  Ahuna Flank block C: term to Day 196; worked 40 of 40 t.", 0f, out _);
                hud.GroundChart.ApplyGroundFrame(JsonNode.Parse(@"{
                    ""title"": ""Ceres Surface Survey"", ""width"": 8, ""height"": 4, ""rows"": [],
                    ""ground"": {
                        ""body"": ""ceres"", ""name"": ""Ceres"", ""family"": ""carbon"", ""family_word"": ""carbon"",
                        ""families"": [""carbon""], ""ports"": [],
                        ""sites"": [
                            { ""letter"": ""A"", ""site"": ""Ahuna Flank"", ""venue"": ""ahuna"", ""tenure"": ""claimed"", ""best"": ""*"", ""best_line"": ""Rich carbon pocket"", ""passage"": ""passage 2 h 0 min, burn 4 t"" }
                        ],
                        ""lines"": []
                    }
                }"));

                StringAssert.Contains("CLAIMS SUMMARY: 2 held · 1 renew ready · 25t floor left (~1000cr)", hud.GroundChart.ClaimsWorkSummarySnapshot);
                StringAssert.Contains("CLAIMS SUMMARY: 2 held · 1 renew ready · 25t floor left (~1000cr)", hud.GroundChart.DossierTextSnapshot);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveMT_SpaceMiningPingAssayReservesTenureGuardsAndBloomHeat()
        {
            var rootGo = new GameObject("WaveMTRoot");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();

                var trade = new TacSimTradeAndShipState();
                hud.BindTradeState(trade);
                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": ""ceres"", ""credits_minor"": 250000, ""credits_text"": ""2500.00cr"",
                    ""market_bulletins"": {
                        ""published_ic_day"": 44, ""published_ic_secs"": 3801600, ""age_ic_hours"": 1, ""cadence"": ""daily"",
                        ""by_good"": {
                            ""metal_ore"": [{ ""venue"": ""ceres"", ""port_id"": ""ceres"", ""port_name"": ""Ceres Freeport"", ""best_bid_minor"": 6000, ""best_bid_text"": ""60.00cr"", ""best_bid_qty"": 400 }],
                            ""strategic_ore"": [{ ""venue"": ""stickney"", ""port_id"": ""stickney"", ""port_name"": ""Stickney Yards"", ""best_bid_minor"": 82000, ""best_bid_text"": ""820.00cr"", ""best_bid_qty"": 200 }],
                            ""ice_ore"": [{ ""venue"": ""ceres"", ""port_id"": ""ceres"", ""port_name"": ""Ceres Freeport"", ""best_bid_minor"": 4000, ""best_bid_text"": ""40.00cr"", ""best_bid_qty"": 500 }]
                        }
                    },
                    ""ship"": { ""hull_id"": ""#991"", ""hull_name"": ""Belt Prospector"", ""docked"": false, ""stowage"": { ""cargo_kg"": 10000, ""cargo_limit_kg"": 100000 } }
                }"));

                var spaceGo = new GameObject("WaveMTSpace");
                spaceGo.transform.SetParent(rootGo.transform, false);
                var space = spaceGo.AddComponent<TacSim.Space.SpaceFlightController>();
                space.BuildSpaceStage(null);
                hud.Overlays.BindControllers(null, null, space);
                hud.Overlays.SetHelmSeatedVisible(true);
                space.ApplyHolotankFeed(JsonNode.Parse(@"{
                    ""range_km"": 50,
                    ""contacts"": [
                        { ""id"": ""ship.991"", ""you"": true, ""x_km"": 0, ""y_km"": 0, ""z_km"": 0 },
                        { ""id"": ""A"", ""kind"": ""rock"", ""label"": ""ROCK A (S-TYPE)"", ""spectral"": ""S-TYPE"", ""x_km"": 0.6, ""y_km"": 0, ""z_km"": 0 },
                        { ""id"": ""B"", ""kind"": ""rock"", ""label"": ""ROCK B (M-TYPE)"", ""spectral"": ""M-TYPE"", ""x_km"": 0.9, ""y_km"": 0, ""z_km"": 0 },
                        { ""id"": ""C"", ""kind"": ""rock"", ""label"": ""ROCK C (C-TYPE)"", ""spectral"": ""C-TYPE"", ""x_km"": 1.2, ""y_km"": 0, ""z_km"": 0 }
                    ]
                }"));
                space.ApplyCockpitFeed(JsonNode.Parse(@"{
                    ""seated"": true, ""hull_pct"": 98, ""delta_v_mps"": 400,
                    ""mining"": { ""matched_rock"": ""B"", ""active_drones"": 1 }
                }"));

                // Ingest real +mine/ping and +mine/status server output lines
                Assert.IsTrue(trade.IngestServerLine("Prospecting ping in Kirkwood Gap 3:1 (Frontier zone):", 1f, out _));
                Assert.IsTrue(trade.IngestServerLine("  Block A (`rock_1` S-TYPE): range 600 m, rel speed 0.40 m/s, reserves [metal_ore=150 t (420 L/t)], tenure: open.", 1f, out _));
                Assert.IsTrue(trade.IngestServerLine("  Block B (`rock_2` M-TYPE): range 900 m, rel speed 0.25 m/s, reserves [metal_ore=180 t (420 L/t), strategic_ore=65 t (380 L/t)], tenure: held by pallas_syndicate.", 1f, out _));
                Assert.IsTrue(trade.IngestServerLine("  Block C (`rock_3` C-TYPE): range 1200 m, rel speed 0.10 m/s, reserves [ice_ore=120 t (1200 L/t)], tenure: commons (Freeport Registry).", 1f, out _));
                Assert.IsTrue(trade.IngestServerLine("Mining status aboard Belt Prospector in Kirkwood Gap 3:1 (`kirkwood_gap_3_1`): pos=(0, 0, 0) m, vel=(0, 0, 0) mm/s, matched=Block B, laser=idle, active drones=1/4, frontier bloom heat=45, `stow.ore` hold=10/100 t (100000 kg capacity).", 1f, out _));

                // Ping rock lines must not pollute ground MiningClaimLines
                Assert.AreEqual(0, trade.MiningClaimLines.Count);

                // 1. Matched on Block B (M-TYPE, held by pallas_syndicate): reserves 180*60 + 65*820 = 10800 + 53300 = 64100cr; Stake disabled, Contest enabled
                hud.Overlays.UpdateOrbitalTargetReadout("B", null, "B", null, null, 900.0, 0.25);
                StringAssert.Contains("Assay: 180t Metal + 65t Strategic (~64100cr) · HELD: pallas_syndicate", hud.Overlays.OrbitalCollarSnapshot);
                StringAssert.Contains("Bloom Heat: 45", hud.Overlays.OrbitalCollarSnapshot);
                StringAssert.Contains("Kirkwood Gap 3:1 (Frontier)", hud.Overlays.OrbitalAssaySummarySnapshot);
                StringAssert.Contains("Block A [S-TYPE]: 150t Metal (~9000cr) · OPEN", hud.Overlays.OrbitalAssaySummarySnapshot);
                Assert.IsFalse(hud.Overlays.IsSpaceStakeClaimInteractable);
                Assert.IsTrue(hud.Overlays.IsSpaceContestClaimInteractable);

                // 2. Matched on Block A (OPEN): Stake enabled, Contest disabled
                hud.Overlays.UpdateOrbitalTargetReadout("A", null, "A", null, null, 600.0, 0.40);
                StringAssert.Contains("Assay: 150t Metal (~9000cr) · OPEN", hud.Overlays.OrbitalCollarSnapshot);
                Assert.IsTrue(hud.Overlays.IsSpaceStakeClaimInteractable);
                Assert.IsFalse(hud.Overlays.IsSpaceContestClaimInteractable);

                // 3. Matched on Block C (COMMONS): Both Stake and Contest disabled
                hud.Overlays.UpdateOrbitalTargetReadout("C", null, "C", null, null, 1200.0, 0.10);
                StringAssert.Contains("Assay: 120t Ice (~4800cr) · COMMONS", hud.Overlays.OrbitalCollarSnapshot);
                Assert.IsFalse(hud.Overlays.IsSpaceStakeClaimInteractable);
                Assert.IsFalse(hud.Overlays.IsSpaceContestClaimInteractable);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveMU_GroundMiningAutoFillPlanClearPlanAndStopRunControls()
        {
            var rootGo = new GameObject("WaveMURoot");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();

                var emitted = new List<string>();
                hud.Overlays.OnCommandRequested += cmd => emitted.Add(cmd);

                var surfGo = new GameObject("WaveMUSurface");
                surfGo.transform.SetParent(rootGo.transform, false);
                var surface = surfGo.AddComponent<TacSim.Surface.SurfaceMiningController>();
                hud.Overlays.BindControllers(surface, null, null);
                surface.EnterSurfaceMode();

                // 1. Healthy rig with sounded pockets (rich B + fair A) -> AUTO-FILL (B,A) enabled -> resolves +tv/1 plan B,A family=strategic go
                surface.ApplySiteMapFrame(JsonNode.Parse(@"{
                    ""width"": 10, ""height"": 10, ""rows"": ["".........."", ""..........""],
                    ""site"": {
                        ""site"": ""Occator Ridge"", ""family"": ""strategic"", ""family_word"": ""strategic elements"", ""addressed"": 1,
                        ""grid"": { ""x0"": 0, ""y0"": 0, ""span"": 10, ""cell_cm"": 1000 },
                        ""hold"": { ""room_t"": 80 },
                        ""rigs"": [
                            { ""slot"": 1, ""mark"": ""#1"", ""cell"": [2, 2], ""charge_pct"": 85, ""hopper"": ""1 of 6 t"", ""line"": ""Rig 1"" }
                        ],
                        ""readings"": [
                            { ""target"": ""A"", ""cell"": [3, 3], ""m"": 50, ""dir"": ""NE"", ""line"": ""A 50m NE strategic_ore fair pocket"" },
                            { ""target"": ""B"", ""cell"": [4, 4], ""m"": 30, ""dir"": ""E"", ""line"": ""B 30m E strategic_ore rich pocket"" }
                        ]
                    }
                }"));
                hud.Overlays.RefreshSurfaceHud();

                Assert.IsTrue(hud.Overlays.IsSurfaceAutoPlanVisible);
                Assert.IsTrue(hud.Overlays.IsSurfaceAutoPlanInteractable);
                Assert.AreEqual("AUTO-FILL (B,A)", hud.Overlays.SurfaceAutoPlanLabelSnapshot);
                Assert.IsFalse(hud.Overlays.IsSurfaceStopRunVisible);
                Assert.IsTrue(hud.Overlays.TriggerSurfaceAutoPlanForTests());
                Assert.AreEqual("surface:plan:B,A:strategic", emitted[emitted.Count - 1]);
                Assert.AreEqual("+tv/1 plan B,A family=strategic go", TacSimGameCoordinator.ResolveSurfaceCommand(emitted[emitted.Count - 1], 1));

                // 2. Active run (2/5) + live fill plan (3/9) -> CLEAR PLAN (3/9) & STOP RUN (2/5) both enabled
                surface.ApplySiteMapFrame(JsonNode.Parse(@"{
                    ""width"": 10, ""height"": 10, ""rows"": ["".........."", ""..........""],
                    ""site"": {
                        ""site"": ""Occator Ridge"", ""family"": ""strategic"", ""addressed"": 1,
                        ""grid"": { ""x0"": 0, ""y0"": 0, ""span"": 10, ""cell_cm"": 1000 },
                        ""hold"": { ""room_t"": 80 },
                        ""rigs"": [
                            {
                                ""slot"": 1, ""mark"": ""#1"", ""cell"": [4, 4], ""charge_pct"": 70, ""hopper"": ""3 of 6 t"", ""line"": ""Rig 1"",
                                ""run"": { ""addr"": ""B"", ""ore"": ""strategic_ore"", ""k"": 2, ""cycles"": 5, ""due_ic"": 100, ""stop"": false, ""blind"": false, ""text"": ""Drilling B (2/5)"" },
                                ""plan"": { ""no"": 1, ""state"": ""live"", ""step"": 3, ""steps"": 9, ""next"": [""mine"", ""recover""], ""deadline_ic"": 500, ""end"": null, ""text"": ""Plan #1 live (3/9)"" }
                            }
                        ],
                        ""readings"": []
                    }
                }"));
                hud.Overlays.RefreshSurfaceHud();

                Assert.AreEqual("CLEAR PLAN (3/9)", hud.Overlays.SurfaceAutoPlanLabelSnapshot);
                Assert.IsTrue(hud.Overlays.IsSurfaceAutoPlanInteractable);
                Assert.IsTrue(hud.Overlays.TriggerSurfaceAutoPlanForTests());
                Assert.AreEqual("+tv/1 plan clear", TacSimGameCoordinator.ResolveSurfaceCommand(emitted[emitted.Count - 1], 1));

                Assert.IsTrue(hud.Overlays.IsSurfaceStopRunVisible);
                Assert.IsTrue(hud.Overlays.IsSurfaceStopRunInteractable);
                Assert.AreEqual("STOP RUN (2/5)", hud.Overlays.SurfaceStopRunLabelSnapshot);
                Assert.IsTrue(hud.Overlays.TriggerSurfaceStopRunForTests());
                Assert.AreEqual("+tv/1 mine stop", TacSimGameCoordinator.ResolveSurfaceCommand(emitted[emitted.Count - 1], 1));
                StringAssert.Contains("PLAN LIVE (3/9)", hud.Overlays.SurfaceAutomationStatusSnapshot);
                StringAssert.Contains("RUN ACTIVE (2/5)", hud.Overlays.SurfaceAutomationStatusSnapshot);

                // 3. Review B-144: Stopping run disables STOP RUN; 15% low battery keeps AUTO-FILL interactable with caution label (server has no 25% floor)
                surface.ApplySiteMapFrame(JsonNode.Parse(@"{
                    ""width"": 10, ""height"": 10, ""rows"": ["".........."", ""..........""],
                    ""site"": {
                        ""site"": ""Occator Ridge"", ""family"": ""strategic"", ""addressed"": 1,
                        ""grid"": { ""x0"": 0, ""y0"": 0, ""span"": 10, ""cell_cm"": 1000 },
                        ""hold"": { ""room_t"": 80 },
                        ""rigs"": [
                            {
                                ""slot"": 1, ""mark"": ""#1"", ""cell"": [4, 4], ""charge_pct"": 15, ""hopper"": ""3 of 6 t"", ""line"": ""Rig 1"",
                                ""run"": { ""addr"": ""B"", ""ore"": ""strategic_ore"", ""k"": 2, ""cycles"": 5, ""due_ic"": 100, ""stop"": true, ""blind"": false, ""text"": ""Stopping B (2/5)"" }
                            }
                        ],
                        ""readings"": [
                            { ""target"": ""B"", ""cell"": [4, 4], ""m"": 30, ""dir"": ""E"", ""line"": ""B 30m E strategic_ore rich pocket"" }
                        ]
                    }
                }"));
                hud.Overlays.RefreshSurfaceHud();

                Assert.IsTrue(hud.Overlays.IsSurfaceStopRunVisible);
                Assert.IsFalse(hud.Overlays.IsSurfaceStopRunInteractable);
                Assert.AreEqual("STOPPING... (2/5)", hud.Overlays.SurfaceStopRunLabelSnapshot);
                Assert.IsTrue(hud.Overlays.IsSurfaceAutoPlanVisible);
                Assert.IsTrue(hud.Overlays.IsSurfaceAutoPlanInteractable);
                Assert.AreEqual("LOW BAT (15%) — PLAN", hud.Overlays.SurfaceAutoPlanLabelSnapshot);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveMV_SailingDestinationMarketBriefAndGuardedBackhaulQueuer()
        {
            TacSimFeatureSwitches.SetTradeLoopsForTests(true);
            var rootGo = new GameObject("WaveMVRoot");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();

                var submitted = new List<string>();
                hud.OnCommandSubmitted += cmd => submitted.Add(cmd);

                var trade = new TacSimTradeAndShipState();
                hud.BindTradeState(trade);
                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": ""ceres"", ""credits_minor"": 500000, ""credits_text"": ""5000.00cr"",
                    ""market_bulletins"": {
                        ""published_ic_day"": 45, ""published_ic_secs"": 3888000, ""age_ic_hours"": 1, ""cadence"": ""daily"",
                        ""by_good"": {
                            ""metals"": [
                                { ""venue"": ""ceres"", ""port_id"": ""ceres"", ""port_name"": ""Ceres Freeport"", ""best_ask_minor"": 18000, ""best_ask_text"": ""180.00cr"", ""best_ask_qty"": 150, ""is_current_port"": true },
                                { ""venue"": ""stickney"", ""port_id"": ""stickney"", ""port_name"": ""Stickney Yards"", ""best_bid_minor"": 29000, ""best_bid_text"": ""290.00cr"", ""best_bid_qty"": 150, ""is_current_port"": false }
                            ],
                            ""strategic_ore"": [
                                { ""venue"": ""stickney"", ""port_id"": ""stickney"", ""port_name"": ""Stickney Yards"", ""best_bid_minor"": 82000, ""best_bid_text"": ""820.00cr"", ""best_bid_qty"": 100, ""is_current_port"": false }
                            ],
                            ""industrial_parts"": [
                                { ""venue"": ""stickney"", ""port_id"": ""stickney"", ""port_name"": ""Stickney Yards"", ""best_ask_minor"": 20000, ""best_ask_text"": ""200.00cr"", ""best_ask_qty"": 120, ""is_current_port"": false },
                                { ""venue"": ""ceres"", ""port_id"": ""ceres"", ""port_name"": ""Ceres Freeport"", ""best_bid_minor"": 32000, ""best_bid_text"": ""320.00cr"", ""best_bid_qty"": 120, ""is_current_port"": true }
                            ]
                        }
                    },
                    ""ship"": {
                        ""hull_id"": ""#992"", ""hull_name"": ""Ceres Hauler"", ""docked"": true,
                        ""stowage"": { ""cargo_kg"": 0, ""cargo_limit_kg"": 100000, ""tank_kg"": 80000, ""tank_limit_kg"": 80000, ""stores_days"": 60, ""stores_limit_days"": 120 }
                    }
                }"));

                trade.SelectedDestinationPort = "stickney";
                TacSimSecondPressTests.ReadEmptyPlan(trade);
                hud.OpenTradeAndSailingModal("Ceres Freeport", openSailingTab: true);

                // 1. Shows Stickney Top Bids + Backhaul to Ceres Freeport (+120cr/t * 100t = +12000cr)
                StringAssert.Contains("TOP BIDS (Stickney Yards):", hud.SailingBackhaulSummarySnapshot);
                StringAssert.Contains("820cr", hud.SailingBackhaulSummarySnapshot);
                StringAssert.Contains("BACKHAUL: Buy Yard Fittings, Crated @ 200cr → Ceres Freeport @ 320cr (+120cr/t · +60% · Est. +12000cr for 100t)", hud.SailingBackhaulSummarySnapshot);
                Assert.IsTrue(hud.IsSailingBackhaulButtonVisible);
                Assert.IsTrue(hud.IsSailingBackhaulButtonInteractable);
                Assert.AreEqual("Queue Backhaul (+12000cr)", hud.SailingBackhaulButtonLabelSnapshot);

                // 2. Two-click confirm on Queue Backhaul (Review B-64): first click arms, second click prepends depart stickney before buy industrial_parts
                submitted.Clear();
                Assert.IsTrue(hud.TriggerQueueDestinationBackhaulForTests());
                Assert.AreEqual(0, submitted.Count);
                Assert.AreEqual("Confirm Depart + Backhaul (+12000cr)", hud.SailingBackhaulButtonLabelSnapshot);
                Assert.IsTrue(hud.TriggerQueueDestinationBackhaulForTests());
                TacSimSecondPressTests.FileOrders(hud.BatchQueue);
                Assert.GreaterOrEqual(submitted.Count, 5);
                Assert.AreEqual("+ship/order depart stickney", submitted[0]);
                Assert.IsTrue(submitted[1].StartsWith("+ship/order buy industrial_parts 100"));
                Assert.AreEqual("+ship/order depart ceres", submitted[2]);
                Assert.IsTrue(submitted[3].StartsWith("+ship/order sell industrial_parts all"));
                Assert.AreEqual("+ship/orders", submitted[4]);

                // 3. Hull wrecked disables Queue Backhaul
                var spaceGo = new GameObject("WaveMVSpace");
                spaceGo.transform.SetParent(rootGo.transform, false);
                var space = spaceGo.AddComponent<TacSim.Space.SpaceFlightController>();
                space.BuildSpaceStage(null);
                hud.BindSpaceStage(space);
                space.ApplyCockpitFeed(JsonNode.Parse(@"{ ""seated"": true, ""hull_pct"": 0 }"));
                hud.OpenTradeAndSailingModal("Ceres Freeport", openSailingTab: true);
                Assert.IsFalse(hud.IsSailingBackhaulButtonInteractable);
                Assert.IsFalse(hud.TriggerQueueDestinationBackhaulForTests());
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveMW_GroundMiningBayLaunchAndTwoClickSpoilDumpControls()
        {
            var rootGo = new GameObject("WaveMWRoot");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();

                var emitted = new List<string>();
                hud.Overlays.OnCommandRequested += cmd => emitted.Add(cmd);

                var surfGo = new GameObject("WaveMWSurface");
                surfGo.transform.SetParent(rootGo.transform, false);
                var surface = surfGo.AddComponent<TacSim.Surface.SurfaceMiningController>();
                hud.Overlays.BindControllers(surface, null, null);
                surface.EnterSurfaceMode();

                // 1. Rig cradled in Vehicle Bay (cell: null) -> shows LAUNCH RIG 1, disables CORE/DRILL, hides AUTO-FILL & DUMP
                surface.ApplySiteMapFrame(JsonNode.Parse(@"{
                    ""width"": 10, ""height"": 10, ""rows"": ["".........."", ""..........""],
                    ""site"": {
                        ""site"": ""Occator Ridge"", ""family"": ""strategic"", ""addressed"": 1,
                        ""grid"": { ""x0"": 0, ""y0"": 0, ""span"": 10, ""cell_cm"": 1000 },
                        ""hold"": { ""room_t"": 80 },
                        ""rigs"": [
                            { ""slot"": 1, ""mark"": ""#1"", ""cell"": null, ""charge_pct"": 100, ""hopper"": ""0 of 6 t"", ""line"": ""Rig 1 in bay"" }
                        ],
                        ""readings"": [
                            { ""target"": ""A"", ""cell"": [3, 3], ""m"": 30, ""dir"": ""NE"", ""line"": ""A 30m NE strategic_ore rich pocket"" }
                        ]
                    }
                }"));
                hud.Overlays.RefreshSurfaceHud();

                Assert.AreEqual("IN BAY — LAUNCH RIG 1", hud.Overlays.SurfaceBayStatusSnapshot);
                Assert.IsTrue(hud.Overlays.IsSurfaceLaunchVisible);
                Assert.IsTrue(hud.Overlays.IsSurfaceLaunchInteractable);
                Assert.AreEqual("LAUNCH RIG 1", hud.Overlays.SurfaceLaunchLabelSnapshot);
                Assert.IsFalse(hud.Overlays.IsSurfaceDrillInteractable);
                Assert.IsFalse(hud.Overlays.IsSurfaceAutoPlanVisible);
                Assert.IsFalse(hud.Overlays.IsSurfaceDumpVisible);

                Assert.IsTrue(hud.Overlays.TriggerSurfaceLaunchForTests());
                Assert.AreEqual("surface:launch", emitted[emitted.Count - 1]);
                Assert.AreEqual("+tv/1 launch go", TacSimGameCoordinator.ResolveSurfaceCommand(emitted[emitted.Count - 1], 1));

                // 2. Rig deployed on ground with 4/6t hopper -> hides LAUNCH, enables DRILL, shows 2-click DUMP SPOIL (4t)
                surface.ApplySiteMapFrame(JsonNode.Parse(@"{
                    ""width"": 10, ""height"": 10, ""rows"": ["".........."", ""..........""],
                    ""site"": {
                        ""site"": ""Occator Ridge"", ""family"": ""strategic"", ""addressed"": 1,
                        ""grid"": { ""x0"": 0, ""y0"": 0, ""span"": 10, ""cell_cm"": 1000 },
                        ""hold"": { ""room_t"": 80 },
                        ""rigs"": [
                            { ""slot"": 1, ""mark"": ""#1"", ""cell"": [3, 3], ""charge_pct"": 80, ""hopper"": ""4 of 6 t"", ""line"": ""Rig 1 on ground"" }
                        ],
                        ""readings"": []
                    }
                }"));
                hud.Overlays.RefreshSurfaceHud();

                Assert.AreEqual("ON GROUND", hud.Overlays.SurfaceBayStatusSnapshot);
                Assert.IsFalse(hud.Overlays.IsSurfaceLaunchVisible);
                Assert.IsTrue(hud.Overlays.IsSurfaceDrillInteractable);
                Assert.IsTrue(hud.Overlays.IsSurfaceDumpVisible);
                Assert.AreEqual("DUMP SPOIL (4t)", hud.Overlays.SurfaceDumpLabelSnapshot);
                Assert.IsFalse(hud.Overlays.IsSurfaceDumpArmed);

                // First click arms confirmation without emitting
                int countBefore = emitted.Count;
                Assert.IsTrue(hud.Overlays.TriggerSurfaceDumpForTests());
                Assert.AreEqual(countBefore, emitted.Count);
                Assert.IsTrue(hud.Overlays.IsSurfaceDumpArmed);
                Assert.AreEqual("CONFIRM DUMP (4t)", hud.Overlays.SurfaceDumpLabelSnapshot);

                // Second click emits surface:dump -> +tv/1 dump go and disarms
                Assert.IsTrue(hud.Overlays.TriggerSurfaceDumpForTests());
                Assert.AreEqual(countBefore + 1, emitted.Count);
                Assert.AreEqual("surface:dump", emitted[emitted.Count - 1]);
                Assert.AreEqual("+tv/1 dump go", TacSimGameCoordinator.ResolveSurfaceCommand(emitted[emitted.Count - 1], 1));
                Assert.IsFalse(hud.Overlays.IsSurfaceDumpArmed);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveMX_InventoryOreRefiningValueAddAdvisorAndSellHereFilter()
        {
            var rootGo = new GameObject("WaveMXRoot");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();

                string openedSystem = null;
                hud.InventoryModal.OnOpenShipSystemRequested += sys => openedSystem = sys;

                var trade = new TacSimTradeAndShipState();
                hud.BindTradeState(trade);
                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": ""ceres"", ""credits_minor"": 300000, ""credits_text"": ""3000.00cr"",
                    ""listings"": [
                        { ""id"": 701, ""side"": ""bid"", ""good_id"": ""metal_ore"", ""good_label"": ""Metal Ore"", ""qty"": 200, ""unit"": ""t"", ""unit_price_minor"": 7000, ""unit_price_text"": ""70.00cr"", ""funded"": true, ""vendor"": ""Ceres Works"" }
                    ],
                    ""market_bulletins"": {
                        ""published_ic_day"": 46, ""published_ic_secs"": 3974400, ""age_ic_hours"": 1, ""cadence"": ""daily"",
                        ""by_good"": {
                            ""metal_ore"": [
                                { ""venue"": ""ceres"", ""port_id"": ""ceres"", ""port_name"": ""Ceres Freeport"", ""best_bid_minor"": 7000, ""best_bid_text"": ""70.00cr"", ""best_bid_qty"": 240, ""is_current_port"": true }
                            ],
                            ""metals"": [
                                { ""venue"": ""stickney"", ""port_id"": ""stickney"", ""port_name"": ""Stickney Yards"", ""best_bid_minor"": 26000, ""best_bid_text"": ""260.00cr"", ""best_bid_qty"": 150, ""is_current_port"": false }
                            ],
                            ""strategic_ore"": [
                                { ""venue"": ""stickney"", ""port_id"": ""stickney"", ""port_name"": ""Stickney Yards"", ""best_bid_minor"": 82000, ""best_bid_text"": ""820.00cr"", ""best_bid_qty"": 100, ""is_current_port"": false }
                            ]
                        }
                    },
                    ""ship"": {
                        ""hull_id"": ""#993"", ""hull_name"": ""Ceres Miner"", ""docked"": true,
                        ""stowage"": {
                            ""cargo_kg"": 30000, ""cargo_limit_kg"": 100000,
                            ""tank_kg"": 50000, ""tank_limit_kg"": 80000,
                            ""stores_days"": 40, ""stores_limit_days"": 120,
                            ""items"": [
                                { ""good"": ""tacsim:metal_ore"", ""label"": ""Metal Ore"", ""qty"": 20, ""unit"": ""t"", ""mass_kg"": 20000, ""volume_l"": 8400, ""stowage"": ""stow.ore"", ""cost_source"": ""mined"" },
                                { ""good"": ""tacsim:strategic_ore"", ""label"": ""Strategic Ore"", ""qty"": 10, ""unit"": ""t"", ""mass_kg"": 10000, ""volume_l"": 3800, ""stowage"": ""stow.ore"", ""cost_source"": ""mined"" }
                            ]
                        }
                    }
                }"));

                hud.InventoryModal.OpenInspectingGood("metal_ore");

                // 1. 20t metal_ore -> 8t Metals at exact recipes-v2.json 10:4 lot ratio (8*260 = 2080cr @ Stickney vs 20*70 = 1400cr raw -> +680cr VALUE-ADD)
                StringAssert.Contains("REFINING (10:4): 20t -> 8t Metals (~2080cr @ Stickney Yards vs ~1400cr raw · +680cr before works fee)", hud.InventoryModal.InspectorRefiningSummarySnapshot);
                Assert.IsTrue(hud.InventoryModal.IsInspectorOpenWorksVisible);
                Assert.AreEqual("WORKS", hud.InventoryModal.InspectorOpenWorksLabelSnapshot);

                // 2. Clicking Open Works routes cleanly to "industry"
                Assert.IsTrue(hud.InventoryModal.TriggerInspectorOpenWorksForTests());
                Assert.AreEqual("industry", openedSystem);

                // 3. Sell Here filter counts 1 locally sellable lot (metal_ore) and filters out strategic_ore (only bid at Stickney)
                hud.InventoryModal.SetOpen(true);
                Assert.AreEqual(1, hud.InventoryModal.SellableHereCountForTests);
                hud.InventoryModal.SetSellHereOnlyFilter(true);
                Assert.IsTrue(hud.InventoryModal.IsSellHereOnlyActive);
                Assert.AreEqual(1, hud.InventoryModal.VisibleItemCount);
                Assert.AreEqual("tacsim:metal_ore", hud.InventoryModal.FirstVisibleGoodIdForTests);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveMY_SpaceMiningCycleForecastSplitPortBonusAndMineStatusButton()
        {
            var rootGo = new GameObject("WaveMYRoot");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();

                var emitted = new List<string>();
                hud.Overlays.OnCommandRequested += cmd => emitted.Add(cmd);

                var trade = new TacSimTradeAndShipState();
                hud.BindTradeState(trade);
                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": """", ""credits_minor"": 250000, ""credits_text"": ""2500.00cr"",
                    ""market_bulletins"": {
                        ""published_ic_day"": 47, ""published_ic_secs"": 4060800, ""age_ic_hours"": 1, ""cadence"": ""daily"",
                        ""by_good"": {
                            ""strategic_ore"": [
                                { ""venue"": ""stickney"", ""port_id"": ""stickney"", ""port_name"": ""Stickney Yards"", ""best_bid_minor"": 82000, ""best_bid_text"": ""820.00cr"", ""best_bid_qty"": 200 },
                                { ""venue"": ""ceres"", ""port_id"": ""ceres"", ""port_name"": ""Ceres Freeport"", ""best_bid_minor"": 60000, ""best_bid_text"": ""600.00cr"", ""best_bid_qty"": 200 }
                            ],
                            ""ice_ore"": [
                                { ""venue"": ""ceres"", ""port_id"": ""ceres"", ""port_name"": ""Ceres Freeport"", ""best_bid_minor"": 5000, ""best_bid_text"": ""50.00cr"", ""best_bid_qty"": 300 },
                                { ""venue"": ""stickney"", ""port_id"": ""stickney"", ""port_name"": ""Stickney Yards"", ""best_bid_minor"": 2000, ""best_bid_text"": ""20.00cr"", ""best_bid_qty"": 300 }
                            ]
                        }
                    },
                    ""ship"": {
                        ""hull_id"": ""#994"", ""hull_name"": ""Belt Prospector"", ""docked"": false,
                        ""stowage"": {
                            ""cargo_kg"": 60000, ""cargo_limit_kg"": 100000,
                            ""tank_kg"": 40000, ""tank_limit_kg"": 80000,
                            ""stores_days"": 30, ""stores_limit_days"": 120,
                            ""items"": [
                                { ""good"": ""tacsim:strategic_ore"", ""label"": ""Strategic Ore"", ""qty"": 20, ""unit"": ""t"", ""mass_kg"": 20000, ""stowage"": ""stow.ore"" },
                                { ""good"": ""tacsim:ice_ore"", ""label"": ""Ice Ore"", ""qty"": 40, ""unit"": ""t"", ""mass_kg"": 40000, ""stowage"": ""stow.ore"" }
                            ]
                        }
                    }
                }"));

                var spaceGo = new GameObject("WaveMYSpace");
                spaceGo.transform.SetParent(rootGo.transform, false);
                var space = spaceGo.AddComponent<TacSim.Space.SpaceFlightController>();
                space.BuildSpaceStage(null);
                hud.Overlays.BindControllers(null, null, space);
                hud.Overlays.SetHelmSeatedVisible(true);
                space.ApplyHolotankFeed(JsonNode.Parse(@"{
                    ""range_km"": 50,
                    ""contacts"": [
                        { ""id"": ""ship.994"", ""you"": true, ""x_km"": 0, ""y_km"": 0, ""z_km"": 0 },
                        { ""id"": ""A"", ""kind"": ""rock"", ""label"": ""ROCK A (M-TYPE)"", ""spectral"": ""M-TYPE"", ""x_km"": 0.6, ""y_km"": 0, ""z_km"": 0 }
                    ]
                }"));
                space.ApplyCockpitFeed(JsonNode.Parse(@"{
                    ""seated"": true, ""hull_pct"": 98, ""delta_v_mps"": 400,
                    ""mining"": { ""matched_rock"": ""A"", ""active_drones"": 0 }
                }"));
                hud.Overlays.UpdateOrbitalTargetReadout("A", null, "A", null, null, 600.0, 0.1);

                // 1. Hold has 40t free -> ceil(40/4) = 10 laser cycles (~10m to fill)
                StringAssert.Contains("~10 laser cycles (~10m IC to fill)", hud.Overlays.OrbitalCollarSnapshot);

                // 2. Multi-ore hold (20t strategic @ Stickney 820cr + 40t ice @ Ceres 50cr = 18400cr vs single-port Stickney 20*820 + 40*20 = 17200cr -> Split Bonus +1200cr)
                Assert.IsTrue(hud.Overlays.IsOrbitalOreReturnBarVisible);
                StringAssert.Contains("Split Bonus: +1200cr (Stickney Yards + Ceres Freeport)", hud.Overlays.OrbitalOreReturnSnapshot);

                // 3. Mine Status button emits space:mine_status when healthy and disables on hull wreck
                Assert.IsTrue(hud.Overlays.IsSpaceMineStatusInteractable);
                Assert.IsTrue(hud.Overlays.TriggerSpaceMineStatusForTests());
                Assert.AreEqual("space:mine_status", emitted[emitted.Count - 1]);

                space.ApplyCockpitFeed(JsonNode.Parse(@"{ ""seated"": true, ""hull_pct"": 0, ""delta_v_mps"": 400, ""mining"": { ""matched_rock"": ""A"" } }"));
                hud.Overlays.UpdateOrbitalTargetReadout("A", null, "A", null, null, 600.0, 0.1);
                Assert.IsFalse(hud.Overlays.IsSpaceMineStatusInteractable);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveMZ_GroundChartWashFamilyPriceMatrixAndBestWashRecommender()
        {
            var rootGo = new GameObject("WaveMZGroundWashTestRoot");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();

                var requestedFamilies = new List<string>();
                hud.GroundChart.OnRefreshGroundChartRequested += fam => requestedFamilies.Add(fam);

                // Seed live Daily Bulletins across all 4 mineral wash families
                var trade = new TacSimTradeAndShipState();
                hud.BindTradeState(trade);
                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true,
                    ""credits_minor"": 500000,
                    ""credits_text"": ""5,000.00cr"",
                    ""market_bulletins"": {
                        ""published_ic_day"": 47, ""published_ic_secs"": 4060800, ""age_ic_hours"": 1, ""cadence"": ""daily"",
                        ""by_good"": {
                            ""ice_ore"": [
                                { ""venue"": ""ceres"", ""port_id"": ""ceres"", ""port_name"": ""Ceres Freeport"", ""best_bid_minor"": 4500, ""best_bid_text"": ""45.00cr"", ""best_bid_qty"": 200 }
                            ],
                            ""metal_ore"": [
                                { ""venue"": ""ceres"", ""port_id"": ""ceres"", ""port_name"": ""Ceres Freeport"", ""best_bid_minor"": 18000, ""best_bid_text"": ""180.00cr"", ""best_bid_qty"": 150 }
                            ],
                            ""carbon_ore"": [
                                { ""venue"": ""stickney"", ""port_id"": ""stickney"", ""port_name"": ""Stickney Yards"", ""best_bid_minor"": 12000, ""best_bid_text"": ""120.00cr"", ""best_bid_qty"": 180 }
                            ],
                            ""strategic_ore"": [
                                { ""venue"": ""stickney"", ""port_id"": ""stickney"", ""port_name"": ""Stickney Yards"", ""best_bid_minor"": 84000, ""best_bid_text"": ""840.00cr"", ""best_bid_qty"": 60 }
                            ]
                        }
                    },
                    ""ship"": {
                        ""hull_id"": ""#995"", ""hull_name"": ""Surveyor"", ""docked"": true,
                        ""stowage"": {
                            ""cargo_kg"": 20000, ""cargo_limit_kg"": 100000,
                            ""tank_kg"": 60000, ""tank_limit_kg"": 80000,
                            ""stores_days"": 40, ""stores_limit_days"": 120,
                            ""items"": []
                        }
                    }
                }"));

                hud.GroundChart.ApplyGroundFrame(JsonNode.Parse(@"{
                    ""width"": 10, ""height"": 6, ""rows"": ["".........."", ""..........""],
                    ""ground"": {
                        ""body"": ""ceres"", ""name"": ""Ceres"", ""family"": ""volatiles"", ""family_word"": ""volatiles"",
                        ""families"": [""volatiles"", ""metals"", ""carbon"", ""strategic""],
                        ""ports"": [{ ""glyph"": ""P"", ""port"": ""Ceres Freeport"", ""lat_mdeg"": 0, ""lon_mdeg"": 0, ""drawn"": true }],
                        ""sites"": [
                            { ""letter"": ""A"", ""site"": ""Freeport Commons"", ""venue"": ""commons"", ""lat_mdeg"": 1000, ""lon_mdeg"": 1000, ""tenure"": ""open"", ""passage"": ""1h, burn 4 t"", ""best"": ""volatiles fair"", ""best_line"": ""volatiles fair"" }
                        ],
                        ""lines"": []
                    }
                }"));

                // 1. Every wash family button displays live per-tonne pricing and stars the top-paying family
                Assert.AreEqual("VOLATILES · 45cr/t", hud.GroundChart.GetFamilyButtonLabelForTests("volatiles"));
                Assert.AreEqual("METALS · 180cr/t", hud.GroundChart.GetFamilyButtonLabelForTests("metals"));
                Assert.AreEqual("CARBON · 120cr/t", hud.GroundChart.GetFamilyButtonLabelForTests("carbon"));
                Assert.AreEqual("★ STRATEGIC · 840cr/t", hud.GroundChart.GetFamilyButtonLabelForTests("strategic"));

                // 2. While viewing volatiles (45cr/t), banner recommends Strategic (+795cr/t) and exposes 1-click switch button
                Assert.AreEqual("strategic", hud.GroundChart.BestWashFamilySnapshot);
                StringAssert.Contains("BEST WASH: STRATEGIC", hud.GroundChart.BestWashSummarySnapshot);
                StringAssert.Contains("+795cr/t", hud.GroundChart.BestWashSummarySnapshot);
                StringAssert.Contains("Best Wash: <b>STRATEGIC</b> (+795cr/t)", hud.GroundChart.WashMarketSummaryForTests);
                Assert.IsTrue(hud.GroundChart.IsBestWashButtonVisible);
                Assert.AreEqual("BEST: STRATEGIC (+795cr)", hud.GroundChart.BestWashButtonLabelSnapshot);

                // 3. Clicking Best Wash switches active family to strategic, requests refresh, and hides the switch button
                Assert.IsTrue(hud.GroundChart.TriggerBestWashForTests());
                Assert.AreEqual("strategic", hud.GroundChart.ActiveFamily);
                Assert.AreEqual("strategic", requestedFamilies[requestedFamilies.Count - 1]);
                Assert.IsFalse(hud.GroundChart.IsBestWashButtonVisible);
                StringAssert.Contains("Top Wash", hud.GroundChart.WashMarketSummaryForTests);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveNA_SpaceMiningProspectingLicenseReadinessOnSolarMapAndOrbitalCollar()
        {
            var rootGo = new GameObject("WaveNALicenseTestRoot");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();

                var mapCmds = new List<string>();
                var overlayCmds = new List<string>();
                hud.SolarMap.OnCommandRequested += cmd => mapCmds.Add(cmd);
                hud.Overlays.OnCommandRequested += cmd => overlayCmds.Add(cmd);

                var trade = new TacSimTradeAndShipState();
                hud.BindTradeState(trade);
                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": ""ceres"", ""credits_minor"": 500000, ""credits_text"": ""5000.00cr"",
                    ""ship"": {
                        ""hull_id"": ""#996"", ""hull_name"": ""Belt Skiff"", ""docked"": false,
                        ""stowage"": {
                            ""cargo_kg"": 10000, ""cargo_limit_kg"": 100000,
                            ""tank_kg"": 50000, ""tank_limit_kg"": 80000,
                            ""stores_days"": 40, ""stores_limit_days"": 120,
                            ""items"": []
                        }
                    }
                }"));

                hud.SolarMap.ApplyChartFrame(TacSim.Space.TacSimSolarChartFrame.FromJson(JsonNode.Parse(@"{
                    ""chart"": {
                        ""vantage"": { ""body"": ""ceres"", ""port"": ""Ceres Freeport"" },
                        ""bodies"": [
                            { ""id"": ""ceres"", ""label"": ""Ceres"", ""r_au"": 2.77, ""here"": true }
                        ],
                        ""routes"": []
                    }
                }")));
                hud.SolarMap.SelectOrbitalCluster("kirkwood_gap_3_1");

                var spaceGo = new GameObject("WaveNASpace");
                spaceGo.transform.SetParent(rootGo.transform, false);
                var space = spaceGo.AddComponent<TacSim.Space.SpaceFlightController>();
                space.BuildSpaceStage(null);
                hud.Overlays.BindControllers(null, null, space);
                hud.Overlays.SetHelmSeatedVisible(true);
                space.ApplyHolotankFeed(JsonNode.Parse(@"{
                    ""range_km"": 50,
                    ""contacts"": [
                        { ""id"": ""ship.996"", ""you"": true, ""x_km"": 0, ""y_km"": 0, ""z_km"": 0 },
                        { ""id"": ""A"", ""kind"": ""rock"", ""label"": ""ROCK A (M-TYPE)"", ""spectral"": ""M-TYPE"", ""x_km"": 0.5, ""y_km"": 0, ""z_km"": 0 }
                    ]
                }"));
                space.ApplyCockpitFeed(JsonNode.Parse(@"{
                    ""seated"": true, ""hull_pct"": 100, ""delta_v_mps"": 500,
                    ""mining"": { ""matched_rock"": ""A"", ""active_drones"": 0 }
                }"));
                hud.Overlays.UpdateOrbitalTargetReadout("A", null, "A", null, null, 500.0, 0.1);

                // 1. Unchecked standing -> Check License button emits +license / space:license_check
                Assert.IsTrue(hud.SolarMap.IsClusterLicenseButtonVisible);
                Assert.AreEqual("CHECK LICENSE", hud.SolarMap.ClusterLicenseButtonLabelSnapshot);
                StringAssert.Contains("License: Unchecked", hud.SolarMap.DossierSnapshot);
                Assert.IsTrue(hud.SolarMap.TriggerClusterLicenseForTests());
                Assert.AreEqual("+license", mapCmds[mapCmds.Count - 1]);

                Assert.IsTrue(hud.Overlays.IsSpaceLicenseButtonVisible);
                Assert.AreEqual("CHECK LICENSE", hud.Overlays.SpaceLicenseButtonLabelSnapshot);
                StringAssert.Contains("License: Unchecked", hud.Overlays.OrbitalCollarSnapshot);
                Assert.IsTrue(hud.Overlays.TriggerSpaceLicenseForTests());
                Assert.AreEqual("space:license_check", overlayCmds[overlayCmds.Count - 1]);

                // 2. No prospecting license -> Review B-85: 2-click confirm before paying 2,500 cr (+license/buy go / space:license_buy)
                trade.IngestServerLine("You hold no prospecting license. +license/buy takes one from the Freeport Registry.", 1f, out _);
                hud.SolarMap.SelectOrbitalCluster("kirkwood_gap_3_1");
                hud.Overlays.UpdateOrbitalTargetReadout("A", null, "A", null, null, 500.0, 0.1);
                Assert.AreEqual("BUY LICENSE (2500cr)", hud.SolarMap.ClusterLicenseButtonLabelSnapshot);
                int mapCountBefore = mapCmds.Count;
                Assert.IsFalse(hud.SolarMap.TriggerClusterLicenseForTests());
                Assert.IsTrue(hud.SolarMap.IsClusterLicenseArmed);
                Assert.AreEqual("CONFIRM BUY (2500cr)", hud.SolarMap.ClusterLicenseButtonLabelSnapshot);
                Assert.AreEqual(mapCountBefore, mapCmds.Count);
                Assert.IsTrue(hud.SolarMap.TriggerClusterLicenseForTests());
                Assert.AreEqual("+license/buy go", mapCmds[mapCmds.Count - 1]);

                Assert.AreEqual("BUY LICENSE", hud.Overlays.SpaceLicenseButtonLabelSnapshot);
                StringAssert.Contains("2,500cr", hud.Overlays.OrbitalCollarSnapshot);
                int ovCountBefore = overlayCmds.Count;
                Assert.IsFalse(hud.Overlays.TriggerSpaceLicenseForTests());
                Assert.IsTrue(hud.Overlays.IsSpaceLicenseArmed);
                Assert.AreEqual("CONFIRM BUY (2500cr)", hud.Overlays.SpaceLicenseButtonLabelSnapshot);
                Assert.AreEqual(ovCountBefore, overlayCmds.Count);
                Assert.IsTrue(hud.Overlays.TriggerSpaceLicenseForTests());
                Assert.AreEqual("space:license_buy", overlayCmds[overlayCmds.Count - 1]);

                // 3. Suspended license -> visible but disabled
                trade.IngestServerLine("The Freeport Registry has suspended your prospecting license, account #42.", 2f, out _);
                hud.SolarMap.SelectOrbitalCluster("kirkwood_gap_3_1");
                hud.Overlays.UpdateOrbitalTargetReadout("A", null, "A", null, null, 500.0, 0.1);
                Assert.IsTrue(hud.SolarMap.IsClusterLicenseButtonVisible);
                Assert.IsFalse(hud.SolarMap.IsClusterLicenseButtonInteractable);
                Assert.IsFalse(hud.SolarMap.TriggerClusterLicenseForTests());
                Assert.IsTrue(hud.Overlays.IsSpaceLicenseButtonVisible);
                Assert.IsFalse(hud.Overlays.IsSpaceLicenseButtonInteractable);
                Assert.IsFalse(hud.Overlays.TriggerSpaceLicenseForTests());

                // 4. Active license -> hides action buttons and shows Active status on both surfaces
                trade.IngestServerLine("Your prospecting license from the Freeport Registry, account #42: in force until 2095-07-01 (140 IC days left).", 3f, out _);
                hud.SolarMap.SelectOrbitalCluster("kirkwood_gap_3_1");
                hud.Overlays.UpdateOrbitalTargetReadout("A", null, "A", null, null, 500.0, 0.1);
                Assert.IsFalse(hud.SolarMap.IsClusterLicenseButtonVisible);
                StringAssert.Contains("License: Active (140d left)", hud.SolarMap.DossierSnapshot);
                Assert.IsFalse(hud.Overlays.IsSpaceLicenseButtonVisible);
                StringAssert.Contains("License: Active (140d)", hud.Overlays.OrbitalCollarSnapshot);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveNB_PortWorksMultiBatchCalculatorAndConfirmedOrderMax()
        {
            var rootGo = new GameObject("WaveNBWorksBatchTestRoot");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();

                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);

                var trade = new TacSimTradeAndShipState();
                hud.BindTradeState(trade);
                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": ""ceres"", ""credits_minor"": 500000, ""credits_text"": ""5,000.00cr"",
                    ""market_bulletins"": {
                        ""published_ic_day"": 48, ""published_ic_secs"": 4147200, ""age_ic_hours"": 1, ""cadence"": ""daily"",
                        ""by_good"": {
                            ""metal_ore"": [
                                { ""venue"": ""ceres"", ""port_id"": ""ceres"", ""port_name"": ""Ceres Freeport"", ""best_ask_minor"": 7000, ""best_ask_text"": ""70.00cr"", ""best_ask_qty"": 100 }
                            ],
                            ""metals"": [
                                { ""venue"": ""stickney"", ""port_id"": ""stickney"", ""port_name"": ""Stickney Yards"", ""best_bid_minor"": 31000, ""best_bid_text"": ""310.00cr"", ""best_bid_qty"": 200 }
                            ]
                        }
                    },
                    ""ship"": {
                        ""hull_id"": ""#997"", ""hull_name"": ""Bulk Miller"", ""docked"": true,
                        ""stowage"": {
                            ""cargo_kg"": 50000, ""cargo_limit_kg"": 100000,
                            ""tank_kg"": 50000, ""tank_limit_kg"": 80000,
                            ""stores_days"": 30, ""stores_limit_days"": 120,
                            ""items"": [
                                { ""good"": ""tacsim:metal_ore"", ""label"": ""Metal Ore"", ""qty"": 50, ""unit"": ""t"", ""mass_kg"": 50000 }
                            ]
                        }
                    }
                }"));
                hud.EconomyPanels.RefreshIndustryMarginStrip(trade);

                // 1. 50t metal_ore fits 5x Mill Metals batches (10t -> 4t metals each; +540cr/batch -> +2700cr total)
                Assert.IsTrue(hud.EconomyPanels.IsIndustryMarginStripVisible);
                Assert.AreEqual("metals", hud.EconomyPanels.BestBatchRecipeIdSnapshot);
                Assert.AreEqual(5, hud.EconomyPanels.BestBatchMaxCountSnapshot);
                StringAssert.Contains("(Hold fits 5x → +2700cr)", hud.EconomyPanels.IndustryRefiningMarginSnapshot);
                Assert.IsTrue(hud.EconomyPanels.IsOrderMaxBatchVisible);
                Assert.AreEqual("BOOK METALS 5x", hud.EconomyPanels.OrderMaxBatchLabelSnapshot);

                // 2. Quote Max emits +works/quote metals 5 immediately
                Assert.IsTrue(hud.EconomyPanels.TriggerQuoteMaxBatchForTests());
                Assert.AreEqual("+works/quote metals 5", emitted[emitted.Count - 1]);

                // 3. Book Max uses 2-click confirmation: first click arms without emitting, second click emits +works/order metals 5
                int beforeBook = emitted.Count;
                Assert.IsTrue(hud.EconomyPanels.TriggerOrderMaxBatchForTests());
                Assert.AreEqual(beforeBook, emitted.Count);
                Assert.IsTrue(hud.EconomyPanels.IsOrderMaxBatchArmed);
                Assert.AreEqual("CONFIRM 5x", hud.EconomyPanels.OrderMaxBatchLabelSnapshot);

                Assert.IsTrue(hud.EconomyPanels.TriggerOrderMaxBatchForTests());
                Assert.AreEqual(beforeBook + 1, emitted.Count);
                Assert.AreEqual("+works/order metals 5", emitted[emitted.Count - 1]);
                Assert.IsFalse(hud.EconomyPanels.IsOrderMaxBatchArmed);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveNC_GroundMiningMultiRigFleetTriagePostureAndPriorityAction()
        {
            var rootGo = new GameObject("WaveNCFleetTriageTestRoot");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();

                var emitted = new List<string>();
                hud.Overlays.OnCommandRequested += cmd => emitted.Add(cmd);

                var surfGo = new GameObject("WaveNCSurface");
                surfGo.transform.SetParent(rootGo.transform, false);
                var surface = surfGo.AddComponent<TacSim.Surface.SurfaceMiningController>();
                hud.Overlays.BindControllers(surface, null, null);
                surface.EnterSurfaceMode();

                // 1. 3-rig fleet: Rig 1 drilling healthy, Rig 2 full hopper (6/6t), Rig 3 low battery (15%), Rig 4 in bay
                // Priority 1: Low Battery Recover beats Full Hopper Unload & Bay Launch
                surface.ApplySiteMapFrame(JsonNode.Parse(@"{
                    ""width"": 10, ""height"": 10, ""rows"": ["".........."", ""..........""],
                    ""site"": {
                        ""site"": ""Occator Ridge"", ""family"": ""strategic"", ""addressed"": 1,
                        ""grid"": { ""x0"": 0, ""y0"": 0, ""span"": 10, ""cell_cm"": 1000 },
                        ""hold"": { ""room_t"": 80 },
                        ""rigs"": [
                            { ""slot"": 1, ""mark"": ""#1"", ""cell"": [2, 2], ""charge_pct"": 85, ""hopper"": ""2 of 6 t"", ""line"": ""Rig 1 drilling"", ""run"": { ""k"": 1, ""cycles"": 4, ""stop"": false, ""text"": ""Drilling A (1/4)"" } },
                            { ""slot"": 2, ""mark"": ""#2"", ""cell"": [4, 4], ""charge_pct"": 60, ""hopper"": ""6 of 6 t"", ""line"": ""Rig 2 full"" },
                            { ""slot"": 3, ""mark"": ""#3"", ""cell"": [6, 6], ""charge_pct"": 15, ""hopper"": ""1 of 6 t"", ""line"": ""Rig 3 low bat"" },
                            { ""slot"": 4, ""mark"": ""#4"", ""cell"": null, ""charge_pct"": 100, ""hopper"": ""0 of 6 t"", ""line"": ""Rig 4 in bay"" }
                        ],
                        ""readings"": []
                    }
                }"));
                hud.Overlays.RefreshSurfaceHud();

                StringAssert.Contains("FLEET (4): 3 ON GROUND · 1 IN BAY · 1 DRILLING · 1 FULL · 1 LOW BAT", hud.Overlays.SurfaceFleetTriageSnapshot);
                Assert.IsTrue(hud.Overlays.IsSurfaceFleetTriageVisible);
                Assert.AreEqual("RECOVER RIG #3 (15%)", hud.Overlays.SurfaceFleetTriageLabelSnapshot);
                Assert.IsTrue(hud.Overlays.TriggerSurfaceFleetTriageForTests());
                Assert.AreEqual("+tv/3 recover go", emitted[emitted.Count - 1]);

                // 2. Review B-95: Once Rig 3 is recovered (in bay), Priority 2 surfaces Recover Rig #2 (6t)
                // (full rigs on the ground cannot run `+tv/2 unload go` due to `UNLOAD_OUT`).
                surface.ApplySiteMapFrame(JsonNode.Parse(@"{
                    ""width"": 10, ""height"": 10, ""rows"": ["".........."", ""..........""],
                    ""site"": {
                        ""site"": ""Occator Ridge"", ""family"": ""strategic"", ""addressed"": 1,
                        ""grid"": { ""x0"": 0, ""y0"": 0, ""span"": 10, ""cell_cm"": 1000 },
                        ""hold"": { ""room_t"": 80 },
                        ""rigs"": [
                            { ""slot"": 1, ""mark"": ""#1"", ""cell"": [2, 2], ""charge_pct"": 85, ""hopper"": ""2 of 6 t"", ""line"": ""Rig 1 ok"" },
                            { ""slot"": 2, ""mark"": ""#2"", ""cell"": [4, 4], ""charge_pct"": 60, ""hopper"": ""6 of 6 t"", ""line"": ""Rig 2 full"" },
                            { ""slot"": 3, ""mark"": ""#3"", ""cell"": null, ""charge_pct"": 100, ""hopper"": ""0 of 6 t"", ""line"": ""Rig 3 in bay"" }
                        ],
                        ""readings"": []
                    }
                }"));
                hud.Overlays.RefreshSurfaceHud();

                Assert.AreEqual("RECOVER RIG #2 (6t)", hud.Overlays.SurfaceFleetTriageLabelSnapshot);
                Assert.IsTrue(hud.Overlays.TriggerSurfaceFleetTriageForTests());
                Assert.AreEqual("+tv/2 recover go", emitted[emitted.Count - 1]);

                // 2b. Rig in bay with ore in hopper surfaces Unload Rig #3 (4t) -> +tv/3 unload go
                surface.ApplySiteMapFrame(JsonNode.Parse(@"{
                    ""width"": 10, ""height"": 10, ""rows"": ["".........."", ""..........""],
                    ""site"": {
                        ""site"": ""Occator Ridge"", ""family"": ""strategic"", ""addressed"": 1,
                        ""grid"": { ""x0"": 0, ""y0"": 0, ""span"": 10, ""cell_cm"": 1000 },
                        ""hold"": { ""room_t"": 80 },
                        ""rigs"": [
                            { ""slot"": 1, ""mark"": ""#1"", ""cell"": [2, 2], ""charge_pct"": 85, ""hopper"": ""2 of 6 t"", ""line"": ""Rig 1 ok"" },
                            { ""slot"": 3, ""mark"": ""#3"", ""cell"": null, ""charge_pct"": 100, ""hopper"": ""4 of 6 t"", ""line"": ""Rig 3 bay full"" }
                        ],
                        ""readings"": []
                    }
                }"));
                hud.Overlays.RefreshSurfaceHud();

                Assert.AreEqual("UNLOAD RIG #3 (4t)", hud.Overlays.SurfaceFleetTriageLabelSnapshot);
                Assert.IsTrue(hud.Overlays.TriggerSurfaceFleetTriageForTests());
                Assert.AreEqual("+tv/3 unload go", emitted[emitted.Count - 1]);

                // 3. Once Rig 2 is unloaded, Priority 3 surfaces Launch Rig #3 (BAY)
                surface.ApplySiteMapFrame(JsonNode.Parse(@"{
                    ""width"": 10, ""height"": 10, ""rows"": ["".........."", ""..........""],
                    ""site"": {
                        ""site"": ""Occator Ridge"", ""family"": ""strategic"", ""addressed"": 1,
                        ""grid"": { ""x0"": 0, ""y0"": 0, ""span"": 10, ""cell_cm"": 1000 },
                        ""hold"": { ""room_t"": 80 },
                        ""rigs"": [
                            { ""slot"": 1, ""mark"": ""#1"", ""cell"": [2, 2], ""charge_pct"": 85, ""hopper"": ""2 of 6 t"", ""line"": ""Rig 1 ok"" },
                            { ""slot"": 2, ""mark"": ""#2"", ""cell"": [4, 4], ""charge_pct"": 60, ""hopper"": ""0 of 6 t"", ""line"": ""Rig 2 ok"" },
                            { ""slot"": 3, ""mark"": ""#3"", ""cell"": null, ""charge_pct"": 100, ""hopper"": ""0 of 6 t"", ""line"": ""Rig 3 in bay"" }
                        ],
                        ""readings"": []
                    }
                }"));
                hud.Overlays.RefreshSurfaceHud();

                Assert.AreEqual("LAUNCH RIG #3 (BAY)", hud.Overlays.SurfaceFleetTriageLabelSnapshot);
                Assert.IsTrue(hud.Overlays.TriggerSurfaceFleetTriageForTests());
                Assert.AreEqual("+tv/3 launch go", emitted[emitted.Count - 1]);

                // 4. All rigs deployed and healthy -> ALL CLEAR and triage button hidden
                surface.ApplySiteMapFrame(JsonNode.Parse(@"{
                    ""width"": 10, ""height"": 10, ""rows"": ["".........."", ""..........""],
                    ""site"": {
                        ""site"": ""Occator Ridge"", ""family"": ""strategic"", ""addressed"": 1,
                        ""grid"": { ""x0"": 0, ""y0"": 0, ""span"": 10, ""cell_cm"": 1000 },
                        ""hold"": { ""room_t"": 80 },
                        ""rigs"": [
                            { ""slot"": 1, ""mark"": ""#1"", ""cell"": [2, 2], ""charge_pct"": 85, ""hopper"": ""2 of 6 t"", ""line"": ""Rig 1 ok"" },
                            { ""slot"": 2, ""mark"": ""#2"", ""cell"": [4, 4], ""charge_pct"": 70, ""hopper"": ""1 of 6 t"", ""line"": ""Rig 2 ok"" }
                        ],
                        ""readings"": []
                    }
                }"));
                hud.Overlays.RefreshSurfaceHud();

                StringAssert.Contains("ALL CLEAR", hud.Overlays.SurfaceFleetTriageSnapshot);
                Assert.IsFalse(hud.Overlays.IsSurfaceFleetTriageVisible);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveND_SpaceMiningClusterAssayRankerBloomRiskAndDepletionGuard()
        {
            var rootGo = new GameObject("WaveNDAssayRankerTestRoot");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();

                var emitted = new List<string>();
                hud.Overlays.OnCommandRequested += cmd => emitted.Add(cmd);

                var trade = new TacSimTradeAndShipState();
                hud.BindTradeState(trade);
                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": """", ""credits_minor"": 300000, ""credits_text"": ""3000.00cr"",
                    ""market_bulletins"": {
                        ""published_ic_day"": 49, ""published_ic_secs"": 4233600, ""age_ic_hours"": 1, ""cadence"": ""daily"",
                        ""by_good"": {
                            ""metal_ore"": [{ ""venue"": ""ceres"", ""port_id"": ""ceres"", ""port_name"": ""Ceres Freeport"", ""best_bid_minor"": 12000, ""best_bid_text"": ""120.00cr"", ""best_bid_qty"": 300 }],
                            ""strategic_ore"": [{ ""venue"": ""stickney"", ""port_id"": ""stickney"", ""port_name"": ""Stickney Yards"", ""best_bid_minor"": 82000, ""best_bid_text"": ""820.00cr"", ""best_bid_qty"": 200 }]
                        }
                    },
                    ""ship"": {
                        ""hull_id"": ""#998"", ""hull_name"": ""Belt Prospector"", ""docked"": false,
                        ""stowage"": { ""cargo_kg"": 20000, ""cargo_limit_kg"": 100000, ""tank_kg"": 50000, ""tank_limit_kg"": 80000, ""stores_days"": 30, ""stores_limit_days"": 120, ""items"": [] }
                    }
                }"));

                var spaceGo = new GameObject("WaveNDSpace");
                spaceGo.transform.SetParent(rootGo.transform, false);
                var space = spaceGo.AddComponent<TacSim.Space.SpaceFlightController>();
                space.BuildSpaceStage(null);
                hud.Overlays.BindControllers(null, null, space);
                hud.Overlays.SetHelmSeatedVisible(true);
                space.ApplyHolotankFeed(JsonNode.Parse(@"{
                    ""range_km"": 50,
                    ""contacts"": [
                        { ""id"": ""ship.998"", ""you"": true, ""x_km"": 0, ""y_km"": 0, ""z_km"": 0 },
                        { ""id"": ""A"", ""kind"": ""rock"", ""label"": ""ROCK A (M-TYPE)"", ""spectral"": ""M-TYPE"", ""x_km"": 0.5, ""y_km"": 0, ""z_km"": 0 },
                        { ""id"": ""B"", ""kind"": ""rock"", ""label"": ""ROCK B (M-TYPE)"", ""spectral"": ""M-TYPE"", ""x_km"": 0.8, ""y_km"": 0, ""z_km"": 0 },
                        { ""id"": ""C"", ""kind"": ""rock"", ""label"": ""ROCK C (S-TYPE)"", ""spectral"": ""S-TYPE"", ""x_km"": 1.1, ""y_km"": 0, ""z_km"": 0 }
                    ]
                }"));

                // Ingest live +mine/ping with Block A depleted (0t), Block B Syndicate-held (Bloom risk), Block C safe (Your Claim, 100t @ 120cr = 12000cr)
                trade.IngestServerLine("Prospecting ping in Kirkwood Gap 3:1 (Frontier zone):", 1f, out _);
                trade.IngestServerLine("  Block A (`alpha` M-TYPE): range 500 m, rel speed 0.10 m/s, reserves [metal_ore=0 t (250 L/t), strategic_ore=0 t (180 L/t)], tenure: open.", 1f, out _);
                trade.IngestServerLine("  Block B (`bravo` M-TYPE): range 800 m, rel speed 0.20 m/s, reserves [strategic_ore=40 t (180 L/t)], tenure: held by pallas_syndicate.", 1f, out _);
                trade.IngestServerLine("  Block C (`charlie` S-TYPE): range 1100 m, rel speed 0.15 m/s, reserves [metal_ore=100 t (250 L/t)], tenure: your claim (expires in 120d).", 1f, out _);

                // 1. Matched to depleted Rock A -> extraction disabled with ROCK DEPLETED, Best Assay prefers safe Rock C
                space.ApplyCockpitFeed(JsonNode.Parse(@"{ ""seated"": true, ""hull_pct"": 100, ""delta_v_mps"": 500, ""mining"": { ""matched_rock"": ""A"", ""active_drones"": 0 } }"));
                hud.Overlays.UpdateOrbitalTargetReadout("A", null, "A", null, null, 500.0, 0.1);

                Assert.IsTrue(hud.Overlays.IsActiveRockDepleted);
                Assert.AreEqual("ROCK DEPLETED", hud.Overlays.OrbitalCollarPrimaryLabel);
                Assert.IsFalse(hud.Overlays.IsOrbitalCollarPrimaryInteractable);
                Assert.IsFalse(hud.Overlays.IsOrbitalCollarDronesInteractable);
                StringAssert.Contains("[ROCK DEPLETED — SWITCH ROCK]", hud.Overlays.OrbitalCollarSnapshot);

                Assert.IsTrue(hud.Overlays.IsSpaceBestAssayVisible);
                Assert.IsTrue(hud.Overlays.IsSpaceBestAssayInteractable);
                StringAssert.Contains("BEST ASSAY: Rock C (~12000cr", hud.Overlays.OrbitalBestAssaySummarySnapshot);
                Assert.AreEqual("BEST ASSAY: C (~12000cr)", hud.Overlays.SpaceBestAssayLabelSnapshot);
                Assert.IsTrue(hud.Overlays.TriggerSpaceBestAssayForTests());
                Assert.AreEqual("space:rock:C", emitted[emitted.Count - 1]);

                // 2. Matched to Syndicate-held Rock B -> warns +18 BLOOM HEAT RISK
                space.ApplyCockpitFeed(JsonNode.Parse(@"{ ""seated"": true, ""hull_pct"": 100, ""delta_v_mps"": 500, ""mining"": { ""matched_rock"": ""B"", ""active_drones"": 0 } }"));
                hud.Overlays.UpdateOrbitalTargetReadout("B", null, "B", null, null, 800.0, 0.1);
                Assert.IsFalse(hud.Overlays.IsActiveRockDepleted);
                StringAssert.Contains("[+18 BLOOM HEAT RISK]", hud.Overlays.OrbitalCollarSnapshot);

                // 3. Matched to safe Rock C -> Best Assay CTA confirms ON BEST ASSAY: C and disables
                space.ApplyCockpitFeed(JsonNode.Parse(@"{ ""seated"": true, ""hull_pct"": 100, ""delta_v_mps"": 500, ""mining"": { ""matched_rock"": ""C"", ""active_drones"": 0 } }"));
                hud.Overlays.UpdateOrbitalTargetReadout("C", null, "C", null, null, 1100.0, 0.1);
                Assert.AreEqual("ON BEST ASSAY: C", hud.Overlays.SpaceBestAssayLabelSnapshot);
                Assert.IsFalse(hud.Overlays.IsSpaceBestAssayInteractable);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveNE_PortLockerBulkStagingAndWeeklyRentBurn()
        {
            var rootGo = new GameObject("WaveNELockerBulkTestRoot");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();

                var transfers = new List<string>();
                hud.InventoryModal.OnTransferCommandRequested += cmd => transfers.Add(cmd);

                var trade = new TacSimTradeAndShipState();
                hud.BindTradeState(trade);
                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": ""ceres"", ""credits_minor"": 500000, ""credits_text"": ""5,000.00cr"",
                    ""ship"": {
                        ""hull_id"": ""#999"", ""hull_name"": ""Free Trader"", ""docked"": true,
                        ""stowage"": {
                            ""vault_id"": 401, ""charter_locked"": false,
                            ""cargo_kg"": 16000, ""cargo_limit_kg"": 100000,
                            ""tank_kg"": 50000, ""tank_limit_kg"": 80000,
                            ""stores_days"": 30, ""stores_limit_days"": 120,
                            ""items"": [
                                { ""good"": ""tacsim:metal_ore"", ""label"": ""Metal Ore"", ""qty"": 10, ""movable_qty"": 10, ""unit"": ""t"", ""mass_kg"": 10000, ""volume_l"": 2500 },
                                { ""good"": ""tacsim:carbon_ore"", ""label"": ""Carbon Ore"", ""qty"": 6, ""movable_qty"": 6, ""unit"": ""t"", ""mass_kg"": 6000, ""volume_l"": 1500 }
                            ]
                        }
                    },
                    ""locker"": {
                        ""open"": true, ""venue"": ""ceres"", ""vault_id"": 502,
                        ""mass_kg"": 8000, ""mass_limit_kg"": 20000,
                        ""volume_l"": 4000, ""volume_limit_l"": 40000,
                        ""rate_minor"": 800, ""rate_text"": ""8.00cr"",
                        ""arrears_minor"": 0, ""arrears_text"": ""0.00cr"",
                        ""items"": [
                            { ""good"": ""tacsim:metals"", ""label"": ""Metal Concentrate"", ""qty"": 5, ""movable_qty"": 5, ""unit"": ""t"", ""mass_kg"": 5000, ""volume_l"": 1500 },
                            { ""good"": ""tacsim:volatiles"", ""label"": ""Volatiles"", ""qty"": 3, ""movable_qty"": 3, ""unit"": ""t"", ""mass_kg"": 3000, ""volume_l"": 2500 }
                        ]
                    }
                }"));
                hud.InventoryModal.SetOpen(true);
                hud.InventoryModal.SetLockerViewOpen(true);

                // 1. 8t locker @ 8.00cr/d -> 7d Rent ~56.00cr
                Assert.AreEqual("7d Rent: ~56.00cr", hud.InventoryModal.LockerWeeklyRentSummarySnapshot);
                StringAssert.Contains("7d Rent ~56.00cr", hud.InventoryModal.LockerSummarySnapshot);

                // 2. Locker has 12t remaining -> fits 10t Metal Ore + 2t Carbon Ore; Review B-86 paces batch transfers on server receipts
                Assert.IsTrue(hud.InventoryModal.IsLockerStowAllVisible);
                Assert.IsTrue(hud.InventoryModal.IsLockerStowAllInteractable);
                Assert.AreEqual("STOW ALL (2 · 12t) ->", hud.InventoryModal.LockerStowAllLabelSnapshot);
                Assert.IsTrue(hud.InventoryModal.TriggerLockerStowAllForTests());
                Assert.AreEqual(1, transfers.Count);
                Assert.AreEqual("@inv/move 401/metal_ore:10=502", transfers[0]);
                Assert.IsTrue(hud.InventoryModal.NotifyBatchReceiptForTests());
                CollectionAssert.Contains(transfers, "@inv/move 401/carbon_ore:2=502");
                hud.InventoryModal.NotifyBatchReceiptForTests();

                // 3. Load All fits both locker lots (5t Metals + 3t Volatiles = 8t) into hold's 84t remaining mass (receipt-paced)
                transfers.Clear();
                Assert.IsTrue(hud.InventoryModal.IsLockerLoadAllVisible);
                Assert.IsTrue(hud.InventoryModal.IsLockerLoadAllInteractable);
                Assert.AreEqual("<- LOAD ALL (2 · 8t)", hud.InventoryModal.LockerLoadAllLabelSnapshot);
                Assert.IsTrue(hud.InventoryModal.TriggerLockerLoadAllForTests());
                Assert.AreEqual(1, transfers.Count);
                Assert.AreEqual("@inv/move 502/metals:5=401", transfers[0]);
                Assert.IsTrue(hud.InventoryModal.NotifyBatchReceiptForTests());
                CollectionAssert.Contains(transfers, "@inv/move 502/volatiles:3=401");
                hud.InventoryModal.NotifyBatchReceiptForTests();

                // 4. Charter-locked hold disables Stow All with CHARTER LOCKED label
                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": ""ceres"", ""credits_minor"": 500000, ""credits_text"": ""5,000.00cr"",
                    ""ship"": {
                        ""hull_id"": ""#999"", ""hull_name"": ""Charter Trader"", ""docked"": true,
                        ""stowage"": {
                            ""vault_id"": 401, ""charter_locked"": true,
                            ""cargo_kg"": 10000, ""cargo_limit_kg"": 100000,
                            ""items"": [{ ""good"": ""tacsim:metal_ore"", ""label"": ""Metal Ore"", ""qty"": 10, ""unit"": ""t"", ""mass_kg"": 10000 }]
                        }
                    },
                    ""locker"": { ""open"": true, ""venue"": ""ceres"", ""vault_id"": 502, ""mass_kg"": 0, ""mass_limit_kg"": 20000, ""volume_l"": 0, ""volume_limit_l"": 40000, ""rate_minor"": 0, ""rate_text"": ""0.00cr"", ""items"": [] }
                }"));
                Assert.IsFalse(hud.InventoryModal.IsLockerStowAllInteractable);
                Assert.AreEqual("CHARTER LOCKED", hud.InventoryModal.LockerStowAllLabelSnapshot);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveNF_ActiveWorksOrderHoldDeliveryAndCollectAllReadyOrders()
        {
            var rootGo = new GameObject("WaveNFWorksDeliverCollectTestRoot");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();

                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);

                var trade = new TacSimTradeAndShipState();
                hud.BindTradeState(trade);
                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": ""ceres"", ""credits_minor"": 400000, ""credits_text"": ""4,000.00cr"",
                    ""ship"": {
                        ""hull_id"": ""#1001"", ""hull_name"": ""Ore Refiner"", ""docked"": true, ""port"": ""ceres_port"",
                        ""stowage"": {
                            ""cargo_kg"": 30000, ""cargo_limit_kg"": 100000,
                            ""tank_kg"": 50000, ""tank_limit_kg"": 80000,
                            ""stores_days"": 30, ""stores_limit_days"": 120,
                            ""items"": [
                                { ""good"": ""tacsim:metal_ore"", ""label"": ""Metal Ore"", ""qty"": 30, ""movable_qty"": 30, ""unit"": ""t"", ""mass_kg"": 30000 }
                            ]
                        }
                    }
                }"));

                hud.EconomyPanels.IngestTabEchoLines(TradeTerminalTab.Industry, new[]
                {
                    "The works here: 3 slots, 1 free.",
                    "  Order 14: metals x5, booked, short 50 metal_ore.",
                    "  Order 15: carbon_feedstock x2, delivered, ready to collect.",
                    "  Order 16: volatiles x1, delivered, ready to collect."
                });

                // 1. Order 14 needs 50 metal_ore and hold carries 30t -> offers partial Deliver 30/50 METAL_ORE (+works/deliver 14=metal_ore 30)
                Assert.AreEqual(3, hud.EconomyPanels.ParsedIndustryOrderCount);
                Assert.AreEqual("DELIVER 30/50 METAL_ORE", hud.EconomyPanels.FirstOrderDeliverLabelSnapshot);
                Assert.AreEqual("+works/deliver 14=metal_ore 30", hud.EconomyPanels.FirstOrderDeliverCommandSnapshot);
                Assert.IsTrue(hud.EconomyPanels.TriggerFirstOrderDeliverForTests());
                Assert.AreEqual("+works/deliver 14=metal_ore 30", emitted[emitted.Count - 1]);

                // 2. Two ready orders (15 & 16) expose Collect All Ready (2) dispatching receipt-paced +works/collect commands (Review B-86)
                emitted.Clear();
                Assert.AreEqual(2, hud.EconomyPanels.ReadyOrderCollectAllCountSnapshot);
                Assert.IsTrue(hud.EconomyPanels.TriggerCollectAllReadyOrdersForTests());
                Assert.AreEqual(1, emitted.Count);
                Assert.AreEqual("+works/collect 15", emitted[0]);
                Assert.IsTrue(hud.EconomyPanels.NotifyBatchReceiptForTests());
                CollectionAssert.Contains(emitted, "+works/collect 16");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveNG_PriceHistoryLiveBookContextAndExchangeJump()
        {
            var rootGo = new GameObject("WaveNGHistoryLiveBridgeTestRoot");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();

                var trade = new TacSimTradeAndShipState();
                hud.BindTradeState(trade);
                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": ""ceres"", ""credits_minor"": 100000, ""credits_text"": ""1,000.00cr"",
                    ""listings"": [
                        { ""id"": 701, ""side"": ""ask"", ""good"": ""tacsim:metals"", ""good_label"": ""Refined Metals"", ""vendor_name"": ""Ceres House"", ""available_qty"": 30, ""unit_price_minor"": 9000, ""price_text"": ""90.00cr"" },
                        { ""id"": 702, ""side"": ""bid"", ""good"": ""tacsim:metals"", ""good_label"": ""Refined Metals"", ""vendor_name"": ""Ceres House"", ""available_qty"": 25, ""unit_price_minor"": 8500, ""price_text"": ""85.00cr"", ""funded"": true },
                        { ""id"": 703, ""side"": ""ask"", ""good"": ""tacsim:volatiles"", ""good_label"": ""Volatiles"", ""vendor_name"": ""Ceres House"", ""available_qty"": 20, ""unit_price_minor"": 4000, ""price_text"": ""40.00cr"" }
                    ],
                    ""market_bulletins"": {
                        ""published_ic_day"": 34, ""published_ic_secs"": 2937600, ""age_ic_hours"": 1, ""cadence"": ""daily"",
                        ""by_good"": {
                            ""metals"": [
                                { ""venue"": ""ceres"", ""port_id"": ""ceres"", ""port_name"": ""Ceres Freeport"", ""best_ask_minor"": 9000, ""best_ask_text"": ""90.00cr"", ""best_ask_qty"": 30, ""best_bid_minor"": 8500, ""best_bid_text"": ""85.00cr"", ""best_bid_qty"": 25, ""is_current_port"": true },
                                { ""venue"": ""stickney"", ""port_id"": ""stickney"", ""port_name"": ""Stickney Yards"", ""best_bid_minor"": 13500, ""best_bid_text"": ""135.00cr"", ""best_bid_qty"": 80, ""is_current_port"": false }
                            ]
                        }
                    },
                    ""ship"": {
                        ""hull_id"": ""#1010"", ""hull_name"": ""Chart Trader"", ""docked"": true,
                        ""stowage"": {
                            ""cargo_kg"": 12000, ""cargo_limit_kg"": 100000,
                            ""items"": [
                                { ""good"": ""tacsim:metals"", ""label"": ""Refined Metals"", ""qty"": 12, ""unit"": ""t"", ""mass_kg"": 12000 }
                            ]
                        }
                    }
                }"));

                hud.SwitchTradeTerminalTab(TradeTerminalTab.History, autoQuery: false);
                hud.EconomyPanels.SelectHistoryGoodForTests("metals");
                hud.EconomyPanels.HistoryReply.Ask("+market/history tacsim:metals", "ceres");
                foreach (string line in new[]
                {
                    "House prices of metal concentrate here, by IC week, newest first (2):",
                    "  this IC week: ask 90.00cr, bid 85.00cr",
                    "  last IC week: ask 110.00cr, bid 105.00cr"
                }) hud.EconomyPanels.HistoryReply.Ingest(line);
                hud.EconomyPanels.IngestTabEchoLines(TradeTerminalTab.History, hud.EconomyPanels.HistoryReply.Lines);

                // 1. Live book context strip compares live ask/bid vs 24w avg (avg ask = 100cr -> -10%), shows hold valuation and best remote bid
                Assert.IsTrue(hud.EconomyPanels.IsHistoryLiveStripVisible);
                StringAssert.Contains("Ask <b>90.00cr</b>", hud.EconomyPanels.HistoryLiveSummarySnapshot);
                StringAssert.Contains("-10% vs 24w", hud.EconomyPanels.HistoryLiveSummarySnapshot);
                StringAssert.Contains("afford 11", hud.EconomyPanels.HistoryLiveSummarySnapshot);
                StringAssert.Contains("Hold: 12t", hud.EconomyPanels.HistoryLiveSummarySnapshot);
                StringAssert.Contains("~1020cr here", hud.EconomyPanels.HistoryLiveSummarySnapshot);
                StringAssert.Contains("135.00cr", hud.EconomyPanels.HistoryLiveSummarySnapshot);
                StringAssert.Contains("Stickney Yards", hud.EconomyPanels.HistoryLiveSummarySnapshot);
                StringAssert.Contains("+45cr/t", hud.EconomyPanels.HistoryLiveSummarySnapshot);
                Assert.IsTrue(hud.EconomyPanels.IsHistoryBuyJumpVisible);
                Assert.IsTrue(hud.EconomyPanels.IsHistorySellJumpVisible);
                Assert.AreEqual("SELL HELD (12t)", hud.EconomyPanels.HistorySellJumpLabelSnapshot);

                // 2. 1-click Buy jump switches to Exchange Book filtered to BuyAsks + "metals"
                Assert.IsTrue(hud.EconomyPanels.TriggerHistoryJumpToExchangeForTests(preferSellBids: false));
                Assert.AreEqual(TradeTerminalTab.Exchange, hud.ActiveTradeTab);
                Assert.AreEqual(TacSimHudController.ExchangeListingFilter.BuyAsks, hud.ActiveExchangeListingFilter);
                Assert.AreEqual("metals", hud.ActiveExchangeSearchQuery);
                Assert.AreEqual(1, hud.VisibleExchangeListingCardCount);

                // 3. 1-click Sell Held jump switches to Exchange Book filtered to SellBids + "metals"
                hud.SwitchTradeTerminalTab(TradeTerminalTab.History, autoQuery: false);
                Assert.IsTrue(hud.EconomyPanels.TriggerHistoryJumpToExchangeForTests(preferSellBids: true));
                Assert.AreEqual(TradeTerminalTab.Exchange, hud.ActiveTradeTab);
                Assert.AreEqual(TacSimHudController.ExchangeListingFilter.SellBids, hud.ActiveExchangeListingFilter);
                Assert.AreEqual("metals", hud.ActiveExchangeSearchQuery);
                Assert.AreEqual(1, hud.VisibleExchangeListingCardCount);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveNH_GroundMiningPocketPortfolioYieldFilterAndAutoFill()
        {
            var rootGo = new GameObject("WaveNHPocketPortfolioTestRoot");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();

                var surface = rootGo.AddComponent<TacSim.Surface.SurfaceMiningController>();
                hud.Overlays.BindControllers(surface, null, null);
                surface.EnterSurfaceMode();

                // Deliberately put Trace & Lean first in server order, with Rich pockets C (80m NE) and D (140m E) later
                surface.ApplySiteMapFrame(JsonNode.Parse(@"{
                    ""width"": 10, ""height"": 10, ""rows"": ["".........."", ""..........""],
                    ""site"": {
                        ""site"": ""Occator Basin"", ""family"": ""strategic"", ""addressed"": 1,
                        ""grid"": { ""x0"": 0, ""y0"": 0, ""span"": 10, ""cell_cm"": 1000 },
                        ""hold"": { ""room_t"": 80 },
                        ""rigs"": [
                            { ""slot"": 1, ""mark"": ""#1"", ""cell"": [2, 2], ""charge_pct"": 90, ""hopper"": ""0 of 6 t"", ""line"": ""Rig 1"" }
                        ],
                        ""readings"": [
                            { ""target"": ""A"", ""cell"": [1, 1], ""m"": 380, ""dir"": ""SW"", ""line"": ""A 380m SW strategic_ore trace"" },
                            { ""target"": ""B"", ""cell"": [2, 3], ""m"": 190, ""dir"": ""N"", ""line"": ""B 190m N strategic_ore lean"" },
                            { ""target"": ""E"", ""cell"": [3, 4], ""m"": 110, ""dir"": ""NW"", ""line"": ""E 110m NW strategic_ore fair"" },
                            { ""target"": ""D"", ""cell"": [5, 5], ""m"": 140, ""dir"": ""E"", ""line"": ""D 140m E strategic_ore rich"" },
                            { ""target"": ""C"", ""cell"": [4, 4], ""m"": 80, ""dir"": ""NE"", ""line"": ""C 80m NE strategic_ore rich"" }
                        ]
                    }
                }"));
                hud.Overlays.RefreshSurfaceHud();

                // 1. Portfolio summary shows exact counts by grade and picks nearest Rich pocket C (80m NE)
                Assert.AreEqual(5, surface.ReadingPortfolio.TotalCount);
                Assert.AreEqual(2, surface.ReadingPortfolio.RichCount);
                Assert.AreEqual(1, surface.ReadingPortfolio.FairCount);
                Assert.AreEqual(1, surface.ReadingPortfolio.LeanCount);
                Assert.AreEqual(1, surface.ReadingPortfolio.TraceCount);
                StringAssert.Contains("POCKETS (5): 2 Rich · 1 Fair · 1 Lean · 1 Trace · Top: C (80m NE)", hud.Overlays.SurfaceReadingPortfolioSnapshot);
                StringAssert.Contains("POCKETS (5): 2 Rich", hud.Overlays.SurfaceReadingsTextForTests);

                // 2. All mode ranks Auto-Fill Plan Rich > Fair > Lean > Trace (C,D,E,B — dropping Trace A)
                Assert.IsTrue(hud.Overlays.IsSurfaceReadingFilterVisible);
                Assert.AreEqual("ALL POCKETS (5)", hud.Overlays.SurfaceReadingFilterLabelSnapshot);
                Assert.AreEqual("AUTO-FILL (C,D,E,B)", hud.Overlays.SurfaceAutoPlanLabelSnapshot);

                // 3. Cycle filter -> Rich+ (3/5) narrows Auto-Fill Plan to C,D,E
                Assert.IsTrue(hud.Overlays.CycleSurfaceReadingFilterForTests());
                Assert.AreEqual("RICH+ (3/5)", hud.Overlays.SurfaceReadingFilterLabelSnapshot);
                StringAssert.Contains("[FILTER: RICH+ 3/5]", hud.Overlays.SurfaceReadingPortfolioSnapshot);
                Assert.AreEqual("AUTO-FILL (C,D,E)", hud.Overlays.SurfaceAutoPlanLabelSnapshot);

                // 4. Cycle filter -> Rich Only (2/5) narrows Auto-Fill Plan to ONLY rich veins C,D
                Assert.IsTrue(hud.Overlays.CycleSurfaceReadingFilterForTests());
                Assert.AreEqual("RICH (2/5)", hud.Overlays.SurfaceReadingFilterLabelSnapshot);
                StringAssert.Contains("[FILTER: RICH 2/5]", hud.Overlays.SurfaceReadingPortfolioSnapshot);
                Assert.AreEqual("AUTO-FILL (C,D)", hud.Overlays.SurfaceAutoPlanLabelSnapshot);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveNI_SpaceMiningDroneBayCapacityStandoffGuardAndReset()
        {
            var rootGo = new GameObject("WaveNIDroneBayStandoffTestRoot");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();

                var emitted = new List<string>();
                hud.Overlays.OnCommandRequested += cmd => emitted.Add(cmd);

                var space = rootGo.AddComponent<TacSim.Space.SpaceFlightController>();
                var trade = new TacSimTradeAndShipState();
                hud.BindTradeState(trade);
                hud.Overlays.BindControllers(null, null, space);
                hud.Overlays.SetHelmSeatedVisible(true);

                space.ApplyHolotankFeed(JsonNode.Parse(@"{
                    ""range_km"": 50,
                    ""contacts"": [
                        { ""id"": ""ship.1012"", ""you"": true, ""x_km"": 0, ""y_km"": 0, ""z_km"": 0 },
                        { ""id"": ""A"", ""kind"": ""rock"", ""label"": ""ROCK A (M-TYPE)"", ""spectral"": ""M-TYPE"", ""x_km"": 0.6, ""y_km"": 0, ""z_km"": 0 }
                    ]
                }"));

                // 1. 2/4 drones in flight at 600m standoff -> bulk button adapts to "2x REMAINING" and emits space:mine_drones:2 (+mine/drones A 2)
                space.ApplyCockpitFeed(JsonNode.Parse(@"{
                    ""seated"": true, ""hull_pct"": 100, ""delta_v_mps"": 500,
                    ""mining"": { ""matched_rock"": ""A"", ""active_drones"": 2 }
                }"));
                hud.Overlays.UpdateOrbitalTargetReadout("A", null, "A", null, null, 600.0, 0.2);

                Assert.AreEqual(2, hud.Overlays.OrbitalFreeDroneSlots);
                Assert.IsFalse(hud.Overlays.IsOrbitalDroneBayFull);
                Assert.IsFalse(hud.Overlays.IsOrbitalDroneStandoffBlocked);
                Assert.IsTrue(hud.Overlays.IsOrbitalStationHeldByDrones);
                StringAssert.Contains("Drones: 2/4 (Station Held)", hud.Overlays.OrbitalCollarSnapshot);
                Assert.AreEqual("2x REMAINING", hud.Overlays.OrbitalCollarFullDronesLabelSnapshot);
                Assert.IsTrue(hud.Overlays.IsOrbitalCollarFullDronesInteractable);
                Assert.IsTrue(hud.Overlays.TriggerOrbitalCollarFullDronesForTests());
                Assert.AreEqual("space:mine_drones:2", emitted[emitted.Count - 1]);
                Assert.AreEqual("+mine/drones A 2", TacSimGameCoordinator.ResolveOrbitalMiningCommand("space:mine_drones:2", "A", true, "A", out _));

                // 2. 4/4 drones in flight (Bay Full) -> disables BOTH single and bulk drone launch buttons
                space.ApplyCockpitFeed(JsonNode.Parse(@"{
                    ""seated"": true, ""hull_pct"": 100, ""delta_v_mps"": 500,
                    ""mining"": { ""matched_rock"": ""A"", ""active_drones"": 4 }
                }"));
                hud.Overlays.UpdateOrbitalTargetReadout("A", null, "A", null, null, 600.0, 0.2);

                Assert.AreEqual(0, hud.Overlays.OrbitalFreeDroneSlots);
                Assert.IsTrue(hud.Overlays.IsOrbitalDroneBayFull);
                Assert.IsFalse(hud.Overlays.IsOrbitalCollarDronesInteractable);
                Assert.IsFalse(hud.Overlays.IsOrbitalCollarFullDronesInteractable);
                Assert.AreEqual("BAY FULL (4/4)", hud.Overlays.OrbitalCollarFullDronesLabelSnapshot);
                StringAssert.Contains("Bay Full", hud.Overlays.OrbitalCollarSnapshot);

                // 3. Inside 250m standoff (180m) with 0 drones out -> blocks drone launches and offers 1-click Reset 600m Standoff (+helm/approach A)
                emitted.Clear();
                space.ApplyCockpitFeed(JsonNode.Parse(@"{
                    ""seated"": true, ""hull_pct"": 100, ""delta_v_mps"": 500,
                    ""mining"": { ""matched_rock"": ""A"", ""active_drones"": 0 }
                }"));
                hud.Overlays.UpdateOrbitalTargetReadout("A", null, "A", null, null, 180.0, 0.1);

                Assert.IsTrue(hud.Overlays.IsOrbitalDroneStandoffBlocked);
                Assert.IsFalse(hud.Overlays.IsOrbitalCollarDronesInteractable);
                Assert.IsFalse(hud.Overlays.IsOrbitalCollarFullDronesInteractable);
                Assert.AreEqual("STAND OFF <250m", hud.Overlays.OrbitalCollarFullDronesLabelSnapshot);
                StringAssert.Contains("[STAND OFF <250m — APPROACH TO RESET]", hud.Overlays.OrbitalCollarSnapshot);
                Assert.IsTrue(hud.Overlays.IsOrbitalStandoffResetVisible);
                Assert.IsTrue(hud.Overlays.IsOrbitalStandoffResetInteractable);
                Assert.IsTrue(hud.Overlays.TriggerOrbitalStandoffResetForTests());
                Assert.AreEqual("+helm/approach A", emitted[emitted.Count - 1]);

                // 4. Inside 250m standoff while 1 drone is still out -> station-hold disables Reset 600m Standoff
                space.ApplyCockpitFeed(JsonNode.Parse(@"{
                    ""seated"": true, ""hull_pct"": 100, ""delta_v_mps"": 500,
                    ""mining"": { ""matched_rock"": ""A"", ""active_drones"": 1 }
                }"));
                hud.Overlays.UpdateOrbitalTargetReadout("A", null, "A", null, null, 180.0, 0.1);
                Assert.IsTrue(hud.Overlays.IsOrbitalStandoffResetVisible);
                Assert.IsFalse(hud.Overlays.IsOrbitalStandoffResetInteractable);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveNJ_PersonalListingsCompetitiveAuditRepriceAndWithdrawAllStale()
        {
            var rootGo = new GameObject("WaveNJPersonalListingAuditTestRoot");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();

                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);

                var trade = new TacSimTradeAndShipState();
                hud.BindTradeState(trade);
                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": ""ceres"", ""credits_minor"": 250000, ""credits_text"": ""2,500.00cr"",
                    ""listings"": [
                        { ""id"": 42, ""side"": ""ask"", ""good"": ""tacsim:metals"", ""good_label"": ""Refined Metals"", ""vendor_name"": ""Me"", ""available_qty"": 10, ""unit_price_minor"": 12500, ""price_text"": ""125.00cr"", ""is_personal"": true },
                        { ""id"": 10, ""side"": ""ask"", ""good"": ""tacsim:metals"", ""good_label"": ""Refined Metals"", ""vendor_name"": ""Ceres House"", ""available_qty"": 30, ""unit_price_minor"": 11000, ""price_text"": ""110.00cr"" },
                        { ""id"": 43, ""side"": ""ask"", ""good"": ""tacsim:volatiles"", ""good_label"": ""Volatiles"", ""vendor_name"": ""Me"", ""available_qty"": 5, ""unit_price_minor"": 3500, ""price_text"": ""35.00cr"", ""is_personal"": true },
                        { ""id"": 11, ""side"": ""ask"", ""good"": ""tacsim:volatiles"", ""good_label"": ""Volatiles"", ""vendor_name"": ""Ceres House"", ""available_qty"": 40, ""unit_price_minor"": 4000, ""price_text"": ""40.00cr"" },
                        { ""id"": 44, ""side"": ""bid"", ""good"": ""tacsim:metals"", ""good_label"": ""Refined Metals"", ""vendor_name"": ""Me"", ""available_qty"": 15, ""unit_price_minor"": 8000, ""price_text"": ""80.00cr"", ""funded"": true, ""is_personal"": true },
                        { ""id"": 12, ""side"": ""bid"", ""good"": ""tacsim:metals"", ""good_label"": ""Refined Metals"", ""vendor_name"": ""Ceres House"", ""available_qty"": 50, ""unit_price_minor"": 9200, ""price_text"": ""92.00cr"", ""funded"": true }
                    ]
                }"));

                hud.EconomyPanels.IngestTabEchoLines(TradeTerminalTab.History, new[]
                {
                    "Your listings:",
                    "#42 Refined Metals — 10 × 125.00cr [ceres]",
                    "#43 Volatiles — 5 × 35.00cr [ceres]",
                    "#44 Refined Metals — wanted 15 × 80.00cr [ceres]",
                    "You hold 3 of the 10 listings a seller may."
                });

                // 1. Audit flags #42 UNDERCUT (+15.00cr vs 110.00cr), #43 TOP OF BOOK (-5.00cr vs next), #44 OUTBID (-12.00cr vs 92.00cr)
                Assert.AreEqual(3, hud.EconomyPanels.ParsedPersonalListingCount);
                Assert.AreEqual(2, hud.EconomyPanels.StalePersonalListingCountSnapshot);
                StringAssert.Contains("#42: UNDERCUT (+15.00cr vs 110.00cr)", hud.EconomyPanels.PersonalListingAuditSummarySnapshot);
                StringAssert.Contains("#43: TOP OF BOOK (-5.00cr vs next)", hud.EconomyPanels.PersonalListingAuditSummarySnapshot);
                StringAssert.Contains("#44: OUTBID (-12.00cr vs 92.00cr)", hud.EconomyPanels.PersonalListingAuditSummarySnapshot);

                // 2. Suggested undercut target (108cr = floor(110*0.99)) is shown as a non-destructive hint (Review B-58: no broken 1-click Reprice)
                Assert.AreEqual(108, hud.EconomyPanels.FirstRepriceSuggestedCrSnapshot);
                Assert.AreEqual(0, emitted.Count);

                // 3. Batch Withdraw All Stale (2) requires 2-click confirm, then receipt-paces #42 and #44 while sparing Top-of-Book #43 (Review B-86)
                emitted.Clear();
                Assert.IsTrue(hud.EconomyPanels.TriggerWithdrawAllStaleListingsForTests());
                Assert.IsTrue(hud.EconomyPanels.IsWithdrawAllStaleArmedSnapshot);
                Assert.AreEqual(0, emitted.Count);
                Assert.IsTrue(hud.EconomyPanels.TriggerWithdrawAllStaleListingsForTests());
                Assert.AreEqual(1, emitted.Count);
                Assert.AreEqual("+market/withdraw 42", emitted[0]);
                Assert.IsTrue(hud.EconomyPanels.NotifyBatchReceiptForTests());
                CollectionAssert.Contains(emitted, "+market/withdraw 44");
                CollectionAssert.DoesNotContain(emitted, "+market/withdraw 43");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveNK_SpaceMiningLaserCycleTelemetryDuplicateGuardAndDroneWing()
        {
            var rootGo = new GameObject("WaveNKLaserWingTestRoot");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();

                var emitted = new List<string>();
                hud.Overlays.OnCommandRequested += cmd => emitted.Add(cmd);

                var space = rootGo.AddComponent<TacSim.Space.SpaceFlightController>();
                var trade = new TacSimTradeAndShipState();
                hud.BindTradeState(trade);
                hud.Overlays.BindControllers(null, null, space);
                hud.Overlays.SetHelmSeatedVisible(true);

                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": """",
                    ""market_bulletins"": {
                        ""published_ic_day"": 36, ""published_ic_secs"": 3110400, ""age_ic_hours"": 1, ""cadence"": ""daily"",
                        ""by_good"": {
                            ""strategic_ore"": [
                                { ""venue"": ""stickney"", ""port_id"": ""stickney"", ""port_name"": ""Stickney Yards"", ""best_bid_minor"": 82000, ""best_bid_text"": ""820.00cr"", ""best_bid_qty"": 3, ""is_current_port"": false }
                            ]
                        }
                    }
                }"));
                space.ApplyHolotankFeed(JsonNode.Parse(@"{
                    ""range_km"": 50,
                    ""contacts"": [
                        { ""id"": ""ship.1015"", ""you"": true, ""x_km"": 0, ""y_km"": 0, ""z_km"": 0 },
                        { ""id"": ""A"", ""kind"": ""rock"", ""label"": ""ROCK A (M-TYPE)"", ""spectral"": ""M-TYPE"", ""x_km"": 0.6, ""y_km"": 0, ""z_km"": 0 }
                    ]
                }"));

                // 1. Active laser cycle (4t Strategic elements, 60s) + 2 drones in wing -> shows yield/value, wing slots, disables duplicate laser, switches primary CTA to DEPLOY DRONE
                space.ApplyCockpitFeed(JsonNode.Parse(@"{
                    ""seated"": true, ""hull_pct"": 100, ""delta_v_mps"": 500,
                    ""mining"": {
                        ""cluster"": ""ceres_ring"",
                        ""matched_rock"": ""A"",
                        ""active_drones"": 2,
                        ""drones"": [
                            { ""slot"": 1, ""rock"": ""A"", ""family"": ""Strategic elements"" },
                            { ""slot"": 2, ""rock"": ""A"", ""family"": ""Metals"" }
                        ],
                        ""laser"": { ""rock"": ""A"", ""family"": ""Strategic elements"", ""started_ic"": 12000, ""due_ic"": 12060, ""yield_t"": 4 }
                    }
                }"));
                hud.Overlays.UpdateOrbitalTargetReadout("A", null, "A", null, "A", 600.0, 0.1);

                Assert.AreEqual("Laser: 4t Strategic elements (~2460cr @ Stickney Yards) · 60s", hud.Overlays.OrbitalLaserTelemetrySnapshot);
                Assert.AreEqual("Wing: #1 A·Strategic, #2 A·Metals", hud.Overlays.OrbitalDroneWingSnapshot);
                StringAssert.Contains("Laser: 4t Strategic elements (~2460cr @ Stickney Yards) · 60s", hud.Overlays.OrbitalCollarSnapshot);
                StringAssert.Contains("Wing: #1 A·Strategic, #2 A·Metals", hud.Overlays.OrbitalCollarSnapshot);
                Assert.IsFalse(hud.Overlays.IsSpaceMiningLaserInteractable);
                Assert.AreEqual("DEPLOY DRONE", hud.Overlays.OrbitalCollarPrimaryLabel);
                Assert.IsTrue(hud.Overlays.IsOrbitalCollarPrimaryInteractable);
                hud.Overlays.TriggerOrbitalCollarPrimaryAction();
                Assert.AreEqual("space:mine_drones", emitted[emitted.Count - 1]);

                // 2. When 4/4 drones are also out while laser is cycling -> primary CTA disables cleanly as "LASER CYCLING (4t)"
                space.ApplyCockpitFeed(JsonNode.Parse(@"{
                    ""seated"": true, ""hull_pct"": 100, ""delta_v_mps"": 500,
                    ""mining"": {
                        ""cluster"": ""ceres_ring"",
                        ""matched_rock"": ""A"",
                        ""active_drones"": 4,
                        ""laser"": { ""rock"": ""A"", ""family"": ""Strategic elements"", ""started_ic"": 12000, ""due_ic"": 12060, ""yield_t"": 4 }
                    }
                }"));
                hud.Overlays.UpdateOrbitalTargetReadout("A", null, "A", null, "A", 600.0, 0.1);
                Assert.IsFalse(hud.Overlays.IsOrbitalCollarPrimaryInteractable);
                Assert.AreEqual("LASER CYCLING (4t)", hud.Overlays.OrbitalCollarPrimaryLabel);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveNL_PublicMarketDepthOrderBookLadderAndCrossPortQuery()
        {
            var rootGo = new GameObject("WaveNLPublicDepthLadderTestRoot");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();

                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);

                hud.EconomyPanels.SelectHistoryGoodForTests("metals");

                // 1. Default venue ("Here") emits +market/depth tacsim:metals; cycling to Ceres -> Stickney emits market=stickney
                hud.EconomyPanels.TriggerPublicDepthQueryForTests();
                Assert.AreEqual("+market/depth tacsim:metals", emitted[emitted.Count - 1]);
                Assert.AreEqual("ceres", hud.EconomyPanels.CycleDepthVenueForTests());
                Assert.AreEqual("stickney", hud.EconomyPanels.CycleDepthVenueForTests());
                hud.EconomyPanels.TriggerPublicDepthQueryForTests();
                Assert.AreEqual("+market/depth tacsim:metals market=stickney", emitted[emitted.Count - 1]);

                // 2. Authentic crates/mush-market +market/depth 3-line reply renders structured order-book ladder, cumulative qty, and VWAP
                hud.EconomyPanels.IngestTabEchoLines(TradeTerminalTab.History, new[]
                {
                    "tacsim:metals in stickney",
                    "  last trade: 95.00cr   band: 88.00cr..112.00cr   volume (7 d): 14200.00cr",
                    "  depth: 90.00cr×30  94.00cr×10  102.00cr×40"
                });

                Assert.IsTrue(hud.EconomyPanels.IsHistoryDepthCardVisible);
                Assert.IsTrue(hud.EconomyPanels.LatestMarketDepth.HasData);
                Assert.AreEqual("metals", hud.EconomyPanels.LatestMarketDepth.GoodCode);
                Assert.AreEqual("stickney", hud.EconomyPanels.LatestMarketDepth.Venue);
                Assert.AreEqual(3, hud.EconomyPanels.LatestMarketDepth.Levels.Count);
                Assert.AreEqual(80, hud.EconomyPanels.LatestMarketDepth.TotalDepthQty);
                // VWAP = (9000*30 + 9400*10 + 10200*40) / 80 = (270000 + 94000 + 408000) / 80 = 772000 / 80 = 9650 (96.50cr)
                Assert.AreEqual(9650L, hud.EconomyPanels.LatestMarketDepth.WeightedAvgMinor);
                Assert.AreEqual(30, hud.EconomyPanels.LatestMarketDepth.Levels[0].CumulativeQty);
                Assert.AreEqual(40, hud.EconomyPanels.LatestMarketDepth.Levels[1].CumulativeQty);
                Assert.AreEqual(80, hud.EconomyPanels.LatestMarketDepth.Levels[2].CumulativeQty);
                StringAssert.Contains("[PUBLIC DEPTH — METALS @ STICKNEY]", hud.EconomyPanels.HistoryDepthSummarySnapshot);
                StringAssert.Contains("Depth: 80 units (VWAP 96.50cr)", hud.EconomyPanels.HistoryDepthSummarySnapshot);
                StringAssert.Contains("90.00cr</b></color> ×30", hud.EconomyPanels.HistoryDepthSummarySnapshot);
                StringAssert.Contains("cum 80", hud.EconomyPanels.HistoryDepthSummarySnapshot);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveNM_HaulPostReadinessLockerGuardQuickFixAndBondEconomics()
        {
            var rootGo = new GameObject("WaveNMHaulPostReadinessTestRoot");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();
                var trade = new TacSimTradeAndShipState();
                hud.BindTradeState(trade);

                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.SwitchTradeTerminalTab(TradeTerminalTab.Jobs, autoQuery: false);

                // 1. Same-port guard: origin ceres -> destination ceres blocks Post Haul
                trade.SelectedDestinationPort = "ceres";
                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": ""ceres"", ""credits_minor"": 50000,
                    ""locker"": { ""open"": true, ""venue"": ""ceres"", ""vault_id"": 202, ""items"": [
                        { ""good"": ""volatiles"", ""label"": ""Volatiles"", ""qty"": 20, ""movable_qty"": 20, ""unit"": ""t"", ""reference_minor"": 12000 }
                    ]}
                }"));
                hud.EconomyPanels.RefreshJobsHaulReadiness(trade);
                Assert.IsTrue(hud.EconomyPanels.IsHaulReadinessStripVisible);
                Assert.AreEqual("same_port", hud.EconomyPanels.HaulReadinessBlockerKindSnapshot);
                Assert.IsFalse(hud.EconomyPanels.IsPostHaulButtonInteractable);
                StringAssert.Contains("[HAUL BLOCKED]", hud.EconomyPanels.HaulReadinessSummarySnapshot);

                // 2. No locker open -> blocks Post Haul and exposes 1-click OPEN LOCKER (+locker/open)
                trade.SelectedDestinationPort = "luna";
                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": ""ceres"", ""credits_minor"": 50000,
                    ""locker"": { ""open"": false, ""venue"": ""ceres"", ""vault_id"": 0, ""items"": [] }
                }"));
                hud.EconomyPanels.RefreshJobsHaulReadiness(trade);
                Assert.AreEqual("no_locker", hud.EconomyPanels.HaulReadinessBlockerKindSnapshot);
                Assert.AreEqual("OPEN LOCKER", hud.EconomyPanels.HaulReadinessQuickFixLabelSnapshot);
                Assert.AreEqual("+locker/open", hud.EconomyPanels.HaulReadinessQuickFixCommandSnapshot);
                Assert.IsFalse(hud.EconomyPanels.IsPostHaulButtonInteractable);
                Assert.IsTrue(hud.EconomyPanels.TriggerHaulReadinessQuickFixForTests());
                Assert.AreEqual("+locker/open", emitted[emitted.Count - 1]);

                // 3. Short locker with cargo carried in hold -> blocks Post Haul and offers 1-click STOW 6t TO LOCKER (@inv/move 101/volatiles:6=202)
                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": ""ceres"", ""credits_minor"": 50000,
                    ""ship"": {
                        ""hull_id"": ""#42"", ""hull_name"": ""Slack Water"", ""docked"": true, ""port"": ""ceres"",
                        ""stowage"": {
                            ""vault_id"": 101, ""charter_locked"": false,
                            ""items"": [ { ""good"": ""volatiles"", ""label"": ""Volatiles"", ""qty"": 10, ""movable_qty"": 10, ""unit"": ""t"", ""reference_minor"": 12000 } ]
                        }
                    },
                    ""locker"": {
                        ""open"": true, ""venue"": ""ceres"", ""vault_id"": 202,
                        ""items"": [ { ""good"": ""volatiles"", ""label"": ""Volatiles"", ""qty"": 4, ""movable_qty"": 4, ""unit"": ""t"", ""reference_minor"": 12000 } ]
                    }
                }"));
                hud.EconomyPanels.RefreshJobsHaulReadiness(trade);
                Assert.AreEqual("short_locker", hud.EconomyPanels.HaulReadinessBlockerKindSnapshot);
                Assert.AreEqual("STOW 6t TO LOCKER", hud.EconomyPanels.HaulReadinessQuickFixLabelSnapshot);
                Assert.AreEqual("@inv/move 101/volatiles:6=202", hud.EconomyPanels.HaulReadinessQuickFixCommandSnapshot);
                Assert.IsFalse(hud.EconomyPanels.IsPostHaulButtonInteractable);
                Assert.IsTrue(hud.EconomyPanels.TriggerHaulReadinessQuickFixForTests());
                Assert.AreEqual("@inv/move 101/volatiles:6=202", emitted[emitted.Count - 1]);

                // 4. Fee exceeds available balance -> blocks with short_credits
                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": ""ceres"", ""credits_minor"": 10000,
                    ""locker"": {
                        ""open"": true, ""venue"": ""ceres"", ""vault_id"": 202,
                        ""items"": [ { ""good"": ""volatiles"", ""label"": ""Volatiles"", ""qty"": 12, ""movable_qty"": 12, ""unit"": ""t"", ""reference_minor"": 12000 } ]
                    }
                }"));
                hud.EconomyPanels.RefreshJobsHaulReadiness(trade);
                Assert.AreEqual("short_credits", hud.EconomyPanels.HaulReadinessBlockerKindSnapshot);
                Assert.IsFalse(hud.EconomyPanels.IsPostHaulButtonInteractable);

                // 5. Ready state -> enables Post Haul, displays 25% Hauler Bond & destination bid proceeds net after fee
                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": ""ceres"", ""credits_minor"": 50000,
                    ""market_bulletins"": {
                        ""published_ic_day"": 42, ""published_ic_secs"": 3628800, ""age_ic_hours"": 2, ""cadence"": ""daily"",
                        ""by_good"": {
                            ""volatiles"": [
                                { ""venue"": ""luna"", ""port_id"": ""luna"", ""port_name"": ""Luna Freeport"", ""best_bid_minor"": 18000, ""best_bid_text"": ""180.00cr"", ""best_bid_qty"": 50, ""best_ask_minor"": null, ""best_ask_qty"": 0, ""is_current_port"": false }
                            ]
                        }
                    },
                    ""locker"": {
                        ""open"": true, ""venue"": ""ceres"", ""vault_id"": 202,
                        ""items"": [ { ""good"": ""volatiles"", ""label"": ""Volatiles"", ""qty"": 12, ""movable_qty"": 12, ""unit"": ""t"", ""reference_minor"": 12000 } ]
                    }
                }"));
                hud.EconomyPanels.RefreshJobsHaulReadiness(trade);
                Assert.AreEqual("ready", hud.EconomyPanels.HaulReadinessBlockerKindSnapshot);
                Assert.IsTrue(hud.EconomyPanels.IsPostHaulButtonInteractable);
                StringAssert.Contains("[HAUL READY]", hud.EconomyPanels.HaulReadinessSummarySnapshot);
                StringAssert.Contains("Fee 250cr (25.0cr/t)", hud.EconomyPanels.HaulReadinessSummarySnapshot);
                StringAssert.Contains("25% Bond ~250.00cr (Val ~1000.00cr)", hud.EconomyPanels.HaulReadinessSummarySnapshot);
                StringAssert.Contains("Luna Freeport Bid ~1800.00cr", hud.EconomyPanels.HaulReadinessSummarySnapshot);
                StringAssert.Contains("Net +1550.00cr", hud.EconomyPanels.HaulReadinessSummarySnapshot);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveNN_GroundClaimsBatchRenewAllReleaseGuardAndWorkFloorNav()
        {
            var rootGo = new GameObject("WaveNNGroundClaimsTestRoot");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();
                var trade = new TacSimTradeAndShipState();
                hud.BindTradeState(trade);

                var emitted = new List<string>();
                hud.GroundChart.OnCommandRequested += cmd => emitted.Add(cmd);

                // 1. 3 claims: 2 renew-ready (Ahuna Flank C, Occator Rim B) + 1 unworked (Kerwan Floor A, 15/40t)
                trade.IngestServerLine("Your claims (3 of 3):", 0f, out _);
                trade.IngestServerLine("  Kerwan Floor block A: term to Day 190; worked 15 of 40 t.", 0f, out _);
                trade.IngestServerLine("  Ahuna Flank block C: term to Day 196; worked 40 of 40 t.", 0f, out _);
                trade.IngestServerLine("  Occator Rim block B: term to Day 198; worked 45 of 40 t.", 0f, out _);

                hud.GroundChart.ApplyGroundFrame(JsonNode.Parse(@"{
                    ""title"": ""Ceres Surface Survey"", ""width"": 8, ""height"": 4, ""rows"": [],
                    ""ground"": {
                        ""body"": ""ceres"", ""name"": ""Ceres"", ""family"": ""carbon"", ""family_word"": ""carbon"",
                        ""families"": [""carbon""], ""ports"": [],
                        ""sites"": [
                            { ""letter"": ""A"", ""site"": ""Ahuna Flank"", ""venue"": ""ahuna"", ""tenure"": ""claimed"", ""best"": ""*"", ""best_line"": ""Rich carbon pocket"", ""passage"": ""passage 2 h 0 min, burn 4 t"" }
                        ],
                        ""lines"": []
                    }
                }"));

                // Batch RENEW ALL (2): Review B-85 2-click confirm + Review B-86 receipt-paced dispatch
                Assert.IsTrue(hud.GroundChart.IsRenewClaimButtonVisible);
                Assert.AreEqual(2, hud.GroundChart.RenewableClaimCountSnapshot);
                Assert.AreEqual("RENEW ALL (2)", hud.GroundChart.RenewClaimButtonLabelSnapshot);
                Assert.IsFalse(hud.GroundChart.TriggerRenewClaimForTests());
                Assert.IsTrue(hud.GroundChart.IsRenewClaimArmed);
                Assert.AreEqual("CONFIRM RENEW ALL (2)", hud.GroundChart.RenewClaimButtonLabelSnapshot);
                Assert.AreEqual(0, emitted.Count);
                Assert.IsTrue(hud.GroundChart.TriggerRenewClaimForTests());
                Assert.AreEqual(1, emitted.Count);
                Assert.AreEqual("+claim/renew ahuna_flank C go", emitted[0]);
                Assert.IsTrue(hud.GroundChart.NotifyBatchReceiptForTests());
                CollectionAssert.Contains(emitted, "+claim/renew occator_rim B go");

                // 1-click Work Floor navigator targets Kerwan Floor block A (-25t) using canonical venue key (`kerwan`)
                emitted.Clear();
                Assert.IsTrue(hud.GroundChart.IsWorkUnworkedClaimButtonVisible);
                Assert.IsTrue(hud.GroundChart.IsWorkUnworkedClaimButtonInteractable);
                Assert.AreEqual("WORK BLK A (-25t)", hud.GroundChart.WorkUnworkedClaimLabelSnapshot);
                Assert.IsTrue(hud.GroundChart.TriggerWorkUnworkedClaimForTests());
                CollectionAssert.Contains(emitted, "+ship/plan kerwan");

                // Review B-87: Release targets selected site (Ahuna Flank block C), names the site on the button, and emits trailing `go` after 2-click confirm
                emitted.Clear();
                Assert.IsTrue(hud.GroundChart.IsReleaseClaimButtonVisible);
                Assert.AreEqual("RELEASE Ahuna Flank BLK C", hud.GroundChart.ReleaseClaimButtonLabelSnapshot);
                Assert.IsFalse(hud.GroundChart.IsReleaseClaimArmed);
                Assert.IsFalse(hud.GroundChart.TriggerReleaseClaimForTests());
                Assert.AreEqual(0, emitted.Count);
                Assert.IsTrue(hud.GroundChart.IsReleaseClaimArmed);
                Assert.AreEqual("CONFIRM REL Ahuna Flank C", hud.GroundChart.ReleaseClaimButtonLabelSnapshot);
                Assert.IsTrue(hud.GroundChart.TriggerReleaseClaimForTests());
                Assert.AreEqual(1, emitted.Count);
                Assert.AreEqual("+claim/release ahuna_flank C go", emitted[0]);
                Assert.IsFalse(hud.GroundChart.IsReleaseClaimArmed);
                Assert.AreEqual("RELEASE Ahuna Flank BLK C", hud.GroundChart.ReleaseClaimButtonLabelSnapshot);

                // 2. Under way voyage disables WORK BLK A navigator cleanly
                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": ""ceres"",
                    ""ship"": {
                        ""hull_id"": ""#42"", ""hull_name"": ""Slack Water"", ""docked"": false,
                        ""voyage"": { ""status"": ""under_way"", ""destination"": ""stickney"", ""leg"": 1, ""legs"": 1, ""eta_ic_days"": ""1.5"" }
                    }
                }"));
                hud.GroundChart.ApplyGroundFrame(JsonNode.Parse(@"{
                    ""title"": ""Ceres Surface Survey"", ""width"": 8, ""height"": 4, ""rows"": [],
                    ""ground"": {
                        ""body"": ""ceres"", ""name"": ""Ceres"", ""family"": ""carbon"", ""family_word"": ""carbon"",
                        ""families"": [""carbon""], ""ports"": [],
                        ""sites"": [
                            { ""letter"": ""A"", ""site"": ""Ahuna Flank"", ""venue"": ""ahuna"", ""tenure"": ""claimed"", ""best"": ""*"", ""best_line"": ""Rich carbon pocket"", ""passage"": ""passage 2 h 0 min, burn 4 t"" }
                        ],
                        ""lines"": []
                    }
                }"));
                emitted.Clear();
                Assert.IsFalse(hud.GroundChart.IsWorkUnworkedClaimButtonInteractable);
                Assert.IsFalse(hud.GroundChart.TriggerWorkUnworkedClaimForTests());
                Assert.AreEqual(0, emitted.Count);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveNO_SailingOrderLegBuilderHoldFitBudgetClampAndMarginPreview()
        {
            var rootGo = new GameObject("WaveNOSailingLegBuilderTestRoot");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();
                var trade = new TacSimTradeAndShipState();
                hud.BindTradeState(trade);

                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);

                // Hydrate 20t free hold (80/100t used), 3000cr credits, Ceres metals ask @ 200cr, Stickney metals bid @ 280cr, and 12t volatiles held @ 100cr avg cost
                trade.SelectedDestinationPort = "stickney";
                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": ""ceres"", ""credits_minor"": 300000,
                    ""listings"": [
                        { ""id"": 501, ""side"": ""ask"", ""good"": ""metals"", ""good_label"": ""Refined Metals"", ""available_qty"": 50, ""unit_price_minor"": 20000, ""price_text"": ""200.00cr"", ""vendor_name"": ""Ceres House"", ""funded"": true }
                    ],
                    ""market_bulletins"": {
                        ""published_ic_day"": 44, ""published_ic_secs"": 3801600, ""age_ic_hours"": 1, ""cadence"": ""daily"",
                        ""by_good"": {
                            ""metals"": [
                                { ""venue"": ""stickney"", ""port_id"": ""stickney"", ""port_name"": ""Stickney Yards"", ""best_bid_minor"": 28000, ""best_bid_text"": ""280.00cr"", ""best_bid_qty"": 80, ""best_ask_minor"": null, ""best_ask_qty"": 0, ""is_current_port"": false }
                            ],
                            ""volatiles"": [
                                { ""venue"": ""stickney"", ""port_id"": ""stickney"", ""port_name"": ""Stickney Yards"", ""best_bid_minor"": 16000, ""best_bid_text"": ""160.00cr"", ""best_bid_qty"": 60, ""best_ask_minor"": null, ""best_ask_qty"": 0, ""is_current_port"": false }
                            ]
                        }
                    },
                    ""ship"": {
                        ""hull_id"": ""#42"", ""hull_name"": ""Slack Water"", ""docked"": true, ""port"": ""ceres"",
                        ""stowage"": {
                            ""cargo_kg"": 80000, ""cargo_limit_kg"": 100000,
                            ""cargo_l"": 96000, ""cargo_limit_l"": 120000,
                            ""tank_kg"": 50000, ""tank_limit_kg"": 80000,
                            ""stores_days"": 60, ""stores_limit_days"": 120,
                            ""items"": [
                                { ""good"": ""volatiles"", ""label"": ""Volatiles"", ""qty"": 12, ""unit"": ""t"", ""avg_cost_minor"": 10000, ""cost_source"": ""purchased"" }
                            ]
                        }
                    }
                }"));
                hud.SwitchTradeTerminalTab(TradeTerminalTab.Sailing, autoQuery: false);

                // 1. Buy 25t metals exceeds 20t hold AND 15t credit budget (3000cr / 200cr = 15t) -> warns & offers CLAMP 15
                hud.SetSailingLegDraftForTests(isBuy: true, goodSlug: "metals", qty: 25, qtyMode: "count", priceLimitMajor: 210);
                Assert.IsTrue(hud.IsSailingLegPreviewVisible);
                StringAssert.Contains("[LEG CHECK]", hud.SailingLegPreviewSummarySnapshot);
                StringAssert.Contains("Over Hold", hud.SailingLegPreviewSummarySnapshot);
                StringAssert.Contains("Short 2000.00cr", hud.SailingLegPreviewSummarySnapshot);
                StringAssert.Contains("Stickney Yards Bid 280.00cr (+80.00cr/t · Est +2000.00cr)", hud.SailingLegPreviewSummarySnapshot);
                Assert.IsTrue(hud.IsSailingLegClampVisible);
                Assert.AreEqual(15, hud.SailingLegClampQtySnapshot);
                Assert.AreEqual("CLAMP 15", hud.SailingLegClampLabelSnapshot);

                // 2. Clicking CLAMP 15 clamps quantity to 15t -> flips to [LEG FIT] and queues +ship/order buy metals 15 max=210 short=partial
                Assert.IsTrue(hud.TriggerClampSailingLegQtyForTests());
                StringAssert.Contains("[LEG FIT]", hud.SailingLegPreviewSummarySnapshot);
                StringAssert.Contains("Est 3000.00cr", hud.SailingLegPreviewSummarySnapshot);
                StringAssert.Contains("Est +1200.00cr", hud.SailingLegPreviewSummarySnapshot);
                Assert.IsFalse(hud.IsSailingLegClampVisible);
                Assert.AreEqual("+ship/order buy metals 15 max=210 short=partial", hud.SailingLegPreviewCommandSnapshot);
                emitted.Clear();
                Assert.IsTrue(hud.TriggerQueueCustomSailingLegForTests());
                Assert.AreEqual("+ship/order buy metals 15 max=210 short=partial", emitted[0]);
                Assert.AreEqual("+ship/orders", emitted[1]);

                // 3. Sell 20t volatiles exceeds 12t held -> offers CLAMP 12; clamping shows Stickney proceeds 1920.00cr (Net +720.00cr)
                hud.SetSailingLegDraftForTests(isBuy: false, goodSlug: "volatiles", qty: 20, qtyMode: "count", priceLimitMajor: 150);
                StringAssert.Contains("[LEG CHECK]", hud.SailingLegPreviewSummarySnapshot);
                StringAssert.Contains("Exceeds Hold (20/12t held)", hud.SailingLegPreviewSummarySnapshot);
                Assert.AreEqual(12, hud.SailingLegClampQtySnapshot);
                Assert.IsTrue(hud.TriggerClampSailingLegQtyForTests());
                StringAssert.Contains("[LEG FIT]", hud.SailingLegPreviewSummarySnapshot);
                StringAssert.Contains("Est 1920.00cr @ Stickney Yards (Net +720.00cr)", hud.SailingLegPreviewSummarySnapshot);
                Assert.AreEqual("+ship/order sell volatiles 12 min=150 short=partial", hud.SailingLegPreviewCommandSnapshot);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveNP_SolarMapBeltZoneFilterSyndicateRiskAndBestBeltRecommender()
        {
            var rootGo = new GameObject("WaveNPSolarMapBeltFilterTestRoot");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();
                var trade = new TacSimTradeAndShipState();
                hud.BindTradeState(trade);

                var emitted = new List<string>();
                hud.SolarMap.OnCommandRequested += cmd => emitted.Add(cmd);

                // Undocked in free-flight with 60t free hold (40/100t used) and live Stickney Strategic Ore 820cr/t + Ceres Ice Ore 220cr/t bids
                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": ""ceres"",
                    ""market_bulletins"": {
                        ""published_ic_day"": 45, ""published_ic_secs"": 3888000, ""age_ic_hours"": 1, ""cadence"": ""daily"",
                        ""by_good"": {
                            ""strategic_ore"": [
                                { ""venue"": ""stickney"", ""port_id"": ""stickney"", ""port_name"": ""Stickney Yards"", ""best_bid_minor"": 82000, ""best_bid_text"": ""820.00cr"", ""best_bid_qty"": 200, ""best_ask_minor"": null, ""best_ask_qty"": 0, ""is_current_port"": false }
                            ],
                            ""ice_ore"": [
                                { ""venue"": ""ceres"", ""port_id"": ""ceres"", ""port_name"": ""Ceres Freeport"", ""best_bid_minor"": 22000, ""best_bid_text"": ""220.00cr"", ""best_bid_qty"": 150, ""best_ask_minor"": null, ""best_ask_qty"": 0, ""is_current_port"": true }
                            ]
                        }
                    },
                    ""ship"": {
                        ""hull_id"": ""#42"", ""hull_name"": ""Slack Water"", ""docked"": false, ""port"": """",
                        ""stowage"": { ""cargo_kg"": 40000, ""cargo_limit_kg"": 100000, ""cargo_l"": 48000, ""cargo_limit_l"": 120000 }
                    }
                }"));
                hud.SolarMap.ApplyChartFrame(TacSim.Space.TacSimSolarChartFrame.FromJson(JsonNode.Parse(@"{
                    ""chart"": {
                        ""vantage"": { ""body"": ""ceres"", ""port"": """" },
                        ""bodies"": [
                            { ""id"": ""ceres"", ""label"": ""Ceres"", ""r_au"": 2.77, ""here"": true },
                            { ""id"": ""pallas"", ""label"": ""Pallas"", ""r_au"": 2.77 },
                            { ""id"": ""titan"", ""label"": ""Titan"", ""r_au"": 9.5 }
                        ],
                        ""routes"": []
                    }
                }")));

                // 1. Default All filter shows all 4 clusters, flags Pallas Inclined Belt with [SYNDICATE RISK], and recommends Kirkwood 3:1 Gap (60t free = ~49200cr)
                Assert.AreEqual(4, hud.SolarMap.VisibleClusterCountSnapshot);
                Assert.AreEqual("BELTS: ALL (4)", hud.SolarMap.ClusterZoneButtonLabelSnapshot);
                Assert.AreEqual("kirkwood_gap_3_1", hud.SolarMap.BestBeltClusterIdSnapshot);
                StringAssert.Contains("BEST BELT: Kirkwood 3:1 Gap", hud.SolarMap.BestBeltRecommendationSnapshot);
                StringAssert.Contains("~49200cr / 60t free", hud.SolarMap.BestBeltRecommendationSnapshot);
                StringAssert.Contains("[SYNDICATE RISK]", hud.SolarMap.OrbitalClustersSummarySnapshot);

                // 2. Cycling to Core filter shows only Ceres Halo (Safe Commons) and Best Belt Autopilot emits +helm/autopilot ceres_halo
                Assert.AreEqual(TacSimSolarSystemMap.OrbitalClusterZoneFilter.Core, hud.SolarMap.CycleClusterZoneFilter());
                Assert.AreEqual(1, hud.SolarMap.VisibleClusterCountSnapshot);
                Assert.AreEqual("BELTS: CORE (1)", hud.SolarMap.ClusterZoneButtonLabelSnapshot);
                Assert.AreEqual("ceres_halo", hud.SolarMap.BestBeltClusterIdSnapshot);
                StringAssert.Contains("[SAFE COMMONS]", hud.SolarMap.BestBeltRecommendationSnapshot);
                Assert.IsTrue(hud.SolarMap.TriggerBestBeltAutopilotForTests());
                Assert.AreEqual("+helm/autopilot ceres_halo", emitted[emitted.Count - 1]);

                // 3. Cycling to Frontier filter shows 3 Frontier clusters and Best Belt Autopilot emits +helm/autopilot kirkwood_gap_3_1
                Assert.AreEqual(TacSimSolarSystemMap.OrbitalClusterZoneFilter.Frontier, hud.SolarMap.CycleClusterZoneFilter());
                Assert.AreEqual(3, hud.SolarMap.VisibleClusterCountSnapshot);
                Assert.AreEqual("BELTS: FRONTIER (3)", hud.SolarMap.ClusterZoneButtonLabelSnapshot);
                Assert.AreEqual("kirkwood_gap_3_1", hud.SolarMap.BestBeltClusterIdSnapshot);
                Assert.IsTrue(hud.SolarMap.TriggerBestBeltAutopilotForTests());
                Assert.AreEqual("+helm/autopilot kirkwood_gap_3_1", emitted[emitted.Count - 1]);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveNQ_GroundChartMyClaimsSiteFilterAndPerSiteClaimBadges()
        {
            var rootGo = new GameObject("WaveNQGroundChartMyClaimsTestRoot");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();
                var trade = new TacSimTradeAndShipState();
                hud.BindTradeState(trade);

                trade.IngestServerLine("Your claims (2 of 2):", 0f, out _);
                trade.IngestServerLine("  Ahuna Flank block C: term to Day 196; worked 40 of 40 t.", 0f, out _);
                trade.IngestServerLine("  Kerwan Floor block A: term to Day 190; worked 15 of 40 t.", 0f, out _);

                hud.GroundChart.ApplyGroundFrame(JsonNode.Parse(@"{
                    ""title"": ""Ceres Surface Survey"", ""width"": 8, ""height"": 4, ""rows"": [],
                    ""ground"": {
                        ""body"": ""ceres"", ""name"": ""Ceres"", ""family"": ""carbon"", ""family_word"": ""carbon"",
                        ""families"": [""carbon""], ""ports"": [],
                        ""sites"": [
                            { ""letter"": ""A"", ""site"": ""Ahuna Flank"", ""venue"": ""ahuna"", ""tenure"": ""claimed"", ""best"": ""*"", ""best_line"": ""Rich carbon pocket"", ""passage"": ""passage 2 h 0 min, burn 4 t"" },
                            { ""letter"": ""B"", ""site"": ""Occator Crater"", ""venue"": ""occator"", ""tenure"": ""open"", ""best"": ""+"", ""best_line"": ""Fair carbon pocket"", ""passage"": ""passage 3 h 0 min, burn 5 t"" },
                            { ""letter"": ""C"", ""site"": ""Kerwan Floor"", ""venue"": ""kerwan_floor"", ""tenure"": ""claimed"", ""best"": ""-"", ""best_line"": ""Lean carbon pocket"", ""passage"": ""passage 4 h 0 min, burn 6 t"" }
                        ],
                        ""lines"": []
                    }
                }"));

                // 1. All filter shows all 3 sites, counts 2 claimed sites on MY CLAIMS (2), and annotates Ahuna Flank with [MY CLAIM: Blk C · RENEW]
                Assert.AreEqual(3, hud.GroundChart.VisibleSiteRowCountForTests);
                Assert.AreEqual(2, hud.GroundChart.ClaimedSiteCountSnapshot);
                Assert.AreEqual("MY CLAIMS (2)", hud.GroundChart.MyClaimsFilterLabelSnapshot);
                StringAssert.Contains("[MY CLAIM: Blk C · RENEW]", hud.GroundChart.FirstSiteRowLabelSnapshot);

                // 2. Selecting MyClaims filter narrows list to the 2 staked sites (excluding open Occator Crater)
                hud.GroundChart.SelectSiteFilter(GroundSiteFilter.MyClaims);
                Assert.AreEqual(GroundSiteFilter.MyClaims, hud.GroundChart.ActiveSiteFilter);
                Assert.AreEqual(2, hud.GroundChart.VisibleSiteRowCountForTests);
                StringAssert.Contains("[MY CLAIM: Blk C · RENEW]", hud.GroundChart.FirstSiteRowLabelSnapshot);

                // 3. Open filter shows only the 1 open site
                hud.GroundChart.SelectSiteFilter(GroundSiteFilter.Open);
                Assert.AreEqual(1, hud.GroundChart.VisibleSiteRowCountForTests);
                StringAssert.Contains("Occator Crater", hud.GroundChart.FirstSiteRowLabelSnapshot);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveNR_OpenBuyerQuotesAffordabilityAuditAndTwoClickBatchAccept()
        {
            var rootGo = new GameObject("WaveNROpenQuotesAuditTestRoot");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();
                var trade = new TacSimTradeAndShipState();
                hud.BindTradeState(trade);

                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);

                // 1. Balance 1500cr with two open quotes totaling 1800cr (1000cr + 800cr) -> flags Short 300.00cr and disables batch Accept All
                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": ""ceres"", ""credits_minor"": 150000
                }"));
                hud.EconomyPanels.IngestTabEchoLines(TradeTerminalTab.History, new[]
                {
                    "#701 10 × 100.00cr = 1000.00cr — open (expires in 15m)",
                    "#702 8 × 100.00cr = 800.00cr — open (expires in 12m)",
                    "#703 5 × 50.00cr = 250.00cr — expired"
                });

                Assert.AreEqual(3, hud.EconomyPanels.ParsedOpenQuoteCount);
                Assert.AreEqual(2, hud.EconomyPanels.OpenQuotesBatchCountSnapshot);
                Assert.AreEqual(180000L, hud.EconomyPanels.OpenQuotesTotalMinorSnapshot);
                StringAssert.Contains("Open Quotes (2): Total 1800.00cr · Short 300.00cr (1500.00cr avail)", hud.EconomyPanels.OpenQuotesAuditSummarySnapshot);
                Assert.IsFalse(hud.EconomyPanels.IsAcceptAllQuotesInteractable);
                Assert.AreEqual("SHORT CREDITS", hud.EconomyPanels.AcceptAllQuotesLabelSnapshot);
                Assert.IsFalse(hud.EconomyPanels.TriggerAcceptAllOpenQuotesForTests());
                Assert.AreEqual(0, emitted.Count);

                // 2. Balance 2500cr -> all affordable; 2-click armed batch Accept All arms on click 1 and emits both +market/accept commands on click 2
                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": ""ceres"", ""credits_minor"": 250000
                }"));
                hud.EconomyPanels.IngestTabEchoLines(TradeTerminalTab.History, new[]
                {
                    "#701 10 × 100.00cr = 1000.00cr — open (expires in 15m)",
                    "#702 8 × 100.00cr = 800.00cr — open (expires in 12m)"
                });

                StringAssert.Contains("Open Quotes (2): Total 1800.00cr · All Affordable (2500.00cr avail)", hud.EconomyPanels.OpenQuotesAuditSummarySnapshot);
                Assert.IsTrue(hud.EconomyPanels.IsAcceptAllQuotesInteractable);
                Assert.AreEqual("ACCEPT ALL (2)", hud.EconomyPanels.AcceptAllQuotesLabelSnapshot);
                Assert.IsFalse(hud.EconomyPanels.IsAcceptAllQuotesArmed);

                Assert.IsFalse(hud.EconomyPanels.TriggerAcceptAllOpenQuotesForTests());
                Assert.AreEqual(0, emitted.Count);
                Assert.IsTrue(hud.EconomyPanels.IsAcceptAllQuotesArmed);
                Assert.AreEqual("CONFIRM ACCEPT (2)", hud.EconomyPanels.AcceptAllQuotesLabelSnapshot);

                // Review B-86: Click 2 dispatches quote #701 immediately and holds #702 until server receipt arrives
                Assert.IsTrue(hud.EconomyPanels.TriggerAcceptAllOpenQuotesForTests());
                Assert.AreEqual(1, emitted.Count);
                Assert.AreEqual("+market/accept #701", emitted[0]);
                Assert.IsFalse(hud.EconomyPanels.IsAcceptAllQuotesArmed);
                Assert.IsTrue(hud.EconomyPanels.NotifyBatchReceiptForTests());
                Assert.AreEqual(2, emitted.Count);
                Assert.AreEqual("+market/accept #702", emitted[1]);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveNS_JobBoardBondAffordabilityHoldGuardAndTakeableFilter()
        {
            var rootGo = new GameObject("WaveNSJobBoardBondGuardTestRoot");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();
                var trade = new TacSimTradeAndShipState();
                hud.BindTradeState(trade);

                // Free hold 20t (80/100t used), balance 300cr (30000 minor), selected destination Stickney
                trade.SelectedDestinationPort = "stickney";
                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": ""ceres"", ""credits_minor"": 30000,
                    ""ship"": {
                        ""hull_id"": ""#42"", ""hull_name"": ""Slack Water"", ""docked"": true, ""port"": ""ceres"",
                        ""stowage"": { ""cargo_kg"": 80000, ""cargo_limit_kg"": 100000, ""cargo_l"": 96000, ""cargo_limit_l"": 120000 }
                    }
                }"));

                hud.EconomyPanels.IngestTabEchoLines(TradeTerminalTab.Jobs, new[]
                {
                    "Haul: 15 t structural alloy stock to Stickney Yards. Pays 600.00cr, bond 200.00cr.",
                    "  5 IC days from acceptance; posted by Yard A. Take it: +haul/accept 201",
                    "Haul: 10 t metals to Stickney Yards. Pays 900.00cr, bond 500.00cr.",
                    "  5 IC days from acceptance; posted by Yard B. Take it: +haul/accept 202",
                    "Haul: 30 t volatiles to Stickney Yards. Pays 1200.00cr, bond 150.00cr.",
                    "  5 IC days from acceptance; posted by Yard C. Take it: +haul/accept 203"
                });

                // 1. Only #201 is takeable (fits 15/20t AND 200cr bond <= 300cr -> 300% ROI); #202 is Short Bond (-200cr); #203 is Over hold (+10t short)
                Assert.AreEqual(3, hud.EconomyPanels.ParsedJobCardCount);
                Assert.AreEqual(1, hud.EconomyPanels.TakeableJobCountSnapshot);
                Assert.AreEqual(3, hud.EconomyPanels.VisibleJobCardCountSnapshot);
                StringAssert.Contains("Bond OK (300% ROI)", hud.EconomyPanels.FirstJobCardTextSnapshot);
                Assert.IsTrue(hud.EconomyPanels.FirstJobPrimaryInteractableSnapshot);
                StringAssert.Contains("Short Bond (-200.00cr)", hud.EconomyPanels.JobsCardsSummarySnapshot);
                StringAssert.Contains("Over hold (+10t short)", hud.EconomyPanels.JobsCardsSummarySnapshot);

                // 2. Enabling Takeable Only hides short-bond #202 and over-hold #203, keeping only #201
                hud.EconomyPanels.SetJobsTakeableOnlyForTests(true);
                Assert.IsTrue(hud.EconomyPanels.IsJobsTakeableOnly);
                Assert.AreEqual(1, hud.EconomyPanels.VisibleJobCardCountSnapshot);
                StringAssert.Contains("15 t structural alloy stock to Stickney Yards", hud.EconomyPanels.JobsCardsSummarySnapshot);
                StringAssert.DoesNotContain("Short Bond", hud.EconomyPanels.JobsCardsSummarySnapshot);
                StringAssert.DoesNotContain("Over hold", hud.EconomyPanels.JobsCardsSummarySnapshot);

                // 3. With only 100cr balance, even #201 becomes Short Bond -> primary Accept button disables as SHORT BOND
                hud.EconomyPanels.SetJobsTakeableOnlyForTests(false);
                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": ""ceres"", ""credits_minor"": 10000,
                    ""ship"": {
                        ""hull_id"": ""#42"", ""hull_name"": ""Slack Water"", ""docked"": true, ""port"": ""ceres"",
                        ""stowage"": { ""cargo_kg"": 80000, ""cargo_limit_kg"": 100000, ""cargo_l"": 96000, ""cargo_limit_l"": 120000 }
                    }
                }"));
                hud.EconomyPanels.IngestTabEchoLines(TradeTerminalTab.Jobs, new[]
                {
                    "Haul: 15 t structural alloy stock to Stickney Yards. Pays 600.00cr, bond 200.00cr.",
                    "  5 IC days from acceptance; posted by Yard A. Take it: +haul/accept 201"
                });
                Assert.AreEqual(0, hud.EconomyPanels.TakeableJobCountSnapshot);
                Assert.IsFalse(hud.EconomyPanels.FirstJobPrimaryInteractableSnapshot);
                Assert.AreEqual("SHORT BOND", hud.EconomyPanels.FirstJobPrimaryLabelSnapshot);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveNT_SailingPlanReorderAwaitRigsCapAndClearGuard()
        {
            var rootGo = new GameObject("WaveNT_SailingPlanTestRoot");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();
                var trade = new TacSimTradeAndShipState();
                hud.BindTradeState(trade);
                hud.OpenTradeAndSailingModal("Ceres Freeport", openSailingTab: true);

                var cmds = new List<string>();
                hud.OnCommandSubmitted += c => cmds.Add(c);

                // 1. Parser preserves server queue order & enforces inflight boundary for +ship/order move <id>=<pos>
                var lines = new List<string>
                {
                    "The Slack Water's sailing plan (DR-02), revision 7: running.",
                    "  5. buy 10t metals — at the counter, at Ceres Freeport",
                    "  3. await every rig, at most 24 IC h — pending",
                    "  4. depart stickney — pending",
                    "Next due: order 5 at Ceres Freeport"
                };
                foreach (var l in lines)
                    trade.IngestServerLine(l, 1f, out _);
                hud.SwitchTradeTerminalTab(TradeTerminalTab.Sailing, autoQuery: false);

                Assert.AreEqual(3, hud.ParsedSailingOrderCount);
                Assert.AreEqual(13, hud.SailingPlanRemainingSlots);
                Assert.IsFalse(hud.IsSailingPlanQueueFull);
                StringAssert.Contains("(3/16 legs)", hud.SailingPlanHeaderSnapshot);

                // Order #5 is inflight (pos 1): cannot move up or down
                Assert.IsFalse(hud.CanMoveSailingOrderForTests(5, moveUp: true));
                Assert.IsFalse(hud.CanMoveSailingOrderForTests(5, moveUp: false));
                // Order #3 is at pos 2 right after inflight pos 1: cannot move up ahead of inflight, CAN move down to pos 3
                Assert.IsFalse(hud.CanMoveSailingOrderForTests(3, moveUp: true));
                Assert.IsTrue(hud.CanMoveSailingOrderForTests(3, moveUp: false));
                // Order #4 is at pos 3: CAN move up to pos 2 (still after inflight pos 1), cannot move down past end
                Assert.IsTrue(hud.CanMoveSailingOrderForTests(4, moveUp: true));
                Assert.IsFalse(hud.CanMoveSailingOrderForTests(4, moveUp: false));

                Assert.IsTrue(hud.TriggerMoveSailingOrderForTests(4, moveUp: true));
                Assert.IsTrue(cmds.Contains("+ship/order move 4=2"));
                Assert.IsTrue(cmds.Contains("+ship/orders"));
                cmds.Clear();

                // 2. Mining-to-Trade Bridge: Await Rigs leg builder formats canonical +ship/order await tv ...
                Assert.AreEqual("+ship/order await tv all", TacSimEconomyParsers.FormatSailingOrderLegCommand("await"));
                Assert.AreEqual("+ship/order await tv 2 until=24h", TacSimEconomyParsers.FormatSailingOrderLegCommand("await", awaitRigSlot: 2, awaitUntilIcHours: 24));
                Assert.AreEqual("+ship/order await tv 1 until=288h", TacSimEconomyParsers.FormatSailingOrderLegCommand("await", awaitRigSlot: 1, awaitUntilIcHours: 999));

                hud.SetSailingAwaitLegForTests(rigSlot: 2, untilIcHours: 24);
                Assert.AreEqual("+ship/order await tv 2 until=24h", hud.SailingLegPreviewCommandSnapshot);
                StringAssert.Contains("Await Rig #2 parked in bay (cap 24 IC h)", hud.SailingLegPreviewSummarySnapshot);
                Assert.IsTrue(hud.IsSailingLegQueueInteractable);
                Assert.IsTrue(hud.TriggerQueueCustomSailingLegForTests());
                Assert.IsTrue(cmds.Contains("+ship/order await tv 2 until=24h"));
                cmds.Clear();

                // 3. 2-click Clear Queue safety guard: first click arms without submitting; second click clears
                Assert.IsFalse(hud.IsSailingClearArmed);
                Assert.IsFalse(hud.TriggerSailingClearQueueForTests());
                Assert.IsTrue(hud.IsSailingClearArmed);
                Assert.AreEqual("Confirm Clear?", hud.SailingClearButtonLabelSnapshot);
                Assert.AreEqual(0, cmds.Count);

                Assert.IsTrue(hud.TriggerSailingClearQueueForTests());
                Assert.IsFalse(hud.IsSailingClearArmed);
                Assert.AreEqual("Clear Queue", hud.SailingClearButtonLabelSnapshot);
                Assert.IsTrue(cmds.Contains("+ship/order clear"));
                cmds.Clear();

                // 4. Full 16/16 queue blocks queuing new legs and marks [QUEUE FULL]
                var fullLines = new List<string> { "The Slack Water's sailing plan (DR-02), revision 9: running." };
                for (int i = 1; i <= 16; i++)
                    fullLines.Add($"  {i}. stop — {(i == 1 ? "next" : "pending")}");
                foreach (var l in fullLines)
                    trade.IngestServerLine(l, 2f, out _);
                hud.SwitchTradeTerminalTab(TradeTerminalTab.Sailing, autoQuery: false);

                Assert.AreEqual(16, hud.ParsedSailingOrderCount);
                Assert.AreEqual(0, hud.SailingPlanRemainingSlots);
                Assert.IsTrue(hud.IsSailingPlanQueueFull);
                StringAssert.Contains("(16/16 legs)", hud.SailingPlanHeaderSnapshot);
                StringAssert.Contains("[QUEUE FULL]", hud.SailingPlanHeaderSnapshot);
                Assert.IsFalse(hud.IsSailingLegQueueInteractable);
                StringAssert.Contains("QUEUE FULL (16/16)", hud.SailingLegQueueButtonLabelSnapshot);
                Assert.IsFalse(hud.TriggerQueueCustomSailingLegForTests());
                Assert.AreEqual(0, cmds.Count);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveNU_IndustryOrderBillAuditBatchDeliverAndCancelGuards()
        {
            var rootGo = new GameObject("WaveNU_IndustryOrderAuditTestRoot");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();
                var trade = new TacSimTradeAndShipState();
                hud.BindTradeState(trade);

                var emitted = new List<string>();
                hud.OnCommandSubmitted += c => emitted.Add(c);

                // Hydrate 2500cr balance, local asks (metals @ 200cr, volatiles @ 100cr), and ship hold with 15 metals + 10 volatiles
                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": ""ceres"", ""credits_minor"": 250000, ""credits_text"": ""2,500.00cr"",
                    ""listings"": [
                        { ""id"": 901, ""side"": ""ask"", ""good"": ""tacsim:metals"", ""good_label"": ""Refined Metals"", ""vendor_name"": ""Ceres House"", ""available_qty"": 100, ""unit_price_minor"": 20000, ""price_text"": ""200.00cr"" },
                        { ""id"": 902, ""side"": ""ask"", ""good"": ""tacsim:volatiles"", ""good_label"": ""Volatiles"", ""vendor_name"": ""Occator"", ""available_qty"": 100, ""unit_price_minor"": 10000, ""price_text"": ""100.00cr"" }
                    ],
                    ""ship"": {
                        ""hull_id"": ""#42"", ""hull_name"": ""Slack Water"", ""docked"": true, ""port"": ""ceres"",
                        ""stowage"": {
                            ""cargo_kg"": 25000, ""cargo_limit_kg"": 100000,
                            ""cargo_l"": 20000, ""cargo_limit_l"": 120000,
                            ""items"": [
                                { ""good"": ""tacsim:metals"", ""label"": ""Refined Metals"", ""qty"": 15, ""movable_qty"": 15, ""unit"": ""t"" },
                                { ""good"": ""tacsim:volatiles"", ""label"": ""Volatiles"", ""qty"": 10, ""movable_qty"": 10, ""unit"": ""t"" }
                            ]
                        }
                    }
                }"));

                hud.EconomyPanels.IngestTabEchoLines(TradeTerminalTab.Industry, new[]
                {
                    "The works here: 3 slots, 0 free.",
                    "  Order 21: fittings x1, booked, short 20 metals, 10 volatiles.",
                    "  Order 22: metals x2, running, 6 of 10 work units.",
                    "  Order 23: metals x2, running, 5 of 10 work units."
                });

                // 1. Multi-input hold delivery: Order #21 exposes DELIVER ALL HELD (2) dispatching single atomic `=all` verb (Review B-153)
                Assert.AreEqual(3, hud.EconomyPanels.ParsedIndustryOrderCount);
                Assert.AreEqual(1, hud.EconomyPanels.FirstOrderDeliverAllCountSnapshot);
                Assert.AreEqual("DELIVER ALL HELD (2)", hud.EconomyPanels.FirstOrderDeliverLabelSnapshot);
                Assert.IsTrue(hud.EconomyPanels.TriggerFirstOrderDeliverAllForTests());
                Assert.AreEqual(1, emitted.Count);
                Assert.AreEqual("+works/deliver 21=all", emitted[0]);
                emitted.Clear();

                // 2. Live bill audit: full bill = 20*200 + 10*100 = 5000cr, hold saves 15*200 + 10*100 = 4000cr,
                //    next line (20 metals = 4000cr) exceeds 2500cr balance by 1500cr -> SHORT BILL disabled
                StringAssert.Contains("Bill ~5000.00cr", hud.EconomyPanels.IndustryOrdersSummarySnapshot);
                StringAssert.Contains("Hold saves ~4000.00cr", hud.EconomyPanels.IndustryOrdersSummarySnapshot);
                StringAssert.Contains("Short 1500.00cr", hud.EconomyPanels.IndustryOrdersSummarySnapshot);
                Assert.IsFalse(hud.EconomyPanels.FirstOrderPayBillInteractableSnapshot);
                Assert.AreEqual("SHORT BILL", hud.EconomyPanels.FirstOrderPayBillLabelSnapshot);

                // 3. Past-half cancel cutoff: Order #22 (6/10 -> 12 > 10) is locked as PAST HALF; Order #23 (5/10 -> 10 <= 10) is still cancelable
                Assert.IsTrue(hud.EconomyPanels.IsIndustryOrderCancelPastHalfForTests("22"));
                Assert.AreEqual("PAST HALF", hud.EconomyPanels.GetIndustryOrderCancelLabelForTests("22"));
                Assert.IsFalse(hud.EconomyPanels.TriggerIndustryOrderCancelForTests("22"));
                Assert.AreEqual(0, emitted.Count);

                Assert.IsFalse(hud.EconomyPanels.IsIndustryOrderCancelPastHalfForTests("23"));
                Assert.AreEqual("CANCEL", hud.EconomyPanels.GetIndustryOrderCancelLabelForTests("23"));

                // 4. 2-click armed cancel forfeit guard on Order #21: first click arms CONFIRM CANCEL?, second click submits +works/cancel 21
                Assert.IsFalse(hud.EconomyPanels.TriggerIndustryOrderCancelForTests("21"));
                Assert.AreEqual("CONFIRM CANCEL?", hud.EconomyPanels.GetIndustryOrderCancelLabelForTests("21"));
                Assert.AreEqual(0, emitted.Count);

                Assert.IsTrue(hud.EconomyPanels.TriggerIndustryOrderCancelForTests("21"));
                Assert.AreEqual(string.Empty, hud.EconomyPanels.ArmedIndustryCancelKeySnapshot);
                CollectionAssert.Contains(emitted, "+works/cancel 21");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void ReviewPR2_RealServerParserFormatsAndMarketDeskGuards()
        {
            // B-13: Real +party output with `Name (#id)` actor format + stale card clearing on omitted empty section
            var squad = new TacSimSquadAndLogState();
            squad.IngestOutput(string.Join("\n", new[]
            {
                "Parties you are in:",
                "  4 Stickney Escort — forming, led by Nadia (#10)",
                "      Nadia (#10) [Lead], Mitya (#12) [Gunner]",
                "      invited: Leila (#15)",
                "Invitations:",
                "  9 Isidis Run — from Ilse (#20) (+party/accept 9 or +party/decline 9)"
            }));
            Assert.AreEqual(1, squad.Snapshot.Parties.Count);
            Assert.AreEqual(1, squad.Snapshot.Invitations.Count);
            Assert.AreEqual("+party/kick 4 #12", TacSimSquadAndLogState.BuildPartyKickCommand("Mitya (#12)", "4"));
            Assert.AreEqual("+party/uninvite 4 #15", TacSimSquadAndLogState.BuildPartyUninviteCommand("Leila (#15)", "4"));
            Assert.AreEqual("+party/role 4 #12=Gunner", TacSimSquadAndLogState.BuildPartyRoleCommand("Mitya (#12)", "Gunner", "4"));

            // Fresh +party reply with no Invitations section clears stale invite card
            squad.IngestOutput(string.Join("\n", new[]
            {
                "Parties you are in:",
                "  4 Stickney Escort — forming, led by Nadia (#10)",
                "      Nadia (#10) [Lead], Mitya (#12) [Gunner]"
            }));
            Assert.AreEqual(1, squad.Snapshot.Parties.Count);
            Assert.AreEqual(0, squad.Snapshot.Invitations.Count);

            // Fresh +party reply with only Invitations clears stale parties
            squad.IngestOutput(string.Join("\n", new[]
            {
                "Invitations:",
                "  11 Ceres Convoy — from Ilse (#20) (+party/accept 11 or +party/decline 11)"
            }));
            Assert.AreEqual(0, squad.Snapshot.Parties.Count);
            Assert.AreEqual(1, squad.Snapshot.Invitations.Count);

            // B-15: Real +hull/box ic_stamp format `MM-DD HH:MM` (no year)
            squad.PrepareFreshBlackBoxQuery();
            squad.IngestOutput(string.Join("\n", new[]
            {
                "06-01 08:00 out · surface from the bay of Phoenix",
                "  Valkyrie · Class I · ungoverned · license active · seal 9f8e7d6c",
                "06-01 11:30 in · returned",
                "06-02 04:15 out · port from Ceres Freeport · no seal"
            }));
            Assert.AreEqual(3, squad.Snapshot.BlackBoxTrips.Count);
            Assert.AreEqual("06-01 08:00", squad.Snapshot.BlackBoxTrips[0].Timestamp);
            Assert.IsTrue(squad.Snapshot.BlackBoxTrips[0].Ungoverned);
            Assert.IsTrue(squad.Snapshot.BlackBoxTrips[2].HasNoSeal);

            // B-17: Real +law/report preview emits literal `<quote>`; client resolves it from PrepareLawReportPreview
            squad.IngestOutput(string.Join("\n", new[]
            {
                "Your receipts of private sales of restricted goods:",
                "  sale 104: bought 5 munitions at stickney"
            }));
            squad.PrepareLawReportPreview("104");
            squad.IngestOutput("Report Smuggler for that sale. You hand over the goods you bought. To file the report, type: +law/report <quote> go");
            Assert.AreEqual("104", squad.Snapshot.PendingReportPreviewQuote);
            Assert.AreEqual("+law/report 104 go", TacSimSquadAndLogState.BuildLawReportCommand(squad.Snapshot.PendingReportPreviewQuote, confirm: true));

            // B-16: Real +territory holding with comma-formatted IC date (`March 1, 2350`)
            var affairs = new TacSimWorldAffairsState();
            affairs.IngestOutput(string.Join("\n", new[]
            {
                "Territory:",
                "  Isidis Concession — Ceres Freeport (de facto since March 1, 2350, contested by Martian Republic); Martian Republic (de jure since January 1, 2348)"
            }));
            Assert.AreEqual(1, affairs.Snapshot.Territories.Count);
            Assert.AreEqual(2, affairs.Snapshot.Territories[0].Holdings.Count);
            Assert.AreEqual("de facto", affairs.Snapshot.Territories[0].Holdings[0].Kind);
            Assert.AreEqual("March 1, 2350", affairs.Snapshot.Territories[0].Holdings[0].SinceDate);
            Assert.IsTrue(affairs.Snapshot.Territories[0].IsContested);
            Assert.AreEqual("January 1, 2348", affairs.Snapshot.Territories[0].Holdings[1].SinceDate);

            // B-43: Real +recap/archive header (`Recap of ... (scene #N), archive page P — as you witnessed it:`)
            var scene = new TacSimSceneAndNpcIntelState();
            scene.IngestOutput(string.Join("\n", new[]
            {
                "Recap of Docking Bay Confrontation (scene #42), archive page 2 — as you witnessed it:",
                "  Elena Vance said, \"Hold the clamps.\""
            }));
            Assert.AreEqual(2, scene.Snapshot.RecapArchivePage);
            Assert.AreEqual(1, scene.Snapshot.RecapLines.Count);

            // B-14: Escort take command replaces `<hull>` and refuses unresolved `<...>` placeholders
            Assert.AreEqual("+escort/accept 42 with=#99", TacSimEconomyParsers.ResolveJobCommandWithHull("+escort/accept 42 with=<hull>", "#99"));
            Assert.AreEqual(string.Empty, TacSimEconomyParsers.ResolveJobCommandWithHull("+escort/accept 42 with=<hull>", string.Empty));
            Assert.AreEqual(string.Empty, TacSimEconomyParsers.ResolveJobCommandWithHull("+escort/accept 42 with=<hull>", "<bad>"));

            // B-18: Real fine in grace line containing `(about 12 real hours)`
            var debts = TacSimEconomyParsers.ParseDebtLines(new[]
            {
                "  Martian Republic: smuggling, proven by the Registry, 05-14 08:00 IC; fine #14 of 250.00cr, due; its grace runs to 06-14 08:00 IC (about 12 real hours) (+debts/pay 14)."
            }, out bool settledEmpty);
            Assert.IsFalse(settledEmpty);
            Assert.AreEqual(1, debts.Count);
            Assert.AreEqual("14", debts[0].Id);
            Assert.AreEqual("250.00cr", debts[0].AmountText);

            // B-19: Real sailing plan resume & empty/clear wording
            var plan = TacSimEconomyParsers.ParseSailingPlanLines(new[]
            {
                "The Salt Moth's sailing plan (DR-01), revision 3: paused.",
                "  1. buy 10t metals — next, at Ceres Freeport",
                "The sailing plan runs again from order 1."
            });
            Assert.AreEqual("running", plan.PlanState);

            var trade = new TacSimTradeAndShipState();
            trade.IngestServerLine("The Salt Moth's sailing plan (DR-01), revision 3: running.", 1f, out _);
            trade.IngestServerLine("  1. buy 10t metals — next, at Ceres Freeport", 2f, out _);
            Assert.Greater(trade.SailingPlanMetaLines.Count, 0);
            trade.IngestServerLine("No sailing plan is filed for the Salt Moth.", 3f, out _);
            Assert.AreEqual(0, trade.SailingPlanMetaLines.Count);

            // B-20: Other sellers' +market/list rows without "Your listings:" header are ignored, and non-row lines end the section
            var desk = TacSimEconomyParsers.ParsePersonalMarketLines(new[]
            {
                "#901 Refined Metals — 50 × 210.00cr [ceres] at OtherVendor",
                "Your listings:",
                "#301 Volatiles — 8 × 95.00cr [ceres] at Captain",
                "You hold 1 of the 12 listings a seller may.",
                "#902 Refined Metals — 40 × 205.00cr [ceres] at OtherVendor"
            });
            Assert.AreEqual(1, desk.Listings.Count);
            Assert.AreEqual("301", desk.Listings[0].ListingId);

            // B-42: +sortie/crew lines must not clobber a +bay hull header
            var bay = TacSimEconomyParsers.ParseBayLines(new[]
            {
                "Salt Moth (#99) stands in a workshop.",
                "  Condition: operational.",
                "    hull_front damaged 40/100",
                "Salt Moth (#99) — crew slot 1: Pilot"
            });
            Assert.IsTrue(bay.HasReport);
            Assert.AreEqual("Salt Moth", bay.HullName);
            Assert.AreEqual("#99", bay.HullRef);
            StringAssert.Contains("workshop", bay.FacilitySummary);
            Assert.AreEqual(1, bay.Sections.Count);
        }

        [Test]
        public void ReviewLQNR_PR1_ServerAuthenticTradePortP1Guards()
        {
            // B-58: +market/post rejects bare goods slugs, accepts 16-hex lot IDs and #hull refs, and parses server usage replies
            Assert.IsFalse(TacSimEconomyParsers.IsValidPersonalPostTarget("metals"));
            Assert.IsFalse(TacSimEconomyParsers.IsValidPersonalPostTarget("industrial_parts"));
            Assert.AreEqual(string.Empty, TacSimEconomyParsers.FormatPersonalPostCommand("metals", 240m, 7));
            Assert.IsTrue(TacSimEconomyParsers.IsValidPersonalPostTarget("lot#0123456789abcdef"));
            Assert.IsTrue(TacSimEconomyParsers.IsValidPersonalPostTarget("0123456789abcdef"));
            Assert.IsTrue(TacSimEconomyParsers.IsValidPersonalPostTarget("#42"));
            Assert.AreEqual(
                "+market/post lot#0123456789abcdef price=24000 days=7",
                TacSimEconomyParsers.FormatPersonalPostCommand("lot#0123456789abcdef", 240m, 7));
            var usageDesk = TacSimEconomyParsers.ParsePersonalMarketLines(new[]
            {
                "Usage: +market/post <lot|#object> price=<minor> [days=<N>] [to=<who>]"
            });
            StringAssert.Contains("Usage: +market/post", usageDesk.Notice);

            // B-63: Outbound arbitrage requires a live bulletin bid (no hardcoded fallbacks) and caps qty at bid_qty
            var tradeNoBulletin = new TacSimTradeAndShipState();
            tradeNoBulletin.ApplyPortTradeFeed(JsonNode.Parse(@"{
                ""enabled"": true, ""venue"": ""ceres"", ""credits_minor"": 5000000, ""credits_text"": ""50,000.00cr"",
                ""listings"": [
                    { ""id"": 701, ""side"": ""ask"", ""good"": ""tacsim:strategic_ore"", ""good_label"": ""strategic ore, run-of-mine"", ""vendor_name"": ""Exchange"", ""available_qty"": 50, ""unit_price_minor"": 50000, ""price_text"": ""500.00cr"" }
                ],
                ""ship"": { ""hull_id"": ""#901"", ""hull_name"": ""Dray"", ""docked"": true, ""stowage"": { ""cargo_kg"": 0, ""cargo_limit_kg"": 100000 } }
            }"));
            Assert.IsFalse(tradeNoBulletin.TryFindBestOutboundArbitrageForPort("stickney", out _));

            var tradeSmallBid = new TacSimTradeAndShipState();
            tradeSmallBid.ApplyPortTradeFeed(JsonNode.Parse(@"{
                ""enabled"": true, ""venue"": ""ceres"", ""credits_minor"": 5000000, ""credits_text"": ""50,000.00cr"",
                ""listings"": [
                    { ""id"": 701, ""side"": ""ask"", ""good"": ""tacsim:strategic_ore"", ""good_label"": ""strategic ore, run-of-mine"", ""vendor_name"": ""Exchange"", ""available_qty"": 50, ""unit_price_minor"": 50000, ""price_text"": ""500.00cr"" }
                ],
                ""market_bulletins"": {
                    ""by_good"": {
                        ""strategic_ore"": [
                            { ""venue"": ""stickney"", ""port_id"": ""stickney"", ""port_name"": ""Stickney Yards"", ""best_bid_minor"": 70000, ""best_bid_qty"": 12, ""is_current_port"": false }
                        ]
                    }
                },
                ""ship"": { ""hull_id"": ""#901"", ""hull_name"": ""Dray"", ""docked"": true, ""stowage"": { ""cargo_kg"": 0, ""cargo_limit_kg"": 100000 } }
            }"));
            Assert.IsTrue(tradeSmallBid.TryFindBestOutboundArbitrageForPort("stickney", out var cappedArb));
            Assert.AreEqual(12, cappedArb.LoadableQty);
            Assert.AreEqual(12, cappedArb.DestBidQty);
            Assert.AreEqual(600000L, cappedArb.TotalCostMinor);
            Assert.AreEqual("+market/buy #701=12 go max=600000", cappedArb.AtomicBuyCommand);

            // B-64: Standing orders reject parts/kits, and Round-Trip button is disabled when best loop starts at another port
            Assert.AreEqual(0, TacSimEconomyParsers.BuildArbitrageLoopCommands("tacsim.part.weapon.cannon_105", 2, 10000, "stickney", 20000).Count);
            Assert.AreEqual(0, TacSimEconomyParsers.BuildArbitrageLoopCommands("tacsim.hull_kit.dray", 1, 100000, "stickney", 200000).Count);
            var rootGo = new GameObject("ReviewB64Root");
            TacSimFeatureSwitches.SetTradeLoopsForTests(true);
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += c => emitted.Add(c);
                var rtTrade = new TacSimTradeAndShipState();
                hud.BindTradeState(rtTrade);
                rtTrade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": ""ceres"", ""port_name"": ""Ceres Freeport"",
                    ""market_bulletins"": {
                        ""by_good"": {
                            ""metals"": [
                                { ""venue"": ""luna"", ""port_id"": ""luna"", ""port_name"": ""Aitken Highport"", ""best_ask_minor"": 10000, ""best_ask_qty"": 30, ""is_current_port"": false },
                                { ""venue"": ""stickney"", ""port_id"": ""stickney"", ""port_name"": ""Stickney Yards"", ""best_bid_minor"": 25000, ""best_bid_qty"": 30, ""is_current_port"": false }
                            ],
                            ""industrial_parts"": [
                                { ""venue"": ""stickney"", ""port_id"": ""stickney"", ""port_name"": ""Stickney Yards"", ""best_ask_minor"": 20000, ""best_ask_qty"": 20, ""is_current_port"": false },
                                { ""venue"": ""luna"", ""port_id"": ""luna"", ""port_name"": ""Aitken Highport"", ""best_bid_minor"": 38000, ""best_bid_qty"": 20, ""is_current_port"": false }
                            ]
                        }
                    },
                    ""ship"": { ""hull_id"": ""#902"", ""hull_name"": ""Dray"", ""docked"": true, ""stowage"": { ""cargo_kg"": 0, ""cargo_limit_kg"": 100000 } }
                }"));
                hud.OpenTradeAndSailingModal("CERES EXCHANGE", openSailingTab: false);
                hud.SelectExchangeListingFilter(TacSimHudController.ExchangeListingFilter.Spreads);
                Assert.IsTrue(hud.IsBulletinRoundTripVisible);
                Assert.IsFalse(hud.IsBulletinRoundTripInteractable);
                StringAssert.Contains("STARTS AT", hud.BulletinRoundTripButtonLabelSnapshot);
                Assert.IsFalse(hud.TriggerQueueBulletinRoundTripForTests());
                Assert.AreEqual(0, emitted.Count);
            }
            finally
            {
                TacSimFeatureSwitches.SetTradeLoopsForTests(false);
                UnityEngine.Object.DestroyImmediate(rootGo);
            }

            // B-65: Real server +ship/orders rows (`buy {label}, {qty} t` and `depart for {venue_name} now`) compute sailing plan P/L
            var pnlTrade = new TacSimTradeAndShipState();
            pnlTrade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                ""enabled"": true, ""venue"": ""ceres"",
                ""market_bulletins"": {
                    ""by_good"": {
                        ""metals"": [
                            { ""venue"": ""ceres"", ""port_id"": ""ceres"", ""port_name"": ""Ceres Freeport"", ""best_ask_minor"": 18000, ""best_ask_qty"": 50, ""is_current_port"": true },
                            { ""venue"": ""stickney"", ""port_id"": ""stickney"", ""port_name"": ""Stickney Yards"", ""best_bid_minor"": 29000, ""best_bid_qty"": 50, ""is_current_port"": false }
                        ],
                        ""industrial_parts"": [
                            { ""venue"": ""stickney"", ""port_id"": ""stickney"", ""port_name"": ""Stickney Yards"", ""best_ask_minor"": 30000, ""best_ask_qty"": 20, ""is_current_port"": false },
                            { ""venue"": ""ceres"", ""port_id"": ""ceres"", ""port_name"": ""Ceres Freeport"", ""best_bid_minor"": 42000, ""best_bid_qty"": 20, ""is_current_port"": true }
                        ]
                    }
                }
            }"));
            var realOrderLegs = new List<TacSimTradeAndShipState.SailingOrderLegInput>
            {
                new TacSimTradeAndShipState.SailingOrderLegInput { Summary = "buy metal concentrate, 20 t, not over 200.00cr/t" },
                new TacSimTradeAndShipState.SailingOrderLegInput { Summary = "depart for Stickney Yards now" },
                new TacSimTradeAndShipState.SailingOrderLegInput { Summary = "sell metal concentrate, all, not under 250.00cr/t" },
                new TacSimTradeAndShipState.SailingOrderLegInput { Summary = "buy yard fittings, crated, 10 t" },
                new TacSimTradeAndShipState.SailingOrderLegInput { Summary = "depart for Ceres Freeport daily at 08:00 UTC" },
                new TacSimTradeAndShipState.SailingOrderLegInput { Summary = "sell yard fittings, crated, all" }
            };
            Assert.IsTrue(pnlTrade.TryEvaluateSailingPlanPnl(realOrderLegs, out var planPnl));
            Assert.AreEqual(2, planPnl.BuyLegs);
            Assert.AreEqual(2, planPnl.SellLegs);
            Assert.AreEqual(2, planPnl.DepartLegs);
            Assert.AreEqual(660000L, planPnl.EstBuyOutlayMinor);
            Assert.AreEqual(1000000L, planPnl.EstSellRevenueMinor);
            Assert.AreEqual(340000L, planPnl.EstNetMarginMinor);
            Assert.AreEqual("ceres", TacSimTradeAndShipState.ResolveSailingPlanTerminalPortId(realOrderLegs, "ceres"));

            // B-66: Real server haul subjects (`carry {qty} {label} to {venue_name}`) convert unit counts to mass tonnes and recognize all 6 real ports
            var jobCards = TacSimEconomyParsers.ParseJobBoardLines(new[]
            {
                "Haul: carry 500 voyage provisions to Voltaire Anchorage (duty 5%). Pays 1,200.00cr, bond 400.00cr.",
                "  3d left; posted by Station. Take it: +haul/accept 11",
                "Haul: carry 10 yard fittings, crated to Aitken Highport [OP]. Pays 3,000.00cr, bond 900.00cr.",
                "  5d left; posted by Guild. Take it: +haul/accept 12",
                "Haul: carry 15 metal concentrate to Ligeia Terminal. Pays 4,500.00cr.",
                "  8d left; posted by Factor. Take it: +haul/accept 13"
            });
            Assert.AreEqual(3, jobCards.Count);
            var rankedJobs = TacSimEconomyParsers.EvaluateAndRankJobCards(
                jobCards,
                selectedDestPort: "deimos",
                bestCargoDestPort: string.Empty,
                freeHoldTonnes: 12,
                hasHoldCapacity: true,
                availCreditsMinor: 100000L,
                out string synSummary);
            Assert.AreEqual(3, rankedJobs.Count);
            // Voltaire Anchorage (`deimos`) card ranks first via route synergy; 500 provisions * 4kg = 2000kg = 2t -> 600cr/t, fits 12t hold!
            Assert.AreEqual("deimos", rankedJobs[0].Economics.DestinationPortId);
            Assert.IsTrue(rankedJobs[0].Economics.IsRouteSynergy);
            Assert.AreEqual(2, rankedJobs[0].Economics.HaulTonnes);
            Assert.AreEqual(600, rankedJobs[0].Economics.PayPerTonneCr);
            Assert.IsTrue(rankedJobs[0].Economics.FitsHold);
            StringAssert.Contains("Voltaire Anchorage", synSummary);

            // Aitken Highport (`luna`) = 10t -> fits 12t hold; Ligeia Terminal (`titan`) = 15t -> over 12t hold
            var lunaCard = rankedJobs.Find(r => r.Economics.DestinationPortId == "luna");
            var titanCard = rankedJobs.Find(r => r.Economics.DestinationPortId == "titan");
            Assert.IsNotNull(lunaCard);
            Assert.AreEqual(10, lunaCard.Economics.HaulTonnes);
            Assert.IsTrue(lunaCard.Economics.FitsHold);
            Assert.IsNotNull(titanCard);
            Assert.AreEqual(15, titanCard.Economics.HaulTonnes);
            Assert.IsFalse(titanCard.Economics.FitsHold);
            Assert.AreEqual(3, titanCard.Economics.HoldDeficitTonnes);
        }

        [Test]
        public void ReviewT11_TradeTwinParityFixture_MatchesWebHelperOutputs()
        {
            string FindParityFixture(string fileName)
            {
                foreach (string start in new[] { UnityEngine.Application.dataPath, System.Environment.CurrentDirectory, System.AppContext.BaseDirectory })
                {
                    if (string.IsNullOrEmpty(start)) continue;
                    var dir = new System.IO.DirectoryInfo(start);
                    for (int i = 0; i < 8 && dir != null; i++, dir = dir.Parent)
                    {
                        string cand = System.IO.Path.Combine(dir.FullName, "web", "src", "lib", "fixtures", fileName);
                        if (System.IO.File.Exists(cand)) return cand;
                    }
                }
                return null;
            }

            string fixturePath = FindParityFixture("trade_twin_parity.json");
            Assert.IsNotNull(fixturePath, "Expected shared T-11 parity fixture web/src/lib/fixtures/trade_twin_parity.json");
            var fx = JsonNode.Parse(System.IO.File.ReadAllText(fixturePath));

            // 1. .50 midpoint rounding parity (B-88, B-79)
            var r = fx["rounding_half_up"];
            var roundState = new TacSimTradeAndShipState();
            roundState.ApplyPortTradeFeed(JsonNode.Parse($@"{{
                ""enabled"": true, ""venue"": ""{r.Str("venue", "ceres")}"",
                ""listings"": [
                    {{ ""id"": 501, ""side"": ""ask"", ""good"": ""{r.Str("good", "metals")}"", ""good_label"": ""Metals"", ""available_qty"": 50, ""unit_price_minor"": {r.Long("best_ask_minor", 0)}, ""price_text"": ""102.50cr"", ""funded"": true }},
                    {{ ""id"": 502, ""side"": ""bid"", ""good"": ""{r.Str("good", "metals")}"", ""good_label"": ""Metals"", ""available_qty"": 50, ""unit_price_minor"": {r.Long("best_bid_minor", 0)}, ""price_text"": ""98.50cr"", ""funded"": true }}
                ],
                ""ship"": {{
                    ""hull_id"": ""#901"", ""hull_name"": ""Dray"", ""docked"": true,
                    ""stowage"": {{
                        ""vault_id"": 101, ""charter_locked"": false,
                        ""cargo_kg"": {r.Int("hold_qty", 10) * 1000}, ""cargo_limit_kg"": 100000,
                        ""items"": [
                            {{ ""good"": ""{r.Str("good", "metals")}"", ""label"": ""Metals"", ""qty"": {r.Int("hold_qty", 10)}, ""unit"": ""t"", ""reference_minor"": 20000 }}
                        ]
                    }}
                }}
            }}"));
            Assert.IsTrue(roundState.TryEvaluatePersonalPostPricing(r.Str("good", "metals"), (decimal)r.Double("draft_price_cr", 0), out var postHint));
            Assert.AreEqual(r.Int("expected_match_ask_cr", 0), postHint.MatchAskCr);
            Assert.AreEqual(r.Int("expected_undercut_ask_cr", 0), postHint.UndercutAskCr);
            Assert.AreEqual(r.Int("expected_match_bid_cr", 0), postHint.MatchBidCr);
            Assert.AreEqual(r.Str("expected_competitiveness_kind", string.Empty), postHint.CompetitivenessKind);
            StringAssert.DoesNotContain("Instant fill", postHint.CompetitivenessText);
            StringAssert.Contains("sell into bid", postHint.CompetitivenessText);
            Assert.AreEqual(r.Long("expected_est_hold_proceeds_minor", 0), postHint.EstHoldProceedsMinor);

            Assert.IsTrue(roundState.TryEvaluatePersonalListingAudit(
                r.Str("audit_listing_id", "#901"), false, "Metals", r.Str("audit_my_price_text", "110.00cr"), r.Str("venue", "ceres"), out var audit));
            Assert.AreEqual(r.Str("expected_audit_status_kind", string.Empty), audit.StatusKind);
            Assert.AreEqual(r.Int("expected_audit_suggested_reprice_cr", 0), audit.SuggestedRepriceCr);

            var basisState = new TacSimTradeAndShipState();
            basisState.ApplyPortTradeFeed(JsonNode.Parse(@"{
                ""enabled"": true, ""venue"": ""ceres"",
                ""ship"": {
                    ""hull_id"": ""#902"", ""hull_name"": ""Dray"", ""docked"": true,
                    ""stowage"": {
                        ""cargo_kg"": 2000, ""cargo_limit_kg"": 100000,
                        ""items"": [
                            { ""good"": ""metals"", ""label"": ""Metals"", ""qty"": 1, ""unit"": ""t"", ""avg_cost_minor"": 10000, ""total_cost_minor"": 10000, ""cost_source"": ""purchased"" },
                            { ""good"": ""metals"", ""label"": ""Metals"", ""qty"": 1, ""unit"": ""t"", ""avg_cost_minor"": 10001, ""total_cost_minor"": 10001, ""cost_source"": ""purchased"" }
                        ]
                    }
                }
            }"));
            Assert.IsTrue(basisState.TryGetHoldCostBasis("metals", out long avgCost, out _, out int basisQty));
            Assert.AreEqual(2, basisQty);
            Assert.AreEqual(r.Long("expected_avg_cost_minor", 0), avgCost);

            // 2. Mixed cost basis + bid_qty cap + Co-op charter deduction (B-89, B-80, B-78, B-139)
            var m = fx["mixed_cost_basis_and_bid_qty_cap"];
            string BuildMixedFeed(bool charterLocked) => $@"{{
                ""enabled"": true, ""venue"": ""ceres"",
                ""market_bulletins"": {{
                    ""by_good"": {{
                        ""{m.Str("good", "metals")}"": [
                            {{ ""venue"": ""{m.Str("dest_port", "stickney")}"", ""port_id"": ""{m.Str("dest_port", "stickney")}"", ""port_name"": ""Stickney Yards"", ""best_bid_minor"": {m.Long("bid_minor", 0)}, ""best_bid_qty"": {m.Int("bid_qty", 0)}, ""is_current_port"": false }}
                        ]
                    }}
                }},
                ""ship"": {{
                    ""hull_id"": ""#903"", ""hull_name"": ""Dray"", ""docked"": true,
                    ""stowage"": {{
                        ""vault_id"": 101, ""charter_locked"": {(charterLocked ? "true" : "false")},
                        ""cargo_kg"": 20000, ""cargo_limit_kg"": 100000,
                        ""items"": [
                            {{ ""good"": ""{m.Str("good", "metals")}"", ""label"": ""Metals"", ""qty"": {m.Int("costed_qty", 0)}, ""unit"": ""t"", ""reference_minor"": {m.Long("reference_minor", 0)}, ""avg_cost_minor"": {m.Long("costed_avg_minor", 0)}, ""total_cost_minor"": {m.Long("costed_avg_minor", 0) * m.Int("costed_qty", 0)}, ""cost_source"": ""purchased"" }},
                            {{ ""good"": ""{m.Str("good", "metals")}"", ""label"": ""Metals"", ""qty"": {m.Int("uncosted_qty", 0)}, ""unit"": ""t"", ""reference_minor"": {m.Long("reference_minor", 0)}, ""cost_source"": ""unknown"" }}
                        ]
                    }}
                }}
            }}";

            var uncharteredState = new TacSimTradeAndShipState();
            uncharteredState.ApplyPortTradeFeed(JsonNode.Parse(BuildMixedFeed(false)));
            Assert.IsTrue(uncharteredState.TryEstimateDestinationCargoNetPnl(m.Str("dest_port", "stickney"), out var unchartered));
            Assert.AreEqual(m["expected_unchartered"].Int("total_tonnes", 0), unchartered.Payout.TotalTonnes);
            Assert.AreEqual(m["expected_unchartered"].Long("est_gross_minor", 0), unchartered.Payout.EstimatedGrossMinor);
            Assert.AreEqual(m["expected_unchartered"].Long("matched_cost_basis_minor", 0), unchartered.MatchedCostBasisMinor);
            Assert.AreEqual(m["expected_unchartered"].Long("net_pnl_minor", 0), unchartered.NetPnlMinor);

            var charteredState = new TacSimTradeAndShipState();
            charteredState.ApplyPortTradeFeed(JsonNode.Parse(BuildMixedFeed(true)));
            Assert.IsTrue(charteredState.TryEstimateDestinationCargoNetPnl(m.Str("dest_port", "stickney"), out var chartered));
            Assert.AreEqual(m["expected_chartered"].Int("total_tonnes", 0), chartered.Payout.TotalTonnes);
            Assert.AreEqual(m["expected_chartered"].Long("est_gross_minor", 0), chartered.Payout.EstimatedGrossMinor);
            Assert.AreEqual(m["expected_chartered"].Long("matched_cost_basis_minor", 0), chartered.MatchedCostBasisMinor);
            Assert.AreEqual(m["expected_chartered"].Long("net_pnl_minor", 0), chartered.NetPnlMinor);

            // 3. Server sale proceeds breakdown cases (B-78, B-83)
            var proceedsArr = fx["sale_proceeds_cases"].AsArray();
            for (int i = 0; i < proceedsArr.Count; i++)
            {
                var c = proceedsArr[i];
                string cname = c.Str("name", $"case_{i}");
                var res = TacSimTradeAndShipState.ComputeSaleNetProceeds(
                    c.Long("unit_price_minor", 0),
                    c.Int("quantity", 0),
                    referenceMinor: c.Long("reference_minor", 0),
                    charterLocked: c.Bool("charter_locked", false),
                    isPersonal: c.Bool("is_personal", false),
                    importDutyPermille: c.Int("import_duty_permille", 0));
                Assert.AreEqual(c.Long("expected_gross_minor", 0), res.GrossMinor, cname);
                Assert.AreEqual(c.Long("expected_coop_share_minor", 0), res.CoopShareMinor, cname);
                Assert.AreEqual(c.Long("expected_venue_cut_minor", 0), res.VenueCutMinor, cname);
                Assert.AreEqual(c.Long("expected_venue_levy_minor", 0), res.VenueLevyMinor, cname);
                Assert.AreEqual(c.Long("expected_import_duty_minor", 0), res.ImportDutyMinor, cname);
                Assert.AreEqual(c.Long("expected_net_proceeds_minor", 0), res.NetProceedsMinor, cname);
            }

            // 4. Exact recipes-v2.json refining cases (B-81)
            var refineState = new TacSimTradeAndShipState();
            var refArr = fx["refining_cases"].AsArray();
            for (int i = 0; i < refArr.Count; i++)
            {
                var c = refArr[i];
                bool ok = refineState.TryEvaluateCargoRefiningOpportunity(c.Str("good", string.Empty), c.Int("qty", 0), out var opp);
                Assert.AreEqual(c.Bool("supported", false), ok, c.Str("good", string.Empty));
                if (ok)
                {
                    Assert.AreEqual(c.Str("output", string.Empty), opp.OutputSlug);
                    Assert.AreEqual(c.Int("ratio_in", 0), opp.RatioIn);
                    Assert.AreEqual(c.Int("ratio_out", 0), opp.RatioOut);
                    Assert.AreEqual(c.Int("convertible_in", 0), opp.ConvertibleInputQty);
                    Assert.AreEqual(c.Int("refined_out", 0), opp.RefinedOutputQty);
                    Assert.AreEqual(c.Int("needs_more", 0), opp.NeedsMoreForLot);
                }
            }

            // 5. Haul Port Locker 20 t capacity guard (B-82)
            var haulArr = fx["haul_locker_cap_cases"].AsArray();
            for (int i = 0; i < haulArr.Count; i++)
            {
                var c = haulArr[i];
                string cname = c.Str("name", $"haul_{i}");
                var hs = new TacSimTradeAndShipState();
                hs.ApplyPortTradeFeed(JsonNode.Parse($@"{{
                    ""enabled"": true, ""venue"": ""ceres"", ""credits_minor"": 500000,
                    ""ship"": {{
                        ""hull_id"": ""#904"", ""hull_name"": ""Dray"", ""docked"": true,
                        ""stowage"": {{
                            ""vault_id"": 101, ""charter_locked"": false,
                            ""cargo_kg"": {c.Int("hold_qty", 0) * 1000}, ""cargo_limit_kg"": 100000,
                            ""items"": [ {{ ""good"": ""metals"", ""label"": ""Metals"", ""qty"": {c.Int("hold_qty", 0)}, ""movable_qty"": {c.Int("hold_qty", 0)}, ""unit"": ""t"" }} ]
                        }}
                    }},
                    ""locker"": {{
                        ""open"": true, ""venue"": ""ceres"", ""vault_id"": 202,
                        ""mass_kg"": {c.Long("locker_used_kg", 0)}, ""mass_limit_kg"": {c.Long("locker_limit_kg", 20000)},
                        ""volume_l"": 0, ""volume_limit_l"": 40000, ""items"": []
                    }}
                }}"));
                Assert.IsTrue(hs.TryEvaluateHaulPostReadiness(c.Int("haul_qty", 0), "metals", "stickney", 500, out var hr), cname);
                Assert.AreEqual(c.Bool("expected_ready", false), hr.IsReady, cname);
                Assert.AreEqual(c.Str("expected_blocker_kind", string.Empty), hr.BlockerKind, cname);
                if (c.Bool("expected_quick_fix_empty", false))
                    Assert.IsTrue(string.IsNullOrEmpty(hr.QuickFixCommand), cname);
                else
                    Assert.AreEqual(c.Str("expected_quick_fix_command", string.Empty), hr.QuickFixCommand, cname);
            }

            // 6. Server proceeds.rs vs import_duty.rs reference price precedence (B-198)
            var refPrecArr = fx["reference_price_precedence_cases"].AsArray();
            for (int i = 0; i < refPrecArr.Count; i++)
            {
                var c = refPrecArr[i];
                string cname = c.Str("name", $"ref_{i}");
                string good = c.Str("good", string.Empty);
                var rs = new TacSimTradeAndShipState();
                rs.ApplyPortTradeFeed(JsonNode.Parse($@"{{
                    ""enabled"": true, ""venue"": ""ceres"",
                    ""goods"": [
                        {{ ""id"": ""{good}"", ""label"": ""{good}"", ""category"": ""ore"", ""unit"": ""t"", ""stowage"": ""stow.ore"", ""mass_kg_per_unit"": 1000, ""volume_l_per_unit"": 500, ""reference_price_cr"": {c.Int("goods_json_ref_cr", 0)} }}
                    ]
                }}"));
                long coopRef = rs.ResolveGoodReferencePriceMinor(good);
                long dutyRef = rs.ResolveImportDutyReferencePriceMinor(good);
                Assert.AreEqual(c.Long("expected_coop_ref_minor", 0), coopRef, cname);
                Assert.AreEqual(c.Long("expected_duty_ref_minor", 0), dutyRef, cname);
                var res = TacSimTradeAndShipState.ComputeSaleNetProceeds(
                    c.Long("sale_unit_minor", 0),
                    c.Int("quantity", 0),
                    referenceMinor: coopRef,
                    charterLocked: true,
                    importDutyPermille: c.Int("import_duty_permille", 0),
                    dutyReferenceMinor: dutyRef);
                Assert.AreEqual(c.Long("expected_coop_share_minor", 0), res.CoopShareMinor, cname);
                Assert.AreEqual(c.Long("expected_import_duty_minor", 0), res.ImportDutyMinor, cname);
            }
        }

        [Test]
        public void ReviewB83_B84_B140_B143_UnityTradePortFixes()
        {
            // B-83: Co-op buyout lay computes strictly from price above reference (0 lay when bid <= reference)
            var coopTrade = new TacSimTradeAndShipState();
            coopTrade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                ""enabled"": true, ""venue"": ""ceres"",
                ""market_bulletins"": {
                    ""by_good"": {
                        ""metals"": [
                            { ""venue"": ""stickney"", ""port_id"": ""stickney"", ""port_name"": ""Stickney Yards"", ""best_bid_minor"": 30000, ""best_bid_qty"": 10, ""is_current_port"": false }
                        ]
                    }
                },
                ""ship"": {
                    ""hull_id"": ""#905"", ""hull_name"": ""Dray"", ""docked"": true,
                    ""stowage"": {
                        ""cargo_kg"": 10000, ""cargo_limit_kg"": 100000,
                        ""items"": [
                            { ""good"": ""metals"", ""label"": ""Metals"", ""qty"": 10, ""unit"": ""t"", ""reference_minor"": 20000 }
                        ]
                    }
                }
            }"));
            // Gross = 300,000; ref = 200,000; above-ref = 100,000; 25% lay = 25,000 -> holdNet = 275,000 (NOT 225,000 gross*75%!)
            Assert.IsTrue(coopTrade.TryEvaluateCoopBuyoutForecast("in_force", 275000L, 250, out var forecast));
            Assert.AreEqual(300000L, forecast.HoldLiquidationGrossMinor);
            Assert.AreEqual(275000L, forecast.EffectiveHoldNetMinor);
            Assert.IsTrue(forecast.HoldClosesBuyout);

            // B-143: Exact kg stowage (no whole-tonne flooring) + listing-order-independent haul ref price + 0 free hold before stowage arrives
            var noStowTrade = new TacSimTradeAndShipState();
            Assert.IsTrue(noStowTrade.TryResolveWashFamilyOreMarket("metals", out var preStowQuote));
            Assert.AreEqual(0, preStowQuote.FreeHoldTonnes);
            Assert.AreEqual(0L, preStowQuote.EstFullHoldMinor);

            var exactKgTrade = new TacSimTradeAndShipState();
            exactKgTrade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                ""enabled"": true, ""venue"": ""ceres"", ""credits_minor"": 500000,
                ""ship"": {
                    ""hull_id"": ""#906"", ""hull_name"": ""Dray"", ""docked"": true,
                    ""stowage"": { ""cargo_kg"": 1500, ""cargo_limit_kg"": 2000, ""cargo_l"": 0, ""cargo_limit_l"": 50000 }
                }
            }"));
            // 500 kg free -> 0 tonnes of 1000kg metals fit (whole-tonne flooring previously saw (2-1)=1t!)
            Assert.IsTrue(exactKgTrade.TryEvaluateSailingOrderLegPreview(true, "metals", "count", 1, 0, "stickney", out var legPrev));
            Assert.AreEqual(0, legPrev.MaxFitQty);
            Assert.IsTrue(legPrev.ExceedsCapacity);

            // B-84 + B-140: Depth venues cycle ONLY shipped commercial ports; 0 credits flags quotes as short (not affordable)
            var rootGo = new GameObject("ReviewB84B140Root");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();
                var trade = new TacSimTradeAndShipState();
                hud.BindTradeState(trade);
                var cycled = new List<string>();
                for (int i = 0; i < 6; i++)
                    cycled.Add(hud.EconomyPanels.CycleDepthVenueForTests());
                CollectionAssert.AreEqual(new[] { "ceres", "stickney", "luna", "deimos", "isidis", "titan" }, cycled);

                // B-140: Explicit 0 credits marks open quotes as unaffordable (SHORT CREDITS)
                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{ ""enabled"": true, ""venue"": ""ceres"", ""credits_minor"": 0, ""balance_text"": ""0.00cr"" }"));
                hud.EconomyPanels.IngestTabEchoLines(TradeTerminalTab.History, new[]
                {
                    "#801 5 × 100.00cr = 500.00cr — open (expires in 15m)",
                    "#802 5 × 100.00cr = 500.00cr — open (expires in 12m)"
                });
                Assert.IsFalse(hud.EconomyPanels.IsAcceptAllQuotesInteractable);
                Assert.AreEqual("SHORT CREDITS", hud.EconomyPanels.AcceptAllQuotesLabelSnapshot);
                StringAssert.Contains("Short 1000.00cr (0.00cr avail)", hud.EconomyPanels.OpenQuotesAuditSummarySnapshot);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void ReviewPR3_ServerAuthentic_B62_B91_B92_B93_B94_B95_B96_B97()
        {
            var rootGo = new GameObject("ReviewPR3Root");
            try
            {
                var coord = rootGo.AddComponent<TacSimGameCoordinator>();
                coord.EnsureSubsystems();
                coord.Hud.ShowLoginOverlay(false);

                var surface = coord.SurfaceStage;
                var space = coord.SpaceStage;
                var trade = coord.TradeState;
                var overlays = coord.Hud.Overlays;

                var emitted = new List<string>();
                overlays.OnCommandRequested += cmd => emitted.Add(cmd);

                // B-62: Real site_map with BOTH scanned field (`C-NW`, `B-SE-NE`) and pocket (`A1`) readings.
                // Auto-fill must exclude field targets so `+tv/N plan` never fails with PlanRefusal::Usage.
                Assert.IsFalse(TacSim.Surface.SurfaceMiningController.IsValidSurfacePlanAddress("C-NW"));
                Assert.IsFalse(TacSim.Surface.SurfaceMiningController.IsValidSurfacePlanAddress("B-SE-NE"));
                Assert.IsTrue(TacSim.Surface.SurfaceMiningController.IsValidSurfacePlanAddress("A1"));
                Assert.IsTrue(TacSim.Surface.SurfaceMiningController.IsValidSurfacePlanAddress("P"));

                surface.EnterSurfaceMode();
                surface.ApplySiteMapFrame(JsonNode.Parse(@"{
                    ""width"": 10, ""height"": 10, ""rows"": ["".........."", ""..........""],
                    ""site"": {
                        ""site"": ""Kerwan Floor"", ""family"": ""metals"", ""addressed"": 1,
                        ""grid"": { ""x0"": 0, ""y0"": 0, ""span"": 10, ""cell_cm"": 1000 },
                        ""hold"": { ""room_t"": 80 },
                        ""rigs"": [
                            { ""slot"": 1, ""mark"": ""#1"", ""cell"": [2, 2], ""charge_pct"": 90, ""hopper"": ""0 of 6 t"", ""line"": ""Rig 1 ok"" }
                        ],
                        ""readings"": [
                            { ""target"": ""C-NW"", ""m"": 120, ""dir"": ""NW"", ""line"": ""Rich metals scan field"" },
                            { ""target"": ""B-SE-NE"", ""m"": 180, ""dir"": ""SE"", ""line"": ""Rich metals field"" }
                        ]
                    }
                }"));
                Assert.AreEqual(0, surface.SoundedPocketTargets.Count, "Field-only readings must not populate auto-fill plan targets");

                surface.ApplySiteMapFrame(JsonNode.Parse(@"{
                    ""width"": 10, ""height"": 10, ""rows"": ["".........."", ""..........""],
                    ""site"": {
                        ""site"": ""Kerwan Floor"", ""family"": ""metals"", ""addressed"": 1,
                        ""grid"": { ""x0"": 0, ""y0"": 0, ""span"": 10, ""cell_cm"": 1000 },
                        ""hold"": { ""room_t"": 80 },
                        ""rigs"": [
                            { ""slot"": 1, ""mark"": ""#1"", ""cell"": [2, 2], ""charge_pct"": 90, ""hopper"": ""0 of 6 t"", ""line"": ""Rig 1 ok"" }
                        ],
                        ""readings"": [
                            { ""target"": ""C-NW"", ""m"": 120, ""dir"": ""NW"", ""line"": ""Rich metals scan field"" },
                            { ""target"": ""A1"", ""m"": 340, ""dir"": ""N"", ""line"": ""Fair metals pocket"" },
                            { ""target"": ""D4"", ""m"": 210, ""dir"": ""E"", ""line"": ""Rich metals pocket"" }
                        ]
                    }
                }"));
                CollectionAssert.AreEqual(new[] { "D4", "A1" }, surface.SoundedPocketTargets);

                // B-95: Multi-rig triage skips busy low-battery/full rigs (`RIG_BUSY`)
                surface.ApplySiteMapFrame(JsonNode.Parse(@"{
                    ""width"": 10, ""height"": 10, ""rows"": ["".........."", ""..........""],
                    ""site"": {
                        ""site"": ""Kerwan Floor"", ""family"": ""metals"", ""addressed"": 1,
                        ""grid"": { ""x0"": 0, ""y0"": 0, ""span"": 10, ""cell_cm"": 1000 },
                        ""hold"": { ""room_t"": 80 },
                        ""rigs"": [
                            { ""slot"": 1, ""mark"": ""#1"", ""cell"": [2, 2], ""charge_pct"": 15, ""hopper"": ""6 of 6 t"", ""line"": ""Rig 1 busy"", ""run"": { ""k"": 1, ""cycles"": 3, ""stop"": false, ""text"": ""Drilling"" } },
                            { ""slot"": 2, ""mark"": ""#2"", ""cell"": [4, 4], ""charge_pct"": 75, ""hopper"": ""6 of 6 t"", ""line"": ""Rig 2 idle full"" }
                        ],
                        ""readings"": []
                    }
                }"));
                overlays.RefreshSurfaceHud();
                Assert.AreEqual("RECOVER RIG #2 (6t)", overlays.SurfaceFleetTriageLabelSnapshot);

                // B-91: Off-origin holotank computes ship-relative ranges for rocks (`you` at 12, -4, 1)
                space.ApplyHolotankFeed(JsonNode.Parse(@"{
                    ""title"": ""DRAY (KIRKWOOD)"", ""range_km"": 8.0, ""pdc_range_km"": 0.0, ""torpedoes"": [],
                    ""contacts"": [
                        { ""id"": ""ship.42"", ""label"": ""Dray"", ""kind"": ""ship"", ""relation"": ""own"", ""you"": true, ""x_km"": 12.0, ""y_km"": -4.0, ""z_km"": 1.0, ""vx_kms"": 0.0, ""vy_kms"": 0.0, ""vz_kms"": 0.0 },
                        { ""id"": ""A"", ""label"": ""ROCK A (M-TYPE)"", ""kind"": ""rock"", ""spectral"": ""M-TYPE"", ""relation"": ""neutral"", ""you"": false, ""locked"": true, ""x_km"": 12.15, ""y_km"": -4.0, ""z_km"": 1.0, ""vx_kms"": 0.0, ""vy_kms"": 0.0, ""vz_kms"": 0.0 },
                        { ""id"": ""B"", ""label"": ""ROCK B (C-TYPE)"", ""kind"": ""rock"", ""spectral"": ""C-TYPE"", ""relation"": ""neutral"", ""you"": false, ""locked"": false, ""x_km"": 12.6, ""y_km"": -4.0, ""z_km"": 1.0, ""vx_kms"": 0.0, ""vy_kms"": 0.0, ""vz_kms"": 0.0 }
                    ]
                }"));
                Assert.IsTrue(space.TryGetOrbitalRockBlip("A", out var blipA));
                Assert.AreEqual(0.15, blipA.RangeKm, 0.005, "Off-origin rock A range must be 150m relative to ship");
                Assert.IsTrue(space.TryGetOrbitalRockBlip("B", out var blipB));
                Assert.AreEqual(0.60, blipB.RangeKm, 0.005, "Off-origin rock B range must be 600m relative to ship");

                // B-93: Real Frontier ping with an OPEN rock flags +18 Bloom Heat risk!
                trade.IngestServerLine("Prospecting ping in Kirkwood Gap 3:1 (Frontier zone):", 1f, out _);
                trade.IngestServerLine("Block A (`rock_1` M-TYPE): range 150 m, rel speed 0.0 m/s, reserves [metal_ore=40t (200 L/t)], tenure: Open.", 1f, out _);
                trade.IngestServerLine("Block B (`rock_2` C-TYPE): range 600 m, rel speed 0.0 m/s, reserves [ice_ore=20t (1000 L/t)], tenure: Your claim (until Day 210).", 1f, out _);
                var ranked = trade.RankOrbitalClusterAssays();
                Assert.AreEqual(2, ranked.Count);
                Assert.AreEqual("B", ranked[0].RockId, "Safe Your Claim rock B must outrank Frontier Open bloom-risk rock A");
                Assert.IsFalse(ranked[0].IsBloomRisk);
                Assert.AreEqual("A", ranked[1].RockId);
                Assert.IsTrue(ranked[1].IsBloomRisk, "Frontier Open rock must carry bloom-heat risk");
                Assert.IsFalse(TacSimTradeAndShipState.IsOrbitalRockBloomRisk("Core", TacSimTradeAndShipState.OrbitalRockTenureKind.Open));
                Assert.IsTrue(TacSimTradeAndShipState.IsOrbitalRockBloomRisk("Frontier", TacSimTradeAndShipState.OrbitalRockTenureKind.Open));

                // B-94: Matched rock A disables ROCK A chip so player cannot accidentally break velocity match
                space.ApplyCockpitFeed(JsonNode.Parse(@"{
                    ""site_id"": ""kirkwood_gap_3_1"", ""hull_pct"": 100, ""delta_v_mps"": 250,
                    ""mining"": { ""cluster"": ""kirkwood_gap_3_1"", ""matched_rock"": ""A"", ""approaching_rock"": null, ""active_drones"": 0, ""drones"": [], ""laser"": null }
                }"));
                trade.ReconcileOrbitalCluster(space.AuthoritativeMiningClusterId, space.HasClusterMiningTelemetry);
                overlays.SetHelmSeatedVisible(true);
                overlays.SetOpsDrawerExpanded(true);
                overlays.RefreshSpaceFireCard();
                Assert.IsFalse(overlays.IsSpaceRockApproachInteractable, "ROCK A button must disable while velocity-matched to Rock A");

                // B-92: Switching to a different orbital cluster clears stale Rock A/B assays
                space.ApplyCockpitFeed(JsonNode.Parse(@"{
                    ""site_id"": ""ceres_halo"", ""hull_pct"": 100, ""delta_v_mps"": 240,
                    ""mining"": { ""cluster"": ""ceres_halo"", ""matched_rock"": null, ""approaching_rock"": null, ""active_drones"": 0, ""drones"": [], ""laser"": null }
                }"));
                trade.ReconcileOrbitalCluster(space.AuthoritativeMiningClusterId, space.HasClusterMiningTelemetry);
                Assert.AreEqual(0, trade.OrbitalRockAssays.Count, "Switching clusters must clear cached rock assays");
                Assert.AreEqual(string.Empty, trade.OrbitalAssayZone);

                // B-96: Canonical venue key lookup covers all shipped ground sites
                Assert.AreEqual("commons", TacSimClaimsParsers.ResolveGroundSiteVenueKey("Freeport Commons"));
                Assert.AreEqual("kerwan", TacSimClaimsParsers.ResolveGroundSiteVenueKey("Kerwan Floor"));
                Assert.AreEqual("ahuna", TacSimClaimsParsers.ResolveGroundSiteVenueKey("Ahuna Flank"));
                Assert.AreEqual("juling", TacSimClaimsParsers.ResolveGroundSiteVenueKey("Juling Shadow"));
                Assert.AreEqual("occator", TacSimClaimsParsers.ResolveGroundSiteVenueKey("Occator Rim"));
                Assert.AreEqual("rheasilvia", TacSimClaimsParsers.ResolveGroundSiteVenueKey("Rheasilvia Commons"));
                Assert.AreEqual("urvara", TacSimClaimsParsers.ResolveGroundSiteVenueKey("Urvara Reach"));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void ReviewPR4_ServerAuthentic_B141_B142_B144()
        {
            var rootGo = new GameObject("ReviewPR4Root");
            try
            {
                var coord = rootGo.AddComponent<TacSimGameCoordinator>();
                coord.EnsureSubsystems();
                coord.Hud.ShowLoginOverlay(false);

                var surface = coord.SurfaceStage;
                var space = coord.SpaceStage;
                var trade = coord.TradeState;
                var overlays = coord.Hud.Overlays;
                var solar = coord.Hud.SolarMap;

                // B-144c: Real server license purchase & extension lines with `ic_stamp` colon (`05-12 08:30`) parse cleanly
                var boughtStanding = TacSimEconomyParsers.ParseAccountStandingLines(new[]
                {
                    "The Freeport Registry licenses you to prospect at its sites until 05-12 08:30: 2500.00cr paid, account #42."
                });
                Assert.IsTrue(boughtStanding.HasLicense);
                Assert.AreEqual("active", boughtStanding.LicenseState);
                Assert.AreEqual("05-12 08:30", boughtStanding.LicenseUntil);
                Assert.AreEqual("2500.00cr", boughtStanding.LicenseFeeText);

                var extendedStanding = TacSimEconomyParsers.ParseAccountStandingLines(new[]
                {
                    "The Freeport Registry extends your license to 10-27 14:45: 2500.00cr paid."
                });
                Assert.IsTrue(extendedStanding.HasLicense);
                Assert.AreEqual("active", extendedStanding.LicenseState);
                Assert.AreEqual("10-27 14:45", extendedStanding.LicenseUntil);

                // B-144a + B-144b + B-142a: 15% charge stays drillable, "empty" hopper stays in fleet capacity (2/12t), Away rig is labeled AWAY and skipped by triage
                surface.EnterSurfaceMode();
                surface.ApplySiteMapFrame(JsonNode.Parse(@"{
                    ""width"": 10, ""height"": 10, ""rows"": ["".........."", ""..........""],
                    ""site"": {
                        ""site"": ""Kerwan Floor"", ""family"": ""metals"", ""addressed"": 1,
                        ""grid"": { ""x0"": 0, ""y0"": 0, ""span"": 10, ""cell_cm"": 1000 },
                        ""hold"": { ""room_t"": 80 },
                        ""rigs"": [
                            { ""slot"": 1, ""mark"": ""#1"", ""cell"": [2, 2], ""charge_pct"": 15, ""hopper"": ""2 of 6 t"", ""line"": ""Rig 1: (2, 2), charge 15 %, hopper 2 of 6 t."" },
                            { ""slot"": 2, ""mark"": ""#2"", ""cell"": null, ""charge_pct"": 95, ""hopper"": ""empty"", ""line"": ""Rig 2: away, charge 95 %, hopper empty."" }
                        ],
                        ""readings"": [
                            { ""target"": ""A1"", ""m"": 90, ""dir"": ""N"", ""line"": ""Rich metals pocket"" }
                        ]
                    }
                }"));
                overlays.RefreshSurfaceHud();

                Assert.IsTrue(overlays.IsSurfaceDrillInteractable, "15% battery must not disable Core/Drill (server has no 25% floor)");
                Assert.IsTrue(overlays.IsSurfaceAutoPlanInteractable, "15% battery must not disable Auto-Fill Plan");
                StringAssert.Contains("2/12t", overlays.SurfaceFleetExtractionSnapshot, "Empty hopper rig must remain counted in fleet total");
                StringAssert.Contains("AWAY", overlays.SurfaceRigButtonLabelsSnapshot, "Away rig must be tagged AWAY, not BAY");
                StringAssert.DoesNotContain("BAY", overlays.SurfaceRigButtonLabelsSnapshot);

                // B-144d + B-142c: Belt Autopilot disables during active port voyage; preview license state handled cleanly
                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": """", ""credits_minor"": 500000,
                    ""ship"": {
                        ""hull_id"": ""#42"", ""hull_name"": ""Dray"", ""docked"": false,
                        ""voyage"": { ""status"": ""under_way"", ""destination"": ""stickney"", ""eta_text"": ""3h 15m"" },
                        ""stowage"": { ""cargo_kg"": 0, ""cargo_limit_kg"": 100000, ""tank_kg"": 40000, ""tank_limit_kg"": 80000, ""stores_days"": 20, ""stores_limit_days"": 120, ""items"": [] }
                    }
                }"));
                trade.IngestServerLine("The Freeport Registry licenses you to prospect at its sites for 168 IC days, until 05-12 08:30, for 2500.00cr. To buy it, type: +license/buy go", 1f, out _);
                solar.ApplyChartFrame(TacSim.Space.TacSimSolarChartFrame.FromJson(JsonNode.Parse(@"{
                    ""kind"": ""sky.chart.v1"", ""mode"": ""system"", ""now_ic"": 1000,
                    ""bodies"": [{ ""id"": ""ceres"", ""name"": ""Ceres"", ""x_km"": 414000000, ""y_km"": 0, ""z_km"": 0, ""radius_km"": 470 }],
                    ""ports"": [{ ""id"": ""ceres"", ""name"": ""Ceres Freeport"", ""body"": ""ceres"" }]
                }")));
                Assert.IsFalse(solar.IsClusterAutopilotInteractable, "Belt Autopilot must disable during an active port voyage");
                StringAssert.Contains("UNDER WAY", solar.ClusterAutopilotButtonLabelSnapshot);
                StringAssert.Contains("2500.00cr", solar.ClusterLicenseStatusSnapshot);

                // B-141a + B-141c + B-141h: Drones out disables rock approach buttons; laser busy on B disables Extract on A; IC fill time labeled
                space.ApplyHolotankFeed(JsonNode.Parse(@"{
                    ""range_km"": 8.0,
                    ""contacts"": [
                        { ""id"": ""ship.42"", ""kind"": ""ship"", ""you"": true, ""x_km"": 0, ""y_km"": 0, ""z_km"": 0 },
                        { ""id"": ""A"", ""kind"": ""rock"", ""label"": ""ROCK A (M-TYPE)"", ""spectral"": ""M-TYPE"", ""x_km"": 0.6, ""y_km"": 0, ""z_km"": 0 },
                        { ""id"": ""B"", ""kind"": ""rock"", ""label"": ""ROCK B (C-TYPE)"", ""spectral"": ""C-TYPE"", ""x_km"": 1.2, ""y_km"": 0, ""z_km"": 0 }
                    ]
                }"));
                space.ApplyCockpitFeed(JsonNode.Parse(@"{
                    ""site_id"": ""ceres_halo"", ""hull_pct"": 100, ""delta_v_mps"": 300,
                    ""mining"": {
                        ""cluster"": ""ceres_halo"", ""matched_rock"": ""A"", ""approaching_rock"": null, ""active_drones"": 1,
                        ""laser"": { ""rock"": ""B"", ""family"": ""volatiles"", ""started_ic"": 100, ""due_ic"": 160, ""yield_t"": 4 }
                    }
                }"));
                overlays.SetHelmSeatedVisible(true);
                overlays.SetOpsDrawerExpanded(true);
                overlays.RefreshSpaceFireCard();
                overlays.UpdateOrbitalTargetReadout("A", null, "A", null, null, 600.0, 0.0);

                Assert.IsFalse(overlays.IsSpaceRockApproachInteractable, "Drones out must disable rock approach buttons");
                Assert.IsFalse(overlays.IsOrbitalCollarPrimaryInteractable, "Active laser on Rock B must disable Extract on Rock A");
                Assert.AreEqual("LASER BUSY (ROCK B)", overlays.OrbitalCollarPrimaryLabel);
                StringAssert.Contains("m IC to fill", overlays.OrbitalCollarSnapshot);

                // Review B-207: Selecting an ore family on Rock A must NOT overwrite "LASER BUSY (ROCK B)"
                overlays.SelectOrbitalMineFamily("strategic_elements");
                overlays.UpdateOrbitalTargetReadout("A", null, "A", null, null, 600.0, 0.0);
                Assert.AreEqual("LASER BUSY (ROCK B)", overlays.OrbitalCollarPrimaryLabel);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void ReviewPR2_BatchQueues_CommitProtocol_CoordinatorRouting_AndTradeParity()
        {
            // 1. B-150 & B-172: TacSimBatchCommandQueue commit protocol, refusal abort, chained onComplete, watchdog
            var q = new TacSimBatchCommandQueue { StepTimeoutSeconds = 5f };
            var sent = new List<string>();
            int completed = 0;
            string abortedReason = string.Empty;
            int abortedDropped = -1;

            q.Enqueue(
                new[] { "+market/sell 801=all", "+market/sell 802=all" },
                c => sent.Add(c),
                onComplete: () => completed++,
                onAbort: (r, d) => { abortedReason = r; abortedDropped = d; });
            Assert.AreEqual(1, sent.Count);
            Assert.AreEqual(BatchObserveOutcome.Ignored, q.ObserveServerLine("> +market/sell 801=all"));
            Assert.AreEqual(BatchObserveOutcome.Ignored, q.ObserveServerLine("Selling 10 metals into listing #801."));
            Assert.AreEqual(BatchObserveOutcome.Queued, q.ObserveServerLine("Queued."));
            Assert.AreEqual(1, sent.Count, "Queued. must NOT advance authoritative batch");
            q.Enqueue(new[] { "+market/sell 803=all" }, c => sent.Add(c), onComplete: () => completed++);
            Assert.AreEqual(BatchObserveOutcome.Advanced, q.ObserveServerLine("Done."));
            Assert.AreEqual(2, sent.Count);
            Assert.AreEqual(BatchObserveOutcome.Aborted, q.ObserveServerLine("Insufficient credits to complete trade."));
            Assert.IsFalse(q.IsInFlight);
            Assert.AreEqual(0, q.PendingCount);
            Assert.AreEqual(1, abortedDropped);
            StringAssert.Contains("Insufficient", abortedReason);

            // Watchdog timeout recovers wedged queue
            sent.Clear();
            abortedDropped = -1;
            q.Enqueue(new[] { "+claim/renew commons A go", "+claim/renew commons B go" }, c => sent.Add(c), onAbort: (_, d) => abortedDropped = d);
            Assert.IsTrue(q.TickWatchdog(UnityEngine.Time.unscaledTime + 6f));
            Assert.IsFalse(q.IsInFlight);
            Assert.AreEqual(1, abortedDropped);

            // 2. B-151, B-152, B-155: Live coordinator wiring (no LIFO local-echo burst; live GroundChart receipts; Inventory close/reset clear)
            var rootGo = new GameObject("PR2CoordTest");
            try
            {
                var coord = rootGo.AddComponent<TacSimGameCoordinator>();
                coord.EnsureSubsystems();
                var dispatched = new List<string>();
                coord.OnCommandDispatched += cmd => dispatched.Add(cmd);

                // B-151: EconomyPanels batch dispatched through live ExecutePlayerCommand does NOT burst synchronously on local `> ` echo
                coord.Hud.OpenTradeAndSailingModal("Ceres", openSailingTab: false);
                coord.Hud.SwitchTradeTerminalTab(TradeTerminalTab.Industry, autoQuery: false);
                dispatched.Clear();
                coord.Hud.EconomyPanels.BatchQueue.Enqueue(
                    new[] { "+works/collect 11", "+works/collect 12" },
                    cmd => coord.DispatchCommandForTests(cmd));
                Assert.AreEqual(1, dispatched.Count, "Local echo must never synchronously trigger cmd 2 in LIFO burst");
                Assert.AreEqual("+works/collect 11", dispatched[0]);
                coord.SimulateServerSystemLineForTests("Queued.");
                Assert.AreEqual(1, dispatched.Count);
                coord.SimulateServerSystemLineForTests("Done.");
                Assert.AreEqual(2, dispatched.Count);
                Assert.AreEqual("+works/collect 12", dispatched[1]);

                // B-152: GroundChart.BatchQueue receives live commit lines from TacSimGameCoordinator
                dispatched.Clear();
                coord.Hud.GroundChart.BatchQueue.Enqueue(
                    new[] { "+claim/renew commons A go", "+claim/renew commons B go" },
                    cmd => coord.DispatchCommandForTests(cmd));
                Assert.AreEqual(1, dispatched.Count);
                coord.SimulateServerSystemLineForTests("Queued.");
                Assert.AreEqual(1, dispatched.Count);
                coord.SimulateServerSystemLineForTests("Done.");
                Assert.AreEqual(2, dispatched.Count);
                Assert.AreEqual("+claim/renew commons B go", dispatched[1]);

                // B-155: InventoryModal.BatchQueue clears on ResetSessionState & SetOpen(false) and ignores RefreshContents
                coord.Hud.InventoryModal.SetOpen(true);
                dispatched.Clear();
                coord.Hud.InventoryModal.BatchQueue.Enqueue(
                    new[] { "@inv/move 101/metals:5=202", "@inv/move 101/volatiles:5=202" },
                    cmd => dispatched.Add(cmd));
                coord.Hud.InventoryModal.RefreshContents();
                Assert.AreEqual(1, dispatched.Count, "RefreshContents must not advance Inventory BatchQueue prematurely");
                coord.Hud.InventoryModal.SetOpen(false);
                Assert.IsFalse(coord.Hud.InventoryModal.BatchQueue.IsInFlight);
                Assert.AreEqual(0, coord.Hud.InventoryModal.BatchQueue.PendingCount);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }

            // 3. B-199 (0 cr CanBuyAll), B-201 (full hold 0t), B-202 (barren 0.0x), B-203 (bid_qty 12 cap)
            Assert.AreEqual("barren", TacSimClaimsParsers.ClassifySoundingYieldGrade(""));
            Assert.AreEqual("barren", TacSimClaimsParsers.ClassifySoundingYieldGrade("."));
            Assert.AreEqual("barren", TacSimClaimsParsers.ClassifySoundingYieldGrade("barren"));
            var st = new TacSimTradeAndShipState();
            st.ApplyPortTradeFeed(JsonNode.Parse(@"{
                ""enabled"": true, ""venue"": ""ceres"", ""credits_minor"": 0, ""balance_text"": ""0.00cr"",
                ""listings"": [
                    { ""id"": 42, ""side"": ""ask"", ""good"": ""propellant"", ""good_label"": ""Propellant"", ""available_qty"": 100, ""unit_price_minor"": 4000, ""funded"": true },
                    { ""id"": 44, ""side"": ""ask"", ""good"": ""provisions"", ""good_label"": ""Provisions"", ""available_qty"": 100, ""unit_price_minor"": 1000, ""funded"": true }
                ],
                ""market_bulletins"": {
                    ""by_good"": {
                        ""strategic_ore"": [
                            { ""venue"": ""stickney"", ""port_id"": ""stickney"", ""port_name"": ""Stickney Yards"", ""best_bid_minor"": 70000, ""best_bid_qty"": 12, ""is_current_port"": false }
                        ]
                    }
                },
                ""ship"": {
                    ""hull_id"": ""#100"", ""docked"": true, ""port"": ""ceres"",
                    ""stowage"": { ""cargo_kg"": 86000, ""cargo_limit_kg"": 86000, ""tank_kg"": 10000, ""tank_limit_kg"": 80000, ""stores_days"": 2, ""stores_limit_days"": 120, ""items"": [] }
                }
            }"));
            // B-199: 0cr known balance clamps quick-buy qty to 0 and never reports CanBuyAll = true.
            Assert.IsFalse(st.TryComputeRouteSupplyTopUps(50, 5, "Stickney Yards", out var topUpZero),
                "B-199: 0cr known balance clamps quick-buy qty to 0 so no supply top-ups are affordable");
            Assert.IsFalse(topUpZero.CanBuyAll, "B-199: 0cr known balance must report CanBuyAll = false");
            var turnaroundZero = st.ComputeDockedTurnaroundPlan(50, 5);
            Assert.IsFalse(turnaroundZero.CanBuyAll, "B-199: 0cr known balance turnaround must report CanBuyAll = false");
            var clustersFull = st.EvaluateOrbitalMiningClusters();
            Assert.AreEqual(0, clustersFull[0].FreeHoldTonnes, "B-201: Full 86/86t hold must report 0t free, not 100t");
            Assert.AreEqual(0L, clustersFull[0].EstFullHoldMinor);

            st.ApplyPortTradeFeed(JsonNode.Parse(@"{
                ""enabled"": true, ""venue"": ""ceres"", ""credits_minor"": 5000, ""balance_text"": ""50.00cr""
            }"));
            Assert.IsTrue(st.TryComputeRouteSupplyTopUps(50, 5, "Stickney Yards", out var topUpPartial),
                "B-199: 50cr buys 1 fuel (40cr) or 3 stores (30cr) individually");
            Assert.IsFalse(topUpPartial.CanBuyAll, "B-199: 50cr cannot buy both (70cr total)");

            st.ApplyPortTradeFeed(JsonNode.Parse(@"{
                ""enabled"": true, ""venue"": ""ceres"", ""credits_minor"": 500000,
                ""market_bulletins"": {
                    ""by_good"": {
                        ""strategic_ore"": [
                            { ""venue"": ""stickney"", ""port_id"": ""stickney"", ""port_name"": ""Stickney Yards"", ""best_bid_minor"": 70000, ""best_bid_qty"": 12, ""is_current_port"": false }
                        ]
                    }
                },
                ""ship"": {
                    ""hull_id"": ""#100"", ""docked"": true, ""port"": ""ceres"",
                    ""stowage"": { ""cargo_kg"": 0, ""cargo_limit_kg"": 86000, ""items"": [] }
                }
            }"));
            var clustersOpen = st.EvaluateOrbitalMiningClusters();
            var kirkwood = clustersOpen.Find(c => c.ClusterId == "kirkwood_gap_3_1");
            Assert.AreEqual(86, kirkwood.FreeHoldTonnes);
            Assert.AreEqual(70000L * 12L, kirkwood.EstFullHoldMinor, "B-203: Strategic ore payout must cap at 12t bid_qty");
        }

        [Test]
        public void ReviewPR3_WavesNsNtNuAlignment_AndBoundaryCoverage()
        {
            // 1. B-156, B-173, B-178, B-179: +yard dotted tacsim.part.* shortfalls, AwaitingDelivery cancel lock,
            //    header reset + latest-wins dedup, and ask-depth / shortfalls[0]-only NextLineAskMinor
            var parsedOrders = TacSimEconomyParsers.ParseIndustryOrderLines(new[]
            {
                "The works here: 2 slots, 1 free.",
                "  Order 5: metals x1, running, 1 of 10 work units.",
                "The yard here: 2 slots, 0 free.",
                "  Order 9: dray x1, booked, short 1 tacsim.part.plant.hauler_mk1, 2 tacsim.part.sensor.lidar_s1.",
                "  Order 10: dray x1, done, delivering.",
            }, out string slotsSummary);
            Assert.AreEqual("Shipyard: 2 slots, 0 free", slotsSummary);
            Assert.AreEqual(2, parsedOrders.Count, "B-179: Fresh yard header must clear stale works rows");
            Assert.AreEqual(2, parsedOrders[0].Shortfalls.Count);
            Assert.AreEqual("tacsim.part.plant.hauler_mk1", parsedOrders[0].Shortfalls[0].GoodSlug, "B-156: Dotted part slug must not truncate to tacsim");
            Assert.AreEqual("tacsim.part.sensor.lidar_s1", parsedOrders[0].Shortfalls[1].GoodSlug, "B-156: Trailing period must be trimmed");
            Assert.IsTrue(TacSimEconomyParsers.IsIndustryOrderCancelPastHalf(parsedOrders[1]), "B-173: done, delivering must lock cancel");

            var trade = new TacSimTradeAndShipState();
            trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                ""enabled"": true, ""venue"": ""stickney"", ""credits_minor"": 10000, ""balance_text"": ""100.00cr"",
                ""listings"": [
                    { ""id"": 601, ""side"": ""ask"", ""good"": ""tacsim.part.sensor.lidar_s1"", ""good_label"": ""Lidar S1"", ""available_qty"": 1, ""unit_price_minor"": 50000, ""funded"": true }
                ],
                ""ship"": null
            }"));
            var auditYard = TacSimEconomyParsers.AuditIndustryOrder(
                parsedOrders[0],
                slug => slug == "tacsim.part.plant.hauler_mk1" ? 1 : 0,
                (slug, reqQty) =>
                {
                    trade.EvaluateLocalAskBook(slug, reqQty, out long nextC, out long fullC, out long unitP);
                    return (nextC, fullC, unitP);
                },
                trade.CreditsMinor,
                trade.HasCreditBalance);
            Assert.AreEqual(0L, auditYard.NextLineAskMinor, "B-178: Missing shortfalls[0] ask must NOT steal shortfalls[1]'s price");
            Assert.IsTrue(auditYard.CanAffordNextLine);
            Assert.AreEqual(50000L, auditYard.FullBillAskMinor, "B-178: Full bill must cap by available_qty=1");
            Assert.AreEqual("+yard/deliver 9=tacsim.part.plant.hauler_mk1 1", auditYard.DeliverAllCommands[0]);

            // 2. B-174: ship: null zeroes HoldMassLimitTonnes and HasAuthoritativeStowage = false (no phantom 100t)
            Assert.IsFalse(trade.HasAuthoritativeStowage);
            Assert.AreEqual(0, trade.HoldMassLimitTonnes);

            // 3. B-157, B-158, B-175, B-176: 0cr bond failure, Escort dbref-only (reject hull name), Need Hull excluded,
            //    Haul checks volume, ore stowage, provisions locker, and sub-tonne mass
            Assert.AreEqual(string.Empty, TacSimEconomyParsers.ResolveJobCommandWithHull("+escort/accept 4 with=<hull> go", "Slack Water"), "B-158: Hull name must be rejected");
            Assert.AreEqual("+escort/accept 4 with=#402 go", TacSimEconomyParsers.ResolveJobCommandWithHull("+escort/accept 4 with=#402 go", "#402"));

            var jobCards = TacSimEconomyParsers.ParseJobBoardLines(new[]
            {
                "Haul: carry 40 30 mm AP rounds to Stickney Yards. Pays 200.00cr, bond 50.00cr.",
                "  3 IC days; posted by Armorer. Take it: +haul/accept 301",
                "Haul: carry 40 yard fittings, crated to Stickney Yards. Pays 4,000.00cr.",
                "  5 IC days; posted by Yard. Take it: +haul/accept 302",
                "Haul: carry 10 metal ore, run-of-mine to Ceres Freeport. Pays 900.00cr.",
                "  5 IC days; posted by Miner. Take it: +haul/accept 303",
                "Haul: carry 80 voyage provisions to Voltaire Anchorage. Pays 600.00cr.",
                "  3 IC days; posted by Station. Take it: +haul/accept 304",
                "Escort: escort Slack Water to Stickney Yards. Pays 1,500.00cr, bond 300.00cr.",
                "  4 IC days; posted by Captain. Take it: +escort/accept 305 with=<hull>",
            });
            var ranked = TacSimEconomyParsers.EvaluateAndRankJobCards(
                jobCards,
                "stickney",
                string.Empty,
                50,
                true,
                0L,
                out _,
                null,
                hasKnownBalance: true,
                freeHoldKg: 50000L,
                freeHoldL: 60000L,
                freeStoresDays: 90,
                hullClass: "Dray",
                activeHullRef: string.Empty);
            RankedJobBoardCard FindJob(string needle) => ranked.Find(r => r.Card.Subject.Contains(needle));
            Assert.IsTrue(FindJob("40 30 mm AP rounds").Economics.FitsHold);
            StringAssert.Contains("0.04/50t free", FindJob("40 30 mm AP rounds").Economics.HoldFitText);
            Assert.IsFalse(FindJob("40 30 mm AP rounds").Economics.AffordsBond, "B-157: 0cr known balance must fail bond check");
            Assert.IsFalse(FindJob("40 30 mm AP rounds").Economics.IsTakeable);
            Assert.IsFalse(FindJob("40 yard fittings").Economics.FitsHold, "B-176: 40 industrial_parts = 92 m3 > 60 m3");
            StringAssert.Contains("Over volume", FindJob("40 yard fittings").Economics.HoldFitText);
            Assert.IsFalse(FindJob("10 metal ore").Economics.FitsHold, "B-176: Dray rejects stow.ore");
            StringAssert.Contains("Ore hold required", FindJob("10 metal ore").Economics.HoldFitText);
            Assert.IsTrue(FindJob("80 voyage provisions").Economics.FitsHold, "B-176: 80d <= 90d locker");
            Assert.AreEqual("Fits locker (80/90d free)", FindJob("80 voyage provisions").Economics.HoldFitText);
            Assert.IsTrue(FindJob("escort Slack Water").Economics.MissingHull, "B-175: Missing hull must flag MissingHull");
            Assert.IsFalse(FindJob("escort Slack Water").Economics.IsTakeable, "B-175: Need Hull Escort must not be takeable");

            // 4. B-159, B-160, B-177, B-181, B-205: Mixed 16-order sailing queue, all 16 cards rendered,
            //    Await Rigs cycle does not leak "10", Clear Queue disabled when empty & disarms on mutation,
            //    and empty Job Board clears Wave NS snapshots
            var rootGo = new GameObject("PR3_HudTest");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();
                var st = new TacSimTradeAndShipState();
                hud.BindTradeState(st);
                hud.OpenTradeAndSailingModal("Ceres Freeport", openSailingTab: true);

                // B-181: Clear Queue disabled on empty plan
                Assert.IsFalse(hud.SailingClearQueueButtonForTests.interactable, "B-181: Clear Queue must be disabled on empty plan");
                Assert.IsFalse(hud.TriggerSailingClearQueueForTests());

                // B-177: Cycling Buy -> Sell -> Await TV must NOT leak default "10" into until=10h, and back restores "10"
                hud.SailingLegActionButtonForTests.onClick.Invoke(); // buy -> sell
                hud.SailingLegActionButtonForTests.onClick.Invoke(); // sell -> await
                Assert.AreEqual("+ship/order await tv all", hud.SailingLegPreviewCommandSnapshot,
                    "B-177: Cycling to AWAIT TV must not leak default qty '10' into until=10h");
                hud.SailingLegActionButtonForTests.onClick.Invoke(); // await -> buy
                StringAssert.Contains("buy metals 10", hud.SailingLegPreviewCommandSnapshot,
                    "B-177: Cycling back from AWAIT TV must restore buy qty '10'");

                // B-159 + B-160: 16-order plan with 12 done + 4 pending renders ALL 16 rows and has 12 remaining slots
                var lines = new List<string> { "The Slack Water's sailing plan (DR-02), revision 18: running." };
                for (int i = 1; i <= 12; i++) lines.Add($"  {i}. stop — done");
                for (int i = 13; i <= 16; i++) lines.Add($"  {i}. stop — {(i == 13 ? "next" : "pending")}");
                foreach (var l in lines)
                    st.IngestServerLine(l, 1f, out _);
                hud.SwitchTradeTerminalTab(TradeTerminalTab.Sailing, autoQuery: false);
                Assert.AreEqual(16, hud.ParsedSailingOrderCount);
                Assert.AreEqual(4, hud.ActiveSailingOrderCount, "B-159: Only unfinished orders occupy the 16-order cap");
                Assert.IsFalse(hud.IsSailingPlanQueueFull, "B-159: 12 done + 4 pending must NOT lock out queuing");
                Assert.AreEqual(16, hud.RenderedSailingOrderCardCount, "B-160: All 16 sailing order cards must be rendered");
                Assert.IsTrue(hud.SailingClearQueueButtonForTests.interactable);

                // B-181: Arm Clear Queue, then trigger Pause -> Clear Queue disarms
                Assert.IsFalse(hud.TriggerSailingClearQueueForTests());
                Assert.IsTrue(hud.IsSailingClearArmed);
                hud.TriggerToggleSailingPlanPauseForTests();
                Assert.IsFalse(hud.IsSailingClearArmed, "B-181: Plan mutation must disarm Clear Queue confirmation");

                // B-205: Empty Job Board clears Wave NS takeable snapshots
                hud.EconomyPanels.IngestTabEchoLines(TradeTerminalTab.Jobs, new[]
                {
                    "Haul: carry 5 metal concentrate to Stickney Yards. Pays 500.00cr.",
                    "  3 IC days; posted by Yard. Take it: +haul/accept 901"
                });
                Assert.AreEqual(1, hud.EconomyPanels.TakeableJobCountSnapshot);
                hud.EconomyPanels.IngestTabEchoLines(TradeTerminalTab.Jobs, new[] { "No jobs on this board." });
                Assert.AreEqual(0, hud.EconomyPanels.TakeableJobCountSnapshot, "B-205: Empty job board must reset TakeableJobCountSnapshot");
                Assert.AreEqual(0, hud.EconomyPanels.VisibleJobCardCountSnapshot, "B-205: Empty job board must reset VisibleJobCardCountSnapshot");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }
    }
}
