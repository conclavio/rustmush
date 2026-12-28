using TacSim.Core;
using TacSim.Net;

namespace TacSim.World
{
    /// <summary>
    /// What a port or a mining site is, and why a pilot goes there. The server gives it with each row that stands for one, in
    /// `port.passage`, `body.ground` and `sky.chart`.
    /// </summary>
    public sealed class TacSimPlaceAbout
    {
        /// <summary>A few words, for a row of a list.</summary>
        public string Kind { get; private set; }
        public string About { get; private set; }
        public string Why { get; private set; }

        /// <summary>The text of the place that a row stands for. Null for a place that has none, and from an older server.</summary>
        public static TacSimPlaceAbout Of(JsonNode row)
        {
            var it = row["about"];
            string kind = it.Str("kind"), about = it.Str("about"), why = it.Str("why");
            return kind == null || about == null || why == null ? null : new TacSimPlaceAbout { Kind = kind, About = about, Why = why };
        }

        /// <summary>What it is and why one goes there, over the figures of the place that is picked. Rich text.</summary>
        public string Markup => $"{MushProtocol.EscapeUnityRichText(About)}\n<color=#FFE9A8>{MushProtocol.EscapeUnityRichText(Why)}</color>\n";

        /// <summary><see cref="Markup"/> under the kind of place, for a window whose list does not show the kind.</summary>
        public string MarkupWithKind => $"<color=#99DDFF>{MushProtocol.EscapeUnityRichText(Kind)}</color>\n{Markup}";
    }
}
