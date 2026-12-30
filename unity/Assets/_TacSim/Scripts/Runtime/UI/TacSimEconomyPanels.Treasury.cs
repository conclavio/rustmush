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
    /// The treasury and the lots of the History tab (doc 53 unit CL.39), from `port.finance`. <see cref="TacSimTreasury"/> has
    /// their words.
    /// </summary>
    public sealed partial class TacSimEconomyPanels
    {
        private readonly PortFeedPane _treasuryFeed = new PortFeedPane(TacSimMarketBooks.Feed, TacSimTreasury.Lists);
        private readonly PortFeedPane _lotsFeed = new PortFeedPane(TacSimMarketBooks.Feed, "lots");
        private readonly Dictionary<string, TacSimActRows> _treasuryRows = new Dictionary<string, TacSimActRows>(StringComparer.Ordinal);
        private readonly Dictionary<string, TacSimAskAgain> _treasuryAgain = TacSimTreasury.Lists.ToDictionary(list => list, _ => new TacSimAskAgain());
        private TacSimActRows _composerRows;
        private TacSimActRows _lotRows;
        private InputField _lotPartInput;

        internal JsonNode TreasuryAccounts => _treasuryFeed.View("accounts").Data;
        internal string TreasuryShown => string.Join("\n", _treasuryRows.Values.Prepend(_composerRows).Select(rows => rows.Shown));
        internal string LotsShown => _lotRows.Shown;
        internal IEnumerable<Button> TreasuryButtons(string label) => _treasuryRows.Values.Prepend(_composerRows).SelectMany(rows => rows.Buttons(label));
        internal List<Button> LotButtons(string label) => _lotRows.Buttons(label);

        private void BuildLotsAndTreasury()
        {
            _lotPartInput = CreateMiniInput(_lotInspectorPanel.transform.Find("LotInspectorBarRow"), "Split Off", string.Empty);
            _lotPartInput.onValueChanged.AddListener(_ => DrawLots());
            _lotRows = NewDeskRows(NewDeskScroll(_lotInspectorPanel.transform, "LotRowsScroll", -34f), SendLotAct, () => _lotsFeed.View("lots"));
            // A part is split off once for each press, and not again before the list says what is left.
            _lotRows.OnePressWaits = () => _lotsFeed.Awaits("lots");

            var rows = NewDeskScroll(_treasuryDeskPanel.transform, "TreasuryRowsScroll", -36f);
            _composerRows = NewDeskRows(NewDeskSection(rows, "TreasuryPay", null), SendTreasuryAct, () => _treasuryFeed.View("accounts"));
            foreach (string list in TacSimTreasury.Lists)
                _treasuryRows[list] = NewDeskRows(NewDeskSection(rows, $"Treasury_{list}", TacSimTreasury.WordsOf(list).Title), SendTreasuryAct, () => _treasuryFeed.View(list));
            foreach (var input in new[] { _treasuryFromInput, _treasuryToInput, _treasuryAmountInput, _treasuryAssetOrForInput, _treasuryReasonInput })
                input.onValueChanged.AddListener(_ => DrawComposer());
            DrawTreasury();
            DrawLots();
        }

        /// <summary>A list that scrolls, from <paramref name="top"/> to the bottom of its panel.</summary>
        private RectTransform NewDeskScroll(Transform panel, string name, float top)
        {
            BuildCardSection(panel, name, top - 10f, top, out var content);
            var scroll = content.parent.GetComponent<RectTransform>();
            SetRect(scroll, Vector2.zero, Vector2.one, new Vector2(0f, 4f), new Vector2(0f, top));
            scroll.gameObject.SetActive(true);
            return content.GetComponent<RectTransform>();
        }

        private RectTransform NewDeskSection(RectTransform content, string name, string title)
        {
            var section = new GameObject(name, typeof(RectTransform));
            section.transform.SetParent(content, false);
            var column = section.AddComponent<VerticalLayoutGroup>();
            column.spacing = 4f;
            column.childControlWidth = true;
            column.childControlHeight = false;
            column.childForceExpandWidth = true;
            column.childForceExpandHeight = false;
            if (title != null)
            {
                var head = CreateText(section.transform, title.ToUpperInvariant(), 11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.76f, 0.94f, 1f));
                head.rectTransform.sizeDelta = new Vector2(0f, 18f);
            }
            return section.GetComponent<RectTransform>();
        }

        private TacSimActRows NewDeskRows(RectTransform rows, Action<string> send, Func<PortSectionView> view)
        {
            var layout = rows.GetComponent<VerticalLayoutGroup>();
            layout.childControlHeight = false;
            var line = CreateText(rows, string.Empty, 11, FontStyle.Italic, TextAnchor.UpperLeft, new Color(0.75f, 0.86f, 0.94f));
            line.rectTransform.sizeDelta = new Vector2(0f, 30f);
            return new TacSimActRows(rows, line, 110,
                at => CreatePanel(at, "ActRow", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, new Color(0.07f, 0.14f, 0.22f, 0.94f)),
                at => CreateText(at, string.Empty, 11, FontStyle.Normal, TextAnchor.UpperLeft, Color.white),
                (at, press) => CreateButton(at, string.Empty, new Color(0.14f, 0.38f, 0.48f), press),
                _twice, send, view);
        }

        /// <summary>An act changes more than its own list: a hold that is released is money on an account.</summary>
        private void SendTreasuryAct(string command)
        {
            SendInTurn(command);
            // The record of an account is only read, and changes nothing.
            if (!command.StartsWith("@econ/history", StringComparison.Ordinal)) _treasuryFeed.Refresh();
        }

        private void SendLotAct(string command)
        {
            SendInTurn(command);
            _lotsFeed.Refresh();
        }

        /// <summary>Asks for the treasury and the lots while they are on the screen. It may run in every frame.</summary>
        private void FollowTreasury(PortFeedStore feeds, bool history, bool advisor)
        {
            _treasuryFeed.Follow((history && IsTreasuryDeskOpen) || advisor, feeds);
            if (!_treasuryFeed.IsShown) return;
            bool due = false;
            foreach (string list in TacSimTreasury.Lists) due |= _treasuryAgain[list].IsDue(_treasuryFeed.View(list));
            if (due) _treasuryFeed.Refresh();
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

        private void DrawLots()
        {
            var view = _lotsFeed.View("lots");
            int? part = int.TryParse(_lotPartInput.text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int typed) ? typed : (int?)null;
            _lotRows.Draw(TacSimTreasury.LotCards(view.Data, LotActs, _ => part), TacSimSquadFeeds.ListLine(view, TacSimTreasury.NoLots));
        }

        private IEnumerable<TacSimAct> LotActs(JsonNode row)
        {
            string lot = row.Str("lot", string.Empty);
            yield return new TacSimAct
            {
                Label = "POST ASK",
                Local = () =>
                {
                    SetPersonalPostOpen(true);
                    _postTarget.Choose(lot);
                }
            };
            yield return TacSimAct.Free("LINEAGE", TacSimEconomyParsers.FormatInvLotInspectCommand(lot));
        }

        /// <summary>What the advisor takes from the treasury and from the charter, to know when it draws again.</summary>
        private string TreasuryDigest()
        {
            if (!_treasuryFeed.IsShown) return null;
            var charter = _resolveTradeState?.Invoke()?.Charter;
            return string.Join("\n", TacSimTreasury.Lists.Select(list => _treasuryFeed.View(list).Data?.ToJson())) +
                   charter?.Coop.Data?.ToJson() + charter?.License.Data?.ToJson() + _advised.IsOut(_treasuryFeed.View("accounts"));
        }

        private readonly TacSimSentWords _advised = new TacSimSentWords((_, _) => new List<string>());

        /// <summary>An act that an advisor names. It is that of its own desk, with the same second press.</summary>
        private Button CreateAdvisedButton(Transform card, TacSimAct act)
        {
            var view = _treasuryFeed.View("accounts");
            bool isOut = _advised.IsOut(view);
            Text label = null;
            Button btn = null;
            void Show(bool armed)
            {
                // The cards can be drawn anew without this act while it waits.
                if (label != null) label.text = armed ? $"CONFIRM {act.Label}" : act.Label;
                TacSimKitLook.Dress(btn, armed, false, () => _twice.TimeLeft);
            }
            btn = CreateButton(card, isOut ? "SENT" : act.Label, new Color(0.50f, 0.18f, 0.20f), () =>
            {
                if (!btn.interactable) return;
                if (!_twice.Press(act.Command, act.Names, Show))
                {
                    NotifyIndustryConfirm($"Press again to send: {act.Names} {act.Command}");
                    return;
                }
                SendTreasuryAct(act.Command);
                _resolveTradeState?.Invoke()?.Charter.AskCharter();
                _advised.Send(act.Command, _treasuryFeed.View("accounts"), () => { });
                btn.interactable = false;
                label.text = "SENT";
                TacSimKitLook.Dress(btn, false, true, null);
            });
            label = btn.GetComponentInChildren<Text>();
            btn.interactable = !isOut;
            if (!isOut) _twice.Redrawn(act.Command, act.Names, Show);
            else TacSimKitLook.Dress(btn, false, true, null);
            return btn;
        }

        /// <summary>Another character plays.</summary>
        private void ForgetTreasury()
        {
            foreach (var rows in _treasuryRows.Values) rows.Forget();
            _composerRows?.Forget();
            _lotRows?.Forget();
            _advised.Forget();
            if (_lotPartInput != null) _lotPartInput.text = string.Empty;
        }
    }
}
