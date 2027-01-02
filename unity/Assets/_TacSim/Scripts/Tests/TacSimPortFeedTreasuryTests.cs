using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>
    /// The Co-op's desk, the license, the treasury and the lots on the feeds (doc 53c unit CL.39), in a whole client that talks
    /// to the recorded server. Numbers and amounts are read from the sample, because it is written anew.
    /// </summary>
    public sealed partial class TacSimPortFeedTests
    {
        private const string Finance = "port.finance";
        private TacSimCharacterSheet Sheet => _coord.Hud.CharacterSheet;

        private static void Set(JsonNode row, string values)
        {
            foreach (var value in JsonNode.Parse(values).AsObject()) row[value.Key] = value.Value;
        }

        /// <summary>The first row for which the server said yes, or no, under this key.</summary>
        private JsonNode RowWith(string section, string key, bool value) =>
            Section(Finance, section)["rows"].AsArray().First(row => row[key].Kind == JsonKind.Bool && row.Bool(key) == value);

        private void Hint(string section, string feed = Finance)
        {
            _server.Change($"{feed}/{section}");
            Follow();
        }

        private void OpenSheet(CharacterSheetTab tab)
        {
            OpenClient();
            Follow();
            Sheet.SetOpen(true);
            Sheet.SelectTab(tab);
            Follow();
            Sheet.RefreshContents();
            _sent.Clear();
        }

        [Test]
        public void TheVehicleBaySellsATermOfTheLicenseWithTheServersPrice_AndOnce()
        {
            var license = Section("port.operations", "license");
            OpenClient();
            Follow();
            OpenVehicleBay();
            var hud = _coord.Hud;
            StringAssert.Contains("Buy a prospecting license\n", hud.DetailModalBodySnapshot);
            Assert.IsFalse(PressInPanel("Buy a prospecting license"), "nothing was read yet");
            Follow();
            StringAssert.Contains("License: in force, ", hud.DetailModalBodySnapshot);
            _sent.Clear();
            const string extend = "Extend the prospecting license, ";
            Assert.IsTrue(PressInPanel(extend));
            string term = $"for {license.Long("term_ic_days") / 24} days ({license.Long("term_ic_days")} game days) of the prospecting license";
            StringAssert.Contains($"Press again to send: pays {TacSimKitWords.Credits(license.Long("fee_minor"))} {term}", hud.DetailModalBodySnapshot);
            Set(license, @"{""fee_minor"":700,""fee_text"":""7.00cr""}");
            Hint("license", "port.operations");
            StringAssert.DoesNotContain("Press again", hud.DetailModalBodySnapshot, "the figures are not those of the first press");
            Assert.IsTrue(PressInPanel(extend));
            StringAssert.Contains($"pays 7 cr {term}", hud.DetailModalBodySnapshot);
            CollectionAssert.IsEmpty(_sent);
            Assert.IsTrue(PressInPanel(extend));
            for (int press = 0; press < 3; press++) Assert.IsFalse(PressInPanel(extend), "it waits for the feed");
            CollectionAssert.AreEqual(new[] { "+license/buy go" }, _sent);
            Set(license, @"{""can_buy"":false,""buy_blocked_text"":""The Registry has suspended it.""}");
            Hint("license", "port.operations");
            StringAssert.Contains("The Registry has suspended it.", hud.DetailModalBodySnapshot);
            // Another thing has no license, and its words are its own.
            hud.ShowDetailModal("PLAQUE", "In memory of the first crew.");
            Hint("license", "port.operations");
            StringAssert.EndsWith("PLAQUE\nIn memory of the first crew.", hud.DetailModalBodySnapshot);
        }

        /// <summary>Presses an act of the panel at the right, after the moment in which it takes no press.</summary>
        private bool PressInPanel(string label)
        {
            Time.unscaledTime += TacSimKitDesk.HoldSeconds;
            return _coord.Hud.TriggerDetailModalButtonContaining(label);
        }

        [Test]
        public void ThePlayersMoneyChanged_SoTheLicenseIsAskedForAgain()
        {
            var license = Section("port.operations", "license");
            Set(license, @"{""can_buy"":false,""buy_blocked_text"":""You hold no credit account to pay from.""}");
            _server.Frames["port.trade"]["balance_minor"] = JsonNode.FromLong(0);
            OpenClient();
            Follow();
            OpenVehicleBay();
            Follow();
            StringAssert.Contains("You hold no credit account", _coord.Hud.DetailModalBodySnapshot);
            // They sign on with the Co-op, and no hint of the license says so.
            Set(license, @"{""can_buy"":true,""buy_blocked_text"":null}");
            _server.Frames["port.trade"]["balance_minor"] = JsonNode.FromLong(2_500_000);
            Hint("balance", "port.trade");
            Follow();
            StringAssert.DoesNotContain("You hold no credit account", _coord.Hud.DetailModalBodySnapshot);
        }

        private void OpenVehicleBay()
        {
            var bay = new GameObject("Bay").AddComponent<TacSim.World.WorldInteractable>();
            bay.kind = TacSim.World.InteractableKind.VehicleBayRig;
            _coord.TriggerWorldInteractableForTests(bay);
            Object.DestroyImmediate(bay.gameObject);
        }

        [Test]
        public void TheFirstPressForTheLicenseIsForThatPanelAlone()
        {
            OpenClient();
            Follow();
            var hud = _coord.Hud;
            const string license = "the prospecting license, ";
            OpenVehicleBay();
            Follow();
            _sent.Clear();
            Assert.IsTrue(PressInPanel(license));
            StringAssert.Contains("Press again to send: ", hud.DetailModalBodySnapshot);
            hud.ShowDetailModal("PLAQUE", "In memory of the first crew.");
            Assert.IsNull(hud.DetailModalButton(license));
            OpenVehicleBay();
            Follow();
            StringAssert.DoesNotContain("Press again to send: ", hud.DetailModalBodySnapshot, "the first press was for the other panel");
            Assert.IsTrue(PressInPanel(license));
            CollectionAssert.IsEmpty(_sent);
            Assert.IsTrue(PressInPanel(license));
            CollectionAssert.AreEqual(new[] { "+license/buy go" }, _sent);
        }
    }
}
