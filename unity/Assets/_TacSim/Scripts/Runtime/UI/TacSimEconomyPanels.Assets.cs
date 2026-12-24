using System;
using System.Collections.Generic;
using TacSim.Net;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// The assets and the unit grants on the History tab (doc 53 unit CL.54b), from `port.finance` and `port.fleet`.
    /// <see cref="TacSimAssets"/> has their words.
    /// </summary>
    public sealed partial class TacSimEconomyPanels
    {
        private readonly PortFeedPane _grantsFeed = new PortFeedPane(TacSimAssets.FleetFeed, "unit_grants");
        private readonly PortFeedPane _hullsFeed = new PortFeedPane(TacSimAssets.FleetFeed, "hulls");
        /// <summary>Where a thing can be put goes by the contracts too.</summary>
        private readonly PortFeedPane _contractsFeed = new PortFeedPane(TacSimMarketBooks.Feed, "contracts");
        private readonly TacSimAskAgain _grantsAgain = new TacSimAskAgain();
        private readonly TacSimLendForm _lend = new TacSimLendForm();
        private GameObject _assetsPanel;
        private InputField _loanToInput;
        private InputField _loanForInput;
        private InputField _lendToInput;
        private Button _lendOnBtn;
        private Button _lendReturnBtn;
        private Button _checkAccessBtn;
        private TacSimChoiceList _lendUnit;
        private TacSimChoiceList _lendUse;
        private TacSimChoiceList _checkUnit;
        private TacSimChoiceList _checkUse;
        private TacSimActRows _assetRows;
        private TacSimActRows _lendRows;
        private TacSimActRows _grantRows;
        /// <summary>When the grant that was sent for has landed.</summary>
        private float _grantLandsAt = float.MaxValue;
        private bool _assetsMoved;

        internal TacSimChoiceList LendUnit => _lendUnit;
        internal TacSimChoiceList LendUse => _lendUse;
        internal TacSimChoiceList CheckUnit => _checkUnit;
        internal TacSimChoiceList CheckUse => _checkUse;
        internal InputField LoanToInput => _loanToInput;
        internal InputField LoanForInput => _loanForInput;
        internal InputField LendToInput => _lendToInput;
        internal Button LendReturnButton => _lendReturnBtn;
        internal Button CheckAccessButton => _checkAccessBtn;
        internal string AssetsShown => _assetRows.Shown;
        internal string GrantsShown => $"{_lendRows.Shown}\n{_grantRows.Shown}";
        internal List<Button> AssetButtons(string label) => _assetRows.Buttons(label);
        internal List<Button> LendButtons(string label) => _lendRows.Buttons(label);
        internal List<Button> GrantButtons(string label) => _grantRows.Buttons(label);
        public bool IsAssetsOpen => _assetsPanel != null && _assetsPanel.activeSelf;

        private void BuildAssets()
        {
            _assetsPanel = CreatePanel(HistoryTabBody.transform, "AssetsPanel", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -530f), new Vector2(0f, -162f), new Color(0.04f, 0.12f, 0.19f, 0.96f));
            var bar = CreateRow(_assetsPanel.transform, "AssetsBarRow", -32f, -4f);
            CreateButton(bar, "Refresh", new Color(0.18f, 0.38f, 0.54f), RefreshAssets);
            CreateButton(bar, "Vaults", new Color(0.18f, 0.44f, 0.42f), () => SetVaultsOpen(!IsVaultsOpen));
            _loanToInput = CreateMiniInput(bar, "Lend to: #, name or org:name", string.Empty);
            _loanForInput = CreateMiniInput(bar, "What for", string.Empty);

            var lend = CreateRow(_assetsPanel.transform, "LendRow", -66f, -36f);
            _lendUnit = NewChoiceList(lend, "LendUnitChoices", DrawLend);
            _lendUse = NewChoiceList(lend, "LendUseChoices", DrawLend);
            _lendToInput = CreateMiniInput(lend, "Person #", string.Empty);
            _lendOnBtn = CreateButton(lend, string.Empty, new Color(0.20f, 0.32f, 0.44f), () =>
            {
                _lend.Delegate = !_lend.Delegate;
                DrawLend();
            });
            _lendReturnBtn = CreateButton(lend, string.Empty, new Color(0.20f, 0.32f, 0.44f), () =>
            {
                _lend.ReturnOnly = !_lend.ReturnOnly;
                DrawLend();
            });

            var check = CreateRow(_assetsPanel.transform, "CheckAccessRow", -100f, -70f);
            _checkUnit = NewChoiceList(check, "CheckUnitChoices", DrawCheck);
            _checkUse = NewChoiceList(check, "CheckUseChoices", DrawCheck);
            _checkUse.Draw(TacSimAssets.CheckUses());
            // Its answer is only read, and shows in the log.
            _checkAccessBtn = CreateButton(check, "Check Access", new Color(0.22f, 0.40f, 0.50f), () =>
            {
                string command = CheckAccessCommand();
                if (command.Length > 0) SendInTurn(command);
            });

            var rows = NewDeskScroll(_assetsPanel.transform, "AssetRowsScroll", -104f);
            _assetRows = NewDeskRows(NewDeskSection(rows, "Assets", "Assets"), SendAssetAct, () => _titlesFeed.View("assets"));
            _lendRows = NewDeskRows(NewDeskSection(rows, "Lend", "Unit Grants"), SendGrantAct, () => _grantsFeed.View("unit_grants"));
            _grantRows = NewDeskRows(NewDeskSection(rows, "UnitGrants", null), SendGrantAct, () => _grantsFeed.View("unit_grants"));
            _loanToInput.onValueChanged.AddListener(_ => DrawAssets());
            _loanForInput.onValueChanged.AddListener(_ => DrawAssets());
            _lendToInput.onValueChanged.AddListener(_ => DrawLend());
            _assetsPanel.SetActive(false);
            DrawAssets();
            DrawGrants();
        }

        public void SetAssetsOpen(bool open)
        {
            if (_assetsPanel == null) return;
            _assetsPanel.SetActive(open);
            UpdateHistoryVerticalLayout();
        }

        private void RefreshAssets()
        {
            _titlesFeed.Refresh();
            _grantsFeed.Refresh();
        }

        private void SendAssetAct(string command)
        {
            var view = _titlesFeed.View("assets");
            // One press sends it once, and not again before the list says what came of it.
            if (view.Old && view.Trouble == null) return;
            SendInTurn(command);
            _titlesFeed.Refresh();
            _vaultsFeed.Refresh();
        }

        private void SendGrantAct(string command)
        {
            SendInTurn(command);
            _grantsFeed.Refresh();
            // The grant lands a moment after its command, and nothing tells of it.
            _grantLandsAt = Time.unscaledTime + TacSimAssets.GrantLandsSeconds;
        }

        private string CheckAccessCommand() => TacSimEconomyParsers.FormatUnitGrantCheckCommand(_checkUnit.Value, _checkUse.Value);

        /// <summary>Asks for the sections while they are on the screen. It may run in every frame.</summary>
        private void FollowAssets(PortFeedStore feeds, bool history)
        {
            bool shown = history && IsAssetsOpen;
            _titlesFeed.Follow(history && (IsAssetsOpen || IsPersonalPostOpen), feeds);
            _grantsFeed.Follow(shown, feeds);
            _hullsFeed.Follow(shown, feeds);
            _contractsFeed.Follow(shown, feeds);
            if (!shown) return;
            // No hint of `assets` says that a vault or a contract changed.
            bool moved = _vaultsFeed.View("vaults").Old || _contractsFeed.View("contracts").Old;
            if (moved && !_assetsMoved) _titlesFeed.Refresh();
            _assetsMoved = moved;
            bool landed = Time.unscaledTime >= _grantLandsAt;
            if (landed) _grantLandsAt = float.MaxValue;
            if (_grantsAgain.IsDue(_grantsFeed.View("unit_grants")) | landed) _grantsFeed.Refresh();
        }

        private void DrawAssets()
        {
            var view = _titlesFeed.View("assets");
            _assetRows.Draw(TacSimAssets.AssetCards(view.Data, view.Frame, _loanToInput.text, _loanForInput.text), TacSimSquadFeeds.ListLine(view, TacSimAssets.NoAssets));
            DrawCheck();
        }

        private void DrawGrants()
        {
            var view = _grantsFeed.View("unit_grants");
            _grantRows.Draw(TacSimAssets.GrantCards(view.Data, view.Frame), TacSimSquadFeeds.ListLine(view, TacSimAssets.NoGrants));
            _lendUnit.Draw(TacSimAssets.LendChoices(view));
            DrawLend();
            DrawCheck();
        }

        private void DrawLend()
        {
            var view = _grantsFeed.View("unit_grants");
            _lend.Unit = _lendUnit.Value;
            _lendUse.Draw(TacSimAssets.LendUses(view.Data, _lend.Unit));
            _lend.Use = _lendUse.Value;
            _lend.Who = _lendToInput.text;
            _lendOnBtn.GetComponentInChildren<Text>(true).text = $"May lend it on: {(_lend.Delegate ? "yes" : "no")}";
            _lendReturnBtn.GetComponentInChildren<Text>(true).text = $"May bring it back after the end: {(_lend.ReturnOnly ? "yes" : "no")}";
            _lendReturnBtn.gameObject.SetActive(TacSimAssets.TakesReturnOnly(view.Data, _lend.Unit));
            _lendRows.Draw(view.Data == null ? new List<TacSimActCard>() : new List<TacSimActCard> { TacSimAssets.LendCard(view.Data, view.Frame, _lend) }, TacSimAssets.GrantsNote);
        }

        private void DrawCheck()
        {
            _checkUnit.Draw(TacSimAssets.CheckUnits(_titlesFeed.View("assets"), _hullsFeed.View("hulls"), _grantsFeed.View("unit_grants")));
            _checkAccessBtn.interactable = CheckAccessCommand().Length > 0;
        }

        /// <summary>Another character plays.</summary>
        private void ForgetAssets()
        {
            if (_assetsPanel == null) return;
            foreach (var rows in new[] { _assetRows, _lendRows, _grantRows }) rows.Forget();
            _grantLandsAt = float.MaxValue;
            _assetsMoved = false;
            _lend.Delegate = false;
            _lend.ReturnOnly = false;
            foreach (var input in new[] { _loanToInput, _loanForInput, _lendToInput }) input.text = string.Empty;
            foreach (var list in new[] { _lendUnit, _lendUse, _checkUnit, _checkUse }) list.Choose(string.Empty);
            _assetsPanel.SetActive(false);
        }
    }
}
