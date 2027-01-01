# Choosing a trip: facts for boards 5 to 8

Part of [the brief](README.md). Sample values come from recorded frames of the server or from the content, read at `2198fab05` on 2026-12-29 and checked a second time. Names in `code` are fields of the feeds in [08-panel-feeds.md](../08-panel-feeds.md).

**One rule for time:** the player reads real time first and time of the game in brackets. One day of the game is one real hour.

**Notes that hold for all these boards**
- Clock: 24 IC seconds = 1 real second, so 1 IC day = 1 real hour. The feeds send IC seconds. The player reads real hours first and their own clock time, with UTC in brackets: `there 06:45 (13:45 UTC)`.
- Values come from recorded frames. Values marked *calculated* are arithmetic on those frames, or come from doc 54. The frames were recorded at different moments, so figures on two boards need not agree.
- Money is sent as text such as `25000.00cr`. In sentences the client already writes `6,769 cr`.

**What of [doc 54](../../design/54-ports-distance-and-prices.md) is built (checked in git log, code and content)**

| Unit | State | Evidence |
|---|---|---|
| DP.1 Honest figures | built | Commits `6391964c9`, `50bb3abe4`, `f3bf7ceea`, `920a92089`. Merged in `03229baa9` (PR #2518). The chart plans loaded ships and BEST SELL is gone |
| DP.2 The coast | built, same merge | `port.passage` has `arrivals`. `arrive=` and `fuel=` work for a departure and in a plan |
| DP.3 Runs list, any two ports, row of days, Tonight | **not built** | No feed and no code found |
| DP.4 Routes and producers | **no sign of it** | Lane v57 has no route from Stickney to Luna |
| DP.5 Kirkwood market, new tour steps | **not built** | Kirkwood is a place on a route, not a port with a market. The new quest objectives are not in the code |
| DP.6 to DP.16 | nothing found | No mention in code. No Vesta town, no delivery slip, no house jobs by the sky |

---

## Board 5a. Captain's tools: the runs list

**What it is for.** It answers "I have this much time: what can I do from here?" The captain opens it at a berth, before buying anything. It ends in a draft plan, never in a departure.

**Must show**
- The question first: "How long do you have?" Choices from doc 54 section 6.1: about an hour, an evening (up to 3 hours), a night (6 to 10 hours), or a clock hour such as "back at 07:10".
- One row for each run, in order of flight time. **Feed today** means the values reach the client now. **DP.3** means the server answer does not exist yet.
  - Where, and one line on the port: "Stickney Yards, Shipyard on Phobos, Mars". Today: `destinations[].about.kind`, `about.why`.
  - Load: "metal concentrate, buy at 200, sells at 280". Today: `market_bulletins.by_good`. The best mix for hold, cash and stock: DP.3.
  - Room left at the buyer: "takes 2,142 t". Today: `best_bid_qty`, the room at the highest price; `bid_qty` counts all buyers.
  - Flight and arrival: "3 h 16 min, there 06:45 (13:45 UTC)". Today, for one destination per question: `port.passage`.
  - Fuel: "36 t". Today: `burn_t`. Its cost: 40.00cr a tonne at Ceres.
  - Net for the trip and for an hour, after fuel, stores, berth, duty and the Co-op's share: DP.3. Today the client only estimates profit less fuel and stores.
  - How sure: fixed, steady, thin or guess, with the reason: DP.3.
  - How the two places drift: "closing, nearest in 7 days at 2h17" (example from the doc): DP.3.
- An opened run has the "Arrive at" dial: Soonest, 4 h, 6 h, 8 h, 10 h, or an hour that the captain types. Each has fuel and net. **Fuel per arrival is in the feed today. Net per arrival is not.** It opens at the arrival that pays best within the time given, with one line that says why. That preselects an hour; it never ranks a run.
- One sentence under the dial: "Two hours more saves 9 t of fuel." The client writes it today from `arrivals`.
- Below a run, three runs that start where it ends: DP.3. The chart answers only from one port.
- For the size of the choice (calculated in doc 54, 85 t of ice, prices proposed there): Ceres to Stickney in 6 h nets 3,085 cr; in 8 h it nets 4,785 cr.

**Acts**
- A time choice -> asks for the list again.
- Change the load -> new figures.
- Pick an arrival -> new fuel, hour and net.
- "Draft this run" -> writes a draft plan and opens it (board 6b). It buys nothing and files nothing. No second press here.

**States to draw** (most important first)
1. A night, with several runs, one opened, its dial and its three next runs.
2. About an hour, and only one run or none fits. Say so, and show the nearest one with its time.
3. A run that loses money, listed with the reason: "arrive an hour later and it pays".
4. A buyer with little room, and a "guess" row.
5. Under way or no ship: nothing can be drafted for now, with the reason.
6. Loading, and the server did not answer.

**Limits**
- No row is marked best. No star, no "top", no color that means "take this one". The order is flight time only.
- Long flights are never hidden and never called slow.
- Do not draw Vesta, Palermo, Pallas or Venus as ports that trade. Kirkwood trades only after DP.5.
- Never write that a buyer's room is kept: the delivery slip is DP.9.

**Open question.** Where does the list live? Recommendation: the first page of the Sailing tab. The Exchange gets a link to it, in place of the first-round card that picked one run.

---

## Board 5b. Captain's tools: the row of days, and far prices

**What it is for.** The sky as a calendar: is this port coming closer or going away? The captain sees it beside a run, on the solar chart, and before choosing a week's work.

**Must show**
- A pair of ports, "Ceres and Stickney", with a control for any other pair. Any pair: DP.3.
- A row of 14 real days, each with the loaded flight time, today first. DP.3.
- After it, the nearest and the farthest day of the season. DP.3.
- **What exists today, only from the chart's own port:** `window[]` has `now`, `fastest`, `cheapest` and `worst`, with a full hold, over 365 IC days (about 15 real days). There is no value for each day. Recorded samples:

| From Ceres, full hold | Now | Fastest | Worst |
|---|---|---|---|
| Stickney Yards | 5 h 21 min, 57 t | 3 h 16 min, 36 t, in 270 IC days (11 real days) | today |
| Aitken Highport | 4 h 36 min, 49 t | 3 h 52 min, 42 t, in 85 IC days (3.5 real days) | 5 h 32 min, 58 t, in 307 IC days |
| Ahuna Flank | 4 min, 1 t | the same every day | the same |

- Sample numbers for a longer row (doc 54 section 3, calculated, by week): Ceres-Stickney 6h01, 5h52, 5h01, 3h30, 3h54. Stickney-Luna 2h07, 3h47, 4h22, 4h01, 3h07. Daily numbers: not found.
- Far prices, free to all, renewed every IC day (once a real hour): "Water ice: Stickney 200.00cr, takes 3,000 t; Aitken 195.00cr, takes 4,100 t; Voltaire 190.00cr, takes 900 t". Feed today: `market_bulletins.by_good`. Age: `age_ic_hours`.
- The clerk's sentence, such as "Vesta is coming around." DP.3.

**Acts**
- Pick a pair -> its row.
- Pick a day -> shows the time and fuel of that day. It files nothing: a departure can be set at most a week ahead.
- "Show on the chart" -> opens the solar chart on that port.

**States to draw**
1. Two ports that close in, with the nearest day marked as a fact.
2. Two ports that move apart.
3. Two places that never change: "the same every day".
4. A pair with no direct route.
5. The version that can ship before DP.3: now, fastest, worst.

**Limits**
- "Nearest" and "farthest" are facts and may be marked. "Best day" is not allowed.
- Ceres and Pallas never meet (doc 54). Promise no quick trip there.
- What visits earn (the ship's own log of ports, a line from an officer, house jobs, season orders) is DP.11. Leave a place for it and draw no data.

**Open question.** Real days or IC days on the row? Recommendation: real days with the weekday, and IC days nowhere on this row.

---

## Board 5c. Captain's tools: Tonight

**What it is for.** One form before logging off: when I am back, which run, what load, what she does on arrival. The ship then works while the player sleeps.

**Must show**
- "I am back at 07:10", in the player's own time.
- The run, its load, and the arrival that fits.
- On arrival: sell at the captain's floor price or better, then wait at the berth.
- What it says if she is back first (example from the doc): "She docks at 05:40 and waits for you: about 10 cr."
- The room left at the buyer before she sails. Feed today: `best_bid_qty`.
- The orders that the form writes, in plain words. These exist today: buy with a highest price, depart with an arrival, sell with a lowest price, wait for the rigs, stop. Recorded sample: "buy structural alloy stock, 2 t, not over 500.00cr/t".
- How many of the 16 places in the plan it takes. Feed today: `max_step_count` 16.
- The other long jobs with their real length (doc 54): a rig's fill plan up to 12 h, a works batch about 5 h, a hull at the yard 12 h.

**Acts**
- "Check" -> the server says what the orders would do.
- "File" -> **second press**, with the most it can spend and where she leaves for. She then leaves by herself, also while the player is logged off.
- "Save as my night" -> keeps the form. DP.3: no saved form was found today.

**States to draw**
1. Filled in and ready, with one sentence that tells the whole night.
2. She is back long before the player.
3. The run cannot be back in time: say the soonest hour.
4. The buyer is nearly full: the cargo may stay aboard, and the reason stands first when the player returns.
5. No ship run tonight, only a rig or works job.
6. The morning after: what she did, sold and paid.

**Limits**
- The form itself is DP.3. The orders under it work today.
- A sale is never promised. The slip that would promise it is DP.9.
- An arrival can be at most 24 real hours after she leaves.
- If her hour cannot be kept she still sails, at the nearest arrival that what is aboard allows, and the log says so. That can take all the fuel that she can spare unless a limit is set.

**Open question.** A page of its own, or a last step of the runs list? Recommendation: "a night" in the runs list leads into this form, so that there is one path.

---

## Board 6a. Sailing: arrival, route and leaving

**What it is for.** Choose when to be there and which way to go, see what is missing, and leave. It is the right side of the Sailing tab once a destination is picked.

**Must show** (sample: the Salt Moth, Ceres to Stickney, tank 5 t)
- The arrivals, from `passage.arrivals`. The first round had no place for them. Hours are at 03:29 in the player's own time:

| Choice | Fuel | Stores | There | Missing | Drive off |
|---|---|---|---|---|---|
| Soonest | 36 t | 4 d | 06:45 (13:45 UTC) | 32 t | 13% of the way |
| 4 h | 21 t | 4 d | 07:29 (14:29 UTC) | 17 t | 61% |
| 6 h | 12 t | 6 d | 09:29 (16:29 UTC) | 8 t | 85% |
| 8 h | 9 t | 8 d | 11:29 (18:29 UTC) | 5 t | 92% |
| 10 h | 7 t | 10 d | 13:29 (20:29 UTC) | 3 t | 95% |
| On the fuel aboard | 4 t | 17 d | 19:35 (02:35 UTC) | nothing | 98% |

- "At an hour": a box, "07:10, your time".
- What waiting saves: "About three hours more saves 24 t of fuel."
- The route, only where there is a choice: The fastest, or Kirkwood Depot. `via_options`. **Show the risk beside it:** the Kirkwood lane has customs and other pickets, and a transit duty while the Republic holds it (`duty_estimate_text`; none while the Co-op holds it, and none on an empty hold). The direct lane has neither.
- Fuel and provisions: "Fuel 5/10 t (5 t short), Provisions 60/8 d". `tank_t`, `tank_needed_t`, `tank_short_t` and the three `stores_` fields. The need has the 1 t in it that a departure keeps for maneuvers (`maneuver_t`). Where no fuel is sold, as on a pad, that is 0.
- Why she cannot leave: "To be at Stickney Yards by 18:29 UTC today takes 9 t and 1 t kept for maneuvers; the tank holds 5 t. Buy 5 t of reaction mass." `depart_blocked_text`, with the hour of the table filled in. A second line can follow: "Arrival: fuel=4 fits what is aboard: ...".
- Duty, when there is one. `duty_estimate_text`. It is null in every frame opened.
- What the place is, below the choice: "Shipyard on Phobos, Mars", then two sentences.
- For a mining site, the fuel for the way home that is held back: Ahuna Flank burns 1 t and needs 3 t, with 1 t for the way home and 1 t for maneuvers. `home_leg`.

**Acts**
- Pick an arrival or route -> new figures.
- "Top up" -> **second press**, total on the button. Aboard at a berth it reads "Step ashore to refuel" and goes to the airlock.
- "Clear and undock" -> **second press**, with the line: "Ceres Freeport: 4.1 IC days, ~4h 04m real, there about 07:30 (14:30 UTC) today. Takes 51 of 108 t of fuel and 10 of 146 d of provisions. 1 t of fuel stays aboard for maneuvers." Off with a reason until `can_depart`.
- "File sailing plan" -> puts the departure on a draft (board 6b).
- "Check again" -> asks the server again.

**States to draw**
1. Arrivals with fuel short, one picked.
2. Ready to leave, and the second press waiting.
3. One arrival only (a hop on one body): no arrival choice.
4. An hour that cannot be kept: "The Salt Moth cannot be at Stickney Yards by 12:00 UTC today. The soonest is 13:45 UTC today, on 42 t." This sentence is from another recording than the table.
5. Ashore: figures show, and leaving is off: "You undock from aboard the Dry Heron."
6. No figures: "A rig is out.", or no passage to that port at all, or a tank that cannot be read ("?").
7. A mining site where the tank is too small for both ways: "At throttle 520 what is aboard is enough: 3 t of fuel and 1 d of provisions."

**Limits**
- Throttle shows only for a mining site whose fuel does not fit. It is not a general control.
- The first arrivals row can coast too, so do not label it "full burn".
- The server knows no time zone. The client turns hours into the player's own time.

---

## Board 6b. Sailing: draft, filed plan, held, under way, stopped

**What it is for.** The orders that a ship carries out by herself, before and after they are filed, and what the tab shows when she is not at a berth.

**Must show**
- **The draft**, answer frame `port.plan`: a title ("TO FILE: ..."), each order with its forecast, and a price limit in a box beside it.
  - "1. buy structural alloy stock, 2 t, not over 500.00cr/t. As things stand, it would buy 2 at 450.00cr each from Kasei Metals."
  - "2. sell instrument boards, crated, all. As things stand, it would be passed over: no house here buys instrument boards, crated."
  - "3. depart for Ceres Freeport at 11:24 UTC today, via Kirkwood Depot."
  - Summary: "The buys spend 1000.00cr at most. She leaves for Ceres Freeport by herself when it is due, also while you are logged off." `most_text`, `unlimited_buy_count`.
- **The filed plan**, `port.fleet` `orders_plan`: "Sailing plan of the Passenger Moth, revision 3: running. 3 of 16 steps." and "Next due: order 1 on the next tick."
- Each step as a card: words, state (next, pending, at the counter, held), where it runs, why it waits ("waits for order 1"), forecast.
- What the whole plan earns: "buys for about ... and sells for about ..., before fuel, stores and duty". The client works it out.
- **Under way**, `voyage`: "Leg 1 to Ceres Freeport: arrives in ...", and "Fuel for this trip is already spent." Recorded trip: 41 t, 8 crew-days, 3.2 IC days.
- What she does now, from `phases` (`voyage.passage.phases` in `port.fleet`, `ship.voyage.phases` in `port.trade`): "Coast, brakes in 2h 46m".

**Acts**
- Draft: "Check" -> asks the server. "File All 3" or "Confirm Departure" -> files; this press is the **second press**. "Drop" -> throws the draft away.
- Filed: "Pause" -> one press. "Resume" -> **second press**. "Clear" -> **second press**.
- A step: "Up", "Down" -> one press, but **second press** when that puts a departure first. "Skip", "Strike" -> **second press**.
- Leg builder: Buy, Sell, Wait for rigs, or Depart, then "Queue leg". Quantity: a number, Fill or All. "Clamp" cuts it to what fits.

**States to draw**
1. A filed plan that runs, with three steps.
2. A draft, checked and ready, with limits.
3. Held: "held: The hold is full." Six steps wait behind it.
4. Under way, two legs, one passed, with the filed plan still in sight.
5. A draft where "2 of 3 orders are refused, so none is filed.", each with its reason.
6. Stopped, for a wreck: "Her passage stopped: carrier hull disabled into an open-epoch derelict. She goes no further until she is towed in or staff place her."
7. Clearance held at the berth (`is_held`): "The Salt Moth's clearance for Stickney Yards is held: the passage cannot begin yet. Staff have been told." The fuel is spent, and the player can do nothing.
8. No plan filed. Plan paused. Plan full.
9. The ship is out of reach: buttons off, "You file the Salt Moth's sailing plan aboard her, or in the port where she is docked."
10. Checking, filing, and "The game did not answer."

**Limits**
- "Held at the berth" (state 7) and "plan held" (state 3) are two things. Give them different words and looks.
- Orders before the first departure run at **this** port. "Orders on arrival" is a wrong heading.
- A plan is filed whole or not at all. The orders of a departure cannot be changed after she leaves.
- Steps have no forecast after the next departure.
- The client puts the filed plan into the Journal too.

**Open question.** The buttons "Queue Top Loop" and "Queue Backhaul" pick a run for the player. Recommendation: drop the first in favor of the runs list. Keep the second as "Load for the way back", with no ranking word.

---

## Board 7a. Exchange: buying, selling and notices

**What it is for.** The trade counter of the port where the player stands. This board adds the states that the first round did not draw.

**Must show** (recorded at Ceres, 25000.00cr)
- **Armed buy.** At rest `BUY 10 (400cr)`, then `CONFIRM (400.00cr)`, then `SENT` until the board is read again. The wait ends after 8 seconds. Sample row: reaction mass, 5,000 t at 40.00cr, Occator Water & Propellant.
- **Why a buy is off,** on the button: "HOLD FULL", "Room for 35 t", "Short 6,769 cr", "SOLD OUT", "UNKNOWN". Why a sale is off: "UNFUNDED", "NO SHIP HERE", "UNKNOWN".
- A lot that is sold whole has no quantity steps.
- **Wanted** (`side` = bid): yard fittings, 600.00cr, takes 5,166 of 5,400, Belt Carriers' Cooperative. Hauler power plant, 18000.00cr, takes 4. `available_qty`, `wanted_qty`.
- **In hold** (`ship.stowage.items`): metal concentrate, 3 t, cost 200.00cr each, and "no buyer here". `bid_here` says what a lot sells for here.
- **Where else it sells:** all ports with their price and room: Stickney 280.00cr takes 2,142; Aitken 270.00cr takes 800.
- **Shops** (`shops`): Metals and ore; Ice and fuel; Ship's stores; Arms and parts; Minerals and finds. Each has a keeper and a room: "Ice and fuel, Rosalind Qureshi-Mbeki, Exchange Hall".
- **A shop with its own list:** Minerals and finds shows on the whole-port list as one line with "Open shop", except for goods that the player holds.
- **Hidden rows:** "Showing only what is in your hold. 10 offers to buy are hidden."
- Units differ by row: tonnes, crew-days, boxes, rounds, single parts. Price "per tonne" cannot be a column title.

**Acts**
- "Buy" -> **second press**. Lot size 1, 5, 10, 25, Max, or a typed number on the row.
- "Sell 1", "Sell all" on one lot -> one press, then "SENT".
- "Sell all 3 lots" -> **second press**: "CONFIRM SELL ALL (3)". Shown from two lots up.
- "Top up fuel and stores" -> **second press**, total on the button.
- Shop filter -> one shop or the whole port. A keeper opens the window on their own shop.
- "Load more" -> the next page of 20 rows. "Show all" -> clears the filters. "Refresh board".
- "Sail to the buyer" (quest) -> opens Sailing on that port.

**States to draw**
1. One row armed, with the total. One row sent.
2. In hold, with a lot that sells here at a gain, one at a loss, one with no buyer, and one of unknown cost.
3. Selling all: counting lots, and waiting because too many sales are open.
4. Too little room or money: "No room: 25 t more to buy, 0 t free. Sell 51 t of metal ore here first (70.00cr/t)."
5. One shop open. The whole port with a folded shop.
6. Notices above the rows: "Loading...", "This may be out of date. ...", "The rest of the board was not read."
7. Empty: "Nothing is for sale." "This shop sells and buys nothing now." "No listings match the current search/filter."
8. Aboard: "step ashore to trade". On a pad: "There is no market here."
9. A quest callout with one act, for example set the quest's quantity.

**Limits**
- Rows for sale have a shop and no category. Do not invent categories.
- No shop refuses a trade: a row can be traded from any room of the port, so never gray one for the room.
- Cargo of a chartered ship cannot go into a locker. It is sold from the ship.
- The full board has more rows than one page. Do not print a final count while more can be loaded.
- A single column "best bid away" hides nearer buyers. Show all buyers, or the nearest beside the highest.

**Open question.** Must the armed button go back after 8 seconds? Recommendation: yes for buttons in a row. A confirm panel with a Cancel button stays until the player acts or the price changes.

---

## Board 7b. Exchange: the Spreads tab

**What it is for.** Compare what every port pays, from the free bulletin. It is a table to read, for captains who like prices. The runs list (board 5a) is the way to choose a trip.

**Must show**
- One group for each good, its runs in order of flight time.
- Columns: good, buy at, sell at, difference per unit, room at the buyer, load for her hold, flight, fuel and stores, what is left, per IC day.
- Rows from the recorded bulletin (`by_good`):

| Good | Buy | Sell | Difference | Buyer takes |
|---|---|---|---|---|
| Metal concentrate | Ceres 200.00cr | Aitken 270.00cr | +70 (35%) | 800 |
| | | Stickney 280.00cr | +80 (40%) | 2,142 |
| Water ice | Ceres 100.00cr | Aitken 195.00cr | +95 (95%) | 4,100 |
| | | Stickney 200.00cr | +100 (100%) | 3,000 |
| | | Voltaire 190.00cr. No route from Ceres: the sample for a run with no known flight | +90 (90%) | 900 |
| Structural alloy stock | Aitken 400.00cr | Ligeia 760.00cr | +360 (90%) | 720 |
| | Stickney 450.00cr | Ceres 520.00cr | +70 (16%) | 7,000 |
| Yard fittings | Stickney 520.00cr | Ceres 600.00cr | +80 (15%) | 5,166 |

- One full example (calculated from two frames): 97 t of metals to Stickney, 7,760 cr before fuel, less 57 t of fuel and 6 crew-days (2,340 cr), leaves 5,420 cr for 5 h 21 min.
- A mark for runs that start here, and "publishes each IC day, 0 h old".
- A side note where refining pays more: "Refine first: +... cr/t, before the works fee".
- A two-way trip as one row: out, back, total before fuel.

**Acts**
- "Load plan" -> a draft plan (board 6b). Only for runs that start here on a route that she can clear for.
- "Show the offers" -> the asks for that good here.
- "Plot" the buying or the selling port -> opens Sailing on it.
- Filters: from here only; search by good or port. Order: by good, or by what is left per day.

**States to draw**
1. Mixed list, with runs from here and from elsewhere.
2. A run with no known flight: the columns for time and for what is left stay empty, with the reason.
3. A run that loses money after fuel.
4. "From here only", and nothing pays.
5. No bulletin yet. No match for the search.
6. Hull wrecked or docking: the plan buttons are off with that word.

**Limits**
- Flight times are known only from the port that the chart is drawn from. Other rows have none until DP.3.
- "What is left" counts fuel and stores. It leaves out berth, duty and the Co-op's share. Say so.
- Fuel and provisions are left out of this table.
- With one shop open there is no Spreads tab: it is about the whole port.
- No row is marked best, and the banner "round-trip loop" may not look like a recommendation.

**Open question.** Keep this tab once the runs list exists? Recommendation: yes, as the plain price table, and move "Load plan" to the runs list later.

---

## Board 8a. Solar chart: two loads, trade, top-up, landing sites

**What it is for.** See where everything is today and choose where to go. This is the right side of the chart, at a berth and under way.

**Must show**
- What the figures are for: "From Ceres Freeport, Dray-class bulk hauler". `vantage.port`, `vantage.hull`, `vantage.load`.
- Each destination with **two loads**: hers now (`loaded`) and a full hold (`full`). The recorded frame has no own ship, so both are equal there: Stickney Yards 5 h 21 min, 57 t, 6 d; Aitken Highport 4 h 36 min, 49 t, 5 d; Rheasilvia Commons 6 h 09 min, 75 t, 7 d; each with 100 t of cargo. A real frame with two different values: not found.
- Distance and signal: Stickney 3.699 AU, 30 min 46 s one way. `from_here_au`, `lag_s`.
- A trade column, worked out by the client: what her cargo brings there (form: "~3400cr +1400cr over cost, before fuel"), or, with an empty hold, a good to take (metal concentrate, +80cr/t).
- Fuel, stores and hold for the picked port, from `port.passage`: "5/10 t, 5 t short".
- The launch window, headed "with a full hold": now 5 h 21 min and 57 t; fastest 3 h 16 min and 36 t in 270 IC days; worst today.
- **Landing sites on Ceres as rows that can be picked**: Ahuna Flank, Freeport Commons, Juling Shadow, Kerwan Floor, Occator Rim, Urvara Reach. Each recorded at about 4 real minutes and 1 t. Rheasilvia Commons is on Vesta.
- For a site, from `body.ground`. Ahuna Flank: "metals fair, volatiles rich, carbon feedstock lean, strategic elements barren", "16 open", "Your readings: none." Occator Rim: "metals lean, volatiles rich, carbon feedstock lean, strategic elements barren", "12 open; 4 held by Occator Water & Propellant".
- The quest's place, marked in the list and on the chart.

**Acts**
- Click a body or a row -> selects it.
- "Plot course" -> asks the server for the passage. The answer comes in the log.
- "Queue depart" -> **second press**. Off with a word: UNDER WAY, DOCKING ACTIVE, HULL WRECKED, RECOVER RIG FIRST, PICK A ROUTE FIRST.
- "Top up fuel and stores (total)" -> **second press**. Aboard: "Step ashore to restock". Else: "Open Exchange to restock".
- "Open the sailing plan" -> the Sailing tab on that port.
- "Ground chart" -> the survey map of the body, key G.
- Routes, Lag rings, 3D tilt, zoom, Reset, Refresh.

**States to draw**
1. At a berth, a port picked, two loads, fuel short.
2. A landing site picked, with its survey and open blocks.
3. **A body with no port:** Juno, 4.538 AU away, 37 min 45 s light, 2.154 AU from the Sun, longitude 113.7, latitude -10.0, period 1,596 days. No route, no window, "Nothing here to clear for". Same for Jupiter, 8.266 AU.
4. The body where she lies: "You are here", with the text of the port.
5. Under way: name the port that the figures are drawn from, and show no fuel shortage.
6. No own ship: one column, "with a full hold".
7. A passage that cannot be planned: "not plannable", never 0.
8. No chart yet, and the server says why.

**Limits**
- Never show `empty`: it is kept for old clients.
- Under way the chart is drawn from the lane's first station, not from the port ahead. A server change is proposed.
- `loaded` to a mining site does not say whether she can go. Ask `port.passage`.
- M opens the chart. G is the ground chart, but at the helm G, O and J always belong to the ship, and in the arena G, M, N and L do.
- More ports will come. The list and the labels must hold about 15 ports.

**Open question.** One table for ports and sites, or two? Recommendation: two groups in one list, "Ports" and "Landing sites on Ceres", so that a site can be picked like a port.

---

## Board 8b. Solar chart: the belts

**What it is for.** The four groups of rocks that a ship can mine from space. A second view of the right side of the chart, for captains with a mining ship.

**Must show** (names, zones and rocks from the clients' reference data)

| Belt | Near | Zone | Ground | Rocks |
|---|---|---|---|---|
| Ceres Halo | Ceres | Core | Patrolled Commons | C, S, C |
| Kirkwood 3:1 Gap | Ceres | Frontier | Open Claims | S, M, C |
| Pallas Inclined Belt | Pallas | Frontier | Syndicate + Open | S, M, S |
| Saturn B-Ring Edge | Titan | Frontier | Open Claims | C, C, S |

- The ore that pays most there, its price and the port that pays it. Recorded prices: strategic ore 700.00cr at Stickney (takes 12); metal ore 70.00cr at Ceres (takes 240); ice ore 35.00cr at Ceres (takes 240).
- What her free hold would bring, cut to what the buyer takes.
- Flight and fuel to the body near it, where a route is known. Pallas has no route today.
- A plain risk line: the Syndicate holds rocks A and B of the Pallas belt.
- The prospecting license: "in force", or 2500.00cr for 168 IC days with 28 IC days of grace.

**Acts**
- Zone filter: All, Core, Frontier.
- Pick a belt -> marks its body on the chart and opens its card.
- "Autopilot to Ceres Halo" -> **second press**, in free flight. Off with a word: UNDER WAY, DOCKING, HULL WRECKED.
- "Undock for Ceres Halo", from a berth -> **second press**. The server takes it (`+ship/undock <belt>`), and today's client only says UNDOCK FIRST. Show the time and the fuel: `port.passage` answers for a belt too. Warn that nothing is held back for the way home, with the fuel left on arrival.
- "Buy license" or "Extend license" -> **second press**, 2500.00cr. "Buy" shows only while no license is in force.
- "Go to the port near it" -> plots that port, not the belt.

**States to draw**
1. Docked, a belt picked, with the undock button and its warning.
2. In free flight, autopilot on.
3. No license.
4. A belt with Syndicate rocks.
5. A full hold: "0 t free", no value.
6. No bulletin yet: belts without prices.

**Limits**
- A belt is not a port: no market, no pad, no launch window, no departure on a sailing plan from this card.
- The value is an estimate from the bulletin, not a survey of the rocks. Say "about".
- The client sorts belts by value today. Do not mark a best belt; order by distance.
- What happens at the belt (scan, stake, dig) is a helm screen and not part of this board.

**Open question.** A tab of its own, or a group under the ports? Recommendation: a second tab, "Belts", since most captains fly a trader and never need it.
