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
        public void SquadAndLogParser_ParsesParties_AndTheCommandsAreSafe()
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

            // Command validation & silent query hygiene
            Assert.AreEqual("+party/create Stickney Escort", TacSimSquadAndLogState.BuildPartyCreateCommand("Stickney Escort"));
            Assert.AreEqual(string.Empty, TacSimSquadAndLogState.BuildPartyCreateCommand("Bad\n@shutdown"));
            Assert.AreEqual("+party/role 4 Mitya=Gunner", TacSimSquadAndLogState.BuildPartyRoleCommand("Mitya", "Gunner", "4"));
            Assert.AreEqual("+hull/box #91 24", TacSimSquadAndLogState.BuildBlackBoxCommand("#91", 24));
            Assert.AreEqual("+law/report 104 go", TacSimSquadAndLogState.BuildLawReportCommand("104"));
            Assert.AreEqual(string.Empty, TacSimSquadAndLogState.BuildLawReportCommand("104 go"));
            // The server's own rule for a category, and its lower case.
            Assert.AreEqual("+note me/route.plan-1=Buy ice", TacSimSquadAndLogState.BuildNoteWriteCommand(" Route.Plan-1 ", "Buy\r\nice "));
            StringAssert.EndsWith(new string('x', 2000), TacSimSquadAndLogState.BuildNoteWriteCommand("route", new string('x', 2000)));
            Assert.AreEqual("+note me/route_1=", TacSimSquadAndLogState.BuildNoteDeleteCommand("route_1"));
            // Without a text it would delete the note.
            Assert.AreEqual(string.Empty, TacSimSquadAndLogState.BuildNoteWriteCommand("route", " \n"));
            foreach (string bad in new[] { "bad/cat", "a=b", "two words", "", null, new string('x', 65) })
                Assert.AreEqual(string.Empty, TacSimSquadAndLogState.BuildNoteDeleteCommand(bad));

            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+party"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+hull/box #91 24"));
            // Their windows read feeds, so what a player asks for shows in the log.
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+law"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+notes"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+party/create Alpha"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+law/report 104 go"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+note me/route=hi"));
        }

        [Test]
        public void SocialModal_InvitesFromTheRoster_AndAcceptsAnInvitation()
        {
            var rootGo = new GameObject("WavePSocialSquadModalRoot");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();
                Assert.IsNotNull(hud.SocialModal);

                var sent = new List<string>();
                hud.SocialModal.OnCommandRequested += c => sent.Add(c);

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
            }
            finally
            {
                Object.DestroyImmediate(rootGo);
            }
        }
    }
}
