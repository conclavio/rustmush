# The port feeds: rules for a client author

Five feeds send a player's port business as JSON, so that a client does not have to read the text of
a command: `port.industry`, `port.finance`, `port.fleet`, `port.operations` and `port.network`. They
follow one set of rules, and this page is that set. The code that keeps it is
`crates/tacsim/src/port_feed_wire.rs`.

**A sample of each feed** is in `web/src/lib/fixtures/port/`: `port_industry.json`,
`port_finance.json`, `port_fleet.json`, `port_operations.json` and `port_network.json`. Each is the
engine's answer to a captain with real business: a work order, a passenger, a claimed block, a leased
rig, accounts, a debt, a relay grant and an order in flight. A test holds the keys and the kinds of
value in each file to the frame that the server sends today, so write a decoder against them. It is
`port_feed_samples_match_the_live_frames` in `crates/tacsim/tests/domain_world/port_feed_samples.rs`,
and `TACSIM_BLESS=1` rewrites the files.

What that captain has none of is in five more files, each with only the sections it is about:

| File | Shows |
| --- | --- |
| `port_industry_bay.json` | A ship in the bay with work under way and loose material aboard, and an order to collect |
| `port_fleet_under_way.json` | A passage under way, and a sailing plan's log |
| `port_fleet_held.json` | A sailing plan that is held, with a step of each `kind`, berth arrears, a player in processing after capture, and a passenger delivered |
| `port_operations_field.json` | A rig at work under a plan, a block under a paper, and a field operation |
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
  the whole answer in it. Ask again to refresh.
- **Every parameter is optional.** An empty object asks for everything a player usually wants. The
  parameters may take 256 bytes at most.
- **A mistake is refused.** An unknown parameter, a value of the wrong type or an unknown section name
  gets one fixed line, such as `Invalid port fleet query.`, and no frame.
- **`sections` asks for less.** It is a list of section names, and only those are built and sent.
  `[]` gives the header alone. Leave it out for every section.

```json
{ "sections": ["passengers"], "include_completed_passengers": true }
```

| Feed | Sections |
| --- | --- |
| `port.industry` | `facilities`, `orders`, `bay` |
| `port.finance` | `credit`, `accounts`, `coop`, `obligations`, `contracts`, `market_history`, `order_depth` |
| `port.fleet` | `hulls`, `passengers`, `crew_status` |
| `port.operations` | `license`, `rigs`, `claims`, `salvage`, `active_fields`, `jobs` |
| `port.network` | `relays`, `envelopes`, `factions`, `my_memberships`, `regions`, `stances` |

Every other parameter changes only the sections named here. The other sections stay as they are.

| Feed | Parameter | Changes | What it does |
| --- | --- | --- | --- |
| `port.industry` | `include_closed` | `orders` | Adds closed orders |
| | `hull_id` | `bay` | Only this hull, if `+bay` would tell the player of her |
| | `include_every_organization` | `orders`, `bay` | Adds the business of every organization. Staff only |
| `port.finance` | `good` | `market_history`, `order_depth` | Only this good, by its code |
| | `include_closed_accounts` | `accounts` | Adds closed accounts |
| | `include_terminal_contracts` | `contracts` | Adds finished contracts |
| | `include_every_organization` | `accounts`, `obligations`, `contracts` | Adds the business of every organization. Staff only |
| `port.fleet` | `hull_id` | `hulls`, `passengers` | Only this hull, if the player may see it, and only the passengers booked on her |
| | `include_completed_orders` | `hulls` | Adds the finished steps of each sailing plan |
| | `include_completed_passengers` | `passengers` | Adds finished bookings |
| `port.operations` | `site` | `claims`, `salvage` | Only this site, by its `port` key |
| | `own_claims_only` | `claims` | Only the player's own and their organizations' |
| | `include_lapsed_claims` | `claims` | Adds claims that have lapsed |
| | `include_returned_leases` | `rigs` | Adds leases of returned rigs |
| | `include_closed_jobs` | `jobs` | Adds closed tickets |
| `port.network` | `include_terminal_envelopes` | `envelopes` | Adds finished orders and reports |
| | `faction` | `factions` | Only this faction, by name or alias |
| | `faction_id` | `factions` | Only this faction, by number. Staff only |
| | `region_id` | `regions` | Only this region |

## The header

Every frame starts with the same keys, whatever sections were asked for.

| Key | Meaning |
| --- | --- |
| `schema` | `{ "id": "port.fleet", "version": 1 }`. Refuse a version you do not know. |
| `enabled` | `false` where the game is switched off. Then nothing but `schema` follows. |
| `now_ic`, `now_utc` | The two clocks when the frame was made. |
| `port`, `venue`, `port_name` | The port the player stands in, or three nulls. |
| `aboard_docked_port_name` | The name of the port, when the player is aboard a ship that is docked there. |

A feed may add header values of its own. `port.fleet` adds `active_hull_id`, the ship to show first,
and `commanded_hull_id`, the ship that `+ship` acts on, and with it `/order`, `/orders`, `/undock`,
`/lift`, `/plan`, `/hold` and `/board`. They can differ. `+ship/leave` leaves the ship that the player
is aboard, whichever that is. `hull_refused_text` is null, or a line that says why `hulls` has no row for
the `hull_id` that was asked for. The line is the same when there is no such ship and when the player may
not see her. A ship whose record cannot be read is marked in `hulls` instead
([see below](#null-absent-and-unreadable)).

## A ship and her crew

These rules are for `port.fleet`. Each flag is the answer of the check that the command itself makes,
and the text beside it is the line with which the command would refuse. **A row without
`is_commanded` is the exception:** its text names the ship that the commands would act on. They do
not refuse there. They edit or launch that other ship, so send none for this row.

- **`can_order`, `can_undock`**: whether `+ship/order` and `+ship/undock` take this ship from the reader
  now. Only the row with `is_commanded` can say yes. What is typed is checked later: the step, or the
  destination with its stores, load and bay. `can_undock` also says no for a ship on sale, or one with
  goods still promised into or out of her hold.
- **`berth`** says where she is: `"docked"` at a port, `"settled"` on the pad of a mining site,
  `"under_way"` on a passage, `"free_flight"` when she has left the lanes or is at an orbital cluster, or
  `"elsewhere"` when it is none of these. The first two come with the port. In free flight
  `voyage.passage` is null, because she is on no passage, and `voyage.departed` is the one she last left
  on.
- **`aboard`**: whether the reader is aboard her.
- **`status_line`** is the first line of `+ship`, for people. In free flight that line still names the
  passage she left, so show `berth` then.
- **`may_trade_hold`**: whether the reader may buy and sell from her hold, by `+market` or by a step of
  a plan. A pilot of an organization's ship may fly her without it.
- **`berth_arrears`** is what is owed for her berths at every port. It is null for a reader who is not
  the debtor and does not act for the organization that is. `+debts` lists only a player's own debts,
  so an organization's arrears show here and not there.
- **A step of a sailing plan** has the port where it will run, when that is known. For a `depart` that is
  the port she leaves, and `what.to` is where she goes. In free flight she may dock at any port, so only
  the steps after the next `depart` have one. `due_utc` is on the next step alone, and only when
  that step is a departure: it is what `+ship/orders` prints after "Next due", so it is null while the plan
  is paused or held and while the step is in flight. A `due_utc` that is not after `now_utc` is due now.
  `departs_utc` of the plan is the hour that `status_line` names, so it is null when she is not docked.
- **`fare_reserved`, `paid`** in a row of `passengers`: whether the traveler's fare is held for the passage,
  and whether it was paid to the captain. A booking is `"booked"` before the fare is held, and
  `"delivered"` before it is paid. When a passage is canceled the fare goes back, and `paid` stays false.
- **`can_board`, `can_cancel`** in the same row, with `board_blocked_text` and `cancel_blocked_text`:
  whether `+passage/board` and `+passage/cancel` are open. Whether the traveler finds a way to the berth and
  a free bunk is checked later.
- **`can_extract`** in `crew_status`: whether `+sortie/extract` is open. For a captive it opens at
  `extract_from_ic` of the `location`.
- **A captive** still sees the ships that are theirs, and none that they only had a station on.

## Null, absent and unreadable

- **`null` means "not for you" or "does not apply".** The feed does not say which of the two.
- **An absent section was not asked for.** It is not an empty one.
- **`"record_unreadable": true` means that the server could not read the record behind that object.**
  Show "cannot be read". Every field that comes from the record is then null or absent, and nobody
  knows its value, so never show zero, "no" or "none". A field that comes from somewhere else still
  holds: in a row of `bay` the hull's name, port, standing and damage, and in `voyage` the `passage`.

Three places need a rule of their own:

- **A list can carry the flag**: `orders` in `port.industry`, `hulls`, `passengers`, `rigs`, `claims`,
  `known_salvage`, `custody`, `promoted_sites` and `active_fields`. When it is true, `total` is null
  and rows may be missing, so do not say how many there are. The rows that were sent are good. With
  `orders`, `open_contract_count` is null too, unless the missing order is known to be closed or to
  be booked by somebody else.
  In `active_fields`, `claims`, `salvage` and `passengers` nobody can tell whose the missing row is,
  so every player gets the flag, and it does not mean that the row is theirs. With `passengers` no
  row is sent then, because one booking that cannot be read makes the whole book unreadable.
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
the reason, in the words of the command. All but the last are in `port.industry`:

| Object | Flag | Reason | The command |
| --- | --- | --- | --- |
| A row of `orders` | `can_deliver` | `deliver_blocked_text` | `+works/deliver <order>=all`, or `+yard` |
| | `can_collect` | `collect_blocked_text` | `+works/collect <order>` |
| | `can_cancel` | `cancel_blocked_text` | `+works/cancel <order>` |
| A facility | `may_order` | `order_blocked_text` | `+works/order <recipe>`, for the player |
| | `may_order_for_operator` | `order_for_operator_blocked_text` | The same with `=<org>`, for the facility's operator. Null to those who do not act for it |
| A row of `obligations` in `port.finance` | `can_pay` | `pay_blocked_text` | `+debts/pay <id>` |

A recipe's `max_order_qty` is the most that one order takes. `open_contract_count` is the player's own
orders, which `max_open_contracts` limits, and not the colleagues' orders that are in `orders` too. An
order's `requester` is null to a colleague, because no command names them.

`bay` has a row for the ship that the player acts from, for each rig in a bay or a workshop that they
hold a right over, and for each other rig in the room. `standing` is their right, and null when they
only stand by the hull. The whole row is for the ship's crew, a rig's title holder and staff. To
anybody else what `+bay` would not tell them is null, except that the one who booked the last order
reads that order whole.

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
- **A numbered record** (a contract, account, work order, booking, ticket, lot, organization, faction
  or region) is a JSON number: `901`.
- **A code from the game's content** (a good, recipe, site, relay link or ship design) is a word:
  `"water_ice"`. Its field is named for the thing, `good` or `site`, and never ends in `_id`.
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
- **A field that ends in `_text` is for people.** Do not read values out of it.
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
| `recipes` of a facility | none | By pack and code |
| `bay` | 16 | The ship, then rigs under the player's right (by a grant last), then other rigs in the room |
| `port.finance` `accounts` | 32 | Open before closed, own, lowest number |
| `obligations` | 48 | Own, then in grace or delinquent, then newest |
| `contracts` | 48 | Live before finished, own, newest |
| `market_history`, `order_depth` | 64 | By the good's code |
| `asks`, `whole_lots` and `bids` of a good | 12 | Best price first. A bid with no `funded_qty` comes after the rest |
| `port.fleet` `hulls` | 16 | `active_hull_id`, `commanded_hull_id`, own, lowest number |
| `steps` of a sailing plan | none | Still to do before finished, then queue order. `position` is the place in the queue, from 1 |
| `recent_log` of a sailing plan or a rig | 8 | Newest line first |
| `passengers` | 32 | Live before finished, newest |
| `port.operations` `rigs` | 16 | Running, forfeit, returned; then bay slot; then newest |
| `claims` | 64 | Standing or under paper before run out, own, then by site and block |
| `known_salvage`, `promoted_sites`, `active_fields` | none | By site |
| `custody` | 32 | Last recovered first |
| `jobs` | 32 | Open before closed, last touched first |
| `port.network` `pairs` | none | By code |
| `private_grants`, `my_memberships` | none | No order to rely on |
| `envelopes` | 32 | Live before finished, newest |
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

`port.trade` keeps the names its clients read. It breaks these rules:

- **Ports.** The header has `venue` and `port_name` but no `port`, and `aboard_docked_port` is a name.
  An open quote's port is `market`, which is the `venue` word. The `port` key is `port_entry` in
  `berth` and `port_id` in a market bulletin.
- **Times.** An open quote's `expires_at` does not say its clock. It is UTC.
- **Lists.** They are plain arrays, and `listings` comes in pages. Send `next_after` back as the
  parameter `after` for the next one.
- **Size.** A frame that is too large is refused, not cut.
- **A passage** has other names, and two of its times are texts. `port.fleet` sends the same passage
  by the rules of this page:

| `port.trade` | `port.fleet` | Value |
| --- | --- | --- |
| `origin` | `from_port_name` | Name of the port |
| `destination` | `to_port_name` | Name of the port |
| `eta_real_seconds` | `remaining_utc_secs` | Whole seconds |
| `eta_ic_days` | `eta_ic_days_text` | Text |
| `eta_utc` | `eta_text` | Text such as `14:05 UTC today`, not a moment |
