using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;

namespace TacSim.Tests
{
    /// <summary>What the desks of lines share: the words of a line with its act, and the price of several jobs in one order.</summary>
    [TestFixture]
    public sealed class TacSimBayDeskTests
    {
        /// <summary>A line and its act as the shared files have them.</summary>
        internal static IEnumerable<string> WordsOf(string text, TacSimBayAct act)
        {
            yield return text;
            if (act == null) yield break;
            string does = $"{act.Names} -> {act.Command}{(act.Twice ? string.Empty : " (one press)")}";
            yield return act.Gate.Interactable ? $"  {does}" : $"  off: {does}: {act.Gate.Reason}";
        }

        [Test]
        public void JobsAreAddedUp_OnlyWhereTheirSumIsThePrice()
        {
            JsonNode Tube(int n) => TacSimBayRows.Job($"magazine:tube.{n}", 1, @"""job"":{""kind"":""magazine"",""good"":""torpedo_lr""}");
            (string Price, string Why) Of(params JsonNode[] jobs)
            {
                var (price, _, why) = TacSimBayDesk.PriceTogether(jobs, away: false);
                return (price, why);
            }
            Assert.AreEqual(("135cr", (string)null), Of(TacSimBayRows.Job("unjam:cannon", 15), TacSimBayRows.Job("armor:hull", 120)));
            Assert.IsNull(Of(TacSimBayRows.Job("unjam:cannon", 15), Tube(1)).Why);
            StringAssert.Contains("two of them load the same rounds", Of(Tube(1), Tube(2)).Why);
            StringAssert.Contains("one part from its stores an order", Of(TacSimBayRows.Job("replace:radar", 400), TacSimBayRows.Job("replace:sight", 400)).Why);
        }
    }
}
