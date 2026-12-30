using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Core;
using TacSim.Net;
using TacSim.World;
using UnityEngine;

namespace TacSim.UI
{
    /// <summary>
    /// What stands first in the list of the Industry tab, so that the answer to a press is in view (playtest of 2026-12-29): the
    /// quote that the player asked for, then the order that they booked, or the desk that they opened.
    /// </summary>
    public sealed partial class TacSimEconomyPanels
    {
        private enum IndustryDesk { Works, Mind, Bay, CoreShop, Posture, Bench }

        /// <summary>The most runs that the quote and the box for them take.</summary>
        private const int MostRuns = 99;
        /// <summary>The acts that take an order further. Their lines stand right below its title.</summary>
        private static readonly string[] NextActs = { "Book", "Deliver", "Collect", "Commission" };

        /// <summary>The row of the catalog whose quote is shown.</summary>
        private static readonly Color AskedRow = new Color(0.14f, 0.36f, 0.48f, 0.96f);

        /// <summary>The desk that the player opened last. The works leads with its quote or its order, and the others follow in their usual order.</summary>
        private IndustryDesk _inFront;
        /// <summary>The recipe that was booked last, and the orders of before, until the new one is on the list.</summary>
        private (string Recipe, List<string> Before)? _booking;
        private string _bookedOrder;
        /// <summary>The step of the tracked quest that waits for the works, or null.</summary>
        private MushQuestCheckpoint _worksStep;

        /// <summary>The list goes to its top too.</summary>
        private void BringUp(IndustryDesk desk, bool open = true)
        {
            if (open) _inFront = desk;
            else if (_inFront == desk) _inFront = IndustryDesk.Works;
            if (open && _industryOrderCardsRoot != null) ((RectTransform)_industryOrderCardsRoot).anchoredPosition = Vector2.zero;
        }

        /// <summary>The player opens the works, so its quote or its order leads again, whichever desk they opened before.</summary>
        public void ShowWorks()
        {
            BringUp(IndustryDesk.Works);
            RebuildIndustryOrderCards();
        }

        /// <summary>The quests changed, or the player tracks another one.</summary>
        internal void FollowWorksStep(MushQuestCheckpoint step)
        {
            string Of(MushQuestCheckpoint one) => $"{one?.Objective.Recipe} {one?.Progress?.Left}";
            bool changed = Of(step) != Of(_worksStep);
            _worksStep = step;
            if (changed) RebuildIndustryCatalogCards();
        }

        /// <summary>The runs that a QUOTE button of the catalog asks for: what the player wrote, or else what the quest still wants of it.</summary>
        private int RunsOf(string recipe, int written) =>
            written == 1 && _worksStep?.Objective.Recipe == recipe && _worksStep.Progress?.Left > 0 ? Math.Min(MostRuns, _worksStep.Progress.Left) : written;

        private bool IsAsked(string recipe) => _quoteAsks?.Str("recipe") == recipe;

        /// <summary>`2 units of work, about 5 min`. The works does so many units of work in each IC day.</summary>
        private static string WorkWords(int units)
        {
            double minutes = units * 1_440.0 / TacSimReference.Constant("work_units_per_day") / TacSimIcRate.Now;
            string time = minutes < 90 ? $"{Math.Max(1, Math.Round(minutes)):0} min" : $"{minutes / 60:0.#} h";
            return $"{units} {(units == 1 ? "unit" : "units")} of work, about {time}";
        }

        private List<JsonNode> OpenOrderRows =>
            TacSimFeedWords.Rows(_ordersFeed.View("orders").Data).FindAll(order => order["closed"].IsNull);

        private void NoteBooking() =>
            _booking = (_quoteAsks.Str("recipe"), OpenOrderRows.ConvertAll(order => TacSimBayDesk.Said(order, "id")));

        /// <summary>An order that was booked takes the place of its quote.</summary>
        private void SettleBooking()
        {
            if (!(_booking is { } booking)) return;
            var made = OpenOrderRows.Find(order => order.Str("recipe") == booking.Recipe && !booking.Before.Contains(TacSimBayDesk.Said(order, "id")));
            if (made == null) return;
            _bookedOrder = TacSimBayDesk.Said(made, "id");
            _booking = null;
            // The player may ask for another quote by now.
            if (!IsAsked(booking.Recipe)) return;
            _quoteAsks = null;
            if (_inFront == IndustryDesk.Works) BringUp(IndustryDesk.Works);
            RebuildIndustryCatalogCards();
        }

        /// <summary>The open order that was booked here, or else the one that the tracked quest waits for. Null for none.</summary>
        private string LeadOrder
        {
            get
            {
                if (_bookedOrder != null && OpenOrderRows.Exists(order => TacSimBayDesk.Said(order, "id") == _bookedOrder)) return _bookedOrder;
                var ofQuest = _worksStep != null ? TacSimQuestProgress.OrdersFor(_worksStep, _ordersFeed.View("orders"))?.FirstOrDefault() : null;
                return ofQuest != null ? TacSimBayDesk.Said(ofQuest, "id") : null;
            }
        }

        private string LeadDrawnFrom() => $"{_inFront}\n{LeadOrder}";

        private void DrawIndustryDesks()
        {
            if (_inFront == IndustryDesk.Works) DrawWorksLead();
            var desks = new (IndustryDesk Desk, Action Draw)[]
            {
                (IndustryDesk.Mind, DrawMindDesk), (IndustryDesk.Bay, DrawBayDesk), (IndustryDesk.CoreShop, DrawCoreDesk),
                (IndustryDesk.Works, DrawWorksDesk), (IndustryDesk.Posture, DrawPosture), (IndustryDesk.Bench, () => { if (IsBenchOpen) DrawProvingBench(); }),
            };
            bool Leads(IndustryDesk desk) => desk == _inFront && desk != IndustryDesk.Works;
            foreach (var (_, draw) in desks.OrderByDescending(desk => Leads(desk.Desk))) draw();
        }

        /// <summary>The quote, or the order that goes on. The works desk leaves them out.</summary>
        private void DrawWorksLead()
        {
            if (!_ordersFeed.IsShown) return;
            if (_quoteAsks != null) DrawQuote();
            string lead = LeadOrder;
            var order = lead != null ? TacSimWorksDesk.OrdersOf(_ordersFeed.View("orders").Data).Find(group => IsOrder(group, lead)) : null;
            if (order == null) return;
            BayRow(order.Title, new Color(0.10f, 0.20f, 0.30f, 0.95f), style: FontStyle.Bold);
            DrawNextFirst(order, OrderActs);
        }

        private static bool IsOrder(TacSimBayGroup group, string id) => id != null && group.Title.StartsWith($"Order {id}: ", StringComparison.Ordinal);

        private void DrawNextFirst(TacSimBayGroup group, ActDesk of)
        {
            foreach (var line in group.Lines.OrderBy(line => line.Act == null || !NextActs.Contains(line.Act.Label))) DrawBayLine(line, of);
        }

        private void DrawQuote()
        {
            string id = _quoteAsks.Str("recipe");
            int runs = _quoteAsks.Int("quantity", 1);
            var view = _recipeFeed.View("recipes");
            var fronts = _frontsFeed.View("facilities").Data;
            TacSimBayGroup quote = null;
            if (view.Data != null)
            {
                var (row, front) = TacSimWorksDesk.QuotedRow(view.Data);
                quote = TacSimWorksDesk.QuoteOf(row, front, fronts != null ? fronts[front] : JsonNode.Null, ResolveIndustryOrg());
            }
            // A yard builds one hull to an order.
            var recipe = TacSimReference.RecipesOf("works").Find(one => one.Id == id);
            string title = quote?.Title ?? $"What an order takes: {id} x{runs}";
            if (recipe != null) title += $". 1 run takes {string.Join(" and ", recipe.Inputs.Select(input => TacSimQuestProgress.Goods(input.Qty, input.Good)))}.";
            var head = BayRow(title, AskedRow, recipe != null ? 132f : 0f, FontStyle.Bold);
            if (recipe != null)
            {
                DrawRunsButton(head, "- RUN", id, runs - 1, -128f, -68f);
                DrawRunsButton(head, "+ RUN", id, runs + 1, -66f, -6f);
            }
            string notice = view.State == PortSectionState.Loading ? "Asking what it takes and what it costs..." : view.Notice;
            if (notice != null) BayRow(notice, Color.clear);
            var acts = OrderActs;
            acts.Refresh = () =>
            {
                NoteBooking();
                RefreshWorks();
            };
            if (quote != null) DrawNextFirst(quote, acts);
        }

        private void DrawRunsButton(GameObject head, string label, string recipe, int runs, float left, float right)
        {
            var button = CreateButton(head.transform, label, new Color(0.18f, 0.34f, 0.48f), () => AskQuote(recipe, runs));
            button.interactable = runs >= 1 && runs <= MostRuns;
            PlaceBayButton(button, left, right);
        }

        private void ForgetWorksLead()
        {
            _inFront = IndustryDesk.Works;
            _booking = null;
            _bookedOrder = null;
            _worksStep = null;
        }

        /// <summary>The list with the quote and the orders, and the part of the tab through which it is seen.</summary>
        internal (RectTransform List, RectTransform Pane) IndustryListForTests => ((RectTransform)_industryOrderCardsRoot, _industryOrderCardsPanel.GetComponent<RectTransform>());
    }
}
