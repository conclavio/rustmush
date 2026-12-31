using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using TacSim.Core;
using TacSim.Net;
using UnityEngine;

namespace TacSim.UI
{
    /// <summary>How the player stands with the Co-op.</summary>
    internal enum TacSimCoopStand
    {
        NotRead,
        /// <summary>This world has no program of the Co-op, and the player no charter.</summary>
        NoProgram,
        Offer,
        /// <summary>An earlier charter has ended.</summary>
        OfferAgain,
        InForce,
        NotInForce,
        /// <summary>The server did not say whether the charter is in force.</summary>
        Unsaid,
        BuyoutPending,
        BoughtOut,
        /// <summary>The books for this player cannot be read.</summary>
        Unreadable
    }

    /// <summary>Where the desk, its person and the ship of the player are, as the client sees it.</summary>
    internal struct TacSimCoopPlace
    {
        /// <summary>Who stands at the desk in the room where the player is, or null.</summary>
        public string PersonId, PersonName;
        /// <summary>The ship that the player commands, when she lies at this port and the player is ashore, or null.</summary>
        public string HullHere;
        /// <summary>The player stands in the gallery of the berths. The server lets nobody board from another room.</summary>
        public bool IsAtBerths;
        /// <summary>The command for the walk to the gallery and how many rooms it is, or null without a way.</summary>
        public string Walk;
        public int Rooms;
    }

    /// <summary>What the desk of the Co-op says and offers now.</summary>
    internal sealed class TacSimCoopCard
    {
        public TacSimCoopStand Stand;
        /// <summary>The line under the title: the office, and who stands there.</summary>
        public string Line;
        /// <summary>The words of the band over the rows, or null.</summary>
        public string Status;
        public TacSimPanelTone Tone;
        public readonly List<(string Name, string Value, bool IsFigure, Color? Ink)> Rows = new List<(string, string, bool, Color?)>();
        /// <summary>Null where nobody can sign.</summary>
        public TacSimAct SignOn;
        /// <summary>The ship and her supplies, with a charter.</summary>
        public readonly List<TacSimAct> Ship = new List<TacSimAct>();
        public bool HasTerms, HasYard;
    }

    /// <summary>
    /// The terms of the Co-op's charter from `coop_offer` and `coop` of `port.finance` (doc 53 unit CL.39), without anything that is
    /// drawn. The server decides what a player may do. A field that is not there is unknown. The terms of a signed charter are its own,
    /// and never those of the offer. The lapse alone is the program's for both (`docs/interface/08-panel-feeds.md`).
    /// </summary>
    internal static class TacSimCoopTerms
    {
        internal const string SignId = "coop:sign", NameFirst = "Give the ship a name first.";
        private const string Unknown = TacSimFeedWords.Unknown;
        private const long Hour = 3_600, Day = 24 * Hour;

        internal static TacSimCoopStand StandOf(PortSectionView coop, PortSectionView offer)
        {
            var row = coop.Data;
            if (row != null)
            {
                if (TacSimTreasury.IsTrue(row, "record_unreadable")) return TacSimCoopStand.Unreadable;
                switch (row.Str("status"))
                {
                    case "active":
                        return TacSimTreasury.IsTrue(row, "in_force") ? TacSimCoopStand.InForce
                            : TacSimTreasury.IsFalse(row, "in_force") ? TacSimCoopStand.NotInForce : TacSimCoopStand.Unsaid;
                    case "buyout_pending": return TacSimCoopStand.BuyoutPending;
                    case "graduated": return TacSimCoopStand.BoughtOut;
                    case "revoked": return TacSimCoopStand.OfferAgain;
                    default: return TacSimCoopStand.Unsaid;
                }
            }
            // Whoever has a charter is not to be shown an offer first.
            if (coop.State == PortSectionState.Loading) return TacSimCoopStand.NotRead;
            return offer.Data != null ? TacSimCoopStand.Offer : offer.State == PortSectionState.NotHere ? TacSimCoopStand.NoProgram : TacSimCoopStand.NotRead;
        }

        /// <summary>
        /// Whether a button that only says "Enroll a ship" makes sense: not with a ship, unless the server has said that there is no charter
        /// or that it has ended. An answer from before the ship came or went does not count.
        /// </summary>
        internal static bool CanEnroll(PortSectionView coop, bool hasShip)
        {
            if (coop.Old || coop.State == PortSectionState.Loading) return !hasShip;
            return coop.Data != null ? StandOf(coop, PortSectionView.Loading) == TacSimCoopStand.OfferAgain : coop.State == PortSectionState.NotHere || !hasShip;
        }

        /// <param name="name">The name that the player wrote for the ship.</param>
        /// <param name="isQuest">The next step of the tracked quest is to sign here.</param>
        internal static TacSimCoopCard Card(PortSectionView coop, PortSectionView offer, string name, bool isQuest, TacSimCoopPlace at)
        {
            var stand = StandOf(coop, offer);
            var card = new TacSimCoopCard { Stand = stand, Line = LineOf(offer.Data ?? JsonNode.Null, at) };
            var mine = coop.Data ?? JsonNode.Null;
            var theirs = offer.Data ?? JsonNode.Null;
            string ship = TacSimTreasury.Plain(mine, "hull_name"), mark = TacSimTreasury.Plain(mine, "mark");
            (card.Status, card.Tone) = stand switch
            {
                TacSimCoopStand.InForce => ($"Charter active · {ship} · {mark}", TacSimPanelTone.Done),
                TacSimCoopStand.NotInForce => ($"The charter of the {ship} is not in force.", TacSimPanelTone.Trouble),
                TacSimCoopStand.Unsaid => ($"Your charter of the {ship}: {TacSimTreasury.CharterWords(mine)}.", TacSimPanelTone.Note),
                TacSimCoopStand.BuyoutPending => ("The buyout is being entered.", TacSimPanelTone.Note),
                TacSimCoopStand.BoughtOut => ($"{TacSimFeedWords.Capital(TacSimTreasury.CharterWords(mine))}.", TacSimTreasury.IsTrue(mine, "title_is_own") ? TacSimPanelTone.Done : TacSimPanelTone.Note),
                TacSimCoopStand.OfferAgain => ($"The charter of the {ship} ({mark}) has ended.", TacSimPanelTone.Note),
                TacSimCoopStand.Unreadable => ("Your charter cannot be read.", TacSimPanelTone.Trouble),
                _ => (null, TacSimPanelTone.Note),
            };
            card.HasYard = true;
            card.HasTerms = stand != TacSimCoopStand.NoProgram;
            bool signs = stand == TacSimCoopStand.Offer || stand == TacSimCoopStand.OfferAgain || stand == TacSimCoopStand.Unreadable;
            if (signs)
            {
                if (offer.Data == null) return card;
                RowsOfOffer(card, theirs);
                card.SignOn = SignOn(theirs, name, isQuest);
                return card;
            }
            if (coop.Data == null) return card;
            RowsOfCharter(card, mine, offer.Data);
            if (stand != TacSimCoopStand.NotInForce && stand != TacSimCoopStand.Unsaid) ShipActs(card, mine, ship, at);
            return card;
        }

        private static string LineOf(JsonNode offer, TacSimCoopPlace at)
        {
            var words = new List<string>();
            if (TacSimTreasury.IsText(offer, "office_name"))
                words.Add(TacSimTreasury.IsText(offer, "port_name") ? $"{offer.Str("office_name")}, {offer.Str("port_name")}" : offer.Str("office_name"));
            if (!string.IsNullOrEmpty(at.PersonName)) words.Add($"{at.PersonName} at the desk");
            return string.Join(" · ", words);
        }

        // ---- The rows -----------------------------------------------------------------------------------------

        private const string Stake = "Stake paid into your account", Share = "Co-op share of your trading margin", Price = "Buyout price", Lapse = "Charter lapses", Yours = "Your ship", Free = "Free ships left";

        private static string Credits(JsonNode row, string key) => row[key].IsNumber ? TacSimKitWords.Credits(row.Long(key)) : null;

        private static void Row(TacSimCoopCard card, string name, string value, bool isFigure = false) => card.Rows.Add((name, value ?? Unknown, isFigure && value != null, null));

        private static string ShareOf(JsonNode row) => TacSimTreasury.IsText(row, "share_words") ? $"{row.Str("share_words")}, until buyout" : null;

        private static void RowsOfOffer(TacSimCoopCard card, JsonNode offer)
        {
            string stake = Credits(offer, "stake_minor");
            if (stake == null || TacSimTreasury.IsTrue(offer, "pays_stake")) Row(card, Stake, stake, isFigure: true);
            else if (TacSimTreasury.IsFalse(offer, "pays_stake")) Row(card, Stake, $"none: your account has had its {stake}");
            else Row(card, Stake, $"{stake}, and whether your account gets it {(TacSimTreasury.IsNullField(offer, "pays_stake") ? "cannot be read" : $"is {Unknown}")}");
            Row(card, Share, ShareOf(offer));
            Row(card, Price, Credits(offer, "buyout_minor"), isFigure: true);
            Row(card, Lapse, Lapses(offer));
            string next = TacSimTreasury.IsText(offer, "ship_class") ? offer.Str("ship_class") : TacSimTreasury.IsNullField(offer, "ship_class") ? "none is free now" : null;
            if (next != null && offer["cargo_limit_kg"].IsNumber) next += $", {(offer.Long("cargo_limit_kg") / 1000m).ToString("0.###", CultureInfo.InvariantCulture)} t hold";
            Row(card, Yours, next);
            FreeShips(card, offer);
        }

        private static void RowsOfCharter(TacSimCoopCard card, JsonNode coop, JsonNode offer)
        {
            bool isOver = card.Stand == TacSimCoopStand.BoughtOut;
            string stake = Credits(coop, "stake_minor"), buyout = Credits(coop, "buyout_minor");
            // The Co-op stakes an account once, and its second charter says so with a stake of nothing.
            if (stake != null && coop.Long("stake_minor") == 0) Row(card, Stake, "none: your account has had one");
            else Row(card, Stake, stake == null ? null : $"{stake}, paid", isFigure: true);
            if (isOver) Row(card, Price, buyout == null ? null : $"{buyout}, paid", isFigure: true);
            else
            {
                Row(card, Share, ShareOf(coop));
                Row(card, Price, buyout, isFigure: true);
                if (offer != null && card.Stand != TacSimCoopStand.BuyoutPending) Row(card, Lapse, Lapses(offer));
            }
            Row(card, Yours, TacSimTreasury.IsText(coop, "hull_name") ? TacSimTreasury.IsText(coop, "mark") ? $"{coop.Str("hull_name")}, {coop.Str("mark")}" : coop.Str("hull_name") : null);
            if (offer != null) FreeShips(card, offer);
        }

        private static void FreeShips(TacSimCoopCard card, JsonNode offer) =>
            Row(card, Free, offer["free_ship_count"].IsNumber && offer["ship_count"].IsNumber ? $"{offer.Long("free_ship_count")} of {offer.Long("ship_count")}" : null, isFigure: true);

        private static string Lapses(JsonNode offer) => Idle(offer) is { } idle ? $"after {idle} without a departure" : null;

        /// <summary>`7 real days`: the clock of the player, and not that of the game. Null while it is not known.</summary>
        internal static string Idle(JsonNode offer)
        {
            if (!offer["dormancy_utc_secs"].IsNumber) return null;
            long seconds = offer.Long("dormancy_utc_secs");
            bool days = seconds >= Day && seconds % Day == 0;
            string count = (seconds / (double)(days ? Day : Hour)).ToString("0.#", CultureInfo.InvariantCulture);
            return $"{count} real {(days ? "day" : "hour")}{(count == "1" ? string.Empty : "s")}";
        }

        // ---- The acts -----------------------------------------------------------------------------------------

        /// <summary>The name as it goes out. The server makes one space of several.</summary>
        internal static string Clean(string name) => string.Join(" ", (name ?? string.Empty).Split((char[])null, StringSplitOptions.RemoveEmptyEntries));

        internal static TacSimAct SignOn(JsonNode offer, string name, bool isQuest)
        {
            name = Clean(name);
            var gate = PortGateButton.From(offer, "can_enroll");
            string idle = Idle(offer), buyout = Credits(offer, "buyout_minor");
            var act = gate.Interactable && name.Length == 0
                ? TacSimAct.Off("Sign on", NameFirst)
                : TacSimTreasury.Ends(name.Length == 0 ? "Sign on" : $"Sign on as {name}", gate, $"+coop/enroll {name}",
                    $"signs on with the {name}: the Co-op takes {TacSimTreasury.Plain(offer, "share_words")} of the trading margin, the buyout is {buyout}, " +
                    $"and it takes the ship back after {idle} without a departure",
                    TacSimTreasury.IsText(offer, "share_words") && buyout != null && idle != null);
            act.Id = SignId;
            if (isQuest) act.Kind = TacSimKitKind.Quest;
            return act;
        }

        private static void ShipActs(TacSimCoopCard card, JsonNode coop, string ship, TacSimCoopPlace at)
        {
            // Both commands go by the ship that the player commands, and that can be another one.
            if (at.HullHere != null && at.HullHere == coop.Str("hull_id"))
            {
                if (at.IsAtBerths) card.Ship.Add(new TacSimAct { Id = "coop:board", Label = $"Board the {ship}", Command = "+ship/board" });
                else if (at.Walk != null) card.Ship.Add(new TacSimAct { Id = "coop:walk", Label = $"Walk to your ship · {TacSimQuestJournal.RoomsAway(at.Rooms)}", Command = at.Walk });
            }
        }

        private static int _rolled;

        /// <summary>A name for a ship, such as "Drift Barge 31". Each roll gives another one.</summary>
        internal static string RollName()
        {
            string[] first = { "Drift", "Quiet", "Cinder", "Pale", "Copper", "Vesta", "Tether", "Iron" };
            string[] second = { "Lantern", "Kestrel", "Barge", "Moth", "Spindle", "Compass", "Anchor", "Cairn" };
            int seed = ((Environment.TickCount & 0x7FFFF) + Interlocked.Increment(ref _rolled) * 137) & int.MaxValue;
            return $"{first[seed % first.Length]} {second[(seed / 13) % second.Length]} {(seed % 89) + 10}";
        }
    }
}
