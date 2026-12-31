using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;

namespace TacSim.Tests
{
    /// <summary>
    /// A score of this client is advice: it shows no letter, and it never says that content is ready. Only
    /// the server's Check says that (Q-53-20 of doc 53). These tests read the studio's own sources, so that
    /// no view, summary or copied report brings a letter or a "ready" back. The web twin is
    /// browser-score-advice.test.ts.
    /// </summary>
    [TestFixture]
    public sealed class TacSimBrowserScoreAdviceTests
    {
        private static readonly (string Why, Regex Pattern)[] Rules =
        {
            ("a letter made from a score", new Regex(@"[<>]=?\s*[\d.]+\)?\s*\?\s*""[ABCDF]""|\breturn ""[ABCDF]""|[gG]rade\w* = ""[ABCDF]""")),
            ("a grade letter in the words", new Regex(@"\bGrade:?\s+(?:[ABCDF]\b|\{)")),
            ("a grade in the words", new Regex(@"\{[^{}]*[gG]rade\}")),
            ("a pack that is called ready", new Regex(@"\b(?:release|ship|fleet|PR|publish)[- ]ready\b|\bready for (?:PR|release)\b", RegexOptions.IgnoreCase)),
            ("a verdict that says ready", new Regex(@"""Ready""|\?\s*""ready""\s*:|\}\s+ready\b")),
        };

        /// <summary>Words and numbers that share the name: the quality of ore in a hold, and three states that are words.</summary>
        private static readonly string[] NotALetter =
        {
            "{grade}", "{preview.SafetyGrade}", "{p.Grade}", "{OverallGrade}", "{dashboard.OverallGrade}", "{failover.Grade}",
        };

        private static List<string> ShownVerdicts(string text)
        {
            foreach (string word in NotALetter) text = text.Replace(word, "{}");
            return Rules.Select(r => (r.Why, Hit: r.Pattern.Match(text))).Where(r => r.Hit.Success)
                .Select(r => $"{r.Why}: {r.Hit.Value}").ToList();
        }

        /// <summary>The studio: every model, and the views that show one.</summary>
        private static List<string> StudioSources()
        {
            string ui = Path.GetDirectoryName(TacSimDeadControlTests.RepoPath("Assets/_TacSim/Scripts/Runtime/UI/TacSimPrReadinessModel.cs"));
            return Directory.GetFiles(ui, "*.cs")
                .Where(p => Regex.IsMatch(p, @"(Model|View|ContentPrCoordinator|ContentStudioModal)\.cs$"))
                .ToList();
        }

        [Test]
        public void TheStudioShowsNoGradeLetterAndCallsNothingReady()
        {
            var sources = StudioSources();
            Assert.That(sources.Select(Path.GetFileName), Is.SupersetOf(new[]
            {
                "TacSimPrReadinessModel.cs", "TacSimComponentStudioView.cs", "TacSimContentStudioModal.cs",
            }));
            var found = sources.SelectMany(p => ShownVerdicts(
                    Regex.Replace(File.ReadAllText(p), @"(^|\s)//.*$", "$1", RegexOptions.Multiline))
                .Select(hit => $"{Path.GetFileName(p)}: {hit}"));
            Assert.That(found, Is.Empty);
        }

        [TestCase("public string Grade = \"F\";")]
        [TestCase("if (score >= 90) return \"A\";")]
        [TestCase("rep.Grade = rep.Score >= 90 ? \"A\" : \"B\";")]
        [TestCase("$\"Arena Suite Grade {rep.Grade} ({rep.Score}%)\"")]
        [TestCase("$\"Hardpoints ({LastLoadout.LoadoutReadinessGrade} 74%)\"")]
        [TestCase("$\"Arena '{id}' is not release-ready\"")]
        [TestCase("report.ReleaseReady ? \"Release Ready\" : \"Action Needed\"")]
        [TestCase("wave.ReadyToOpen ? \"Ready\" : \"Blocked\"")]
        [TestCase("row.ReadyForRelease ? \"ready\" : \"blocked\"")]
        [TestCase("$\"{ready}/{total} ready · 0e/0w\"")]
        public void TheSearchKnowsEachShapeThatALetterOrAReadyVerdictHad(string old)
        {
            Assert.That(ShownVerdicts(old), Is.Not.Empty);
        }
    }
}
