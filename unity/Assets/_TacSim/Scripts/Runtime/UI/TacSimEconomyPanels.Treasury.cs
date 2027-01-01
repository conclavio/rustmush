using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TacSim.Core;
using TacSim.Net;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// The treasury of the History tab, and the cards of what the player owes (doc 53 unit CL.39), from `port.finance`. <see cref="TacSimTreasury"/> has
    /// their words.
    /// </summary>
    public sealed partial class TacSimEconomyPanels
    {
        private readonly PortFeedPane _treasuryFeed = new PortFeedPane(TacSimMarketBooks.Feed, TacSimTreasury.Lists);
        private readonly Dictionary<string, TacSimActRows> _treasuryRows = new Dictionary<string, TacSimActRows>(StringComparer.Ordinal);
        private readonly Dictionary<string, TacSimAskAgain> _treasuryAgain = TacSimTreasury.Lists.ToDictionary(list => list, _ => new TacSimAskAgain());
        private TacSimActRows _composerRows;
        private GameObject _treasuryDeskPanel;
        private InputField _treasuryFromInput;
        private InputField _treasuryToInput;
        private InputField _treasuryAmountInput;
        private InputField _treasuryAssetOrForInput;
        private InputField _treasuryReasonInput;
        public bool IsTreasuryDeskOpen => _treasuryDeskPanel != null && _treasuryDeskPanel.activeSelf;

        public int ParsedDebtCount { get; private set; }

        public void SetTreasuryDeskOpen(bool open)
        {
            if (_treasuryDeskPanel == null) return;
            OpenDesk(_treasuryDeskPanel, open);
        }

        public void SetTreasuryComposerInputsForTests(
            string fromAccount,
            string toAccount,
            string creditsText,
            string assetOrFor = "",
            string reason = "")
        {
            if (_treasuryFromInput != null) _treasuryFromInput.text = fromAccount ?? string.Empty;
            if (_treasuryToInput != null) _treasuryToInput.text = toAccount ?? string.Empty;
            if (_treasuryAmountInput != null) _treasuryAmountInput.text = creditsText ?? string.Empty;
            if (_treasuryAssetOrForInput != null) _treasuryAssetOrForInput.text = assetOrFor ?? string.Empty;
            if (_treasuryReasonInput != null) _treasuryReasonInput.text = reason ?? string.Empty;
        }

        private decimal ResolveTreasuryAmountCredits()
        {
            string raw = _treasuryAmountInput != null ? (_treasuryAmountInput.text ?? string.Empty).Trim() : string.Empty;
            return decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out decimal val) && val > 0m
                ? val
                : 0m;
        }

        /// <summary>What the player owes themselves, the charges that the server takes by itself too.</summary>
        private List<ParsedDebtCard> _debts = new List<ParsedDebtCard>();

        internal JsonNode TreasuryAccounts => _treasuryFeed.View("accounts").Data;
        internal string TreasuryShown => string.Join("\n", _treasuryRows.Values.Prepend(_composerRows).Select(rows => rows.Shown));
        internal IEnumerable<Button> TreasuryButtons(string label) => _treasuryRows.Values.Prepend(_composerRows).SelectMany(rows => rows.Buttons(label));

        partial void AddMoneyButtons(Transform row)
        {
            CreateButton(row, "Treasury", new Color(0.24f, 0.34f, 0.56f), () =>
                SetTreasuryDeskOpen(!IsInFront(_treasuryDeskPanel)));
            CreateButton(row, "Assets", new Color(0.20f, 0.38f, 0.48f), () => SetAssetsOpen(!IsInFront(_assetsPanel)));
        }

        partial void BuildMoney()
        {
            // The treasury (CL.39): what to pay, and the rows of `port.finance` below it.
            _treasuryDeskPanel = CreatePanel(HistoryTabBody.transform, "TreasuryGovernancePanel", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -234f), new Vector2(0f, -162f), new Color(0.05f, 0.11f, 0.20f, 0.96f));
            var treasActionRow = CreateRow(_treasuryDeskPanel.transform, "TreasuryComposerRow", -32f, -4f);
            _treasuryFromInput = CreateMiniInput(treasActionRow, "From #", string.Empty);
            _treasuryToInput = CreateMiniInput(treasActionRow, "To #", string.Empty);
            _treasuryAmountInput = CreateMiniInput(treasActionRow, "Credits", "100");
            _treasuryAssetOrForInput = CreateMiniInput(treasActionRow, "Asset/For", string.Empty);
            _treasuryReasonInput = CreateMiniInput(treasActionRow, "Reason", string.Empty);
            CreateButton(treasActionRow, "Refresh", new Color(0.18f, 0.38f, 0.54f), () => _treasuryFeed.Refresh());
            BuildTreasury();
            _treasuryDeskPanel.SetActive(false);

            BuildVaults();
            BuildAssets();
            _desks.AddRange(new[] { _treasuryDeskPanel, _assetsPanel, _vaultsPanel });
        }

        private void BuildTreasury()
        {
            var rows = NewDeskScroll(_treasuryDeskPanel.transform, "TreasuryRowsScroll", -36f);
            _composerRows = NewDeskRows(NewDeskSection(rows, "TreasuryPay", null), SendTreasuryAct, () => _treasuryFeed.View("accounts"));
            foreach (string list in TacSimTreasury.Lists)
                _treasuryRows[list] = NewDeskRows(NewDeskSection(rows, $"Treasury_{list}", TacSimTreasury.WordsOf(list).Title), SendTreasuryAct, () => _treasuryFeed.View(list));
            foreach (var input in new[] { _treasuryFromInput, _treasuryToInput, _treasuryAmountInput, _treasuryAssetOrForInput, _treasuryReasonInput })
                input.onValueChanged.AddListener(_ => DrawComposer());
            DrawTreasury();
        }

        /// <summary>An act changes more than its own list: a hold that is released is money on an account.</summary>
        private void SendTreasuryAct(string command)
        {
            SendInTurn(command);
            // The record of an account is only read, and changes nothing.
            if (!command.StartsWith("@econ/history", StringComparison.Ordinal)) _treasuryFeed.Refresh();
        }

        /// <summary>Asks for the treasury while it is on the screen. It may run in every frame.</summary>
        private void FollowTreasury(PortFeedStore feeds, bool history)
        {
            _treasuryFeed.Follow(history && IsTreasuryDeskOpen, feeds);
            if (!_treasuryFeed.IsShown) return;
            bool due = false;
            foreach (string list in TacSimTreasury.Lists) due |= _treasuryAgain[list].IsDue(_treasuryFeed.View(list));
            if (due) _treasuryFeed.Refresh();
        }

        partial void FollowMoney(PortFeedStore feeds, bool isOpen)
        {
            FollowTreasury(feeds, isOpen);
            FollowVaults(feeds, isOpen);
            FollowAssets(feeds, isOpen);
        }

        partial void ReadMoney()
        {
            bool treasury = false;
            foreach (string list in TacSimTreasury.Lists) treasury |= Fresh(_treasuryFeed, list, "treasury/" + list);
            if (treasury) DrawTreasury();
            bool titles = Fresh(_titlesFeed, "assets", "assets");
            if (Fresh(_lotsFeed, "lots", "lots") | Fresh(_vaultsFeed, "vaults", "vaults")) DrawVaults();
            if (titles) DrawAssets();
            if (Fresh(_grantsFeed, "unit_grants", "unit_grants") | Fresh(_hullsFeed, "hulls", "hulls")) DrawGrants();
            if (Fresh(_booksFeed, "obligations", "debts"))
            {
                var debts = _booksFeed.View("obligations").Data;
                _debts = debts != null ? TacSimMarketBooks.DebtsOf(debts) : new List<ParsedDebtCard>();
            }
        }

        partial void MoneyRoomChanged()
        {
            RefreshVaults();
            _titlesFeed.Refresh();
        }

        partial void DrawDebtCards()
        {
            ParsedDebtCount = _debts.Count;
            foreach (var d in _debts)
            {
                var card = CreateCardRow(_bookCardsRoot, $"DebtCard_{d.Id}", d.IsDelinquent ? new Color(0.32f, 0.10f, 0.12f, 0.94f) : new Color(0.10f, 0.18f, 0.28f, 0.94f), 40f);
                var lbl = CreateText(card.transform,
                    $"[{(d.IsDelinquent ? "DELINQUENT" : "DUE")}] Debt #{d.Id} · {d.AmountText} to {d.Creditor}{Because(d.Pay)}",
                    12, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                FitWords(lbl);
                SetRect(lbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(d.Pay.Offered ? -128f : -10f, -2f));
                if (!d.Pay.Offered) continue;
                var btn = CreateBookButton(card.transform, "obligations", "PAY NOW", "CONFIRM PAY", new Color(0.56f, 0.26f, 0.16f),
                    $"Press again to pay {d.AmountText} for debt #{d.Id}.", d.PayCommand);
                if (!d.Pay.Interactable) btn.interactable = false;
                SetRect(btn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-120f, 4f), new Vector2(-8f, -4f));
            }
            BookLine("DebtLine", "obligations", "All clear — no open debts or arrears.");
        }

        private void DrawTreasury()
        {
            foreach (string list in TacSimTreasury.Lists)
            {
                var view = _treasuryFeed.View(list);
                _treasuryRows[list].Draw(TacSimTreasury.Cards(list, view, TreasuryAccounts, AccountActs),
                    TacSimSquadFeeds.ListLine(view, TacSimTreasury.WordsOf(list).Empty));
            }
            DrawComposer();
        }

        private void DrawComposer() => _composerRows.Draw(new[]
        {
            TacSimTreasury.ComposerCard(TreasuryAccounts, _treasuryFromInput.text, _treasuryToInput.text, ResolveTreasuryAmountCredits(),
                _treasuryAssetOrForInput.text, _treasuryReasonInput.text)
        }, null);

        private IEnumerable<TacSimAct> AccountActs(string id)
        {
            yield return new TacSimAct { Label = "PAY FROM", Local = () => _treasuryFromInput.text = "#" + id };
            yield return new TacSimAct { Label = "PAY INTO", Local = () => _treasuryToInput.text = "#" + id };
            yield return TacSimAct.Free("HISTORY", $"@econ/history #{id}");
        }

        partial void ForgetMoney()
        {
            _debts = new List<ParsedDebtCard>();
            ParsedDebtCount = 0;
            ForgetTreasury();
            ForgetVaults();
            ForgetAssets();
            if (_treasuryDeskPanel != null) _treasuryDeskPanel.SetActive(false);
            if (_treasuryFromInput != null) _treasuryFromInput.text = string.Empty;
            if (_treasuryToInput != null) _treasuryToInput.text = string.Empty;
            if (_treasuryAmountInput != null) _treasuryAmountInput.text = "100";
            if (_treasuryAssetOrForInput != null) _treasuryAssetOrForInput.text = string.Empty;
            if (_treasuryReasonInput != null) _treasuryReasonInput.text = string.Empty;
        }

        /// <summary>Another character plays.</summary>
        private void ForgetTreasury()
        {
            foreach (var rows in _treasuryRows.Values) rows.Forget();
            _composerRows?.Forget();
        }
    }
}
