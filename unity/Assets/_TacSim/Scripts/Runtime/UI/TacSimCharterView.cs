using System;
using System.Linq;
using TacSim.Core;
using TacSim.Net;

namespace TacSim.UI
{
    /// <summary>
    /// The player's Co-op charter as the Journal lists it, from `coop` and `coop_offer` of `port.finance` and the ships of `port.fleet`.
    /// The server ends a charter after a time without a departure. Until the first one that time begins with the lease, so its end is
    /// known. After it no feed says when the last departure was, and then there is only the rule.
    /// </summary>
    internal sealed class TacSimCharterView
    {
        /// <summary>False without a charter, while nobody knows, and for one that has ended.</summary>
        public bool Has;
        /// <summary>The player has bought the ship out, so the charter is over and done.</summary>
        public bool IsBought;
        public string Hull = string.Empty, Mark = string.Empty;
        /// <summary>What is to say of it in place of its end, such as that the buyout is being entered. Empty for one that is plainly in force.</summary>
        public string Words = string.Empty;
        /// <summary>The Co-op takes the ship back then, or null when no feed tells the hour.</summary>
        public long? LapsesUtc;
        /// <summary>After how many real seconds without a departure it ends, or null while that was not read.</summary>
        public long? IdleSecs;
        /// <summary>What the player lacks for the buyout, in hundredths of a credit, or null when that is unknown.</summary>
        public long? GapMinor;
        public long? EndedUtc;
        /// <summary>The books of the charter cannot be read, in plain words, or null.</summary>
        public string Trouble;

        internal static TacSimCharterView Read(PortSectionView coop, PortSectionView offer, PortSectionView hulls)
        {
            var view = new TacSimCharterView();
            var row = coop?.Data;
            if (row == null || !row.IsObject) return view;
            if (row.Bool("record_unreadable"))
            {
                view.Trouble = "Your charter cannot be read.";
                return view;
            }
            string status = row.Str("status");
            view.IsBought = status == "graduated";
            // One that ended is no work of the player any more, and nothing that they have done.
            view.Has = status != null && status != "revoked";
            view.Hull = row.Str("hull_name", string.Empty);
            view.Mark = row.Str("mark", string.Empty);
            view.EndedUtc = Number(row, "ended_utc");
            view.GapMinor = Number(row, "buyout_gap_minor");
            bool inForce = status == "active" && TacSimTreasury.IsTrue(row, "in_force");
            if (!inForce)
            {
                view.Words = TacSimFeedWords.Capital(TacSimTreasury.CharterWords(row));
                return view;
            }

            // The terms of the player were frozen when they signed, but the time without a departure is that of the program now.
            view.IdleSecs = offer?.Data == null ? null : Number(offer.Data, "dormancy_utc_secs");
            var ship = hulls?.Data?["rows"].AsArray()?.FirstOrDefault(one => one.Str("hull_id") is { } id && id == row.Str("hull_id"));
            // It counts the departures of the ship, and 0 is before the first.
            bool stands = ship != null && Number(ship["voyage"], "last_seq") == 0;
            if (stands && view.IdleSecs is long idle && Number(row, "leased_utc") is long leased) view.LapsesUtc = leased + idle;
            return view;
        }

        /// <summary>`7 real days`, or `36 real hours`.</summary>
        internal static string IdleWords(long secs)
        {
            const long hour = 3_600, day = 24 * hour;
            return secs % day == 0 ? Of(secs / day, "day") : Of(Math.Max(1, secs / hour), "hour");
            static string Of(long count, string unit) => $"{count} real {unit}{(count == 1 ? string.Empty : "s")}";
        }

        private static long? Number(JsonNode row, string key) => row != null && row[key].IsNumber ? row.Long(key) : (long?)null;
    }
}
