using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using TacSim.Core;
using TacSim.Net;

namespace TacSim.UI
{
    /// <summary>
    /// The berth for a mind (doc 53 unit CL.36b): which mind is sealed aboard the ship that the player commands, as `mind` in
    /// `hulls` of `port.fleet` says it, and the acts that seal and unseal one. The twin is `mindBerth.ts` on the web. Both make
    /// the same rows with the same words, and `web/src/lib/fixtures/mind_berth_words.json` holds them to that. The rules are
    /// those of <see cref="TacSimBayDesk"/>. In the terminal `+ship/mind` is typed.
    /// </summary>
    internal static class TacSimMindBerth
    {
        public const string Section = "hulls";
        private const string Held = "She is held as she is while the claim stands, so no yard changes her fit.";
        private const string NoLicense = "Type the number of a license.";
        private const string NoOrganization = "Write the organization in one word, or its number.";

        /// <summary>The ship that the player commands, or null with the line that says why there is none.</summary>
        public static JsonNode Commanded(JsonNode hulls, JsonNode frame, out string none)
        {
            none = null;
            if (TacSimBayDesk.IsNullIn(frame, "commanded_hull_id"))
            {
                none = TacSimBayDesk.Said(frame, "no_ship_text", "You command no ship.");
                return null;
            }
            var row = TacSimBayDesk.ListOf(hulls)?.Find(hull => TacSimBayDesk.Is(hull, "is_commanded", true));
            if (row == null) none = "Which ship you command is unknown.";
            return row;
        }

        /// <summary>The desk. <paramref name="license"/> and <paramref name="organization"/> are what the player typed.</summary>
        public static TacSimBayGroup Of(JsonNode hulls, JsonNode frame, string license, string organization)
        {
            var row = Commanded(hulls, frame, out string none);
            if (row == null) return new TacSimBayGroup { Title = "Mind aboard", Lines = { TacSimBayDesk.Line(none) } };
            var group = new TacSimBayGroup { Title = $"Mind aboard the {TacSimBayDesk.Title(row)}", Lines = Told(row) };
            group.Lines.Add(TacSimBayDesk.Line("Unsealing closes the claim.", act: Unseal(row)));
            group.Lines.Add(TacSimBayDesk.Line("The number of a license names the mind to seal.", act: Seal(row, license, organization)));
            return group;
        }

        /// <summary>What `+ship/mind` tells of her, in its words.</summary>
        public static List<TacSimBayLine> Told(JsonNode row)
        {
            string ship = TacSimBayDesk.Said(row, "hull_name");
            List<TacSimBayLine> One(string text, bool warn = false) => new List<TacSimBayLine> { TacSimBayDesk.Line(text, warn) };
            if (!row.ContainsKey("mind")) return One($"Whether a mind is aboard the {ship} is unknown.");
            var mind = row["mind"];
            if (mind.IsNull) return One($"Whether a mind is aboard the {ship} is not told to you.");
            if (TacSimBayDesk.Is(mind, "record_unreadable", true)) return One($"The record of the mind aboard the {ship} cannot be read.", true);
            string name = TacSimBayDesk.Said(mind, "name"), license = TacSimBayDesk.Said(mind, "license_id"), state = TacSimBayDesk.Said(mind, "state");
            string none = $"No mind is sealed aboard the {ship}. If you lose your link, the house default takes her home.";
            var lines = state switch
            {
                "none" => One(none),
                "refused" => One($"The Registry did not admit the last mind you asked to seal aboard the {ship}.", true).Concat(One(none)).ToList(),
                "admitting" => One($"The Registry is admitting license {license}'s claim on the {ship}."),
                "aboard" => One($"{name} is sealed aboard the {ship} under license {license}. It has her helm and sensors while her crew has no link, until she next docks at a port."),
                "unfit" => One($"{name} was sealed aboard the {ship}. It no longer fits her; its claim is being closed.", true),
                "closing" => One($"The claim on the mind last sealed aboard the {ship} is closing."),
                _ => One($"The mind aboard the {ship}: {state}."),
            };
            if (TacSimBayDesk.Is(mind, "holds_hull", true)) lines.Add(TacSimBayDesk.Line(Held, true));
            return lines;
        }

        public static TacSimBayAct Unseal(JsonNode row) => TacSimBayDesk.Act("Unseal",
            $"Unseal the mind aboard the {TacSimBayDesk.Said(row, "hull_name")}: its claim closes and the license's seat is free",
            "+ship/mind off go", PortGateButton.From(row, "can_unseal"));

        public static TacSimBayAct Seal(JsonNode row, string license, string organization)
        {
            var number = Regex.Match((license ?? string.Empty).Trim(), @"^#?0*([1-9][0-9]{0,14})$");
            string id = number.Success ? number.Groups[1].Value : string.Empty;
            string org = (organization ?? string.Empty).Trim();
            var gate = PortGateButton.From(row, "can_seal");
            string missing = id.Length == 0 ? NoLicense : org.Length > 0 && !Regex.IsMatch(org, @"^#?[A-Za-z0-9][A-Za-z0-9_.-]{0,47}$") ? NoOrganization : null;
            if (gate.Interactable && missing != null) gate = gate.Off(missing);
            string does = $"Seal license {(id.Length > 0 ? id : "(none)")} aboard the {TacSimBayDesk.Said(row, "hull_name")}{(org.Length > 0 ? $" for {org}" : string.Empty)}";
            string names = $"{does}: its mind takes her helm and sensors while her crew has no link, and holds a seat of the license until she next docks at a port";
            return TacSimBayDesk.Act("Seal", gate.Interactable ? names : does, $"+ship/mind filed:{id}{(org.Length > 0 ? $" org={org}" : string.Empty)} go", gate);
        }
    }
}
