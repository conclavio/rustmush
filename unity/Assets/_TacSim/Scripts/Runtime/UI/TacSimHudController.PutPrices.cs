using System;
using TacSim.Net;

namespace TacSim.UI
{
    /// <summary>The pages of the tab Prices &amp; listings, the counts of its sidebar, and its way out.</summary>
    public sealed partial class TacSimHudController
    {
        private TacSimPricesState _pricesState;

        /// <summary>
        /// Puts all four pages in, and with them the tab stands. While the money has no tab of its own the older body of this one still holds it, so this is
        /// called from `PutPrices` only once that one stands.
        /// </summary>
        internal void PutPricePages()
        {
            if (Prices.Stands) return;
            _pricesState = new TacSimPricesState(this, Prices);
            Prices.Out = SendOffers;
            Prices.Sides = () => TacSimMoneySections.SidesOf<TacSimPricesSection>(TacSimMoneySections.NameOf, section =>
                section == TacSimPricesSection.Yours ? TacSimListingRows.CountOf(_pricesState.Data(TacSimListingRows.Listings), _pricesState.Data(TacSimListingRows.Orders), _pricesState.Data(TacSimListingRows.Sales)) : null);
            Prices.Put(nameof(TacSimPricesSection.Yours), new TacSimYoursView(Prices, _pricesState, _uiFont));
            Prices.Put(nameof(TacSimPricesSection.Prices), new TacSimPricesView(this, Prices, _pricesState, _uiFont));
            Prices.Put(nameof(TacSimPricesSection.Lots), new TacSimLotsView(Prices, _pricesState, _uiFont));
            Prices.Put(nameof(TacSimPricesSection.Offer), new TacSimOfferView(this, Prices, _pricesState, _uiFont));
        }

        internal T PricePage<T>() where T : class, ITacSimDeskPage
        {
            foreach (TacSimPricesSection section in Enum.GetValues(typeof(TacSimPricesSection)))
                if (Prices.Host.PageOf(section.ToString()) is T page) return page;
            return null;
        }

        /// <summary>One line goes out at once. Several go one after another, each when the list shows that the one before it is done.</summary>
        private void SendOffers(string lines)
        {
            string[] each = lines.Split('\n');
            if (each.Length == 1) SendCommand(lines);
            else BatchQueue.Enqueue(each, line => OnCommandSubmitted?.Invoke(line), _ => AskForTrade());
        }

        partial void PickOfPrices(TacSimPricesSection section, string good, string lot)
        {
            if (section == TacSimPricesSection.Prices && good != null) PricePage<TacSimPricesView>()?.Pick(good);
            if (section != TacSimPricesSection.Offer) return;
            if (lot != null) PricePage<TacSimOfferView>()?.Sell(lot);
            else if (good != null) PricePage<TacSimOfferView>()?.BidFor(good);
        }
    }
}
