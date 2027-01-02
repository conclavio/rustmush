using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>The pilot's own condition in the dossier, against the recorded server.</summary>
    public sealed partial class TacSimPortFeedTests
    {
        private void IsHeld(long extractFromIc)
        {
            long now = _server.Frames["port.fleet"].Long("now_ic");
            _server.Frames["port.fleet"]["crew_status"] = JsonNode.Parse($@"{{ ""record_unreadable"":false, ""condition"":""fit"", ""in_custody"":true, ""extraction"":null, ""treatment"":null,
                ""location"":{{""kind"":""captured"",""carrier_id"":""#411"",""carrier_name"":""Salt Moth"",""captor_name"":""Vex"",""extract_from_ic"":{now + extractFromIc}}},
                ""can_extract"":{(extractFromIc > 0 ? "false" : "true")}, ""extract_blocked_text"":{(extractFromIc > 0 ? @"""Not yet.""" : "null")} }}");
        }

        [Test]
        public void ACaptivePastTheBound_AsksForExtraction_OnTheSecondPress()
        {
            IsHeld(0);
            OpenPilot();
            StringAssert.Contains("You are held aboard the Salt Moth, in the custody of Vex.", Pilot.Words);
            PressPilot(TacSimConditionRows.ExtractId);
            CollectionAssert.IsEmpty(_sent);
            StringAssert.Contains("Press again to send: asks a recovery service to negotiate your release.", Pilot.Words);
            PressPilot(TacSimConditionRows.ExtractId);
            PressPilot(TacSimConditionRows.ExtractId);
            CollectionAssert.AreEqual(new[] { "+sortie/extract" }, _sent);
        }

        [Test]
        public void ACaptiveBeforeTheBound_ReadsWhy_AndTheDossierAsksAgainWhenItPasses()
        {
            IsHeld(24 * 60);
            OpenPilot();
            Assert.AreEqual(TacSimKitState.Off, _coord.Hud.Dossier.ButtonOf(TacSimConditionRows.ExtractId).State);
            StringAssert.Contains("Not yet.", Pilot.Words);
            Follow();
            _server.Asked.Clear();
            Time.unscaledTime += 30f;
            Follow();
            CollectionAssert.IsEmpty(_server.Asked.Where(asked => asked.Contains("crew_status")));
            Time.unscaledTime += 32f;
            Follow();
            Assert.AreEqual(1, _server.Asked.Count(asked => asked.Contains("crew_status")));
        }

        [Test]
        public void WhenTheLastTryFailed_TheConditionStaysAndNothingGoes()
        {
            IsHeld(0);
            OpenPilot();
            _server.Refusal = TooFast;
            _coord.Hud.Dossier.Ask();
            Follow();
            _coord.Hud.Dossier.Draw();
            StringAssert.Contains("You are held aboard the Salt Moth", Pilot.Words);
            StringAssert.Contains("This may be out of date.", Pilot.Words);
            foreach (string id in new[] { TacSimConditionRows.ExtractId, TacSimPortActs.LicenseId }) Assert.AreEqual(TacSimKitState.Off, _coord.Hud.Dossier.ButtonOf(id).State, id);
        }
    }
}
