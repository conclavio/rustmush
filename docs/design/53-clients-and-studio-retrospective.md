# 53. The clients and Content Studio, as they now stand — two weeks of merges, surveyed

**Draft 0.2, 2026-12-21, records the owner's rulings.** All 29 questions are ruled. Twenty-four stand at their
defaults. Four are amended and one carries a note:
- **Q-53-7** (note): the server marks the act, and each client runs its own second press. Narrowed on 2026-12-26: a
  departure asks too.
- **Q-53-18:** the server writes a line of description from the look, above a section the player edits.
- **Q-53-26:** Unity keeps the full studio, beside the web. The terminal gets none.
- **Q-53-27:** the size budget is 5 MB.
- **Q-53-28:** a stack needs no run on main for each pull request in it. How a stack should land is still open.

Draft 0.1, the same day, docs only. Surveyed against `origin/main` at `2f8cec7a2` (#2364). The code was
first read by 49 review lanes, each covering one area, and every finding was checked by a second
reader. Then 13 survey lanes wrote up what exists and compared it with docs 01 to 52. **Nothing was
run live**: no server, browser or Unity editor. Some client functions were run by themselves in node.
Anchors are file names with line numbers. They will drift.

This is a retrospective. It records what a thousand pull requests built before anyone wrote the design
down, in the form [doc 48](48-economy-and-production.md) used: what exists, then questions for the
owner (§6), each with a proposed default, an alternative and a reason. **Provisional** marks a number
to be tuned later. **(expensive to reverse)** marks an answer that would take a significant refactor to
undo. Stored data and live boxes do not count, since every step may wipe and redeploy (Q-38-9,
Q-38-10). §7 sketches the units of work. The rulings are in, so they can now be cut.

Its companion, [doc 53a](53a-review-findings-2026-12-21.md), is the prioritized list of the 478
bugs the review found. Its §10 lists 81 more
from the feeds below. Numbers such as B-002 point into it.

**Since the survey, the same day.** The first typed feeds that Q-53-2 proposes have merged: `port.industry`
([#2365](https://github.com/conclavio/rustmush/pull/2365)), `port.finance` ([#2366](https://github.com/conclavio/rustmush/pull/2366)),
`port.fleet` ([#2367](https://github.com/conclavio/rustmush/pull/2367)) and `port.operations`
([#2368](https://github.com/conclavio/rustmush/pull/2368)). `port.network` is open as
[#2370](https://github.com/conclavio/rustmush/pull/2370). No client reads any of them yet. Doc 53a §10 lists their
bugs, which should be mended before a desk moves onto them. The text below
describes the code at `2f8cec7a2`, before them.

## 0. In brief

1. **What landed.** 1,013 pull requests merged to main between 2026-12-15 and 2026-12-21. They added 783,463
   lines: 371,765 in the web client, 342,660 in Unity, 68,890 in the crates and **80 in the docs**.
   Apart from a refit note in doc 20 and a CI ruling in doc 43, no design document describes the work.
   This one does.
2. **What it is.** Four things, in order of size:
   - **Content Studio** grew from four form editors into an eight-tab workbench over almost every
     content file, with audits, grades, healers, wizards and a route to a GitHub pull request. Unity
     has a second copy.
   - **Graphical desks** now cover nearly every economy verb, and most of the social and political
     ones, on the web and in Unity. The terminal has a smaller set.
   - **510 rule cards** restate server rules as fixed text inside the clients.
   - **Tactical layers** for space and ground advise the pilot on all three clients.
   - The **server** gained little beside them: a daily price bulletin, a cost ledger, three ship
     engineering verbs, avatars, batch delivery and some fixes.
3. **What is sound.** The typed parts work. Desks that read `port.trade` or `sky.chart` show the
   server's figures. Those are right, except the daily bulletin's quantities (B-041) and the cost basis
   (B-040). The server still refuses most of what a client gets wrong. A real
   server frame shared as a test fixture is the best pattern in use, and it is older than the period.
4. **What is not.** One pattern sits behind most of the 23 new P1s: **a client keeps its own copy
   of something the server owns.**
   - The copy may be a route table, a gate, a rule, a price, a list of valid ids or a content schema.
   - Each copy is written twice, in TypeScript and in C#. The tests compare the two copies with each
     other. They cannot see that both are wrong.
5. **English became a protocol.** About 40 parser families on the web, and a second set in Unity, read
   the server's printed replies. Rewording a line can empty a desk. Text another player wrote can turn
   into a button (B-001, B-026, B-453).
6. **The studio's judgment is not the game's.** Its grades call the shipped lane and four of six
   shipped casts not ready, and call the output of wizards the server always refuses "A, ready". Its
   healers change authored design in bulk. "Publish" means one of four things, and
   three of its four messages say "hot-reloaded".
7. **The code took decisions nobody ruled on.** §4.3 lists 31. The ones that shape play are free
   lane-wide prices, free and instant ship repair in a fight, decoys that refill, and clients that
   refuse a shot at a neutral.
8. **How it landed matters too.** The work came as long stacks merged seconds apart. 469 of the last
   490 merges have no finished run on main. For stacked pull requests that is now accepted (Q-53-28). The web's main script grew from 1.6 MB to 7.2 MB, and no
   check noticed.

   **The proposal (§5) is one rule with seven parts:** the server says, the clients draw. It is
   cheapest now, while nobody outside the staff depends on what was built.

## 1. Why this document exists

On 2026-12-21 the owner asked for a review of the last two weeks and for "a retrospective design
document ... because the commits have gotten ahead of the design docs".

They have. The last design ruling before the period is dated 2026-11-24. In one week the clients and the
studio then gained most of their present code, and the docs that own those areas were not touched:
- [Doc 34](34-content-studio.md) still describes a web-only studio with four pills.
- [Doc 21](21-graphics-engine.md) and [doc 35](35-ship-free-flight-combat-and-mining.md) do not know the
  new tactical layers.
- No design document has ever described the Unity client.
- The interface plan does not mention that clients read printed text.

A design doc earns its keep by letting the next piece of work start from what is true. This one tries to
restore that. It does three jobs: it records what exists (§3), it separates what was decided from what
merely happened (§4), and it asks for rulings where the code chose (§6).

It is not a bug list. That is doc 53a. A bug appears here only where it shows a design fault.

## 2. What is in scope

**In:**
- everything merged from 2026-12-15 to 2026-12-21, read as whole areas and not as commits;
- the web, Unity and terminal clients, and the server changes under them;
- Content Studio on both clients, its server half, and the pull request coordinator;
- the tests, the CI and the way the work landed;
- every ruling in docs 01 to 52 and the interface plan that the new code touches.

**Out:**
- the shipped content itself, unless the studio rewrites it;
- the art and models of the Unity client;
- the older engine crates, except where a new client or feed meets them;
- how the work was produced. §3.12 records only how it was merged and checked.

## 3. What exists

### 3.1 The size of it

| Tree | Lines added | Files that grew a lot, before and now |
|---|---:|---|
| Web client | 371,765 | `web/src/lib/tacsim/economy.ts` 479 to 64,434; `web/src/components/TacsimPortModals.svelte` 4,859 to 37,929 |
| Unity client | 342,660 | `TacSimEconomyParsers.cs` none to 54,400; `TacSimEconomyPanels.cs` 1,337 to 29,298 |
| Rust crates, with their content and fixtures | 68,890 | `crates/tacsim/src/content_studio.rs` 3,289 to 6,605; `crates/mush-net-web/src/content_pr.rs` none to 1,306 |
| Docs | 80 | — |

Of the crates' lines, 37,814 are one golden file that the two clients share and no Rust code reads.

| Day | 12-15 | 12-16 | 12-17 | 12-18 | 12-19 | 12-20 | 12-21 |
|---|---:|---:|---:|---:|---:|---:|---:|
| Merges | 4 | 50 | 189 | 205 | 184 | 185 | 196 |

By branch name, 709 merges were lettered "waves" of client work and 278 were numbered studio versions.

### 3.2 The server: port, market and shared game

The server changed little beside the clients. Most of what is new is one larger feed, `port.trade`, and
verbs that finish a job in one act. Several changes set economy or play rules that are written only in
code comments. This was read in the code at `2f8cec7a2`; no server was run.

**The daily market bulletin.** Once per IC day (one real hour at 24:1) the port tick stores the highest
funded public bid and the lowest public ask for each good at each port
(`crates/tacsim/src/port/bulletin.rs:474`, called from `crates/tacsim/src/port_tick.rs:2242`).
- **Who:** every player, wherever they are. The bulletin is in every `port.trade` reply, even when the
  player stands in no venue (`crates/tacsim/src/client_sync.rs:2238`).
- **Stored:** one document, `tacsim:market_bulletin:v1`.
- **Bounded by:** 512 rows (`bulletin.rs:41`). The shipped lane authors 79 pairs of port and good. The
  whole `port.trade` reply has a 128 KiB cap (`client_sync.rs:1743`).
- **Left out:** private offers, hidden organizations, lapsed listings and forbidden goods. Players' own
  public listings count.
- **Tested:** `port_trade_emits_daily_market_bulletins_and_cost_basis_after_purchase`
  (`crates/tacsim/tests/domain_economy/coop.rs:3089`).
- **Wrong today:** a row pairs the best price with the quantity at every price (`bulletin.rs:548-561`),
  so one cheap unit prices a port's whole stock. The "daily" rule also fails when an authored ask is
  sold out as the day's bulletin is published: the board is rebuilt on every 5 second tick that day and
  can republish (`bulletin.rs:611`).

Remote prices were not secret before. `+market/list market=<venue>` already showed another port's live
public listings from anywhere (`crates/mush-market/src/api.rs:1933`, `:1865`), and the period did not
change it. So there are two remote views: live in text, and hourly in the graphical planners.

**Cost basis.** A ledger holds a weighted average purchase cost for each vault and good
(`bulletin.rs:156`). The hold and locker rows show it with a source word: purchased, mixed, mined or
unknown.
- **Who:** the hold's rows go only to staff and to those who operate or crew the hull
  (`crates/tacsim/src/port/ship.rs:1726`). A locker's rows go to its owner.
- **Stored:** one document, `tacsim:cost_basis:v1`, rewritten whole on each change
  (`crates/tacsim/src/store.rs:3000`).
- **Bounded by:** 2,048 rows for the whole game. The row updated longest ago is dropped first.
- **Fed by:** a new market hook, `settled_purchase` (`crates/mush-market/src/trade.rs:3594`), which
  counts purchases by a person.
- **Tested:** unit tests of the ledger, and a purchase in the story above.
- **Wrong today:** only a sale into a bid, or an ask that carries a share, lowers a row
  (`crates/tacsim/src/port/proceeds.rs:496`). Burned fuel, eaten provisions, deliveries, locker moves
  and plain personal asks do not. The next purchase is averaged with goods that are gone.

**The locker feed and transfer.** `port.trade` now carries the player's locker at the port they stand
in: capacity, contents, rent, arrears and vault id (`ship.rs:2097`). Clients use the ids to send
`@inv/move` between hold and locker.
- **Bounded by:** 20 t and 40 m³ (`crates/tacsim/src/port/locker.rs:40`), and by the ports' move rule:
  both vaults here, nothing out of a chartered hold, nothing into a hull that is for sale
  (`crates/tacsim/src/port/market.rs:915`). The rule predates the period (`docs/help/exchange.md:117`).
- **Tested:** `coop.rs:3288` and `crates/tacsim/tests/domain_economy/move_policy_48e.rs:120`.
- **Wrong today:** a row's quantity includes goods held as lots, and `@inv/move` moves pooled goods
  only. A design part gets a Store button that is always refused. A locker good that cannot be read is
  shown as absent (`ship.rs:2137`).

**Batch delivery.** `+works/deliver` and `+yard/deliver` take a comma-separated list, or `=all`
(`crates/tacsim/src/port/works.rs:1632`).
- **Who:** the order's requester, or someone who acts for its beneficiary.
- **Bounded by:** 10 goods and 32 part lots in one atomic move (`works.rs:90-92`).
- **Tested:** `in3_order_contract.rs:691` and `yard_in9.rs:1983`, both in
  `crates/tacsim/tests/domain_economy/`.
- **Limit:** only the first 32 lots in a hold are looked at, so parts behind them are not found
  (`works.rs:779`).

**Refit with stores aboard.** `+coop/refit` now accepts provisions as well as propellant, if each fits a
compartment of the target design (`crates/tacsim/src/port/refit.rs:205`). Other cargo still refuses. A
story tests it both ways (`crates/tacsim/tests/domain_world/vehicles.rs:1749`).

**Service markers.** The room's quest marker list also marks a traveler who wants passage (`$`) and a
hand for hire (`#`), below any quest mark (`crates/tacsim/src/quest/panel.rs:459`, `:472`).
- **Bounded by:** the room's ambient map, 8 keys and 2,048 bytes for all modules
  (`crates/mush-core/src/module.rs:5767`). A key that does not fit is dropped whole, so quest marks
  would go too.
- **Tested:** in the terminal's parser. I found no server test of either new marker.
- **Wrong today:** the `#` check omits the test for an existing contract, so a hired hand still reads as
  available (`crates/tacsim/src/detachment/crew/mod.rs:188`).
- **Since 2026-12-23** (CL.14b) all marks are the pushed feed `tacsim.marks`
  (`crates/tacsim/src/marks.rs`). They left the room's ambient map and the quest feed.

**Avatars.** `+avatar/set` saves a look of at most 160 bytes, from six body types, on the character's
`tacsim.avatar` attribute (`crates/tacsim/src/avatar.rs:47`). Its own feed sends up to 48 occupants, and
changes go only to people who can perceive the wearer. Unit tests cover parsing, perception and the cap.
One gap: a player who resets elsewhere and walks back in is still drawn in the old look for those
present (`avatar.rs:562`).

**Boot and link-dead.** The world now ends a staff `@boot` from the engine's own record of connections
(`crates/mush-server/src/world_task/staff_ops.rs:103`). The gateway's reports only settle its books, and
late ones are ignored. A player who was already link-dead is now fully disconnected. The gateway also
reports a booted session that had no connection left (`crates/mush-gateway/src/lib.rs:1722`). Unit tests
and two split-server stories cover it (`crates/mush-gateway/tests/split_halves/two_gateways.rs:702`,
`:838`). The wire format did not change.

**The terminal's feed list.** An SSH session learns which feeds the server publishes when it first
enters `@tui` (`crates/mush-net-ssh/src/server.rs:2855`). The quest, trade and avatar panels depend on
it. The list is read only while the session has none, and I found no test of the hook.

**In summary.**

| What | Where | In play? | Recorded in |
|---|---|---|---|
| Daily bulletin | `port/bulletin.rs:474` | partly: price and quantity do not belong together | nowhere (doc 15c line 315 proposed one, carried by relay) |
| Remote live listings in text | `mush-market/src/api.rs:1933` | working, older than the period | `+market/list` help |
| Cost basis | `port/bulletin.rs:156` | partly: most ways out of a hold are not counted | nowhere |
| Locker feed and transfer | `port/ship.rs:2097` | working for pooled goods, broken for parts | doc 48 EX.1b, EX.4; `help exchange` |
| Batch delivery | `port/works.rs:1632` | working | the verbs' own help; not doc 39 or `help works` |
| Refit with stores | `port/refit.rs:205` | working | doc 20 §4.3 and `help coop`; it reverses lead ruling 8 (§4.2) |
| `$` and `#` markers | `quest/panel.rs:459` | partly: `#` ignores contracts | nowhere |
| Avatars | `avatar.rs` | working, one stale-look gap | nowhere |
| `@boot` ends in the world | `world_task/staff_ops.rs:103` | working | `docs/flaky-tests.md` row 24 only |
| Terminal feed list | `mush-net-ssh/src/server.rs:2855` | working by reading; no test | nowhere |
| `+helm/repair`, `+helm/coolant`, `+tac/decoy` | `space/commands.rs:7320`, `:7390`, `:5132` | partly: in a combat bubble only; a repair is free, and drive and radiator hits can come back | nowhere as a rule (doc 49 notes name the decoy) |
| Rock claims and reserves in the space feeds | `space/commands.rs:1178` | partly: a pulled frame calls a claimed rock open | nowhere |
| Killer in arena replays | `match_/replay.rs:312` | working; old records still read | nowhere |
| Tanks in the ship's own simulator | `match_/ship_sim.rs:2350` | working, in memory only | nowhere |

Paths in the table are under `crates/tacsim/src/` unless they name another crate.

**What a later design should take from this.**
- `port.trade` now holds listings, quotes, ship, hold, locker, berth, simulator and every port's prices.
  Past its cap the whole reply is refused.
- Two rules are written twice: who is for hire, and who wants passage. Each marker has its own copy of
  the board's rule, and both copies already differ from it.

### 3.3 The economy desks and trade planners

At the start of the period the graphical clients had an exchange window and a hold. They now have a desk
for almost every economy verb, on the web and in Unity, and a smaller trade drawer in the terminal. The
server gained little for them: most desks send an ordinary command, read the English reply with regular
expressions, and work out their own advice. This was read in the code at `2f8cec7a2`. Some client
functions were run on the shipped fixtures; no server and no browser was run.

**Size.** The web's economy module went from 479 lines to 64,434 (`web/src/lib/tacsim/economy.ts`), and
its modal file from 4,859 to 37,929 (`web/src/components/TacsimPortModals.svelte`). Unity's panels went
from 1,337 to 29,298 lines (`TacSimEconomyPanels.cs`), beside a new parser file of 54,400
(`TacSimEconomyParsers.cs`). The terminal gained `crates/mush-net-ssh/src/tui/trade_desk.rs`, 1,573
lines. No design doc describes any of it.

**The typed feeds.** Two server feeds carry real data to the desks.
- **`port.trade`** (`crates/tacsim/src/client_sync.rs:59`, schema 2) gives the port, the balance, a page
  of 20 listings, open quotes, the ship with her stowage and voyage, the locker and the berth. New in
  this period: the locker, and the daily bulletin of every port's best prices (`client_sync.rs:2238`).
- **`sky.chart`** (`crates/tacsim/src/port/chart_panel.rs:46`) gives, for each destination the berth
  clears for, the passage time, burn and stores, loaded and empty, from the server's own planner. It is
  older than the period.
- **Held by tests:** one real frame of each is a shared fixture, checked by a server test
  (`crates/tacsim/tests/domain_economy/coop.rs:2974`,
  `crates/tacsim/tests/domain_world/chart.rs:276`).
- **Not carried by any feed the desks use:** the sailing plan, the bay report, works and yard orders,
  jobs, debts, treasury and price history.

**The text path.** Everything in that last list is text.
- The web sends the verb as a normal line and hides it when it is on a client allowlist
  (`web/src/lib/game.svelte.ts:3738`, `web/src/lib/tacsim/chatOffers.ts:439`).
- Replies are claimed by about 40 parser families. Each is open for 6 seconds after its query
  (`web/src/lib/stores/tacsim.svelte.ts:269`).
- Unity keeps the last 64 lines of a tab and clears them on every command (`TacSimHudController.cs:788`,
  `TacSimGameCoordinator.cs:5468`).
- The server cannot tell a hidden query from a typed command. Both stamp the session's last input; feed
  queries do not.

**Sending orders.** A desk sends the same lines a player would type.
- **Batches** go through a dispatcher that sends one line, reads "Queued." and "Done.", stops on a list
  of refusal words, and gives up after 8 seconds (`economy.ts:6716-6756`). Unity has a port of it
  (`TacSimEconomyParsers.cs:330`).
- **Some planners skip it** and send every line at once (`TacsimPortModals.svelte:3071`, `:5977`,
  `:30401`, `:30666`; Unity's autopilot, `TacSimEconomyPanels.cs:20295`).
- **A sailing plan is filed one order at a time.** The server has no verb for a whole plan, and
  `+ship/order` never says "Queued.". A plan refused halfway stays half filed.
- **A typed receipt exists and is not used here.** The server already sends `resolution.outcome` for a
  committed act (`web/src/lib/game.svelte.ts:1700`); the dispatcher reads "Done." instead.

**Client advice.** `economy.ts` exports 623 `build*` functions. They rank routes, price recipes,
forecast buyouts and restate rules.
- 559 of them take only the trade snapshot. Run against the real frame, an altered frame and no frame at
  all, **520 gave the same answer every time**. They are help text written as code.
- Prices, masses, rates and passage times are typed into both clients. Tests pin some against content:
  recipe names and work units, price-history goods, destinations
  (`web/src/lib/tacsim/economy.test.ts:1033`). The route table and the reference prices are not pinned.
- Most of these cards sit in an advisor drawer that starts closed (`TacsimPortModals.svelte:1162`,
  `:12165`).

| What | Where | In play? | Recorded in |
|---|---|---|---|
| Exchange book, buy and sell | web tab `book`, `TacsimPortModals.svelte:1001`; Unity `TacSimEconomyPanels.cs:14`; `port.trade` | working | nowhere (the market itself: doc 48 EX.1a) |
| My listings, bids, lot inspector | `TacsimPortModals.svelte:6087`, `:6453` | working; text | nowhere |
| Price history and depth | `TacsimPortModals.svelte:7567`; `economy.ts:527`, `:758` | working; text | Q-48-18, Q-48-35 for the verb; the chart nowhere |
| Daily bulletin and spreads | `crates/tacsim/src/port/bulletin.rs:1` | working; free and lane-wide | nowhere; doc 15c:315 plans another shape |
| Job board | `TacsimPortModals.svelte:7922`; `TacSimEconomyParsers.cs:519` | working on the web; in Unity a player's pose can plant a card whose button sends a command | nowhere |
| Bay workbench | `TacsimPortModals.svelte:28423`; `economy.ts:5028` | partly: "operational", the server's word for sound, reads as damaged | nowhere |
| Drydock refit card | `TacsimPortModals.svelte:28862`; `economy.ts:4625` | broken with stores aboard: it still demands an empty locker | nowhere |
| Works and yard desks | `TacsimPortModals.svelte:9248` | working; text. Some margins leave out the facility's fee (`economy.ts:27632`) | the fee: Q-39-32; the desk nowhere |
| Sailing plan builder | `TacsimPortModals.svelte:2537`, `:30779` | partly: typing a price limit on a leg throws | the verbs: `docs/help/orders.md`; the desk nowhere |
| Loop autopilot | `economy.ts:20055`, `:4391`; `TacsimPortModals.svelte:3162` | broken: it can file a leg with no lane | nowhere |
| Voyage preflight | `economy.ts:16397`, `:14579` | advisory only, and wrong | contradicts doc 18:2472, one planner |
| Supply top-up on the sailing screen | `web/src/lib/tacsim/trade.ts:2297` | working; uses `sky.chart` | nowhere |
| Hold and locker window | `TacsimPortModals.svelte:33176` | working; typed for the port locker, text for other vaults | nowhere |
| Treasury and custody desks | `TacsimPortModals.svelte:31161` | working; text over `@account` and `@inv` verbs | nowhere |
| Advisor drawer, web and Unity | `TacsimPortModals.svelte:12165`; `TacSimEconomyPanels.cs:18985` | off by default; mostly fixed text | nowhere |
| Terminal trade drawer | `trade_desk.rs`; `port_walk.rs:1149` | partly: arbitrage files only the buy leg; struck orders stay on screen | nowhere |

**Two planners in one window.** This is the clearest case of the pattern.
- **The preflight card** reads a table of round trips typed into the client. For an empty Dray from
  Ceres to Stickney it says "Cleared to Depart" with 24 t in the tank for the round trip, or 12 t one
  way.
- **The server's chart**, in the shipped fixture, asks 50 t one way.
- **The card is wrong the other way too:** it refuses 50 t and 5 crew-days, which is exactly what the
  server asks.
- **The top-up buttons** in the same modal read the chart and are right.

**The autopilot's first offer cannot be flown.** On the shipped real frame its best loop is Ceres to
Aitken Highport and back. It reports "Ready (8 orders)". No lane runs from Luna to Ceres
(`docs/help/trade.md:127`), so the plan would hold at Aitken with alloys aboard. The client ranks pairs
of ports by price and never asks which lanes exist.

**What works well.** The typed parts are sound: the exchange, the locker and the top-up buttons read
server figures. The faults above are all in text parsing, copied figures or untyped sends.

### 3.4 Rules text: the rule cards and the help pages

**Since then (2026-12-22): the cards are gone.** Unit CL.5 wrote what players need into the help pages and
deleted all 510 cards on both clients, with two more of the same kind. Each trade tab has a help link in
their place, and the trade window shows that page in a panel. Unity redraws its Industry tab only when its
data changes. This section keeps the present tense of the survey, and describes the clients at `2f8cec7a2`.
[53b](53b-rule-cards-sorted.md) has the sorting list and the counts.

A rule card is a fixed paragraph in a client that restates a server rule. There were none at the base
commit. There are now 510 in the web client, each with a C# twin in Unity, and no design doc mentions
them. The server's own rules text, the help pages, had one page edited in the same two weeks
(`docs/help/coop.md`).

**What a card is.** A function in `web/src/lib/tacsim/economy.ts` takes the trade snapshot, ignores it
and returns constants.
- 441 are named `build…RulesAdvisor` (`economy.ts:33179` to `:64392`). 69 older ones have other names
  and the same form, starting at `buildHouseMindProvingPlanner` (`economy.ts:27748`). All 510 name
  their parameter with an underscore and never read it.
- A card holds a status label, an advisory note, usually three rule rows, some numbers and booleans, and up
  to three commands. `buildFactionControlWriteRulesAdvisor` (`economy.ts:64392`) is typical.
- About fifty other `build…Advisor` functions do read the trade feed. They are planners, not rule
  cards, and this section leaves them out.

**Where they are shown.** All 510 sit in one place on the web: Trade, then Works & Yard, behind the
"Smelt & Route Advisor" toggle, which is closed by default
(`web/src/components/TacsimPortModals.svelte:9563`, `:12165`). The live refining and corridor planners
come first and the cards follow in one list with no index, search or topic. Cards on combat, minds,
housing, the ledger and storage are all in this trade panel. The SSH client has none.

**What is rendered.** The heading, the status label, the note, three buttons and a badge.
- The badge is the literal `data-tone="ok"`. It says nothing about the player.
- The rule rows are never rendered. The component has no read of `.rules` or `.valueText`. Unity draws
  the label and the note in one line of text (`TacSimEconomyPanels.cs:29088`).
- The labels and notes come to about 200,000 characters. The review measured the unshown part at
  about 83% of what the builders return.

**How the text was produced.** The cards landed as lettered "waves", most of them on 2026-12-20 and
2026-12-21 (`a9135a00f` to `1ff711fd7`, about 29 hours). The text was copied by hand from Rust
constants, content files and module comments, then written again in C#. Where a comment was stale, the
card is wrong. "9 typed families" repeats `crates/tacsim/src/port/families.rs:4`. "35 event kinds" repeats
`arena/ledger.rs:72`, and the enum has 38.

**The buttons.** The 441 newer cards carry 1,323 commands but only 25 distinct ones, all generic:
`+ship` 142 times, `+sortie/plans` 141, `+minds` 139. Most do not show the rule on their card.
- One is not a read. `+relaypair/stock` issues the lunar foundry's eight blanks once
  (`crates/tacsim/src/relay_foundry.rs:1100`), and the cards offer it as "Relay Stock" or "Foundry Stock".
- The client decides what is a silent read from its own list
  (`web/src/lib/tacsim/chatOffers.ts:439`). For several verbs the reply then shows only on another tab.

**How true they stay.** Most numbers the review checked match the code today. Nothing keeps them so.
- The tests compare a card with the same literals typed again. Three wrong counts are asserted as
  correct on both clients.
- The review merged 33 findings of false or misleading card text, eight of them rated P2. The common
  cause is not a
  typing slip. The author read a neutral crate's default and missed that TacSim overrides it.
- A card cannot follow content, config or world state. Prices, holders of regions and the sky's
  rate all change without a client build.

**The help pages are right where the cards are wrong.** Each row was read in the card, the help and
the code.

| Rule | The card says | The help says | The code |
|---|---|---|---|
| Towing | 2.0x mass, 10 m reach (`economy.ts:55225`) | twice, and three times for the recovery rigs (`docs/help/field.md:256-258`) | 3x profile, 15 m (`surface/tow.rs:112`) |
| Mining ground | needs a live claim (`economy.ts:54513`) | open ground or the commons will do (`docs/help/mining.md:170`) | `surface/act/commands.rs:1718` |
| Claim term | 10 years, 8 a subject (`economy.ts:58607`) | 168 IC days, two an account (`docs/help/mining.md:234-236`) | `surface/tenure.rs:21`, `:37` |

**The help system.** 58 pages in `docs/help`, 554 KB, are loaded at boot and served by
`help <topic>` to anyone who can type it (`crates/mush-server/src/help.rs:30`).
- A contract test holds every verb in them to the command table (`help_commands.rs`, T-45). A few tests
  in tacsim read a page and compare its sentences with the code (`arena/card.rs:2116`,
  `match_/report.rs:4414`). No test covers the numbers in general.
- `help` never lists a verb the player may not use, and its refusal does not confirm that one exists
  (`crates/mush-core/src/commands/info.rs:482`). The cards have no such filter.
- No client can draw a page in a panel. The `commands.list` feed says only whether a topic of that
  name exists (`info.rs:330`).

**What the cards disclose.** No player's data and no live hidden state, because they read nothing. They
do publish four other kinds of thing:
- storage and recovery internals (a word search flags about one note in five);
- staff procedures, such as surface recovery (`economy.ts:41244`);
- the contraband line: uncertified dies and where they fit (`economy.ts:58819`), and that an
  ungoverned core's lifted checks leave evidence "with zero player notice" (`economy.ts:42309`);
- exact audit odds by standing band (`economy.ts:37386`).

**What they cost.** The review measured these.
- Opening the panel blocks the page for about a second and grows it from 670 to 7,693 nodes. Each
  trade update then takes 116 ms, against 32 to 37 ms with it closed. This was in a test DOM with no
  layout.
- The static functions are 1.35 MB of `economy.ts`'s 2.79 MB.
- Unity rebuilds the whole tab, cards included, on every line of text except room speech that arrives
  while the tab is
  open (`TacSimEconomyPanels.cs:11249`, `:14990`). The frame cost was not measured.

| What | Where | In play? | Recorded in |
|---|---|---|---|
| Rule cards, web | `economy.ts:27748`, `:33179`; `TacsimPortModals.svelte:12165` | advisory only; closed by default; some false | nowhere |
| Rule cards, Unity | `TacSimEconomyParsers.cs`, `TacSimEconomyPanels.cs:18985` | advisory only; the same text, the same errors | nowhere |
| Rule rows, numbers and booleans | inside each builder | never rendered; read by tests only | nowhere |
| Card buttons | `TacsimPortModals.svelte:997` | partly: all real verbs, mostly off the subject | doc 43 TS.7 covers that the verb exists |
| `+relaypair/stock` as a check | `economy.ts:44363` and five more | broken: it is a write | nowhere |
| Card tests | `economy.test.ts` (14,657 lines); 325 Unity wave test files | working, but they compare the client with itself | nowhere |
| Help pages | `docs/help/*.md`, `help.rs:30` | working | doc 16c T-45 |
| Numbers in the help | a few page tests | partly: most are unguarded | doc 16c T-91, Q54 (deferred) |

### 3.5 The space cockpit

At the base commit the clients had a mount readout and a few unguarded buttons or keys for space.
Now the web, Unity and the terminal each have a guarded fire control panel, helm controls and a
docking aid over the same three feeds, and the web and Unity have a mining collar panel. The server
gained three player verbs and new feed fields. The space tick and the custody code did not change:
within `crates/tacsim/src/space` only `bubble.rs` and `commands.rs` did.

**The three feeds.**
- `space.holotank` lists contacts and torpedoes. `space.cockpit` carries own-ship state.
  `space.docking` carries the collar session. Each is pushed to the crew after a command and on the
  space tick, and the first two can be pulled (`crates/tacsim/src/space/commands.rs:840-886`).
- Two hand-written builders make `space.cockpit`:
  - `cockpit_feed`, inside a combat bubble (`crates/tacsim/src/space/bubble.rs:3387`);
  - the Tier-1 builder, for docked, corridor, free-flight and cluster hulls
    (`crates/tacsim/src/space/commands.rs:1072`).
- New in both: `propellant_kg`, `crits`, `decoys_remaining`, `active_decoy_ms`, `disabled` and
  `hull_status`.
- Tier 1 writes three constants whatever the hull's state: `pdc_mode` is `AUTO`, `emcon` is `STD` and
  `crits` is empty (`crates/tacsim/src/space/commands.rs:1425-1427`). A hull with a damaged drive
  lists no damaged subsystem until a bubble opens, though its hull percentage does fall.
- **No field names the mode a ship is in.** Web and Unity infer a bubble from the `fire` block or a
  contact that is not a rock (`web/src/components/TacsimSceneDeck.svelte:1537`,
  `unity/Assets/_TacSim/Scripts/Runtime/Space/SpaceFlightController.cs:172`). The web learns free
  flight, guidance and its own seat from English lines
  (`web/src/lib/stores/tacsim.svelte.ts:1749-1770`).

**Fire control.**
- All three clients draw the mount rows, the lock and the heat state from the `fire` block that doc 49
  unit CC.9 built. They send ordinary `+tac` commands.
- Advice (when to switch a laser, cut thrust, change emission posture or close) is computed in the
  client, twice: `web/src/lib/tacsim/space-fire.ts` (5,682 lines) and Unity's
  `TacSimSpaceCombatTactics.cs` (1,958 lines). The terminal has a smaller third copy in
  `crates/mush-net-ssh/src/tui/space_tactics.rs` (1,374 lines).
- The server allows a shot only at a contact whose relation is hostile
  (`crates/tacsim/src/space/commands.rs:4907-4935`). All three clients now block fire on the rest from
  their fire
  panels. One Unity overview row still offers it (B-464).
- **What landed is not told.** The kernel raises `TorpedoHit`, `LaserHit` and `RailgunHit`, and they go
  to the black box (`crates/tacsim/src/space/custody.rs:1177`). No line or feed row carries them to the
  crew. The web's tally reads English lines, so it counts shots but not hits.

**Helm.**
- Web and Unity have thrust, attitude, burn, guidance, posture, tow and seat controls. The terminal has
  keys for a smaller set: cut thrust, prograde and retrograde, decouple, and posture.
- Two groups of buttons do not do what they say inside a bubble:
  - `INTERCEPT` and `MATCH` send `+helm/guidance`, which the server accepts only in free flight
    (`crates/tacsim/src/space/commands.rs:2268-2281`). Web and Unity offer them on a ship lock, which
    exists only in a bubble.
  - The sprint, brake and evade buttons send fixed axes such as `+helm/thrust 500,1000,0,0`. Those are
    bubble axes, not the ship's
    (`unity/Assets/_TacSim/Scripts/Runtime/Space/TacSimSpaceCombatTactics.cs:118`,
    `web/src/lib/tacsim/space-fire.ts:2216`). A bare `+helm/thrust <permille>` does follow the nose.

**Underway engineering.** Three verbs expose kernel commands that already existed. All need a bubble.

| Verb | Effect | Cost | Seat channel |
|---|---|---|---|
| `+helm/repair [<radiator\|drive\|pdc\|sensor>]` | clears one crit at once; `pdc` restores every rotary | none | `damage_control` |
| `+helm/coolant` | heat falls 450‰ | 250 kg of propellant | `damage_control` or `movement` |
| `+tac/decoy` | 15 s; spoofs one torpedo at this hull | one canister of 4 to 8 | `fire` or `sensors` |

- A ship mind already vents coolant by reflex above 650‰ when it fires
  (`crates/tacsim/src/space/applier.rs:731`). It cannot ask for a repair or a decoy.
- A repair lasts in some cases only. A point-defense or sensor crit cleared in a bubble is gone at
  check-in, with no yard bill. A drive or radiator crit can come back on the next hit, because the
  kernel re-reads total internal loss (`crates/tacsim/src/space/bubble.rs:1254-1263`).
- Canisters are not in the record that keeps spent magazines
  (`crates/tacsim/src/space/custody.rs:86-111`), so every check-out refills them.

**Torpedo sides.** Both feeds give each torpedo a relation: the shooter's party as the observer's party
sees it (`crates/tacsim/src/space/bubble.rs:3275`). Clients count inbound and outbound salvos from it.

**Mining telemetry.**
- In a cluster each rock lists its ore families, tenure, holder, expiry, whether it can be contested,
  and reserves by ore. The `mining` block adds zone, drone slots, bloom heat and hold capacity
  (`crates/tacsim/src/space/commands.rs:1178-1325`).
- Frames are built per crew member, because pings and claims differ by viewer. A rock's reserves stay
  hidden until that viewer pings it or the ship is matched to it.
- A **pulled** frame cannot read claims, so it says `open` for a rock a player holds.

**Docking.** The rules did not change. Unity gained buttons for brake, dampeners, assist and abort.
The terminal and the web coach the pilot through the five gates. Each client holds the gate limits as
its own constants.

**The flight stage.**
- Unity draws live contacts, rocks, torpedoes, the mining laser and drones in 3D, and a click sends a
  lock or an approach.
- The web's 3D cruise stage is scenery over the passage's progress, with a flash for each shot line
  (`web/src/lib/tacsim/stage3d.ts:4511`, `:5779`). Its live space picture is the shared pixel holotank
  and canopy, and a holo-tank on the walkable bridge.
- The terminal has the pixel views and a text strip.

| What | Where | In play? | Recorded in |
|---|---|---|---|
| Mount rows, lock, fire orders | `web/src/components/TacsimSceneDeck.svelte:5148`; `crates/mush-net-ssh/src/tui/cockpit_text.rs:337`; Unity `SpaceFireCard` | working, in a bubble | doc 49 CC.9 (Q-49-13) for the feed; the web and Unity panels nowhere |
| Client-side combat advice | `space-fire.ts`; `TacSimSpaceCombatTactics.cs:1326` | advisory only; intercept and match advice always refused | nowhere |
| Maneuver burn buttons | `TacsimSceneDeck.svelte:4841-4865`; `TacSimMissionOverlays.cs:4686-4694` | broken: bubble axes, not the ship's | nowhere |
| Repair, coolant, decoy verbs | `crates/tacsim/src/space/commands.rs:7320`, `:7390`, `:5132` | working in a bubble; no terminal key; web and Unity also offer coolant and decoy outside one | crits and decoys as ideas in doc 35 §6.2 and §6.3; the verbs and their costs nowhere |
| Torpedo sides | `bubble.rs:3275` | working | nowhere |
| Hull state at Tier 1 | `commands.rs:1411-1432` | partly: crits, posture and point-defense mode are constants | nowhere |
| Rock telemetry | `commands.rs:1178-1295` | working when pushed; a pulled frame misreports tenure | nowhere |
| Mining collar panel, web | `space-fire.ts:1304`; `TacsimSceneDeck.svelte:2802` | broken at one step: it vanishes on arrival, before a match can pass, so the pilot types `+helm/match` | nowhere |
| Mining collar panel, Unity | `TacSimMissionOverlays.cs:3327` | working for a selected rock | nowhere |
| Mining keys, terminal | `crates/mush-net-ssh/src/tui/pixel.rs:2093-2115` | broken: `h` and `y` need a lock a cluster never sends | nowhere |
| Docking game | `crates/tacsim/src/space/docking.rs:235`; `DockingKinematics60Hz.cs`; `pixel.rs:2198` | working; the web's time-left readout stays at 60.0 s | doc 35 D-35-14 and §8.3, which disagree on the gates |
| Customs banner, web | `space-fire.ts:2484-2505` | broken: hidden while not cleared, kept after clearance | nowhere |
| Breaking off (Q-50-62) | `crates/tacsim/src/space/tick.rs:632` | working on the server; no feed or panel shows the distance or the time | doc 50 Q-50-62, OP.6 |

### 3.6 The ground and arena tactical layer

The arena server did not change much in these two weeks. The change is on the clients. Web, Unity and
the SSH terminal each grew a tactical layer that reads one `arena.cockpit` frame and turns it into
advice, guards, one-click orders and a replay theater. None of this has authority. The server still
decides every order.

**Advice is computed three times.** `web/src/lib/tacsim/groundCombatTactics.ts` (3,091 lines, 63
exported functions), `unity/Assets/_TacSim/Scripts/Runtime/Arena/TacSimGroundCombatTactics.cs` (1,554
lines) and `crates/mush-net-ssh/src/tui/ground_tactics.rs` (1,485 lines) are hand-written twins. Each
reads only the pilot's own frame and the held ground, so the observer rule of doc 16 section 1 holds.
They compute mount fit by range band, ammunition percent and low or dry flags, a heat projection, a
heat-trimmed volley, an armor advisory, a locked-target dossier, objective range and bearing, force
balance and alerts. No test ties the three together. The simulator lobby chassis dossiers are copied by
hand from unit content (`ground_tactics.rs:1183`).

**Ammunition, heat and power estimates.**
- Ammunition: a mount is dry when `rounds_max > 0 && rounds <= 0`, low at 20 percent or less
  (`groundCombatTactics.ts:612`). A dry or unready mount is left out of the volley plan (`:1421`).
- Heat: the client refuses a shot when `heat + heat_per_shot > max`. That is the server's rule
  (`crates/tacsim/src/arena/heat.rs:138`, doc 49 CC.3, Q-49-28), so this estimate agrees with the server
  (`groundCombatTactics.ts:695`).
- Power: any state other than online disables steering and fire. The web has `isGroundPowerNotOnline`
  (`:3088`) and the terminal has `is_ground_power_not_online` (`ground_tactics.rs:30`).

**Relation gates.** All three clients disable fire, lock and volley controls when the locked contact is
a wreck, friendly or neutral (web `groundCombatTactics.ts:341-370` and `PictureView.svelte:339-366`;
terminal `ground_tactics.rs:194-211` and `pixel.rs:2333-2336`; Unity `OocArenaController.cs:1083-1100`).
An Unknown contact is not blocked. A typed command still reaches the server and is accepted. This
contradicts the server's own ruling, Q-CF-9 (§4.2).

**Gunner visor and cockpit.** `PictureView.svelte` draws a visor over the locally rendered picture: own
vitals, armor by quadrant, rangefinder with clock bearing, objective pill, hit marker, impact callout
and canopy status lights. `CockpitScreen.svelte` has 63 `app.helm(` call sites, so its buttons send
orders at once, and it also passes the tally, cover and force balance to the visor.

**Orders and squad.** Squad buttons send `ORDER ALL <objective>` using the frame's
`detachment.all_order_prefill` (`groundCombatTactics.ts:488`, `CockpitScreen.svelte:522`). Y and Shift+N
send the frame's wilco and negative commands on web, Unity (`OocArenaController.cs:1148-1190`) and the
terminal. The terminal adds K, A and S presets for evade, ambush and assault.

**Replay and killer credit.** A destroyed row is now `[t_ms, unit, by]` with `by` the killer's roster
index or null (`crates/tacsim/src/match_/replay.rs:553-561, 739-748`). `record_version` stayed 1. Web
(`replay.ts:946-957`) and Unity (`TacSimArenaReplayModel.cs:712`) credit that index. The terminal still
infers kills from hit timing (`tui/replay.rs:528-540`).

| What | Where | In play? | Recorded in |
|---|---|---|---|
| Advice evaluators, three copies | `groundCombatTactics.ts`, `TacSimGroundCombatTactics.cs`, `ground_tactics.rs` | working, advisory only | nowhere |
| Heat and ammunition estimates | `groundCombatTactics.ts:612,695` | working | doc 49 CC.3 (Q-49-28) for the heat rule only |
| Relation gates on fire and lock | `PictureView.svelte:364`, `pixel.rs:2336`, `OocArenaController.cs:1095` | working as coded, contradicts the server | contradicts doc 32 Q-CF-9 |
| Gunner visor | `PictureView.svelte:376-440` | working, display only | nowhere (doc 21 G.12 names the keys, not the visor) |
| One-click orders | `CockpitScreen.svelte:522-575` | partly: Lock Nearest, Rescan and Scan Unid ask for things the server refuses or cannot do | contradicts the header at `CockpitScreen.svelte:22-27` |
| Wreck debrief and Watch Replay | `CockpitScreen.svelte:1390-1405` | broken: the button shows only while the server says `Match 12 is still running.` | nowhere |
| Replay theater controls, scorecard | `ReplayScreen.svelte`, `replay.ts`, `TacSimReplayControlsHud.cs` | working on web and Unity; partly in the terminal | doc 16 I.2 for the first five keys only |
| Killer credit in the replay document | `match_/replay.rs:553` | working on web and Unity; the terminal ignores it | nowhere |
| Live observer | `match_/observer.rs:1`, `ReplayScreen.svelte:325` | staff only | doc 16 section 5 |
| Unity arena overlays and hotkeys | `OocArenaController.cs:1083,1773,3870` | partly: keys 1-4 also press action bar slots; hold ring uses a client default letter | nowhere |
| Unity surface rig second row | `TacSimMissionOverlays.cs:6255`, `TacSimGameCoordinator.cs:5164` | broken: the new `surface:` tokens never reach the resolver | nowhere |
| Terminal hotkeys K, A, S, l, F, m, z | `pixel.rs:2333-2470` | working | nowhere |

**Surface work.** The Unity rig strip added seven buttons (quiet sounding, plan, post, tow, load,
pickup, scrap). `ResolveSurfaceCommand` (`TacSimGameCoordinator.cs:3047`) can translate them, but the
gate at `:5164` calls it only for the older tokens. The new ones go to the server as the literal text
`surface:tow`.

### 3.7 The people desks, the shell and the text fence

Between 2026-12-16 and 2026-12-21 all three graphical clients gained desks for the parts of the game
that are not trade: factions, law, party, quarters, travel, scenes and intel. The desks added no server
verbs and no feeds. The avatar customizer, in the table below, is the exception: it came with the `+avatar`
verb and the `tacsim.avatar` feed. They send ordinary commands and read the English replies, so the
wording of server
messages is now an interface between the server and three clients.

**How a desk works.**
- Opening a tab sends its read verbs as `Line` commands. The web calls this `#dispatchUiQuery`
  (`web/src/lib/stores/tacsim.svelte.ts:1007`). The terminal calls it `submit_ui_command`
  (`crates/mush-net-ssh/src/tui/app.rs:9477`).
- Web and Unity classify each outgoing command into parser families. A family may read system lines for
  6 seconds (`tacsim.svelte.ts:269`, `:279`;
  `unity/Assets/_TacSim/Scripts/Runtime/Core/TacSimGameCoordinator.cs:1245`, `:1263`). The web has 42
  families, Unity has 16.
- The terminal has no families. It copies system lines into the desk's own log. It hides replies from
  the scrollback for 2.2 seconds, except lines with certain urgent words (`app.rs:3129`).
- Nine parser modules serve these desks on the web (4,865 lines) and nine in Unity (5,062 lines). No
  test on the Rust side fails when a sentence they read is reworded.

**A silent query is player input.** The server counts every `Line` as input
(`crates/mush-core/src/engine.rs:4006`). Two things follow:
- WHO reads idle time from the same stamp (`crates/mush-core/src/commands/info.rs:78`), so opening a
  desk makes a player look active.
- The `+field/void` offer closes at the leader's next command
  (`crates/tacsim/src/field/standing.rs:478`). Opening the web Squad desk sends `+party`
  (`tacsim.svelte.ts:2143`), and that desk holds the void button. Web and Unity guard only the field
  refresh (`tacsim.svelte.ts:2150`; `TacSimSceneAndIntelModal.cs:1294`).

**What exists.** Unity paths below are under `unity/Assets/_TacSim/Scripts/Runtime/`.

| What | Where | In play? | Recorded in |
|---|---|---|---|
| World Affairs desk: factions, clocks, territory, chronicle, record and tickets, scenes, intel, site proposals | web `web/src/components/TacsimWorldModal.svelte:42`; terminal F12 `crates/mush-net-ssh/src/tui/world_desk.rs:78`; Unity `[L]` `UI/TacSimSceneAndIntelModal.cs:12` | partly: reads work; web Accept on a haul only previews (`web/src/lib/tacsim/worldAffairs.ts:177`); the web end-user confirm step rarely appears (`tacsim.svelte.ts:463`) | nowhere |
| Squad and Captain's Log desk: party, hull log, law, notes, quarters, relay, travel, seats, orders, field | web `web/src/components/TacsimSquadModal.svelte:79`; terminal Ctrl+B `crates/mush-net-ssh/src/tui/squad_desk.rs:85`; Unity `[O]` `UI/TacSimSocialAndMailModal.cs:11` | partly: four terminal rows are always refused (`+hull/box`, `+tv/bay`, both intercept rows) | nowhere |
| Quarters | same desks | partly: Unity always acts on the first lease (`UI/TacSimSocialAndMailModal.cs:1533`) | verb only; the desk nowhere |
| Mail | web mail panel (older); terminal screen 3 (older); Unity mail tab | working; Unity READ and DEL follow the server's folder, not the one shown (`UI/TacSimSocialAndMailModal.cs:755`) | `docs/help/mail.md`; Unity nowhere |
| Offer chips | `web/src/lib/tacsim/chatOffers.ts:51`; `crates/mush-net-ssh/src/tui/chat_offers.rs:60`; `UI/TacSimHudController.cs:3859` | working; the trust rule is partial | nowhere; against D-I-21 |
| Quest panel and overhead markers `!`, `?`, `$`, `#` | `crates/tacsim/src/quest/panel.rs:372` | working; `$` and `#` hide the web's next-step chip (`web/src/components/RoomBand.svelte:278`) | verbs in `docs/help/quests.md`; the feed and markers nowhere |
| Avatar customizer `+avatar` | `crates/tacsim/src/avatar.rs:41`; `web/src/components/TacsimAvatarModal.svelte:36`; terminal Ctrl+F `crates/mush-net-ssh/src/tui/avatar_modal.rs:322` | working; a look picked at Unity login is wiped by the first frame (`Core/TacSimGameCoordinator.cs:6759`) | nowhere |
| 1 to 8 action bar, five stances | `web/src/components/ContextActionBar.svelte:103`; `crates/mush-net-ssh/src/tui/action_bar.rs:17`; `UI/TacSimHudController.cs:6212` | working (older than this window) | nowhere; the web bar is against D-I-18 |
| Server-initiated requests | `crates/mush-core/src/module.rs:6497` | working, for scenes only: consent (`crates/mush-scenes/src/commands.rs:595`) and the turn nudge (`:866`) | interface plan I10, D-I-21 |

**The desks on each client.**
- **Web.** Most buttons submit at once. A few ask for a second click: paying a fine, withdrawing a proposal,
  leaving or ending a scene, clearing intel, leaving or disbanding a party, moving out, locking a muster
  roster and opening fire. World and Squad render in their own branch of the modal switch, so
  they never show the strip of recent server lines (`web/src/components/TacsimPortModals.svelte:5347`,
  strip at `:34067`). A refusal goes to the scrollback behind the desk.
- **Terminal.** A desk is a fixed table of rows: a label, a command, and flags for prefill and confirm
  (`world_desk.rs:92`). Enter prefills, arms, or runs the row.
- **Unity.** Tabs, typed inputs and buttons. The scene and intel desk holds its automatic field refresh
  while a void offer is open.

**Quests.**
- The server computes the panel from typed state and sends ready-made commands. Only this panel
  and the avatar customizer read a structured feed here.
- Two markers are not quests: `$` for an NPC who wants passage and `#` for crew for hire. They travel in
  the quest list with an empty quest key (`panel.rs:459`).
- The server hides five optional Ceres quests from markers and offer lists until the pilot finishes
  early guided steps (`panel.rs:343`). Typed `+quest/offer` still works.
- Unity sends `+quest/check` by itself when the player reaches a checkpoint room
  (`UI/TacSimQuestJournal.cs:2018`). The other clients wait for the player.

**Avatars.**
- One attribute holds a compact text form, capped at 160 bytes. Six player archetypes exist. A room
  frame carries at most 48 looks (`avatar.rs:47`, `:50`).
- Limits and defaults are written by hand in Rust, TypeScript and C#. No shared fixture was found.
  **Since 2026-12-23** (CL.14a) `web/src/lib/fixtures/looks.json` is that fixture, and the tests of the
  server and of all three clients read it.
- The frame respects DARK and perception (`avatar.rs:392`).

**The text fence.** Player-written text reaches a client as ordinary system lines: mail bodies, recaps,
notes, party names, ticket comments, orders. Clients turn some system lines into command buttons, so
they must tell the two apart.
- NPC speech may create a chip only with a signed token. Player speech may create none
  (`tacsim.svelte.ts:1197`).
- System lines may create unsigned chips, including `+core/accept #n=go`, which skips the server's price
  preview (`chatOffers.ts:232`).
- Web and Unity recognize the mail header and drop lines until the next `----`
  (`tacsim.svelte.ts:1227`). A letter whose body holds a line of exactly `----` ends the fence early.
  The web also fences recaps, notes, party, tickets and intel, but not `+orders` text.
- The terminal looks for a mail or recap header inside one event (`chat_offers.rs:60`). The server sends
  mail one line per event (`crates/mush-mail/src/cmds.rs:474`), so that fence never sees a body line.
  The review reproduced a planted purchase chip. It needs a real standing offer made to the victim, and
  the terminal asks for a second press.
- The wire already has a place for the answer. Every text span carries an optional semantic tag
  (`crates/mush-proto/src/text.rs:130`). Mail bodies are sent as plain information lines, and the web
  flattens each line to plain text before parsing (`web/src/lib/game.svelte.ts:762`).

**Hotkeys and the modal stack.**
- The terminal has no modal stack. `has_modal_overlay` is a list kept by hand (`app.rs:1307`), and
  global keys are matched before the open desk sees them (`app.rs:4007`).
- F12 opens World Affairs in the terminal and the bug reporter in Unity (`UI/TacSimHudController.cs:4926`).
- Unity's typing guard is a list of 19 sources (`UI/TacSimHudController.cs:184`). Its input module is
  the Unity default (`:1597`), so by reading, Enter or Space presses the last clicked button again.
- On the web, a bare digit 1 to 8 fires an action slot and, by reading, takes the digit from the screen
  switch (`ContextActionBar.svelte:103`).

**Extension cost today.** A new read on a desk costs a parser in TypeScript, another in C#, a row in the
terminal table, and an entry in two family maps. A new structured feed costs one Rust query handler and
up to three decoders, and it never stamps idle.

### 3.8 The terminal client

The SSH client gained most of its new surface in one commit and one repair commit: `651dfc231`
(2026-12-18, titled "achieve Kitty/TUI feature parity with Waves A-LW") and `07e3355e7` (2026-12-19).
Together with two small fixes they changed 24 files under `crates/mush-net-ssh` and `crates/mush-pixel`,
13,589 lines added. No design document or help page for the terminal changed in the period. This section
comes from reading the code. Nothing was run.

Paths below are under `crates/mush-net-ssh/src/tui/` unless they say otherwise.

**What did not move.**
- The picture engine is as doc 21 left it: rendered in the gateway half from the held feeds, one frame,
  kitty then sixel then text. No new picture kind was added. There are eight (`pixel.rs:208-230`).
- The front door of doc 29 (`crates/mush-sshdoorway`) has no change in the period.
- The 120 column floor of `Q-AB1` holds. `FLOOR_COLS` is 120 (`screen.rs:44`). Below it only one
  sentence and the input box are laid out (`app.rs:8149`, `app.rs:10023`). A desk, the palette or the
  help that is open is still drawn over that sentence.

**The palette acts on the situation.** `Ctrl+K` was a command list. It now also offers entries built
from the held cockpit, space, docking and replay state (`app.rs:7116` onward). There are two kinds:
- `SubmitCommands` entries only fill the input line. This keeps D-I-18: a fight order picked
  in the palette waits for a second Enter (`app.rs:7637-7657`).
- `Local` entries run at once: replay seeking, opening a desk, copying a report.

An entry that names several commands fills only the first. "Silent Running" shows `+helm/emcon ghost ;
+helm/thrust 0` and fills `+helm/emcon ghost`.

**Two desks over text commands.** `F12` opens World Affairs (five tabs) and `Ctrl+B` opens Squad & Ops
(six tabs) (`world_desk.rs:25`, `squad_desk.rs:27`).
- A desk is a fixed table of label plus command. It sends the command as the player and copies the
  printed reply into its own log. No feed was added for them.
- Rows that change something either fill the line or need a second Enter. A test holds that
  (`world_desk.rs:666`).
- Entering a tab sends its read commands at once. For 2.2 seconds the replies are kept out of the
  scrollback, unless a line holds one of 21 listed words or phrases (`app.rs:9477`,
  `chat_offers.rs:862`). Nothing ties a reply to its request.

**The offer bar.** The client reads system lines and NPC speech, finds commands such as
`+passage/accept` and `+market/accept`, and shows up to three as chips (`chat_offers.rs:272`).
- `Ctrl+Y` runs the first. Paid offers need a second press. A boarding, a free passage or a signed quest
  accept goes on one press (`chat_offers.rs:339`, `:397`, `:459`, `:485`).
- NPC speech needs a signed token. A system line does not. The guard against mail looks for a header
  inside one block, but mail is sent one line at a time (`crates/mush-mail/src/cmds.rs:474`), so a mail
  body can plant a chip.

**The tactical layer.** `ground_tactics.rs` and `space_tactics.rs` (2,859 lines with their tests) derive
alerts, a lock dossier, armor quadrants, a heat forecast, torpedo threat and suggested orders from the
frames alone. That keeps D-21-14.
- On the ground `g` sends `FIRE ALL`, or a picked list of `FIRE <mount>` when a full volley would cross
  the heat ceiling. If no hot mount fits under the ceiling and none is heat-free, `g` still sends `FIRE ALL`.
  `G` sends `FIRE ALL` with no heat check. `Tab` cycles live hostiles. `K`, `A` and `S` send
  evade, ambush and assault sets (`pixel.rs:2397-2445`, `:2490`).
- In the canopy and the holo-tank, new keys cover the lock cycle, an all-mounts strike, salvo size,
  point defense, emissions, thrust cut, guidance, match and approach (`pixel.rs:1854`, `:2001`).
- Docking shows the five clamp gates, a time to contact and one coaching line (`space_tactics.rs:1036`).
  The limits are copies of the server's constants. They agree today.

**Trade, quests and looks.**
- The port drawer has a Hold/Locker pane and an Arbitrage pane. Arbitrage files the buy order only
  (`port_walk.rs:7130`).
- The status line under a picture names the tracked quest step (`app.rs:9112`).
- `Ctrl+F` opens the avatar customizer, which saves with `+avatar/set`. The walk picture uses the result
  as tints (`avatar_modal.rs:472`, `app.rs:2785`).

**Parity is a claim about one day.** The commit title is the only place the parity target is written.
"Waves A-LW" is not defined in `docs/`. After `07e3355e7` the web client took 566 more non-merge commits
and Unity 560. The terminal took two, both fixes. The round trip, triangle and autopilot trade planners
(`web/src/lib/tacsim/economy.ts:14644`, `:17402`, `:20055`) have no terminal counterpart, and Content
Studio is not in the terminal.

| What | Where | In play? | Recorded in |
|---|---|---|---|
| Pictures: cockpit, chart, replay, doll | `pixel.rs:208` | working | doc 21 D-21-1..26; interface plan D-I-17 for zoom |
| Canopy, holo-tank, docking pictures | `pixel.rs:1854`, `:2001` | working; the new keys are partly live | doc 35 D-35-14..16; the new keys nowhere |
| Station and ship walk picture, port drawer | `port_walk.rs`, `crates/mush-pixel/src/station_walk.rs` | working | nowhere, but for one zoom note in D-I-17 |
| Situation entries in the palette | `app.rs:7116` | partly: a many-command entry fills one command; the two docking actions need the docking picture showing | D-I-18 covers the fill; the rest nowhere |
| World Affairs desk | `world_desk.rs:78` | working; "Apply for End-User Clearance" only previews the fee | nowhere |
| Squad & Ops desk | `squad_desk.rs:85` | partly: `+hull/box`, `+tv/bay`, `+intercept` and `+intercept/release` are always refused as sent | nowhere |
| Hidden replies to desk reads | `app.rs:9477` | working as a timer; it can hide an unrelated line | nowhere |
| Offer bar | `chat_offers.rs:272` | working; mail can plant a chip, and a quote chip shows the unit price as the total | nowhere |
| Ground tactical layer | `ground_tactics.rs:509`, `pixel.rs:1340` | working; fire keys are silent on a neutral lock | nowhere; contradicts doc 32 Q-CF-9 |
| Space fire and helm keys | `space_tactics.rs:218` | partly: `h` and `y` never act on a rock; the emissions key can only ask for COMBAT outside a bubble | nowhere |
| Docking coach | `space_tactics.rs:1036` | advisory only | gates in doc 35 D-35-14; the coach nowhere |
| Replay jumps, scorecard, copied report | `app.rs:4476`, `replay.rs:501` | partly: jumps work, zoom does not reach the picture, kills are guessed | playback in doc 21 G.8; the rest nowhere |
| Simulator setup keys | `port_walk.rs:6744` | working; the replay key opens the oldest match and a blue win reads Red | nowhere |
| Hold/Locker and Arbitrage panes | `trade_desk.rs:653` | partly: buys, does not depart or sell | nowhere |
| Quarry pipeline line, ore colors | `trade_desk.rs:1195`, `:1228` | advisory only; the color can name the wrong reading | nowhere |
| Avatar customizer | `avatar_modal.rs:322` | working by reading | nowhere |
| Mouse (`/mouse on`) | `app.rs:5737`, `:9682` | off by default; a click in a fight picture locked the client's pick, not the thing clicked (mended: B-357) | nowhere; D-21-13 says "mouse later" |
| Feed list from the server for SSH | `crates/mush-net-ssh/src/server.rs:2855` | working; read once, so a hot restart leaves it old | nowhere |

**Shape of the code.** `app.rs` is 21,869 lines and `port_walk.rs` 18,543, tests included. There is no
modal stack: each new modal is checked by name in `has_modal_overlay`, the key handler and both draw
paths (`app.rs:1307`, `:4111`, `:8909`, `:10066`). Key bindings live in per-picture lists, the app's
globals, each modal and hand-written help. The two desk files are close copies.

**Extension cost today.**
- **A desk row** is one table entry. The verb and switch are checked against the registry by the
  client-verb contract (`crates/mush-contract-tests/tests/engine_contracts/client_verbs.rs`). Its
  arguments are not, which is how four refused rows shipped.
- **A new modal** means edits in about five places in `app.rs`.
- **A tactical rule** is written three times: here, in the web's TypeScript and in Unity's C#.

### 3.9 Content Studio on the web

The studio began the period as four form editors over the shipped packs. In three days, 18 to 20
December, it became an eight-tab workbench: `web/src/lib/content` went from 6 modules and 2,277 lines to
72 modules and 100,454 lines, tests apart. It edits real files almost everywhere. Its judgments, by
contrast, are mostly browser code that the game never runs, and [doc 34](34-content-studio.md) was not
touched.

**One staged workspace.** Every editor writes to one set of staged files
(`web/src/lib/content/workspace-pr.ts:446`). It has undo, revert, snapshots and an autosave in the
browser's local storage (`web/src/components/ContentStudio.svelte:526-548`). Nothing is kept on the
server, so two staff members cannot see each other's drafts.

**Check is the server's word, with one gap.** `validate_and_sign`
(`crates/tacsim/src/content_studio.rs:3074`) runs the pack parser, the digest and, for most kinds, the
game's own loader. It does not call the atlas validator that `@atlas/pack apply` calls
(`crates/mush-atlas/src/commands.rs:520-536`), and the atlas applier's own check looks only at exits
(`crates/mush-atlas/src/apply.rs:269-290`). A bad room or item can pass Check and stop the apply part
way. Check takes one document at a time, against the shipped or published copies of the rest.

**Publish has four outcomes, and three of the four messages say "hot-reloaded".**

- Station, cast, crew, passenger, quest, lane, relay and arena packs apply to the running world and last
  through a restart. An arena still keeps the definition its match center holds.
- Rules packs replace the running catalog in memory (`crates/tacsim/src/store.rs:1987`). Nothing is
  written to the store, so a restart drops them, though the message says units "bind after restart"
  (`content_studio.rs:3864`).
- Tables without a manifest go into a map that only the studio reads (`content_studio.rs:3668`). The
  goods table is the fourth case: it does reload, until a restart. Raiders, relay service, workshop
  tariff, tools and
  minds report "Hot-reloaded" and change nothing in play.

**The way to the repository.** A staff member downloads files, or an offline bundle with git commands. A
pull request coordinator also exists on the web gateway (`crates/mush-net-web/src/content_pr.rs`). It
needs a checkout, a shared token of at least 32 bytes, and a config flag before it will push
(`content_pr.rs:931`, `config.rs:129-132`). The flag defaults to off, and no file under `deploy/` sets
any of the three. Saved files are written by the browser's JSON printer, which rewrites the whole file:
the lane goes from 3,438 lines to 22,545.

**The editors.**

| What | Where | In play? | Recorded in |
|---|---|---|---|
| People, crew, passengers, lore | `NpcStudio.svelte` | working; crew duties lack Technician (`npc-editor.ts:9`) | doc 34 §3.1 |
| Quests, all 12 objective kinds | `QuestStudio.svelte` | working | doc 34 §3.2, which lists 8 |
| Station rooms, exits, features, port rooms | `StationLayoutStudio.svelte` | partly: opening the tab can discard staged cast and lane edits (`:346`) | nowhere; doc 34:17 leaves layout to room drafts |
| Units and ships | `ShipUnitStudio.svelte` | partly: a second editor beside the Unit Designer (one since CS.10a, §7.1); its healer damages terrain vehicles | nowhere; doc 34:14 names one owner |
| Component packs, goods, tools, cab templates, tariff | `CatalogStudio.svelte` | working for files; live for packs and goods only | doc 34 §3.3, in part |
| Corridor: ports, vendors, routes, industry | `CorridorStudio.svelte` | working by hand; bid tools drop `refresh` fields | doc 34 §3.4 |
| Outer bodies, region backgrounds | `OuterBodiesStudio.svelte`, `RegionBiomePanel` | working | nowhere |
| Relay service, conduct, scenarios, raiders, pickets | `RelayServiceAndConductStudio.svelte`, `EncounterStudio.svelte` | files only; Publish has no effect in play | nowhere; doc 34:23 rules the first three hand-edited |
| Arenas | `ArenaStudio.svelte` (`MapEditorStudio.svelte` since CS.10a) | partly: a live definition does not change | nowhere; doc 34:13 gives arenas to the Terrain and Arena Studio |
| House minds: envelope, manifest, script | `MindEnvelopeStudio.svelte` | broken: an edited envelope cannot pass Check with its manifest | nowhere; doc 34:15 gives minds to the Mind Workshop |
| Looks, dolls, sprite sheets | `LookStudio.svelte` | working; no shipped look has a sprite sheet | nowhere |
| Pull request coordinator | `content_pr.rs` | off by default | nowhere |

**The judgment layer is advice.** There are graded audits for some thirty kinds of file, "release gates"
for units, stations and casts, a duel simulator, a voyage simulator, a dialogue probe, walkability and
evacuation maps, balance matrices and a release dossier. No grade blocks a pull request: the drawer
blocks only on refused files, unsigned files and six packaging gates
(`web/src/lib/content/pr-readiness.ts:204-552`). The grades also disagree with the game. Run over
shipped content, they call the lane 59 and not ready, and four of six cast packs not ready. The duel
simulator never reads the packs and fills unknown parts with invented figures
(`combat-duel-sim.ts:199-218`).

**Healers rewrite authored content.** "Heal All Packs" and "Heal & Prepare PR" run about thirty of them
(`workspace-quality-rollup.ts:1275`, `:1701`). Some fix facts a loader would refuse. Others change
design: they add routes to the lane, raise payload ceilings on five terrain vehicles and give them
spacecraft drives, drop shared lore tags from the casts, and invent speech styles. The corridor healer's
new routes are ones the loader refuses.

Since this survey, the healers of the corridor, storefront, charter, cast, industry, supply chain and region
packs were withdrawn on both clients. So were the full heals of the goods, hardware, look, arena, relay network,
tariff, cab, resource and tool packs, the release graph's heal, and the buttons that wrote cast dialogue, evened
hit weights and raised heat figures. The healers of units, hulls,
sensors, encounters, mind scripts, the relay service, the proving conduct and outer bodies were rewritten, and
now change only what the loader refuses, or a pin that is out of date. So do the single repairs of arenas,
hardware, tools and resource codes. A name that the loader does not know stays as written. Heal All mends quests, resolution tables,
rounds, cores, plants, sensors, hull recipes, encounters, the relay service, the proving conduct and outer
bodies. The web shows each change and asks, and one Undo takes them all back. The healers of guns, ship fits and
space mounts put a stock name or stock figures in place of an unknown one, and that of units moves a part whose
section it does not know. So Heal All leaves these four out.
A web test runs every healer that a button calls over every shipped file
(`web/src/lib/content/healers.test.ts`), and over a list of legal but unusual values and misspelled names. Heal
All finds no change, and no single heal does, but for the pin sync, which moves a pin of one old version.
The two station buttons that wrote room prose are withdrawn. The full station heal and the prose button cut a
text that is over the server's limit. An empty or a short description and a banned word, which the server only
warns of, are left to the author. The full heal also drops a blank detail keyword. No repair adds a room. The
studio says when a station has no room, and the author adds one with Add Room. A room that the port names and the
station lacks has its own button, which adds it under the id that the port names. The full heal still puts a stock value where the server refuses what is written: the kind, access, floor
or size of a room, the names of an exit that has none, and the room of a counter whose room is gone.
Each repair of one pack in a panel of the web shows its changes first, and the author accepts them. So do the
buttons that act on the advice of an audit, such as those that balance an arena, tune a unit or link a bypass
corridor. In Unity a repair button lists its changes before a press applies them. Five buttons for the whole
workspace still apply at once, and so do the tools that draw or size something.
[Doc 34](34-content-studio.md) names them.
No score of the studio shows a letter or says that content is ready, on either client. A panel, a summary and a
copied report give a percentage and counts. A test on each client searches the sources of the studio for a letter
and for a "ready" (`browser-score-advice.test.ts`, `TacSimBrowserScoreAdviceTests.cs`).

**The wizards.** Twelve wizards build a new draft, and clone and batch tools copy or change many. A Rust
test loads the output of some of them (`content_studio.rs:6454`), offline.

| Wizard | In play? |
|---|---|
| Unit, component, look | working |
| Station, with its region | partly: passes the offline loader test, but Publish fails on the `lift` exit that the default two decks get (B-016) |
| Cast | partly: accepted for a version 1 station, refused for Ceres and Stickney, now at version 4 |
| Quest | broken with its defaults: the starting detail is not in the room |
| Arena | broken: passes Check, then names ground nobody generated (`studio-wizards.ts:1921`) |
| Corridor, encounter, region, mind | broken: always refused |
| Storefront | broken: its item has a `tags` field the atlas record refuses (`storefront-bundle.ts:148`) |

The wizard's own preview grades every one of these 99 or 100 and "ready".

Since this survey, cut CS.6 mended ten of the twelve. A Rust test now runs the service's Check and
Publish on what each writes. The mind wizard's manifest pins the two files that it goes with, so it is
published last (CS.8). The corridor and encounter wizards are hidden, and the preview calls its grade
advice.

**What a staff member can finish today.** Change a person, a quest, a price, a part, a tool, a station's
prose or a look, press Check, and download a file the game loads. Try people, quests and prices in the
running world first. Create a unit, part, look or one-deck station as files.

**What they cannot.** Create a lane, region, raider party, mind or storefront. See a raider, relay or
tool change live. Add any new pack without a developer adding its line of Rust. Trust "ready". Get a
small diff. Share a draft.

**What doc 34 still gets right.** One closed wire family, the staff gate, live apply for world packs,
version history files, locked and code-bound entries, relocation and drafting with a language model all
stand as written.

**What it contradicts.** Publish neither raises the version nor writes the two store rows it names
(D-34-2). The defaults of the wizards make new packs (D-34-5). Hand-edited tables and station layout are
now edited here. Crew duties are four, not three (D-34-4).

**What it omits.** The workspace, the coordinator, the wizards, clone and batch tools, every audit,
grade, healer and simulator, the look, arena, unit, mind and encounter editors, and the second copy of
the studio in Unity.

### 3.10 Content Studio: the server half and the pull request coordinator

In two weeks Content Studio became the editor for almost every content file, with an audit of the
whole project and a route from the browser into the source repository. The game half runs in the world
process. The repository half runs in the web listener, which in the split deployment is the public
gateway. The two halves share no login.

**The document registry.** `shipped_docs()` is a compiled-in table of every document the studio can
open (`crates/tacsim/src/content_studio.rs:175`).
- It holds 143 documents. At the base commit it held 58.
- Of these, 100 are signed packs. The other 43 are tables, looks, mind files and scripts with no
  manifest.
- New in the period: units, space mounts and fits, industry, 15 regions, relay compounds, arenas,
  house minds, raiders, scenarios, conduct, the relay service, the picket cast and the unit looks.
- A pack made in the studio and published live is not listed. The catalog walks the compiled table
  only (`:1269-1291`).

**The operations.** There are five: catalog, read, check, publish and assist (`:113-158`).
- Every one needs the `SIM_ADMIN` power or the Royalty role (`crates/tacsim/src/commands.rs:741`).
  Assist also needs `BUILDER_LLM`.
- A document is at most 240 KiB. Any request or answer is at most 272 KiB
  (`crates/mush-proto/src/invoke.rs:7`, `:975`).
- The catalog is one unpaged answer. A test holds it under 240,000 bytes
  (`content_studio.rs:5381`).

**Check.** It adds missing `requires` pins, computes the digest and runs validators (`:3074`).
- Most rules packs go through a full catalog build. Tables go to the game's own parsers.
- Arenas, mind envelopes and doctrine manifests get hand-written checks beside the loaders' rules
  (`:2482`, `:2638`, `:2843`).
- Station packs never meet the `mush-atlas` validator that `@atlas/pack apply` runs
  (`crates/mush-atlas/src/commands.rs:524`).
- One document is checked at a time. Siblings are read from the live or shipped copy, never from the
  other staged files (`content_studio.rs:2821`).
- When a pack's version moves, Check returns re-signed copies of the shipped packs that pin it
  directly (`:3487`). It follows one level only.

**Publish.** One button has four outcomes, and three of the four answers say "hot-reloaded" (`:3580`).

| Document | What publish does | After a restart |
|---|---|---|
| Campaign, neighborhood, region and site packs | Applied to the live world, then put on the in-memory shelf | The world keeps its objects and version latch. The studio reads the compiled text again |
| Rules packs | The running catalog is rebuilt. Hardware and outer bodies are only stored | Lost |
| `market/goods.json` | The running goods table is swapped | Lost |
| The other 42 documents with no manifest | Stored in a 64-slot memory shelf that only the studio reads (`crates/tacsim/src/store.rs:373`, `:545`) | Lost |

The last group still answers "Hot-reloaded standalone table" (`content_studio.rs:3670`). An arena
publish moves the tanks and leaves the running arena definition as it was. `content_studio.rs` has no
log call, so it leaves no line naming who published what.

**The integrity audit and drift inspector.** Every catalog answer carries both (`:1624`, `:1693`).
- The audit compares ports, rooms, units, space fits, ship interiors, recipes and looks.
- Drift lists packs that are retired, at another version, overridden in memory or changed by digest.
- Each list stops at 64 rows without saying that it stopped (`:1581-1583`).
- Nothing gates on either list. After a live publish, the shipped-version column shows the live
  version.

**The pull request coordinator.** Three routes report the repository's state, compare files with the
base branch, and commit them (`crates/mush-net-web/src/app.rs:99-114`). The code is
`crates/mush-net-web/src/content_pr.rs`.
- **Configuration.** It needs a repository directory and a token, from the config or from
  `RUSTMUSH_CONTENT_REPO_DIR` and `RUSTMUSH_CONTENT_PR_TOKEN`. The base branch defaults to `main` and
  push defaults to off (`config.rs:172-175`).
- **Who may use it.** Anyone holding the token. It is one shared bearer secret of at least 32 bytes,
  compared in constant time (`content_pr.rs:193-241`). The game login and staff powers play no part.
- **What it accepts.**
  - It takes `.json` and `.rhai` under `crates/tacsim/content/` and `crates/mush-pixel/looks/`.
  - It takes 32 files, 1 MiB a file and 4 MiB a request (`:41-65`).
  - A file with a manifest must pass the pack loader and its digest. A table gets a syntax check. A
    script is not compiled (`:243-282`).
- **What it does.**
  - It checks the whole base commit out into a temporary worktree, writes the files, and commits on
    `content-studio/<slug>`.
  - With push on, it pushes and runs `gh pr create` (`:700-1004`). Dry runs use a worktree too.
- **Audit trail.** The commit author is always "RustMUSH Content Studio" (`:912-914`). No record names
  a person.
- **Rate.** The routes copy the login limit: a burst of five, then one every 30 seconds for each
  network, in a bucket of their own (`app.rs:115`).

**What the shipped deployment allows.** Nothing.
- No file in `deploy/`, `docs/ops.md` or `mushd.toml.example` names the four settings.
- The gateway unit makes the system read-only and hides home directories. Only the data directory,
  the state directory and the doorway socket directory are writable
  (`deploy/dev1-split/dev1mush-gateway@.service:89`, `:109-120`).
- A checkout and git credentials would both need a place inside that box.
- The offline bundle needs no server support, so it is the only route these files leave open.

**Failure handling.** Cleanup runs in its own task, so a client that disconnects does not strand a
worktree. The push path is weaker, and no test turns push on:
- a push whose `gh pr create` fails is reported as a plain success (`:975`);
- a second push under the same slug is refused by origin, and the default slug is a constant;
- a failed `git fetch` is ignored, so preflight can call a stale base clean (`:474`);
- the branch monitor lists local branches only, and a pushed branch is deleted locally (`:749`).

**Drift is advisory.** Preflight compares each staged baseline with the base branch. `/pr` takes no
baseline and writes whole files (`:71`, `:642`). A submission from an old server can remove a row that was
added to `main` since. The web drawer only warns when preflight has not run
(`web/src/lib/content/pr-readiness.ts:417`). For the corridor and outer-body packs preflight always
reports drift, because the browser drops the `.0` from whole floats such as `-10.0`.

**A studio pull request cannot pass the tests by itself.** The digests of the corridor, station, quest,
passenger, core and relay packs are pinned in Rust files (for example
`crates/tacsim/tests/domain_arena/content.rs:110`). The coordinator may not write Rust. The line
that registers a new pack is also Rust, so the drawer prints it for a person to paste.

**What is in play, piece by piece.**

| What | Where | In play? | Recorded in |
|---|---|---|---|
| Registry, catalog, read | `content_studio.rs:175`, `:1002`, `:2399` | working, staff only | [doc 34](34-content-studio.md) D-34-7, for 58 documents. The rest: nowhere |
| Check and signing | `content_studio.rs:3074` | partly: strong for rules packs, weak for stations, arenas and mind files | doc 34 D-34-7 |
| Publish, packs | `content_studio.rs:3676-3872` | partly: arenas and hardware do not take effect | doc 34 D-34-2, contradicted |
| Publish, tables | `content_studio.rs:3600` | goods work; the rest is broken, since the game never reads them | doc 34's header (CS.5e), one phrase |
| Integrity audit and drift | `content_studio.rs:1624` | advisory only | nowhere |
| Coordinator, commit and dry run | `content_pr.rs:580` | off by default; tested | nowhere |
| Coordinator, push and pull request | `content_pr.rs:931` | off by default; untested, four faults | nowhere |
| Preflight and branch monitor | `content_pr.rs:1228` | off by default, advisory only | nowhere |
| Web drawer | `web/src/components/WorkspacePrDrawer.svelte:627` | server buttons idle until configured | nowhere |
| Web offline bundle | `web/src/lib/content/workspace-pr.ts:741` | working by reading; not run | doc 34 D-34-2 covers only a file download |
| Unity submit and clipboard bundle | `unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimContentStudioModal.cs:2830` | partly: wired, no dry run | nowhere |
| Unity preflight, repository status, bundle verifier | `unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimContentPrCoordinator.cs:674`, `:749`, `:1227` | never rendered: no control reaches them | nowhere |

Both clients keep the token in memory only. Unity also refuses to send it over plain HTTP to a remote
host (`TacSimContentPrCoordinator.cs:294`).

### 3.11 The Unity studio and the web to Unity mirror

The graphical clients hold two hand-written copies of the same logic, one in TypeScript and one in C#.
The copies cover the content studio, the economy desks and the tactics helpers. The copies agree closely
with each other. Most of what checks them never asks the server, and about two fifths of the Unity
studio code cannot be reached from the Unity window.

**The rule in practice: every client change lands twice.** Since the base commit, 1,022 non-merge
commits touched `unity/` or `web/src`, and 1,004 of them touched both. No design document describes the
Unity client or this rule. Its only description is `unity/Assets/_TacSim/README.md`, last changed on
2026-11-17.

**Size.** Lines, base commit to HEAD:

| Tree | Base | HEAD |
|---|---|---|
| Unity runtime C# | 82,000 in 58 files | 318,000 in 149 files |
| Unity test C# | 30,000 in 4 files | 133,000 in 412 files |
| `web/src/lib/content` | 3,000 in 11 files | 133,000 in 147 files |
| `web/src/lib/tacsim/economy.ts` | 479 | 64,434 |
| `TacSimEconomyParsers.cs` | not there | 54,400 |

**What is mirrored.**
- **Studio.** 66 `*Model.cs` files (94,282 lines) port `web/src/lib/content`. Each file header names the
  TypeScript module it copies.
- **Economy.** 882 of the 926 exported functions in `economy.ts` have a C# method of the same name.
  About 510 of the web functions ignore their argument and return a fixed card of rules text.
- **Desk parsers.** Nine small modules (world affairs, travel, squads, tickets, quarters, relay, field,
  scenes, worldgen) have a C# parser each.
- **Tactics.** `groundCombatTactics.ts` and `space-fire.ts` have C# counterparts. These are looser: 19
  of 63 and 35 of 95 function names match.
- **Content.** Shipped recipes, hull bills, goods prices, munition sizes and corridor hints are typed
  into both clients as literals.

**The Unity Content Studio.** Shift+F8 or the command palette opens it
(`unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimContentStudioModal.cs:397`). It has eight tabs and uses
the same `content_studio` operations as the web. The server checks for staff on every request
(`crates/tacsim/src/content_studio.rs:117`) and signs every pack. The window can open, edit, check,
publish and send a pull request.

**Most of the richer tools have no control.** A name scan of the runtime sources found 330 of 462 public
methods on the window and its six views that no other runtime code names. Following calls from the
window, at least 39,000 of 93,000 method lines in the studio files are never reached. The count is a
floor, because the scan treats any mention of a name as a call. **Since CS.10b (2026-12-23) every public method has a
control or is gone** (§7.1). At the time of the survey Unity had no path to:
- Heal All, the release pipeline and the executive matrix (`TacSimWorkspaceQualityRollupModel.cs:984`,
  `:2202`);
- the staged catalog overlay, the pack cloner, global search and the release dossier;
- preflight against the repository (`TacSimContentStudioModal.cs:2181`);
- the full healer of any one pack kind, such as units, industry, the corridor, storefronts or passengers;
- the quest, cast, corridor, arena, encounter, region and mind wizards.

The web has these tools wired: only 7 of its 727 exported studio functions are named nowhere else in
production code. So the P1 faults of Heal All (B-009, B-010, B-011, B-012) reach staff on the web. They do not
reach staff in Unity, although the C# has the same faults. Unity has only small repair buttons that work on
one open document, such as `Heal Graph` for an arena and `Normalize Raiders` (53a §1).

**What checks the mirror.** There are five checks, from strongest to weakest.
1. **Blessed server frames.** A Rust test writes the frame and fails when the server's shape changes;
   the clients decode the same file. Unity reads ten of these, among them `port_trade.json`, the replay
   and five space frames. For `port_trade.json` it asserts only that the venue is not empty
   (`unity/Assets/_TacSim/Scripts/Tests/TacSimReviewPR5Tests.cs:50`).
2. **Studio outputs.** The web generates 20 sample documents, and Rust feeds them to the real loaders
   (`crates/tacsim/src/content_studio.rs:6454`). Unity output is not in the set, and neither is any
   heal.
3. **The verb scan.** `client_verbs.rs` resolves each command literal in both graphical clients and the
   TUI against the server's registry
   (`crates/mush-contract-tests/tests/engine_contracts/client_verbs.rs:44`).
4. **The parity corpora.** `studio_twin_parity.json` (1.3 MB, 163 keys) and `trade_twin_parity.json` (6
   groups of cases). No Rust file reads either one. They prove that web equals Unity.
   *2026-12-23 (CL.6): `crates/tacsim/src/client_reference.rs` now works out every group of the second file by
   the server's rules, and two sections of the first. The first has only sections that Rust reads since CS.10c.*
5. **Wave tests.** 325 Unity test files are named for a wave. They assert the literals the wave added,
   so a wrong number passes in both clients.

| What | Where | In play? | Recorded in |
|---|---|---|---|
| Unity studio window: open, edit, check, publish | `TacSimContentStudioModal.cs:3190-3205` | staff only; partly (lists stop at 48 rows and do not scroll) | nowhere; doc 34 is web only |
| Unity pull request submit | `TacSimContentStudioModal.cs:2823`, `crates/mush-net-web/src/content_pr.rs:1` | staff only; off by default (needs a repository path and a token) | nowhere |
| Unity Heal All, full healers, rollup, pipeline, matrix, cloner, search | `TacSimWorkspaceQualityRollupModel.cs:984` | never rendered; tests only | nowhere |
| "New Wizard" button | `TacSimContentStudioModal.cs:1878` | partly: makes a station on the NPC, quest and workspace tabs | nowhere |
| Claim block tenure and mind class buttons | `TacSimCorridorView.cs:158`, `TacSimComponentStudioView.cs:495` | broken: the server refuses the result | contradicts `port/def.rs:1062` |
| 3D preview | `TacSimStudio3DPreviewBridge.cs:780` | broken by code reading: drawn behind the window | nowhere |
| Economy desks and planners, both clients | `economy.ts`, `TacSimEconomyParsers.cs` | working as advice; loops ignore the route graph (B-002) | nowhere |
| Fixed rules cards, both clients | `TacSimEconomyPanels.cs:14990-29106` | partly: label, note and buttons only; rule rows never rendered | nowhere |
| Studio parity corpus | `crates/tacsim/tests/support/studio_twin_parity.json` | working, client against client | nowhere |
| Studio outputs through Rust loaders | `content_studio.rs:6454`, `:6538` | working; 20 samples | nowhere |
| Unity CI job | `.github/workflows/ci.yml:1790`, `unity/CI~/TacSim.CI.csproj:15` | working for logic; never opens Unity | nowhere |

**What drifted.** In 53a, about 210 bugs are tagged for both clients, and 89 for Unity
but not the web.
- **Both clients against the server, passing every parity test.**
  - The sailing card says 4 order verbs. The server has 5; `await` is missing
    (`crates/tacsim/src/port/orders.rs:1516`).
  - The match ledger card says 35 event kinds. The enum has 38
    (`crates/tacsim/src/arena/ledger.rs:102`), and tests in both clients assert 35.
  - A fallback price table is wrong for 7 of 12 goods (`TacSimEconomyParsers.cs:22866`). The munition
    table is wrong for 3 of 7 rows (`:13217`).
- **Unity against the web.**
  - Unity never recognizes a valid prospecting license (`TacSimEconomyPanels.cs:20510`).
  - Exact halves round differently at many call sites.
  - Small decimals are written in exponent form, so dossier checksums differ (`TacSimJson.cs:400`).

**What it costs.**
- A shared fault must be fixed twice.
- The golden pair alone is 24,598 lines of test code.
- The Unity CI project compiles runtime, editor and test code as one assembly against 1,982 lines of
  hand-written stubs. Tests call `internal` members across an assembly boundary that the real project
  has (`TacSimEditModeTests.cs:46488`), so by code reading the test assembly would not compile in the
  editor.

**Extension cost today.** A new rules card or audit needs a TypeScript function, a C# port, two panels
and two tests. A changed server constant or content row needs a search of both clients, and nothing
fails if one is missed. A new server feed is the cheap case: one blessed frame and two decoders, and the
Rust test guards the shape.

### 3.12 Tests, CI, build size and how the work landed

CI was green at the end of the fortnight: the run on `2f8cec7a2` passed all 26 of its jobs. The review of
the same tree merged its findings into 478 bugs, 25 of them P1 (23 new, 2 older). This section says what
the suites check,
what they cannot see, and what the client growth costs. Run figures were read from GitHub on 2026-12-21.
The base is the last nightly of `b5e9f5b7c` (run 49545751735) and the head is main's run 50840307275.

**The work went into the clients, and so did the tests.** The diff adds 783,463 lines: 371,765 under
`web/`, 342,660 under `unity/`, 68,890 under `crates/` and 80 under `docs/`.

| Suite | Base | Head | CI time, base to head |
|---|---:|---:|---|
| Rust (nextest cells) | 15,169 | 15,263 | not compared; hosted runners vary |
| Web (vitest) | 1,231 in 97 files | 2,708 in 252 files | 55 s to 195 s |
| Unity (NUnit on .NET) | 320 | 1,917 | 11 s to 28 s |

The `web` job went from 2.0 to 6.2 minutes. Summed over its workers, vitest now spends 153 s transforming
source and 175 s importing it, against 201 s running tests. The Vite build went from 4.7 s to 42.6 s.

**What the new tests check.** No skipped, ignored or assertion-free client test was found. There are four
kinds, and they differ in what they prove:
- **Client against itself.** By the review's count, about 5,900 of the 8,029 `expect` calls in `economy.test.ts`
  restate a constant the function has just returned. In the code there that depends on its input, 279 of
  400 mutants survived that file's tests.
- **Client against client.** Two golden files hold the TypeScript and C# twins to the same numbers. No
  Rust file reads either, so both clients can be wrong together.
- **Client against server.** This is the best evidence. Rust already blessed the `port.trade` frame
  before the period. New are five blessed space frames that the client tests load, and a Rust test that
  loads 20 Content Studio outputs through the real
  content loaders.
- **Client verbs.** The older `client_verbs` contract scans the TUI, the web client and Unity. It checks
  the verb and its switches, not the arguments.

The review found no test that ties a trade parser to a server string. The server prints `volume (7 d)`
(`crates/mush-market/src/commands.rs:634`); a test feeds the parser `volume (7d)`
(`web/src/lib/tacsim/economy.test.ts:5096`).

**What the `unity` job proves.** It compiles the runtime, editor and test scripts into one .NET 8
assembly against 1,982 lines of hand-written Unity stubs. It never opens Unity. In the project they are
separate assemblies, and the tests call `internal` members across that line
(`TacSimEditModeTests.cs:46488`) with no `InternalsVisibleTo`. The test assembly should therefore not
compile in the editor. Nothing in the repository records an editor build of this tree.

**What the clients cost.**
- **Download.** The main script went from 1,602 kB to 7,181 kB (474 kB to 2,040 kB gzipped) and the
  stylesheet from 183 kB to 420 kB. Neither the server nor Caddy compresses, so the larger figure is what
  travels. The login page loads all of it, Content Studio included, because no part of the script is loaded
  on demand. Hashed assets are cached, so the cost falls on a first visit and after each deploy.
  *(Note, 2026-12-23: unit CL.15 cured this. The main script is 1,720 kB, 514 kB gzipped, and all that
  the login page loads is 2,492 kB, 688 kB gzipped. `web/README.md` says what loads when.)*
- **Web rendering.** The review timed the trade panel in jsdom, which has no layout or paint. Opening
  "Smelt & Route Advisor" took 0.8 to 1.0 s and made 7,693 nodes. While it is open, each trade update
  takes about 115 ms.
- **Unity rendering.** With the same advisor open, every text line destroys and rebuilds the whole card
  list: 624 card and 1,819 button call sites. The hitch was not measured.
- **File size.** Five client files are now longer than any Rust file. No gate limits it, and no ruling
  was found.

| File | Base lines | Head lines |
|---|---:|---:|
| `web/src/lib/tacsim/economy.ts` | 479 | 64,434 |
| `unity/…/UI/TacSimEconomyParsers.cs` | none | 54,400 |
| `unity/…/Tests/TacSimEditModeTests.cs` | 27,967 | 46,657 |
| `web/src/components/TacsimPortModals.svelte` | 4,859 | 37,929 |
| `unity/…/UI/TacSimEconomyPanels.cs` | 1,337 | 29,298 |

One C# method, `RebuildIndustryOrderCards`, is 14,116 lines (`TacSimEconomyPanels.cs:14990`).

**How the work landed.** There were 1,013 merges to main from 2026-12-15 to 12-21, about 190 a day from
the 17th.
- **Stacked.** 998 of the 1,013 branches start from an earlier pull request's head.
- **In batches.** 891 merges came within 15 seconds of the one before. On 12-21 there were 195 in one hour.
- **Checked before merging.** The last CI run on 1,004 pull requests was green, though three of those runs
  finished after the merge. Eight were red and one was cancelled.
- **Hardly checked on main.** Since the shared run group landed (#1880), 490 merges have left 21 finished
  runs, 20 of them green. The other 469 were cancelled while they waited. Before it, 236 of 523 main runs
  were already cancelled.

**The nightly and the soak.** All six nightlies from 12-16 to 12-21 ended red or cancelled. From 12-17 the
`Nightly report` job was red each night for flaky tests that are not on the known list. The soak was
green from 12-15
to 12-20 and red on 12-21. Together they name ten tests. One failed on 12-16 and was fixed that day (row
27). The other nine have no open row in `docs/flaky-tests.md`.

| What | Where | In play? | Recorded in |
|---|---|---|---|
| One run group for pushes to main | `.github/workflows/ci.yml:94-96` | working; about one merge in 23 gets a run | doc 43 D-43-14 as amended 2026-12-19 |
| Download retries (nextest, Redis image) | `scripts/ci-docker-pull.sh:1`, `ci.yml:649` | working | `docs/flaky-tests.md`, "Not tests" |
| Web tests, type check and build | `ci.yml:1760-1788` | working; no size budget | doc 43 §2.1, with old counts |
| Browser smoke, one Chromium story | `web/e2e/smoke.spec.ts:107` | working; opens none of the new panels | doc 43 D-43-8, TS.9 |
| Unity compile and NUnit | `ci.yml:1790-1798`, `unity/CI~/TacSim.CI.csproj:15-18` | partly: logic only, never the editor | nowhere |
| `port.trade` frame blessed by Rust | `crates/tacsim/tests/domain_economy/coop.rs:2974` | working; its Unity test asserts only a non-empty venue | nowhere |
| Space frames blessed by Rust | `crates/tacsim/tests/domain_world/voyage.rs:18697` | working | nowhere |
| Studio outputs through the Rust loaders | `crates/tacsim/src/content_studio.rs:6454` | working for 20 files; the repair writers are mostly not covered | nowhere |
| Engine formulas pinned for the studio | `content_studio.rs:6538` | partly: three points of the hit curve, the beam-against-armor figure, one jamming case and a few goods figures | nowhere |
| Twin golden files | `crates/tacsim/tests/support/studio_twin_parity.json`, `web/src/lib/fixtures/trade_twin_parity.json` | each section has a Rust reader: of the trade file since CL.6, of the studio's since CS.10c | 53c §5.27 |
| Client verb contract | `crates/mush-contract-tests/tests/engine_contracts/client_verbs.rs:39` | working; verbs and switches only | doc 43 TS.7 |
| Flake list and its red nightly | `crates/mush-contract-tests/flaky-known.toml` | not kept up: the job is red and no row was added | doc 51 Q-51-5, Q-51-8 |

**Against the older documents.** Doc 43 describes a tree whose weight was in Rust story suites. Its
growth rules (2.3 #14 and the wait budget) count Rust only. Doc 51 says it did not check the web client's
tests (§7). Doc 24 has no gate for page weight or client rendering. So the part of the tree that grew most
had no budget of any kind.

## 4. What was decided, and by whom

### 4.1 One cause behind most of it

The review looked for what the serious bugs have in common. It is this: **a client holds its own copy of
a fact the server owns, and nothing compares the two.**

| What was copied | Where the copy is | What it led to |
|---|---|---|
| Which ports have a route | the trade planners | B-002: a loop that cannot be flown |
| What a passage costs in fuel and stores | the preflight card | B-027: "Cleared to Depart" with a quarter to a half of the fuel |
| When an act is allowed | refit, helm, mining and fire controls | B-033, B-007, B-005, B-115 |
| What the server's sentence means | about 40 web parsers, and Unity's | B-034, B-001, B-026 |
| What the rules say | 510 cards | about 30 groups of false or misleading text |
| What content is valid | the studio's audits, healers and wizards | B-010, B-012, B-018, B-019, B-020 |
| Which ids exist | Heal All | B-009: new content replaced with stock content |

Three things let the copies multiply:
- **The clients could ship alone.** A desk over text needs no server change, so no feed was asked for.
- **The two clients checked each other.** A shared golden file proves that TypeScript and C# agree. It
  passes when both are wrong.
- **Nobody read the docs' side.** The rulings that forbid this are in docs 02, 18, 31 and the interface
  plan. No cut note was written, so nothing prompted the comparison.

### 4.2 What the earlier rulings say

| Ruling | What it says | Now |
|---|---|---|
| `D-31-7` (doc 31) | Every check a design meets is run by the game's own code, "never by a second implementation" | **Contradicted.** About thirty studio audits and simulators are second implementations. The server's Check still runs last |
| D-18-44 and doc 18 §4.8 | One server planner computes every passage. No code may treat a distance, a duration or a price as constant | **Contradicted in the clients** by route and price tables. The server keeps it |
| Doc 02:151, `D-I-3`, `D-I-20` | Panels are filled by structured queries | **Contradicted.** The new desks are filled by command lines |
| `D-I-18` | A bare key never sends a mutating command, except an exit walk on the scene screen | **Contradicted** on the web action bar, in the terminal's trade drawer and by `Ctrl+Y`. The pictures' order keys were approved in part (doc 21 G.12) and have grown |
| `D-I-21` | A client "never holds a runnable mutating token" | **Contradicted** by offer chips |
| Q-CF-9 (doc 32) | A shot is never refused by relation | **Contradicted in the clients.** The ground kernel keeps it. The space server never did |
| `D-34-1`, doc 34 §1 | A web-only studio, with one owner for each file | **Overtaken.** Two studios, and second editors for units, looks, arenas, minds and layout |
| `D-34-2` (doc 34) | Publish raises the version, stores a row, and rules packs bind after a restart. Two exits | **Contradicted.** None of the three is so, and there is a third exit |
| `D-34-5` (doc 34) | New content goes into an existing pack by default | **Reversed** by the wizards |
| Doc 19 §3 (lines 244 to 268) | Some one-way and missing routes are deliberate | **Contradicted by the studio's healer**, which fills them in |
| Doc 15c:315 | Proposed, not ruled: a price bulletin is carried by the relay and arrives late | **Contradicted.** It is free and arrives everywhere at once |
| Q-49-12 (doc 49) | What a ship fires stays fired | **Holds** for magazines. Decoys refill |
| Doc 20, lead ruling 8 | Provisions aboard refuse a refit | **Reversed** by #2364. It edited doc 20's text but recorded no ruling |
| Q-40-17 (doc 40) | A void offer lasts until the leader's next command | **Defeated.** A client's own background query counts as that command |
| `D-35-10` (doc 35) | An undetected contact is never leaked | **Strained.** A torpedo shows its hidden shooter's side |
| `D-43-14` as amended | Runs on main share one group | **Holds.** Q-53-28 now accepts it for a stack of pull requests |
| Q-51-5 (doc 51) | A flaky test is listed with a class and fixed in 14 days | **Not followed** since 2026-12-16 |

**Checked and still holding:** Q-48-6 (delivery is local), doc 48 §5.6 (no global book), Q-48-18 (the
weekly price step),
D-18-14 (capital is never re-issued), D-35-9 (a seat is needed to act), D-21-13 (no mouse look), and the
120-column floor. The one invoke family of D-34-7 also stands.

### 4.3 The decisions the code took

None of these had a ruling when the code was written. The question in the last column has since been
ruled (§6). "Undo" says how hard it would be to take back.

| # | The decision | Where | Undo | Asked in |
|---|---|---|---|---|
| 1 | Clients compute advice, gates and prices | `economy.ts`, `space-fire.ts`, their C# twins | hard | Q-53-1 |
| 2 | The server's printed English is a client protocol | `web/src/lib/stores/tacsim.svelte.ts:1284` | hard | Q-53-2 |
| 3 | Rules text lives in client source, twice | `economy.ts:27748` to its end | easy | Q-53-3 |
| 4 | Players read engine internals, staff procedures, exact audit odds and the contraband line | `economy.ts:35768`, `:41244`, `:37386`, `:58819` | easy before launch | Q-53-4 |
| 5 | Agreement between two clients is the test of correctness | `crates/tacsim/tests/support/studio_twin_parity.json` | moderate | Q-53-5 |
| 6 | Printed text may become a button that spends | `chatOffers.ts:232`; `chat_offers.rs:272` | moderate | Q-53-6 |
| 7 | Each client decides what needs a second press | `TacsimPortModals.svelte:31811`; `port_walk.rs:6248` | easy | Q-53-7 |
| 8 | A client files a plan one order at a time | `TacsimPortModals.svelte:3071` | easy | Q-53-8 |
| 9 | A client's background query is the player's input | `crates/mush-core/src/engine.rs:4006` | easy | Q-53-9 |
| 10 | Every port's best prices are free, public and one IC day old | `crates/tacsim/src/port/bulletin.rs:474` | hard | Q-53-10 |
| 11 | Any player's listing can set a port's headline price | `bulletin.rs:514` | easy | Q-53-10 |
| 12 | Purchase cost belongs to a vault | `bulletin.rs:156` | easy | Q-53-11 |
| 13 | A ship mends a critical hit in a fight, free and at once | `crates/tacsim/src/space/commands.rs:7320` | easy | Q-53-12 |
| 14 | Decoys refill at every check-out | `crates/tacsim/src/space/custody.rs:339` | moderate | Q-53-13 |
| 15 | A client refuses a shot at a neutral, silently in the terminal | `ground_tactics.rs:194`; `CockpitScreen.svelte:708` | easy | Q-53-14 |
| 16 | Clients keep the match score, and the replay changed shape under version 1 | `web/src/lib/stores/cockpit.svelte.ts:145`; `crates/tacsim/src/match_/replay.rs:739` | moderate | Q-53-19 |
| 17 | Passengers and hands for hire share the quest marks | `crates/tacsim/src/quest/panel.rs:459` | moderate | Q-53-17 |
| 18 | A look is cosmetic, and one body is kept for NPCs | `crates/tacsim/src/avatar.rs:9` | moderate | Q-53-18 |
| 19 | The browser says what content is ready | `ShipUnitStudio.svelte:554`; `WorkspacePrDrawer.svelte:1251` | easy | Q-53-20 |
| 20 | A healer may change authored design, in bulk | `workspace-quality-rollup.ts:1275` | easy before a merge | Q-53-21 |
| 21 | Economic targets sit in browser code | `industry-facility-audit.ts:1170` | easy | Q-53-21 |
| 22 | Published rules and tables last until a restart | `crates/tacsim/src/store.rs:1987` | moderate | Q-53-22 |
| 23 | The public web listener may write to a git checkout | `crates/mush-net-web/src/content_pr.rs:580` | easy while off | Q-53-23 |
| 24 | One shared secret opens that door, and no record names a person | `content_pr.rs:199`, `:912` | easy | Q-53-23 |
| 25 | The browser rewrites whole files | `workspace-pr.ts:184` | hard once merged | Q-53-23 |
| 26 | Two editors for units, looks, arenas and minds | `web/src/components/` | hard | Q-53-24 |
| 27 | The wizards make new packs | `studio-wizards.ts` | easy | Q-53-25 |
| 28 | Every client feature is written twice, and Unity has a full studio | `TacSimContentStudioModal.cs:16` | hard | Q-53-26 |
| 29 | The web client ships as one script | `web/src/App.svelte:5` | moderate | Q-53-27 |
| 30 | Work lands as stacks of hundreds, seconds apart | git history | easy for later work | Q-53-28 |
| 31 | A green `unity` job stands for a working Unity client | `unity/CI~/TacSim.CI.csproj:15` | easy | Q-53-29 |

One decision needs no question, only a record: **the world, not the gateway, ends a staff `@boot`**
(`crates/mush-server/src/world_task/staff_ops.rs:103`). It is right, and doc 33 should say so.

### 4.4 Statements that are no longer true

§9 lists the sentences in the docs and help pages that the code has made false. Doc 34 alone
has 25 of them. They can be mended without a ruling.

## 5. The shape proposed

**The server says; the clients draw.** Seven rules follow from it. Each names the questions that decide it.

1. **Facts, gates and reasons come from the server** (Q-53-1). A frame says what the player may do now and
   why not. A client may sort, filter and add up what it was given.
2. **Text is for people, feeds are for programs** (Q-53-2, Q-53-9). A panel reads a query, which is not
   player input. Where a parser must stay for a while, a Rust test writes the lines it reads.
3. **Words by a player are marked by the server** (Q-53-6). No client takes a command, a price or a state
   from them.
4. **Rules are written once, in the help** (Q-53-3, Q-53-4). Clients open the page beside the control.
5. **The engine's loader is the only judge of content** (Q-53-20, Q-53-21). It judges the whole staged set.
   Everything the browser computes is advice, and no tool changes design by itself.
6. **An act says what it did** (Q-53-7, Q-53-8, Q-53-22). Publish names its outcome, a plan files whole or
   not at all, and an ending act asks first.
7. **Each client has a stated job** (Q-53-26). A feature is written twice only when someone decided it
   should be. The studio is one: the web and Unity both keep it.

**The first step is subtraction.** Hiding the autopilot, the preflight verdict, the heal buttons and the
broken wizards takes 11 of the 23 new P1s out of reach in a day. Deleting the rule cards removes about
1.35 MB of
web source, its C# twin, and the 33 findings of false card text (§3.4). Neither needs a feed.

**What this is not:**
- **It is not a rewrite.** The exchange, the locker, the top-up buttons, the pictures and the studio's forms
  stay. So do planners, once a server figure stands under them.
- **It is not a ban on client logic.** Layout, sorting, previews and pictures belong there.
- **It does not ask for new server systems.** The facts exist already: in the chart, the departure check, the
  loaders and the command registry. Only the chart is on a frame today.
- **It does not say the two weeks were wasted.** The desks show which screens players need. That is the
  list of feeds to build, in order.

## 6. Owner survey

**Every question here was ruled on 2026-12-21.** The ruling is the last line of each. Each default is what the
lead would have built if nothing were said. Numbers are provisional.

### Where the truth lives

**Q-53-1 — Who decides what a client may offer?**
- **Proposed default:** the server. Frames carry each gate with a short reason, and each figure a player acts
  on: route, burn, stores, fee, net. The space cockpit gains a `mode` word and a list of orders the seat may
  give. A field the server cannot answer is sent as unknown, never as a constant. Clients keep no rule and no
  content table of their own. **(expensive to reverse)**
- **Alternative:** clients keep their rules, each held to the server by test vectors that Rust writes.
- **Why:** several new P1s on player screens are a client guessing. A frame also serves the terminal,
  the bot and
  the minds. The price is a larger frame and three clients to change.
- **Ruled 2026-12-21: at the default.**

**Q-53-2 — How do the desks get their data?**
- **Proposed default:** typed queries, one desk at a time: sailing plan, bay, works and yard, jobs,
  party and field, then treasury. No new text parser from today. Until a desk moves, a Rust test
  writes the real lines its parser reads. **(expensive to reverse)**
- **Alternative:** accept text as the protocol, and pin every sentence a client reads.
- **Why:** the faults cluster where text is parsed. Pinning fixes the wording risk only. Queries
  also end the 6-second windows, the hidden commands and the forged cards.
- **Since the survey:** the server half of the default has begun (see the note above §0). The ruling
  also settles the order in which the clients move. Each text parser is deleted when its desk moves
  (CL.9).
- **Ruled 2026-12-21: at the default.**

**Q-53-3 — Who owns rules text?**
- **Proposed default:** the help pages. The 510 cards are sorted once: already in the help, missing and wanted,
  or internals. The second list is written into the help from the code. Then the cards are deleted. A panel
  gets one help link that opens the page beside it. A number in the help is pinned by a test, or the page
  names the verb that prints the live value.
- **Alternative:** one shared card file for both clients, with its numbers generated from Rust and the packs.
- **Why:** in each of the three cases compared the help was right and the card was wrong. The help reaches
  every client, and the cards do not.
- **Ruled 2026-12-21: at the default.**

**Q-53-4 — What may players be told?**
- **Proposed default:** any rule they can act on or be hurt by. Not storage, recovery, digests or staff
  procedures. The law is public. The exact audit odds, uncertified dies and the silence of an ungoverned core
  are learned in play. **(expensive to reverse)** after launch, since a published figure cannot be taken back.
- **Alternative:** an open rulebook, odds included, with a separate topic for engine notes.
- **Why:** doc 17 makes contraband something found through evidence, and doc 17h leaves its market to a lore
  design. Exact odds turn a risk into a sum.
- **Ruled 2026-12-21: at the default.**

**Q-53-5 — What must a client's copy of anything be checked against?**
- **Proposed default:** the server. Goods, recipes, hull bills and named constants come from one JSON file that
  a Rust test writes, as the TypeScript bindings do now. Each section of the two golden files gets a Rust reader
  or is dropped.
- **Alternative:** keep client against client, and accept drift from the server as a known risk.
- **Why:** about 5,900 of the 8,029 checks in `economy.test.ts` repeat a constant the function just
  returned. Tests on
  both clients assert the same three wrong counts.
- **Ruled 2026-12-21: at the default.**

### Acts

**Q-53-6 — What may turn into a button?**
- **Proposed default:** only a typed offer from the server: an id, a verb, the terms and an expiry. Modules that
  print another person's words put them in a tagged span, and no client reads a command, a price or a state from
  one. Until typed offers exist, a chip only fills the input line and never holds `go`. **(expensive to reverse:
  every module that prints player text must join)**
- **Alternative:** keep the parsers and patch each leak as it is found.
- **Why:** the server knows who wrote a line, and a client can only guess. The span tag and the server
  request of
  the interface plan's I10 are both built already.
- **Ruled 2026-12-21: at the default.**

**Q-53-7 — What needs a second press, and which keys may send?**
- **Proposed default:** the server marks each act as plain, spending or ending. Spending shows the
  total and asks again. Ending asks again and names what is lost. The confirm holds the exact
  command. `D-I-18` is amended: a seat's picture may send that seat's orders on one key, from a
  table the owner approves. Everywhere else a key only prepares a line.
- **Alternative:** each client decides, and `D-I-18` is dropped.
- **Why:** the same buyout takes one click in one window and two in the next. "Release Charter"
  gives up a ship on one (B-025).
- **Ruled 2026-12-21: at the default, with a note.** The server only marks the act as plain,
  spending or ending. The owner accepts this as long as each client can run the second press by its
  own process without breaking the rule. A plain act on a button goes through on one press. Outside
  a seat's picture, a key still only prepares a line. `D-I-18` is worded for keys: a bare key never
  sends a command that changes something, except an exit walk. The interface plan also applies it to
  form submits, row actions and notice buttons, which there only prepare a line. This ruling
  replaces that for buttons: only a spending or ending act asks again.
- **Narrowed 2026-12-26 by the owner:** a departure asks for confirmation.
  The server's list has `+ship/undock`, `+ship/lift`, `+helm/autopilot`, and `depart`, `resume` and `skip` of
  `+ship/order`, all marked as ending. A plan filed whole is marked by `act_kind` of `port.plan`: "ending" when a
  departure is among its orders and no buy, and "spending" when it buys. The question comes when the departure is filed,
  also for a later hour. When it falls due, nobody is asked. A typed line goes out at once.

**Q-53-8 — How is a sailing plan filed?**
- **Proposed default:** whole. One verb takes up to 16 orders, checks every route, good and slot first,
  and files
  all or none. The autopilot stays hidden until that exists. The player sees and may change its price limits.
- **Alternative:** one order at a time, with the client striking what it filed when a later order is refused.
- **Why:** a half-filed plan sails.
- **Ruled 2026-12-21: at the default.**

**Q-53-9 — Is a background query the player's act?**
- **Proposed default:** no. It does not reset idle time and does not close a window that lasts until the next
  command. Q-53-2 brings this about. Until then no client sends one while a void offer is open.
- **Alternative:** such windows end by time only, which amends Q-40-17.
- **Why:** the void window is about 25 real seconds, and opening the Squad desk can spend it (B-037).
- **Ruled 2026-12-21: at the default.**

### Rules of play the code chose

**Q-53-10 — What does a trader know about another port's prices?**
- **Proposed default:** the daily bulletin is common knowledge and free. A row says how much is on offer at that
  price. It is the only remote view: `+market/list` for another port shows the bulletin's rows and their age.
  Doc 15c records the exception. **(expensive to reverse)**
- **Alternative:** prices travel over the relay and arrive late, as doc 15c proposed. Scouts and relay owners
  then have something to sell.
- **Why:** today the text client sees live prices everywhere and the graphical planners see hourly ones, so the
  plainest client is the best informed.
- **Ruled 2026-12-21: at the default.**

**Q-53-11 — What does a cost belong to?**
- **Proposed default:** a person. It is a display estimate, keyed by owner, vault and good, and never
  larger than
  what the vault holds. No fee, share or law may read it.
- **Alternative:** a fact on each lot, carried through every move and build. **(expensive to reverse)**
- **Why:** the clients turn it into profit and loss. Today burned fuel, deliveries and locker moves leave it
  wrong (B-040), and a hull's next captain inherits it.
- **Ruled 2026-12-21: at the default.**

**Q-53-12 — What is a repair during a space fight?**
- **Proposed default:** a patch. It takes 30 real seconds for one subsystem, stops if that subsystem is
  hit again,
  and lasts for the fight. The damage goes back on her record at check-in, and the bay clears it for its fee. A
  ship mind may ask for it. The time is provisional.
- **Alternative:** no repair in a fight, as D-16-20 ruled for tanks. `+helm/coolant` stays, since it
  costs 250 kg
  of propellant.
- **Why:** critical hits exist to make damage change a fight. Today one free keypress removes them, and two of
  the four kinds then never reach the bay (B-219).
- **Ruled 2026-12-21: at the default.**

**Q-53-13 — Are decoys stock?**
- **Proposed default:** yes, like magazines under Q-49-12. Spent ones stay spent, and a rearm order
  loads more. A
  second launch while one is active is refused with a reason. **(expensive to reverse)** once canisters
  are goods.
- **Alternative:** they come with the hull and refill free, and the help says so.
- **Why:** each decoy defeats one torpedo. A free refill means the first four to eight never count.
- **Ruled 2026-12-21: at the default.**

**Q-53-14 — May a player fire on a neutral?**
- **Proposed default:** yes, in both kinds of fight, as Q-CF-9 says. The first press answers with one line that
  names the relation. The second fires. The space server is brought to the same rule, with the law's consequence
  designed first.
- **Alternative:** no, in both. Q-CF-9 is amended, and the ground server refuses too.
- **Why:** today the ground server allows it, the clients block it, a typed order gets through, and
  space refuses.
  The terminal's fire keys do nothing and say nothing, which looks like a fault.
- **Ruled 2026-12-21: at the default.**

**Q-53-15 — How is a ship flown in a bubble?**
- **Proposed default:** by words relative to the ship: ahead, astern, port, starboard, up, down. `intercept` and
  `match` work against the lock, and the server steers inside the reserve.
- **Alternative:** relative words only. Closing and matching stay the pilot's work, and their buttons go.
- **Why:** the clients already draw buttons for maneuvers the server does not have (B-007, B-006). The choice is
  whether piloting is a skill or an order.
- **Ruled 2026-12-21: at the default.**

**Q-53-16 — What is a crew told about its shots?**
- **Proposed default:** typed rows for launch, hit, section, intercept and disabled, each filtered by what the
  viewer's sensors hold. The same rows are told once in text.
- **Alternative:** results stay in the black box and in what a pilot can infer from the lock.
- **Why:** Q-49-13 ruled that a player waits for the good shot by reading facts. The result of the last
  shot is the
  fact they lack, and the clients now make it up from sentences (B-117).
- **Ruled 2026-12-21: at the default.**

**Q-53-17 — What does a mark over a person mean?**
- **Proposed default:** "this person has something for you now". It comes from the same check as the command it
  leads to, on a feed of its own. Quests rank first, then work, then people for hire.
- **Alternative:** marks are for quests only.
- **Why:** each new mark so far copied a rule and got it slightly wrong (B-222), and all of them share a
  2,048-byte room budget with the quest marks.
- **Ruled 2026-12-21: at the default.**

**Q-53-18 — What is a player's look in the fiction?**
- **Proposed default:** cosmetic, and never evidence. It changes nothing that `look` says or an NPC
  notices. No uniform, rank or faction colors are offered. **(expensive to reverse once looks carry
  meaning)**
- **Alternative:** the look is the character's real appearance, and the server writes a line of
  description from it.
- **Why:** text and picture can now disagree about one person. Any later disguise system must know
  which is true.
- **Ruled 2026-12-21, amended.** The server writes a line of description from the look, and `look`
  shows it at the top of the character's description. Below it is a section the player edits. The
  owner did not speak to the rest of the default, so it is taken to stand: no uniform, rank or
  faction colors are offered, and no NPC takes a look as evidence.

**Q-53-19 — Who keeps score in a match?**
- **Proposed default:** the server. The replay document carries shots, hits and kills for each unit, and every
  client prints them. The live tally uses the same counts. A change of shape raises `record_version`.
  **(expensive to
  reverse)**, since three clients read the document.
- **Alternative:** each client counts from the rows, and one shared fixture holds all three to the same answer.
- **Why:** the document now names the killer. The web and Unity use that, and the terminal still guesses, so it
  credits one wreck to several units (B-144). The browser's own tally starts again at zero on a reload.
- **Ruled 2026-12-21: at the default.** Built as CL.16. The rule of the count is in
  `docs/interface/08-panel-feeds.md`, "The score of a match".

### Content Studio

**Q-53-20 — Who may say that content is ready?**
- **Proposed default:** the server only. Check takes the whole staged set at once and runs the same loaders as
  boot, the atlas validator included. It returns findings with a path and a reason. Browser scores are renamed
  advice and show no letter. This extends `D-31-7` to all content. **(expensive to reverse)**
- **Alternative:** keep the grades as a gate, and move each rule that matters into Rust first.
- **Why:** the grades are wrong in both directions. Four of six shipped casts fail them, and wizards
  that are always
  refused score 99 or 100.
- **Ruled 2026-12-21: at the default.**

**Q-53-21 — What may a healer change?**
- **Proposed default:** only what the loader refuses, or a pin that is out of date. Each change is
  shown, accepted
  and undoable. Healing the shipped content must change nothing. Healers that add routes, bids, capital,
  drives or
  prose are withdrawn.
- **Alternative:** keep them for new drafts only, and lock shipped files.
- **Why:** authored gaps are often deliberate, as doc 19's missing routes are. A tool that fills them in
  bulk hides
  design changes inside a whole-file diff.
- **Ruled 2026-12-21: at the default.**

**Q-53-22 — What does Publish promise?**
- **Proposed default:** a trial on a running world. The repository is the only lasting copy. The server
  names one
  of four outcomes: applied to the world, live until restart, stored for the next build, or refused
  because the game
  cannot reload it. World packs raise their version. `D-34-2` is amended to match.
- **Alternative:** build `D-34-2` as ruled, with stored rows read at boot. **(expensive to reverse: stored rows
  become a second source of truth beside git)**
- **Why:** 42 documents now answer "Hot-reloaded" and change nothing (B-218).
- **Ruled 2026-12-21: at the default.**

**Q-53-23 — How does studio work reach the repository?**
- **Proposed default:** not through the game's public listener. The studio exports a signed set. A CI
  job or a small
  separate service, with its own user and credentials, applies it to the checked-out text so that only
  changed lines
  move, and opens the pull request in the staff member's name. It refuses a stale base. **(expensive to
  reverse once
  staff tooling is built on either shape)**
- **Alternative:** keep the coordinator for one development box, with a token that can only open pull
  requests, a
  staff login and a page in `docs/ops.md`.
- **Why:** it is off everywhere, so moving it is cheapest now. Turning it on would put push credentials in the
  process that faces the internet. Until files keep their shape, no studio-written lane or station file
  should be
  merged: 120 of 142 shipped files would be rewritten whole (B-045).
- **Ruled 2026-12-21: at the default.**

**Q-53-24 — Is there one editor for each kind of content?**
- **Proposed default:** yes. The new unit editor and the Unit Designer merge around the server's check.
  Arenas go to
  the Terrain and Arena Studio. House minds stay files until their set can be signed as one. **(expensive to
  reverse: the losing editor is deleted)**
- **Alternative:** keep both, with a stated job for each: one creates, the other tunes numbers.
- **Why:** two editors of one file already accept different things.
- **Ruled 2026-12-21: at the default.**

**Q-53-25 — Must a studio change be complete by itself?**
- **Proposed default:** yes. Digest pins and the list of shipped packs move from Rust into one data file
  that the
  studio may write. A digest that moves without its version still fails. `D-34-5` stands: new content
  goes into an
  existing pack unless the author chooses otherwise.
- **Alternative:** keep both in Rust, and accept that a developer finishes each studio pull request by hand.
- **Why:** today a studio change to a pinned pack arrives failing.
- **Ruled 2026-12-21: at the default.**

### The clients and the work

**Q-53-26 — What is each client for?**
- **Proposed default:**
  - **Web:** everything, and the only full studio.
  - **Unity:** the 3D world, flight, docking, the arena, and the desks a player needs while standing in
    the world.
    Its studio shrinks to looking at and editing the place you stand in.
  - **Terminal:** full play from feeds, and no planners or studio.
  - One table in the interface docs lists each feature and who has it. A feature is written twice only
    when a unit
    says so. **(expensive to reverse)**
- **Alternative:** full parity stays the rule.
- **Why:** 1,004 of 1,022 client commits touched both trees, and no ruling asked for that. At least
  39,000 lines of
  Unity's studio code run only in tests.
- **Ruled 2026-12-21, amended.** Unity keeps the full studio as well. The owner finds it more usable than the web
  in general and expects the same of the studio. The terminal gets no planners and no studio. So the studio is
  the stated exception to "written twice only when a unit says so". The rest of the default stands.

**Q-53-27 — Do the clients get a size budget?**
- **Proposed default:** yes. What a player loads before login stays under 2 MB minified, and CI fails
  above it. The
  studio and the heavy panels load on demand, and responses are compressed. No source file may pass
  10,000 lines.
  Today's larger files are listed with a count that may only fall.
- **Alternative:** compression alone, which brings 7.2 MB to about 2 MB on the wire.
- **Why:** the script grew 4.5 times in six days and nothing reported it. Hundreds of stacked branches
  all touched
  the same few files.
- **Ruled 2026-12-21, amended: the budget is 5 MB,** not 2 MB. That leaves room to move and still stops an
  explosion. The rest of the default stands. The script is 7.2 MB today, so the split is still needed.

**Q-53-28 — How does a large batch land?**
- **Proposed default:**
  - Each merged pull request has a green run on its own head, and that run is its evidence.
  - A batch ends with one finished green run on main before anything is built from it.
  - A batch that adds a screen, a verb, a rule or a tool adds its line to the owning design doc, or to this one.
  - One reader who did not write it reads each area before the batch lands.
  - An unlisted flaky test older than two days stops the next batch.
- **Alternative:** land a stack as one pull request, or use a merge queue.
- **Why:** 1,004 of the 1,013 were green on their own runs, and the 23 P1s still got in. Tests did not
  miss them by
  accident: nobody compared the work with the server or the docs.
- **Ruled 2026-12-21, amended.** Pull requests stacked on one another are one line of work, so main needs no run
  for each of them as they land. A newer push to main takes the place of the one that waits, on purpose. `ci.yml`
  has done this since `b8fb63947`, because every push running its own jobs filled the queue. A canceled run in
  the middle of a stack is therefore not a gap. The finished green run at the end of the batch is what counts.
  The right way to land a stack is still open, and the owner is working on it. The other lines of the default
  stand.

**Q-53-29 — What does "the Unity client passes" mean?**
- **Proposed default:** two levels. CI compiles the three real assemblies against its stubs on every
  pull request.
  Before each client build, the real editor compiles the project and runs its tests, and the commit and
  result are
  recorded.
- **Alternative:** a Unity editor job in CI, which needs a license and a runner.
- **Why:** the runtime grew from 4.1 MB to 17.5 MB of source, and the only record is that it compiles
  against stubs.
- **Ruled 2026-12-21: at the default.**

## 7. Units of work (a sketch, ready to cut)

The rulings these waited for are in. "Waits on" now names the ruling a unit follows, and any unit that must land
first. `CL` is for the clients, and `CS` continues doc 34's numbering.

### 7.1 The units

| Unit | What | Owns (one writer) | Waits on | Done when |
|---|---|---|---|---|
| **CL.0** | The text fence, first patch (B-001, B-026, B-453) | `chatOffers.ts`; `chat_offers.rs`; the job-card and chip code in `TacSimEconomyParsers.cs` and `TacSimHudController.cs` | — | Forged lines in a pose, a page, a mail, a recap, a note and an order make no button on any client. No chip holds `go` |
| **CL.1** | Hide what misleads: the autopilot, the preflight verdict, the relay card's stock button | `TacsimPortModals.svelte`; `TacSimEconomyPanels.cs` | CL.0 | None of the three can be reached. A test holds that no field named for a check can write |
| **CL.2** | The dead and wrong controls (53a §2, batches 5 and 6) | the files of CL.0 and CL.1; `TacsimSceneDeck.svelte`; `space-fire.ts`; `TacsimSquadModal.svelte`; `TacSimSpaceCombatTactics.cs`; `TacSimGameCoordinator.cs`; `TacSimCharacterSheet.cs`; `TacSimSocialAndMailModal.cs`; `TacSimMissionOverlays.cs`; `OocArenaController.cs` | CL.1 | Each control is tested against a frame the server wrote |
| **CL.3** | Correct the docs (§9), and give Unity a page in the interface docs | `docs/` except `docs/flaky-tests.md`; `README.md`; `web/README.md` | — | Every row of §9 is corrected or carries a dated note. The flake list goes with CL.4, and each code comment with the next unit that opens its file |
| **CL.4** | CI and the flake list | `flaky-known.toml`; `docs/flaky-tests.md`; `unity/CI~/`; the web job in `ci.yml` | — | Each of the nine unlisted tests has a class and a row or a fix. Unity's three assemblies compile apart. The web job prints the script's size |
| **CS.6** | Every generator proven by the real loader, and the staff check that can stop the world (B-024) | the loader test in `content_studio.rs`; `crates/tacsim/src/field/raiders.rs`, before CS.8; `studio-wizards.ts`; `storefront-bundle.ts`; `workspace-quality-rollup.ts` and the healers | — | The default output of all twelve wizards passes the Rust loaders, or the wizard is hidden. Healing or resaving each shipped file changes nothing |
| **CS.7** | The workspace stops losing work (53a §2, batch 4) | `StationLayoutStudio.svelte`; `station-layout-editor.ts`; `workspace-pr.ts`; `ContentStudio.svelte` | — | An edit in one tab survives every other tab, a reload and a slow reply |
| **CS.8** | Check judges the set; Publish says what it did | `content_studio.rs`, split into registry, audit, check and publish; `crates/tacsim/src/field/raiders.rs`; the studio types in `invoke.rs` | Q-53-20, Q-53-21, Q-53-22; CS.6 | A station the atlas command would refuse is refused at Check. An edited mind passes with its manifest. Each document's Publish names one of four outcomes, and a test reads the running game back. Healers change only what Q-53-21 allows, and show it first. No input panics |
| **CS.9** | The way to the repository | `content_pr.rs` or its successor; `workspace-pr.ts`; `docs/ops.md` | Q-53-23, Q-53-25; CS.7 | A one-price edit gives a one-line diff. A stale base is refused. The change names its author. A studio pull request passes the tests with no Rust edit. **Built 2026-12-23:** the notes on CS.9 below the units |
| **CS.10** | One editor for each kind, and a Unity studio that can reach all it holds | the editors under `web/src/components/`; `TacSimContentStudioModal.cs` and its models; `studio_twin_parity.json` | Q-53-24, Q-53-26; CS.8 | Each file kind has one editor on each client. Every Unity studio method is reached from its window or deleted. A control is added only once the fault behind it is mended (53a §1). **The web half (CS.10a) was built 2026-12-23:** the table below the units says which editor stays. **The Unity half (CS.10b) was built 2026-12-23.** **The shared numbers (CS.10c) were done 2026-12-23:** Rust reads every section of the studio's golden file (Q-53-5), and the notes below the units name what is left |
| **CL.5** | Rules text goes home | `docs/help/`; then `economy.ts`, `TacsimPortModals.svelte`, `TacSimEconomyParsers.cs`, `TacSimEconomyPanels.cs` | Q-53-3, Q-53-4; CL.2 | Every card has a row in the sorting list. No builder ignores all its arguments. A help link opens the right page on both clients |
| **CL.6** | Generated reference data, and golden files that Rust reads | a new Rust test and JSON file; the tables in `economy.ts`, `trade.ts` and `TacSimEconomyParsers.cs` | Q-53-5; CL.5 | Changing a goods row fails CI until the file is written again. **Built 2026-12-23.** CS.10c did the other 157 sections of the studio's golden file (53c §5.27) |
| **CL.7** | Server figures for passages, and a plan filed whole | `client_sync.rs`; `port/chart_panel.rs`; `port/orders.rs`; the planners | Q-53-1, Q-53-8; CL.5 | The clients hold no route table. The preflight agrees with the departure check for every destination. The autopilot returns |
| **CL.8** | One space cockpit frame, with mode, orders and combat rows | `crates/tacsim/src/space/commands.rs`, `bubble.rs`, `tick.rs`; the three clients' space files | Q-53-1, Q-53-15, Q-53-16; CL.2 | One typed struct fills all five modes. No client offers an order the list refuses. No client reads a sentence to learn state. **Built 2026-12-23 (CL.8a):** the one struct, with `mode`, the reader's own station, the guidance mode, the autopilot, the tow and the clamp. `adrift`, for a wreck, is a sixth mode. The keys are in [08-panel-feeds.md](../interface/08-panel-feeds.md#the-bridge-in-spacecockpit). **Built 2026-12-23 (CL.8b):** in an encounter the server steers `intercept` and `match` against the lock ([guidance.rs](../../crates/tacsim/src/space/guidance.rs)), the frame says whether each may be ordered now and why not, and `+helm/thrust` and `+helm/burn` take ahead, astern, port, starboard, up and down, relative to the ship. **Built 2026-12-23 (CL.8c):** the combat rows ([combat_rows.rs](../../crates/tacsim/src/space/combat_rows.rs)): launch, hit with its section, stop and disabled, for each crew by what their sensors hold, in the frame and once in text. The web and Unity count them and show the hit mark from them, and the terminal's log takes them. The keys are in [08-panel-feeds.md](../interface/08-panel-feeds.md#the-shots-of-a-fight). A railgun round that misses makes no row, because Q-53-16 names no such row. **Built 2026-12-24 (CL.8d, the server):** the list of orders ([orders.rs](../../crates/tacsim/src/space/orders.rs)): a row for each order that makes sense in the mode, with the answer of the command's own check and its line. The checks stand in functions that the commands share, and a test runs the command behind each row. The keys are in [08-panel-feeds.md](../interface/08-panel-feeds.md#what-the-reader-may-order). **Built 2026-12-24 (CL.8e, the clients):** every control of the bridge takes its state from the row of its order, on the web, in Unity and in the terminal ([spaceOrders.ts](../../web/src/lib/tacsim/spaceOrders.ts), [TacSimSpaceOrders.cs](../../unity/Assets/_TacSim/Scripts/Runtime/Space/TacSimSpaceOrders.cs), [space_orders.rs](../../crates/mush-net-ssh/src/tui/space_orders.rs)). A control without a row is not drawn, or stays dark where it has a fixed place. A key or a click whose order is off says why and sends nothing. What a player types goes to the server as it is. The rules that the clients reckoned for the same question are gone. The space log says what changed from one frame to the next, and reads no line. The web takes the assay of a rock from `space.holotank`. Two tables that all three clients read in their tests hold the two rules: `bridge_orders.json` and `bridge_changes.json` of `web/src/lib/fixtures/space`. Unity takes the assay from there too, since CL.38b |
| **CL.9** | Desk queries | a query for each desk in the order of Q-53-2; the matching tabs | Q-53-2, Q-53-9; CL.7 | Opening a moved tab sends no command and does not touch idle time. Its parsers are gone |
| **CL.10** | Author tags and typed offers | `crates/mush-proto/src/text.rs`; the modules that print player text; the chip code | Q-53-6; CL.0 | A check fails when a listed module prints player text without the tag. The three fences are gone. **Built 2026-12-24 (CL.10a, the server):** the pushed feed `panel.offers` ([panel_offers.rs](../../crates/mush-core/src/panel_offers.rs)) has the prices, fares, hires, surveys, cores, quests, invitations and seats that stand for a player. Each has an id, a verb from a closed list, its mark by Q-53-7, the exact command and its end. One that a feed has a row for points at that row and copies nothing. A fare has no row, so it carries its terms and its gate. What people say, pose, emit, whisper, page and write on a channel is tagged now, beside what CL.0 tagged, and a tag names the writer where the line does. A check drives the listed modules in the composed server ([player_words.rs](../../crates/mush-contract-tests/tests/engine_contracts/player_words.rs)), and says which words are not tagged yet. A spoofed emit no longer brings the writer's id to somebody who may not know it. The rules for the clients are in [08-panel-feeds.md](../interface/08-panel-feeds.md#what-is-offered-to-the-player-paneloffers). **Built 2026-12-24 (CL.10b, the clients):** each offer that stands is one button near the chat, on the web, in the terminal and in Unity. The words are the same on all three, by [offer_buttons.json](../../web/src/lib/fixtures/offer_buttons.json), and the button is drawn from the gate of the row. An offer that costs money goes through the one second press of the client and names its figures. The three fences are deleted. No client reads a printed line for a value or for a button any more, and [the gate](../../crates/mush-contract-tests/tests/ci_policy/client_text_readers.rs) holds an empty list. The long commands in what a traveler or a giver of quests says are shown as the server prints them |
| **CL.11** | One confirm rule and one key table | the act list on the server; one helper for each client; `docs/help/tui.md`, `cockpit.md`, `space.md` | Q-53-7, Q-53-14; CL.2 | Every spending or ending act goes through the helper. A bound key missing from the help fails a test. **Built 2026-12-24:** the server's list of the acts is [acts.rs](../../crates/mush-proto/src/acts.rs), and `reference.json` takes it to the web and to Unity. A desk asks with its own figures, as before. What none has asked for stops on the way out of the client (`GameApp.press`, `TacSimSecondPress.GoesOut`, `goes_out` in the terminal), says what it does and waits for a second press. So the quick actions, the palette, the cards, the charts and the talk window need no rule of their own. A line that the player typed goes out at once, and so does a key of a fight or of the bridge. The posts of a haul and of an escort on the web, the refit on a key of the terminal's drawer and the fuel of Unity's sailing plan went out on one press until then. Each client has one helper: the quest dialog and the port drawer of the terminal had their own. Not on the list is an act that spends or ends something only at times, such as `+seat/activate` or a sailing plan filed whole that buys or departs, because the line does not tell: its desk asks. Since 2026-12-26 a departure is on the list. The key tables are `keyHelp.ts` on the web, the cards of `TacSimKeybindHelp` in Unity, and `tui.md`, `cockpit.md` and `space.md` for the terminal, each with a test that reads the code. The keys that fire at a neutral had Q-53-14 already |
| **CL.12** | Market facts | `port/bulletin.rs`; `port/proceeds.rs`; `mush-market/src/commands.rs` | Q-53-10, Q-53-11 | One cheap unit no longer prices a port. A story each for burn, delivery, locker move and a new captain shows the right cost |
| **CL.13** | Damage control and decoys | `space/bubble.rs`, `custody.rs`, `applier.rs`; `port/bay_work/`; `docs/help/space.md` | Q-53-12, Q-53-13; CL.8 | A patch is undone at check-in and quoted by the bay. Spent decoys survive a restart. **Built 2026-12-23:** B-219's fix had built the patch, and this unit adds the ship's mind: each think of a mind that has the ship puts a patch in hand for every critical hit, by the crew's own order ([applier.rs](../../crates/tacsim/src/space/applier.rs)). The decoy canisters are a row of her magazines, `decoys`, so they are kept, refitted and rearmed as those are, and a hull from the yard has none. One decoy is up at a time. **CL.13b, built 2026-12-24:** the canister is the good `decoy_canister`, which follows the torpedo in everything (every figure is provisional): 350 kg, 500 L and 3,000 cr, a works recipe of two a batch, and eight in stock on the yard board of Stickney Yards, which makes more (goods v11, recipes v6, lane v56). A rearm draws canisters from her hold and buys the rest from the workshop's stores, and a workshop makes none of its own |
| **CL.14** | Marks and looks | `quest/panel.rs`; `avatar.rs`; the quest and avatar code of each client | Q-53-17, Q-53-18 | The mark and its command call one function. One sample file of looks is read by all three clients' tests. `look` shows the server's line above the player's own section. **The look half is built 2026-12-23** (CL.14a): `look` asks a module for the line at each look, and only a player with a saved look has one. The sheet and the avatar window of each client show both parts. The clients drew some looks in different ways, and now follow the sample: the terminal's suit and trim, the web's mask, hood, hair and small pieces, and Unity's suits, hair and eyes. No outfit or swatch is named for a fleet or a side. The look is stored as `tacsim:avatar`, in the game's own namespace: no lock reads it, and a script reads it only when its owner may examine the player. **The marks half is built 2026-12-23** (CL.14b): the feed `tacsim.marks` (`marks.rs`) holds one mark for each person, with the command that it leads to. A quest's mark comes from the checks of `+quest/finish`, `+quest/offer` and `+quest/check`, the `$` from `may_offer`, which is the check of `+passage/offer`, and the `#` from the list of `+sortie/crew`. So only a captain with a ship alongside sees a `$`. A quest under way with nothing to do here has no mark any more. **B-569 is mended with it:** a person who gives quests, or takes them in, names the quest that is under way with the one who asks. With none open they say what else they have, by the check of their mark, or that they have no errand. Their card and their talk window have the mark, the server's line and its act, and no quest. |
| **CL.15** | Budgets | `web/vite.config.ts`; the studio and trade imports; the Caddy template; a file-length check | Q-53-27; CL.5 | The login page loads no studio code, and CI fails above 5 MB. **Built 2026-12-22 and 2026-12-23** (B-135): the budget counts minified bytes, the stricter reading of 5 MB, and the login page loads 2.49 MB. The studios, the windows over the scene with their parsers and planners (`economy.ts`, `tradePlans.ts`), and the mind workshop load when they are opened. The gateway gzips the client's files, and the Caddy file compresses. `long-files.toml` lists the 22 files above 10,000 lines, tests included |
| **CL.16** | One score for a match | `crates/tacsim/src/match_/replay.rs`; each client's replay and tally code | Q-53-19; CL.2 | One recorded match gives the same shots, hits and kills on all three clients, and the tally survives a reload |

**The way to the repository (CS.9, by Q-53-23 and Q-53-25).**
- **A program and no CI job.** GitHub takes at most 64 KB as the input of a job, and the lane pack alone has 275 KB.
  So a job could take a set only from a branch that somebody had pushed already. The program is
  `content-pr` (`crates/mush-content-pr/`), and [ops.md](../ops.md#content-pull-requests) says who runs it and with
  what. The three routes, their token and their settings are gone from the web listener.
- **The clients keep what they showed.** The program writes its answer in the form that the routes had, and each client
  reads it back. An answer about other files than the staged ones is not shown.
- **"Signed" is read as it is elsewhere in the studio:** every pack of the set carries the digest that Check gave it, and
  the program verifies it. The set as a whole has no signature. One would need a key in the game server.
- **The author's name is text that the set holds.** The program does not check it, and says so in no other way than the
  line itself. The key that sent the set is the proof, on a machine that takes sets over SSH.
- **One data file,** `crates/tacsim/content/shipped.json`, holds the pins of all pack files, of the goods table and of the three
  tools, and the lists of the packs that the game loads. The program refuses content that moves without its version, and
  so does the test over the folder. The build writes the lists into the code.
- **Tests that build an old version** of the lane, of Ceres or of Stickney start from a copy of it. They started from the
  shipped file, so every edit of that file broke them. The test of the gallery windows (B-570) starts from copies of the
  eleven packs that it raised.
- **`passengers/stickney_v1.json` is the text that shipped.** B-570 had signed it again under version 1, to pin the new
  Stickney Yards. A test that needs it beside newer packs moves the pins in its own copy.
- **A trial** raised all 96 packs that can be raised, edited four of them, and added a quest pack and a unit
  through the program. The game built. The tests of `tacsim`, and those of the server's boot and relays, passed but for
  the first gap. The gap of the samples is what failed on the web and in the test of Check.
- **A second trial** added the first cast of a mining site and of a relay depot, and a quest pack named `salvage_v1`. The
  boot puts each pack behind those that it requires, and the tests of an old world leave out the people of a place that it
  did not have. The tests of `tacsim`, and those of the server's boot, relays and studio, passed but for the next gap.
- **Both studios hold a set back** when a changed text has the version that ships, and one action raises the versions.
- **Gap:** a new person moves the object ids that come after them, and a fight in a test may then go another way. With the
  casts of the second trial, `gc11_a_scheduled_raid_arrives_declares_and_leaves_with_its_losses` failed in each run.
- **Gap:** some tests list the units of the game by class or by what `SIM UNIT` offers. So a new vehicle fails one test,
  and a new unit that an arena can field fails about eight. A developer adds it to those lists.
- **Gap:** the governed hardware pack stays at version 1. The economy takes a core recipe at no other version.
- **Gap:** a new mind, relay, arena or crew pack is pinned, and a developer still names it in the code. So is a new look, by one
  row in `crates/mush-pixel/src/look.rs`.
- **Gap:** five web tests hold a copy or a sample of shipped content. Two of them, and one Rust test that reads a sample, are
  mended by `UPDATE_STUDIO_FIXTURES=1`.
- **Gap:** `web/src/lib/tacsim/reference.json` is written from the packs (CL.6). A set that changes a price, a recipe or a
  unit in it fails the test `client_reference`, until somebody writes the file again with `TACSIM_BLESS=1`.
- **Gap:** a test that holds a number or a text of the design fails when a set changes it. That is its purpose, and it
  needs a developer.

**Which editor a file has on the web (CS.10a, by Q-53-24).** "Check" is the server's in every row, unless it
says otherwise.

| Files | Editors before | Only the first could | Only the second could | Checked by | Now |
|---|---|---|---|---|---|
| Units, `units/*.json` | Unit Designer; Ships & Units | start a design with its look and keep it in the world's registry (D-31-9); change the part in a mount; set a design's version | open every shipped and staged pack; class, mounts, heat, hit tables, drive, stowage, interior; the workspace and its pull request | both: the pack loader and the fielded catalog | **Ships & Units.** The three moved there. The designer is deleted, with its own draft, Undo, comparison, test hit and pull request form, which the studio has |
| Looks, `mush-pixel/looks/*.json` | the designer's look pane; Looks & Dolls | draw the model from any side; compare the look with its units by the game's own rules | open every shipped look; paint the doll, bind units, size, sprites | the first: the picture module, in the browser. The second: the look's parser and its model's name | **Looks & Dolls,** with the picture and that comparison. It keeps a field that it does not know, which it dropped before |
| Arenas, `arenas/*.json` | `ArenaStudio.svelte` in Components & Goods; Terrain & Arena Studio, inside a ground draft | open the arena's own file; spots, roads and spawns by name and number, the units, the presets, the advice on roads and fairness, a hold over ten minutes | the ground, the entry zones, the label; all by hand on the map; preview | the first: the pack loader. The second: `ground::check`, when it is staged | **Terrain & Arena Studio.** It opens the arena's file from where the old editor was, with the workspace, Check and Publish of the Content Studio. The controls moved into a panel beside the map, for a draft too. The old editor and its map are deleted |
| Ground drafts, `ground/*.draft.json` | Terrain & Arena Studio | | | `ground::check` | as it was |
| Minds | Content Studio, `minds/**`; Mind Workshop, a player's own minds in the world's store | | | the sandbox compiler; the `mind` service | both stay: they share no file. A house mind is read only in the studio until its set can be signed as one |
| Cast and lane | People, and Corridor; the Stations map | everything else in the two files | the people and the stalls of a room, on the map | the pack loader and the appliers | both stay: the map works on the same staged file, and is no editor of the rest |

Every other kind had one editor and keeps it: stations, quests, people, components, goods, tools, tariff, cabs, hulls and
recipes, relays, regions, outer bodies, raiders, scenarios and pickets. The raw JSON box opens them all.
`sky/golden.json` is written by scripts.

- **An arena that ships is built from its draft.** A test compares `arenas/<id>.json` with what
  `ground-pack build` makes of `ground/<id>.draft.json`. So an edit of the arena's file alone fails in a pull request.
  The studio says what the pull request needs:
  - Winter Valley: the draft with the same edit, which Export Draft writes. **Gap:** the workspace does not carry drafts,
    so the author puts that file into the checkout by hand.
  - Proving Ground and Mars Canyon: a change of the generator in `crates/tacsim/src/ground.rs`. Another test holds
    their drafts to what it writes, so an edited draft fails too.
- **A design goes to the registry, any other unit to the studio's shelf.** Publish does the first when the id starts with
  `tacsim.unit.design.` and the server does not ship that design yet. The picture module checks the look against its units
  first, because the registry keeps a look for good as it is sent.
- **A design has one digest, in its file and in the registry** (D-31-8). Check & Sign gives it the `requires` that the
  registry's own check does. It refuses another text of a version that this world has published.
- **A merged design does not stop a boot.** The registry keeps every version. Once the server ships the design, a boot
  leaves out, with a warning, each registry version that is below the shipped one or has another text. A registry
  version above the shipped one still takes its place.
- **The draft that the Unit Designer kept in a browser** is staged as the two files of a design, when the studio opens.

**Which editor a file has in Unity (CS.10b).** Unity had one editor for each kind already, and each is the web's
winner of the same name.

| Files | Editor in the window | Beside the web's |
|---|---|---|
| Units | Ships & Units | the same. Designs came with this unit: start one, set its version, publish it to the registry |
| Looks | Looks & Dolls | no picture, and no check of a look against its units: Unity has no picture module |
| Arenas | the arena view on the Components tab | the arena's file only. Unity has no Terrain & Arena Studio, so ground drafts are made on the web |
| Minds | Components, for `minds/**` | the same. A house mind is read only |
| Cast and lane | NPCs & Cast, and Corridor; the Stations map | the same: the map works on the same staged files |

- **Every public method is reached or gone.** Before, a call from the running client reached 1,222 of the studio's
  1,940 methods. Of the 570 public ones that only tests called, 528 now have a control, 39 are deleted, and two that
  only tests need are internal. The last is the avatar preview's, which is no part of this studio.
  `TacSimStudioReachTests` holds that.
- **The controls are one panel, `Tools`.** It lists the tools of the open tab, file and entry, with a box for each
  value. A repair lists its changes at the first press, and applies them at the second.
- **Deleted, with their tests:**
  - the heals of guns, ship fits, space mounts and a unit's loadout, and the full heal of a unit that runs the last.
    They put a stock name in place of an unknown one, or move a part, which Q-53-21 does not allow. The web still
    has them, with the changes shown first ([doc 34](34-content-studio.md) names the gap);
  - the region and goods repairs, which the web withdrew;
  - the corridor and raider wizards, whose files the game would never read;
  - functions that the web has no control for, or whose work another tool does.
- **An edit no longer drops a field that the editor does not know.** It did in a look and its sprites, in another sight
  for a unit, in the inputs of a chip, in the coverage of a relay, and in the presets of a ship fit, a sensor, a tool,
  the workshop tariff and the convoy. A test plants such a field in every shipped file.
- **Faults found on the way, and mended:**
  - The trade lane opened as a region, so its map of ports and routes was never seen.
  - Reconcile Drift, Sync Pins and Prepare changed the workspace and not the open file, so the next edit lost the change.
  - A new file came back into a cleared workspace with its next edit. So it did after `Restore Snapshot`.
  - The view of a station planned moves from the server's cast, over the author's own staged moves. It now starts
    from the staged cast, and lists who would move first (B-156).
  - A change to one part of a person or a shop wrote stock text into the parts that were left out.
  - The relay service opened on the Corridor tab, which cannot edit it.

**The shared numbers of the studio (CS.10c, by Q-53-5).** The golden file had 159 sections, and Rust read two.
- **Nine sections stay, and Rust reads each:** the odds of a shot, a beam against armor, a ship's laser, the
  sights under jamming (two), the relay service, the price of a refit, the governed cores, and the passages between
  outer bodies. The list of unread sections is gone: a section without a reader fails the test.
- **88 sections are dropped.** They held reports of the studio, and both clients have other tests of the functions.
- **62 sections are advice** that no rule of the server decides, and each held the only test of some function of one
  client or of both. They are in `web/src/lib/fixtures/studio_advice_parity.json`. That file holds the web and Unity to
  the same answer, and does not show that the answer is right. **Open:** by the letter of Q-53-5 they would be
  dropped too, and about 125 functions would then have no test.
- **The presets of the components go through the server's Check** (`studio_presets/component_presets.json`), as those of
  the encounter tools did before.
- **Faults found by the new readers, and mended:** both clients said that rubble dims a sight, and on the server it
  does not. The munitions good named no ammunition, so the server refused it. The three buttons that added a
  resource are gone, because the server fixes the commodity families at ten.
- **Copied diff text is a patch that git accepts** (B-396). It is in the studio's own layout, so it does not fit a file
  that was laid out by hand. The set for `content-pr` does. What Unity's File Diff shows with a filter is only for reading.
- **The studio sends no request that B-420 could limit.** CS.9 took those routes away.
- **The last hold of an arena can be removed on both clients.** The ground is then fought to elimination.

### 7.2 Waves and chains

- **Wave 0:** CL.0 then CL.1 then CL.2; and beside them CL.3, CL.4, CS.6 and CS.7.
- **Wave 1:** CL.5, CS.8, CL.12, CL.14, CL.16.
- **Wave 2:** CL.6, CL.7, CL.8, CS.9, CL.11, CL.15.
- **Wave 3:** CL.9, CL.10, CL.13, CS.10.
- **Not units:** Q-53-28 is a working rule, and the owner is still settling how a stack lands. CL.4 does the CI half of Q-53-29.
- **The trade chain:** CL.0, CL.1, CL.2, CL.5, CL.6, CL.7 and CL.9 write `economy.ts`,
  `TacsimPortModals.svelte` and Unity's economy files. They run one at a time, in that order. CL.5
  comes early because it deletes most of what the others would have to step around. CL.10, CL.11 and
  CL.15 also edit these files. CL.11 runs after CL.7 and CL.8, CL.15 after CL.11, and CL.10 after
  CL.9.
- **The studio chain:** CS.6, CS.8 and CS.10 share `content_studio.rs` and the healers. CS.7 and CS.9 share
  `workspace-pr.ts`.

## 8. What this survey did not check

- **Nothing was run live.** How a screen looks or feels was not judged, and no Unity editor was opened.
- **Balance was not measured.** The figures for repair, coolant and decoys were read, not played.
- **Art, models and sound** in the Unity client were not reviewed.
- **How many players use what** is unknown. There are almost none yet.
- **The older parts of the clients** were read only where new code meets them.
- **Security** was considered within each area. This was not a penetration test.
- **Docs 01 to 52** were searched for each new system. Not all were read in full.

## 9. Appendix: statements the code has made false

Line numbers are at `2f8cec7a2`. Some were already wrong before the period, and the row says so where that
was checked.

### Doc 34, Content Studio

| Where | It says | What is true |
|---|---|---|
| `34-content-studio.md:3` | "As built: CS.0a–CS.5e (PRs #223–#239 …)" | Eighteen commits changed the server module and seven the coordinator between 2026-12-03 and 2026-12-21. The doc was not touched. |
| `34-content-studio.md:7` | "Provide a staff-only web workbench under `web/src/components/WorldgenPanel.svelte`" | There are two workbenches. The Unity client has its own (`TacSimContentStudioModal.cs:14`). |
| `34-content-studio.md:9` | Content is partitioned between "the three existing studios and the new Content Studio" | The Content Studio now also edits stations, units, looks, minds, arenas and industry packs, on both clients. |
| `34-content-studio.md:13` | arenas belong to the Terrain and Arena Studio | `ArenaStudio.svelte` also edits them |
| `34-content-studio.md:14` | `units/*.json` and the looks belong to the Unit Designer | Content Studio reads, checks and publishes them too. |
| `34-content-studio.md:15` | `minds/**` belongs to the Mind Workshop | Content Studio edits scripts, envelopes and manifests too. |
| `34-content-studio.md:17` | spatial layout is edited by Room Drafts and by hand | The studio registry holds the station, site and relay neighborhoods and 15 regions, and both clients have a station layout editor. |
| `34-content-studio.md:18` | 52 station NPCs and 20 lore pools at 5 stations | 6 cast files with 54 NPCs and 11 lore pools; Isidis Concession is new |
| `34-content-studio.md:19` | 5 quest packs | 6; `guided_onboarding` is new |
| `34-content-studio.md:22` | lane v15, 11 ports, 12 locations, 20 routes | v55, 13 ports, 14 locations, 26 routes |
| `34-content-studio.md:23` | the relay service, conduct and scenarios files are "Out of Scope" and "kept hand-edited" | All three are registered, checked and published. |
| `34-content-studio.md:30` | four pills | eight (`web/src/components/ContentStudio.svelte:938-1022`) |
| `34-content-studio.md:33` | Every slice supports publish and "Download for Repo" | True on the web, but not complete. A third exit sends a pull request through `/api/content-studio/pr`. Unity has no download; with no token it copies a bundle to the clipboard (`TacSimContentStudioModal.cs:2842`). |
| `34-content-studio.md:36` | Publish raises the version and writes `tacsim:studio_seed:*` | it does neither; the key does not occur in `crates/` |
| `34-content-studio.md:39` | rules packs are written to a `tacsim:studio_rules` row "read at boot" and are "fieldable after restart" | They rebind the running catalog in memory and are lost at restart. No such row exists. |
| `34-content-studio.md:57` | `CrewDuty` stays mining, combat, recovery | the enum also has `Technician` (`crates/tacsim/src/detachment/crew/mod.rs:38`); the browser form still offers three |
| `34-content-studio.md:61` | new work goes into existing packs by default | true of the forms; the wizards make new packs |
| `34-content-studio.md:65` | pins live in `tests/shard_2/content.rs`, `tests/stations.rs` and `tests/sites.rs` | They are in `tests/domain_arena/content.rs`, `tests/domain_economy/stations.rs` and `tests/domain_economy/sites.rs`. |
| `34-content-studio.md:73-79` | four operations | five; `Read` is missing from the list |
| `34-content-studio.md:130-144` | 11-port catalog | 13 ports; `isidis_port` and `urvara_port` are missing |
| `34-content-studio.md:153` | a lock per section | section regenerate exists for six sections; no section lock was found |
| `34-content-studio.md:165-174` | "All 8 `SourceObjective` Forms", goods v3 | 12 kinds; goods is v10 |
| `34-content-studio.md:185` | `goods.json` is version 3 with 12 goods | It has 53 goods. |
| `34-content-studio.md:207` | the cascade updates the relay pack automatically | it goes one step deep, starts from the shipped bytes, and signing a second upstream pack can undo the first pin (B-047, reproduced in node) |

### Other design docs

| Where | It says | What is true |
|---|---|---|
| `02-connectivity.md:52` | `tower-http` with `compression-gzip` | The feature is enabled and no compression layer is installed. Since 2026-12-22 one is, on the web client's files (CL.15). |
| `02-connectivity.md:151` | "`Req` exists only for panel hydration" | the new desks are hydrated by `Line`. |
| `02-connectivity.md:161` | "the web client lazy-loads a panel component per module id" | No panel is loaded on demand. The app is one script. Since 2026-12-22 the studios and the heavy windows are (CL.15). |
| `15-comms-relay-backbone.md:81` and `:190` | market ticks travel on relay links, and Titan sees Luna's prices late | The bulletin reaches every port at the same moment, without the relay |
| `15c-comms-relay-retrospective.md:315` | market bulletins are a "Next" item, carried by the relay | A bulletin exists and does not use the relay. |
| `16-combat-arena.md:1170` | the replay picture "has its own five-key table" | Both clients have many more keys. |
| `16c-simulator-backlog.md:344` (T-91) | "no engine test reads `docs/help`" | several do: `crates/tacsim/src/arena/card.rs:2116`, `crates/tacsim/src/match_/report.rs:4414`, `crates/tacsim/src/match_/cockpit/tests.rs:2678`. T-91's number table is still not built as described. |
| `18-trade-run-vertical-slice.md:1642-1643` | a pilot's move out of the hold has nowhere to land | Pilots have port lockers, and the clients offer the move |
| `18-trade-run-vertical-slice.md:2531` and `10-tacsim-foundations.md:812` | "Until P-A lands `rate = 0` stays configured" | the deploy template sets `rate = 1000`, real motion (`deploy/instance/mushd.toml.tmpl:280`). The rule in the same sentence still stands. |
| `20-cut-notes.md:1124` | "Refit refusals also cover provisions in the hold" | Provisions stay aboard if they fit the target design (`crates/tacsim/src/port/refit.rs:205`). |
| `20-cut-notes.md:1131` | the refit "also refuses with provisions aboard" | The same. |
| `21-graphics-engine.md:513` | `v` swaps first person and overhead | three cameras. Older than the period. |
| `21-graphics-engine.md:515` | `g` sends `FIRE ALL` | `g` sends a list of `FIRE <mount>` when a full volley would cross the heat ceiling. `G` always sends `FIRE ALL` (`crates/mush-net-ssh/src/tui/pixel.rs:2397-2404`). |
| `21-graphics-engine.md:710`, D-21-13 | "mouse later" | an opt-in mouse exists for clicks and the wheel. There is no mouse-look. |
| `21a-graphics-engine-work-left-2026-10-23.md:173` | the SSH client parses no mouse events at all | It parses clicks and the wheel, off by default (`crates/mush-net-ssh/src/tui/keys.rs:457`) |
| `31-unit-designer-refit.md:229` | "Two exits: the repo and the instance", and "a person commits them" (`:231`) | A server with the coordinator enabled commits, and with the push switch it also pushes and opens the pull request. |
| `35-cut-notes.md:118` | "`+tac/decoy` is referenced in help but is not a switch" | it is a switch (`crates/tacsim/src/space/commands.rs:126-128`). |
| `35-ship-free-flight-combat-and-mining.md:43` | one 60 Hz docking integrator, "used by the server, the TUI and the web" | Unity runs its own copy, `DockingKinematics60Hz.cs`. True since 2026-11-17. |
| `35-ship-free-flight-combat-and-mining.md:95` | the five gates: lateral speed ≤ 150 mm/s, angular rates ≤ 1,500 mdeg/s, closure 50 to 500 mm/s, contact range 0 to 100 mm | the code has 300 mm/s, 500 mdeg/s, 100 to 800 mm/s and 0 to 500 mm (`crates/tacsim/src/space/docking.rs:38-44`, `:194-200`). The doc's own §8.3 (`:196-207`) has the right closure and range. Wrong before this period too. |
| `35-ship-free-flight-combat-and-mining.md:100` | D-35-19: `+helm/dock` starts under 5 m/s | the limit is 15 m/s (`crates/tacsim/src/space/docking.rs:34`). Wrong before this period too. |
| `35-ship-free-flight-combat-and-mining.md:340` | Q-35-B7: "Evasion and withdrawal from a bubble are a helm verb nobody has" | still true of the verb, but a hull can now break off from an operation's foes by distance and time (Q-50-62, `crates/tacsim/src/space/tick.rs:632`). |
| `37-ic-phase-closeout-2026-11-02.md:225` | the space view pushes feeds only after a player command, and `+tac/decoy` is not a switch | the tick pushes feeds on every bubble step (`crates/tacsim/src/space/tick.rs:5025`), and the switch exists. |
| `39-industry-production-chain.md:687` | `+yard/deliver` moves one good at a time | It also takes a comma list or `=all` (`crates/tacsim/src/port/works.rs:1482`) |
| `48-economy-and-production.md:105` and `:286` | NPC crew hire has "no wage charge" | hires are paid daily (`crates/tacsim/src/detachment/crew/wages.rs:1`, `docs/help/detachments.md:32`). EX.7 built this. |
| `48d-gemini-final-review.md:198` | C-19: the web's `port.trade` decoder does not match the server's schema | Fixed. The decoder reads the shipped real frame (`web/src/lib/tacsim/trade.ts:645`), and a server test pins it. |
| `48d-gemini-final-review.md:329` (M-32) | the studio omits `space/mounts.json`, `space/fits.json` and `units/raider_heavy.json` | All three are registered now. The other half of M-32 was not checked here. |
| `48d-gemini-final-review.md:330` | M-33: `+tac/decoy` is unexposed and spent decoys are not kept | exposed now; the second half is still true. |
| `49-cut-notes.md:1403` | the studio's listing of the two space packs is left for later | The studio lists both (`crates/tacsim/src/content_studio.rs:376`). Ships still read only the compiled-in content, though Publish says "hot-reloaded" |
| `49-cut-notes.md:1695` | `+coop/refit` refills for free | It carries the old stores across and does not refill (`crates/tacsim/src/port/refit.rs:22`). Wrong before the period too |
| `49-cut-notes.md:1817-1818` | "a bay repair leaves her crits" | A bay repair clears them (`crates/tacsim/src/port/bay_work/mod.rs:899`). Wrong before the period too |
| `49-cut-notes.md:1923` | "Decoys are not counted. A decoy is the pilot's to launch (`+tac/decoy`)" | The verb did not exist then. It does now, so the survival figures leave out a tool pilots have |
| `README.md:184` | Doc 21 is at Draft 0.23 | the document's head says Draft 0.26. |
| `README.md:193` | "Cuts CS.0a–CS.4", four sub-pills, `Catalog`, `Check`, `Publish` and `Assist` | See the rows above. |

### Doc 43 and the flaky-test list

| Where | It says | What is true |
|---|---|---|
| `43-testing-strategy.md:90` | Web: "80 vitest files, ~876 cases, 9 mounted-component tests", 1.4 min, "no browser" | 252 files and 2,708 tests; 92 files opt into jsdom; the job takes 6.2 min; the browser smoke exists. The row is dated 2026-11-03. The table has no Unity row; CI runs 1,917 Unity tests. |
| `43-testing-strategy.md:98` | "no cancellation of a superseded run" | Pull-request runs are cancelled when superseded; waiting main runs are replaced. The matrix run has 26 jobs. |
| `43-testing-strategy.md:541` | TS.15: "pushes to main keep every run" | A main push that is superseded while it waits leaves no run (`.github/workflows/ci.yml:95`; D-43-14 as amended 2026-12-19). |
| `43-testing-strategy.md:638-639` | "pushes to main, the schedule and dispatches keep every run" | Only dispatches do. There is no `schedule` trigger any more. |
| `43-testing-strategy.md:700-703` | "the `web` job runs `npm` only" and "builds no Rust (1.4 min)" | It installs the Rust toolchain and builds the WebAssembly picture module (`ci.yml:1760-1788`). |
| `43-testing-strategy.md:866-870` | TS.7 scans the TUI and the web client | It scans Unity's runtime scripts too (`client_verbs.rs:39-43`). |
| `docs/flaky-tests.md:32-34` | rows 22 to 28 were fixed as added, "so the known list stays empty" | Nine tests have been reported since; none was added. |
| `docs/flaky-tests.md:53` (row 12) | FIXED | `server_unit::a_gateway_started_before_its_server…` failed 1 of 34 soak passes on 2026-12-21 (run 50749870974). The cause was not read. |

### Interface, operations and readme files

| Where | It says | What is true |
|---|---|---|
| `README.md:20` | Ways to play: SSH, TUI, web, Discord | The Unity 3D client is missing. The server can advertise its builds on the login page (`/api/client-downloads`). |
| `README.md:21` | "a web Content Studio" | Web and Unity. |
| `docs/interface/02-implementation-plan.md:1424` | "a row action is always a Prefill" | Desk rows on the web send at once. True only of the generic view renderer. |
| `docs/interface/02-implementation-plan.md:2301` (D-I-18) | a probe enforces the rule "in both clients" | the web action bar sends mutating lines on a bare digit. |
| `docs/interface/02-implementation-plan.md:2331` (D-I-21) | "the client never holds a runnable mutating token" | offer chips do. |
| `docs/interface/README.md:3` | the client surfaces are line mode, the TUI and the web client | Unity is a client with its own HUD and desks, and no interface doc covers it. Discord is listed only in the table. |
| `docs/ops.md` | says nothing of a content pull request service | the gateway has one, with a repository path, a token and a push flag |
| `web/README.md:37` | vitest runs with "no jsdom, no setup file" | Node is still the default environment, but 92 test files opt into jsdom. |
| `web/README.md:433-436` | "there is no component-render harness on this client" | `svelteTesting()` is in `web/vite.config.ts` and components are mounted in tests. |

### The help pages

| Where | It says | What is true |
|---|---|---|
| `docs/help/cockpit.md:341` | "Nothing is refused." | The server refuses nothing, but the web, Unity and terminal fire keys and buttons do nothing on a friendly or neutral lock. |
| `docs/help/cockpit.md:805` | "`v` again for the view from the seat" | `v` goes seat, overhead, 2.5D, seat (`pixel.rs:2378`). Older than the period (doc 30 WG.6). |
| `docs/help/cockpit.md:808` | `g` is "a volley (`FIRE ALL`)" | `g` sends a heat-picked list of `FIRE <mount>` when a full volley would cross the ceiling, and sends nothing on a neutral or friendly lock. `G` is the plain volley (`pixel.rs:2397-2404`). |
| `docs/help/cockpit.md:820` | "every other key does nothing while you are at the controls" | `G`, `K`, `A`, `S`, `Tab`, `F`, `l`, `m`, `n`, `z`, `y`, `N`, `b`, `+`, `-` and Shift+1 to 4 act (`pixel.rs:2404-2560`). Some of these are older than the period. |
| `docs/help/field.md:118` | the void lasts "before the leader's next command" | true on the server, but a client's own background query counts as that command. The page should say so until Q-53-9 is settled. |
| `docs/help/quests.md` (whole page) | no mention of markers | the page never explains `!`, `?`, `$` and `#`, nor that some Ceres offers show no marker for a new pilot. |
| `docs/help/simulator.md:491-497` | the TUI "steps from keyframe to keyframe"; the web "plays at the arena's own speed" | The web has 0.5x, 1x, 2x and 4x (`ReplayScreen.svelte:274`) and hit and wreck jumps. |
| `docs/help/space.md:9` | the control channels are `movement`, `sensors` and `fire`, and `command` controls all three | there are five: also `damage_control` and `flight_ops` (`crates/tacsim/src/space/commands.rs:215-230`). |
| `docs/help/space.md:16-72` | lists the `+helm` commands | `+helm/repair` and `+helm/coolant` are missing. |
| `docs/help/space.md:43` | `+helm/guidance` sets a flight-computer mode | a mode word is refused unless the ship is in decoupled free flight (`crates/tacsim/src/space/commands.rs:2268-2281`). The page does not say so. |
| `docs/help/space.md:74-111` | lists the `+tac` commands, and `:76` lists the switches each channel grants | `+tac/decoy` is missing from both. |
| `docs/help/space.md:116` | names the terminal's MOUNTS column but no key | the canopy and the holo-tank have about 20 keys, and no help page lists them. |
| `docs/help/trade.md:45` | prices: "Read them where you stand with `+market/list`" | The graphical clients also show every port's best daily prices from anywhere. |
| `docs/help/tui.md:63-115` (the key tables) | The full list of keys | Missing: `F10`, `F11`, `F12`, `Ctrl+B`, `Ctrl+F`, `Ctrl+T`, `Ctrl+Y`, Alt+Shift+X. Ctrl+B, Ctrl+F and Ctrl+Y work in nav mode only. The in-game help overlay names `F10` only (`app.rs:10798`). |
| `docs/help/tui.md:110-114` | `Ctrl-G` draws the chart, a replay or the damage page | On the scene screen it also opens the station walk, or the canopy from the helm (`app.rs:3883`). Older than the period. |
| `docs/help/tui.md:117` | "A single key in nav mode never sends anything that changes the world", with walking and the cockpit as the only exceptions | In the trade drawer one key files supply buys, moves locker lots, and pauses or resumes the sailing plan (`port_walk.rs:6248`, `:6561`, `:6582`, `:7070`). |
| `docs/help/tui.md:138` | Enter in the palette puts the entry in the box | local entries such as opening a desk act at once (`app.rs:7575`). |
| `docs/help/tui.md:140-142` | The TUI's own commands are `/clear`, `/help`, `/history`, `/notui` | Also `/quests` and `/minds` (`app.rs:512`), and `/mouse`, which the palette does not list either (`app.rs:5737`). |
| `docs/help/tui.md:265-272` | The replay picture's keys are Space, `f`, `,`, `.`, `[`, `]`, `u`, `x`, Esc | Also `n`/`N` (hits and wrecks), `w`/`W` (wrecks), `g`, `C`, `r`, `<`, arrows, Home and End (`app.rs:4476`, `pixel.rs:1756`). |
| `docs/help/works.md:14`, `:32`, `:56` | the only form is `<order>=<good> <qty>` | A comma-separated list and `=all` also work. |

### Comments and content

These are not docs, but a reader or another tool will copy them.

| Where | It says | What is true |
|---|---|---|
| `crates/tacsim/content/crew/ceres.json:35`, `:89`, `:128` | "Hiring currently has no wage charge" | A hire is paid 10 or 20 cr an IC day (`docs/help/detachments.md:32`). Older than the period; an NPC may still say it. |
| `crates/tacsim/content/quests/guided_onboarding.json:4` | version 3 | The refit text changed and the version did not, so a world that already applied version 3 keeps the old instructions, with no notice at boot. |
| `crates/tacsim/src/port/bulletin.rs:82` (comment) | "publications occur strictly once per IC day" | Not on a day whose bulletin was published with an authored ask sold out. |
| `crates/tacsim/src/port/proceeds.rs:497` (comment) | the cost is updated "for every settled player sale out of a hold" | Not for a personal ask with no share or basis (`crates/mush-market/src/trade.rs`, `settled_sale` returns first). |
| `crates/tacsim/src/port/bay_work/jobs.rs:665` (comment) | space critical hits are "healed only by" a repair order | `+helm/repair` also removes them. |
| `crates/mush-net-ssh/src/tui/app.rs:1215`, `:1755` (comments) | over SSH the feed list never arrives | It is seeded on entry to `@tui` (`crates/mush-net-ssh/src/server.rs:2855`). |
| `crates/tacsim/tests/domain_world/vehicles.rs:1749` (test name) | the refit "refuses ... with provisions" | The same test now asserts that provisions stay aboard. |
| `crates/tacsim/src/port/families.rs:4` | "Nine production families" | `register` in the same file makes eighteen. |
| `crates/tacsim/src/arena/ledger.rs:72` | ends at "thirty-five" kinds | the word table has 38. |
| `crates/tacsim/src/definitions/content.rs:1295` | "the eleven are shipped content" | the function below it layers 22 tables. |
| `crates/mush-campaign/src/seat.rs:18` | the driver token is "derived from the seat's own coordinates" | lines 417-430 of the same file say that is only the seed. The server mints the token with a nonce folded in. |
| `web/src/components/CockpitScreen.svelte:22-27` | the picture's keys are "the one place this tab SENDS an order"; F1 to F6 "prefill `ORDER` ... never sent" | The cockpit screen has 63 `app.helm(` call sites and sends orders directly. |
| `unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimKeybindHelp.cs:97` | "[F8] Content Studio" | The key is Shift+F8 (`TacSimContentStudioModal.cs:396`). |
| `crates/mush-net-ssh/src/tui/world_desk.rs:3` and `squad_desk.rs:3` | the desks open on `Alt+w` and `Alt+s` | F12 and Ctrl+B (code comments, not docs). |
| `crates/tacsim/src/quest/panel.rs:1` | the markers are quest markers | the list also holds passengers and crew for hire (code comment). |
| `web/src/components/ContentStudio.svelte:3` (code comment) | four sub-tabs | eight |
| `web/src/lib/content/pr-readiness.ts:841-850` (text put in pull requests) | recommends `--test content_packs`, `unit_catalog` and `minds` | none of these test targets exists in `crates/tacsim/tests` |
| Code comments: `crates/tacsim/src/content_studio.rs:17-19` and `crates/mush-proto/src/invoke.rs`, on `Publish` | rules packs are kept "for next boot" | They are not kept. |
| Code comment: `crates/mush-net-web/src/content_pr.rs:22` | "every request runs inside a dedicated temporary `git worktree`" | Only `/pr` does. |
| `web/src/lib/content/twin-parity-golden.test.ts:2` and `TacSimTwinParityGoldenTests.cs:2` | the fixture is in `crates/tacsim/tests/fixtures/` | It is in `crates/tacsim/tests/support/`. |
