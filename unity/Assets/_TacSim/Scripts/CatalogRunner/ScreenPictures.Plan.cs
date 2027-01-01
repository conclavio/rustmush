#if UNITY_EDITOR || TACSIM_CATALOG_RUNNER
using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using TacSim.World;

namespace TacSim.Tests
{
    /// <summary>The pictures of the filed sailing plan, of what is about to be filed, and of the form that makes an order.</summary>
    internal static partial class ScreenPictures
    {
        private const string PlanOf = "Sailing plan of the Salt Moth", NothingFiled = "Nothing is filed yet.";
        private const string PlanPill = nameof(TacSimSailingPage.Plan);

        // A method, since the order of static fields over two files is not defined.
        private static ScreenPicture[] PlanPictures() => new[]
        {
            Sailing("sailing-plan", TacSimSailingPage.Plan, Take("port.fleet", "port_fleet_plan.json", "hulls"), "Sailing plan of the", null),
            Sailing("sailing-plan-held", TacSimSailingPage.Plan, Take("port.fleet", "port_fleet_held.json", "hulls"), "Sailing plan of the", null),
            Sailing("trade-journeys", TacSimSailingPage.Plan, stage =>
            {
                stage.Take("port.fleet", "port_fleet_under_way.json", "hulls");
                var others = new[] { stage.Server.Frames["port.fleet"]["hulls"]["rows"][0], RecordedPortServer.Sample("port_fleet_stopped.json")["hulls"]["rows"][0] };
                foreach (var other in others) other["is_commanded"] = JsonNode.FromBool(false);
                Hulls(stage, new[] { Commanded() }.Concat(others).ToArray());
            }, "The passage stopped:", null),
            Draft("sailing-draft", "port_plan.json", "The buys spend"),
            Draft("sailing-draft-refused", "port_plan_refused.json", "so none is filed."),

            Planned("sailing-plan-none", "You have filed no sailing plan", stage => Hulls(stage, Commanded())),
            Planned("sailing-plan-away", "buy water ice, 10 t", stage =>
            {
                // The seven orders of the recorded sample, which the player cannot reach, and one of their own behind them.
                stage.Take("port.fleet", "port_fleet_held.json", "hulls");
                stage.Server.Frames["port.fleet"]["hulls"]["rows"][0]["orders_plan"]["next_step_id"] = JsonNode.FromLong(8);
            }, stage =>
            {
                stage.Hud.PlanPage.ShowNew(0);
                stage.Hud.PlanDraft.Add("Orders", new[] { "+ship/order buy volatiles 10 max=90 short=partial" });
            }),
            Planned("sailing-plan-armed", "Press again to send: strikes", LongPlan, stage => PressPlanAct(stage, "7:strike")),
            Planned("sailing-plan-arrow", "and the ship leaves when it is due", stage => Hulls(stage, Commanded(Plan("running", 4, 4,
                Filed(1, "buy reaction mass, fill", @"""kind"":""buy"",""good"":""propellant"",""qty"":""fill"""), Filed(2, "depart for Stickney Yards now", Leaves("stickney", "now")), Filed(3, "stop", @"""kind"":""stop""", "stickney")))), stage => PressPlanAct(stage, "2:up")),

            Planned("sailing-draft-new", NothingFiled, HeldPlan, stage => Adds(stage, "buy volatiles 73 max=105 short=hold", "depart stickney via=kirkwood_depot", "sell volatiles all min=140 short=partial")),
            Planned("sailing-draft-limit", "A price limit is a whole number of credits, or nothing.", stage => Hulls(stage, Commanded()), stage => Adds(stage, "buy metals 20 short=partial max=210.5", "depart stickney", "sell metals all min=250 short=partial")),
            Planned("sailing-draft-held", "Order 1 is held, and", HeldPlan, stage =>
            {
                Adds(stage, "depart stickney");
                Answered(stage);
            }),
            Planned("sailing-draft-crowded", "Order 7 is a stop.", LongPlan, stage =>
            {
                Adds(stage, "buy volatiles 73 max=105 short=partial", "buy propellant fill max=40", "depart ceres at=20:10 until=+4h via=kirkwood_depot throttle=800 arrive=06:10 fuel=30", "sell structural_alloys all short=hold");
                Answered(stage);
            }),
            Planned("sailing-draft-filed", "Filed: orders 3 to 5 are on the plan.", HeldPlan, stage =>
            {
                Adds(stage, "depart stickney", "sell metals all", "buy propellant fill");
                Answered(stage);
            }, stage =>
            {
                PressPlanAct(stage, TacSimPlanFoot.FileId);
                Answered(stage, filed: true, firstId: 3);
            }),

            Planned("sailing-form-buy", "type to filter 43 goods", ShortOfFuel, stage =>
            {
                InForm(stage, TacSimOrderForm.Buy, form => form.PickGood("metals"));
                TypeIn(stage, "amount", "120");
                TypeIn(stage, "limit", "210");
                stage.PressNamed("Plan_good");
            }),
            Planned("sailing-form-sell", "If only a part can be sold".ToUpperInvariant(), ShortOfFuel, stage =>
            {
                Adds(stage, "depart stickney");
                InForm(stage, TacSimOrderForm.Sell, form => form.PickGood("metals"));
                TypeIn(stage, "limit", "270");
            }),
            Planned("sailing-form-rigs", "It writes: await every rig", stage => Hulls(stage, Commanded()), stage => InForm(stage, TacSimOrderForm.Rigs)),
            Planned("sailing-form-depart", "Most fuel to burn".ToUpperInvariant(), stage =>
            {
                ShortOfFuel(stage);
                // From 07:10 to 15:10, as it is typed here.
                Passage(stage, "stickney", 5, 60, burn: 9, days: 8, needsFuel: 9, needsDays: 8, secs: 8L * 3_600L * GameRate, blocked: Ashore);
            }, stage =>
            {
                InForm(stage, TacSimOrderForm.Depart, form => (form.Departure.To, form.Departure.Leaves, form.Departure.Date, form.Departure.Arrives, form.Departure.IsMoreOpen) = ("stickney", TacSimDepartFields.AtHour, TacSimOwnTime.DateOf(TacSimOwnTime.Now).AddDays(1), TacSimDepartFields.AtHour, true));
                TypeIn(stage, "leaveHour", "07:10");
                TypeIn(stage, "arriveHour", "15:10");
            }),
            Planned("sailing-way-back", "by name".ToUpperInvariant(), ShortOfFuel, stage => stage.Hud.PickTripTo("stickney"), stage => PressPlanAct(stage, TacSimPlanActs.BackId)),
            Planned("sailing-form-places", "Shipyard on Phobos, Mars", ShortOfFuel, stage =>
            {
                InForm(stage, TacSimOrderForm.Depart);
                stage.PressNamed("Plan_to");
            }),
        };

        /// <summary>A picture of the page with the plan, and what the player does on it.</summary>
        private static ScreenPicture Planned(string id, string words, Action<ScreenStage> before, params Action<ScreenStage>[] then) => new ScreenPicture
        {
            Id = id, At = "trade Sailing", Words = words, Before = before, Go = Ways(Press(Board), Named("TradeTab_Sailing"), Named($"{TacSimSailingDesk.ViewsName}_{PlanPill}")).Concat(then).ToArray(),
        };

        // ---- What the player does ---------------------------------------------------------------------------

        private static void Adds(ScreenStage stage, params string[] orders) => stage.Hud.AddToPlan("Orders", orders.Select(order => $"+ship/order {order}").ToList());

        private static void PressPlanAct(ScreenStage stage, string id)
        {
            ScreenStage.AMoment();
            stage.PressAct(id);
        }

        private static void InForm(ScreenStage stage, TacSimOrderForm kind, Action<TacSimPlanForm> fills = null)
        {
            ScreenStage.AMoment();
            stage.Hud.PlanPage.Form.Show(kind);
            fills?.Invoke(stage.Hud.PlanPage.Form);
            stage.Hud.Sailing.Draw();
        }

        private static void TypeIn(ScreenStage stage, string field, string words) => stage.Hud.PlanPage.Form.Part<TacSimKitField>(field).Input.text = words;

        /// <summary>The server takes the orders that stand there, or has filed them.</summary>
        private static void Answered(ScreenStage stage, bool filed = false, int firstId = 0)
        {
            var draft = stage.Hud.PlanDraft;
            if (!filed) draft.Check();
            long now = TacSimOwnTime.Now, rev = stage.Hud.SailingPlan.Rev ?? 0L;
            var rows = JsonNode.NewArray();
            long most = 0L;
            int open = 0;
            for (int i = 0; i < draft.Orders.Count; i++)
            {
                var order = draft.Orders[i];
                bool buys = order.Kind == "buy", fills = order.IsFill;
                // A sum of this picture alone: the amount at its limit, and 30 t for a tank that is filled up.
                long? cost = buys && order.Limit.Length > 0 ? long.Parse(order.Limit) * 100L * (fills ? 30L : long.Parse(order.Text.Split(' ')[2])) : (long?)null;
                most += cost ?? 0L;
                if (buys && cost == null) open++;
                string to = order.To == null ? "null" : $@"{{""venue"":""{order.To}"",""port_name"":""{TacSimReference.PortName(order.To)}""}}";
                string hours = (order.LeavesUtc is long leaves ? $@",""not_before_utc"":{leaves}" : string.Empty) + (order.ArrivesUtc is long there ? $@",""arrive_utc"":{there}" : string.Empty);
                rows.Add(JsonNode.Parse($@"{{""number"":{i + 1},""id"":{(filed ? (firstId + i).ToString() : "null")},""typed_text"":{JsonNode.FromString(order.TypedAt(now)).ToJson()},""summary"":null,""refused_text"":null,""forecast"":null,
                    ""most_minor"":{cost?.ToString() ?? "null"},""what"":{{""kind"":""{order.Kind}"",""to"":{to}{hours}}}}}"));
            }
            bool departs = draft.HasDeparture, spends = draft.Orders.Exists(order => order.Kind == "buy");
            var frame = JsonNode.Parse($@"{{""schema"":{{""id"":""port.plan"",""version"":1}},""act"":""{(filed ? "file" : "check")}"",""act_kind"":""{(spends ? "spending" : departs ? "ending" : "plain")}"",""filed"":{(filed ? "true" : "false")},
                ""hull_id"":""{stage.Hud.SailingPlan.HullId}"",""rev"":{(filed ? rev + 1 : rev)},""now_utc"":{now},""refused_count"":0,""refused_text"":null,""forecasts_from_utc"":null,""from"":{{""venue"":""ceres"",""port_name"":""Ceres Freeport""}},
                ""most_minor"":{(most > 0L ? most.ToString() : "null")},""most_text"":""{most / 100L}.00cr"",""unlimited_buy_count"":{open}}}");
            frame["orders"] = rows;
            stage.Push("port.plan", frame);
        }

        /// <summary>A run of orders that the player is about to file, and the server's check of it.</summary>
        private static ScreenPicture Draft(string id, string file, string words) => new ScreenPicture
        {
            Id = id, At = "trade Sailing", Words = words,
            Go = Ways(Press(Board), Named("TradeTab_Sailing"), Named($"{TacSimSailingDesk.ViewsName}_{PlanPill}"), stage =>
            {
                var frame = RecordedPortServer.Sample(file);
                stage.Hud.PlanDraft.Add("Trade run", frame["orders"].AsArray().Select(row => $"+ship/order {row.Str("typed_text")}").ToList());
                stage.Hud.PlanDraft.Check();
                // The sample is of another ship than the one of the stage, and of another revision of its plan.
                frame["hull_id"] = JsonNode.FromString(stage.Hud.SailingPlan.HullId);
                if (stage.Hud.SailingPlan.Rev is long rev) frame["rev"] = JsonNode.FromLong(rev);
                frame["act"] = JsonNode.FromString("check");
                frame["filed"] = JsonNode.FromBool(false);
                stage.Push("port.plan", frame);
            }),
        };

        // ---- What the server says ---------------------------------------------------------------------------

        private static void Hulls(ScreenStage stage, params JsonNode[] ships)
        {
            var rows = JsonNode.NewArray();
            foreach (var ship in ships) rows.Add(ship);
            stage.Server.Frames["port.fleet"]["hulls"] = RecordedPortServer.Object(("rows", rows), ("total", JsonNode.FromLong(ships.Length)), ("truncated", JsonNode.FromBool(false)));
        }

        /// <summary>The ship of the stage, with this plan or with none.</summary>
        private static JsonNode Commanded(JsonNode plan = null)
        {
            var ship = JsonNode.Parse(@"{""hull_id"":""#200"",""hull_name"":""Salt Moth"",""is_commanded"":true,""can_order"":true,""order_blocked_text"":null,""may_trade_hold"":true,""orders_plan"":null,""voyage"":{""legs"":[],""stopped_text"":null,""departed"":null,""pending"":null}}");
            if (plan != null) ship["orders_plan"] = plan;
            return ship;
        }

        private static string Leaves(string to, string when) => $@"""kind"":""depart"",""when"":""{when}"",""to"":{{""venue"":""{to}"",""port_name"":""{TacSimReference.PortName(to)}""}}";

        private static JsonNode Filed(int id, string summary, string what, string venue = "ceres", string state = "pending", string reason = null)
        {
            string gate = reason == null ? "true" : "false", why = reason == null ? "null" : JsonNode.FromString(reason).ToJson();
            return JsonNode.Parse($@"{{""id"":{id},""summary"":{JsonNode.FromString(summary).ToJson()},""what"":{{{what}}},""venue"":""{venue}"",""port_name"":""{TacSimReference.PortName(venue)}"",""state"":""{state}"",""forecast"":null,
                ""can_move"":{gate},""move_blocked_text"":{why},""can_skip"":{gate},""skip_blocked_text"":{why},""can_strike"":{gate},""strike_blocked_text"":{why}}}");
        }

        private static JsonNode Plan(string state, int rev, int next, params JsonNode[] steps)
        {
            for (int i = 0; i < steps.Length; i++)
                steps[i].MergeObjectDelta(JsonNode.Parse($@"{{""position"":{i + 1},""move_min"":1,""move_max"":{steps.Length}}}"));
            bool held = state == "held", counter = steps[0].Str("state") == "inflight";
            string id = steps[0]["id"].ToJson(), text = held ? $"nothing while order {id} is held." : counter ? $"order {id} is at the counter." : $"order {id} on the next tick.";
            var plan = JsonNode.Parse($@"{{""record_unreadable"":false,""rev"":{rev},""state"":""{state}"",""next_step_id"":{next},""forecasts_from_utc"":null,
                ""hold"":{(held ? $@"{{""step_id"":{id},""reason"":""fill sizes the stores for a departure, and none follows it."",""retry"":false}}" : "null")},
                ""can_pause"":{(held ? "false" : "true")},""pause_blocked_text"":null,""can_resume"":{(held ? "true" : "false")},""resume_blocked_text"":null,""max_step_count"":16,""unfinished_step_count"":{steps.Length},""total_step_count"":{steps.Length},
                ""next_due"":{{""step_id"":{id},""state"":""{(held ? "held" : counter ? "inflight" : "next_tick")}"",""due_utc"":null,""waits_for"":null,""text"":""{text}""}}}}");
            var rows = JsonNode.NewArray();
            foreach (var step in steps) rows.Add(step);
            plan["steps"] = RecordedPortServer.Object(("rows", rows), ("total", JsonNode.FromLong(steps.Length)), ("truncated", JsonNode.FromBool(false)));
            return plan;
        }

        /// <summary>Two purchases, of which the first holds the plan.</summary>
        private static void HeldPlan(ScreenStage stage)
        {
            ShortOfFuel(stage);
            Hulls(stage, Commanded(Plan("held", 2, 3, Filed(1, "buy reaction mass, fill", @"""kind"":""buy"",""good"":""propellant"",""qty"":""fill""", state: "held"), Filed(2, "buy voyage provisions, fill", @"""kind"":""buy"",""good"":""provisions"",""qty"":""fill"""))));
        }

        /// <summary>Seven orders, of which the first is being carried out and the last is a stop.</summary>
        private static void LongPlan(ScreenStage stage)
        {
            ShortOfFuel(stage);
            const string AtCounter = "Order 1 is being carried out at the counter; it cannot be changed now.";
            Hulls(stage, Commanded(Plan("running", 5, 8,
                Filed(1, "sell metal concentrate, all", @"""kind"":""sell"",""good"":""metals"",""qty"":""all""", state: "inflight", reason: AtCounter),
                Filed(2, "buy reaction mass, fill, not over 40.00cr/t", @"""kind"":""buy"",""good"":""propellant"",""qty"":""fill"""),
                Filed(3, "buy voyage provisions, fill", @"""kind"":""buy"",""good"":""provisions"",""qty"":""fill"""),
                Filed(4, "await every rig, at most 288 IC h", @"""kind"":""await_tv"""),
                Filed(5, "depart for Stickney Yards daily at 19:30 UTC, until 1 h 0 min after, via Kirkwood Depot, throttle 800‰", Leaves("stickney", "daily")),
                Filed(6, "sell structural alloy stock, all, not under 500.00cr/t, if short skip", @"""kind"":""sell"",""good"":""structural_alloys"",""qty"":""all""", "stickney"),
                Filed(7, "stop", @"""kind"":""stop""", "stickney"))));
        }

        /// <summary>The ship lies at Ceres with 5 t in the tank, and the flight to Stickney Yards takes 36.</summary>
        private static void ShortOfFuel(ScreenStage stage)
        {
            OwnChart(stage);
            Tank(stage, 5, 60);
            Hulls(stage, Commanded());
            Passage(stage, "stickney", 5, 60, burn: 36, days: 4, needsFuel: 36, needsDays: 4, secs: 284_400, blocked: Ashore);
        }
    }
}
#endif
