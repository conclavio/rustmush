using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Core;

namespace TacSim.UI
{
    /// <summary>What stands before the line about the look, so that nobody has to go by its color.</summary>
    internal enum TacSimLookSign { Open, None, Saved, Changed, Sent }

    /// <summary>The look of the player in words, and its three acts that send something or take it back. Pure.</summary>
    internal static class TacSimLookWords
    {
        internal const string UndoId = "look:undo";
        internal const string NotTold = "The game has not told your look yet.", NoLook = "You have no saved look.", Unchanged = "Nothing is changed.", NothingToUndo = "There is nothing to undo.";
        internal const string NoLine = "None, as you have no saved look.";
        internal const string OwnColors = "Your own two colors show with the outfit Custom Trim.", TurnedToOwnColors = "The outfit is now Custom Trim, which wears your own two colors.";

        // ---- How the look stands ---------------------------------------------------------------------------------------------------

        /// <summary>The one line about the look. What the server said against it stands by itself, and the look is still as it was before.</summary>
        internal static (string Words, TacSimLookSign Sign) StateOf(TacSimLookDraft look) => look.Rests switch
        {
            TacSimLookStand.NotTold => (NotTold, TacSimLookSign.Open),
            TacSimLookStand.None => (NoLook, TacSimLookSign.None),
            TacSimLookStand.Saved => ("Saved. This is the look others see.", TacSimLookSign.Saved),
            TacSimLookStand.Sent => ("Sent", TacSimLookSign.Sent),
            _ => ("Not saved yet. Closing the window drops it.", TacSimLookSign.Changed),
        };

        internal static TacSimAct SaveOf(TacSimLookDraft look)
        {
            var act = new TacSimAct { Id = TacSimDossier.SaveLookId, Label = "Save look", GoesOnce = true, After = look.Went };
            switch (look.Rests)
            {
                // The line about the look says it already.
                case TacSimLookStand.NotTold: act.Reason = NotTold; break;
                case TacSimLookStand.Saved: act.Reason = Unchanged; break;
                case TacSimLookStand.Sent: act.IsOut = !look.IsRemovalOut; break;
                default: act.Command = "+avatar/set " + look.Draft.ToWireSpec(); break;
            }
            return act;
        }

        internal static TacSimAct UndoOf(TacSimLookDraft look)
        {
            var act = new TacSimAct { Id = UndoId, Label = "Undo changes" };
            if (look.Rests == TacSimLookStand.NotTold) act.Reason = NotTold;
            else if (look.Rests == TacSimLookStand.Sent) return act;
            else if (look.IsChanged) act.Local = look.Undo;
            else act.Reason = look.Rests == TacSimLookStand.Saved ? Unchanged : NothingToUndo;
            return act;
        }

        internal static TacSimAct RemoveOf(TacSimLookDraft look)
        {
            var act = new TacSimAct { Id = TacSimDossier.RemoveLookId, Label = "Remove my look", Asks = "Confirm remove", Kind = TacSimKitKind.Destructive, After = look.Removed, IsOut = look.IsRemovalOut };
            act.Names = "removes your saved look and the game's line about it. Your own words stay.";
            if (!look.IsTold) act.Reason = NotTold;
            else if (look.Saved == null) act.Reason = NoLook;
            else if (!look.IsSent) act.Command = "+avatar/reset";
            return act;
        }

        // ---- What differs ------------------------------------------------------------------------------------------------------------

        private static readonly string[] Numbers = { "No", "One", "Two", "Three", "Four", "Five", "Six", "Seven", "Eight", "Nine", "Ten", "Eleven" };

        private static string NameOf(TacSimLookPart part) => part switch
        {
            TacSimLookPart.Hair => "the hairstyle",
            TacSimLookPart.HairColor => "the hair color",
            TacSimLookPart.Suit => "the suit color",
            TacSimLookPart.Trim => "the color of the visor and the trim",
            _ => $"the {part.ToString().ToLowerInvariant()}",
        };

        /// <summary>`Two choices differ from the saved look: the hairstyle and the hair color.` From four on they are only counted. Null for none.</summary>
        internal static string Differs(IReadOnlyList<TacSimLookPart> parts)
        {
            if (parts.Count == 0) return null;
            string many = parts.Count == 1 ? "One choice differs from the saved look" : $"{Numbers[Math.Min(parts.Count, Numbers.Length - 1)]} choices differ from the saved look";
            if (parts.Count > 3) return $"{many}.";
            var names = parts.Select(NameOf).ToList();
            return $"{many}: {(names.Count == 1 ? names[0] : $"{string.Join(", ", names.Take(names.Count - 1))} and {names[names.Count - 1]}")}.";
        }

        // ---- The choices ---------------------------------------------------------------------------------------------------------------

        /// <summary>Why the bangs that are on cannot be seen, or null.</summary>
        internal static string BangsAside(TacSimAvatarProfile look) => look.Bangs > 0 && !look.ShowsBangs ? "shows with style 3" : null;

        /// <summary>The gear that this body can wear, in the order of the game's list.</summary>
        internal static IEnumerable<AvatarGearFlags> GearOf(PlayerAvatarPreset body) =>
            ((AvatarGearFlags[])Enum.GetValues(typeof(AvatarGearFlags))).Where(piece => TacSimAvatarProfile.GetGearLabel(body, piece) != null);

        internal static bool WearsOwnColors(TacSimAvatarProfile look) => look.Outfit == TacSimAvatarProfile.MaxOutfitIndex;

        /// <summary>The place of a color by its code, or null for one that is not among them: another client takes every color.</summary>
        internal static int? PlaceOf(AvatarColorSwatch[] colors, string hex)
        {
            int at = Array.FindIndex(colors, one => string.Equals(one.Hex, hex, StringComparison.OrdinalIgnoreCase));
            return at < 0 ? (int?)null : at;
        }
    }
}
