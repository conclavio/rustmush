using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>The prospecting license in the dossier, against the recorded server.</summary>
    public sealed partial class TacSimPortFeedTests
    {
        private TacSimPilotPage Pilot => (TacSimPilotPage)_coord.Hud.Dossier.PageOf(TacSimDossierPage.Pilot);

        /// <summary>The client with the dossier open at its first page.</summary>
        private void OpenPilot()
        {
            DossierStandIn.Use();
            OpenClient();
            Follow();
            _coord.Hud.OpenDossier(TacSimDossierPage.Pilot);
            Follow();
            _coord.Hud.Dossier.Draw();
            _sent.Clear();
        }

        /// <summary>Presses the button of this act.</summary>
        /// <returns>False when it is off.</returns>
        private bool PressPilot(string id)
        {
            Time.unscaledTime += 1f;
            var button = _coord.Hud.Dossier.ButtonOf(id).Button;
            if (button.interactable) button.onClick.Invoke();
            return button.interactable;
        }

        // ---- The license --------------------------------------------------------------------------------

        [Test]
        public void TheDossierBuysATermOfTheLicenseWithTheServersPrice()
        {
            var license = Section("port.operations", "license");
            OpenPilot();
            StringAssert.Contains("IN FORCE", Pilot.Words);
            PressPilot(TacSimPortActs.LicenseId);
            CollectionAssert.IsEmpty(_sent);
            StringAssert.Contains($"Press again to send: pays {TacSimKitWords.Credits(license.Long("fee_minor"))} for 7 days (168 game days) of the prospecting license", Pilot.Words);
            PressPilot(TacSimPortActs.LicenseId);
            PressPilot(TacSimPortActs.LicenseId);
            CollectionAssert.AreEqual(new[] { "+license/buy go" }, _sent);
            license.RemoveKey("fee_text");
            Hint("license", "port.operations");
            _coord.Hud.Dossier.Draw();
            Assert.AreEqual(TacSimKitState.Off, _coord.Hud.Dossier.ButtonOf(TacSimPortActs.LicenseId).State);
            StringAssert.Contains("The server did not say all of its terms.", Pilot.Words);
        }

        [Test]
        public void ALicenseThatDoesNotReadIsNoMissingOne()
        {
            Set(Section("port.operations", "license"), @"{""record_unreadable"":true,""status"":null,""authorized"":null}");
            OpenPilot();
            StringAssert.Contains("CANNOT BE READ", Pilot.Words);
            StringAssert.DoesNotContain("Runs out in", Pilot.Words);
            Assert.IsNull(TacSimTreasury.LicenseStands(Trade.Charter.License).Valid);
        }

        [Test]
        public void WhenATermRunsOutOnTheScreen_TheServerIsAskedAndNotAtEveryDraw()
        {
            Set(Section("port.operations", "license"), @"{""remaining_ic_secs"":2400}");
            OpenPilot();
            _server.Asked.Clear();
            _coord.Hud.Dossier.Draw();
            Follow();
            Assert.AreEqual(0, _server.Asked.Count(asked => asked.Contains("license")));
            Time.unscaledTime += 101f;
            // It can still say so, when its clock is a little behind.
            Set(Section("port.operations", "license"), @"{""remaining_ic_secs"":0}");
            for (int i = 0; i < 3; i++)
            {
                _coord.Hud.Dossier.Draw();
                Follow();
            }
            Assert.AreEqual(1, _server.Asked.Count(asked => asked.Contains("license")));
        }
    }
}
