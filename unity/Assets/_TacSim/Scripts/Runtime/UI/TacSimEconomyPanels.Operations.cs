using System.Collections.Generic;
using TacSim.Net;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// The declared operations on the Industry tab (doc 53 unit CL.55a), from `campaign`. <see cref="TacSimOperationsDesk"/>
    /// has their words.
    /// </summary>
    public sealed partial class TacSimEconomyPanels
    {
        private readonly PortFeedPane _operationsFeed = new PortFeedPane(TacSimCampaignFeeds.Feed, "operations");
        /// <summary>For the ship that the player commands, and for the money of a bond.</summary>
        private readonly PortFeedPane _operationHullsFeed = new PortFeedPane(TacSimCampaignFeeds.FleetFeed, "hulls");
        private readonly PortFeedPane _operationMoneyFeed = new PortFeedPane(TacSimMarketBooks.Feed, "accounts");
        private readonly TacSimAskAgain _operationsAgain = new TacSimAskAgain();
        private readonly TacSimSentWords _declaring = new TacSimSentWords(TacSimOperationsDesk.DeclaredAs);
        private GameObject _operationsPanel;
        private InputField _objectiveInput;
        private InputField _termInput;
        private InputField _operationUnitInput;
        private TacSimChoiceList _operationChoice;
        private TacSimChoiceList _termChoice;
        private TacSimActRows _declareRows;
        private TacSimActRows _changeRows;
        private TacSimActRows _operationRows;
        private bool _operationsMoved;

        internal InputField ObjectiveInput => _objectiveInput;
        internal InputField TermInput => _termInput;
        internal InputField OperationUnitInput => _operationUnitInput;
        internal TacSimChoiceList OperationChoice => _operationChoice;
        internal TacSimChoiceList TermChoice => _termChoice;
        internal string OperationsShown => _operationRows.Shown;
        internal string OperationFormsShown => $"{_declareRows.Shown}\n{_changeRows.Shown}";
        internal List<Button> OperationButtons(string label) => _operationRows.Buttons(label);
        internal List<Button> DeclareButtons(string label) => _declareRows.Buttons(label);
        internal List<Button> ChangeButtons(string label) => _changeRows.Buttons(label);
        public bool IsOperationsOpen => _operationsPanel != null && _operationsPanel.activeSelf;

        private void BuildOperations()
        {
            _operationsPanel = CreatePanel(IndustryTabBody.transform, "OperationsPanel", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -500f), new Vector2(0f, -132f), new Color(0.06f, 0.12f, 0.24f, 0.96f));
            var bar = CreateRow(_operationsPanel.transform, "OperationsBarRow", -32f, -4f);
            CreateButton(bar, "Refresh", new Color(0.18f, 0.38f, 0.54f), () => _operationsFeed.Refresh());
            _objectiveInput = CreateMiniInput(bar, "What it is for", string.Empty);

            var change = CreateRow(_operationsPanel.transform, "OperationChangeRow", -66f, -36f);
            _operationChoice = NewChoiceList(change, "OperationChoices", IndustryTabBody, DrawChange);
            _termChoice = NewChoiceList(change, "TermChoices", IndustryTabBody, () =>
            {
                // The words for one term do not go to another.
                _termInput.text = string.Empty;
                DrawChange();
            });
            _termInput = CreateMiniInput(change, "What it is to be", string.Empty);
            _operationUnitInput = CreateMiniInput(change, "Unit #", string.Empty);
            _termChoice.Draw(TacSimOperationsDesk.TermChoices());

            var rows = NewDeskScroll(_operationsPanel.transform, "OperationRowsScroll", -70f);
            _declareRows = NewDeskRows(NewDeskSection(rows, "Declare", "Declared Operations"), SendDeclaration, () => _operationsFeed.View("operations"));
            _changeRows = NewDeskRows(NewDeskSection(rows, "Change", null), SendOperationAct, () => _operationsFeed.View("operations"));
            _operationRows = NewDeskRows(NewDeskSection(rows, "Operations", null), SendOperationAct, () => _operationsFeed.View("operations"));
            foreach (var each in new[] { _declareRows, _changeRows, _operationRows }) each.OnePressWaits = () => _operationsFeed.Awaits("operations");
            _objectiveInput.onValueChanged.AddListener(_ => DrawDeclaration());
            _termInput.onValueChanged.AddListener(_ => DrawChange());
            _operationUnitInput.onValueChanged.AddListener(_ => DrawChange());
            _operationsPanel.SetActive(false);
            DrawOperations();
        }

        public void SetOperationsOpen(bool open)
        {
            if (_operationsPanel == null) return;
            _operationsPanel.SetActive(open);
            UpdateIndustryVerticalLayout();
        }

        private void SendOperationAct(string command)
        {
            SendInTurn(command);
            _operationsFeed.Refresh();
        }

        private void SendDeclaration(string command)
        {
            SendOperationAct(command);
            _declaring.Send(command, _operationsFeed.View("operations"), () => _objectiveInput.text = string.Empty);
            DrawDeclaration();
        }

        /// <summary>Asks for the sections while they are on the screen. It may run in every frame.</summary>
        private void FollowOperations(PortFeedStore feeds, bool industry)
        {
            bool shown = industry && IsOperationsOpen;
            _operationsFeed.Follow(shown, feeds);
            _operationHullsFeed.Follow(shown, feeds);
            _operationMoneyFeed.Follow(shown, feeds);
            if (!shown) return;
            // No hint of `operations` says that the money for a bond has come, or that a ship has a captain again.
            bool moved = _operationHullsFeed.View("hulls").Old || _operationMoneyFeed.View("accounts").Old;
            if ((moved && !_operationsMoved) | _operationsAgain.IsDue(_operationsFeed.View("operations"))) _operationsFeed.Refresh();
            _operationsMoved = moved;
        }

        private void DrawOperations()
        {
            var view = _operationsFeed.View("operations");
            _declaring.Settle(view);
            _operationRows.Draw(TacSimOperationsDesk.Rows(view.Data, view.Frame, _operationHullsFeed.View("hulls").Data), TacSimSquadFeeds.ListLine(view, TacSimOperationsDesk.NoOperations));
            _operationChoice.Draw(TacSimOperationsDesk.Changeable(view));
            DrawDeclaration();
            DrawChange();
        }

        private void DrawDeclaration()
        {
            var view = _operationsFeed.View("operations");
            _declareRows.Draw(view.Data == null ? new List<TacSimActCard>() : new List<TacSimActCard> { TacSimOperationsDesk.DeclareCard(view.Frame, _objectiveInput.text, _declaring.IsOut(view)) }, null);
        }

        private void DrawChange()
        {
            var view = _operationsFeed.View("operations");
            _termInput.gameObject.SetActive(TacSimOperationsDesk.TakesWords(_termChoice.Value));
            _changeRows.Draw(view.Data == null
                ? new List<TacSimActCard>()
                : new List<TacSimActCard> { TacSimOperationsDesk.ChangeCard(view.Data, _operationChoice.Value, _termChoice.Value, _termInput.text, _operationUnitInput.text) }, null);
        }

        /// <summary>Another character plays. The boxes are emptied with all the others.</summary>
        private void ForgetOperations()
        {
            if (_operationsPanel == null) return;
            foreach (var rows in new[] { _declareRows, _changeRows, _operationRows }) rows.Forget();
            _declaring.Forget();
            _operationsMoved = false;
            foreach (var list in new[] { _operationChoice, _termChoice }) list.Choose(string.Empty);
            _operationsPanel.SetActive(false);
        }
    }
}
