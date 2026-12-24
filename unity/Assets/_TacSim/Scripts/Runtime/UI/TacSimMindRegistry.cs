using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using TacSim.Core;

namespace TacSim.UI
{
    /// <summary>
    /// What an author asks of the Registry from the Mind Workshop (doc 53 unit CL.36): to rate a saved revision, to file it,
    /// to file a newer one on the line of a filed mind, and to look at hulls that may run the author's mind. Each is one typed
    /// request (doc 53 unit CL.23). The twins are `mind-registry.ts` on the web and `mind_registry.rs` of the terminal, and
    /// `web/src/lib/fixtures/mind_registry_words.json` holds the three to the same requests and the same words.
    /// </summary>
    internal static class TacSimMindRegistry
    {
        /// <summary>The most hulls of one claim (mush-proto `MAX_MIND_CLAIM_HULLS`).</summary>
        private const int MostHulls = 8;
        private const string Fee = "The Registry takes its filing fee, and the server does not say how much that is";

        public sealed class Asks
        {
            /// <summary>Null while the player has yet to enter something, which <see cref="Missing"/> then names.</summary>
            public JsonNode Request;
            /// <summary>What the second press does, and empty for an act that costs nothing and ends nothing.</summary>
            public string Names = string.Empty;
            public string Missing = string.Empty;
        }

        private static long? NumberOf(string word)
        {
            var digits = Regex.Match(word.Trim(), @"^#?(\d{1,15})$");
            return digits.Success && long.Parse(digits.Groups[1].Value) is var number && number > 0 ? number : (long?)null;
        }

        private static Asks Lacks(string missing) => new Asks { Missing = missing };

        public static Asks ActOf(string kind, string name, string revision, string charter, string filed, string hulls, string text)
        {
            (name, revision, charter, text) = (name.Trim(), revision.Trim(), charter.Trim(), text.Trim());
            var request = JsonNode.NewObject();
            request["op"] = JsonNode.FromString(kind);
            if (kind == "claim")
            {
                var numbers = Regex.Split(hulls, @"[\s,]+").Where(word => word.Length > 0).Select(NumberOf).ToList();
                if (numbers.Count == 0 || numbers.Count > MostHulls || numbers.Contains(null)) return Lacks("Name one to eight hulls by number, as #77 #91.");
                if (text.Length == 0) return Lacks("Write what you claim.");
                request["hulls"] = JsonNode.NewArray();
                foreach (var number in numbers) request["hulls"].Add(JsonNode.FromLong(number.Value));
                request["text"] = JsonNode.FromString(text);
                string named = string.Join(", ", numbers.Select(number => $"#{number}"));
                return new Asks { Request = request, Names = $"Claim that {named} may run your mind. The Registry may inspect them, and the claim confirms nothing" };
            }
            if (name.Length == 0 || revision.Length == 0 || (name + revision).IndexOfAny(new[] { '@', '=' }) >= 0)
                return Lacks("Open a mind of yours and name one of its saved revisions.");
            string names = string.Empty;
            if (kind == "update")
            {
                var number = NumberOf(filed);
                if (number == null) return Lacks("Enter the number of the filed mind.");
                request["filed"] = JsonNode.FromLong(number.Value);
                names = $"File {name}@{revision} on the line of filed mind {number}. {Fee}";
            }
            request["name"] = JsonNode.FromString(name);
            request["revision"] = JsonNode.FromString(revision);
            if (kind == "file")
            {
                request["charter_name"] = charter.Length == 0 ? JsonNode.Null : JsonNode.FromString(charter);
                names = $"File {name}@{revision} under the charter {(charter.Length == 0 ? name : charter)}. {Fee}";
            }
            return new Asks { Request = request, Names = names };
        }
    }
}
