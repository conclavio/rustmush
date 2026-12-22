// Holds what Unity's studio tools write to the golden files that the web test
// `studio-preset-goldens.test.ts` writes in `crates/tacsim/tests/support/studio_presets/` and that the
// Rust module `studio_presets` runs through the server's own Check and Publish.
using System;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;

namespace TacSim.Tests
{
    [TestFixture]
    public sealed class TacSimStudioPresetGoldenTests
    {
        /// <summary>Compare each case of a tool with what <paramref name="build"/> makes of the shipped file.</summary>
        private static void Holds(string tool, Func<string, JsonNode, JsonNode> build)
        {
            var cases = TacSimContentWizardGoldenTests.Read("tests", "support", "studio_presets", tool + ".json")["cases"].AsArray();
            Assert.IsNotEmpty(cases);
            foreach (var one in cases)
            {
                var file = one["files"][0];
                string path = file.Str("repo_path");
                var made = build(one.Str("name"), TacSimContentWizardGoldenTests.Read(("content/" + path).Split('/')));
                TacSimContentWizardGoldenTests.AssertSame(TacSimContentWizardGoldenTests.Whole(file), made, tool + " " + one.Str("name"));
            }
        }

        [Test]
        public void TradeLeg() => Holds("trade_leg", (name, lane) =>
        {
            JsonNode Leg(string good, double ask, double bid, string seller = null, string buyer = null)
            {
                var doc = TacSimCorridorVoyageModel.UpsertCorridorTradeLeg(
                    lane, "ceres_port", "stickney_port", good, ask, bid, out string refusal,
                    buyVendorOrg: seller, sellVendorOrg: buyer);
                Assert.IsNull(refusal);
                return doc;
            }
            switch (name)
            {
                case "first_vendors": return Leg("carbon_feedstock", 9.55, 14.2);
                case "named_vendors": return Leg("metals", 210, 285, "coop", "stickney_yards");
                default: return Leg("metals", 180.55, 243);
            }
        });

        [Test]
        public void StarterMinds()
        {
            foreach (var mind in TacSimContentWizardGoldenTests.Read("tests", "support", "studio_presets", "starter_minds.json")["minds"].AsArray())
                Assert.AreEqual(mind.Str("source"), TacSimMindScriptModel.BuildStarterTemplate(mind.Str("kind")), mind.Str("kind"));
        }

        [Test]
        public void OuterBodies() => Holds("outer_bodies", (name, sky) =>
        {
            string[] step = name.Split(' ');
            switch (step[0])
            {
                case "preset": return TacSimOuterBodiesModel.StampOuterBodyPreset(sky, step[1], out _);
                case "add": return TacSimOuterBodiesModel.AddOuterBody(sky, out _, "", step[1]);
                case "duplicate": return TacSimOuterBodiesModel.DuplicateOuterBody(sky, step[1], out _);
                default:
                    return TacSimOuterBodiesModel.UpdateOuterBodyMetadata(
                        sky, step[1], orbitAu: 2.7, phaseDegAtEpoch: 50.0, recalcKeplerPeriod: true);
            }
        });
    }
}
