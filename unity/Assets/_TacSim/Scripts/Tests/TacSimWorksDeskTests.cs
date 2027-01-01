using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;

namespace TacSim.Tests
{
    /// <summary>
    /// The register of end users as the World window shows it. `works_desk_words.json` holds it to the words of the web and the terminal. Its other desks
    /// are theirs: the works, the yard and the core shop have pages and words of their own here.
    /// </summary>
    [TestFixture]
    public sealed class TacSimWorksDeskTests
    {
        [Test]
        public void TheRegister_SaysTheSameAsInTheOtherClients()
        {
            var cases = RecordedPortServer.Sample("../works_desk_words.json")["cases"].AsArray().FindAll(of => of.Str("desk") == "register");
            Assert.Greater(cases.Count, 0);
            foreach (var of in cases)
            {
                var frame = of["sample"].IsNull ? of["frame"] : RecordedPortServer.Sample(of.Str("sample"));
                var group = TacSimCoreDesk.RegisterOf(frame["end_user"]);
                var words = new List<string> { $"== {group.Title}" };
                words.AddRange(group.Lines.SelectMany(line => TacSimBayDeskTests.WordsOf(line.Text, line.Act)));
                CollectionAssert.AreEqual(of["words"].AsArray().ConvertAll(text => text.AsString()), words, of.Str("name"));
            }
        }
    }
}
