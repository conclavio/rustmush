# The port feeds: rules for a client author

Five feeds send a player's port business as JSON, so that a client does not have to read the text of
a command: `port.industry`, `port.finance`, `port.fleet`, `port.operations` and `port.network`. They
follow one set of rules, and this page is that set. The code that keeps it is
`crates/tacsim/src/port_feed_wire.rs`.

**A sample of each feed** is in `web/src/lib/fixtures/port/`: `port_industry.json`,
`port_finance.json`, `port_fleet.json`, `port_operations.json` and `port_network.json`. Each is the
engine's answer to a request for every section, by a captain with real business: a work order, a
passenger, a claimed block, a leased rig, accounts, a debt, a relay grant, an order in flight and one
to obey. A test holds the keys and the kinds of value in each file to the frame that the server sends
today, so write a decoder against them. It is `port_feed_samples_match_the_live_frames` in
`crates/tacsim/tests/domain_world/port_feed_samples.rs`, and `TACSIM_BLESS=1` rewrites the files.

What that captain has none of is in ten more files, each with only the sections it is about:

| File | Shows |
| --- | --- |
| `port_industry_bay.json` | A ship in the bay with work under way and loose material aboard, and an order to collect |
| `port_industry_workshop.json` | A shot-up rig in a workshop: her parts, what her work costs, the loose parts that fit her, and where she can be stowed |
| `port_industry_recipe.json` | One hull at the yard, asked for by `recipe`: the quote of an order, and her price for an organization |
| `port_industry_core_shop.json` | The fitting shop to a player who stands at its counter with a core in hand, a hull of theirs there and an offer that they made |
| `port_fleet_under_way.json` | A passage under way, and a sailing plan's log |
| `port_fleet_held.json` | A sailing plan that is held, with a step of each `kind`, berth arrears, a player in processing after capture, and a passenger delivered |
| `port_operations_field.json` | A rig at work under a plan, a rig that the player owns, a block under a paper, and a field operation |
| `port_operations_salvage.json` | A hull under tow in space, with a salvage claim filed on her |
| `port_operations_end_user.json` | The Registry's end-user register, to a player who may apply |
| `port_network_operator.json` | The relays to a reader who acts for the organization that operates them: `representation`, and the `endpoints` of each link |

Some objects have a `kind`, and other keys for each one. These kinds are in no sample:

| Object | `kind` | Keys beside it |
| --- | --- | --- |
| `crew_status.location` | `unit` | `unit_id`, `unit_name` |
| | `carrier` | `hull_id`, `hull_name` |
| | `stranded` | `unit_id`, `unit_name`, `site`, `port_name` |
| | `port` | `port`, `venue`, `port_name` |
| | `captured` | `carrier_id`, `captor_id`, `since_ic`, `extract_from_ic` |
| `crew_status.hold` | `captured` | `carrier_id` |
| | `pickup` | none |
| A `job` in the bay | `rebuild` | `section` |
| | `mend`, `unjam` | `component` |
| | `rearm` | `component`, `rounds`, `good`, `units` |
| | `magazine` | `mount`, `rounds`, `good`, `units` |
| | `crit` | `crit`: `"PdcOffline"` (point defense) or `"SensorDegraded"` (sensors) |

There are no generated TypeScript types for these frames. The server builds them as JSON and not from
Rust structs, so a set of types would be a second copy that nothing compares with the first. The
sample files are the contract.

The feeds that clients already read are older than this page and do not follow all of it.
[The last section](#porttrade) says where `port.trade`, the nearest of them, differs. The others are
not covered here.

## Asking

- **A feed is asked for, never pushed.** The client sends `PanelSubscribe` with the feed's name and
  a JSON object of parameters, over a signed-in connection. The answer is one `Panel` keyframe with
  the whole answer in it. Ask again to refresh. [`panel.changed`](#when-to-ask-again-panelchanged),
  which is pushed, says when.
- **`sections` says what to send.** It is a list of section names, and only those are built and sent.
  Leave it out, or send `[]`, and the answer is the header alone. Name only what is on the screen.
- **Every parameter is optional.** The parameters may take 256 bytes at most.
- **A mistake is refused.** An unknown parameter, a value of the wrong type or an unknown section name
  gets one fixed line, such as `Invalid port fleet query.`, and no frame.
- **Requests have an allowance of their own**: 30 at once, and 10 a second after that, on one
  connection. Every query counts, one for a content pack or a page of history too, and typed commands
  do not. A request beyond it gets one line over the web socket and no answer at all over SSH, so stop
  waiting after some seconds.

```json
{ "sections": ["passengers"], "include_completed_passengers": true }
```

| Feed | Sections |
| --- | --- |
| `port.industry` | `facilities`, `recipes`, `orders`, `bay`, `core_shop` |
| `port.finance` | `credit`, `accounts`, `coop`, `obligations`, `contracts`, `market_history`, `order_depth` |
| `port.fleet` | `hulls`, `passengers`, `crew_status` |
| `port.operations` | `license`, `end_user`, `rigs`, `claims`, `salvage`, `open_fields`, `active_fields`, `tickets` |
| `port.network` | `relays`, `envelopes`, `factions`, `my_memberships`, `regions`, `stances` |

Every other parameter changes only the sections named here. The other sections stay as they are.

| Feed | Parameter | Changes | What it does |
| --- | --- | --- | --- |
| `port.industry` | `include_closed` | `orders` | Adds closed orders |
| | `recipe` | `recipes` | Only this recipe, by its code, with [what an order of it takes](#the-works-and-the-yard) |
| | `quantity` | `recipes` | How many runs of that recipe the `quote` is for. One when it is left out |
| | `hull_id` | `bay` | Only this hull, if `+bay` would tell the player of her, and [all of her row](#the-bay) |
| | `include_every_organization` | `orders`, `bay` | Adds the business of every organization. Staff only |
| `port.finance` | `good` | `market_history`, `order_depth` | Only this good, by its code |
| | `include_closed_accounts` | `accounts` | Adds closed accounts |
| | `include_terminal_contracts` | `contracts` | Adds finished contracts |
| | `include_every_organization` | `accounts`, `obligations`, `contracts` | Adds the business of every organization. Staff only |
| `port.fleet` | `hull_id` | `hulls` | Only this hull, if the player may see it |
| | `include_completed_orders` | `hulls` | Adds the finished steps of each sailing plan |
| | `include_completed_passengers` | `passengers` | Adds finished bookings |
| `port.operations` | `site` | `claims`, `salvage`, `open_fields` | Only this site, by its `port` key |
| | `own_claims_only` | `claims` | Only the player's own and their organizations' |
| | `include_lapsed_claims` | `claims` | Adds claims that have lapsed |
| | `include_returned_leases` | `rigs` | Adds leases of returned rigs |
| | `include_closed_tickets` | `tickets` | Adds closed tickets |
| `port.network` | `include_terminal_envelopes` | `envelopes` | Adds finished orders and reports, and orders that a newer one replaced |
| | `faction` | `factions` | Only this faction, by name or alias |
| | `faction_id` | `factions` | Only this faction, by number. Staff only |
| | `region_id` | `regions` | Only this region |

## When to ask again: `panel.changed`

`panel.changed` is the one feed on this page that the server pushes. It carries no data. It says
which sections changed for this player:

```json
{
  "schema": { "id": "panel.changed", "version": 1, "retain": "latest" },
  "started_utc": 1797967200,
  "revisions": { "port.fleet/hulls": 12, "port.finance/credit": 3 }
}
```

| Key | Meaning |
| --- | --- |
| `schema` | `"retain": "latest"` says that only the newest frame counts. A resume brings that one and none before it. |
| `started_utc` | When the server began to count for this player. |
| `revisions` | How often each section has changed for this player since then, by the feed's name, a slash and the section's. Every section that has changed is in it, not only the new ones. One that is missing has not changed, and its number is 0. |

**Few sections are counted yet.** The table fills up as they come, and the header of an answer will
then carry the number of each section in it. Of a section that is not in the table no change is told.

| Section | Its number goes up when |
| --- | --- |
| `port.industry/orders` | An order that the player reads was booked or written: its draft has landed, a delivery or a collection was sent off or has landed, the output has come, it is closed, the hull that it made is ready. Within some seconds it is told too when the work begins or ends, and when bought goods come into the escrow. The progress of work that goes on is not told, nor a change of what somebody sells or of the fee |
| `port.industry/core_shop` | The counter has taken an order of the player's, reached another stage of it or ended it, and an offer that names them was made, replaced, withdrawn or taken. A core that changes hands in another way is not told, nor what stands in the way of an act |
| `port.industry/bay` | The bay has written something down of a hull whose row the player reads: an order taken, waiting, done or canceled, a berthing or a stow, a part taken off, a scrap, a bale's return. To somebody who only stands by her it is told when `+bay` would print something new for them, and when a berthing or a stow takes her out of their room. To one who works on her by a grant over that hull alone it is told only what becomes of their own order. Damage done elsewhere, goods moved in the hold and a sale of the hull are not told |

The rules for a client:

- **Keep the number beside each section, and compare for "different", not for "larger".** When the
  frame shows another number than the one you hold, the section is old. Ask for it if it is on the
  screen, and otherwise when it next is.
- **When `started_utc` is another one than before, everything you hold is old,** even where the
  numbers agree. The count begins again when a player comes back after they left the game, and when
  the server restarts.
- **Every new connection gets a frame within about a second,** even when nothing has changed: after a
  login, after a resume, and when the server is back after a restart. `revisions` is empty if
  nothing has changed since `started_utc`. Compare what you hold with it as with any other frame.
- **While the server cannot write its store, no frame comes.** After a new login or a refused resume,
  take what you hold for old until the first frame has come.
- **Before the first frame you have no `started_utc` to compare with.** Take the one in that frame as
  the start for what you asked for while you waited, and compare only the numbers.
- **An answer is at least as new as the frame that you ask on,** even when you ask at once.
- **At most one frame comes in a second.** Apart from the first frame of a new connection, which goes
  to the player's other connections too, none comes when nothing has changed.
- **A frame can come for nothing.** The new answer may then be the one you hold, so do not tell the
  player that something changed.
- **The numbers belong to the character.** Each of their connections gets the same frame.
- **There is nothing to ask for.** A `PanelSubscribe` for `panel.changed` gets one line and no frame.

## The header

Every frame starts with the same keys, whatever sections were asked for.

| Key | Meaning |
| --- | --- |
| `schema` | `{ "id": "port.fleet", "version": 1 }`. Refuse a version you do not know. |
| `enabled` | `false` where the game is switched off. Then nothing but `schema` follows. |
| `params` | The parameters as the client sent them, or `{}`. They say which request this answers, when a client asks one feed for two things at once. |
| `now_ic`, `now_utc` | The two clocks when the frame was made. |
| `port`, `venue`, `port_name` | The port the player stands in, or three nulls. |
| `aboard_docked_port_name` | The name of the port, when the player is aboard a ship that is docked there. |

**A new key or a new section does not raise the version.** Only a change to what is there does. So a
client can be older than the server: leave a key that you do not know unread, and do not refuse the
frame for it.

A feed may add header values of its own. `port.fleet` adds `active_hull_id`, the ship to show first,
and `commanded_hull_id`, the ship that `+ship` acts on, and with it `/order`, `/orders`, `/undock`,
`/lift`, `/plan`, `/hold` and `/board`. They can differ. `+ship/leave` leaves the ship that the player
is aboard, whichever that is.

## A ship and her crew

These rules are for `port.fleet`. Each flag is the answer of the check that the command itself makes,
and the text beside it is the line with which the command would refuse. **A row without
`is_commanded` is the exception:** its text names the ship that the commands would act on. They do
not refuse there. They edit or launch that other ship, so send none for this row.

- **`can_order`, `can_undock`**: whether `+ship/order` and `+ship/undock` take this ship from the reader
  now. Only the row with `is_commanded` can say yes. What is typed is checked later: the step, or the
  destination with its stores, load and bay. `can_undock` also says no for a ship on sale, or one with
  goods still promised into or out of her hold.
- **`may_trade_hold`**: whether the reader may buy and sell from her hold, by `+market` or by a step of
  a plan. A pilot of an organization's ship may fly her without it.
- **`berth_arrears`** is what is owed for her berths at every port. It is null for a reader who is not
  the debtor and does not act for the organization that is. `+debts` lists only a player's own debts,
  so an organization's arrears show here and not there.
- **`can_extract`** in `crew_status`: whether `+sortie/extract` is open. For a captive it opens at
  `extract_from_ic` of the `location`.
- **A captive** still sees the ships that are theirs, and none that they only had a station on.

## Rigs and salvage

These rules are for `port.operations`.

- **`standing` of a rig** is `"lease"` or `"title"`. A rig held by title is the reader's own, or their
  organization's when they act for it, and it is listed while it rides in or works from a ship that is
  theirs to run. It has no lease, so `lease_id`, `status`, the term, the fee, the deposit and the rest
  of what a lease has are null. A rig that somebody else leased into the reader's ship is not listed.
- **`slot` of a rig** is the number that `+tv/<slot>` takes. A rig held by title keeps the slot that it
  launched from while it is out, so one that is stowed after it can have a number past the bay's own
  slots. In a workshop it has no slot, and it is not listed until it is in a ship again.
- **`open_fields`** has a row for each site where a field is open, whoever is in it. `active_fields`
  has only the fields that the reader takes part in.
- **`custody`** has a row for each salvaged hull that `+salvage` lists for the reader. `roles` says why,
  with any of `"custodian"` (they hold her), `"title"` (they answer for the title she had),
  `"landholder"` (she lay on their block) and `"evidence"` (they hold evidence of the recovery). It is
  empty for somebody who was only told of the claim.
- **Only the custodian reads** `carrier_id`, `recovered_by_id`, `recovered_ic` and `left_ic`. They are
  null for the others, because `+salvage` does not print them.
- **`in_space`** is true for a hull under tow that is not at a port yet. Its `site` is null then, and
  once it is docked `site` is the key of that port, which need not be a place that can be mined.
- **`claim_window_ends_utc`** is when the contest window of the claim ends, in real time, so count down
  against `now_utc`. It is null while `claim_window_paused` is true, when nobody knows it. With a
  `claim_status` of `"filed"`, no end and no pause, the window has closed. `claim_contest_count` is how
  many have contested the claim.
- **The end of the window alone passes no title.** A claim that no contest has defeated is settled after
  it, but not while `in_space` is true: a port must have her first, and letting her go before that
  withdraws the claim. It also waits while an organization's hull is leased or chartered, and while a
  field is open at the site. The custodian has the title when the row is gone and she is listed as theirs.

## Relays, orders and holds

These rules are for `port.network`.

- **`can_use`** of a link: whether it takes what the reader sends. A right to use the link is not
  enough. It is false while the operator suspends the reader's service, and on every link while
  `representation` is not `valid`. Whether the link works at all is its `state`.
- **`service`** is how the operator serves the reader on that link: `"served"`, `"throttled"` (one class
  lower) or `"suspended"`. `service_class` is the class of their new traffic, `"sovereign"`,
  `"priority"`, `"standard"` or `"deferred"`, and null while the service is suspended. `service_text`
  says why the service is less than full, a line for each cause, as `+relay/status` does.
- **`representation`** is the organization that the reader chose to speak for with `+relay/represent`, or
  null when they speak for themselves. When `valid` is false they have lost the right to. Everything they
  send is then refused, with the line in `blocked_text`, until they choose again.
- **`player_text`** of an order is what it says. The one who sent it and the one who got it both read it.
- **`standing`** of an order: whether the reader is under it. An order stands from its arrival, also when
  its `state` is `"acknowledged"`, until a newer one from the same sender replaces it or until 30 IC days
  after `issued_ic`. At that limit it ends and its row is gone, also with `include_terminal_envelopes`. A
  report never stands. `standing` is null for an order that the reader sent, because nothing tells them
  what became of it.
- **`contact`** of a report is the contact it hands over.
- **A covert hold** of a region is in `control` for the officers of the faction that holds it, and for
  staff. To everybody else the region looks as if there were no such hold.

## Null, absent and unreadable

- **`null` means "not for you" or "does not apply".** The feed does not say which of the two.
- **An absent section was not asked for.** It is not an empty one.
- **`"record_unreadable": true` means that the server could not read the record behind that object.**
  Show "cannot be read". Every field that comes from the record is then null or absent, and nobody
  knows its value, so never show zero, "no" or "none". A field that comes from somewhere else still
  holds: in a row of `bay` the hull's name, port, right, condition and parts, and in `voyage` the
  `passage`.

Three places need a rule of their own:

- **A list can carry the flag**: `orders` and the `offers` of `core_shop` in `port.industry`, `hulls`, `passengers`, `rigs`, `claims`,
  `known_salvage`, `custody`, `open_fields` and `active_fields`. When it is true, `total` is null
  and rows may be missing, so do not say how many there are. The rows that were sent are good. With
  `orders`, `open_contract_count` is null too, unless the missing order is known to be closed or to
  be booked by somebody else.
  In `active_fields`, `open_fields`, `claims`, `salvage` and `passengers` nobody can tell whose the missing row is,
  so every player gets the flag, and it does not mean that the row is theirs. While the server
  holds its records of space for repair, `custody` alone is marked, because the hulls under tow are
  missing. With `passengers` no row is sent then, because one booking that cannot be read makes the
  whole book unreadable.
- **A row of `claims` can carry it for one block.** The row then names the block and its site, and the
  rest is null. It is sent also when the client asked for the player's own claims only, because it may
  be one of them. Do not show the block as open ground.
- **A row of `orders` in `port.industry`** is made from several records, and the flag says that at
  least one of them cannot be read: the work order, the materials delivered to it, or, once there is
  something to collect, the goods. Every `can_*` is then false. Only what comes from the lost record is
  null: `delivered` and `shortfall` of a line of the `bill` when the materials or the work order do
  not read, and `phase`, `phase_text`, `progress_units` and `total_units` when what decides them does
  not. A value that is not null is good. A closed or delivered order keeps its `phase` whatever is
  lost.

The materials are read only while they lie in the escrow: before the work starts, and after a cancel or
a failure until they are collected. The work uses them up, so an order that is running or done shows its
`bill` as delivered in full. A closed one shows null.

In `facilities` only `free_slots` is null then. `may_order` still holds, because an order waits in
line for a slot. A `coop` that is `{ "record_unreadable": true }` and nothing else is not a player who
never enrolled.

Some records that cannot be read are still left out without a word. The server drops them when it
starts and logs each one, or can no longer tell whose they are:

- `port.industry`: a facility, and an order whose contract no longer says who booked it.
- `port.finance`: an account, a debt, a contract, a price series, and an offer in `order_depth`.
- `port.fleet`: the crew record behind `crew_status`, which is then null.
- `port.operations`: a rig lease that no longer names its pilot, and a ticket.
- `port.network`: a faction, a membership, a stance, who holds a region, a relay link, and an order or
  report.
- In every feed, a port whose own map does not read, with the ships and rooms that are listed in it.

## What the player may do

Each of these flags is the answer of the command's own check. When it is false, the text beside it is
the reason, in the words of the command. A command can still refuse what only the moment decides, such
as a second act while the first is being recorded. [The bay](#the-bay) and
[the fitting shop](#the-fitting-shop) have tables of their own:

| Object | Flag | Reason | The command |
| --- | --- | --- | --- |
| A row of `orders` | `can_deliver` | `deliver_blocked_text` | `+works/deliver <order>=all`, or `+yard` |
| | `can_buy` | `buy_blocked_text` | `+works/buy <order>`, which buys for the first line of the bill that is short |
| A line of its `bill` | `can_buy` | `buy_blocked_text` | `+works/buy <order>=<good>` |
| A row of `orders` | `can_collect` | `collect_blocked_text` | `+works/collect <order>` |
| | `can_cancel` | `cancel_blocked_text` | `+works/cancel <order>` |
| A facility | `may_order` | `order_blocked_text` | `+works/order <recipe>`, for the player |
| | `may_order_for_operator` | `order_for_operator_blocked_text` | The same with `=<org>`, for the facility's operator. Null to those who do not act for it |
| A row of `organizations` in the `fund` of a recipe | `can_fund` | `fund_blocked_text` | `+yard/fund <recipe>=org:<organization_id>` |
| `end_user` in `port.operations` | `can_apply` | `apply_blocked_text` | `+enduser/apply go` |
| A row of `obligations` in `port.finance` | `can_pay` | `pay_blocked_text` | `+debts/pay <id>` |

## The works and the yard

`recipes` is what the `works` and the `yard` of `facilities` make, under the same two keys. It is long
and almost never changes, so ask for it once at each port. A recipe's `max_order_qty` is the most that
one order takes.

**What an order takes is asked for one recipe at a time**, with `recipe` and `quantity`. The list then has
that recipe alone, and beside its fields:

- **`quote`** is for the whole order: `bill`, `work_units`, `ic_days`, the fee and the booking fee. The days
  and the fees are rounded once for an order, so do not multiply what the recipe says of one run. When
  no such order is taken `quote` is null, and `quote_blocked_text` says why.
- **`fund`** is what the hull costs an organization that orders her for itself, with
  `+yard/fund`: the price, the days, and each organization that the player may spend for. It is null at a
  yard that takes no such order, and for a player who acts for no organization. The price moves with the
  market, so ask again before the press.

Without `recipe` all three are null.

`open_contract_count` is the player's own orders, which `max_open_contracts` limits, and not the
colleagues' orders that are in `orders` too. An order's `requester` is null to a colleague, because no
command names them.

A row of `orders` has:

| Key | Meaning |
| --- | --- |
| `phase` | `"booked"` (it waits for its materials), `"supplied"` (it waits for a slot), `"starting"`, `"running"`, `"awaiting_delivery"`, `"delivered"` (ready to collect), `"canceled"`, `"failed"`, `"collected"` or `"seized"` (taken for its storage). `phase_text` is the same as `+works` says it |
| `closed` | The `phase` again when the order is over, and null while it is open. A canceled order stays open until its bill is back |
| `progress_units`, `total_units` | The work done, and the whole. An order that was canceled or failed keeps what it had done |
| `pinned_fee_minor`, `live_fee_minor` | The fee when it was booked, and the fee now. `fee_risen` is true when the order will be canceled for a higher fee once it has its materials: the booking fee and the bill then come back. The live fee and `fee_risen` are null once the work is submitted, because the fee is settled then |
| `first_storage_charge_ic`, `storage_grace_remaining_ic_secs` | When storage begins to cost. Null before the output has come, once the order is closed, and for the house's own orders |
| `cancel_forfeit_minor` | What a cancel would cost for the work done, on top of the `booking_minor`. Null while the order cannot be canceled |
| `commission` | The hull that the order made, from the moment that she is collected: her `mark`, `is_ship` (or a rig), and `is_done`. `hull_id` and `hull_name` are null until she is titled, and again when she is sold. The order is closed by then, so ask with `include_closed` |

A line of the `bill` has:

| Key | Meaning |
| --- | --- |
| `deliverable_units` | How many `+works/deliver <order>=all` would bring now, or null while it would be refused |
| `next_purchase` | What `+works/buy <order>=<good>` would buy now, from whom, and for how much. One press does not always buy all that the line is short of. Null while it would be refused |

`offer` of `next_purchase` says what the press does:

- `"open"`: it buys from an ask that anybody may take.
- `"unlisted"`: no ask offers it, so the first press has the port list it for the player alone, and
  the second buys it.
- `"private"`: that listing stands, and the press buys it. It lapses at `offer_expires_utc`. After that
  the player must wait some minutes before the port lists them another.

Bought goods are in `delivered` some seconds later.

## The bay

`bay` in `port.industry` has a row for the ship that the player acts from, for each rig in a bay or a
workshop that they hold a right over, and for each other rig in the room.

**Only the first row has everything.** `sections`, `components`, `magazines`, `quote`, `scrap`,
`bale_return`, `stow_targets` and all the flags below are null in the others, because the server has to
work them out. Send `hull_id` to get them for another hull.

| Key | Meaning |
| --- | --- |
| `needs_repair` | Whether the bay has anything to repair on her. Rounds that are missing are no repair |
| `condition` | The state of the whole hull: `"operational"`, `"immobile"`, `"unarmed"`, `"disabled"`, `"wreck"` or `"irrecoverable"` |
| `structure_damage` | A line about the inner structure of her sections, and of nothing else. It is null for a ship that has lost her armor or has a jammed mount, so it never says that she is whole |
| `right` | What the player may have done to her: `kind` is `"title"`, `"grant"`, `"lessee"`, `"salvor"` or `"retrieval"`. Null when they hold no right. `standing` is the same word, but for a ship that the player acts from it is the word of `+ship` |
| `facility` | Where she would be worked on. Its `class` is `"workshop"` or `"carrier bay"`. When `away` is true no port's workshop has a part in it, nobody is paid, and every price is null. Without a `facility`, `facility_blocked_text` says why |
| `sections`, `components` | Her sections with their points, and the part in each slot with the rounds of its magazine. A section is `"intact"` while its inner structure is, so judge its armor by `points` and `points_max`. `part` is what the workshop stocks for the slot, with its price |
| `magazines` | The magazines of a ship, which are no parts of hers. Empty for a rig |
| `held_for` | Whom she is held for, after a claim on her was vacated |
| `last_order` | The open order, or the last one. It stays when the work has ended, so read its `status`: `"open"`, `"done"` or `"canceled"` |

`quote` is what her work costs where she stands, and null when nothing can be quoted.

- **`jobs`** has what this place can do, and after it what only a workshop can. `selector` is the word
  that `+bay/order <hull>=` takes for that job alone, and it takes several with commas between them.
  Two jobs can be on one mount, so do not order by the mount's name.
- **`cost_minor`** is the labor, and `part_minor` the price of a part or of rounds from the workshop's
  stores. The order takes both together. `part_minor` is null when the hold and the stores together are
  short of the rounds.
- **The price and the `can_order` of a job are those of an order for that job alone.** Each job is priced
  as if the whole hold were there for it. So an order for several can cost more than their prices
  together, when two of them load the same good, and it can be refused when each of them would be taken.
  Do not show the sum as the price. The price of everything together is in `total`.
- **`fits`** of a `replace` has the loose parts in the carrier's hold that are made for the slot, in the
  shape of [a list that can be cut](#lists). A row's `selector` is what `+bay/fit <hull>=` takes. Such an
  order pays `cost_minor` alone. `fits` is null for other jobs, while the `can_order` of the hull's row is
  false, and where no hold serves the player and her.
- **`total`** is for `+bay/order <hull>=all`, which is all that this place can do. `draws` is what that
  takes, and `source` says from where: `"hold"` or `"stores"`. Rounds of which the two together are
  short are not in it. `bale_after` is the loose material that is hers when it is done. `total` is null
  when there is nothing to do here.
- **`berth_cost_minor`** is what the workshop itself pays for the time in its berth.

The flags work as those above. Each is beside the `…_blocked_text` of the same name:

| Where | Flag | The command |
| --- | --- | --- |
| The row | `can_order` | `+bay/order`, whatever the work. A job can still be refused |
| | `can_cancel` | `+bay/cancel <hull>` |
| | `can_berth` | `+bay/berth <hull>` |
| A row of `quote.jobs` | `can_order` | `+bay/order <hull>=<selector>` |
| `quote.total` | `can_order` | `+bay/order <hull>=all` |
| A row of `fits` | `can_fit` | `+bay/fit <hull>=<selector>` |
| A row of `components` | `can_strip` | `+bay/strip <hull>=<component>` |
| `scrap` | `can_scrap` | `+bay/scrap <hull>`. She is gone for good, so let the player confirm it |
| `bale_return` | `can_return` | `+bay/return <hull>` |
| A row of `stow_targets` | `can_stow` | `+bay/stow <hull>=<hull_id>` |

`credit_minor` of `scrap` and of `bale_return` is what the workshop pays the player, and null while the
act is refused. `stow_targets` is null for a hull that is stowed already and held for nobody. The carrier
that she came off is not in it when that carrier will not take her back for the player, as after a sale
of the hull in the workshop.

**Who reads what.** The whole row is for the ship's crew, a rig's title holder and staff. But a title
holder reads the `carrier_id` and the `bay_room_id` of `berthed` only while the carrier that the rig
came off will take her back for them, and the `facility_id` of `last_order` only when they booked that
order. Those can name the carrier of somebody who sold her.

One whose business her work is reads the quote, the flags, `facility`, `magazines` and `held_for` too:
they hold a right over her, or are the one she is held for. To anybody else what `+bay` would not tell
them is null, and so is the quote. The one who booked the last order reads that order whole and has
`can_cancel`, also when they hold no right over her any more.

## The fitting shop

`core_shop` in `port.industry` is what `+core` does for the player, wherever they are. It is null on a
world with no fitting shop. All of it is the player's own.

| Key | Meaning |
| --- | --- |
| `shop_name`, `place_name` | The shop and where it stands. `place_name` is null when nobody can go there |
| `classes` | What a core of each `class`, `"I"` to `"III"`, costs to have made, and how long it takes |
| `cores` | The governed cores in the player's hands. `sale_credit_minor` is what the shop pays for one, null while it would not buy it, and `fit_ic_hours` how long a fitting takes |
| `fit` | The fee of a fitting, and the `hulls` at the shop that are titled to the player. Null while they hold no core. `hulls` is empty for one who does not stand at the shop |
| `work_under_way` | What the counter is doing for the player: `kind` is `"buy"` or `"fit"`. It does one thing at a time for each. A restart of the server forgets it. What was paid stands, and the same order picks it up |
| `offers` | The private offers of cores from and to the player, in the shape of [a list that can be cut](#lists) |

A row of `offers` says in `role` whether the player is its `"seller"` or its `"buyer"`, and `counterparty` is
the other. With a `hull_id` the hull is sold with the core that is fitted in her. The buyer pays the
`price_minor`. The venue's cut and the levy are taken from it, and `seller_net_minor` is left for the seller.

| Where | Flag | The command |
| --- | --- | --- |
| A row of `classes` | `can_buy` | `+core/buy <class> go` |
| A row of `cores` | `can_sell` | `+core/sell <core_id>=go` |
| | `can_offer` | `+core/offer <core_id>=<player> price=<n>`. The player and the price are asked later |
| `fit` | `can_fit` | `+core/fit`, whatever the hull. A hull can still be refused |
| A row of `fit.hulls` | `can_fit` | `+core/fit <core_id>=<hull_id> go` |
| A row of `offers` | `can_accept` | `+core/accept <object_id>=go`. Null for the seller |
| | `can_withdraw` | `+core/offer <object_id>=withdraw`. Null for the buyer |

`object_id` of an offer is what these commands name: the hull when she is sold with it, and the core
otherwise.

`end_user` in `port.operations` is the Registry's register of Class III end users, without which no shop
makes a player a Class III core. `status` is `"unlisted"`, `"registered"` or `"suspended"`, and
`fee_minor` is what a registration costs, once. It is null where the Registry takes none.

## Debts and contracts

A row of `obligations` or `contracts` in `port.finance` is the player's own when `is_personal` is true.
When it is false, it is the business of the organization that `organization_id` and `organization_name`
give, and the player acts for it. Do not show it as theirs.

`role` says which side of a debt that is, `"debtor"` or `"creditor"`, and `counterparty` is the other
side. It is null where no command names the other side to the player.

| Key | Meaning |
| --- | --- |
| `cause` | What it is for: `"berth"`, `"locker"`, `"wage"`, `"relay"` (a relay service), `"release_fee"`, `"fine"` (an inspection's), `"charge"` (a rig lease's, a transit duty or a port's fine), `"contract"` or `"other"` |
| `due` | The deadline of the next payment, or null when none will be taken: the debt is delinquent or suspended, or its date passed while it was suspended. The last is still owed |
| `repeats` | Whether the amount falls due again and again. `repeat_ic_secs` or `repeat_utc_secs` is the period, by the clock it is on |
| `missed_total` | How many payments were ever missed. A debt that does not repeat, is `"active"` and has one missed is overdue: it was put back for one more try |

`can_pay` is false for all that `+debts` does not list: a charge that repeats, which is taken from the
account when it falls due, and an organization's debt. The lease of a chartered ship or a rig has a
placeholder rent that never falls due. It is no debt, and not in the list.

`buyout_gap_minor` in `coop` is what the pilot still has to save, and zero when they have enough. It is
null when there is nothing to save for, because the buyout is filed or done or the charter is not in
force, and when the account that would pay cannot be read.

## The order book

`order_depth` in `port.finance` is the board of the port the player stands in, and the same for everybody
there. A private offer is not in it, even for those who deal in it: `port.trade` lists it for them. Away
from every port it is empty, and so is `market_history`. The daily bulletin in `port.trade` is the one
view of another port's board.

- `asks` can be bought in any amount. `grade` is null for goods that have none.
- `whole_lots` are sold only whole, one row for each lot. They count in neither `best_ask_minor` nor
  `cumulative_qty`.
- In `bids`, `funded_qty` is what the buyers take and can pay for now, and `unfunded_qty` is what they
  ask for beyond that. `best_bid_minor`, `spread_minor` and `cumulative_qty` count the first alone. A
  house pays for all its bids from one account, so a sale of one good can lower what it can pay for
  another. Ask again after a sale. A person's bid counts no more than their store holds when it is
  empty. The feed does not say what lies in it, so a sale may still be refused for room.

## Ids

A field whose name is `id` or ends in `_id` holds an id, or null. The name before `_id` says of what.

- **A game object** (a person, ship, room or facility) is a string with a number sign: `"#901"`.
- **A numbered record** (a contract, account, work order, booking, ticket, organization, faction or
  region) is a JSON number: `901`.
- **A lot of goods** is a word, `"lot#00000000000025e8"`, which the commands take as it is. A JSON number
  cannot hold every lot's number. Its field is `lot`.
- **A code from the game's content** (a good, recipe, site, relay link or ship design) is a word:
  `"water_ice"`. Its field is named for the thing, `good` or `site`, and never ends in `_id`.
- **A sensor contact** is a word too, 32 letters and digits long. `+contacts` shows the first 12, and
  `+contact` takes them.
- **Where a field can hold different kinds of holder**, it is an object, and `kind` says which:
  `{ "kind": "organization", "id": 7, "name": "Dock Union" }`. The other kinds are `"object"`, whose
  id is a string as above, and `"system"`, whose id is null. A side of a stance is `"faction"` or
  `"organization"`.

A query takes every id in the form in which a frame sends it. `hull_id` also takes the bare number.

A faction's number goes to staff only. A player asks for a faction by name, with `faction`.

## Ports

A port always comes with three keys, side by side:

| Key | Example | Use |
| --- | --- | --- |
| `port` | `"ceres_port"` | The key to join on. `port.trade` sends the same one. |
| `venue` | `"ceres"` | The word that commands take, as in `+ship/undock ceres`. |
| `port_name` | the port's full name | The name for people. |

Where an object has two ports, each is an object of its own, under `from` and `to`. A destination that
is no port has a null `port`.

`site` is the `port` key of a place that can be mined, and only `port_name` comes with it. A price
series carries `venue` alone, because its market is the one in the header.

## Times

There are two clocks. IC time is the game world's, and it runs faster than UTC, which is the real one.
Never subtract one from the other. Every value says its clock in its name, and a whole number of
seconds is meant where nothing else is said.

| Ending | Meaning |
| --- | --- |
| `_ic`, `_utc` | A moment on that clock |
| `_ic_secs`, `_utc_secs` | A length of time on that clock |
| `_ic_days` | A length in IC days |
| `_field_ms` | Milliseconds of one field operation's own clock |

`crew_days` is an amount of provisions and not a time. `daily_utc_secs`, in a sailing plan's step, is
a time of every day, in seconds after 00:00 UTC.

A deadline that can be on any clock is an object, `{ "clock": "ic", "at": 1200 }`. `clock` is one of:

- `"ic"` or `"utc"`: `at` is a moment, so count down against `now_ic` or `now_utc`.
- `"cadence"`: `at` is the number of a period. Show no countdown.
- `"manual"`: somebody decides. Show no countdown.

## Money and text

- **Money ends in `_minor`**, a whole number of the smallest unit. The field beside it that ends in
  `_text` is the same amount ready to show. Compute with the first and print the second.
- **A field that ends in `_text` is for people.** Do not read values out of it, and do not make a button
  from it: `service_text` can hold what an operator typed.
- **`player_text` is another person's words**, as the `player_text` tag marks them in a line of the game.
  They can copy any line that the game prints. Show them as plain text and read nothing from them: no
  command, no price, no state and no offer, so never make a button from them.
- **A long text is a preview** of 512 bytes at most, cut between two characters, and the field
  beside it says whether it was cut: `charter` and `charter_truncated`.

## Lists

A list that can be cut has one shape:

```json
{ "rows": [], "total": 40, "truncated": true }
```

- `rows` are what was sent. `total` is how many there are. `truncated` is true when rows are missing.
  A list made from records that may fail to read has `record_unreadable` as well, and when that is
  true `total` is null ([see above](#null-absent-and-unreadable)).
- `total` counts only the rows this player may see and asked for. It never hints at others.
- A cut takes the last rows, so the rows that matter most come first. The table gives each order.
- **A plain array is always whole.**

Finished rows are left out unless a parameter asks for them, and so are claims that have lapsed. A
block that is under another issuer's paper still has its row then, with a null `claim`.

"Own" is the player's own before an organization's or a stranger's. Staff may act for every
organization, but their lists hold what anybody's would: their own, and that of the organizations that
gave them the right. The rest comes last, and only with `include_every_organization`. A list with no
cap is cut only when the frame is too large.

| List | Cap | Order |
| --- | --- | --- |
| `port.industry` `orders` | 64 | Open before closed, own, newest |
| `works` and `yard` of `recipes` | none | By pack and code |
| `bay` | 16 | The ship, then rigs under the player's right (by a grant last), then other rigs in the room |
| `organizations` in the `fund` of a recipe | none | By number |
| `offers` of `core_shop` | none | By the core's number |
| `fits` of a job in the bay | 32 | By lot |
| `port.finance` `accounts` | 32 | Open before closed, own, lowest number |
| `obligations` | 48 | Own, then in grace or delinquent, then newest |
| `contracts` | 48 | Live before finished, own, newest |
| `market_history`, `order_depth` | 64 | By the good's code |
| `asks`, `whole_lots` and `bids` of a good | 12 | Best price first. A bid with no `funded_qty` comes after the rest |
| `port.fleet` `hulls` | 16 | `active_hull_id`, `commanded_hull_id`, own, lowest number |
| `steps` of a sailing plan | none | Still to do before finished, then queue order. `position` is the place in the queue, from 1 |
| `recent_log` of a sailing plan or a rig | 8 | Newest line first |
| `passengers` | 32 | Live before finished, newest |
| `port.operations` `rigs` | 16 | Running or owned, forfeit, returned; then bay slot; then newest |
| `claims` | 64 | Standing or under paper before run out, own, then by site and block |
| `known_salvage`, `open_fields`, `active_fields` | none | By site |
| `custody` | 32 | Held by the reader, last recovered first; then the rest by number |
| `tickets` | 32 | Open before closed, last touched first |
| `port.network` `pairs` | none | By code |
| `private_grants`, `my_memberships` | none | No order to rely on |
| `envelopes` | 32 | Orders the reader is under, then live before finished, newest |
| `factions` | 64 | Own, then by name |
| `regions` | 64 | Held by an own faction, then by name |
| `stances` | 128 | Own, then no order to rely on |

## A frame that is too large

A frame takes at most 128 KiB. When it would take more, the server cuts the longest list from its
end, then the next longest, until the frame fits. Each list it cut says `"truncated": true` and keeps
its `total`. Everything else in the frame is complete.

So check `truncated` on every list, whatever its usual length. Asking for one section alone brings
back the rows that were cut for the size of the frame. It does not bring back rows over the list's own
cap. Only a parameter that narrows that list can do that, and where there is none, a client cannot get
them.

A frame that is too large even with every list empty is refused with one line, such as
`Port fleet payload too large.`

## port.trade

`port.trade` keeps the names its clients read. Its sections are `listings`, `open_quotes`,
`market_bulletins`, `ship`, `locker`, `berth` and `simulator`. It breaks these rules:

- **Asking.** A request without `sections` gets every section, and no `params` in the header. One that
  names some gets those and `params`, and `[]` gives the header alone. `next_after` comes with
  `listings`.
- **Ports.** The header has `venue` and `port_name` but no `port`, and `aboard_docked_port` is a name.
  An open quote's port is `market`, which is the `venue` word. The `port` key is `port_entry` in
  `berth` and `port_id` in a market bulletin.
- **Times.** An open quote's `expires_at` does not say its clock. It is UTC.
- **Lists.** They are plain arrays, and `listings` comes in pages. Send `next_after` back as the
  parameter `after` for the next one.
- **Size.** A frame that is too large is refused, not cut.
- **A bid's quantity.** `available_qty` of a bid is what its buyer takes and can pay for now, the
  `funded_qty` of [the order book](#the-order-book). `funded` is false when that is zero. `wanted_qty` is
  all that the buyer asks for, and null on an ask.
- **A passage** has other names, and two of its times are texts. `port.fleet` sends the same passage
  by the rules of this page:

| `port.trade` | `port.fleet` | Value |
| --- | --- | --- |
| `origin` | `from_port_name` | Name of the port |
| `destination` | `to_port_name` | Name of the port |
| `eta_real_seconds` | `remaining_utc_secs` | Whole seconds |
| `eta_ic_days` | `eta_ic_days_text` | Text |
| `eta_utc` | `eta_text` | Text such as `14:05 UTC today`, not a moment |
