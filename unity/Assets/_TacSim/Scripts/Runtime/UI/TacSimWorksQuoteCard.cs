using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace TacSim.UI
{
    /// <summary>
    /// The card of a quote beside the catalog: the runs and whom the order is for stand under its head, the figures scroll, and the ways to order it
    /// stand in its foot. It keeps its place while nothing is picked, so no row of the catalog moves when a quote opens.
    /// </summary>
    internal sealed class TacSimWorksQuoteCard
    {
        internal const float Wide = 370f;
        internal const string Name = "WorksQuote", ForName = "WorksFor", RunsName = "WorksRuns";
        private const string You = "you";
        private const float Air = 11f, Between = 10f;

        private readonly TacSimHudController _hud;
        private readonly TacSimWorksTab _works;
        private readonly TacSimKitAmount _runs;
        private readonly TacSimKitBox _for;
        private readonly TacSimKitMenu _list;
        private readonly TacSimKitFormRow _runsRow, _forRow;
        private TacSimWorksQuote _quote;
        private string _front;

        internal TacSimWorksQuoteCard(TacSimHudController hud, TacSimWorksTab works, RectTransform into, Font font)
        {
            (_hud, _works) = (hud, works);
            Frame = new TacSimKitCard(into, Name, font, works.Acts, TacSimKitCardLook.Page);
            (_runsRow, _forRow) = (new TacSimKitFormRow(Frame.Root, "WorksRunsRow", font), new TacSimKitFormRow(Frame.Root, "WorksForRow", font));
            _runs = new TacSimKitAmount(_runsRow.Root, RunsName, font, (recipe, runs) =>
            {
                works.State.Ask(recipe, runs);
                works.Draw();
            });
            _runs.OnTyped += (_, runs) =>
            {
                works.State.TypeRuns(runs);
                works.Draw();
            };
            _for = new TacSimKitBox(_forRow.Root, ForName, font, OpenList, onRaised: true);
            // Over everything of the tab: in the card the list would be cut.
            _list = new TacSimKitMenu(works.Host.Lists, $"{ForName}List", font, Pick);
            _list.OnLeft += ShowBox;
        }

        internal TacSimKitCard Frame { get; }
        internal TacSimKitAmount Runs => _runs;
        internal TacSimKitBox For => _for;
        internal TacSimKitMenu List => _list;
        /// <summary>What it said at the last draw.</summary>
        internal TacSimWorksQuote Quote => _quote;

        /// <param name="trip">Picks the trip to a port, or gives null where none can be planned.</param>
        internal void Draw(TacSimWorksSection section, Func<string, Action> trip, float x, float y, float width, float height)
        {
            var state = _works.State;
            _front = TacSimWorksWords.FrontOf(section);
            _quote = TacSimWorksQuote.Of(state, section, _hud.Trade?.KnownCreditsMinor);
            bool isPicked = _quote.Stage != TacSimWorksQuoteStage.Nothing;
            // Another recipe begins at its top, and other runs of the same one stay where the player reads.
            Frame.Begin(isPicked ? state.Asked : string.Empty);
            Frame.Head(isPicked ? "Quote" : string.Empty, TacSimKitInk.Plain, isPicked ? _quote.Title : "Quote", null, false);
            PutRuns(state, isPicked, width);
            if (!isPicked || _quote.MostRuns == null) _runs.Drop();
            switch (_quote.Stage)
            {
                case TacSimWorksQuoteStage.Nothing:
                    Frame.Words(_quote.Says, TacSimKitInk.Quiet);
                    // It is said under the button while a quote is open.
                    if (_hud.Trade != null && state.Front(_front) is { } front && TacSimWorksQuote.WhyNot(front) is { } why) Frame.Line(why, TacSimKitLine.Tone.Reason);
                    break;
                case TacSimWorksQuoteStage.Booked:
                    Frame.Words(_quote.Says);
                    Frame.Links((TacSimWorksTab.NameOf(TacSimWorksSection.Orders), null, () => _works.Host.Show(TacSimWorksTab.IdOf(TacSimWorksSection.Orders))));
                    break;
                case TacSimWorksQuoteStage.Here:
                    Frame.Grid(_quote.Heads, _quote.Rows, _quote.LossColumn);
                    Frame.Values(_quote.Values.ToArray());
                    if (!_quote.IsHull) PutBuyers(trip);
                    Frame.IsOld = _quote.IsOld;
                    break;
                default:
                    Frame.Line(_quote.Says, _quote.Stage == TacSimWorksQuoteStage.Refused ? TacSimKitLine.Tone.Refused : TacSimKitLine.Tone.Quiet);
                    break;
            }
            if (isPicked && _quote.Stage != TacSimWorksQuoteStage.Booked) Frame.FootOfPage(null, _quote.Book, _quote.Why, _quote.Fund ?? Again(), null, under: _quote.FundWords);
            Frame.End(x, y, width, height);
            StandList();
        }

        /// <summary>Only where the last try brought nothing.</summary>
        private TacSimAct Again() => _quote.Stage != TacSimWorksQuoteStage.NoAnswer && _works.State.Quote.Trouble == null ? null
            : new TacSimAct { Id = TacSimWorksQuote.AskAgainId, Label = "Ask again", Local = _works.AskAgain };

        private void PutBuyers(Func<string, Action> trip)
        {
            var buyers = TacSimWorksBuyers.Of(_hud.Trade, _quote.Makes, _hud.PortOfTheBoard);
            Frame.Label(buyers.Head);
            if (buyers.IsUnknown || buyers.All.Count == 0)
            {
                Frame.Small(buyers.IsUnknown ? TacSimFeedWords.Unknown : TacSimWorksBuyers.NobodyBuys, underFigure: false);
                return;
            }
            if (buyers.Near.Any()) Frame.Links(buyers.Near.Select(one => (one.Words, (string)null, one.Route == TacSimWorksRoute.Open ? trip(one.Port) : null)).ToArray());
            if (buyers.FarWords is { } far) Frame.Small(far, underFigure: false);
        }

        // ---- The runs, and whom the order is for --------------------------------------------------------------------------

        private void PutRuns(TacSimWorksState state, bool isPicked, float width)
        {
            bool hasRuns = _quote.MostRuns != null, hasFor = isPicked && state.OrganizationsAt(_front).Count > 0 && _quote.Stage != TacSimWorksQuoteStage.Booked;
            TacSimKitWords.Switch(_runsRow.Root, hasRuns);
            TacSimKitWords.Switch(_forRow.Root, hasFor);
            if (!hasRuns && !hasFor) return;
            string forWhom = state.HouseAt(_front) is { } house ? house.Name : null;
            float room = width - 2f * Frame.SidePad;
            // First how high it is: the hint under a control can wrap.
            Frame.Under(Lay(room, hasRuns, hasFor, forWhom), (into, _) =>
            {
                foreach (var row in new[] { _runsRow, _forRow })
                    if (row.Root.parent != into) row.Root.SetParent(into, false);
                Lay(room, hasRuns, hasFor, forWhom);
            });
        }

        private float Lay(float room, bool hasRuns, bool hasFor, string forWhom)
        {
            float y = Air;
            if (hasRuns)
            {
                int most = _quote.MostRuns.Value;
                _runs.Show(_works.State.Asked, _works.State.Runs, most);
                y += _runsRow.LayOut("Runs", _runs.Root, TacSimKitAmount.Wide, $"1 to {most} in one order", Frame.SidePad, y, room, TacSimKitAmount.High) + Between;
            }
            if (hasFor)
            {
                float wide = room - TacSimKitFormRow.LabelWidth;
                ShowBox();
                _for.LayOut(0f, 0f, wide);
                y += _forRow.LayOut("For", _for.Root, wide, forWhom == null ? null : $"You pay, and {forWhom} gets it.", Frame.SidePad, y, room) + Between;
            }
            return y - Between + Air;
        }

        private void ShowBox() => _for.Show(new TacSimKitBoxLook { Words = _works.State.HouseAt(_front)?.Name ?? You, IsOpen = _list.IsOpen });

        private void OpenList()
        {
            if (Leaves()) return;
            WriteList();
            _list.Open();
            ShowBox();
        }

        private void WriteList()
        {
            // One that may not order now can be picked all the same: its reason stands under the button then, whole.
            _list.Write(_works.State.OrganizationsAt(_front).Select(house => new TacSimKitChoice(house.Id, house.Name)).Prepend(new TacSimKitChoice(You, You)).ToList(), _works.State.For ?? You);
            var size = _list.LayOut(_for.Root.sizeDelta.x);
            var at = TacSimKitSheet.Within(UnderBox, size, new Rect(Vector2.zero, _works.Host.Size));
            _list.Stand(at.x, at.y, size);
        }

        private void Pick(string id)
        {
            _works.State.For = id == You ? null : id;
            _works.Draw();
        }

        /// <summary>The point under the box, from the upper left corner of the page.</summary>
        private Vector2 UnderBox
        {
            get
            {
                var at = new Vector2(0f, TacSimKitBox.Height + TacSimKitBox.UnderBox);
                for (var part = _for.Root; part != null && part != _works.Host.Into; part = part.parent as RectTransform) at += new Vector2(part.offsetMin.x, -part.offsetMax.y);
                return at;
            }
        }

        /// <summary>The open list goes with its box, and closes when that goes.</summary>
        private void StandList()
        {
            if (!_list.IsOpen) return;
            if (_forRow.Root.gameObject.activeSelf) WriteList();
            else Leaves();
        }

        internal void Follow()
        {
            if (_list.Root.gameObject.activeSelf) _list.Follow();
        }

        /// <summary>Closes the list of the organizations.</summary>
        /// <returns>False when it was not open.</returns>
        internal bool Leaves() => _list.IsOpen && _list.Leave();

        /// <summary>The page goes: what was typed and not taken is gone.</summary>
        internal void Drop()
        {
            _runs.Drop();
            Leaves();
        }
    }
}
