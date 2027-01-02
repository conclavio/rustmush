using System;
using System.Collections.Generic;
using System.Linq;

namespace TacSim.UI
{
    /// <summary>The sections of the tab Money, in the order of its sidebar. The first one is open when nobody has been there.</summary>
    internal enum TacSimMoneySection { Overview, Accounts, Signatures, Contracts, Debts, Things, Vaults }

    /// <summary>The sections of the tab Prices &amp; listings, in the order of its sidebar. It opens on `Prices`.</summary>
    internal enum TacSimPricesSection { Yours, Prices, Lots, Offer }

    /// <summary>The ids and the names of the sections of both tabs, and their sidebars: one list without a label.</summary>
    internal static class TacSimMoneySections
    {
        internal static string NameOf(TacSimMoneySection section) => section == TacSimMoneySection.Things ? "Things and loans" : section.ToString();
        internal static string NameOf(TacSimPricesSection section) => section == TacSimPricesSection.Offer ? "Post an offer" : section.ToString();

        /// <summary>The ids of the sections, the one that a tab opens on before the others.</summary>
        internal static IReadOnlyList<string> Ids<T>(T first) where T : struct, Enum => Enum.GetNames(typeof(T)).OrderBy(id => id != first.ToString()).ToArray();

        /// <param name="count">How much is in a section, or null: nobody has said it, or there is nothing to count. It is never 0 for that.</param>
        internal static IReadOnlyList<TacSimKitSideGroup> SidesOf<T>(Func<T, string> name, Func<T, int?> count) where T : struct, Enum =>
            new[] { new TacSimKitSideGroup(null, ((T[])Enum.GetValues(typeof(T))).Select(section => new TacSimKitSideRow(section.ToString(), name(section), count(section))).ToArray()) };
    }
}
