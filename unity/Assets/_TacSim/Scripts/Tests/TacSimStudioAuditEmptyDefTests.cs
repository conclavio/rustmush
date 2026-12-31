using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    [TestFixture]
    public sealed class TacSimStudioAuditEmptyDefTests
    {
        // B-419: an entry with no definition fails the checks an empty one fails.
        [Test]
        public void AnEntryWithNoDefinitionIsNotClean()
        {
            var none = JsonNode.Parse("{}")["def"];
            var gun = TacSimGroundWeaponAuditModel.Analyze(none);
            var emptyGun = TacSimGroundWeaponAuditModel.Analyze(JsonNode.NewObject());
            Assert.AreEqual(5, gun.Findings.FindAll(f => f.Severity == "error").Count);
            Assert.AreEqual(emptyGun.HealthScore, gun.HealthScore);
            var sensor = TacSimSensorEwMatrixModel.Analyze(none);
            var emptySensor = TacSimSensorEwMatrixModel.Analyze(JsonNode.NewObject());
            Assert.IsNotEmpty(sensor.Findings);
            Assert.AreEqual(emptySensor.Findings.Count, sensor.Findings.Count);
        }

        // B-416: each press adds a good that the recipe does not name yet.
        [Test]
        public void ARecipeGetsADifferentGoodEachPress()
        {
            var catalog = ContentStudioCatalog.Empty();
            catalog.Goods.Add(new StudioGoodEntry { Id = "metals" });
            catalog.Goods.Add(new StudioGoodEntry { Id = "volatiles" });
            var doc = JsonNode.Parse(@"{""manifest"":{""id"":""tacsim.industry.t"",""version"":1},
                ""entries"":{""tacsim.recipe.t"":{""kind"":""recipe"",""def"":{""inputs"":[],""outputs"":[],""work_units"":1}}}}");
            var host = new GameObject("HostRecipeLines");
            try
            {
                var view = new TacSimComponentStudioView(host.transform, null, (d, _) => doc = d);
                view.Refresh(doc, "tacsim.recipe.t", catalog);
                view.TriggerAction(1);
                view.Refresh(doc, "tacsim.recipe.t", catalog);
                view.TriggerAction(1);
                view.Refresh(doc, "tacsim.recipe.t", catalog);
                var inputs = doc["entries"]["tacsim.recipe.t"]["def"]["inputs"].AsArray();
                Assert.AreEqual("metals|volatiles", string.Join("|", inputs.ConvertAll(l => l.Str("commodity", ""))));
                view.TriggerAction(2);
                StringAssert.Contains("already in this recipe", view.TelemetryText);
                Assert.AreEqual(0, doc["entries"]["tacsim.recipe.t"]["def"]["outputs"].Count);
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }
    }
}
