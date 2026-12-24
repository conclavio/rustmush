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
        public void TheCommandsAreSafe_AndShowInTheLog()
        {
            // Command validation & silent query hygiene
            Assert.AreEqual("+party/create Stickney Escort", TacSimSquadAndLogCommands.BuildPartyCreateCommand("Stickney Escort"));
            Assert.AreEqual(string.Empty, TacSimSquadAndLogCommands.BuildPartyCreateCommand("Bad\n@shutdown"));
            Assert.AreEqual("+party/role 4 Mitya=Gunner", TacSimSquadAndLogCommands.BuildPartyRoleCommand("Mitya", "Gunner", "4"));
            Assert.AreEqual("+party/role 4 #12=", TacSimSquadAndLogCommands.BuildPartyRoleCommand("Mitya (#12)", "", "4"), "somebody can paste the name as `+party` prints it");
            Assert.AreEqual(string.Empty, TacSimSquadAndLogCommands.BuildPartyRoleCommand("Mitya", "Gunner", null));
            Assert.AreEqual("+hull/box #91 24", TacSimSquadAndLogCommands.BuildBlackBoxCommand("#91", 24));
            Assert.AreEqual("+law/report 104 go", TacSimSquadAndLogCommands.BuildLawReportCommand("104"));
            Assert.AreEqual(string.Empty, TacSimSquadAndLogCommands.BuildLawReportCommand("104 go"));
            // The server's own rule for a category, and its lower case.
            Assert.AreEqual("+note me/route.plan-1=Buy ice", TacSimSquadAndLogCommands.BuildNoteWriteCommand(" Route.Plan-1 ", "Buy\r\nice "));
            StringAssert.EndsWith(new string('x', 2000), TacSimSquadAndLogCommands.BuildNoteWriteCommand("route", new string('x', 2000)));
            Assert.AreEqual("+note me/route_1=", TacSimSquadAndLogCommands.BuildNoteDeleteCommand("route_1"));
            // Without a text it would delete the note.
            Assert.AreEqual(string.Empty, TacSimSquadAndLogCommands.BuildNoteWriteCommand("route", " \n"));
            foreach (string bad in new[] { "bad/cat", "a=b", "two words", "", null, new string('x', 65) })
                Assert.AreEqual(string.Empty, TacSimSquadAndLogCommands.BuildNoteDeleteCommand(bad));

            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+party"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+hull/box #91 24"));
            // Their windows read feeds, so what a player asks for shows in the log.
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+law"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+notes"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+party/create Alpha"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+law/report 104 go"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+note me/route=hi"));
        }

        [Test]
        public void SocialModal_InvitesFromTheRoster()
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
            }
            finally
            {
                Object.DestroyImmediate(rootGo);
            }
        }
    }
}
