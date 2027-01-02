using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Core;
using TacSim.Net;
using UnityEngine;

namespace TacSim.UI
{
    /// <summary>What the rows of the money are made of: the answers of the server, what it said against an act, and what a press on a row does. A test gives its own.</summary>
    internal sealed class TacSimMoneyLook
    {
        /// <summary>A section by its name, such as `accounts`.</summary>
        public Func<string, PortSectionView> View = _ => PortSectionView.Loading;
        /// <summary>How many real seconds ago the answer with this section came.</summary>
        public Func<string, double> Passed = _ => 0d;
        /// <summary>What the server said against an act, by its id, and what it said later.</summary>
        public Func<string, string> RefusalOf = _ => null, LateOf = _ => null;
        public Func<TacSimAct, bool> IsArmed = _ => false;
        public Func<string, bool> IsOut = _ => false;
        /// <summary>Tells an act which section it waits for.</summary>
        public Func<TacSimAct, string, TacSimAct> Wire = (act, _) => act;
        /// <summary>Opens a section, and one thing in it by its number, or null.</summary>
        public Action<TacSimMoneySection, string> Open = (_, _) => { };
        /// <summary>Opens the list under this button, to choose between several acts that differ only in where something goes.</summary>
        public Action<string> Choose = _ => { };
        /// <summary>What these lists have, by the id of their button, as of the last draw.</summary>
        public readonly Dictionary<string, (string Head, List<TacSimAct> Acts)> Choices = new Dictionary<string, (string Head, List<TacSimAct> Acts)>();
        /// <summary>The id of the player's character, such as `#895`, or null.</summary>
        public string Me;

        internal JsonNode Of(string section) => View(section).Data ?? JsonNode.Null;
        internal JsonNode Frame(string section) => View(section).Frame ?? JsonNode.Null;
        internal List<JsonNode> Rows(string section) => TacSimFeedWords.Rows(View(section).Data);
    }

    /// <summary>
    /// All that the tab Money reads. The accounts, the signatures, the money set aside, the debts and the contracts come with one question when the tab opens,
    /// whichever section it opens on, since the sidebar counts them. The rest is asked for only while its page, or the form that needs it, is on the screen.
    /// </summary>
    internal sealed class TacSimMoneyState
    {
        internal const string Accounts = "accounts", Approvals = "approvals", Holds = "holds", Debts = "obligations", Contracts = "contracts", Assets = "assets", Vaults = "vaults", Lots = "lots", Grants = "unit_grants", Hulls = "hulls", Parties = "parties";
        internal const string PayId = "pay", AsideId = "aside", WaitsForSignatures = "This payment waits for signatures. When they are in, send it again here.";
        /// <summary>How long after it went out a line of the server about signatures is still taken to be about an act of this tab, in seconds.</summary>
        internal const float AnswersWithin = 30f;
        private const string Feed = TacSimMarketBooks.Feed;
        private static readonly string[] Main = { Accounts, Approvals, Holds, Debts, Contracts };
        private static readonly JsonNode WithFinished = JsonNode.Parse(@"{""include_terminal_contracts"":true}");

        private readonly TacSimHudController _hud;
        private readonly TacSimDeskTab _tab;
        private readonly PortFeedPane _main = new PortFeedPane(Feed, Main), _finished = new PortFeedPane(Feed, Contracts), _assets = new PortFeedPane(Feed, Assets), _vaults = new PortFeedPane(Feed, Vaults), _lots = new PortFeedPane(Feed, Lots),
            _grants = new PortFeedPane(TacSimAssets.FleetFeed, Grants), _hulls = new PortFeedPane(TacSimAssets.FleetFeed, Hulls), _party = new PortFeedPane(TacSimSquadFeeds.PartyFeed, Parties);
        private readonly Dictionary<string, TacSimAskAgain> _again = Main.Append(Grants).ToDictionary(section => section, _ => new TacSimAskAgain());
        private readonly Dictionary<string, (JsonNode Frame, float At)> _seen = new Dictionary<string, (JsonNode Frame, float At)>();
        private JsonNode _moneyFrame;
        private bool _moved;
        private float _wentAt = float.MinValue, _loanLandsAt = float.MaxValue, _looksAt;

        internal TacSimMoneyState(TacSimHudController hud, TacSimDeskTab tab)
        {
            (_hud, _tab) = (hud, tab);
            Look = new TacSimMoneyLook
            {
                View = View, Passed = PassedOf, RefusalOf = tab.Refusals.Of, LateOf = tab.Refusals.LateOf, IsArmed = tab.Acts.IsArmed, IsOut = id => tab.Acts.IsOut(id), Wire = Wire,
                Open = (section, id) => hud.OpenMoney(section, id),
            };
            tab.OnFollow += Follow;
            tab.OnRead += Read;
            tab.OnAsk += AskAgain;
            tab.OnRoom += Moved;
            tab.OnReset += Reset;
            tab.Refusals.Later(line => TacSimMoneyWords.AsksForSignatures(line) && Time.unscaledTime - _wentAt < AnswersWithin && CanWaitForSignatures(tab.LastAct) ? tab.LastAct : null);
        }

        internal TacSimMoneyLook Look { get; }
        /// <summary>The contracts that are over are shown too. They are another question.</summary>
        internal bool ShowsFinished { get; set; }
        /// <summary>The form to pay offers the things of the player, and a form asks for somebody by name.</summary>
        internal bool WantsThings { get; set; }
        internal bool WantsPeople { get; set; }

        /// <summary>An act that pays, so that it can need signatures. Its words say so then.</summary>
        internal static bool CanWaitForSignatures(string act) => act == PayId || act == AsideId || act != null && act.StartsWith("contract:", StringComparison.Ordinal) && act.EndsWith(":accept", StringComparison.Ordinal);

        internal PortSectionView View(string section)
        {
            switch (section)
            {
                case Contracts:
                    // Until the longer list is here the shorter one stands there.
                    var all = _finished.IsShown ? _finished.View(Contracts) : null;
                    return all != null && all.State != PortSectionState.Loading ? all : _main.View(Contracts);
                case Assets: return _assets.View(section);
                case Vaults: return _vaults.View(section);
                case Lots: return _lots.View(section);
                case Grants: return _grants.View(section);
                case Hulls: return _hulls.View(section);
                case Parties: return _party.View(section);
                default: return _main.View(section);
            }
        }

        /// <summary>How many real seconds ago the answer came that has this section.</summary>
        internal double PassedOf(string section)
        {
            var frame = View(section).Frame;
            if (frame == null) return 0d;
            if (!_seen.TryGetValue(section, out var seen) || !ReferenceEquals(seen.Frame, frame)) _seen[section] = seen = (frame, Time.unscaledTime);
            return Time.unscaledTime - seen.At;
        }

        /// <summary>The first of these that has no answer, or whose last try failed, and else the first: for a page that says it once.</summary>
        internal PortSectionView Worst(params string[] sections)
        {
            var views = sections.Select(View).ToList();
            return views.Find(view => view.State != PortSectionState.Data && view.State != PortSectionState.NotHere) ?? views.Find(view => view.Trouble != null) ?? views[0];
        }

        /// <summary>The state of an answer for a list that has rows of several: what the server left out of each is said by rows of their own.</summary>
        internal static PortSectionView Alone(PortSectionView view) => view.Data == null ? view : new PortSectionView(view.State, JsonNode.NewObject(), view.Frame, view.Old, view.Trouble, view.FailedAsk);

        // ---- The sidebar ------------------------------------------------------------------------------------------------

        /// <summary>How much is in a section, or null: nobody has said it, a record cannot be read, or the list was cut and has no number of its own.</summary>
        internal int? Count(TacSimMoneySection section)
        {
            string of = section == TacSimMoneySection.Signatures ? Approvals : section == TacSimMoneySection.Contracts ? Contracts : section == TacSimMoneySection.Debts ? Debts : null;
            // The sidebar counts the contracts that go on, also while the finished ones are shown.
            var data = of == null ? null : _main.View(of).Data;
            if (data == null || data["rows"].AsArray() is not { } rows || data.Bool("record_unreadable")) return null;
            if (section == TacSimMoneySection.Debts) return data.Bool("truncated") ? (int?)null : rows.Count(row => row.Str("role") == "debtor");
            return data["total"].IsNumber ? (int)data.Long("total") : data.Bool("truncated") ? (int?)null : rows.Count;
        }

        // ---- What goes out ----------------------------------------------------------------------------------------------

        private TacSimAct Wire(TacSimAct act, string section)
        {
            (act.Reads, act.After) = (() => View(section), () => Went(section));
            act.WaitForNews(View(section));
            return act;
        }

        /// <summary>An act changes more than its own list: money that is released is on an account again, and a thing that left a vault can be lent.</summary>
        private void Went(string section)
        {
            _wentAt = Time.unscaledTime;
            if (section == Grants)
            {
                _grants.Refresh();
                // The loan is there a moment after its command, and nothing tells of it.
                _loanLandsAt = Time.unscaledTime + TacSimAssets.GrantLandsSeconds;
                return;
            }
            if (section != Assets && section != Vaults && section != Lots)
            {
                _main.Refresh();
                if (section == Contracts && _finished.IsShown) _finished.Refresh();
                // A thing can have gone with the money.
                if (_assets.IsShown) _assets.Refresh();
                return;
            }
            _assets.Refresh();
            _vaults.Refresh();
            if (section == Lots || _lots.IsShown) _lots.Refresh();
        }

        // ---- The frame --------------------------------------------------------------------------------------------------

        private PortFeedPane[] Panes => new[] { _main, _finished, _assets, _vaults, _lots, _grants, _hulls, _party };

        /// <summary>In every frame, also while the tab is closed. Then nothing is asked for.</summary>
        internal void Follow()
        {
            var feeds = _tab.Feeds;
            string at = _tab.Host.Section;
            bool Is(TacSimMoneySection section) => _tab.IsOpen && at == section.ToString();
            bool things = Is(TacSimMoneySection.Things), vaults = Is(TacSimMoneySection.Vaults), accounts = Is(TacSimMoneySection.Accounts);
            _main.Follow(_tab.IsOpen, feeds);
            _finished.Follow(ShowsFinished && Is(TacSimMoneySection.Contracts), feeds, WithFinished);
            _assets.Follow(things || accounts && WantsThings, feeds);
            _vaults.Follow(things || vaults, feeds);
            _lots.Follow(vaults, feeds);
            _grants.Follow(things, feeds);
            _hulls.Follow(things || vaults, feeds);
            _party.Follow(WantsPeople && (things || accounts), feeds);
            if (!_tab.IsOpen) return;
            AskAfterMoney();
            bool due = false;
            foreach (string section in Main) due |= _again[section].IsDue(_main.View(section));
            if (due) _main.Refresh();
            if (things) FollowThings();
            else _moved = false;
            if (Time.unscaledTime < _looksAt) return;
            _looksAt = Time.unscaledTime + 1f;
            if (Counts(at)) _tab.Draw();
        }

        /// <summary>Whether a debt can be paid and a contract accepted counts the money, and no hint says so. So a newer answer with the accounts asks for both again, once.</summary>
        private void AskAfterMoney()
        {
            var frame = _main.View(Accounts).Frame;
            if (frame == null || ReferenceEquals(frame, _moneyFrame)) return;
            _moneyFrame = frame;
            var older = new[] { Debts, Contracts }.Where(section => _main.View(section).Frame is { } its && !ReferenceEquals(its, frame) && !_main.Asks(section)).ToArray();
            if (older.Length > 0) _tab.Feeds.Refresh(Feed, older);
        }

        private void FollowThings()
        {
            // No hint of the things says that a vault or a contract changed, and where a thing can go hangs on both.
            bool moved = View(Vaults).Old || _main.View(Contracts).Old;
            if (moved && !_moved) _assets.Refresh();
            _moved = moved;
            bool landed = Time.unscaledTime >= _loanLandsAt;
            if (landed) _loanLandsAt = float.MaxValue;
            if (_again[Grants].IsDue(View(Grants)) | landed) _grants.Refresh();
        }

        /// <summary>Whether the open page shows a time that runs.</summary>
        private bool Counts(string at)
        {
            bool Runs(string section) => View(section) is { Data: { } data } view && TacSimTreasury.NextTimeIn(data, view.Frame) != null;
            switch (at)
            {
                case nameof(TacSimMoneySection.Accounts): return Runs(Holds);
                case nameof(TacSimMoneySection.Signatures): return Runs(Approvals);
                case nameof(TacSimMoneySection.Contracts): return Runs(Contracts);
                case nameof(TacSimMoneySection.Debts): return Runs(Debts);
                case nameof(TacSimMoneySection.Things): return Runs(Grants) || TacSimFeedWords.Rows(View(Assets).Data).Exists(row => row["assignment"]["until_utc"].IsNumber);
                case nameof(TacSimMoneySection.Vaults): return false;
                default: return Runs(Approvals) || Runs(Debts) || Runs(Contracts);
            }
        }

        private void Read()
        {
            // The time of a row counts from here on, and not from the first draw of its page.
            foreach (string section in Main.Concat(new[] { Assets, Grants })) PassedOf(section);
        }

        internal void AskAgain()
        {
            foreach (var pane in Panes.Where(pane => pane.IsShown)) pane.Refresh();
        }

        /// <summary>What can be taken out, put in and brought in goes by where the player stands.</summary>
        private void Moved()
        {
            foreach (var pane in new[] { _assets, _vaults, _lots }) pane.Refresh();
        }

        private void Reset()
        {
            foreach (var pane in Panes) pane.Close();
            (ShowsFinished, WantsThings, WantsPeople, _moved) = (false, false, false, false);
            (_moneyFrame, _wentAt, _loanLandsAt) = (null, float.MinValue, float.MaxValue);
            _seen.Clear();
            Look.Me = null;
        }

        /// <summary>Before each draw.</summary>
        internal TacSimMoneyLook Now()
        {
            Look.Me = _hud.OwnId;
            Look.Choices.Clear();
            return Look;
        }
    }

    /// <summary>What every page of the money has: its place, its name and when it is seen. It asks for nothing itself (<see cref="TacSimMoneyState"/>).</summary>
    internal abstract class TacSimMoneyPage : ITacSimDeskPage
    {
        /// <summary>The air between two parts of a page, and that between a list and what stands beside it.</summary>
        protected const float Gap = 10f, BetweenColumns = 26f;
        protected readonly TacSimHudController Hud;
        protected readonly TacSimDeskTab Tab;
        protected readonly TacSimMoneyState State;
        protected readonly Font Font;
        protected readonly RectTransform Root;
        private bool _isDrawing;

        protected TacSimMoneyPage(TacSimHudController hud, TacSimDeskTab tab, TacSimMoneyState state, Font font, string name)
        {
            (Hud, Tab, State, Font) = (hud, tab, state, font);
            Root = TacSimKitChoices.Root(tab.Host.Into, name);
            TacSimKitWords.Switch(Root, false);
        }

        public abstract string Title { get; }
        public virtual string Line => null;
        public string Words => TacSimPlanView.WordsOn(Root);
        protected bool IsShown { get; private set; }
        protected Vector2 Size { get; private set; }

        public void Draw(Vector2 size)
        {
            Size = size;
            TacSimKitChoices.Place(Root, 0f, 0f, size.x, size.y);
            _isDrawing = true;
            try
            {
                DrawPage(State.Now(), size);
            }
            finally
            {
                _isDrawing = false;
            }
        }

        protected abstract void DrawPage(TacSimMoneyLook look, Vector2 size);

        /// <summary>The player changed something here.</summary>
        protected void Redraw()
        {
            if (IsShown && !_isDrawing) Tab.Draw();
        }

        public virtual void SetShown(bool on)
        {
            IsShown = on;
            if (!on) Leaves();
            TacSimKitWords.Switch(Root, on);
            State.Follow();
        }

        public virtual void Follow()
        {
        }

        public virtual bool Leaves() => false;

        public void Ask()
        {
        }

        public virtual void Reset() => Leaves();

        protected TacSimKitList ListOf(string name, IReadOnlyList<TacSimKitColumn> columns) => new TacSimKitList(TacSimBarParts.Box(Root, name), Font, Tab.Acts, State.AskAgain, columns, TacSimKitTable.Low);
    }

    /// <summary>
    /// The list that a button of a row opens, to choose where something goes. What is chosen there is the first press of that act: one that ends something
    /// waits for its second press in the row then, and any other goes out.
    /// </summary>
    internal sealed class TacSimWhereMenu
    {
        private const float UnderButton = 4f;
        private readonly TacSimKitDesk _desk;
        private readonly TacSimMoneyLook _look;
        private readonly TacSimKitMenu _menu;
        private string _button;

        internal TacSimWhereMenu(RectTransform lists, string name, Font font, TacSimKitDesk desk, TacSimMoneyLook look)
        {
            (_desk, _look) = (desk, look);
            _menu = new TacSimKitMenu(lists, name, font, Chosen);
        }

        internal TacSimKitMenu Menu => _menu;
        private List<TacSimAct> Acts => _button != null && _look.Choices.TryGetValue(_button, out var choices) ? choices.Acts : new List<TacSimAct>();

        private void Chosen(string id)
        {
            if (Acts.Find(act => act.Id == id) is { } act) _desk.Press(act);
        }

        internal bool Leave() => _menu.IsOpen && _menu.Leave();

        internal void Follow()
        {
            if (_menu.Root.gameObject.activeSelf) _menu.Follow();
        }

        /// <summary>Opens it, or closes it when it is open under this button. The next draw writes it.</summary>
        internal void Toggle(string button)
        {
            if (_menu.Leave() && _button == button) return;
            _button = button;
            // It opens only with rows in it.
            Write();
            _menu.Open();
        }

        private void Write() => _menu.Write(Acts.Select(act => new TacSimKitChoice(act.Id, act.Label, whyOff: act.IsOn ? _desk.WhyNot : act.Reason ?? _desk.WhyNot ?? TacSimBayView.MayBeOld)).ToList(), null, _look.Choices.TryGetValue(_button, out var choices) ? choices.Head : null);

        /// <summary>Right after a draw of the list that has the button: writes its rows anew, and puts it under the button. It closes when the button has gone.</summary>
        /// <param name="at">Where the list lies on the page.</param>
        internal void Stand(TacSimKitList list, Vector2 at, Vector2 page)
        {
            if (!_menu.IsOpen) return;
            var places = new List<TacSimKitPlace>();
            list.Table.AddPlaces(places);
            if (Acts.Count == 0 || !places.Exists(one => one.Id == _button))
            {
                _menu.Leave();
                return;
            }
            var place = places.Find(one => one.Id == _button);
            Write();
            var size = _menu.LayOut(0f);
            // The rows begin under the head and the notices of the list, and go up as it is scrolled.
            float foot = list.Needs - list.ContentHeight - list.Down + place.Top + place.Height;
            var to = TacSimKitSheet.Within(new Vector2(at.x + place.Right - size.x, at.y + foot + UnderButton), size, new Rect(Vector2.zero, page));
            _menu.Stand(to.x, to.y, size);
        }
    }
}
