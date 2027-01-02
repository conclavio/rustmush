using System.IO;
using NUnit.Framework;

namespace TacSim.Tests
{
    /// <summary>No command of the foundry is in the trade window (53c, CL.59).</summary>
    public sealed class TacSimNoFoundryCommandsTests
    {
        [Test]
        public void TheTradeWindowSendsNoCommandOfTheFoundryOrTheCruiser()
        {
            StringAssert.DoesNotMatch(@"\+relay(pair|fleet)|RelayPairCommand|RelayFleetCommand", File.ReadAllText(TacSimDeadControlTests.RepoPath("unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyParsers.cs")));
        }
    }
}
