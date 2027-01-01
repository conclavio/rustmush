using System.Linq;
using TacSim.Core;
using TacSim.World;

namespace TacSim.UI
{
    /// <summary>
    /// What is known of raiders at a landing site. Every figure is that of the server (`content/field/raiders.json`, by `reference.json`), and the sentence is
    /// that of `help field`, "Raiders". No feed says whether raids are on, so the words say it too. A site without them has no line, and no word that it is safe.
    /// </summary>
    internal static class TacSimRaiderWords
    {
        /// <summary>`Raiders: Skulk Syndicate, led by Varga Teodor. Where raids are on, up to 2 armed hulls may land ...`, or null.</summary>
        internal static string Of(string venue) => Of(venue, TacSimReference.At("raiders"));

        internal static string Of(string venue, JsonNode raiders)
        {
            if (string.IsNullOrEmpty(venue) || raiders.AsArray()?.FirstOrDefault(one => one.Str("site") == venue) is not { } raider) return null;
            return $"Raiders: {raider.Str("organization")}, led by {raider.Str("leader")}. Where raids are on, up to {raider.Int("hulls")} armed hulls may land while {raider.Int("presence_flights")} or more units are out here "
                + $"and the rigs there carry {TacSimGroundWords.Tonnes(raider["ore_kg"].AsLong())} t of ore or more, at most once in {TacSimGroundWords.Span(raider["cooldown_ic_secs"].AsLong())}.";
        }

        /// <summary>The line of the chart, with its sign, in quiet ink. Empty for a site without raiders.</summary>
        internal static string Markup(string venue) => Of(venue) is { } said ? $"<color=#93A4B8><b>!</b> {Net.MushProtocol.EscapeUnityRichText(said)}</color>\n" : string.Empty;
    }
}
