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

What that captain has none of is in eight more files, each with only the sections it is about:

| File | Shows |
| --- | --- |
| `port_industry_bay.json` | A ship in the bay with work under way and loose material aboard, and an order to collect |
| `port_fleet_under_way.json` | A passage under way, and a sailing plan's log |
| `port_fleet_held.json` | A sailing plan that is held, with a step of each `kind`, berth arrears, a player in processing after capture, and a passenger delivered |
| `port_operations_field.json` | A rig at work under a plan, a rig that the player owns, a block under a paper, a field with another party in it that the player has marked, and a void on offer |
| `port_operations_cab.json` | A rented rig in the bay with its lessee at its console: the loans, the bay slot by slot, what Occator leases, and a billet |
| `port_operations_salvage.json` | A hull under tow in space, with a salvage claim filed on her |
| `port_operations_used_hulls.json` | A restored hull that a recovery house has for sale |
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
[The last section](#porttrade) says where `port.trade`, the nearest of them, differs, and
[the one before it](#sitemap-and-bodyground) what to read in the frames of the quarry in place of their
text. The others are not covered here.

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
| `port.industry` | `facilities`, `recipes`, `orders`, `bay` |
| `port.finance` | `credit`, `accounts`, `coop`, `obligations`, `contracts`, `market_history`, `order_depth` |
| `port.fleet` | `hulls`, `passengers`, `crew_status` |
| `port.operations` | `license`, `rigs`, `stations`, `claims`, `salvage`, `used_hulls`, `open_fields`, `active_fields`, `tickets` |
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
| `port.fleet` | `hull_id` | `hulls` | Only this hull, if the player may see it |
| | `include_completed_orders` | `hulls` | Adds the finished steps of each sailing plan |
| | `include_completed_passengers` | `passengers` | Adds finished bookings |
| `port.operations` | `site` | `claims`, `salvage`, `open_fields` | Only this site, by its name, its location or its `site` key. A word that names no site is refused |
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

**Only the sections in this table are counted yet.** It fills up as more come. The header of an answer
will then carry the number of each counted section that is in it.

| Section | Its number goes up when |
| --- | --- |
| `port.operations/license` | The player's license is bought or runs on for more |
| `port.operations/rigs` | A rig of theirs is leased, paid for, forfeit or handed back, gets another posture, or has done something on a site: an act that starts or ends, a cycle of its run, a line in its log. Also when a lease on another rig in their bay begins or ends |
| `port.operations/claims` | A claim of theirs, or of an organization they are a member of, is staked, renewed, released, contested or lapsed, and when they lose one by a contest. When the Registry has taken the fee of a claim of theirs, which `can_renew` and `can_release` wait for. And with each change of a rig of theirs, because the stakes and the tonnes worked go by it |
| `port.operations/salvage` | A row of `custody` that they have comes, goes or reads otherwise, and when what they know of a site's salvage does |
| `port.operations/open_fields` | A field opens or settles at a site where they have a ship, a rig, a standing claim or a place in the field. Nobody else is told, though anybody may ask |
| `port.operations/active_fields` | Their own row comes, goes or reads otherwise, and when a void is offered to them, also one that waited until they came back, or they take it |

Another's claim is not told in `claims`. Neither is what a gate asks of something else: the time, the
player's money, their license, or where their ship is. In `salvage` that is also a field that opens at the
site and a landholder's refusal.

**What another party in a field does is not told,** but for one that joins, which `party_count` shows.
Neither is that a third person was handed evidence of a recovery. The player's own row stays the same, so
the number does too. In `active_fields` the clock `at_field_ms` runs on without a hint.

Of a section that is not in the table no change is told. In `port.operations` that is `stations`,
`used_hulls` and `tickets`. **The player is not the only one who changes `stations`:** the captain, whoever
has the command station, and staff can give them a seat or take it away. `used_hulls` is a public list. So
ask for these when the tab opens, and give the player a Refresh button.
A charge, a deadline and a hopper that fills run on between two answers.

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

## Rigs, billets, claims and the license

These rules are for `port.operations`. Each `can_*` is the answer of the check that the command itself
makes, and the text beside it is the line with which it would refuse. Both are null where the act is
not the player's to do.

| Where | Flag | The command |
| --- | --- | --- |
| `license` | `can_buy` | `+license/buy go` |
| A row of `lease_offers` in `rigs` | `can_lease` | `+tv/lease go`, or `+tv/lease <design> go` where `design` is not null |
| A row of `rigs` | `can_return` | `+tv/<slot> lease return go` |
| | `can_sign_loans` | `+tv/<slot>/permissions go` |
| Its `cab` | `can_board`, `can_leave` | `+tv/<slot> board`, `+tv/<slot> leave` |
| A row of `stations` | `can_focus` | `+focus <unit_id>/<station>` |
| | `can_handoff`, `can_release` | `@station/handoff <unit_id>/<station>`, `@station/release <unit_id>/<station>` |
| A row of `stakes` in `claims` | `can_stake` | `+claim/stake <slot> go` |
| A row of `claims` | `can_renew`, `can_release` | `+claim/renew <site> <block> go`, `+claim/release <site> <block> go` |
| | `can_contest` | `+claim/contest <block> go` |

Every line with `go` can be sent without it first. It then says what the act would do, and does nothing.

**Two reasons are no line of the command:**

- **`+claim/contest` takes a block of the site where the player's ship stands.** For a claim at any other
  site `can_contest` is false, and the text names the site to go to. Do not send the command from
  elsewhere: it would be about another block.
- **`+tv/<slot>` numbers the slots of one ship.** A player with rigs in two ships can have two rigs with
  the same number. Where the number would name the other one, the text says which. `is_reached_by_tv`
  says whether the number reaches this rig for its work: a launch, a drive, a scan and the rest. While
  the player flies a rig on a sortie, that is the only one it reaches.

**A rig:**

- **`where`** has a `kind`: `"bay"`, `"ground"` or `"away"`. On the ground `ramp_m` is the way to the
  ship's ramp in meters, zero at its foot, and `site` the place. Away is anywhere but with the ship that
  it is leased into.
- **`where`, `charge_pct`, `hopper_kg`, `hopper_capacity_kg`, `queued_unload`, `posture` and what the
  player may do are null once the lease is over.** The rig is somebody else's then. `queued_unload` says
  that the hopper goes into the hold by itself, as soon as there is room.
- **`lease_ended` is the end of the lease itself**, which staff can bring about while `status` still says
  `"active"`. No days are left then and nothing is owed. Hand the rig back.
- **`terms_due` and `owed_minor`** are what the lessee owes for terms begun after `term_ends_ic`. It is
  taken at the counter, with the next lease or return.
- **`return_terms`** is what a return would come to now, and null while it is refused:
  `restoration_minor` is what Occator charges for the damage, `deposit_released_minor` what of the
  deposit comes back, and `debt_minor` what is owed beyond it. `restoration_minor` is null for a rig past
  repair, and for a wreck out of the bay, which `is_write_off` marks. The deposit is gone then.
- **`loans`** are the rights that Occator lends with the rig: `capability`, whether the player has it now,
  and whether they may pass it on. A lessee signs for them once a lease. `can_sign_loans` is null when
  that is done. **The loans land a moment after the command, and nothing tells of it,** so ask again
  after a second or two.
- **`cab`**: `station` is the console at which a pilot sits, and `is_inside` whether the player does. Its
  billet is then a row of `stations`.

**Beside the rows `rigs` has:**

- **`bay`**, the ship whose slots `+tv` numbers for the player, with a row for each slot. `holder` is
  `"own"`, `"other"`, `"unlisted"` (a load that no lease names) or `"empty"`. Only a rig of the player's
  own has its `tv_id` there. Without such a ship `bay` is null, and `bay_blocked_text` says why.
- **`lease_offers`**, a row for each design that Occator leases, with the slot and the rig that it would be.
- **`quiet_soundings`**, whether `+tv/quiet` is on.

**A billet** in `stations` is a seat of the player's own. Where `directs_id` is not null the seat is that
crew member's and the player directs them: the three flags are false, and `+seat/leave` gives it up.

**A claim:**

- **`worked_t` and `floor_t`** are the tonnes that were worked in this term and those that a renewal
  wants. `first_reading_ic` is the reading that it rests on, and `contest_until_ic` when it can no longer
  be contested. They are what `+registry` prints, so they are null for an organization's hold, and for
  another's claim that is past its term. The claim's own `record_unreadable` is true when the tonnes do
  not read.
- **`is_own` is true for the claim of an organization that the player is a member of,** and nobody can
  renew that one by hand. So draw the button from `can_renew`. The `kind` of `holder` tells the two apart.
- **`venue`** is the word for the site that `+ship/undock` and `+ship/plan` take.

**Beside the rows `claims` has:**

- **`claims_held` and `max_claims`**: what the player's account holds or is filing, all characters of it,
  and the most that it may.
- **`stake_fee_minor`** is the price of a stake with its first term, and of a contest.
  `renew_fee_minor` is that of one more term.
- **`stakes`**, a row for each rig that the player works, with the block that it stands in.
- **`sites`**, a row for each site asked for, with the number of its open blocks and of its commons: those
  that nobody claims, or only by a claim that has lapsed. **Do not add them to the rows.** An open block under
  a paper has a row too, with a null `claim`, and so has one whose claim has lapsed when the client asked for
  those. In a full list, which is one without `own_claims_only` where `truncated` is false, a block with no
  row that is in neither number is held by an organization, and the Registry has not written it down yet.

**The license** says what it costs and how long it runs also when the player has none: `fee_minor`,
`term_ic_days` and `grace_ic_days`.

## Salvage and fields

These rules are for `port.operations` too. The flags are as they are for the rigs:

| Where | Flag | The command |
| --- | --- | --- |
| A row of `custody` in `salvage` | `can_file`, for the custodian | `+salvage/claim <hull_id> go` |
| | `can_contest`, for anybody else with a row | `+salvage/contest <hull_id> go` |
| A row of `used_hulls` | `can_buy` | `+salvage/buy <hull_id> go` |
| A row of `parties` in `active_fields` | `can_mark` | `+field/mark <party>=hostile`, `=friendly` or `=clear` |
| `void_offer` in `active_fields` | `can_void` | `+field/void` |

Those with `go` show what they would do when it is left out. The other two act at once.

- **`standing` of a rig** is `"lease"` or `"title"`. A rig held by title is the reader's own, or their
  organization's when they act for it, and it is listed while it rides in or works from a ship that is
  theirs to run. It has no lease, so `lease_id`, `status`, the term, the fee, the deposit and the rest
  of what a lease has are null. A rig that somebody else leased into the reader's ship is not listed.
- **`slot` of a rig** is the number that `+tv/<slot>` takes. A rig held by title keeps the slot that it
  launched from while it is out, so one that is stowed after it can have a number past the bay's own
  slots. In a workshop it has no slot, and it is not listed until it is in a ship again.
- **`open_fields`** has a row for each site where a field is open, whoever is in it and wherever the
  reader is. It does not say when the field opened or who opened it. `active_fields` has only the fields
  that the reader takes part in.
- **`parties` is for the leader of a party in that field**, who alone may mark, and null to its pilots
  and crew. `mark` is what the leader's own party holds the other for: `"hostile"`, `"friendly"`, or null
  when they have not marked it. It is not whether the two are fighting: a party that nobody marked can still
  be hostile, because it fired. The other side's marks are never told. `is_hostile_by_stance` says that
  `=clear` returns the mark to `"hostile"`, because an organization of theirs declared it.
- **`+field/mark` marks in one field only**, the first in which the player leads a party. For the parties
  of another one `can_mark` is false, and the text names the field that the command would reach. Do not send
  it: it would mark a party with the same letter there.
- **`void_offer`** is there after a field in which the player's party fired on a friend, and null otherwise.
  Only the leader who may take it has it. **It ends with the next command that the player types, whatever
  that is,** or at `until_ic`. To ask for a feed is no command, so asking leaves it open. While it is there,
  send no command of your own accord. `change_count` is how many changes the void cancels, and `changes`
  those of the player's own standing: the field, the letter that the friend had in it, and the `delta` with
  each faction. `faction_name` is null for a faction that hides itself.
- **`used_hulls`** is what the recovery houses have restored and sell, the same list for everybody. A hull
  that somebody is buying is not in it any more. `class` is `"rig"` for a rig.
- **`custody`** has a row for each salvaged hull that `+salvage` lists for the reader. `roles` says why,
  with any of `"custodian"` (they hold her), `"title"` (they answer for the title she had),
  `"landholder"` (she lay on their block) and `"evidence"` (they hold evidence of the recovery). It is
  empty for somebody who was only told of the claim.
- **`can_contest` is about the contest that names no ground.** It rests on the reader's evidence, or else
  on their title. It is false once they have made it, and for somebody who only saw an unlawful recovery
  and has neither `"title"` nor `"landholder"` in `roles`. A contest with `=procedure` or `=right` has no flag.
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
  holds: in a row of `bay` the hull's name, port, standing and damage, and in `voyage` the `passage`.

Three places need a rule of their own:

- **A list can carry the flag**: `orders` in `port.industry`, `hulls`, `passengers`, `rigs`, `claims`,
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
  be one of them. Do not show the block as open ground. A row of its `sites` can carry the flag too:
  the two numbers are null then.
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

`recipes` is what the `works` and the `yard` of `facilities` make, under the same two keys. It is long
and almost never changes, so ask for it once at each port. A recipe's `max_order_qty` is the most that
one order takes.

`open_contract_count` is the player's own orders, which `max_open_contracts` limits, and not the
colleagues' orders that are in `orders` too. An order's `requester` is null to a colleague, because no
command names them.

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

`site` is the `port` key of a place that can be mined. `port_name` comes with it, and `venue` too in
the rows of `claims` and of its `sites`. A price series carries `venue` alone, because its market is
the one in the header.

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
| `stations` | 64 | By unit and station, then the seat of a crew member that the player directs |
| `claims` | 64 | Standing or under paper before run out, own, then by site and block |
| `known_salvage`, `open_fields`, `active_fields` | none | By site |
| `custody` | 32 | Held by the reader, last recovered first; then the rest by number |
| `used_hulls` | none | By port, then the lowest number |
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

## site.map and body.ground

These two frames are maps, with rules of their own. Beside their lines of text they have what a client
used to read out of them:

| Frame | Where | Keys |
| --- | --- | --- |
| `site.map` | A row of `site.rigs` | `hopper_kg` and `hopper_capacity_kg`, both null when the hopper does not read |
| | A row of `site.readings` | `family`, a word that the `family` parameter takes, and `grade`, which is `"lean"`, `"fair"` or `"rich"`. A field can read two words, with the truth one of them: `grade_low` is then the worse one, which can be `"barren"`, and otherwise the same |
| | A row of `site.ground` | `number`, which `+tv/<slot> pickup` and `+tv/<slot> scrap` take. Null for a wreck, and for what is only remembered |
| `body.ground` | A row of `ground.sites` | `passage_ic_secs`, `passage_burn_t` and `passage_loaded` (at the player's own load, or empty), null when no passage is planned. `best_family`, `best_grade` and `best_grade_low` of the player's best reading, where `best_grade` can also be `"barren"`, and null means that they have none. `open_block_count`, `commons_block_count`, `claimed_block_count` and `held_block_count`, 16 in all |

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
