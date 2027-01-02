using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;

namespace TacSim.Tests
{
    public sealed class TacSimRaiderWordsTests
    {
        [Test]
        public void BothRaidedSites_HaveTheLineOfTheServersFigures()
        {
            Assert.AreEqual("Raiders: Skulk Syndicate, led by Varga Teodor. Where raids are on, up to 2 armed hulls may land while 3 or more units are out here and the rigs there carry 1 t of ore or more, at most once in 30 min (12 game hours).",
                TacSimRaiderWords.Of("ahuna"));
            StringAssert.StartsWith("Raiders: Reach Reavers, led by Oda Marrin. Where raids are on", TacSimRaiderWords.Of("urvara"));
            foreach (string site in TacSimReference.PortIds.Except(new[] { "ahuna", "urvara" }).Concat(new[] { null, string.Empty, "nowhere" }))
                Assert.IsTrue(TacSimRaiderWords.Of(site) == null && TacSimRaiderWords.Markup(site).Length == 0, $"{site}: no line, and no word that it is safe");
        }

        [Test]
        public void TheFigures_AreThoseOfTheReference()
        {
            var other = JsonNode.Parse(@"[{ ""site"": ""occator"", ""organization"": ""A"", ""leader"": ""B"", ""hulls"": 5, ""presence_flights"": 4, ""ore_kg"": 7000, ""cooldown_ic_secs"": 86400 }]");
            Assert.AreEqual("Raiders: A, led by B. Where raids are on, up to 5 armed hulls may land while 4 or more units are out here and the rigs there carry 7 t of ore or more, at most once in 1 h (1 game day).", TacSimRaiderWords.Of("occator", other));
            Assert.IsNull(TacSimRaiderWords.Of("ahuna", other));
        }
    }
}
