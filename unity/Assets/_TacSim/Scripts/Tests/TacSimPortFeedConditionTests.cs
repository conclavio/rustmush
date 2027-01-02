using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>The pilot's own condition on the character sheet, against the recorded server.</summary>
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
            OpenClient();
            _coord.Hud.CharacterSheet.SetOpen(true);
            Follow();
            _coord.Hud.CharacterSheet.RefreshContents();
            _sent.Clear();
            StringAssert.Contains("You are held aboard the Salt Moth (#411), in the custody of Vex.", _coord.Hud.CharacterSheet.PilotSummarySnapshot);
            var extract = Extract;
            extract.onClick.Invoke();
            CollectionAssert.IsEmpty(_sent);
            Assert.AreEqual("CONFIRM", Label(extract));
            StringAssert.Contains("Confirm: Ask a recovery service to negotiate your release", _coord.Hud.CharacterSheet.PilotSummarySnapshot);
            extract.onClick.Invoke();
            extract.onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "+sortie/extract" }, _sent);
        }

        [Test]
        public void ACaptiveBeforeTheBound_ReadsWhy_AndTheSheetAsksAgainWhenItPasses()
        {
            IsHeld(24 * 60);
            OpenClient();
            _coord.Hud.CharacterSheet.SetOpen(true);
            Follow();
            _coord.Hud.CharacterSheet.RefreshContents();
            Follow();
            Assert.IsFalse(Extract.interactable);
            StringAssert.Contains("Not yet.", _coord.Hud.CharacterSheet.PilotSummarySnapshot);
            _server.Asked.Clear();
            Time.unscaledTime += 30f;
            Follow();
            CollectionAssert.IsEmpty(_server.Asked.Where(asked => asked.Contains("crew_status")));
            Time.unscaledTime += 32f;
            Follow();
            Assert.AreEqual(1, _server.Asked.Count(asked => asked.Contains("crew_status")));
        }
    }
}
