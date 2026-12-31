#if UNITY_EDITOR || TACSIM_CATALOG_RUNNER
using System;
using System.Linq;
using TacSim.Core;
using TacSim.World;

namespace TacSim.Tests
{
    /// <summary>The pictures of the page of one quest.</summary>
    internal static partial class ScreenPictures
    {
        private const string Ma = "Yusra \"Ma\" Petrossian";

        // A method, since the order of static fields over two files is not defined.
        private static ScreenPicture[] QuestPictures() => new[]
        {
            // Step 2 of the tour is handed in, and the same person has step 3.
            new ScreenPicture
            {
                Id = "quests-offer", At = "quest", Words = "Your ship is now equipped to carry surface prospecting rigs",
                Before = Asks(Rosalind, "#326", "turn_in", QuestFrames.Refit, () => QuestFrames.Frame(new[] { QuestFrames.InHand(QuestFrames.Tour, QuestFrames.Refit, 1, isTakerHere: true) }, null, QuestFrames.TourUpTo(1))),
                Go = Ways(Meet(Rosalind), PressOnPage("Complete quest"), Quests(() => QuestFrames.Frame(null, new[] { QuestFrames.Offer(QuestFrames.Tour, QuestFrames.FitOut) }, QuestFrames.TourUpTo(2)))),
            },
            new ScreenPicture
            {
                Id = "quests-offer-optional", At = "quest", Words = "Press again to send: declines Someone at the next table. This is for good.",
                Before = stage => stage.Server.Frames["tacsim.quests"] = QuestFrames.Frame(null, new[] { QuestFrames.Offer(QuestFrames.First, QuestFrames.Table), QuestFrames.Offer(QuestFrames.Port, QuestFrames.Movers) }),
                Go = Ways(Meet(Ma), PressOnPage("Decline")),
            },
            new ScreenPicture
            {
                Id = "quests-in-hand", At = "quest", Words = "In all, 5,000 cr of it a deposit that you get back",
                Before = FitsOut(0, 0, QuestFrames.FitOut, "buy_propellant"), Go = Ways(OpenQuestOf("#326")),
            },
            new ScreenPicture
            {
                Id = "quests-checking", At = "quest", Words = $"Checking with {Rosalind}, step 3 of 4...",
                Before = FitsOut(2, 2, QuestFrames.FitOut), Go = Ways(OpenQuestOf("#326"), PressOnPage("Verify and turn in")),
            },
            new ScreenPicture
            {
                Id = "quests-refused", At = "quest", Words = "You are deployed. Record this step when you are back.",
                Before = FitsOut(2, 2, QuestFrames.FitOut),
                Go = Ways(OpenQuestOf("#326"), PressOnPage("Verify and turn in"), stage => stage.Tell("sys", QuestFrames.Refusal("You are deployed. Record this step when you are back."))),
            },
            new ScreenPicture { Id = "quests-ready", At = "quest", Words = "Complete quest", Before = FitsOut(4, 0, QuestFrames.FitOut), Go = Ways(OpenQuestOf("#326")) },
            // On the pad: the ore is dug, and it is still in the rig outside.
            new ScreenPicture
            {
                Id = "quests-recover-rig", Room = "bridge", At = "quest", Words = "Recover rig first. The ore is still in the rig's hopper",
                Before = stage =>
                {
                    stage.Server.Frames.Remove("site.map");
                    stage.Server.Frames["tacsim.quests"] = QuestFrames.Frame(new[] { QuestFrames.InHand(QuestFrames.Tour, QuestFrames.Mining, 2, 1) }, null, QuestFrames.TourUpTo(3), "#201");
                },
                Go = Ways(ARigWithOreStandsOutside, stage => stage.Hud.QuestJournal.OpenQuestDialogByKey(QuestFrames.KeyOf(QuestFrames.Tour, QuestFrames.Mining))),
            },
            // The last step of the tour, and nobody here has another quest.
            new ScreenPicture
            {
                Id = "quests-complete", At = "quest", Words = "The entire solar corridor is now yours to chart.",
                Before = Asks(Ilse, "#318", "turn_in", QuestFrames.Return, () => QuestFrames.Frame(new[] { QuestFrames.InHand(QuestFrames.Tour, QuestFrames.Return, 1, isTakerHere: true) }, null, QuestFrames.TourUpTo(7))),
                Go = Ways(Meet(Ilse), PressOnPage("Complete quest"), Quests(() => QuestFrames.Frame(completed: QuestFrames.TourUpTo(8)))),
            },
            // The longest texts of the packs, with all of them open.
            new ScreenPicture
            {
                Id = "quests-long", At = "quest", Words = "You sold your first ore as it came out of the ground.", Top = "Have 50 tonnes of metal ore milled",
                Before = stage => stage.Server.Frames["tacsim.quests"] = QuestFrames.Frame(new[] { Milled() }, null, QuestFrames.TourUpTo(8)),
                Go = Ways(stage => stage.Hud.QuestJournal.OpenQuestDialogByKey(QuestFrames.KeyOf(QuestFrames.Tour, QuestFrames.Milling)), stage =>
                {
                    foreach (string row in new[] { "Refine", "Sell", "What this is about" }) PressOnPage(row)(stage);
                }),
            },
        };

        /// <summary>A person with a mark for this quest stands in the hall.</summary>
        private static Action<ScreenStage> Asks(string name, string id, string marker, string entry, Func<JsonNode> quests) => stage =>
        {
            Beside(id, name)(stage);
            stage.Server.Frames["tacsim.marks"]["marks"].AsArray().Add(QuestFrames.Mark(marker, QuestFrames.Tour, entry));
            stage.Server.Frames["tacsim.quests"] = quests();
        };

        /// <summary>
        /// The player has step 3 of the tour in hand, and stands before the person who takes it in. There is no license yet, the bay is empty, and the ship
        /// has no stores and no fuel.
        /// </summary>
        private static Action<ScreenStage> FitsOut(int recorded, int ready, string entry, params string[] alsoMet) => stage =>
        {
            Beside("#326", Rosalind)(stage);
            stage.Server.Frames["tacsim.quests"] = QuestFrames.Frame(new[] { QuestFrames.InHand(QuestFrames.Tour, entry, recorded, ready, isTakerHere: true, alsoMet) }, null, QuestFrames.TourUpTo(2));
            var operations = stage.Server.Frames["port.operations"];
            operations["license"] = JsonNode.Parse(@"{""authorized"":false,""status"":""none"",""can_buy"":true,""buy_blocked_text"":null,""fee_minor"":250000,""fee_text"":""2500.00cr"",""term_ic_days"":168,""grace_ic_days"":28}");
            var lease = operations["rigs"]["lease_offers"][0];
            lease["can_lease"] = JsonNode.FromBool(true);
            lease["lease_blocked_text"] = JsonNode.Null;
        };

        private static Action<ScreenStage> Meet(string name) => stage => stage.Use(InteractableKind.NpcActor, name);
        private static Action<ScreenStage> OpenQuestOf(string npc) => stage => stage.Hud.QuestJournal.OpenNpcQuestDialog(npc);
        private static Action<ScreenStage> Quests(Func<JsonNode> frame) => stage => stage.Push("tacsim.quests", frame());

        /// <summary>Presses an act of the page as the player does: a moment after its rows came.</summary>
        private static Action<ScreenStage> PressOnPage(string label) => stage =>
        {
            ScreenStage.AMoment();
            if (!stage.Hud.QuestJournal.QuestPanel.Press(label)) throw new InvalidOperationException($"the page has no act \"{label}\" that is on");
        };

        private static void ARigWithOreStandsOutside(ScreenStage stage)
        {
            TwoRigsAtWork(stage);
            stage.Push("tv.status", RecordedPortServer.RigProgressStatus(1, "out", "null", hull: 200));
            stage.Push("tv.status", RecordedPortServer.RigProgressStatus(2, "bay", "null", hull: 200));
        }

        /// <summary>Dov's quest, while the works mills the ore for it.</summary>
        private static JsonNode Milled()
        {
            var quest = QuestFrames.InHand(QuestFrames.Tour, QuestFrames.Milling, 0);
            quest["checkpoints"][0]["progress"] = JsonNode.Parse(@"{""have"":0,""need"":5,""pending"":5,""stage"":""supply""}");
            return quest;
        }
    }
}
#endif
