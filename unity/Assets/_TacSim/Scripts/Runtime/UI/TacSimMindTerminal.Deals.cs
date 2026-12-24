using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using TacSim.Core;
using TacSim.Net;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// The Market screen for an organization, the renewal of an owner's license, forks, offers and listings, and the
    /// Registry's part of the workshop (doc 53 unit CL.36). They have what the raw desks of the trade window had. The twins
    /// are `market.svelte.ts` and `MindRegistry.svelte` on the web, and `web/src/lib/fixtures/market/form_words.json` holds the
    /// sentences together.
    /// </summary>
    public sealed partial class TacSimMindTerminal
    {
        internal const string NotForkable = "Only an open license of your own can be forked.";
        internal const string YoursAlone = "This is not done for an organization. Clear the organization's number to act for yourself.";
        internal const string NoOrganization = "Enter the organization's number, or nothing for yourself.";
        internal const string NoQuote = "You have no open quote for this listing. Ask for one first.";
        internal const string NoRenewalPrice = "No renewal offer with a price waits. Request one first.";
        internal const string NoForkName = "Enter a name for the fork.";
        internal const string AttestNote = "It is free, and it is due once the term has ended. Your open listings of this mind close, so list it again.";
        internal const string ForkNote = "It makes a working copy in your library under this name.";
        internal const string MoreOffers = "There are more offers, which are not shown.";
        private const string NoRow = "Select a row first.";
        private const string NotRenewable = "This license is not renewable now.";
        private const string NotOfferable = "This holding cannot be offered now.";
        private const string NotListable = "This filed mind cannot be listed now.";
        private const string NoNumber = "Enter the number the seller named.";
        private const string NoOfferTerms = "Enter the player and the price in credits.";
        private static readonly string[] ListingForms = { "sealed", "open", "open_resale" };

        /// <summary>The organization that the player acts for, by number, and null for themself.</summary>
        public long? Organization { get; private set; }
        /// <summary>The holding that the deals are about.</summary>
        private MindHoldingRowView _picked;
        /// <summary>What the buyer needs for the last offer. No page has it, so it stays until the player picks a row.</summary>
        private string _closing;

        private InputField _marketOrganizationInput, _holdingsOrganizationInput;
        private InputField _dealPlayerInput, _dealPriceInput, _forkNameInput, _royaltyInput, _acceptNumberInput, _acceptPriceInput;
        private Text _pickedText, _dealText;
        private Text _attestLbl, _offerLbl, _forkLbl, _listLbl, _acceptLbl, _formLbl, _transferLbl, _acceptKindLbl;
        private int _listingForm;
        private bool _listTransferable = true, _acceptsFiled;
        private InputField _registryRevisionInput, _registryCharterInput, _registryFiledInput, _registryHullsInput, _registryClaimInput;

        // ---- Words --------------------------------------------------------------------------------------

        private static long Days(long seconds) => (Math.Max(0, seconds) + 86_399) / 86_400;

        internal static string RenewalOfferText(MindRenewalOfferView offer) =>
            $"The offer: {offer.PriceText} for {offer.TermDays} IC days, open for {Days(offer.LeftIcSeconds)} more IC days.";

        internal static string LicenseOfferText(MindLicenseOfferView offer) => $"offered: license {offer.Licence} {offer.PriceText} {offer.ExpiresInSeconds}s";

        internal static string ActsFor(long? organization) => organization == null ? string.Empty : $"Acting for organization {organization}.";

        internal static string BuysFor(long? organization) => organization == null ? string.Empty : $" Organization {organization} buys it, and its treasury pays.";

        internal static string AttestTitle(MindHoldingRowView row) => $"Renew the owner's license of filed mind {row.FiledId}: {row.Name}";

        internal static string ForkTitle(MindHoldingRowView row) => $"Fork license {row.LicenceId}: {row.Name}";

        // ---- For whom -----------------------------------------------------------------------------------

        /// <summary>From now on the screen reads and acts for that organization, or for the player alone.</summary>
        public void ChooseOrganization(string typed)
        {
            string number = (typed ?? string.Empty).Trim().TrimStart('#');
            if (number.Length > 0 && !Regex.IsMatch(number, @"^\d{1,15}$"))
            {
                SetStatus(NoOrganization);
                return;
            }
            Organization = number.Length == 0 ? (long?)null : long.Parse(number);
            foreach (var input in new[] { _marketOrganizationInput, _holdingsOrganizationInput })
                if (input != null) input.text = number;
            MarketPage = null;
            HoldingsPage = null;
            _picked = null;
            _closing = null;
            RefreshMarketPane();
            RefreshHoldingsPane();
            RequestMarketListings();
            RequestHoldings(HoldingsSection);
            SetStatus(Organization == null ? "Acting for yourself." : ActsFor(Organization));
        }

        /// <summary>An answer for whom the screen no longer acts is left out.</summary>
        private bool IsForUs(long? organization) => organization == Organization;

        private MindOwnQuoteView OpenQuoteOf(string code) => MarketPage?.OwnQuotes.Find(quote => quote.Code == code && !quote.Expired);

        /// <summary>Pays an open quote. The player sees what they pay before the press (Q-53-7).</summary>
        private void PayQuote(string code, Text label, string idle)
        {
            var quote = OpenQuoteOf(code);
            if (quote == null)
            {
                SetStatus(NoQuote);
                return;
            }
            InvokeWithTwoClickConfirm($"pay_{code}", label, idle, "CONFIRM PAY", $"Pay {quote.PriceText} for listing {code} into escrow.{BuysFor(Organization)}",
                () => SendMarketAction("pay", code: code));
        }

        private void PayRenewal(MindHoldingRowView row, Text label)
        {
            if (row.RenewalOffer == null)
            {
                SetStatus(NoRenewalPrice);
                return;
            }
            InvokeWithTwoClickConfirm($"renew_pay_{row.LicenceId}", label, "Pay Renew", "CONFIRM PAY", $"Renew license {row.LicenceId}: {row.Name}. {RenewalOfferText(row.RenewalOffer)}",
                () => SendMarketAction("renew_pay", licence: row.LicenceId));
        }

        // ---- The deals over one holding -------------------------------------------------------------------

        public void PickHolding(MindHoldingRowView row)
        {
            _twice.Disarm();
            _picked = row;
            _closing = null;
            ShowPicked();
            ShowOffers();
        }

        private void ShowPicked()
        {
            if (_pickedText == null) return;
            _pickedText.text = _picked == null ? NoRow : _picked.Kind == "owner" ? $"Filed mind {_picked.FiledId}: {_picked.Name}" : $"License {_picked.LicenceId}: {_picked.Name}";
        }

        /// <summary>The picked holding, or null with the sentence that refuses.</summary>
        private MindHoldingRowView Picked(bool alone, string refusal, Func<MindHoldingRowView, bool> takes)
        {
            string says = _picked == null ? NoRow : takes(_picked) ? null : alone && Organization != null ? YoursAlone : refusal;
            if (says == null) return _picked;
            SetStatus(says);
            return null;
        }

        private void RenewOwnLicense()
        {
            var row = Picked(false, NotRenewable, holding => holding.Kind == "owner" && HasAction(holding.Actions, "attest"));
            if (row != null)
                InvokeWithTwoClickConfirm($"attest_{row.FiledId}", _attestLbl, "Renew Owner's", "CONFIRM", $"{AttestTitle(row)}. {AttestNote}", () => SendMarketAction("attest", filed: row.FiledId));
        }

        private void OfferHolding()
        {
            var row = Picked(true, NotOfferable, holding => HasAction(holding.Actions, holding.Kind == "owner" ? "charter" : "resell"));
            if (row == null) return;
            string player = _dealPlayerInput.text.Trim(), price = _dealPriceInput.text.Trim();
            if (player.Length == 0 || price.Length == 0)
            {
                SetStatus(NoOfferTerms);
                return;
            }
            bool filed = row.Kind == "owner";
            string what = filed ? $"filed mind {row.FiledId} and its charter" : $"license {row.LicenceId}";
            InvokeWithTwoClickConfirm($"offer_{what}={player}/{price}", _offerLbl, "Offer", "CONFIRM", $"Offer {what}: {row.Name} to {player} for {price}cr.",
                () => SendMarketAction(filed ? "charter" : "resell", filed: filed ? row.FiledId : (long?)null, licence: filed ? null : row.LicenceId, more: action =>
                {
                    action["player"] = JsonNode.FromString(player);
                    action["price"] = JsonNode.FromString(price);
                }, closing: $"{player} accepts it here with the {(filed ? "filed" : "license")} number {(filed ? row.FiledId : row.LicenceId)} and the price {price}."));
        }

        private void ForkHolding()
        {
            var row = Picked(true, NotForkable, holding => Organization == null && holding.Kind == "paid" && !holding.House && !holding.Revoked && holding.Form.StartsWith("open", StringComparison.Ordinal));
            if (row == null) return;
            string name = _forkNameInput.text.Trim();
            if (name.Length == 0)
            {
                SetStatus(NoForkName);
                return;
            }
            InvokeWithTwoClickConfirm($"fork_{row.LicenceId}={name}", _forkLbl, "Fork", "CONFIRM", $"{ForkTitle(row)}. {ForkNote}",
                () => SendMarketAction("fork", licence: row.LicenceId, more: action => action["name"] = JsonNode.FromString(name)));
        }

        private void ListHolding()
        {
            var row = Picked(true, NotListable, holding => holding.Kind == "owner" && HasAction(holding.Actions, "publish"));
            if (row == null) return;
            string typed = _royaltyInput.text.Trim();
            long royalty = 0;
            if (typed.Length > 0 && (!long.TryParse(typed, out royalty) || royalty < 0 || royalty > 300))
            {
                SetStatus("Request refused: invalid market royalty");
                return;
            }
            string form = ListingForms[_listingForm];
            string resale = _listTransferable ? "can be sold on" : "cannot be sold on";
            InvokeWithTwoClickConfirm($"publish_{row.FiledId}_{form}_{royalty}_{_listTransferable}", _listLbl, "List", "CONFIRM",
                $"List filed mind {row.FiledId}: {row.Name}. Form {form.Replace('_', '-')}, royalty {royalty} per mille, and it {resale}.",
                () => SendMarketAction("publish", filed: row.FiledId, more: action =>
                {
                    action["form"] = JsonNode.FromString(form);
                    action["royalty"] = typed.Length == 0 ? JsonNode.Null : JsonNode.FromLong(royalty);
                    action["transfer"] = JsonNode.FromBool(_listTransferable);
                }));
        }

        /// <summary>Accepts an offer, or shows its terms while the price is empty.</summary>
        private void AcceptOffer()
        {
            if (Organization != null)
            {
                SetStatus(YoursAlone);
                return;
            }
            if (!long.TryParse(_acceptNumberInput.text.Trim().TrimStart('#'), out long number) || number <= 0)
            {
                SetStatus(NoNumber);
                return;
            }
            string price = _acceptPriceInput.text.Trim();
            bool filed = _acceptsFiled;
            void Send() => SendMarketAction(filed ? "charter_accept" : "resell_accept", filed: filed ? number : (long?)null, licence: filed ? (long?)null : number,
                more: action => action["price"] = price.Length == 0 ? JsonNode.Null : JsonNode.FromString(price));
            if (price.Length == 0) Send();
            else InvokeWithTwoClickConfirm($"accept_{filed}_{number}={price}", _acceptLbl, "Accept", "CONFIRM", $"Buy {(filed ? "filed mind" : "license")} {number} for {price}cr.", Send);
        }

        /// <summary>What the buyer needs for the last offer, and the offers that name the player. The first stands in the form.</summary>
        private void ShowOffers()
        {
            if (_dealText == null) return;
            var offers = HoldingsPage?.Offers ?? new List<MindLicenseOfferView>();
            _dealText.text = string.Join("\n", (_closing == null ? Array.Empty<string>() : new[] { _closing }).Concat(offers.Select(LicenseOfferText)).Concat(HoldingsPage?.MoreOffers == true ? new[] { MoreOffers } : Array.Empty<string>()));
            if (offers.Count > 0 && _acceptNumberInput.text.Length == 0) _acceptNumberInput.text = offers[0].Licence.ToString();
        }

        private InputField BuildOrganizationInput(Transform bar)
        {
            var input = CreateMiniInput(bar, "Organization #", string.Empty);
            CreateBtn(bar, "Act For", new Color(0.30f, 0.30f, 0.50f), () => ChooseOrganization(input.text));
            return input;
        }

        /// <summary>The two bars under the section bar of the holdings, and the offers that name the player.</summary>
        private void BuildDealBars()
        {
            var bar = CreateRow(_holdingsPane.transform, "DealBar", -112f, -82f);
            _pickedText = CreateTxt(bar, NoRow, 12, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.70f, 0.92f, 1f));
            _attestLbl = CreateBtn(bar, "Renew Owner's", new Color(0.18f, 0.42f, 0.46f), RenewOwnLicense).GetComponentInChildren<Text>();
            _dealPlayerInput = CreateMiniInput(bar, "Player", string.Empty);
            _dealPriceInput = CreateMiniInput(bar, "Price cr", string.Empty);
            _offerLbl = CreateBtn(bar, "Offer", new Color(0.16f, 0.48f, 0.36f), OfferHolding).GetComponentInChildren<Text>();
            _forkNameInput = CreateMiniInput(bar, "Fork name", string.Empty);
            _forkLbl = CreateBtn(bar, "Fork", new Color(0.22f, 0.38f, 0.50f), ForkHolding).GetComponentInChildren<Text>();

            var second = CreateRow(_holdingsPane.transform, "ListingBar", -146f, -116f);
            _formLbl = CreateBtn(second, ListingForms[0], new Color(0.28f, 0.28f, 0.46f), () =>
            {
                _listingForm = (_listingForm + 1) % ListingForms.Length;
                _formLbl.text = ListingForms[_listingForm].Replace('_', '-');
            }).GetComponentInChildren<Text>();
            _royaltyInput = CreateMiniInput(second, "Royalty 0-300", string.Empty);
            _transferLbl = CreateBtn(second, "Resale: yes", new Color(0.28f, 0.28f, 0.46f), () =>
            {
                _listTransferable = !_listTransferable;
                _transferLbl.text = _listTransferable ? "Resale: yes" : "Resale: no";
            }).GetComponentInChildren<Text>();
            _listLbl = CreateBtn(second, "List", new Color(0.18f, 0.46f, 0.38f), ListHolding).GetComponentInChildren<Text>();
            _acceptKindLbl = CreateBtn(second, "License", new Color(0.28f, 0.28f, 0.46f), () =>
            {
                _acceptsFiled = !_acceptsFiled;
                _acceptKindLbl.text = _acceptsFiled ? "Filed" : "License";
            }).GetComponentInChildren<Text>();
            _acceptNumberInput = CreateMiniInput(second, "Offered #", string.Empty);
            _acceptPriceInput = CreateMiniInput(second, "Price, or none", string.Empty);
            _acceptLbl = CreateBtn(second, "Accept", new Color(0.48f, 0.34f, 0.14f), AcceptOffer).GetComponentInChildren<Text>();

            _dealText = CreateTxt(_holdingsPane.transform, string.Empty, 12, FontStyle.Normal, TextAnchor.UpperLeft, new Color(0.98f, 0.88f, 0.60f));
            _dealText.verticalOverflow = VerticalWrapMode.Truncate;
            SetRect(_dealText.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(4f, -210f), new Vector2(-4f, -174f));
        }

        // ---- The Registry ---------------------------------------------------------------------------------

        private void BuildRegistryBars()
        {
            var bar = CreateRow(_workshopPane.transform, "RegistryRow", -134f, -104f);
            _registryRevisionInput = CreateMiniInput(bar, "Saved revision", string.Empty);
            AddRegistryButton(bar, "rate", "Rate");
            _registryCharterInput = CreateMiniInput(bar, "Charter name", string.Empty);
            AddRegistryButton(bar, "file", "File");
            _registryFiledInput = CreateMiniInput(bar, "Filed #", string.Empty);
            AddRegistryButton(bar, "update", "Update");
            var claims = CreateRow(_workshopPane.transform, "ClaimRow", -168f, -138f);
            _registryHullsInput = CreateMiniInput(claims, "Hulls #77 #91", string.Empty);
            _registryClaimInput = CreateMiniInput(claims, "Your claim", string.Empty);
            AddRegistryButton(claims, "claim", "File A Claim");
        }

        private void AddRegistryButton(Transform bar, string kind, string label)
        {
            Text text = null;
            text = CreateBtn(bar, label, new Color(0.24f, 0.36f, 0.52f), () => AskRegistry(kind, text, label)).GetComponentInChildren<Text>();
        }

        private void AskRegistry(string kind, Text label, string idle)
        {
            // Without one the newest saved revision is meant.
            string revision = _registryRevisionInput.text.Trim();
            if (revision.Length == 0 && LoadedDraftBase != null && LoadedDraftBase["revision"].IsNumber) revision = LoadedDraftBase.Str("revision");
            var act = TacSimMindRegistry.ActOf(kind, LoadedMindName, revision, _registryCharterInput.text, _registryFiledInput.text, _registryHullsInput.text, _registryClaimInput.text);
            void Send()
            {
                SendTrackedMindInvoke(act.Request, PendingMindOp.Other);
                SetStatus("Sent to the Registry.");
            }
            if (act.Request == null) SetStatus(act.Missing);
            else if (act.Names.Length == 0) Send();
            else InvokeWithTwoClickConfirm(act.Request.ToJson(), label, idle, "CONFIRM", $"{act.Names}.", Send);
        }

        private void ForgetDeals()
        {
            Organization = null;
            _picked = null;
            _closing = null;
            _listingForm = 0;
            _listTransferable = true;
            _acceptsFiled = false;
            if (_formLbl != null) _formLbl.text = ListingForms[0];
            if (_transferLbl != null) _transferLbl.text = "Resale: yes";
            if (_acceptKindLbl != null) _acceptKindLbl.text = "License";
            foreach (var input in new[] { _marketOrganizationInput, _holdingsOrganizationInput, _dealPlayerInput, _dealPriceInput, _forkNameInput, _royaltyInput, _acceptNumberInput, _acceptPriceInput,
                _registryRevisionInput, _registryCharterInput, _registryFiledInput, _registryHullsInput, _registryClaimInput })
                if (input != null) input.text = string.Empty;
        }
    }
}
