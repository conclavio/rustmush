#if UNITY_EDITOR || TACSIM_CATALOG_RUNNER
using System;
using System.Linq;
using TacSim.Arena;
using TacSim.Core;
using TacSim.UI;
using UnityEngine.UI;

namespace TacSim.Tests
{
    internal static partial class ScreenPictures
    {
        // ---- A fight on the ground: the order to the player, the squad, the rules and the mind ----

        private static ScreenPicture[] FightCommandPictures() => new[]
        {
            // A leader of six with an answer, a target and eleven contacts: the crowded case of the column.
            Commands("squad-leader", "Order sent to RE: withdraw.", SixSlots, stage =>
            {
                var fight = stage.Hud.Fight;
                fight.SlotPicked = null;
                GiveOrder(stage, "screen", null, "Order sent; delivery and acknowledgement are reported separately.");
                fight.SlotPicked = "5";
                GiveOrder(stage, "withdraw", null, "Order sent; delivery and acknowledgement are reported separately.");
            }),
            Commands("squad-two", "to red-2", () => FightFrames.Hold, stage => stage.Hud.Fight.SquadPicked = "red-2"),
            Commands("squad-ordered", "It stands for 10 minutes", () => FightFrames.Hold, stage => GiveOrder(stage, "screen", null, Screened)),
            Commands("squad-run-out", "has run out", () => FightFrames.Hold, stage =>
            {
                GiveOrder(stage, "hold", null, "Ordered red-1 and red-2 to hold: it stops where it stands and fires nothing. It stands for 10 minutes or until your next order to it.");
                stage.Tell("sys", SystemLine("arena", "Squad red-1: your hold order has run out; back on their minds."));
            }),
            Commands("squad-holds-fire", "to red-1", () => FightFrames.Hold.With(@"{ ""lock"": null }"), stage => (stage.Hud.Fight.TheyHoldFire, stage.Hud.Fight.SquadPicked) = (true, "red-1")),
            Commands("squad-places", "North Barn", () => FightFrames.Hold, stage => SquadOf(stage).ButtonOf("advance").Button.onClick.Invoke()),
            Commands("squad-support", "Søndergaard-Achebe", SixSlots, stage => SquadOf(stage).ButtonOf("support").Button.onClick.Invoke()),
            Commands("squad-pair", "POD PAIR", () => FightFrames.Hold.With(@"{ ""leads"": false, ""command"": { ""squads"": [], ""wingman"": ""RF"" } }")),
            Commands("squad-to-me", "ORDER FROM", () => FightFrames.Detachment),
            Commands("squad-to-me-short", "ORDER FROM", () => ToMe("SUPPORT RD", null)),
            Commands("squad-answered", "you answered Wilco", () => ToMe("ADVANCE 64,97", "wilco")),
            Commands("squad-refused", "You hold orders on 4 squad(s) already", () => FightFrames.Hold, stage => GiveOrder(stage, "hold", null, "You hold orders on 4 squad(s) already; wait for one to run out, or RELEASE one.", "error")),
            Commands("squad-unread", "The squad cannot be read", () =>
            {
                var frame = FightFrames.Detachment;
                frame["detachment"]["term"] = JsonNode.FromString("seven");
                return frame;
            }),
            Commands("rules-none", "No rules", () => FightFrames.Hold.With(@"{ ""rules"": [] }").With(Minds), OpenDrawer),
            Commands("rules-four", "Remove 3 fire rules", () => FightFrames.Hold.With($@"{{ ""rules"": [{Rules(4)}] }}").With(Minds), OpenDrawer),
            Commands("rules-six", "Remove all", () => FightFrames.Hold.With($@"{{ ""rules"": [{Rules(6)}] }}").With(Minds.Replace(@"""core"": ""II""", @"""core"": ""III""")), OpenDrawer),
            Commands("rules-no-room", "Needs 2 free slots, 1 is free.", () => FightFrames.Hold.With($@"{{ ""rules"": [{Rule(1, "lock", "", "locks the nearest hostile while nothing is locked")}] }}").With(Minds.Replace(@"""core"": ""II""", @"""core"": ""I""").Replace(@"""next_switch_ms"": null", @"""next_switch_ms"": 99999999")), OpenDrawer),
            Commands("rules-rom", "This machine flies its built-in mind.", () => FightFrames.Hold.With(Minds.Replace(@"""class"": ""II""", @"""class"": ""0""")), OpenDrawer),
            Commands("rules-percent", "90%", () => FightFrames.Hold.With(@"{ ""rules"": [] }").With(Minds), OpenDrawer, stage => DrawerOf(stage).Percent.Button.onClick.Invoke()),
            // An order that waits keeps its card, and the drawer stands under it.
            Commands("rules-and-order", "RULES AND MIND", () => FightFrames.Detachment.With($@"{{ ""rules"": [{Rules(4)}] }}"), OpenDrawer),
            // The older windows that have the acts of a fight too. They keep their look.
            InWindow("fight-palette", "palette", "Engage, to red-2", stage =>
            {
                stage.Hud.Fight.SquadPicked = "red-2";
                stage.Hud.CommandPalette.SetOpen(true);
                stage.Hud.GetComponentsInChildren<InputField>(true).First(field => field.transform.parent.name == "CommandPaletteModal").text = "to red-2";
            }),
            InWindow("fight-directory", "directory DeckDirectory", "the zone to hold", stage =>
            {
                stage.Hud.OpsDirectory.SelectTab(OpsDirectoryTab.DeckDirectory);
                stage.Hud.OpsDirectory.SetOpen(true);
            }),
            InWindow("fight-directory-now", "directory ActiveOps", "IN A MATCH", stage =>
            {
                stage.Hud.OpsDirectory.SelectTab(OpsDirectoryTab.ActiveOps);
                stage.Hud.OpsDirectory.SetOpen(true);
            }),
            InWindow("fight-signals", "world SignalContacts", "ON YOUR SENSORS", stage => stage.Hud.SceneIntelModal.SetOpen(true)),
        };

        private static ScreenPicture InWindow(string id, string at, string words, Action<ScreenStage> open)
        {
            var picture = Commands(id, words, () => FightFrames.Hold, open);
            picture.At = at;
            return picture;
        }

        internal static TacSimSquadCard SquadOf(ScreenStage stage) => (TacSimSquadCard)stage.Hud.Fight.PartOf(TacSimFightPlace.Squad);
        internal static TacSimRulesDrawer DrawerOf(ScreenStage stage) => (TacSimRulesDrawer)stage.Hud.Fight.PartOf(TacSimFightPlace.Drawer);
        private static void OpenDrawer(ScreenStage stage) => stage.Hud.Fight.DrawerIsOpen = true;

        private const string Screened = "Ordered red-1 and red-2 to screen 090°: it holds where it stands, faces 090° and fires on what comes inside its arc without giving chase. It stands for 10 minutes or until your next order to it.";
        /// <summary>A mind of three profiles in a core of four slots.</summary>
        private const string Minds = @"{ ""posture"": ""return"", ""mind"": { ""name"": ""Standard Doctrine"", ""profiles"": [""Line"", ""Hunter"", ""Anchor""], ""active"": 0, ""class"": ""II"", ""core"": ""II"", ""off"": false, ""next_switch_ms"": null } }";

        private static void GiveOrder(ScreenStage stage, string what, string with, string answer, string tag = "arena")
        {
            stage.Hud.Fight.Acts.Press(stage.Hud.Fight.Order(what, with));
            stage.Tell("sys", SystemLine(tag, answer));
            stage.Pass(50);
        }

        internal static JsonNode SystemLine(string tag, string words) => JsonNode.Parse($@"[{{ ""text"": ""{words}"", ""tag"": ""{tag}"" }}]");

        private static string Rule(int slot, string does, string gun, string text, string aim = "best_hostile") =>
            $@"{{ ""slot"": {slot}, ""text"": ""{text}"", ""rule"": {{ ""action"": ""{does}"", ""condition"": {{ ""weapon"": ""{gun}"", ""target"": {{ ""target"": ""{aim}"" }} }} }} }}";

        /// <summary>Three fire rules and a lock rule, and with six two of the longest sentences that the server has recorded.</summary>
        internal static string Rules(int count) => string.Join(",", new[]
        {
            Rule(1, "fire", "cannon", "cannon fires at your identified hostile lock when its chance to hit is at least 60%"),
            Rule(2, "fire", "machine_gun", "machine_gun fires at your identified hostile lock when its chance to hit is at least 60%"),
            Rule(3, "fire", "cannon", "cannon fires at your identified lock when its chance to hit is at least 60% and the target shows its side or rear and cannon keeps 8 round(s)", "lock"),
            Rule(4, "lock", "", "locks the nearest hostile while nothing is locked"),
            Rule(5, "fire", "machine_gun", "machine_gun fires at your identified lock when its chance to hit is at least 40% and the target shows its side or rear and machine_gun keeps 120 round(s)", "lock"),
            Rule(6, "hold", "cannon", "cannon holds fire at your identified lock when its chance to hit is under 30% and the target shows its front and cannon keeps 4 round(s)", "lock"),
        }.Take(count));

        private static JsonNode ToMe(string objective, string response)
        {
            var frame = FightFrames.Detachment;
            frame["detachment"]["my_order"]["objective"] = JsonNode.FromString(objective);
            if (response != null) frame["detachment"]["my_order"]["response"] = JsonNode.FromString(response);
            return frame;
        }

        /// <summary>The player leads a detachment of six, one of them another player with a long name, and has eleven contacts.</summary>
        internal static JsonNode SixSlots()
        {
            var frame = FightFrames.Hold;
            string own = frame.Str("callsign");
            var calls = new[] { own, "RB", "RC", "RD", "RE", "RG" };
            string slots = string.Join(",", calls.Select((call, i) => $@"{{ ""slot"": {i + 1}, ""callsign"": ""{call}"", ""pilot"": {(i == 0 ? @"""Aster""" : i == 4 ? @"""Margit Søndergaard-Achebe""" : "null")}, ""controller"": ""{(i == 0 || i == 4 ? "player" : "automated")}"", ""order_prefill"": ""ORDER DT:7:2:1 {i + 1} "" }}"));
            frame.With($@"{{ ""command"": null, ""detachment"": {{ ""id"": ""7"", ""revision"": ""2"", ""term"": ""1"", ""leader_slot"": 1, ""all_order_prefill"": ""ORDER DT:7:2:1 ALL "", ""slots"": [{slots}], ""my_order"": null, ""wilco_command"": null, ""negative_command"": null }} }}");
            var contacts = frame["contacts"].AsArray();
            var first = contacts.First(one => one.Str("relation") == "hostile").Clone();
            for (int i = contacts.Count; i < 11; i++)
            {
                var more = first.Clone().With($@"{{ ""id"": ""{i:x16}"", ""designator"": ""{(i < 8 ? "B" : "X")}{(char)('N' + i)}"", ""relation"": ""{(i < 8 ? "hostile" : i < 10 ? "unknown" : "neutral")}"", ""range_m"": {300 + 37 * i}, ""cell"": [{150 + i}, {90 + 2 * i}] }}");
                contacts.Add(more);
            }
            return frame;
        }

        /// <summary>The room is a pod of the simulator center. The one that all three clients share says nothing of it, as a field does.</summary>
        private static void InACenterPod(ScreenStage stage)
        {
            var room = stage.Parts["rooms"]["simulator"].Clone();
            room["ambient"]["tacsim"] = JsonNode.Parse(@"{ ""mode"": ""simulator"", ""room"": ""pod"", ""in_pod"": true, ""match_state"": ""running"", ""ai_fill"": 6, ""my_team"": ""red"" }");
            stage.Tell("room", room);
        }

        private static ScreenPicture Commands(string id, string words, Func<JsonNode> frame, params Action<ScreenStage>[] then)
        {
            Action<ScreenStage> sit = stage =>
            {
                InACenterPod(stage);
                FightFrames.Sit(stage, frame(), FightFrames.Ground);
            };
            return new ScreenPicture { Id = id, Room = "simulator", At = "SimulatorArena", Words = words, Go = new[] { sit }.Concat(then).ToArray() };
        }
    }
}
#endif
