using System;
using System.Collections.Generic;
using System.Linq;

namespace TacSim.World
{
    /// <summary>
    /// The parts of a machine in words, for the card of the target and for that of the own machine: one order for both, the four steps in which the parts of a
    /// target are told, and the weakest plate of an own part.
    /// </summary>
    internal static class TacSimFightParts
    {
        private static int Rank(string id)
        {
            if (id == "head") return 0;
            if (id is "torso" or "hull" or "chassis") return 1;
            if (id == "turret") return 2;
            if (id.EndsWith("arm", StringComparison.Ordinal)) return 3;
            if (id.EndsWith("leg", StringComparison.Ordinal)) return 4;
            if (id.EndsWith("track", StringComparison.Ordinal) || id.EndsWith("wheels", StringComparison.Ordinal)) return 5;
            return id == "engine" ? 6 : 7;
        }

        /// <summary>Head, torso or hull, turret, arms, legs, tracks or wheels, engine, and then whatever else there is, by name. No damage moves a part.</summary>
        internal static IReadOnlyList<T> Ordered<T>(IEnumerable<T> parts, Func<T, string> id) => parts.OrderBy(part => Rank(id(part))).ThenBy(id, StringComparer.Ordinal).ToList();

        // ---- A target ----------------------------------------------------------------------------------------

        /// <summary>How many of three steps are left of a part that reads `g`, `y`, `r` or `d`. Null for a letter that this client does not know.</summary>
        internal static int? StepsOf(char letter) => letter switch { 'g' => 3, 'y' => 2, 'r' => 1, 'd' => 0, _ => (int?)null };
        /// <summary>A part is never `intact`: only the whole is, when the server says so.</summary>
        internal static string WordOf(char letter) => letter switch { 'g' => "mostly whole", 'y' => "damaged", 'r' => "badly damaged", 'd' => "destroyed", _ => "unknown" };

        // ---- The own machine ---------------------------------------------------------------------------------

        private static float ShareOf(TacSimFightFrame.Plate plate) => plate.Armor / (float)plate.Most;

        /// <summary>The plate with the least of its armor left, or null for a part that has none. Of two that are alike it is the first of the feed.</summary>
        internal static TacSimFightFrame.Plate WeakestPlate(TacSimFightFrame.Part part) => part.Plates.Where(plate => plate.Most > 0).OrderBy(ShareOf).FirstOrDefault();

        private static float? InsideShare(TacSimFightFrame.Part part) => part.Inside is { } left && part.InsideMax is > 0 and var most ? left / (float)most : (float?)null;

        /// <summary>What the bar of a part shows: its weakest plate, or what is inside of one that has no plate. Null while nobody told either.</summary>
        internal static float? BarOf(TacSimFightFrame.Part part) => part.IsGone ? 0f : WeakestPlate(part) is { } plate ? ShareOf(plate) : InsideShare(part);

        /// <summary>
        /// `rear 40 of 250`, `no front armor`, `inside 40 of 120` of a part without a plate, and `gone` for one that the server calls destroyed and for no other.
        /// The left track has a left plate, and its name says that already.
        /// </summary>
        internal static string PlateWords(TacSimFightFrame.Part part)
        {
            if (part.IsGone) return "gone";
            if (!(WeakestPlate(part) is { } plate)) return InsideWords(part) ?? "unknown";
            string side = TacSimFightWords.Inside(part.Id).Split(' ').Contains(plate.Id) ? "armor" : TacSimFightWords.Inside(plate.Id);
            return plate.Armor > 0 ? $"{side} {plate.Armor} of {plate.Most}" : side == "armor" ? "no armor" : $"no {side} armor";
        }

        private static string InsideWords(TacSimFightFrame.Part part) => InsideShare(part) == null ? null : $"inside {part.Inside} of {part.InsideMax}";

        /// <summary>What is left inside, as soon as that is not all of it. Null for a part that is gone, for one that has nothing inside, and where the line over it says it already.</summary>
        internal static string HurtInside(TacSimFightFrame.Part part) => part.IsGone || WeakestPlate(part) == null || !(InsideShare(part) < 1f) ? null : InsideWords(part);

        /// <summary>It is gone, or has a quarter or less of a plate or of what is inside.</summary>
        internal static bool IsNearlyGone(TacSimFightFrame.Part part) => LeastOf(part) * 100f <= TacSimFightState.NearlyGonePercent;

        private static float LeastOf(TacSimFightFrame.Part part) => part.IsGone ? -1f : Math.Min(WeakestPlate(part) is { } plate ? ShareOf(plate) : 1f, InsideShare(part) ?? 1f);

        /// <summary>The worst part in one line, `right arm: front 5 of 230`, for the card while it is folded. `all whole` when nothing is missing, and null while nobody told any of it.</summary>
        internal static string Worst(TacSimFightFrame frame)
        {
            if (frame.Parts.All(part => BarOf(part) == null)) return null;
            var worst = Ordered(frame.Parts, part => part.Id).OrderBy(LeastOf).First();
            if (LeastOf(worst) >= 1f) return "all whole";
            string name = TacSimFightWords.Inside(worst.Id);
            return worst.IsGone ? $"{name} gone" : $"{name}: {string.Join(", ", new[] { PlateWords(worst), HurtInside(worst) }.Where(words => words != null))}";
        }

        // ---- A lock ------------------------------------------------------------------------------------------

        private static string SideToYou(string aspect) => aspect switch { "left" or "right" => $"{aspect} side", "front" or "rear" => aspect, _ => null };

        /// <summary>How far it is, in the words of the server. `beyond` is past the last reach of the own main gun, and a machine without guns has no such word.</summary>
        private static string Band(TacSimFightFrame frame, string band) => frame.Guns.Count == 0 || string.IsNullOrEmpty(band) ? null : band == "beyond" ? "beyond your gun's reach" : TacSimFightWords.Inside(band);

        /// <summary>The distance of a contact. The lock has a finer one of its own.</summary>
        internal static int? MetersTo(TacSimFightFrame frame, TacSimFightFrame.Contact one) => one.Id == frame.LockId && frame.LockRangeM is { } fine ? fine : one.RangeM;

        /// <summary>The same in words, `260 m` or `1.6 km`, in the one form for every place of the screen. Null while nobody told it.</summary>
        internal static string DistanceTo(TacSimFightFrame frame, TacSimFightFrame.Contact one) => MetersTo(frame, one) is { } meters ? TacSimFightWords.Distance(meters) : null;

        /// <summary>`left side to you`, and nothing of a wreck or of a side that nobody told.</summary>
        internal static string FacingOf(TacSimFightFrame.Contact one) => !one.IsWreck && SideToYou(one.Aspect) is { } side ? $"{side} to you" : null;
        internal static string MotionOf(TacSimFightFrame.Contact one) => one.IsWreck || one.Moves == null ? null : one.Moves == true ? "moves" : "stands";
        /// <summary>A wreck is called one already.</summary>
        internal static string HealthOf(TacSimFightFrame.Contact one) => one.IsWreck ? null : one.Health;

        /// <summary>`100 m · close · front to you · stands · intact`, from the longest to the shortest. What nobody told is left out.</summary>
        internal static IEnumerable<string> FactsOf(TacSimFightFrame frame)
        {
            var one = frame.Lock;
            foreach (string aspect in new[] { FacingOf(one), one.IsWreck ? null : SideToYou(one.Aspect) })
                yield return Join(DistanceTo(frame, one), Band(frame, one.Band), aspect, MotionOf(one), HealthOf(one));
        }

        internal static string Join(params string[] parts) => string.Join(" · ", parts.Where(part => !string.IsNullOrEmpty(part)));

        /// <summary>
        /// The chance of each gun to hit the lock, as the server works it out: whole percent, or `out of reach`. Only a hostile lock has any, and a gun without one
        /// is not there. They stand in the order of the slots.
        /// </summary>
        internal static IReadOnlyList<(string Gun, string Chance)> Chances(TacSimFightFrame frame, IEnumerable<TacSimGunNow> guns) =>
            frame?.Lock is { IsWreck: false, Side: TacSimFightSide.Hostile } ? guns.Where(gun => gun.Gun != null && (gun.Word == TacSimGunWord.OutOfReach || gun.Gun.Percent != null))
                .Select(gun => (TacSimFightWords.Gun(gun.Id), gun.Word == TacSimGunWord.OutOfReach ? null : $"{gun.Gun.Percent}%")).ToList() : (IReadOnlyList<(string, string)>)Array.Empty<(string, string)>();
    }
}
