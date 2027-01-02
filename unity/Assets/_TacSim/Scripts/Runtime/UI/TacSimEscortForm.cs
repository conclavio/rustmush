using System.Collections.Generic;
using System.Linq;
using TacSim.Core;
using TacSim.Net;
using TacSim.World;
using static TacSim.UI.TacSimMoneyRows;
using static TacSim.UI.TacSimTreasury;

namespace TacSim.UI
{
    /// <summary>What an escort guards: a ship on its next passage, a haul that the player posted, or a ship or a rig in a field.</summary>
    internal enum TacSimEscortOf { Passage, Haul, Field }

    /// <summary>What the player picked and typed for an escort. Nothing is filled in.</summary>
    internal sealed class TacSimEscortDraft
    {
        public TacSimEscortOf Of;
        /// <summary>An organization by its number, or null for the player.</summary>
        public string For, ForName;
        /// <summary>Why nobody can tell now for which organization it is, and why there is no board to post at. Null when nothing is in the way.</summary>
        public string WhyFor, WhyNoBoard;
        public TacSimFormHull Hull;
        /// <summary>As it is called in the list, with its number where two have one name.</summary>
        public string HullName;
        /// <summary>A row of `work`.</summary>
        public JsonNode Haul;
        public string HaulNumber;
        /// <summary>The port that the passage ends at, or the landing site of a field.</summary>
        public string Port, PortName, Site, SiteName;
        public string Fee = string.Empty;
    }

    /// <summary>The lists, the words and the act of an escort that the player posts. That of a haul can be posted from anywhere. The others need a board: the market where the player stands, or the port where the ship that they command is docked. The passage begins where the guarded ship lies.</summary>
    internal static class TacSimEscortForm
    {
        internal const string PostId = "post:escort", PickWhat = "Pick what to guard.", PickPort = "Pick the port.", PickSite = "Pick the landing site.", NoBoardHere = "An escort is posted at a market, or while the ship that you command is docked.", HaulNote = "It is guarded for the same one for whom it was posted. The game checks that.";
        /// <summary>How long it waits for somebody to take it, and how long the journey has after that, in game days. And how much of the journey the escort stays near for. A test holds each to the server.</summary>
        internal const int WaitDays = 28, TermDays = 28, NearPermille = 900;
        /// <summary>A fee over this asks for a bond, which is this share of it.</summary>
        internal const long BondAboveMinor = 1_000_000L, BondPermille = 200L;
        private static readonly string[] Open = { "posted", "taken", "aboard" };

        /// <summary>Why an escort of a ship or a rig has no board now, or null, also while nobody has told where the ships are.</summary>
        internal static string NoBoard(TacSimTradeAndShipState trade, JsonNode ships) => trade == null || TacSimHaulForm.IsAshore(trade) || ships == null || LeftOutOf(ships).Any()
            || TacSimFeedWords.Rows(ships).Exists(row => IsTrue(row, "is_commanded") && (row.Str("berth_state") == "docked" || row.Str("berth_state") == "settled")) ? null : NoBoardHere;

        /// <summary>The ships, or the ships and rigs, that can be guarded for the player or for an organization.</summary>
        internal static List<TacSimFormHull> Hulls(List<TacSimFormHull> all, TacSimEscortOf of, string organization) => of == TacSimEscortOf.Field ? TacSimFormHulls.ToGuardInField(all, organization) : TacSimFormHulls.ToGuardOnPassage(all, organization);

        /// <summary>The hauls that the player posted and that are not over.</summary>
        internal static List<JsonNode> Hauls(JsonNode work) => TacSimFeedWords.Rows(work).FindAll(row => row.Str("kind") == "haul" && IsText(row, "job") && System.Array.IndexOf(Open, row.Str("stage")) >= 0 && row["roles"].AsArray()?.Exists(role => role.AsString() == "poster") == true);

        internal static List<TacSimKitPickGroup> HaulGroups(List<JsonNode> hauls) => hauls.Count == 0 ? new List<TacSimKitPickGroup>() : new List<TacSimKitPickGroup>
        {
            new TacSimKitPickGroup
            {
                Head = "Hauls that you posted", Rows = hauls.ConvertAll(row => new TacSimKitPick { Id = row.Str("job"), Words = $"{TacSimFeedWords.Capital(TacSimJobWords.About(row))}{(TacSimJobWords.Number(hauls, row) is { } number ? $" ({number})" : string.Empty)}", Second = Plain(row, "stage_text", TacSimFeedWords.Unknown) }),
            },
        };

        internal static List<string> Notes(TacSimEscortDraft draft)
        {
            string term = TacSimSalvageActs.Days(TermDays);
            var notes = new List<string> { "Whoever takes it has to stay near for nine tenths of the journey.", $"It waits {TacSimSalvageActs.Days(WaitDays)} for a taker. The journey then has to begin and end within {term} of the taking. When nobody takes it, or the journey never begins, the fee comes back." };
            if (draft.Of == TacSimEscortOf.Haul) notes.Insert(0, HaulNote);
            if (draft.For != null) notes.Add(string.Format(TacSimPostWords.FromTheirAccount, draft.ForName));
            if (TacSimPostWords.WholeCredits(draft.Fee) is { } fee && fee * 100L > BondAboveMinor) notes.Add("Whoever takes it leaves a fifth of the fee as a bond.");
            return notes;
        }

        internal static TacSimAct Post(TacSimEscortDraft draft, long? creditsMinor)
        {
            const string label = "Post the escort";
            bool isHaul = draft.Of == TacSimEscortOf.Haul, isField = draft.Of == TacSimEscortOf.Field;
            int? fee = TacSimPostWords.WholeCredits(draft.Fee);
            string price = fee is { } credits ? TacSimKitWords.Credits(credits * 100L) : null;
            string why = draft.WhyFor ?? (isHaul ? null : draft.WhyNoBoard);
            why ??= (isHaul ? draft.Haul == null : draft.Hull == null) ? PickWhat : isHaul ? null : isField ? draft.Site == null ? PickSite : null : draft.Port == null ? PickPort : null;
            why ??= fee == null ? TacSimPostWords.NoFee : draft.For == null && creditsMinor is { } has && has < fee.Value * 100L ? TacSimPostWords.Short(fee.Value * 100L - has) : null;
            if (why != null) return TacSimMoneyRows.Dressed(TacSimAct.Off(label, why), PostId, price);
            string command = TacSimEconomyParsers.FormatEscortPostByModeCommand(isHaul ? "haul" : isField ? "field" : "passage", draft.Hull?.Id, draft.Port, draft.Site, isHaul ? draft.Haul.Str("job") : null, fee.Value, true, draft.For == null ? null : TacSimNamedOnes.Organization + draft.For);
            string what = isHaul ? $"{TacSimJobWords.The(draft.Haul)}{(draft.HaulNumber == null ? string.Empty : $" ({draft.HaulNumber})")}"
                : $"{(draft.Hull.IsRig ? draft.HullName : $"the {draft.HullName}")}{(isField ? $" in the field at {draft.SiteName}" : $" on its next passage, from {draft.Hull.PortName} to {draft.PortName}")}";
            return TacSimMoneyRows.Dressed(TacSimAct.From(label, new PortGateButton(true, true, null), command, $"posts an escort for {what}{(draft.For == null ? string.Empty : $", for {draft.ForName}")}. The fee of {price} is held now."), PostId, price);
        }
    }
}
