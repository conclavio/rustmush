using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TacSim.Net;
using UnityEngine;

namespace TacSim.UI
{
    /// <summary>A thing to look at, or a small desk: words that somebody else wrote, and maybe acts. Its functions are asked at each draw.</summary>
    internal sealed class TacSimThing
    {
        /// <summary>What the player has used, so that the same key does not open it again. Null when there is no such thing.</summary>
        public string Id;
        public string Title, Line;
        /// <summary>A desk serves the player, and a thing is only looked at.</summary>
        public bool IsDesk;
        /// <summary>Rich text.</summary>
        public Func<string> Words = () => string.Empty;
        public Func<TacSimTalkGroups> Acts;
        /// <summary>The look at it that has just been sent. Its answer belongs under the words.</summary>
        public string Looked;
    }

    /// <summary>
    /// What stands in the panel of a talk, a thing or a small desk (boards Detail-shopkeeper and Detail-states). A talk keeps what was said,
    /// and all acts are made anew at each draw. The topics and the field stand at the foot, and the other acts scroll over them, so that
    /// nothing folds when a talk runs.
    /// </summary>
    internal sealed class TacSimTalkView
    {
        internal const string MindName = "MindLaunchMind", MindOrganizationName = "MindLaunchOrganization";
        private const float LookAgainSeconds = 1f, MindGap = 8f;

        private readonly TacSimHudController _hud;
        private readonly TacSimSidePanel _panel;
        private readonly TacSimKitDesk _offerDesk;
        private readonly RectTransform _offerBox;
        private readonly TacSimKitRows _offerRows;
        private readonly RectTransform _mindBox;
        private readonly TacSimKitField _mind, _mindOrganization;
        private readonly TacSimKitSegments _mindRig;
        private string _mindWords = string.Empty, _mindOrganizationWords = string.Empty;
        private int _mindSlot = 1;
        private readonly Dictionary<string, float> _offersStood = new Dictionary<string, float>();

        private TacSimTalk _talk = new TacSimTalk();
        private TacSimThing _thing;
        private string _name, _role, _intro;
        private Func<TacSimTalkGroups> _groups;
        private bool _isTalk;
        private int _opened;
        private string _draft = string.Empty, _draftFor;
        private float _lookAgainAt;

        internal TacSimTalkView(TacSimHudController hud, TacSimSidePanel panel, TacSimKitDesk offerDesk, Font font)
        {
            _hud = hud;
            _panel = panel;
            _offerDesk = offerDesk;
            _offerBox = TacSimBarParts.Box(panel.Root, "TalkOffers");
            _offerBox.gameObject.SetActive(false);
            _offerBox.anchorMin = _offerBox.anchorMax = _offerBox.pivot = Vector2.up;
            _offerRows = new TacSimKitRows(_offerBox, font, offerDesk, TacSimKitRowForm.Card, deedOver: true);
            _mindBox = TacSimKitChoices.Root(panel.Root, "MindLaunch");
            _mindBox.gameObject.SetActive(false);
            TacSimKitField Field(string name) => new TacSimKitField(_mindBox, name, font, () => null, panel.Desk) { SaysWhy = false };
            (_mind, _mindOrganization) = (Field(MindName), Field(MindOrganizationName));
            _mindRig = new TacSimKitSegments(_mindBox, "MindLaunchRig", font, id =>
            {
                _mindSlot = int.Parse(id, CultureInfo.InvariantCulture);
                _panel.Redraw();
            }, shares: true);
        }

        internal TacSimSidePanel Panel => _panel;
        /// <summary>What was said, or null while no talk stands there.</summary>
        internal TacSimTalk Talk => _panel.IsOpen && _isTalk ? _talk : null;
        internal bool Shows(string thing) => _panel.IsOpen && !_isTalk && !string.IsNullOrEmpty(thing) && _thing?.Id == thing;
        internal IReadOnlyList<string> OfferTexts => Offers.Count > 0 ? _offerRows.Shown : Array.Empty<string>();
        internal TacSimKitButton ButtonOfOffer(string id) => _offerRows.ButtonOf(id);
        /// <summary>The offers of this person that stand in the talk.</summary>
        internal IReadOnlyList<TacSimOfferButton> Offers { get; private set; } = Array.Empty<TacSimOfferButton>();

        /// <summary>What the player has written and not sent.</summary>
        internal string Draft
        {
            get => _draft;
            set
            {
                _draft = value ?? string.Empty;
                _panel.Redraw();
            }
        }

        // ---- What opens it ------------------------------------------------------------------------------------

        /// <param name="id">Null when only the name is known.</param>
        /// <param name="role">What they are, whole, or null.</param>
        /// <param name="intro">Rich text. Null for the words of every talk.</param>
        /// <param name="groups">What the game knows of this person.</param>
        internal void OpenTalk(string id, string name, string role = null, string intro = null, Func<TacSimTalkGroups> groups = null)
        {
            Begin(isTalk: true, id ?? name);
            _name = name ?? string.Empty;
            _talk = new TacSimTalk(id, _name);
            _role = role;
            _intro = intro ?? $"Speak directly with <b>{MushProtocol.EscapeUnityRichText(_name)}</b>. Type a question below or choose a topic.";
            _groups = groups;
            _panel.Show(TalkPage);
        }

        internal void OpenThing(TacSimThing thing)
        {
            Begin(isTalk: false, null);
            _thing = thing;
            _talk = new TacSimTalk();
            if (thing.Looked != null) _talk.Awaits(thing.Looked);
            _panel.Show(ThingPage);
        }

        private void Begin(bool isTalk, string draftFor)
        {
            _isTalk = isTalk;
            _opened++;
            _lookAgainAt = Time.unscaledTime + LookAgainSeconds;
            // Whoever closed the talk by accident finds their words again, but not in a talk with somebody else.
            if (!isTalk || _draftFor != draftFor) _draft = string.Empty;
            _draftFor = draftFor;
            Offers = Array.Empty<TacSimOfferButton>();
            _offersStood.Clear();
        }

        /// <summary>Another character plays.</summary>
        internal void Forget()
        {
            _talk = new TacSimTalk();
            _thing = null;
            _groups = null;
            _name = _role = _intro = null;
            _mindWords = _mindOrganizationWords = string.Empty;
            _mindSlot = 1;
            _draft = string.Empty;
            _draftFor = null;
            Offers = Array.Empty<TacSimOfferButton>();
        }

        // ---- What it hears ------------------------------------------------------------------------------------

        internal void Said(string id, string name, string markup)
        {
            if (Talk?.Said(id, name, markup) == true) _panel.Redraw();
        }

        internal void Thinking(string id, string name, bool active)
        {
            if (Talk?.Thinking(id, name, active) == true) _panel.Redraw();
        }

        private void Hear(TacSimLogLine line)
        {
            if (!_talk.Hear(line, _isTalk ? null : TacSimButtonWords.Plain(_thing.Words()))) return;
            _panel.Redraw();
            // The text of a thing stays where it is, but what the player asked a desk for is what they look for.
            if (_talk.Entries[_talk.Entries.Count - 1].Kind == TacSimTalkKind.Refused || _talk.Entries.Any(entry => entry.Kind == TacSimTalkKind.Asked)) _panel.ToEnd();
        }

        /// <summary>An act of the panel sends a line.</summary>
        internal void Send(string command)
        {
            _talk.Pressed(command);
            _hud.SendCommand(command);
        }

        /// <summary>The player asks: their words stand there at once, at the end.</summary>
        internal void Asked(string words, string answeredBy = null)
        {
            _talk.Asked(words, answeredBy);
            _panel.Redraw();
            _panel.ToEnd();
        }

        /// <summary>In each frame.</summary>
        internal void Follow()
        {
            if (!_panel.IsOpen) return;
            // A term, a rig at work and the end of an offer run on, and no news tells of them.
            if (_talk.Tick() || Time.unscaledTime >= _lookAgainAt)
            {
                _lookAgainAt = Time.unscaledTime + LookAgainSeconds;
                _panel.Redraw();
            }
            HoldMovedOffers();
        }

        /// <summary>
        /// The offers have a desk of their own, which the log uses too. When one of them lies where it did not, that desk takes no press for
        /// a moment, as the panel does for its own acts.
        /// </summary>
        internal void HoldMovedOffers()
        {
            bool moved = false;
            var now = new Dictionary<string, float>();
            foreach (var offer in Offers)
            {
                float y = now[offer.Id] = TopOfOffer(offer.Id);
                moved |= !_offersStood.TryGetValue(offer.Id, out float before) || Mathf.Abs(before - y) > 0.5f;
            }
            _offersStood.Clear();
            foreach (var one in now) _offersStood.Add(one.Key, one.Value);
            if (moved) _offerDesk.RowsMoved();
        }

        /// <summary>How far down in the panel the button of this offer is.</summary>
        internal float TopOfOffer(string id)
        {
            var button = _offerRows.ButtonOf(id)?.Root;
            if (button == null) return 0f;
            var pane = _panel.ActsPane;
            return pane.Top - pane.Down - _offerBox.offsetMax.y - ((RectTransform)button.parent).offsetMax.y - button.anchoredPosition.y;
        }

        // ---- A talk -------------------------------------------------------------------------------------------

        private TacSimPanelPage TalkPage()
        {
            var groups = _groups?.Invoke() ?? new TacSimTalkGroups();
            var mark = _hud.QuestJournal != null ? _hud.QuestJournal.RoomMarkers.FirstOrDefault(one => one != null && !one.IsQuestMarker && !string.IsNullOrEmpty(one.Command) && _talk.IsWith(one.NpcId, one.NpcName)) : null;
            var quest = _hud.QuestJournal?.RowOf(_talk.PersonId, _name);
            var invite = _hud.BookedPassenger.InviteOf(_talk.PersonId, _name);
            Offers = _hud.OffersOf(_name);
            return new TacSimPanelPage
            {
                Key = $"talk:{_opened}", PersonId = _talk.PersonId, EndsWithRoom = true, HangsFromFoot = true, Feeds = TacSimPanelFeeds.Board | groups.Feeds,
                Head = new TacSimPanelHead { Accent = TacSimPanelAccent.Cyan, Kicker = "Talk", Title = _name, Line = string.IsNullOrWhiteSpace(_role) ? mark?.QuestTitle : _role },
                Body = column =>
                {
                    column.Words(_intro, isMarkup: true);
                    WriteEntries(column);
                    if (_talk.Thinks) column.Words($"{_name} is thinking...", TacSimPanelInk.Waiting);
                },
                Acts = column =>
                {
                    WriteQuest(column, quest, groups);
                    if (Offers.Count > 0 || invite != null) column.Label("Offer");
                    WriteOffers(column);
                    column.Acts(TacSimActRow.Even, TacSimKitButton.Wide, invite);
                    if (groups.Counter.Count > 0) column.Label("At this counter");
                    column.Line(groups.Counter.Count > 0 ? groups.CounterNote : null, TacSimKitLine.Tone.Quiet);
                    foreach (var act in groups.Counter) column.Acts(TacSimActRow.Even, TacSimKitButton.Wide, act);
                    if (groups.Desk.Count + groups.Pairs.Count > 0) column.Label("Desk");
                    WriteDesk(column, groups);
                },
                Foot = column =>
                {
                    var asks = AsksOf(mark);
                    if (asks.Count == 0) return;
                    column.Label(mark != null ? "Ask" : "Topics");
                    WritePairs(column, asks);
                },
                Field = new TacSimKitFieldLook
                {
                    Hint = TacSimTalkTopics.Hint(_name), Words = _draft, KeepsKeys = true, OnEdit = Edited, OnEnter = words => _hud.SayInTalk(words),
                },
                Hear = Hear, Sent = command => _talk.Sent(command),
            };
        }

        private void Edited(string words)
        {
            _draft = words;
            _hud.EditedInTalk(words);
        }

        /// <summary>What can be asked at the press of a button: first the terms that the mark over the person is for.</summary>
        private List<TacSimAct> AsksOf(MushNpcQuestMarker mark)
        {
            var asks = new List<TacSimAct>();
            if (mark != null)
            {
                string label = mark.IsPassenger ? "Ask for a fare" : "Crew terms";
                asks.Add(new TacSimAct
                {
                    Id = $"mark:{mark.Command}", Label = label, OutWords = label, Command = mark.Command, GoesOnce = true, After = () => Asked(label, mark.Command),
                });
            }
            if (!MushProtocol.TryValidateSafeKeywordOrName(_name, out string name)) return asks;
            foreach (var (label, words) in TacSimTalkTopics.Of(name))
                // It keeps its words while it is out, since the talk says already that it was asked.
                asks.Add(new TacSimAct { Id = $"topic:{label}", Label = label, OutWords = label, Command = $"say {name}, {words}", GoesOnce = true, After = () => Asked(label) });
            return asks;
        }

        private void WriteQuest(TacSimPanelColumn column, TacSimPanelQuest quest, TacSimTalkGroups groups)
        {
            // One act is the next one. When it can be done at this counter, the way to another desk is only a way.
            var next = quest?.Next != null ? null : groups.Next;
            if (next != null && groups.Counter.Exists(act => act.Kind == TacSimKitKind.Quest)) next.Kind = TacSimKitKind.Way;
            if (quest != null)
            {
                quest.Next = quest.Next != null ? _hud.UnlessTheRigIsBusy(quest.Next) : groups.Goods == null ? next : null;
                column.Quest(quest);
            }
            column.Words(groups.Goods, TacSimPanelInk.Small);
            if (next != null && (quest == null || groups.Goods != null)) column.Acts(TacSimActRow.Even, TacSimKitButton.Wide, next);
        }

        private void WriteOffers(TacSimPanelColumn column)
        {
            float height = _offerRows.Draw(Offers.Select(_hud.RowOfOffer).ToList(), TacSimPanelColumn.Inner);
            if (Offers.Count == 0) return;
            column.Put(_offerBox, height);
        }

        // ---- A thing and a desk -------------------------------------------------------------------------------

        private TacSimPanelPage ThingPage()
        {
            var groups = _thing.Acts?.Invoke() ?? new TacSimTalkGroups();
            string words = _thing.Words();
            Offers = Array.Empty<TacSimOfferButton>();
            return new TacSimPanelPage
            {
                Key = $"thing:{_opened}", EndsWithRoom = true, Feeds = groups.Feeds,
                Head = new TacSimPanelHead { Accent = _thing.IsDesk ? TacSimPanelAccent.Cyan : TacSimPanelAccent.Plain, Kicker = _thing.IsDesk ? "Desk" : "Look", Title = _thing.Title, Line = _thing.Line },
                Body = column =>
                {
                    if (string.IsNullOrWhiteSpace(words) && _talk.Entries.Count == 0) column.Words("Nothing is written here.", TacSimPanelInk.Muted);
                    else column.Words(words, TacSimPanelInk.Plain, isMarkup: true);
                    WriteEntries(column);
                },
                Foot = column =>
                {
                    column.Acts(TacSimActRow.Even, TacSimKitButton.Wide, groups.Next);
                    WriteDesk(column, groups);
                    WriteMindLaunch(column, groups.Mind);
                },
                Hear = Hear, Sent = command => _talk.Sent(command),
            };
        }

        // ---- What both have -----------------------------------------------------------------------------------

        private void WriteEntries(TacSimPanelColumn column)
        {
            foreach (var entry in _talk.Entries)
            {
                if (entry.Kind == TacSimTalkKind.Asked) column.Words(entry.Words, TacSimPanelInk.Asked);
                else if (entry.Kind == TacSimTalkKind.Refused) column.Line(entry.Words, TacSimKitLine.Tone.Refused);
                else column.Words(entry.Words, entry.Kind == TacSimTalkKind.Said ? TacSimPanelInk.Said : TacSimPanelInk.Plain, isMarkup: true);
            }
        }

        /// <summary>A mind takes the cab of a rig: which one, for whom, and a button for each rig in the bay, so that the player sees which one goes.</summary>
        private void WriteMindLaunch(TacSimPanelColumn column, TacSimMindLaunch launch)
        {
            if (launch == null) return;
            column.Label("Launch with a mind");
            float half = Mathf.Floor((column.Width - MindGap) / 2f), high = TacSimKitBox.Height;
            void Lay(TacSimKitField field, string before, string hint, string words, float x, Action<string> keep)
            {
                field.LayOut(new TacSimKitFieldLook
                {
                    IsInForm = true, Height = TacSimKitBox.Height, Before = before, Hint = hint, Words = words, Most = 64, OnEdit = typed =>
                    {
                        keep(typed ?? string.Empty);
                        _panel.Redraw();
                    },
                }, half);
                field.Root.anchoredPosition = new Vector2(x, 0f);
            }
            Lay(_mind, "Mind", "filed:12 or draft:name", _mindWords, 0f, typed => _mindWords = typed);
            Lay(_mindOrganization, "For", "organization (opt)", _mindOrganizationWords, half + MindGap, typed => _mindOrganizationWords = typed);
            bool picks = launch.Slots == null;
            TacSimKitWords.Switch(_mindRig.Root, picks);
            if (picks)
            {
                _mindRig.Show(TacSimMindLaunch.Places.Select(slot => new TacSimKitChoice(slot.ToString(CultureInfo.InvariantCulture), $"Rig {slot}")).ToList(), _mindSlot.ToString(CultureInfo.InvariantCulture));
                _mindRig.LayOut(0f, high + MindGap, column.Width);
                high += MindGap + TacSimKitSegments.Height;
            }
            column.Put(_mindBox, high);
            WritePairs(column, (launch.Slots ?? new[] { _mindSlot }).Select(slot => launch.ActFor(slot, _mindWords, _mindOrganizationWords)).ToList());
        }

        private static void WriteDesk(TacSimPanelColumn column, TacSimTalkGroups groups)
        {
            column.Line(groups.License, TacSimKitLine.Tone.Quiet);
            foreach (var act in groups.Desk) column.Acts(TacSimActRow.Even, TacSimKitButton.Wide, act);
            WritePairs(column, groups.Pairs);
        }

        /// <summary>Two in a row. One that is left over takes the whole width.</summary>
        private static void WritePairs(TacSimPanelColumn column, IReadOnlyList<TacSimAct> acts)
        {
            for (int i = 0; i < acts.Count; i += 2) column.Acts(TacSimActRow.Even, TacSimKitButton.Wide, acts[i], i + 1 < acts.Count ? acts[i + 1] : null);
        }
    }
}
