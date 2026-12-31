using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Net;
using UnityEngine;

namespace TacSim.UI
{
    /// <summary>
    /// The desk of the Co-op in the side panel (board Coop): the terms of the charter, the name for the ship, and the button that signs. Its
    /// first press says what the second one does. What the server says against the name stands under the field, and the name stays.
    /// </summary>
    internal sealed class TacSimCoopDesk
    {
        internal const int NameMost = 32;
        private const string TermsCommand = "+coop", SignCommand = "+coop/enroll ", OnlyOne = "No other ship may have it.";
        /// <summary>The tag of a line that refuses a command.</summary>
        private const string ErrorTag = "error";
        /// <summary>How long after the question for the terms a line is taken for a part of them.</summary>
        private const float TermsSeconds = 10f;

        private readonly TacSimHudController _hud;
        private readonly TacSimSidePanel _panel;
        private readonly TacSimKitField _field;
        private readonly Func<TacSimCharterFeeds> _feeds;
        private readonly RectTransform _termsHead;
        private readonly List<string> _terms = new List<string>();
        private float _termsUntil = float.MinValue, _bringsUntil, _fieldHeight;
        private string _termsTopic, _refused;
        private bool _isCorrected, _hadKeys;
        private TacSimCoopCard _card = new TacSimCoopCard();

        internal TacSimCoopDesk(TacSimHudController hud, TacSimSidePanel panel, Font font, Func<TacSimCharterFeeds> feeds)
        {
            _hud = hud;
            _panel = panel;
            _feeds = feeds;
            // The panel says over the button why nothing can be sent.
            _field = new TacSimKitField(panel.Root, "CoopName", font, () => hud.WhyNothingGoes, panel.Desk) { SaysWhy = false };
            _field.Root.gameObject.SetActive(false);
            _termsHead = TacSimBarParts.Box(panel.Root, "TermsHead");
            var words = new TacSimPanelText(_termsHead, font, 11, 15f, TacSimFace.Label, TacSimPalette.TextOff);
            words.Say("THE FULL TERMS", TacSimPalette.TextOff);
            words.LayOutLine(0f, 0f);
            _termsHead.gameObject.SetActive(false);
            panel.OnClosed = () =>
            {
                _refused = null;
                _terms.Clear();
                _termsUntil = float.MinValue;
                _hadKeys = false;
            };
        }

        /// <summary>Where the desk, its person and the ship are. The game sets it.</summary>
        internal Func<TacSimCoopPlace> Place = () => default;

        internal bool IsOpen => _panel.IsOpen;
        internal TacSimCoopCard Card => _card;
        internal TacSimKitField Field => _field;
        /// <summary>The name for the ship. It stays when the panel closes.</summary>
        internal string Name { get; private set; } = string.Empty;
        /// <summary>What the server said against the name, while it stands there as that.</summary>
        internal string Refused => _isCorrected ? null : _refused;

        internal void Open()
        {
            if (Name.Length == 0) Name = TacSimCoopTerms.RollName();
            // No hint tells that another player took a ship.
            if (!IsOpen) _feeds()?.AskOffer();
            _panel.Show(Page);
        }

        /// <summary>Another character plays.</summary>
        internal void Forget()
        {
            Name = string.Empty;
            _card = new TacSimCoopCard();
        }

        /// <summary>In each frame: the field that the player writes in stands in sight.</summary>
        internal void Follow()
        {
            bool has = IsOpen && _field.Input.isFocused;
            if (has && !_hadKeys) _panel.Body.BringUp(_field.Root, _fieldHeight);
            _hadKeys = has;
        }

        /// <summary>The way out for the acts of the panel.</summary>
        internal void Send(string command)
        {
            bool signs = command.StartsWith(SignCommand, StringComparison.Ordinal);
            if (signs) (_refused, _isCorrected) = (null, false);
            _hud.SendCommand(command);
            // Before the desk looks whether they were read again, or the button would come back at once.
            if (signs) AskAgain();
        }

        private void AskAgain()
        {
            _feeds()?.AskCharter();
            _feeds()?.AskOffer();
        }

        // ---- What the server says -----------------------------------------------------------------------------

        private bool Signs => _panel.Desk.IsOut(new TacSimAct { Id = TacSimCoopTerms.SignId });

        private void Hear(TacSimLogLine line)
        {
            if (line.Topic == ErrorTag && Signs)
            {
                (_refused, _isCorrected) = (line.Plain, false);
                _panel.Desk.WasRead(TacSimCoopTerms.SignId);
                _panel.Redraw();
                _panel.Body.BringUp(_field.Root, _fieldHeight);
                return;
            }
            if (Time.unscaledTime > _termsUntil || line.Plain.Length == 0) return;
            bool first = _terms.Count == 0;
            if (first) _termsTopic = line.Topic;
            else if (_termsTopic != line.Topic) return;
            _terms.Add(line.Plain);
            _panel.Redraw();
            // They come under what the player reads, so their beginning is brought up. A line that comes late moves nothing any more.
            if (first) _bringsUntil = Time.unscaledTime + 1f;
            if (Time.unscaledTime <= _bringsUntil) _panel.Body.BeginAt(_termsHead);
        }

        private void Heard(string command)
        {
            if (command == TermsCommand)
            {
                _terms.Clear();
                _termsUntil = Time.unscaledTime + TermsSeconds;
                return;
            }
            // What comes now answers something else.
            _termsUntil = float.MinValue;
            // The player can sign in the log as well.
            if (command.StartsWith(SignCommand, StringComparison.Ordinal) && !Signs) AskAgain();
        }

        // ---- The page -----------------------------------------------------------------------------------------

        private TacSimPanelPage Page()
        {
            string title = null, does = string.Empty;
            bool hasStep = _hud.QuestJournal != null && _hud.QuestJournal.TryGetActiveCoopAction(out title, out _, out does);
            bool isStep = hasStep && does.StartsWith(SignCommand.TrimEnd(), StringComparison.Ordinal);
            bool wantsYard = hasStep && does.StartsWith("+coop/refit", StringComparison.Ordinal);
            var place = Place();
            PortSectionView coop = _feeds()?.Coop ?? PortSectionView.Loading, offer = _feeds()?.Offer ?? PortSectionView.Loading;
            _card = TacSimCoopTerms.Card(coop, offer, Name, isStep, place);
            var card = _card;
            // The ship has her name now, and another one would need another.
            if (card.Stand == TacSimCoopStand.InForce) Name = string.Empty;
            bool isQuest = isStep && (card.SignOn != null || card.Stand == TacSimCoopStand.NotRead);
            var quest = isQuest ? null : QuestHere(place);
            return new TacSimPanelPage
            {
                Key = "coop", PersonId = place.PersonId, EndsWithRoom = true, Feeds = TacSimPanelFeeds.Charter,
                Head = new TacSimPanelHead
                {
                    Accent = isQuest ? TacSimPanelAccent.Amber : TacSimPanelAccent.Cyan, Kicker = isQuest ? title : "Co-op desk", Title = "First Captain charter", Line = card.Line,
                },
                Body = column => Body(column, card, coop, offer, quest),
                Foot = column => Foot(column, card, wantsYard),
                Hear = Hear, Sent = Heard,
            };
        }

        /// <summary>The quest that the person at this desk takes in, or null.</summary>
        private TacSimPanelQuest QuestHere(TacSimCoopPlace place)
        {
            if (string.IsNullOrEmpty(place.PersonName) || _hud.QuestJournal == null) return null;
            var row = _hud.QuestJournal.RowOf(place.PersonId, place.PersonName);
            var quest = row == null ? null : _hud.QuestJournal.LatestPanel.Active.Find(one => one.Key == row.Id);
            return quest != null && (quest.TurnInId == place.PersonId || TacSimHudController.NpcNamesMatch(quest.TurnInName, place.PersonName)) ? row : null;
        }

        private void Body(TacSimPanelColumn column, TacSimCoopCard card, PortSectionView coop, PortSectionView offer, TacSimPanelQuest quest)
        {
            if (card.Status != null) column.Band(card.Tone, card.Status);
            if (card.Stand == TacSimCoopStand.NoProgram) column.Words(TacSimTreasury.NoOffer, TacSimPanelInk.Plain);
            // One line for both: they come from one feed and fail together.
            var troubled = new[] { offer, coop }.FirstOrDefault(view => view.Trouble != null);
            if (troubled != null)
            {
                column.Line(troubled.Notice, TacSimKitLine.Tone.Reason);
                column.Acts(TacSimActRow.Even, TacSimKitButton.Wide, new TacSimAct { Id = "coop:again", Label = "Try again", Local = AskAgain });
            }
            else if (card.Stand == TacSimCoopStand.NotRead) column.Words("Loading...", TacSimPanelInk.Muted);
            column.Amounts(card.Rows);
            column.Quest(quest);
            if (card.SignOn != null)
            {
                _fieldHeight = _field.LayOut(Look(), column.Width);
                column.Put(_field.Root, _fieldHeight);
            }
            if (_terms.Count == 0) return;
            column.Put(_termsHead, 15f);
            foreach (string line in _terms) column.Words(line, TacSimPanelInk.Plain);
        }

        private TacSimKitFieldLook Look() => new TacSimKitFieldLook
        {
            Caption = "Ship name", Hint = "a name for the ship", IsName = true, Most = NameMost, Words = Name, KeepsKeys = true,
            Under = _isCorrected && _refused != null ? _refused : OnlyOne, Refused = Refused,
            OnEdit = words =>
            {
                Name = words;
                // The sentence stays while the player corrects the name, but it is not about this name any more.
                _isCorrected = true;
                _panel.Redraw();
            },
            OnEnter = _ => _panel.Desk.Press(_card.SignOn),
            Beside = new TacSimAct
            {
                Id = "coop:roll", Label = "Roll a name", Local = () =>
                {
                    Name = TacSimCoopTerms.RollName();
                    _refused = null;
                    _panel.Redraw();
                },
            },
        };

        private void Foot(TacSimPanelColumn column, TacSimCoopCard card, bool wantsYard)
        {
            if (card.SignOn != null) column.Acts(TacSimActRow.Even, TacSimKitButton.Primary, card.SignOn);
            bool hasShip = card.Stand is TacSimCoopStand.InForce or TacSimCoopStand.BuyoutPending or TacSimCoopStand.BoughtOut;
            if (hasShip) column.Acts(TacSimActRow.Even, TacSimKitButton.Normal, card.Ship.Append(Leads("coop:exchange", "Fuel and cargo at the Exchange", "ui:open_exchange")).ToArray());
            var yard = card.HasYard ? Leads("coop:yard", "Show the Co-op yard", "ui:open_yard") : null;
            if (yard != null && wantsYard) yard.Kind = TacSimKitKind.Way;
            column.Acts(TacSimActRow.Even, TacSimKitButton.Normal, card.HasTerms ? new TacSimAct { Id = "coop:terms", Label = "Read the full terms", Command = TermsCommand } : null, yard);
        }

        /// <summary>Opens another desk in place of this one, and sends nothing.</summary>
        private TacSimAct Leads(string id, string label, string to) => new TacSimAct
        {
            Id = id, Label = label, Local = () =>
            {
                _panel.Close();
                _hud.SendCommand(to);
            },
        };
    }
}
