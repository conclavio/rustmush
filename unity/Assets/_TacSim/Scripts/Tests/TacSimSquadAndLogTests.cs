using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Net;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    public sealed class TacSimSquadAndLogTests
    {
        [Test]
        public void SquadAndLogParser_ParsesPartyLawBlackBoxNotesAndValidatesCommands()
        {
            var state = new TacSimSquadAndLogState();

            Assert.IsTrue(state.IngestOutput(
                "Parties you are in:\n" +
                "  4 Stickney Escort — forming, led by Nadia\n" +
                "      Nadia [Lead], Mitya [Gunner]\n" +
                "      invited: Leila, Dov\n" +
                "  5 Belt Survey — locked to a job, led by Mitya\n" +
                "      Mitya, Nadia\n" +
                "Invitations:\n" +
                "  9 Isidis Run — from Ilse (+party/accept 9 or +party/decline 9)"));

            Assert.AreEqual(2, state.Snapshot.Parties.Count);
            Assert.AreEqual("4", state.Snapshot.Parties[0].Id);
            Assert.AreEqual(2, state.Snapshot.Parties[0].Members.Count);
            Assert.AreEqual("Gunner", state.Snapshot.Parties[0].Members[1].Role);
            Assert.AreEqual(2, state.Snapshot.Parties[0].Invited.Count);
            Assert.IsTrue(state.Snapshot.Parties[1].IsLocked);
            Assert.AreEqual(1, state.Snapshot.Invitations.Count);
            Assert.AreEqual("9", state.Snapshot.Invitations[0].PartyId);

            Assert.IsTrue(state.IngestOutput(
                "Your receipts of private sales of restricted goods:\n" +
                "  sale 104: bought 5 munitions at stickney\n" +
                "  sale 98: sold 2 explosives at ceres (reported)"));
            Assert.AreEqual(2, state.Snapshot.LawReceipts.Count);
            Assert.IsFalse(state.Snapshot.LawReceipts[0].Reported);
            Assert.IsTrue(state.Snapshot.LawReceipts[1].Reported);

            Assert.IsTrue(state.IngestOutput(
                "Report Smuggler for that sale. You hand over the goods you bought. To file the report, type: +law/report 104 go"));
            Assert.AreEqual("104", state.Snapshot.PendingReportPreviewQuote);

            state.PrepareFreshBlackBoxQuery();
            Assert.IsTrue(state.IngestOutput(
                "2142-06-01 08:00 out · surface from the bay of Phoenix\n" +
                "  Valkyrie · Class I · ungoverned · license active · seal 9f8e7d6c\n" +
                "2142-06-01 11:30 in · returned\n" +
                "… and 12 earlier lines are sealed in the box."));
            Assert.AreEqual(2, state.Snapshot.BlackBoxTrips.Count);
            Assert.IsTrue(state.Snapshot.BlackBoxTrips[0].Ungoverned);
            StringAssert.Contains("9f8e7d6c", state.Snapshot.BlackBoxTrips[0].SealDetail);
            StringAssert.Contains("12 earlier lines", state.Snapshot.BlackBoxFooter);

            Assert.IsTrue(state.IngestOutput(
                "Your notes:\n" +
                "  route           [approved]  Stickney propellant run pays best.\n" +
                "  contacts        [unapproved]  Ask Ilse about Dray-P lease."));
            Assert.AreEqual(2, state.Snapshot.Notes.Count);
            Assert.IsTrue(state.Snapshot.Notes[0].Approved);
            Assert.IsFalse(state.Snapshot.Notes[1].Approved);

            // Command validation & silent query hygiene
            Assert.AreEqual("+party/create Stickney Escort", TacSimSquadAndLogState.BuildPartyCreateCommand("Stickney Escort"));
            Assert.AreEqual(string.Empty, TacSimSquadAndLogState.BuildPartyCreateCommand("Bad\n@shutdown"));
            Assert.AreEqual("+party/role 4 Mitya=Gunner", TacSimSquadAndLogState.BuildPartyRoleCommand("Mitya", "Gunner", "4"));
            Assert.AreEqual("+hull/box #91 24", TacSimSquadAndLogState.BuildBlackBoxCommand("#91", 24));
            Assert.AreEqual("+note me/route_1=Buy ice", TacSimSquadAndLogState.BuildNoteWriteCommand("me", "route_1", "Buy ice"));
            Assert.AreEqual(string.Empty, TacSimSquadAndLogState.BuildNoteWriteCommand("me", "bad/cat", "nope"));

            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+party"));
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+law"));
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+hull/box #91 24"));
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+notes"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+party/create Alpha"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+law/report 104 go"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+note me/route=hi"));
        }

        [Test]
        public void SocialModal_FiveTabSquadAndLogDesk_HydratesUiAndDispatchesSanitizedActions()
        {
            var rootGo = new GameObject("WavePSocialSquadModalRoot");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();
                Assert.IsNotNull(hud.SocialModal);

                var sent = new List<string>();
                hud.SocialModal.OnCommandRequested += c => sent.Add(c);
                hud.SocialModal.SetActiveHullId("#91");

                // 1. WHO tab has 1-click Invite button
                hud.SocialModal.ApplyWhoEntries(new List<MushWhoEntry>
                {
                    new MushWhoEntry { Name = "Mitya", Doing = "Docking" }
                });
                Assert.IsTrue(hud.SocialModal.ClickWhoInviteForTests(0));
                CollectionAssert.Contains(sent, "+party/invite Mitya");

                // 2. Party/Squad tab auto-queries +party, renders cards & dispatches accept
                sent.Clear();
                hud.SocialModal.SetOpen(true, SocialModalTab.PartySquad);
                CollectionAssert.Contains(sent, "+party");

                hud.SocialModal.IngestMailReadOutput(
                    "Parties you are in:\n  4 Stickney Escort — forming, led by Nadia\n      Nadia [Lead], Mitya [Gunner]\n" +
                    "Invitations:\n  9 Isidis Run — from Ilse (+party/accept 9 or +party/decline 9)",
                    string.Empty);
                Assert.AreEqual(1, hud.SocialModal.VisiblePartyCardCount);
                Assert.AreEqual(1, hud.SocialModal.VisibleInviteCardCount);

                sent.Clear();
                Assert.IsTrue(hud.SocialModal.ClickInviteAcceptForTests(0));
                CollectionAssert.Contains(sent, "+party/accept 9");

                // 3. Log & Law tab auto-queries +law, +notes, +hull/box #91 24 and renders preview/confirm/delete
                sent.Clear();
                hud.SocialModal.SelectTab(SocialModalTab.LogAndLaw, autoRefresh: true);
                CollectionAssert.Contains(sent, "+law");
                CollectionAssert.Contains(sent, "+notes");
                CollectionAssert.Contains(sent, "+hull/box #91 24");

                hud.SocialModal.IngestMailReadOutput(
                    "2142-06-01 08:00 out · surface from the bay of Phoenix\n" +
                    "  Valkyrie · Class I · governed · license active · seal 1a2b3c4d\n" +
                    "Your receipts of private sales of restricted goods:\n  sale 104: bought 5 munitions at stickney\n" +
                    "Report Smuggler for that sale. You hand over the goods you bought. To file the report, type: +law/report 104 go\n" +
                    "Your notes:\n  route           [approved]  Stickney propellant run.",
                    string.Empty);

                StringAssert.Contains("1a2b3c4d", hud.SocialModal.BlackBoxSnapshot);
                Assert.AreEqual(1, hud.SocialModal.VisibleLawReceiptCount);
                Assert.IsTrue(hud.SocialModal.IsLawPreviewVisible);
                Assert.AreEqual(1, hud.SocialModal.VisibleNoteRowCount);

                sent.Clear();
                Assert.IsTrue(hud.SocialModal.ClickLawPreviewForTests(0));
                Assert.IsTrue(hud.SocialModal.ClickLawConfirmForTests());
                // Review T-15 / B-28: First click arms note delete; second click executes `+note me/route=`.
                Assert.IsTrue(hud.SocialModal.ClickNoteDeleteForTests(0));
                CollectionAssert.DoesNotContain(sent, "+note me/route=");
                Assert.IsTrue(hud.SocialModal.ClickNoteDeleteForTests(0));
                CollectionAssert.Contains(sent, "+law/report 104");
                CollectionAssert.Contains(sent, "+law/report 104 go");
                CollectionAssert.Contains(sent, "+note me/route=");
            }
            finally
            {
                Object.DestroyImmediate(rootGo);
            }
        }
    }
}
