using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Core;
using TacSim.Net;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// The vaults and the cargo of a lost ship on the History tab, and the lists to choose a vault or a lot from (doc 53 unit
    /// CL.54a), from `port.finance`. <see cref="TacSimVaults"/> has their words.
    /// </summary>
    public sealed partial class TacSimEconomyPanels
    {
        private readonly PortFeedPane _vaultsFeed = new PortFeedPane(TacSimMarketBooks.Feed, "vaults");
        private readonly PortFeedPane _titlesFeed = new PortFeedPane(TacSimMarketBooks.Feed, "assets");
        private GameObject _vaultsPanel;
        private TacSimActRows _vaultRows;
        private TacSimActRows _lostCargoRows;
        private TacSimChoiceList _depositInto;
        private TacSimChoiceList _postTarget;
        private string _roomId;

        internal TacSimChoiceList DepositInto => _depositInto;
        internal TacSimChoiceList PostTarget => _postTarget;
        internal string VaultsShown => _vaultRows.Shown;
        internal string LostCargoShown => _lostCargoRows.Shown;
        internal List<Button> VaultButtons(string label) => _vaultRows.Buttons(label);
        internal List<Button> LostCargoButtons(string label) => _lostCargoRows.Buttons(label);
        public bool IsVaultsOpen => _vaultsPanel != null && _vaultsPanel.activeSelf;

        private void BuildVaults()
        {
            _vaultsPanel = CreatePanel(HistoryTabBody.transform, "VaultsPanel", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -462f), new Vector2(0f, -162f), new Color(0.04f, 0.12f, 0.18f, 0.96f));
            var bar = CreateRow(_vaultsPanel.transform, "VaultsBarRow", -32f, -4f);
            CreateButton(bar, "Refresh", new Color(0.18f, 0.38f, 0.54f), RefreshVaults);
            var rows = NewDeskScroll(_vaultsPanel.transform, "VaultRowsScroll", -36f);
            _vaultRows = NewDeskRows(NewDeskSection(rows, "Vaults", "Vaults"), SendVaultAct, () => _vaultsFeed.View("vaults"));
            _lostCargoRows = NewDeskRows(NewDeskSection(rows, "LostCargo", "Cargo of a Lost Ship"), SendVaultAct, () => _lotsFeed.View("lots"));
            _vaultsPanel.SetActive(false);
            DrawVaults();
        }

        public void SetVaultsOpen(bool open)
        {
            if (_vaultsPanel == null) return;
            _vaultsPanel.SetActive(open);
            UpdateHistoryVerticalLayout();
        }

        /// <summary>A button in this row that opens a list over the tab.</summary>
        private TacSimChoiceList NewChoiceList(Transform row, string name, Action chosen)
        {
            TacSimChoiceList list = null;
            var button = CreateButton(row, string.Empty, new Color(0.10f, 0.22f, 0.32f), () => list.Toggle());
            var panel = CreatePanel(HistoryTabBody.transform, name, Vector2.zero, Vector2.one, new Vector2(0f, 4f), new Vector2(0f, -162f), new Color(0.03f, 0.08f, 0.14f, 1f));
            list = new TacSimChoiceList(button, panel, NewDeskRows(NewDeskScroll(panel.transform, "Choices", 0f), _ => { }, () => PortSectionView.Loading), chosen);
            return list;
        }

        /// <summary>Where cargo can be brought to goes by where the player stands, and no hint says that they came to another room.</summary>
        public void ApplyRoom(string roomId)
        {
            if (roomId == _roomId) return;
            _roomId = roomId;
            RefreshVaults();
        }

        private void RefreshVaults()
        {
            _vaultsFeed.Refresh();
            _lotsFeed.Refresh();
        }

        private void SendVaultAct(string command)
        {
            // The pool ledger and the reservations are only read, and their answer shows in the log.
            bool reads = command.StartsWith("@inv/", StringComparison.Ordinal);
            var view = _vaultsFeed.View("vaults");
            // A thing is taken out on one press, and not again before the list says what is left.
            if (command.StartsWith("@vault/withdraw", StringComparison.Ordinal) && view.Old && view.Trouble == null) return;
            SendInTurn(command);
            if (!reads) RefreshVaults();
        }

        /// <summary>Asks for the sections while something on the screen needs them. It may run in every frame.</summary>
        private void FollowVaults(PortFeedStore feeds, bool history)
        {
            _vaultsFeed.Follow(history && (IsVaultsOpen || IsFleetCustodyOpen), feeds);
            _lotsFeed.Follow(history && (IsLotInspectorOpen || IsVaultsOpen || IsPersonalPostOpen), feeds);
            _titlesFeed.Follow(history && IsPersonalPostOpen, feeds);
        }

        private void DrawVaults()
        {
            var vaults = _vaultsFeed.View("vaults");
            var lots = _lotsFeed.View("lots");
            _vaultRows.Draw(TacSimVaults.VaultCards(vaults.Data), TacSimSquadFeeds.ListLine(vaults, TacSimVaults.NoVaults));
            var cargo = TacSimVaults.LostCargoCards(lots.Data, vaults.Data);
            string line = TacSimSquadFeeds.ListLine(lots, TacSimVaults.NoLostCargo);
            // The list has all the lots, and none of them may be aboard.
            if (cargo.Count == 0 && lots.Notice == null && !lots.Data.Bool("record_unreadable") && TacSimFeedWords.Rows(lots.Data).Count > 0)
                line = line == null ? TacSimVaults.NoLostCargo : $"{TacSimVaults.NoLostCargo} {line}";
            _lostCargoRows.Draw(cargo, line);
            _depositInto.Draw(TacSimVaults.VaultChoices(vaults));
            _postTarget.Draw(TacSimVaults.SaleChoices(lots, _titlesFeed.View("assets")));
        }

        /// <summary>The price of a lot is compared with that of its good.</summary>
        private void PostTargetChosen()
        {
            string lot = _postTarget.Value;
            var row = TacSimFeedWords.Rows(_lotsFeed.View("lots").Data).Find(one => one.Str("lot") == lot);
            _postPricingGoodRef = row != null ? row.Str("good", string.Empty) : string.Empty;
            RefreshPersonalPostPricingAssistant();
        }

        /// <summary>Another character plays.</summary>
        private void ForgetVaults()
        {
            _vaultRows?.Forget();
            _lostCargoRows?.Forget();
            _depositInto?.Choose(string.Empty);
            _postTarget?.Choose(string.Empty);
            if (_vaultsPanel != null) _vaultsPanel.SetActive(false);
        }
    }
}
