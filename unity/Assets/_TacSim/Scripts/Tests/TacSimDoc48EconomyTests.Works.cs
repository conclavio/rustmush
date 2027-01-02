using System.Collections.Generic;
using System.Linq;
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
    /// <summary>The ways into the works and the yard.</summary>
    public sealed partial class TacSimDoc48EconomyTests
    {
        [Test]
        public void HudModals_SingleFireCoopEnrol_QuickActions_PasswordClear_AndCardPool()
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
                hud.ShowDetailModal("DOV AKINTOLA", "Yes?", npcName: "Dov Akintola");
                hud.Talks.Draft = "hello";
                hud.SubmitNpcInput();
                hud.SubmitNpcInput();
                CollectionAssert.AreEqual(new[] { "say Dov Akintola, hello" }, emitted);
                Assert.AreEqual(string.Empty, hud.Talks.Draft);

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
                Assert.IsNull(FindButton(rootGo.transform, "Lease rig"), "interior:bay must not expose invalid +tv/lease go");
                FindButton(rootGo.transform, "Rig status").onClick.Invoke();
                CollectionAssert.AreEqual(new[] { "+tv" }, emitted);

                emitted.Clear();
                hud.RefreshContextualQuickActions("room.p11_service", isSeatedAtHelm: false);
                FindButton(rootGo.transform, "Shipyard").onClick.Invoke();
                FindButton(rootGo.transform, "Shipyard bay").onClick.Invoke();
                CollectionAssert.AreEqual(new[] { "ui:open_industry", "+bay ship" }, emitted);

                emitted.Clear();
                hud.RefreshContextualQuickActions("room.c07_exchange", isSeatedAtHelm: false);
                Assert.IsNull(FindButton(rootGo.transform, "License and rig"), "nobody without a prospector is offered a rig");
                FindButton(rootGo.transform, "Credits").onClick.Invoke();
                CollectionAssert.AreEqual(new[] { "+credit" }, emitted);

                emitted.Clear();
                hud.RefreshContextualQuickActions("room.c05_registry", isSeatedAtHelm: false);
                FindButton(rootGo.transform, "Co-op yard").onClick.Invoke();
                CollectionAssert.AreEqual(new[] { "ui:open_yard" }, emitted);

                // 5. `U-M12`: A row keeps its object when it is drawn again, and with a full hold its button is off and says so.
                var trade = new TacSimTradeAndShipState();
                hud.BindTradeState(trade);
                hud.OpenTradeAndSailingModal("EXCHANGE", openSailingTab: false);
                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": ""ceres"", ""balance_text"": ""5000.00cr"",
                    ""listings"": [{ ""id"": 101, ""side"": ""ask"", ""good"": ""metals"", ""good_label"": ""Metals"", ""available_qty"": 50, ""unit_price_minor"": 20000, ""price_text"": ""200.00cr"", ""vendor_name"": ""Freeport"" }],
                    ""ship"": { ""hull_id"": ""#77"", ""docked"": true, ""port"": ""ceres"", ""stowage"": { ""cargo_kg"": 100000, ""cargo_limit_kg"": 100000, ""cargo_l"": 120000, ""cargo_limit_l"": 120000, ""tank_kg"": 0, ""tank_limit_kg"": 80000, ""stores_days"": 0, ""stores_limit_days"": 120 } }
                }"));
                var before = SaleRig.Act(hud, 101);
                rootGo.GetComponentsInChildren<Button>(true).Single(button => button.name == "ExchangeLot_Max").onClick.Invoke();
                Assert.AreSame(before, SaleRig.Act(hud, 101));
                Assert.AreEqual(("Hold full", false), SaleRig.Reads(hud, 101));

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
                Assert.AreEqual(string.Empty, hud.CommsLog.Shown, "ShowLoginOverlay(true) must clear previous session comms log");

                // Character selection in ShowCharacterPicker resets prior state BEFORE OnCharacterSelected runs,
                // so a [CONNECTED] banner appended during selection is preserved.
                hud.AppendLogLine("Stale previous character line");
                hud.SetActiveHullRef("ship");
                Assert.IsNull(hud.ActiveHullRef, "a command takes a hull by its number alone");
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
                StringAssert.DoesNotContain("Stale previous character line", hud.CommsLog.Shown);
                StringAssert.Contains("[CONNECTED] Attached as Vanguard", hud.CommsLog.Shown);
                Assert.IsNull(hud.ActiveHullRef);
            }
            finally
            {
                Object.DestroyImmediate(rootGo);
            }
        }
    }
}
