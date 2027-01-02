using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    public sealed class TacSimWaveNXTradingDepthTests
    {
        private GameObject _root;
        private TacSimHudController _hud;
        private TacSimInventoryModal _inventory;
        private TacSimTradeAndShipState _trade;
        private readonly List<string> _dispatched = new List<string>();

        [SetUp]
        public void SetUp()
        {
            _dispatched.Clear();
            _root = new GameObject("WaveNXTestRoot");
            _trade = new TacSimTradeAndShipState();
            _trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                ""enabled"": true,
                ""venue"": ""ceres"",
                ""port_name"": ""Ceres Freeport"",
                ""credits_minor"": 500000,
                ""balance_text"": ""5,000.00cr"",
                ""ship"": {
                    ""hull_id"": ""#42"",
                    ""name"": ""Slack Water"",
                    ""hull_class"": ""Dray"",
                    ""docked"": true,
                    ""stowage"": {
                        ""vault_id"": 101,
                        ""cargo_kg"": 12000,
                        ""cargo_max_kg"": 100000,
                        ""cargo_l"": 8000,
                        ""cargo_max_l"": 120000,
                        ""propellant_kg"": 40000,
                        ""propellant_max_kg"": 80000,
                        ""provisions_days"": 30,
                        ""provisions_max_days"": 120,
                        ""cargo"": [
                            { ""good"": ""metals"", ""label"": ""Refined Metals"", ""qty"": 12, ""movable_qty"": 12, ""unit"": ""t"", ""mass_kg"": 12000 }
                        ]
                    }
                },
                ""locker"": {
                    ""open"": true,
                    ""venue"": ""ceres"",
                    ""vault_id"": 202,
                    ""mass_kg"": 8000,
                    ""mass_limit_kg"": 50000,
                    ""volume_l"": 4000,
                    ""volume_limit_l"": 60000,
                    ""rate_minor"": 500,
                    ""rate_text"": ""5.00cr/day"",
                    ""arrears_minor"": 0,
                    ""arrears_text"": ""0.00cr"",
                    ""items"": [
                        { ""good"": ""metals"", ""label"": ""Refined Metals"", ""qty"": 8, ""movable_qty"": 8, ""unit"": ""t"", ""mass_kg"": 8000 }
                    ]
                },
                ""listings"": [
                    {
                        ""id"": 77,
                        ""side"": ""bid"",
                        ""good"": ""metals"",
                        ""good_label"": ""Refined Metals"",
                        ""vendor_name"": ""Occator Smelter"",
                        ""venue"": ""ceres"",
                        ""available_qty"": 25,
                        ""unit"": ""t"",
                        ""unit_price_minor"": 24000,
                        ""price_text"": ""240.00cr"",
                        ""is_personal"": true,
                        ""funded"": true
                    }
                ]
            }"));

            _hud = _root.AddComponent<TacSimHudController>();
            _hud.OnCommandSubmitted += cmd => _dispatched.Add(cmd);
            _hud.BuildHud();
            _hud.BindTradeState(_trade);

            _inventory = _root.AddComponent<TacSimInventoryModal>();
            _inventory.BuildModal(_root.transform, null);
            _inventory.BindTradeState(_trade);
            _inventory.OnTransferCommandRequested += cmd => _dispatched.Add(cmd);
        }

        [TearDown]
        public void TearDown()
        {
            if (_root != null) Object.DestroyImmediate(_root);
        }

        [Test]
        public void Formatters_EmitExactServerCommands_ForBidOtcOrgLotsAndLockerSell()
        {
            Assert.AreEqual(
                "+market/post lot#0123456789abcdef price=25000 days=14 to=Vex as=house_kestrel market=stickney",
                TacSimEconomyParsers.FormatPersonalPostCommand(
                    "lot#0123456789abcdef", 250m, 14, "Vex", "house_kestrel", "stickney"));

            Assert.AreEqual(
                "+market/bid tacsim:metal_ore qty=20 price=6500 into=202 days=5 to=#19 market=ceres",
                TacSimEconomyParsers.FormatPersonalBidCommand(
                    "metal_ore", 20, 65m, 202UL, 5, "#19", "ceres"));
            Assert.AreEqual(string.Empty, TacSimEconomyParsers.FormatPersonalBidCommand("metals", 0, 100m, 202UL));
            Assert.AreEqual(string.Empty, TacSimEconomyParsers.FormatPersonalBidCommand("metals", 5, 100m, 0UL));

            Assert.AreEqual("@inv/lot lot#0123456789abcdef", TacSimEconomyParsers.FormatInvLotInspectCommand("0123456789abcdef"));
            Assert.AreEqual("@inv/crystallize 101/metals=6/80", TacSimEconomyParsers.FormatInvCrystallizeCommand(101UL, "metals", 6, 80));
            Assert.AreEqual("@inv/crystallize 101/metals=6", TacSimEconomyParsers.FormatInvCrystallizeCommand(101UL, "metals", 6, 0));

            Assert.AreEqual("+market/sell 77=5 from=202", TacSimTradeAndShipState.FormatOneClickSellCommand(77UL, 5, false, 202UL));
            Assert.AreEqual("+market/sell 77=all from=202", TacSimTradeAndShipState.FormatOneClickSellCommand(77UL, 5, true, 202UL));
            Assert.AreEqual("+market/sell 77=all", TacSimTradeAndShipState.FormatOneClickSellCommand(77UL, 5, true));
        }

        [Test]
        public void TheLockerSellsToAPerson()
        {
            // Direct sell from Port Locker (`+market/sell 77=all from=202`) in Inventory Modal
            _inventory.SetLockerViewOpen(true);
            _inventory.RefreshContents();
            _dispatched.Clear();
            Assert.IsTrue(_inventory.TriggerLockerDirectSellForTests("metals"));
            Assert.AreEqual(1, _dispatched.Count);
            Assert.AreEqual("+market/sell 77=all from=202", _dispatched[0]);
        }
    }
}
