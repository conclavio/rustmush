using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace TacSim.UI
{
    public sealed class FieldPartyMarkEntry
    {
        public string PartyLetter = string.Empty;
        public string Mark = string.Empty; // Hostile | Friendly | unmarked
    }

    public sealed class TerrainRigSlotEntry
    {
        public int Slot;
        public bool IsEmpty;
        public string Mark = string.Empty;
        public string Where = string.Empty;
        public int ChargePct;
        public string LeaseStatus = "active"; // active | past_term | forfeit | ended | empty | house | unlisted | relay_cargo
        public string LeaseDetail = string.Empty;
        public string Hopper = string.Empty;
    }

    public sealed class FieldAndRigsSnapshot
    {
        // Tactical Ground Field (+field, /mark, /fire, /void)
        public bool HasFieldCheck;
        public bool InField;
        public string FieldOrdinal = string.Empty;
        public string FieldSite = string.Empty;
        public string MyPartyLetter = string.Empty;
        public int PartiesCount;
        /// <summary>How long a void offer stays open: ten IC minutes at 24 IC seconds a second (`VOID_WINDOW_IC_S`).</summary>
        private const float VoidOfferSeconds = 25f;
        private float _voidOfferUntil = -1f;

        public bool FriendlyFireVoidPending
        {
            get => UnityEngine.Time.unscaledTime <= _voidOfferUntil;
            set => _voidOfferUntil = value ? UnityEngine.Time.unscaledTime + VoidOfferSeconds : -1f;
        }
        public string FriendlyFireAlert = string.Empty;
        public string FieldNotice = string.Empty;
        public readonly List<FieldPartyMarkEntry> PartyMarks = new List<FieldPartyMarkEntry>();

        // Dray-P Terrain Vehicle Rig Bay (+tv)
        public bool HasRigsData;
        public bool QuietSoundings;
        public string PendingLeasePreviewCmd = string.Empty;
        public string PendingLeasePreviewText = string.Empty;
        public int PendingReturnSlot;
        public string PendingReturnPreviewText = string.Empty;
        public string RigsNotice = string.Empty;
        public readonly List<TerrainRigSlotEntry> Rigs = new List<TerrainRigSlotEntry>();
    }

    /// <summary>
    /// Wave V pure parser, stateful line folder, and safe command builder for:
    /// - Tactical Ground Field &amp; ROE (+field, +field/mark, +field/fire, +field/void)
    /// - Dray-P Terrain Vehicle Rig Bay (+tv, /lease, /lease escort, /&lt;n&gt; board|leave|posture|lease return|plan clear, /bay, /quiet)
    /// </summary>
    public sealed class TacSimFieldAndRigsState
    {
        private static readonly HashSet<string> ValidBearings = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "n", "ne", "e", "se", "s", "sw", "w", "nw"
        };

        private static readonly HashSet<string> ValidBands = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "close", "near", "far", "distant"
        };

        private static readonly Regex FieldStatusRx = new Regex(
            @"^Field\s+(\d+)\s+is open on\s+(.+?)\.\s*Your party is\s+([A-Z]);\s*(\d+)\s+parties are on the ground\.$",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Regex FieldOpenedRx = new Regex(
            @"^Field\s+(\d+)\s+is open on\s+(.+?):\s*the ground there is tactical until it settles\.$",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Regex FieldSettledRx = new Regex(
            @"^Field\s+(\d+)\s+on\s+(.+?)\s+has settled:",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Regex PartyMarkedRx = new Regex(
            @"^Your party now marks party\s+([A-Z])\s+(Hostile|Friendly|unmarked)\.$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex PartyClearedStandingRx = new Regex(
            @"^Your party's mark on party\s+([A-Z])\s+is cleared to the standing Hostile\.$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex RigActiveRx = new Regex(
            @"^Rig\s+(\d+):\s*([^,]+),\s*(.+?);\s*charge\s+(\d+)\s*%;\s*leased from Occator for\s+(.+?)\s+more;\s*hopper\s+(.+)\.$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex RigPastTermRx = new Regex(
            @"^Rig\s+(\d+):\s*([^,]+),\s*(.+?);\s*charge\s+(\d+)\s*%;\s*past its term:\s*(.+?);\s*hopper\s+(.+)\.$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex RigForfeitRx = new Regex(
            @"^Rig\s+(\d+):\s*([^,]+),\s*(.+?);\s*charge\s+(\d+)\s*%;\s*its deposit is forfeit:\s*(.+?);\s*hopper\s+(.+)\.$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex RigEndedRx = new Regex(
            @"^Rig\s+(\d+):\s*([^,]+),\s*(.+?);\s*charge\s+(\d+)\s*%;\s*its lease from Occator has ended:\s*(.+?);\s*hopper\s+(.+)\.$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex RigEmptyRx = new Regex(
            @"^Rig\s+(\d+):\s*empty\.\s*(.*)$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        // Review B-183: House-owned rigs (`yard.rs:131,133`), unlisted rigs (`tv.rs:240`),
        // relay cargo bay slots (`tv.rs:2994,3055`), and wreck write-offs (`tv.rs:127`).
        private static readonly Regex RigHouseSlotRx = new Regex(
            @"^Rig\s+(\d+):\s*([^,]+),\s*(.+?);\s*charge\s+(\d+)\s*%;\s*hopper\s+(.+)\.$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex RigHouseNoteRx = new Regex(
            @"^(.+?)'s\s+own\s+rig,\s*run\s+by\s+its\s+dispatcher;\s*no\s+lease\.$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex RigUnlistedRx = new Regex(
            @"^Rig\s+\?:\s*([^,]+),\s*(.+?);\s*Occator's\s+books\s+for\s+it\s+cannot\s+be\s+read\.$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex RigRelayCargoRx = new Regex(
            @"^Relay\s+cargo\s+#(\d+):\s*(.+)$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex RigWrittenOffRx = new Regex(
            @"^Occator\s+writes\s+.+?\s+off\s+where\s+it\s+fell;",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex VoidOfferedRx = new Regex(
            @"^Party\s+[A-Z]\s+was a friend of yours:\s*\+field/void cancels the standing your party's fire on it cost,\s*until your next command or ten IC minutes\.$",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Regex VoidWaitingRx = new Regex(
            @"^While you were away your party's fire on a friend cost standing:\s*\d+\s+change\(s\)\s+wait on you\.\s*\+field/void cancels them,\s*until your next command or ten IC minutes\.$",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private int _lastRigSlot;
        private bool _listAsked;

        /// <summary>The player asked `+tv`. The first row of the whole list drops the old one, and with it what left the bay.</summary>
        public void Asked(string command)
        {
            string asked = (command ?? string.Empty).Trim();
            if (asked.StartsWith("+tv", StringComparison.OrdinalIgnoreCase)) _listAsked = asked.Length == "+tv".Length;
        }

        /// <summary>
        /// Review B-162: Server pushes `FIELD_OPENED`, `FIELD_SETTLED`, `VOID_OFFERED`, and
        /// `VOID_WAITING` unsolicited outside any `+field` query window.
        /// </summary>
        public static bool IsUnsolicitedFieldPushLine(string rawLine)
        {
            if (string.IsNullOrWhiteSpace(rawLine)) return false;
            string trimmed = rawLine.Trim();
            return FieldOpenedRx.IsMatch(trimmed) ||
                   FieldSettledRx.IsMatch(trimmed) ||
                   VoidOfferedRx.IsMatch(trimmed) ||
                   VoidWaitingRx.IsMatch(trimmed);
        }

        private static readonly Regex LeasePreviewRx = new Regex(
            @"To sign it,\s*type:\s*(\+tv/lease(?:\s+[a-z0-9_-]+)?\s+go)\b",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex ReturnPreviewRx = new Regex(
            @"To sign it,\s*type:\s*\+tv/(\d+)\s+lease return go\b",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        public FieldAndRigsSnapshot Snapshot { get; } = new FieldAndRigsSnapshot();

        public void Reset()
        {
            Snapshot.HasFieldCheck = false;
            Snapshot.InField = false;
            Snapshot.FieldOrdinal = string.Empty;
            Snapshot.FieldSite = string.Empty;
            Snapshot.MyPartyLetter = string.Empty;
            Snapshot.PartiesCount = 0;
            Snapshot.FriendlyFireVoidPending = false;
            Snapshot.FriendlyFireAlert = string.Empty;
            Snapshot.FieldNotice = string.Empty;
            Snapshot.PartyMarks.Clear();

            Snapshot.HasRigsData = false;
            Snapshot.QuietSoundings = false;
            Snapshot.PendingLeasePreviewCmd = string.Empty;
            Snapshot.PendingLeasePreviewText = string.Empty;
            Snapshot.PendingReturnSlot = 0;
            Snapshot.PendingReturnPreviewText = string.Empty;
            Snapshot.RigsNotice = string.Empty;
            Snapshot.Rigs.Clear();
            _lastRigSlot = 0;
            _listAsked = false;
        }

        public static string BuildFieldMarkContactCommand(string bearing, string band = null)
        {
            string b = NormalizeBearing(bearing);
            if (b == null) return null;
            string bd = NormalizeBand(band);
            return bd != null ? $"+field/mark {b} {bd}=hostile" : $"+field/mark {b}=hostile";
        }

        public static string BuildFieldFireContactCommand(string bearing, string band = null)
        {
            string b = NormalizeBearing(bearing);
            if (b == null) return null;
            string bd = NormalizeBand(band);
            return bd != null ? $"+field/fire {b} {bd}" : $"+field/fire {b}";
        }

        public static string BuildFieldMarkPartyCommand(string partyLetter, string mark)
        {
            if (string.IsNullOrWhiteSpace(partyLetter) || string.IsNullOrWhiteSpace(mark)) return null;
            string p = partyLetter.Trim().ToUpperInvariant();
            if (p.Length != 1 || p[0] < 'A' || p[0] > 'Z') return null;
            string m = mark.Trim().ToLowerInvariant();
            if (m != "hostile" && m != "friendly" && m != "clear") return null;
            return $"+field/mark {p}={m}";
        }

        public static string BuildFieldVoidCommand() => "+field/void";

        public static string BuildTvLeaseCommand(bool escort, bool confirm)
        {
            if (escort) return confirm ? "+tv/lease escort go" : "+tv/lease escort";
            return confirm ? "+tv/lease go" : "+tv/lease";
        }

        public static string BuildTvReturnCommand(int slot, bool confirm)
        {
            if (slot < 1 || slot > 8) return null;
            return confirm ? $"+tv/{slot} lease return go" : $"+tv/{slot} lease return";
        }

        public static string BuildTvBoardCommand(int slot, bool board)
        {
            if (slot < 1 || slot > 8) return null;
            return board ? $"+tv/{slot} board" : $"+tv/{slot} leave";
        }

        public static string BuildTvPostureCommand(int slot, string posture)
        {
            if (slot < 1 || slot > 8 || string.IsNullOrWhiteSpace(posture)) return null;
            string p = posture.Trim().ToLowerInvariant();
            if (p != "return" && p != "guard" && p != "hold") return null;
            return $"+tv/{slot} posture {p}";
        }

        public static string BuildTvPlanClearCommand(int slot)
        {
            if (slot < 1 || slot > 8) return null;
            return $"+tv/{slot} plan clear";
        }

        public static string BuildTvBayCommand(bool enterBay) => enterBay ? "+tv/bay in" : "+tv/bay out";
        public static string BuildTvQuietCommand(bool quietOn) => quietOn ? "+tv/quiet on" : "+tv/quiet off";

        private static string NormalizeBearing(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            string t = raw.Trim().ToLowerInvariant();
            return ValidBearings.Contains(t) ? t : null;
        }

        private static string NormalizeBand(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            string t = raw.Trim().ToLowerInvariant();
            return ValidBands.Contains(t) ? t : null;
        }

        public bool IngestOutput(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            bool changed = false;
            string[] lines = text.Replace("\r\n", "\n").Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                if (IngestLine(lines[i])) changed = true;
            }
            return changed;
        }

        private bool IngestLine(string rawLine)
        {
            if (string.IsNullOrWhiteSpace(rawLine)) return false;
            string trimmed = rawLine.Trim();

            // ---- Tactical Ground Field (+field) ----
            if (trimmed == "No field holds a party of yours.")
            {
                Snapshot.HasFieldCheck = true;
                Snapshot.InField = false;
                Snapshot.FieldNotice = trimmed;
                return true;
            }

            Match fs = FieldStatusRx.Match(trimmed);
            if (fs.Success)
            {
                Snapshot.HasFieldCheck = true;
                Snapshot.InField = true;
                Snapshot.FieldOrdinal = fs.Groups[1].Value;
                Snapshot.FieldSite = fs.Groups[2].Value.Trim();
                Snapshot.MyPartyLetter = fs.Groups[3].Value;
                Snapshot.PartiesCount = ParseInt(fs.Groups[4].Value);
                Snapshot.FieldNotice = trimmed;
                return true;
            }

            Match fo = FieldOpenedRx.Match(trimmed);
            if (fo.Success)
            {
                Snapshot.HasFieldCheck = true;
                Snapshot.InField = true;
                Snapshot.FieldOrdinal = fo.Groups[1].Value;
                Snapshot.FieldSite = fo.Groups[2].Value.Trim();
                Snapshot.FieldNotice = trimmed;
                return true;
            }

            Match fset = FieldSettledRx.Match(trimmed);
            if (fset.Success)
            {
                Snapshot.HasFieldCheck = true;
                Snapshot.InField = false;
                Snapshot.FieldOrdinal = fset.Groups[1].Value;
                Snapshot.FieldSite = fset.Groups[2].Value.Trim();
                Snapshot.FieldNotice = trimmed;
                return true;
            }

            Match pm = PartyMarkedRx.Match(trimmed);
            if (pm.Success)
            {
                UpsertPartyMark(pm.Groups[1].Value, pm.Groups[2].Value);
                Snapshot.FieldNotice = trimmed;
                return true;
            }

            Match pcs = PartyClearedStandingRx.Match(trimmed);
            if (pcs.Success)
            {
                UpsertPartyMark(pcs.Groups[1].Value, "Hostile");
                Snapshot.FieldNotice = trimmed;
                return true;
            }

            if (trimmed.IndexOf("+field/void cancels", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                Snapshot.FriendlyFireVoidPending = true;
                Snapshot.FriendlyFireAlert = trimmed;
                return true;
            }

            if (trimmed.StartsWith("Voided as friendly fire:", StringComparison.Ordinal) ||
                trimmed == "Nothing your party's fire cost is yours to void now.")
            {
                Snapshot.FriendlyFireVoidPending = false;
                Snapshot.FriendlyFireAlert = string.Empty;
                Snapshot.FieldNotice = trimmed;
                return true;
            }

            // ---- Dray-P Rig Bay (+tv) ----
            Match ra = RigActiveRx.Match(trimmed);
            if (ra.Success)
            {
                UpsertRig(new TerrainRigSlotEntry
                {
                    Slot = ParseInt(ra.Groups[1].Value),
                    IsEmpty = false,
                    Mark = ra.Groups[2].Value.Trim(),
                    Where = ra.Groups[3].Value.Trim(),
                    ChargePct = ParseInt(ra.Groups[4].Value),
                    LeaseStatus = "active",
                    LeaseDetail = ra.Groups[5].Value.Trim() + " left",
                    Hopper = ra.Groups[6].Value.Trim()
                });
                return true;
            }

            Match rpt = RigPastTermRx.Match(trimmed);
            if (rpt.Success)
            {
                UpsertRig(new TerrainRigSlotEntry
                {
                    Slot = ParseInt(rpt.Groups[1].Value),
                    IsEmpty = false,
                    Mark = rpt.Groups[2].Value.Trim(),
                    Where = rpt.Groups[3].Value.Trim(),
                    ChargePct = ParseInt(rpt.Groups[4].Value),
                    LeaseStatus = "past_term",
                    LeaseDetail = rpt.Groups[5].Value.Trim(),
                    Hopper = rpt.Groups[6].Value.Trim()
                });
                return true;
            }

            Match rf = RigForfeitRx.Match(trimmed);
            if (rf.Success)
            {
                UpsertRig(new TerrainRigSlotEntry
                {
                    Slot = ParseInt(rf.Groups[1].Value),
                    IsEmpty = false,
                    Mark = rf.Groups[2].Value.Trim(),
                    Where = rf.Groups[3].Value.Trim(),
                    ChargePct = ParseInt(rf.Groups[4].Value),
                    LeaseStatus = "forfeit",
                    LeaseDetail = rf.Groups[5].Value.Trim(),
                    Hopper = rf.Groups[6].Value.Trim()
                });
                return true;
            }

            Match re = RigEndedRx.Match(trimmed);
            if (re.Success)
            {
                UpsertRig(new TerrainRigSlotEntry
                {
                    Slot = ParseInt(re.Groups[1].Value),
                    IsEmpty = false,
                    Mark = re.Groups[2].Value.Trim(),
                    Where = re.Groups[3].Value.Trim(),
                    ChargePct = ParseInt(re.Groups[4].Value),
                    LeaseStatus = "ended",
                    LeaseDetail = re.Groups[5].Value.Trim(),
                    Hopper = re.Groups[6].Value.Trim()
                });
                return true;
            }

            Match remp = RigEmptyRx.Match(trimmed);
            if (remp.Success)
            {
                UpsertRig(new TerrainRigSlotEntry
                {
                    Slot = ParseInt(remp.Groups[1].Value),
                    IsEmpty = true,
                    LeaseStatus = "empty",
                    LeaseDetail = remp.Groups[2].Value.Trim()
                });
                return true;
            }

            Match rh = RigHouseSlotRx.Match(trimmed);
            if (rh.Success)
            {
                UpsertRig(new TerrainRigSlotEntry
                {
                    Slot = ParseInt(rh.Groups[1].Value),
                    IsEmpty = false,
                    Mark = rh.Groups[2].Value.Trim(),
                    Where = rh.Groups[3].Value.Trim(),
                    ChargePct = ParseInt(rh.Groups[4].Value),
                    LeaseStatus = "house",
                    LeaseDetail = "house rig (no lease)",
                    Hopper = rh.Groups[5].Value.Trim()
                });
                return true;
            }

            Match rhn = RigHouseNoteRx.Match(trimmed);
            if (rhn.Success)
            {
                for (int i = 0; i < Snapshot.Rigs.Count; i++)
                {
                    if (Snapshot.Rigs[i].Slot == _lastRigSlot && Snapshot.Rigs[i].LeaseStatus == "house")
                    {
                        Snapshot.Rigs[i].LeaseDetail = trimmed;
                        break;
                    }
                }
                return true;
            }

            Match runl = RigUnlistedRx.Match(trimmed);
            if (runl.Success)
            {
                UpsertRig(new TerrainRigSlotEntry
                {
                    Slot = 0,
                    IsEmpty = false,
                    Mark = runl.Groups[1].Value.Trim(),
                    Where = runl.Groups[2].Value.Trim(),
                    ChargePct = 0,
                    LeaseStatus = "unlisted",
                    LeaseDetail = "Occator books unreadable",
                    Hopper = "unknown"
                });
                return true;
            }

            Match rrc = RigRelayCargoRx.Match(trimmed);
            if (rrc.Success)
            {
                int cargoId = ParseInt(rrc.Groups[1].Value);
                UpsertRig(new TerrainRigSlotEntry
                {
                    Slot = 100 + cargoId,
                    IsEmpty = false,
                    Mark = $"Relay cargo #{cargoId}",
                    Where = "in the bay",
                    ChargePct = 100,
                    LeaseStatus = "relay_cargo",
                    LeaseDetail = rrc.Groups[2].Value.Trim(),
                    Hopper = "5 t (1 bay slot)"
                });
                return true;
            }

            Match lp = LeasePreviewRx.Match(trimmed);
            if (lp.Success)
            {
                Snapshot.PendingLeasePreviewCmd = lp.Groups[1].Value.Trim();
                Snapshot.PendingLeasePreviewText = trimmed;
                return true;
            }

            if (trimmed.StartsWith("Occator Water & Propellant leases you ", StringComparison.Ordinal))
            {
                Snapshot.PendingLeasePreviewCmd = string.Empty;
                Snapshot.PendingLeasePreviewText = string.Empty;
                Snapshot.RigsNotice = trimmed;
                return true;
            }

            Match rp = ReturnPreviewRx.Match(trimmed);
            if (rp.Success)
            {
                Snapshot.PendingReturnSlot = ParseInt(rp.Groups[1].Value);
                Snapshot.PendingReturnPreviewText = trimmed;
                return true;
            }

            if ((trimmed.StartsWith("You hand ", StringComparison.Ordinal) &&
                 trimmed.IndexOf("back across Occator's counter", StringComparison.OrdinalIgnoreCase) >= 0) ||
                RigWrittenOffRx.IsMatch(trimmed))
            {
                Snapshot.PendingReturnSlot = 0;
                Snapshot.PendingReturnPreviewText = string.Empty;
                Snapshot.RigsNotice = trimmed;
                return true;
            }

            if (trimmed == "You will not hear other rigs' soundings.")
            {
                Snapshot.QuietSoundings = true;
                Snapshot.RigsNotice = trimmed;
                return true;
            }

            if (trimmed == "You will hear other rigs' soundings again.")
            {
                Snapshot.QuietSoundings = false;
                Snapshot.RigsNotice = trimmed;
                return true;
            }

            return false;
        }

        private void UpsertPartyMark(string letter, string mark)
        {
            for (int i = 0; i < Snapshot.PartyMarks.Count; i++)
            {
                if (string.Equals(Snapshot.PartyMarks[i].PartyLetter, letter, StringComparison.OrdinalIgnoreCase))
                {
                    Snapshot.PartyMarks[i].Mark = mark;
                    return;
                }
            }
            Snapshot.PartyMarks.Add(new FieldPartyMarkEntry { PartyLetter = letter, Mark = mark });
        }

        private void UpsertRig(TerrainRigSlotEntry entry)
        {
            Snapshot.HasRigsData = true;
            _lastRigSlot = entry.Slot;
            if (_listAsked) Snapshot.Rigs.Clear();
            _listAsked = false;
            for (int i = 0; i < Snapshot.Rigs.Count; i++)
            {
                // The rigs that the books do not list all have slot 0, and their marks tell them apart.
                if (Snapshot.Rigs[i].Slot == entry.Slot && (entry.Slot != 0 || Snapshot.Rigs[i].Mark == entry.Mark))
                {
                    Snapshot.Rigs[i] = entry;
                    return;
                }
            }
            Snapshot.Rigs.Add(entry);
            Snapshot.Rigs.Sort((a, b) => a.Slot.CompareTo(b.Slot));
        }

        private static int ParseInt(string s) => int.TryParse(s, out int v) ? v : 0;
    }
}
