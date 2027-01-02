# The port feeds: rules for a client author

Six feeds send a player's port business as JSON, so that a client does not have to read the text of
a command: `port.industry`, `port.finance`, `port.fleet`, `port.operations`, `port.network` and
`port.jobs`. They follow one set of rules, and this page is that set. The code that keeps it is
`crates/mush-core/src/panel_wire.rs`, and what names a port, a person or an organization is in
`crates/tacsim/src/port_feed_wire.rs`.

`party` follows the same rules. It sends the parties that a player is in and the invitations they
hold, and [its own section](#parties) has the rest. The code is `crates/mush-party/src/panel.rs`.
`home` follows them too, with the homes of a player and the places that let them in as a guest:
[its section](#homes-and-guests), and `crates/mush-housing/src/panel.rs`. So does `atlas.travel`, with a
player's journey, what they watch and what they hold: [its section](#travel-and-stake-outs), and
`crates/mush-atlas/src/travel_panel.rs`.

`campaign` follows them too. It sends the declared operations that a player may know of, the seats that
are offered to them and the muster of an operation, and [its own section](#declared-operations) has the
rest. The code is `crates/mush-campaign/src/panel.rs`.

`build` follows them too. It sends what a player asked the site builder for, their standing with it and
the places that take sites, and [its own section](#the-site-builder) has the rest. The code is
`crates/mush-worldgen/src/panel.rs`.

**A sample of each feed** is in `web/src/lib/fixtures/port/`: `port_industry.json`,
`port_finance.json`, `port_fleet.json`, `port_operations.json` and `port_network.json`. Each is the
engine's answer to a request for every section, by a captain with real business: a work order, a
passenger, a claimed block, a leased rig, accounts, a payment to sign, money set aside, a debt, a contract
on offer, a lot for sale and two purchases, a relay grant, an order in flight and one to obey. A test holds the keys and the kinds of value in each file
to the frame that the server sends today, so write a decoder against them. It is
`port_feed_samples_match_the_live_frames` in
`crates/tacsim/tests/domain_world/port_feed_samples.rs`, and `TACSIM_BLESS=1` rewrites the files.

A seventh feed, `port.passage`, and the frame `port.plan` follow the same rules where they can.
[Their own section](#a-voyage-before-it-is-filed) says how a client asks for them.

`port.jobs` has samples of its own, which `port_feed_gates_jobs.rs` in
`crates/tacsim/tests/domain_economy/` holds to the server in the same way: `port_jobs.json` with a job of
each kind on the board and four that the player took, `port_jobs_passage.json` with the board of another
port than the one where the player stands, and `port_jobs_crew.json` with people for hire and a person
hired.

What that captain has none of, or did not ask for, is in twenty-nine more files, each with only the sections
it is about:

| File | Shows |
| --- | --- |
| `port_industry_bay.json` | A ship in the bay with work under way and loose material aboard, and an order to collect |
| `port_fleet_plan.json` | A sailing plan that has not begun, with what each of its trades would do |
| `port_industry_workshop.json` | A shot-up rig in a workshop: her parts, what her work costs, the loose parts that fit her, and where she can be stowed |
| `port_industry_recipe.json` | One hull at the yard, asked for by `recipe`: the quote of an order, and her price for an organization |
| `port_industry_organizations.json` | The works and the yard to one who acts for an organization, which they may order for |
| `port_industry_core_shop.json` | The fitting shop to a player who stands at its counter with a core in hand, a hull of theirs there and an offer that they made |
| `port_finance_assets.json` | `assets` to the owner of a thing that is lent, reported stolen and owed on, and that goes into their locker |
| `port_finance_lost_ship.json` | `vaults` and `lots` to the owner of a lost ship, whose cargo can be brought into their locker |
| `port_fleet_under_way.json` | A passage under way, and a sailing plan's log |
| `port_fleet_stopped.json` | A ship that was shot out of her passage |
| `port_fleet_held.json` | A sailing plan that is held, with a step of each `kind`, berth arrears, a mind whose claim is on its way, a player in processing after capture, and a passenger delivered |
| `port_passage.json` | A voyage from Stickney to Ceres before it is filed |
| `port_passage_site.json` | One to a mining site, with the leg home, that she cannot leave on |
| `port_passage_coast.json` | One that coasts to be there in 8 hours, with every arrival to choose from and the one that fits what is aboard |
| `port_plan.json` | A sailing plan of three orders that is checked, with what its buys can spend |
| `port_plan_refused.json` | One with two orders that cannot be filed |
| `port_fleet_captives.json` | Four captives: two aboard the ship of the captain who reads it, in port, and two aboard one that is in none, of whom one cannot be let go there |
| `port_fleet_grants.json` | The `unit_grants` of a captain with a rented rig: four loans to them, three that they gave, and what they can lend |
| `port_operations_field.json` | A rig at work under a plan, a rig that the player owns, a block under a paper, a field with another party in it that the player has marked, and a void on offer |
| `port_operations_cab.json` | A rented rig in the bay with its lessee at its console: the loans, the bay slot by slot, what Occator leases, and a billet |
| `port_operations_salvage.json` | A hull under tow in space, with a salvage claim filed on her |
| `port_operations_used_hulls.json` | A restored hull that a recovery house has for sale |
| `port_operations_ticket.json` | One ticket by its `ticket_id`, with its thread in `comments` |
| `port_operations_end_user.json` | The Registry's end-user register, to a player who may apply |
| `port_network_operator.json` | The relays to a reader who acts for the organization that operates them: `representation`, and the `endpoints` of each link |
| `port_network_faction.json` | One faction by its name, to an officer of it: `members`, `voices`, `resources`, and the `receipts` of their standing |
| `port_network_law.json` | `law_receipts` to a buyer: private sales that they can report, and some that they cannot |
| `port_network_foundry.json` | `relay_foundry` and `relay_fleet` to an official of the foundry who stands there, owns three pairs and commands the relief cruiser |
| `port_network_isidis.json` | `isidis_operation` in its notice, to a captain at Stickney: the open work, a bid that they can sell into, and two operations of the past |

`port_operations_cab.json` and `port_operations_used_hulls.json` hold their sections alone, without
[the header](#the-header) that every frame has.

`party.json` beside them is the sample of `party`, by somebody who leads one party, is in a locked
one, and holds two invitations. `the_clients_sample_matches_the_live_frame` in
`crates/mush-party/tests/e6a_party.rs` holds it to the server in the same way.

`home.json` is the sample of `home`, by somebody who pays the rent of one home, waits for staff's
decision on a second, has a third that is under review, and is a guest in a fourth.
`the_clients_sample_matches_the_live_frame` in `crates/mush-housing/tests/e5b.rs` holds it.

`atlas.travel` has two samples from one moment, when a player holds the tour bus at a checkpoint:
`atlas_travel.json` is theirs, and `atlas_travel_passenger.json` that of somebody aboard.
`the_clients_samples_match_the_live_frames` in `crates/mush-atlas/tests/travel.rs` holds them.

`campaign.json` is the sample of `campaign`, by somebody who declared three operations: one still open
with a term of each kind, one that is activated and one that is being settled. They read the plan of a
fourth, whose declarer named them as a side, and the notice of two more. They drive one seat of the first
and took a second, and the muster is of that operation. Its test has the same name, in
`crates/mush-campaign/tests/e7c9.rs`.

`build.json` is the sample of `build`, by a player who asks for one proposal whole. It needs work, and has
one question answered and one open. Their standing has a request in four states. The test has the same
name, in `crates/mush-worldgen/tests/plan.rs`. `from_pack` and `changes` are null in it, and
[described below](#the-site-builder).

`port_trade.json` is the sample of [`port.trade`](#porttrade), and answers a request that names no section, which
this older feed answers whole. A test in `crates/tacsim/tests/domain_economy/coop.rs` holds it to the server.

Four older feeds have samples there too, each held by a test beside its feed:

| File | Shows | Test |
| --- | --- | --- |
| `scenes.json`, `scenes_participant.json` | One scene, to its facilitator with the `votes`, and to a participant without | `crates/mush-scenes/tests/e6b_seal.rs` |
| `mail_letter.json` | The sent folder, and with it a letter that answers another and went to two people | `crates/mush-mail/tests/mail/sample.rs` |
| `intel.json` | A record of the reader's own, and one that a faction shares | `crates/mush-npc/src/query.rs` |
| `tactics_contacts.json` | A contact that is held and one that is lost | `crates/mush-propagation/tests/e7c7.rs` |

Some objects have a `kind`, and other keys for each one. These kinds are in no sample:

| Object | `kind` | Keys beside it |
| --- | --- | --- |
| `crew_status.location` | `unit` | `unit_id`, `unit_name` |
| | `carrier` | `hull_id`, `hull_name` |
| | `stranded` | `unit_id`, `unit_name`, `site`, `port_name` |
| | `port` | `port`, `venue`, `port_name` |
| | `captured` | `carrier_id`, `carrier_name`, `captor_id`, `captor_name`, `since_ic`, `extract_from_ic` |
| `crew_status.hold` | `captured` | `carrier_id`, `carrier_name` |
| | `pickup` | none |
| A `job` in the bay | `rebuild` | `section` |
| | `mend`, `unjam` | `component` |
| | `rearm` | `component`, `rounds`, `good`, `units` |
| | `magazine` | `mount`, `rounds`, `good`, `units` |
| | `crit` | `crit`: `"PdcOffline"` (point defense) or `"SensorDegraded"` (sensors) |
| `lies` of a retrieval | `site` | `site`, `port_name` |
| | `aboard` | `carrier_name` |
| `term` of a job | `by` | `deadline_ic` |
| `location` of a hire | `ship` | `hull_id`, `hull_name` |
| | `unit` | `unit_id`, `unit_name` |
| | `captured`, `elsewhere` | none |

There are no generated TypeScript types for these frames. The server builds them as JSON and not from
Rust structs, so a set of types would be a second copy that nothing compares with the first. The
sample files are the contract.

The feeds that clients already read are older than this page and do not follow all of it.
[A section below](#porttrade) says where `port.trade`, the nearest of them, differs. Others are about a
few keys of [`mail`](#mail) and [`scenes`](#scenes), and [what to read in the frames of the
quarry](#sitemap-and-bodyground) in place of their text, and [the last
one](#the-bridge-in-spacecockpit) describes the bridge in `space.cockpit`. The others are not covered
here.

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
  do not. A request beyond it gets one line and no frame. An answer can also be lost, so stop waiting
  after some seconds.

```json
{ "sections": ["passengers"], "include_completed_passengers": true }
```

| Feed | Sections |
| --- | --- |
| `port.industry` | `facilities`, `recipes`, `orders`, `bay`, `core_shop` |
| `port.finance` | `credit`, `accounts`, `approvals`, `holds`, `assets`, `vaults`, `lots`, `coop`, `coop_offer`, `obligations`, `contracts`, `my_listings`, `my_orders`, `my_sales`, `market_history`, `order_depth` |
| `port.fleet` | `hulls`, `passengers`, `captives`, `crew_status`, `unit_grants` |
| `port.operations` | `license`, `end_user`, `rigs`, `stations`, `claims`, `salvage`, `used_hulls`, `open_fields`, `active_fields`, `tickets`, `notes` |
| `port.network` | `relays`, `envelopes`, `factions`, `my_memberships`, `regions`, `stances`, `law_receipts`, `relay_foundry`, `relay_fleet`, `isidis_operation` |
| `port.jobs` | `board`, `work`, `crew_for_hire`, `crew` |
| `party` | `parties`, `invitations` |
| `home` | `homes`, `guest_of` |
| `atlas.travel` | `journey`, `watch` |
| `campaign` | `operations`, `seats`, `muster` |
| `build` | `proposals`, `standing`, `places` |

Every other parameter changes only the sections named here. The other sections stay as they are.

| Feed | Parameter | Changes | What it does |
| --- | --- | --- | --- |
| `port.industry` | `include_closed` | `orders` | Adds closed orders |
| | `recipe` | `recipes` | Only this recipe, by its code, with [what an order of it takes](#the-works-and-the-yard) |
| | `quantity` | `recipes` | How many runs of that recipe the `quote` is for. One when it is left out |
| | `hull_id` | `bay` | Only this hull, if `+bay` would tell the player of her, and [all of her row](#the-bay) |
| | `include_every_organization` | `orders`, `bay` | Adds the business of every organization. Staff only |
| `port.finance` | `good` | `market_history`, `order_depth` | Only this good, by its code (`metals`) or as the commands take it (`tacsim:metals`). A word that names no good gets the fixed line |
| | `include_closed_accounts` | `accounts` | Adds closed accounts |
| | `include_terminal_contracts` | `contracts` | Adds finished contracts |
| | `include_every_organization` | `accounts`, `approvals`, `holds`, `assets`, `vaults`, `lots`, `obligations`, `contracts`, `my_listings` | Adds the business of every organization. Staff only |
| `port.fleet` | `hull_id` | `hulls`, `passengers` | Only this hull, if the player may see it, and only the passengers booked on her |
| | `include_completed_orders` | `hulls` | Adds the finished steps of each sailing plan |
| | `include_completed_passengers` | `passengers` | Adds finished bookings |
| `port.operations` | `site` | `claims`, `salvage`, `open_fields` | Only this site, by its name, its location or its `site` key. A word that names no site is refused |
| | `own_claims_only` | `claims` | Only the player's own and their organizations' |
| | `include_lapsed_claims` | `claims` | Adds claims that have lapsed |
| | `include_returned_leases` | `rigs` | Adds leases of returned rigs |
| | `include_closed_tickets` | `tickets` | Adds closed tickets |
| | `ticket_id` | `tickets` | Only this ticket, also when it is closed, and its thread with it |
| `port.network` | `include_terminal_envelopes` | `envelopes` | Adds finished orders and reports, and orders that a newer one replaced |
| | `faction` | `factions` | Only this faction, by name or alias, and [its dossier](#factions-and-territory) with it |
| | `faction_id` | `factions` | The same by number. Staff only |
| | `region_id` | `regions` | Only this region |
| `port.jobs` | `venue` | `board` | The board of this market, by its `venue` word, and not the one where the player stands |
| | `kind` | `board` | Only the jobs of this kind |
| `campaign` | `operation` | `muster` | The operation whose muster it is, by its number. Without it `muster` is null |
| `build` | `proposal_id` | `proposals` | Only this proposal of the player's, and [all of it](#the-site-builder) |

## When to ask again: `panel.changed`

The server pushes `panel.changed`. It carries no data. It says which sections changed for this player:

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

The header of an answer carries `revisions` too, with the number of each section in it. The answers
of the port feeds, of `home`, `atlas.travel`, `campaign` and `build` have `started_utc` as well, and those of `party` do not. They were read together
with the data.

**Every number goes up at once** when staff change the rate of the game's clock, when they begin to skip
it ahead, every 10 seconds while it runs ahead, and when it stops: every countdown on the screen is wrong
then. Ask again for what you show. While the clock still runs ahead, a frame has a `now_ic` that is far
past what you counted from the last one: take it, and never count from it backward. It moves one IC hour
a second, so what you count between two answers is up to ten IC hours behind.

These sections have a number:

| Section | Its number goes up when |
| --- | --- |
| `port.trade/balance` | A payment into or out of the player's own credit account is posted, or a sum in it is held or released. Also when the account is opened, closed or frozen. The header of every answer of `port.trade` holds the balance |
| `port.trade/open_quotes` | As `port.finance/my_orders`, which has the open quotes too |
| `port.trade/ship` | The voyage of the ship changes: she is cleared, her launch is held, she leaves, passes a waypoint, is stopped, goes on again or docks, in tow too, or staff place her somewhere else or take her away. For those who may read her hold, also when goods come aboard, leave or are set aside, and, while she is docked where they stand, when a bid of that port that they may see is posted, sold into, refilled or taken down |
| `port.trade/locker` | The player opens the locker of the port where they stand, or goods come into it, leave or are set aside. Also when a debt for its rent (`arrears_minor`) is made, paid or ended. That the debt grows by another day is not told |
| `port.trade/berth` | A ship that the player may see comes to the gallery where they stand, or leaves it. While they stand in any port's gallery, also when an organization's ship is cleared by another officer, or staff take her from a berth, and so she is no longer theirs to take out, or when she is theirs again, wherever she is |
| `port.finance/my_listings` | A listing or a bid that is the player's, or that of an organization they act for, was posted, sold from or taken down |
| `port.finance/my_sales` | The player sold into a bid, or such a sale settled or fell through. Not when the goods are handed over: the sale settles within about a minute after that. Not when the time for the hand-over is up either |
| `port.finance/my_orders` | The player has asked a price, paid, or had the goods come, or a sale fell through. Also when nothing can come of an open order any more, because the listing changed or is gone |
| `port.finance/credit` | As `port.trade/balance` |
| `port.finance/accounts` | The same of an account in the list, and when one is opened, closed or frozen or gets another rule. Also when a payment begins or ends to wait for the player's signature, and when staff change who signs while one waits: whoever signed before is told too |
| `port.finance/approvals` | A payment that waits for the player's signature was asked for, signed by somebody, denied or made. Also when staff change who signs for its account: it goes from the list of one and comes into that of the other |
| `port.finance/holds` | Money was set aside on an account of theirs, by them or for them, or it was taken or given back. Also with each change of `approvals`, because whoever is named to sign follows the account, and what is held on it, while a payment waits |
| `port.finance/assets` | A row of theirs comes, goes or reads otherwise: a thing changed hands, was lent or taken back, somebody got a claim on it or lost it, it was reported stolen, stopped or let go again. Nobody is told of a change that their own row does not show |
| `port.finance/vaults` | A vault of theirs, or one that they may look into, was opened, closed, frozen or thawed, or changed hands: both who had it and who has it now are told. Also when goods came into it or left it, when a thing was put in or taken out by command, and when the ship it is aboard was lost or brought in |
| `port.finance/lots` | A lot came into a vault of theirs, or one that they may look into, or left it. Also when one was split, merged or dissolved there, or began or ceased to be held, as for a listing. And whatever is told of the vault itself, but for a mere quantity of goods |
| `port.finance/contracts` | Anything in a contract of theirs, or of an organization they act for, was written: its terms, somebody's acceptance, a condition that is met, its state |
| `port.finance/obligations` | A debt that the player or an organization they act for owes or is owed was made, paid or ended. Of a charge that repeats, also each time that it is taken or missed, and when its rate changes |
| `port.finance/coop` | The Co-op's books of the player were written: they signed, sold something under the charter, filed or finished a buyout, or the charter ended. Also when another character of their account signs in their place, and when the ship's lease changes its state, which `in_force` goes by |
| `port.industry/orders` | An order that the player reads was booked or written: its draft has landed, a delivery or a collection was sent off or has landed, the output has come, it is closed, the hull that it made is ready. Within some seconds it is told too when the work begins or ends, and when bought goods come into the escrow. The progress of work that goes on is not told, nor a change of what somebody sells or of the fee |
| `port.industry/core_shop` | The counter has taken an order of the player's, reached another stage of it or ended it, and an offer that names them was made, replaced, withdrawn or taken. A core that changes hands in another way is not told, nor what stands in the way of an act |
| `port.industry/bay` | The bay has written something down of a hull whose row the player reads: an order taken, waiting, done or canceled, a berthing or a stow, a part taken off, a scrap, a bale's return. To somebody who only stands by her it is told when `+bay` would print something new for them, and when a berthing or a stow takes her out of their room. To one who works on her by a grant over that hull alone it is told only what becomes of their own order. Damage done elsewhere, goods moved in the hold, a sale of the hull and a refit by the Co-op's yard are not told: for the refit of the ship that they act from, ask when `port.trade/ship` changes too |
| `port.fleet/hulls` | The voyage of a ship in the list changes, as above, or the player's own sailing plan does. When the hour at which she leaves changes, or the Co-op's yard refits her, for everybody who may see her. When another officer of an organization is cleared to take its ship out, or staff take her from the berth to which another flew her, she goes from the player's list, and that counts too. For the one who commands her, also when her `posture` changes and when something is written of her `mind`: a claim is asked for, admitted, given up, or closes, or her last passage is written up, which `can_seal` waits for. For those who read her `berth_arrears`, also when a debt in it is made, paid or ended. See below for what is not told |
| `port.fleet/passengers` | A booking of the player's as captain is made, boarded, delivered or canceled, and when its fare is held, paid or given back. That the ship or the captain moved is not told, though `can_board` and `can_cancel` depend on it: ask when `hulls` changes too |
| `port.fleet/captives` | Somebody is taken captive by the player or held aboard the ship that they command, is hurt or healed there, or is let go, handed over or lifted out. Also when the player is taken captive themselves, or is free again, and when the last crew record that could not be read is replaced. That a captive has asked for extraction is not told. Neither is that the ship docked, which can change `released_to`, nor that the player commands another ship now, or none, which changes who is in the list: ask when `hulls` changes too, and when `commanded_hull_id` is not the one that you hold |
| `port.fleet/crew_status` | Anything in the player's own record is written: hurt, stranded, held, under treatment, on the way to a port, fit again. Which carrier an open field has them aboard is told when the field settles |
| `port.operations/license` | The player's license is bought or runs on for more |
| `port.operations/rigs` | A rig of theirs is leased, paid for, forfeit or handed back, gets another posture, or has done something on a site: an act that starts or ends, a cycle of its run, a line in its log. Also when a lease on another rig in their bay begins or ends. A refit by the Co-op's yard, which gives the ship a `bay` or takes it away, is not told: ask when `port.fleet/hulls` changes too |
| `port.operations/claims` | A claim of theirs, or of an organization they are a member of, is staked, renewed, released, contested or lapsed, and when they lose one by a contest. When the Registry has taken the fee of a claim of theirs, which `can_renew` and `can_release` wait for. And with each change of a rig of theirs, because the stakes and the tonnes worked go by it |
| `port.operations/salvage` | A row of `custody` that they have comes, goes or reads otherwise, and when what they know of a site's salvage does |
| `port.operations/open_fields` | A field opens or settles at a site where they have a ship, a rig, a standing claim or a place in the field. Nobody else is told, though anybody may ask |
| `port.operations/active_fields` | Their own row comes, goes or reads otherwise, and when a void is offered to them or they take it. When they log in it is told again if an offer is still open, and so is one that waited until they came back |
| `port.network/law_receipts` | A private sale of theirs settles, or one side's report of it lands. That the player moved, that the day for a report is over and that they lost the goods' store are not told, though `can_report` depends on them: ask when the player arrives at a port |
| `port.network/relay_foundry` | A pair of the player's is claimed, collected, installed or removed. For an official who stands at the foundry, also when its book is written. That a half was loaded, unloaded, sold or lost is not told, nor that somebody discovered it, nor what stands in the player's room: ask after the player's own act and when they come into a room |
| `port.jobs/work` | A job of the player's is posted, taken, loaded, handed over, paid, late, withdrawn or over, or a sounding counts for their survey. It is told to those who posted it and to those who took it. Also when the ship docks that carries the goods of a haul, to her pilot |
| `port.jobs/crew` | Somebody is hired or leaves, or a wage begins, falls behind for the first time, or is paid again. It is told to the employer. A hire who moves is not told, nor a further day unpaid |
| `party/parties` | A party that the player is in changes in any way, or they join, leave or lose one |
| `party/invitations` | An invitation of theirs comes or goes, its party gets another leader, or it fills up. Also when they join or leave a party, because that can change what they may accept |
| `home/homes` | A row of the player's comes, goes or reads differently: they move in or out, somebody else does, a guest is let in or sent away, the `status` or the `standing` changes, or a home goes under review or comes back. A name that somebody changes is not told, nor that the rent is owed by somebody else now, which `leaving_ends_it_for_all` depends on |
| `home/guest_of` | The player is let into a home or sent away, it ends, or it goes under review or comes back. What else happens there is not told |
| `atlas.travel/journey` | A journey of the player's, or of the vehicle that they are aboard, begins, passes a checkpoint, is held, goes on or ends. Also when they step aboard or off on the way. That a ship leaves or docks is not told here: `port.trade/ship` is |
| `atlas.travel/watch` | The player begins or ends a watch, an order to wait, or a hold, whoever ended it. Also when they move and it reads differently there, and with each change of `journey`, because nobody can go and watch while they are under way. That the vehicle at their stop came, left or was blocked by somebody else is not told, though `vehicle_here` shows it. **Whether somebody whom they wait for travels, stops or arrives is never told** |
| `campaign/operations` | The player's own row of an operation reads differently after a write: it is declared, its terms, its units or its `state` change, or a part of it is settled. Of a notice only its times and its declarer are in the row, so nothing tells that the operation has begun or ended. Not told are a public operation in which the player has no part, that an old one left the list, and what `can_activate` asks of the account |
| `campaign/seats` | A seat of the player's list comes or goes, or reads differently: it is offered, taken, activated or given up, the roster is locked, or its operation ends or is hidden. Whoever does not drive a taken seat is not told that somebody activated it. Not told are that the time of an offer is up, for which `expires_ic` is there, that a player lost their seat because its unit or its crew moved away, and that a character of their account sat down at a station of a locked roster |
| `build/proposals` | A proposal of the player's is made, answered, steered, built, withdrawn or dropped, or its planning ends. That is minutes after the press, and it is not the player's own act |
| `build/standing` | A request of theirs is made, planned, built, reviewed, withdrawn or dropped, or staff set their cap or give them a strike |

Another's claim is not told in `claims`. Neither is what a gate asks of something else: the time, the
player's money, their license, or where their ship is. In `salvage` that is also a field that opens at the
site and a landholder's refusal.

**What another party in a field does is not told,** but for one that joins, which `party_count` shows.
Neither is that a third person was handed evidence of a recovery. The player's own row stays the same, so
the number does too. In `active_fields` the clock `at_field_ms` runs on without a hint.

A number counts only what its row says. Something else in the section can change without it: the
damage of a ship, what goods cost, or everything that depends on where the player
stands when they walk on. A charge, a deadline and a hopper that fills run on between two answers. Ask
after the player's own act, and when a time on the screen has passed.

In `port.finance` a gate is told only with its own row. `can_pay` and `can_accept` move with the money in
the account, and what a player may do for an organization with the rights that they are given or lose: ask
for the section when the player opens the desk. A request for a signature lapses without a hint, at its
`expires_utc`. An offer to renew a mind's license is told to `contracts` when it is paid, and not when the
game makes or closes it. `can_recover` in `lots`, and where a lot can be brought to, go by where the player
stands, and `can_close` in `vaults` by orders, hauls and listings that name the vault: ask for both when the
player opens the desk and when they walk on. `can_deposit` and `deposit_into` in `assets` go by where the player and
the thing are, and by vaults and contracts: ask for them then too, and when `vaults` or `contracts` changes. Nor does a hint say that somebody carried a thing out of a vault by hand.

`can_buy_out` and `can_release` of `coop` move with where the ship and the player are, and with her hold.
`can_buy_out` and `buyout_gap_minor` move with the money too. None of that is told: ask when `credit` changes, and
when the player opens the desk. That a player sold the ship that they had bought out is not told either, though
`title_is_own` goes by it. Of `coop_offer` no change is told, because the terms seldom move and the free ships
are everybody's.

**Six things in `hulls` change without a hint too.** A debt in `berth_arrears` grows with each IC day that is
not paid. `can_pay` there goes by the money, so ask again when `port.finance/credit` changes. A `forecast` goes by
the board, the hold and the money, and is as old as the frame: ask for it again when the player opens the plan.
While something on the way holds a ship, her `arrival_ic` and each `due_ic` move back with the clock, and the hint
comes when the inspection or the fight that held her is over. A `mind` is `"unfit"` from the moment when her core or her title changes, and the hint comes
some seconds later, when its claim is closing. `can_seal` goes by her core, and by how many minds the player has
sealed of late, which are not told either. Each `can_refit` goes by where the ship and the player are, by what is
in her hold, by the rigs in her bay, and by her repairs. Ask again when `port.trade/ship` changes, for the hold;
when `port.operations/rigs` does, for the rigs; when `port.industry/bay` does, for an open order and for repairs;
and when the player comes to the yard's desk.

### Sections with no number

Nothing counts these sections, so their number is always 0 and `panel.changed` never names them. Ask
for them when a window opens, and give the player a Refresh button.

| Feed | Sections |
| --- | --- |
| `port.trade` | `listings`, `market_bulletins`, `simulator`, `simulator_history` |
| `port.industry` | `facilities`, `recipes` |
| `port.finance` | `coop_offer`, `market_history`, `order_depth` |
| `port.fleet` | `unit_grants` |
| `port.operations` | `end_user`, `stations`, `used_hulls`, `tickets`, `notes` |
| `port.network` | `relays`, `envelopes`, `factions`, `my_memberships`, `regions`, `stances`, `relay_fleet`, `isidis_operation` |
| `port.jobs` | `board`, `crew_for_hire` |
| `build` | `places` |

**A grant lands a moment after its command, and nothing tells of it.** After `@unitgrant/issue` or
`@unitgrant/revoke` ask for `unit_grants` again after a second or two. Somebody else can give the player a
grant or take one back at any time.

**`isidis_operation` changes for everybody at once,** and a hint to every player on the server would not be worth it.
Ask again when a time in it has passed, `opens_ic` or `closes_ic`, and after the player took a job or sold into the bid.
`can_take` of a haul goes by where the player's ship is docked, and `can_sell` by where the player is: ask when
`port.trade/ship` changes too, and when the player comes to another room.

**The player is not the only one who changes `stations`:** the captain, whoever has the command station,
and staff can give them a seat or take it away. `used_hulls` is a public list.

[`port.passage`](#a-voyage-before-it-is-filed) has no sections, so its `revisions` is always empty. The ports
move, so a voyage is another one from minute to minute, and it goes by the hold, the tank and the money too.
Ask again when the player changes the voyage, when the voyage of the ship or what is in her hold changes
(`port.fleet/hulls` and `port.trade/ship`), and before they press the button. Ask again too when the player comes
into another room: from ashore `can_depart` is always false, and no number tells that they came aboard.

### The rules for a client

- **Keep the number beside each section, and compare for "different", not for "larger".** The number
  to keep is the one in the header of the answer. When a frame shows another, the section is old. Ask
  for it if it is on the screen, and otherwise when it next is.
- **When `started_utc` is another one than before, everything you hold is old,** even where the
  numbers agree. The count begins again when a player comes back after they left the game, and when
  the server restarts.
- **Every new connection gets a frame within about a second,** even when nothing has changed: after a
  login, after a resume, and when the server is back after a restart. `revisions` is empty if
  nothing has changed since `started_utc`. Compare what you hold with it as with any other frame.
- **While the server cannot write its store, no frame comes.** After a new login or a refused resume,
  take what you hold for old until the first frame has come.
- **An answer from before the first frame has a `started_utc` of its own.** When that frame brings
  another one, the server was restarted in between, and the answer is old too. An answer of `party` has
  none, so nobody can tell.
- **Answers can come in another order than their requests.** A refusal can come at once while the server still
  works on an earlier request. When an answer comes after the refusal or the loss of a newer request, show it,
  but as old and with that line. When it comes after the answer to a newer request, drop it.
  An answer of `port.passage` with `ask_again_utc` is no refusal and has no voyage: what you hold stays, as old but
  without a line, and so does the answer to an earlier request that comes after it.
- **One answer starts one timer.** Where a section says to ask again when a time in it has passed, ask once.
  A refusal of that request starts no other one: show its line and a Refresh button.
- **An answer is at least as new as the frame that you ask on,** even when you ask at once.
- **At most one frame comes in a second.** Apart from the first frame of a new connection, which goes
  to the player's other connections too, none comes when nothing has changed.
- **A frame can come for nothing.** The new answer may then be the one you hold, so do not tell the
  player that something changed.
- **The numbers belong to the character.** Each of their connections gets the same frame.
- **There is nothing to ask for.** A `PanelSubscribe` for `panel.changed` gets one line and no frame.

## What is offered to the player: `panel.offers`

The game makes the player offers in sentences: a price, a fare, a person for hire. **Never make a
button from a sentence.** Another player can write the same words. `panel.offers` has the offers that
stand for this player as data, and a client makes its buttons from them alone. A sample is
`web/src/lib/fixtures/port/panel_offers.json`.

The server pushes the whole list, within about a second of a change, and to every new connection. Only
the newest frame counts. There is nothing to ask for. The first frame of a connection can come before its
`session_info`. Keep it: it is for the character of that connection, and the server does not send it again.

```json
{
  "schema": { "id": "panel.offers", "version": 1, "retain": "latest" },
  "offers": {
    "rows": [
      {
        "id": "accept_quote:42",
        "verb": "accept_quote",
        "act": "spending",
        "command": "+market/accept 42",
        "ends": { "clock": "utc", "at": 1797970800 },
        "row": {
          "feed": "port.finance",
          "section": "my_orders",
          "params": {},
          "list": "my_orders",
          "match": { "id": 42 }
        },
        "from": null,
        "terms": null,
        "can_accept": null,
        "accept_blocked_text": null
      }
    ],
    "total": 1,
    "truncated": false
  }
}
```

| Key | Meaning |
| --- | --- |
| `id` | Names the offer. When its terms change, it is another offer with another `id`. |
| `verb` | What the player does who takes it up, from the table below. Leave out an offer with a word that you do not know. |
| `act` | `"spending"` when it costs the player money, now or as a wage, and `"plain"` otherwise. A plain act goes through on one press. A spending one shows what it costs and asks again. A third mark, `"ending"`, is kept for an act that ends something; no offer has it now. |
| `command` | The whole command that takes it up. Send it as it is. |
| `ends` | [When it is over](#times), on the clock `"utc"` or `"ic"`. Null when no clock ends it. |
| `row` | Where its gate and its terms are, when a feed has them. Null when no feed has. |
| `from`, `terms`, `can_accept`, `accept_blocked_text` | Who makes it, what it says, and the answer of the command's own check, when `row` is null. All four are null otherwise. |

**An offer with a `row` points at a row of another feed.** Ask that `feed` with `section` in `sections`, and
with `params` beside it. `list` leads to the list in the answer: `core_shop.offers` is `offers` in
`core_shop`. The row is the one that has every value of `match`: `person.id` is `id` in `person`. Draw the
button from the flag of that row, and take the names and the figures from it. When the row is not in the
answer, or its flag is null, draw no button. When its flag is false, the offer cannot be taken now: draw the
button closed, with the reason of the row. `my_orders` has no flag: an order can be taken while its `state`
is `"open"`.

**An offer with other terms can have the same row, and for some verbs the same command.** So a first press belongs to the `id`,
and it is over when that `id` is no longer in the list. When an `id` is new, a row that was read before it came
can have the terms of the offer before: ask again, and draw no button until the answer is there.

`tacsim.quests` is the one feed there without sections, so `section` is null. The server pushes it too, and
its list `available` is a plain array. The row has the command that declines the quest as well.

| `verb` | `act` | Where it is | What it is |
| --- | --- | --- | --- |
| `accept_quote` | `"spending"` | `my_orders` in `port.finance` | A price that the market quoted, by `+market/quote` or because it had moved |
| `accept_fare` | `"plain"` | In the offer | What a traveler pays for their passage, by `+passage/offer` or in a talk with them |
| `hire_crew` | `"spending"` | `crew_for_hire` in `port.jobs` | A person whom `+sortie/crew` showed, on those terms. Gone while the player is in another room, and when they read the list anew without that person |
| `accept_survey` | `"plain"` | `board` in `port.jobs` | The commission that the player last read with `+survey <id>`, for ten minutes. It can be on the board for longer, and `+survey <id>` offers it again |
| `buy_core` | `"spending"` | `core_shop` in `port.industry` | A core, or a ship with one, that another player offers to this one |
| `accept_quest` | `"plain"` | `available` in `tacsim.quests` | A quest that a person here offered, by `+quest/offer` or in a talk |
| `join_party` | `"plain"` | `invitations` in `party` | An invitation to a party |
| `accept_seat` | `"plain"` | `seats` in `campaign` | A seat of an operation that nobody has |

The `terms` of `accept_fare`:

| Key | Meaning |
| --- | --- |
| `fare_minor`, `fare_text` | What the traveler pays on arrival, by the rule for [money](#money-and-text) |
| `to` | The port they want to go to, with the [three keys](#ports) |
| `hull_id`, `hull_name` | The player's ship that it was said for. The offer is over when they command another one there |

### The rules for a client

- **An offer that is not in the newest list is over.** It was taken, withdrawn or replaced, or its time is
  up. The frame does not say which. Take its button away.
- **The newest offer comes first.** The list has 16 at most, and the oldest are cut.
- **Hide an offer that the player dismissed by its `id`.** It stays in the list while it stands.
- **The three clients say the same words** for each verb:
  `web/src/lib/fixtures/offer_buttons.json` has them, with the row that each is made from. `parts` there has the
  same words split up: `act`, `kind`, `subject`, `detail`, `figure` and `money` (`in` when the player is paid, `out`
  when they pay, null without a price). A client that draws rows takes the parts, and one that draws one button takes
  the `label`. A wage is in `detail` and is no figure, since it is no total.
- **Tell the player the time that is left** of `ends` in real time, and nothing when it is null.
- **Two marks can disagree.** `+survey/accept <id> go` is `"plain"` here, and it is on the server's list of the
  acts that ask again. Ask again when either says so.
- **An offer can come back.** A person for hire and a quest are offered by who is beside the player: the
  offer is gone when one of them leaves the room, and it is there again when they are back and it still stands.
- **Forget every offer** at a login, and when a resume is refused. The first frame of the connection comes
  within about a second, also when it is empty.
- **A command can still refuse**, as [behind every flag](#what-the-player-may-do). Show its sentence.
- **The offers belong to the character.** Each of their connections gets the same frame, and nobody else
  gets one.
- **Not every command in a sentence is an offer.** The jobs that `+market/jobs` prints, the step after a
  fare is agreed (`+passage/board`) or a person is hired (`+sortie/board`), and the second asking for goods
  that are late (`+market/accept` of an order that is `"paid"`, or of a row of `my_sales`) are not in the
  list. Their feeds have the rows and the flags.

## The header

Every frame starts with the same keys, whatever sections were asked for.

| Key | Meaning |
| --- | --- |
| `schema` | `{ "id": "port.fleet", "version": 1 }`. Refuse a version you do not know. |
| `enabled` | `false` where the game is switched off. Then nothing but `schema` follows. |
| `params` | The parameters as the client sent them, or `{}`. They say which request this answers, when a client asks one feed for two things at once. |
| `revisions` | The number of each section in this answer, by the names of [`panel.changed`](#when-to-ask-again-panelchanged). It is 0 for a section that has not changed or has no number. |
| `started_utc` | When the server began to count for this player, as in `panel.changed`. |
| `now_ic`, `now_utc` | The two clocks when the frame was made. |
| `ic_rate` | How many seconds of game time pass in one second of real time: 24 in play. Count down with it and do not write 24 into a client. It is the rate of the clock now, so take the last frame's. |
| `port`, `venue`, `port_name` | The port the player stands in, or three nulls. |
| `aboard_docked_port_name` | The name of the port, when the player is aboard a ship that is docked there. |

**A new key or a new section does not raise the version.** Only a change to what is there does. So a
client can be older than the server: leave a key that you do not know unread, and do not refuse the
frame for it.

A feed may add header values of its own. `port.fleet` adds `active_hull_id`, the ship to show first,
and `commanded_hull_id`, the ship that `+ship` acts on, and with it `/order`, `/orders`, `/undock`,
`/lift`, `/plan`, `/hold`, `/board` and `/posture`. They can differ. `+ship/leave` leaves the ship that the player
is aboard, whichever that is. `party` has neither `started_utc` nor the four keys that name a
port, and it adds `can_create`. `home` and `atlas.travel` have none of those four either. Neither has `campaign`,
which adds [`can_declare`, `live_count` and `max_live`](#declared-operations), nor `build`, which adds
[`max_brief_bytes` and `max_answer_bytes`](#the-site-builder).
`port.finance` adds `history_period_ic_secs`, how long one period of [the past prices](#past-prices) is, and
`history_window_periods`, how many of them the server keeps. `port.industry` adds `storage_grace_ic_days`, how
long a finished output is stored without a charge, and [`open_contract_count` and
`max_open_contracts`](#the-works-and-the-yard).
`hull_refused_text` is null, or a line that says why `hulls` has no row for
the `hull_id` that was asked for. The line is the same when there is no such ship and when the player may
not see her. When the record of a yard-built ship cannot be read, a player who would have her in the list
gets the mark in `hulls` instead ([see below](#null-absent-and-unreadable)). Any other ship is listed in
the map of a port, and when that map cannot be read the line comes for her too. `no_ship_text` is null, or
the line with which `+ship` tells the player that they have no ship.

## A ship and her crew

These rules are for `port.fleet`. Each flag is the answer of the check that the command itself makes,
and the text beside it is the line with which the command would refuse. **Another ship is the
exception:** the text can name the ship that the command would act on instead. That is the one with
`is_commanded`, and for `can_leave` the one that the reader is aboard. The command does not refuse
there. It edits, launches or leaves that other ship, so send none for this row.

- **`can_order`, `can_undock`**: whether `+ship/order` and `+ship/undock` take this ship from the reader
  now. Only the row with `is_commanded` can say yes. What is typed is checked later: the step, or the
  destination with its stores, load and bay. `can_undock` also says no for a ship on sale, or one with
  goods still promised into or out of her hold.
- **`is_captain`** is whether the reader is her captain, who may commit her to an
  [operation](#declared-operations). It is not `is_commanded`: an organization's ship that is docked with nothing filed takes
  `+ship/undock` from any member who may take her out, and has no captain.
- **`can_board`, `can_leave`**: whether `+ship/board` takes the reader aboard her now, and whether
  `+ship/leave` takes them ashore. Whether the lock cycles and a berth aboard is free is checked later.
- **`posture`** is what a mind flies her on while her crew has no link: `"return"`, `"guard"` or `"hold"`.
  `+ship/posture` tells it of the commanded ship alone, so it is null in every other row.
  `may_set_posture` is whether the command sets it now, and `set_posture_blocked_text` why not.
- **`berth_state`** says where she is: `"docked"` at a port, `"settled"` on the pad of a mining site,
  `"under_way"` on a passage, `"free_flight"` when she has left the lanes or is at an orbital cluster, or
  `"elsewhere"` when it is none of these. The first two come with the port. In free flight
  `voyage.passage` is null, because she is on no passage, and `voyage.departed` is the one she last left
  on.
- **`voyage.passage`** has the `status` `"departing"` from the clearance until she leaves, and then
  `"under_way"` with `arrival_ic`. `is_held` is true when her clearance is filed and the passage cannot
  begin. She stays `"departing"` until staff mend the cause or stand the clearance down.
  `voyage.pending.held_text` is the line with which the pilot was told, and null while nothing holds her.
  `phases` is the whole passage in order, all legs together: a `kind`, `"burn"`, `"coast"` or `"brake"`, and
  `until_ic_secs`, when it is over, counted from the departure. Every leg burns and brakes, and one with
  time to spare coasts between the two. It is null before she leaves, and when she flies no plan of her
  own, as after staff sent her off. `ship.voyage` of `port.trade` has the same key.
  `voyage.pending.plan.coast_ic_secs` is how long a filed passage will coast.
- **`voyage.last_seq`** is how many departures this ship has ever made. It is 0 before the first, it never goes back, and it
  is null when the record cannot be read.
- **`voyage.legs`** has every leg of her passage, in order: `to_name` is where it ends, `ic_secs` how long
  it takes, and `is_done` whether she has passed its end. `due_ic` is when she will, so it is null for a
  leg that is done. It moves back while something on the way holds her, as `passage.arrival_ic` does. The
  list is empty for a ship that is berthed, cleared to leave, or in free flight.
- **`voyage.stopped_text`** says why her passage stopped, and is null for every other ship. She is
  `"elsewhere"` then, `passage` is null, and `legs` still shows how far she came, with no `due_ic`. She
  goes no further until she is towed in or staff place her.
- **`refit`** is what the Co-op's yard would do with the commanded ship, and null in every other row. It has a
  row for each `+coop/refit <to>`: `to` is `"prospector"` for a Dray-P, or `"standard"` for the way back.
  `can_refit` is whether the yard does it now, and `refit_blocked_text` why not. It is never open for the fit that
  she has. The list is empty where no yard refits. The yard takes no money and no time, and the command has
  no step to confirm, so let the player confirm it.
- **`structure_damage`** is the line that [the bay](#the-bay) has under this name. It never says that she is whole.
- **`mind`** is the mind sealed aboard, as `+ship/mind` tells it of the commanded ship. It is null in every
  other row, and for a reader whom that command refuses. `state` is one of these:

  | `state` | Meaning |
  | --- | --- |
  | `none` | No mind is aboard |
  | `refused` | None is, and the Registry did not admit the last one asked for |
  | `admitting` | The claim of the license `license_id` is on its way |
  | `aboard` | The mind `name` is aboard under `license_id` |
  | `unfit` | The mind `name` no longer fits her, and its claim is being closed |
  | `closing` | The claim on the last one is closing |

  `holds_hull` is true while the claim holds her as she is, so that no yard changes her fit. The `name` is a
  player's own word: show it as plain text.
- **`can_seal`, `can_unseal`**, with `seal_blocked_text` and `unseal_blocked_text`: whether
  `+ship/mind filed:<license> go` and `+ship/mind off go` are open. The license itself is checked when it is
  sent: whose it is, whether it still runs and has a free seat.
- **`aboard`**: whether the reader is aboard her.
- **`status_line`** is the first line of `+ship`, for people. In free flight it says only that she is
  under way.
- **`may_trade_hold`**: whether the reader may buy and sell from her hold, by `+market` or by a step of
  a plan. A pilot of an organization's ship may fly her without it.
- **`berth_arrears`** is what is owed for her berths at every port. `debts` has a row for each debt, since
  `+debts/pay <debt_id>` pays one at a time, so a port can come twice. It is null for a reader who is not
  the debtor and does not act for the organization that is. `+debts` lists only a player's own debts,
  so an organization's arrears show here and not there, and their `can_pay` is false.
- **A step of a sailing plan** has the port where it will run, when that is known. For a `depart` that is
  the port she leaves, and `what.to` is where she goes. In free flight she may dock at any port, so only
  the steps after the next `depart` have one.
- **`fare_reserved`, `paid`** in a row of `passengers`: whether the traveler's fare is held for the passage,
  and whether it was paid to the captain. A booking is `"booked"` before the fare is held, and
  `"delivered"` before it is paid. When a passage is canceled the fare goes back, and `paid` stays false.
- **`can_board`, `can_cancel`** in the same row, with `board_blocked_text` and `cancel_blocked_text`:
  whether `+passage/board` and `+passage/cancel` are open. Whether the traveler finds a way to the berth and
  a free bunk is checked later.
- **`crew_status`** is the player's own record and nobody else's. Somebody whom no field ever touched has
  none: they are `"fit"`, and `at_ic` and `location` are null. When `record_unreadable` is true nobody
  knows, so `condition` is null and is not "fit".
- **`can_extract`** in `crew_status`: whether `+sortie/extract` is open. For a captive it opens at
  `extract_from_ic` of the `location`.
- **`waiting_for_bed`** of a `treatment`: every bed in the port's medical room is taken, so `due_ic` is that
  of the full time. It comes nearer when a bed is free. In a port without a medical room it is false.
- **`captives`** are the people whom the player took, and those held aboard the ship that they command,
  whoever took them. Nobody else reads of them. It is null for a player who is held themselves or waits
  for a pickup, because `+ship/captives` refuses them.
- **`can_release`** of a captive: whether `+ship/release <person_id>` lets them go now. `released_to` is where
  that leaves them, with a `kind` as in `crew_status.location`: `"port"`, set down in its arrivals, or
  `"carrier"`, where they stand, aboard the ship.
- **A captive** still sees the ships that are theirs, and none that they only had a station on.

### Her sailing plan

`orders_plan` goes to the author of the plan alone. It is null for everybody else.

`next_due` is what the plan does next, and its `text` is what `+ship/orders` prints after "Next due:".
`step_id` is the step, and null when none is left. `state` is one of:

| `state` | Meaning |
| --- | --- |
| `done` | Nothing is left to do |
| `paused`, `held` | Nothing happens until `+ship/order resume`. For `held`, `hold` says why |
| `inflight` | The step is being carried out |
| `next_tick` | The step runs on the next tick, some seconds from now |
| `scheduled` | The step is a departure from where she lies, due at `due_utc`. One that is not after `now_utc` is due now |
| `waiting` | The step waits for what `waits_for` says: `"docking"`, until she docks at the next port (also while she still lies at her berth, cleared to leave), or `"parking"`, until her rigs are parked |

`due_utc` is there for `scheduled`, and for a departure that waits for docking while its hour is ahead:
she leaves no sooner than both. `departs_utc` of the plan is another thing: the hour that
`status_line` names, so it is null when she is neither docked nor settled.

`forecast` of a step is what a buy or a sell would do as the hold, the money and the board stand, after
the steps before it. `+ship/plan` prints the same. `units` is what it would trade, at
`unit_price_minor` each, with `vendor_name` at the other side. `cut_by_text` is null, or says why that is
less than the step asks for. That is what runs short, such as `"funds"`, or for a step that is not carried
out a sentence that begins with "it would be passed over" or "it would hold", with no price. A step with
`short=skip` or `short=hold` trades all of it or nothing, and one that buys too little fuel or stores for
the next departure holds. A `fill` with enough aboard buys 0, and nothing cuts it. Nothing is promised, and
another trader can come first.

`forecast` is null for a step that is no trade, that is finished, or that comes after the next departure or
stop, or after a step that would hold. It is null for every step in three cases:

- She is at no port, or `can_order` is false. The prices of a port are for those who are there.
- A step is being carried out, so `inflight` is not null. What a sale pays and what a buy brings aboard are
  not there to count until it is done, as a rule in a minute or two.
- The reader asked too often. A forecast takes work, so a reader gets it 8 times at once and then once in
  2 seconds. `forecasts_from_utc` of the plan is the second from which they get it again, so ask once more
  then. It is null in every other case. The rest of the plan is there all the same. A check of a plan with
  `+ship/order check` and the dry run of `+ship/plan` count for the same limit.

| Object | Flag | Reason | The command |
| --- | --- | --- | --- |
| The plan | `can_pause` | `pause_blocked_text` | `+ship/order pause`. A plan that is paused already takes it too |
| | `can_resume` | `resume_blocked_text` | `+ship/order resume` |
| A row of `steps` | `can_strike` | `strike_blocked_text` | `+ship/order del <id>` |
| | `can_skip` | `skip_blocked_text` | `+ship/order skip <id>` |
| | `can_move` | `move_blocked_text` | `+ship/order move <id>=<place>`, with a place from `move_min` to `move_max`. They count as `position` does |

A `what` of the kind `depart` has `arrive_utc`, the second that a clock hour was fixed to, or
`arrive_after_utc_secs`, so long after she leaves, and `fuel_t`, the most that she may burn. Each is null when it
was not named. She does not wait for her hour: when it cannot be kept she sails for another, and the log says so.

A plan holds `max_step_count` steps. When it is full, a new step takes the place of a finished one, and
is refused when there is none.

## A voyage before it is filed

### Asking what it takes

`port.passage` answers for the ship that `+ship` acts on. It has no `sections`.
Its parameters are `to`, the `venue` word of a port or the name of a place in open space, `via`, a place on
the way, `throttle`, from 250 to 1000, `arrive`, the text of `arrive=` (`+8h`, `+90m`, or `07:10` in UTC),
and `fuel`, the most tonnes that she may burn. Each is read as `+ship/undock` reads it. **The server knows no
player's time zone:** turn an hour that the player names into UTC, and say every hour in the player's own time. Beside the usual keys
the header has:

| Key | Meaning |
| --- | --- |
| `hull_id`, `hull_name` | The ship, or null when the player has none |
| `from` | The port where she lies, with `about` as in `destinations` |
| `destinations` | The ports that she can clear for from there, a plain array. `is_site` says that one is a mining site. `via_options` are the places that `via` takes on the way. `about` is [what the place is](#what-a-place-is). Empty when she is at no port |
| `refused_text` | Why there is no `passage`: the line with which `+ship/plan` refuses, or that the player asks too often |
| `ask_again_utc` | The second from which a player who asked too often gets an answer again, else null |

**Take the list of ports from `destinations`,** and hold none in the client. Without `to` the answer is this
header alone, and that is not limited. A passage takes work, so a player gets one 8 times at once and then
once in 2 seconds.

`passage` has the figures of `+ship/plan`, for the weight that she **leaves** with: what is aboard, or what the
voyage takes where that is more. So an arrival burns the same before and after its fuel is bought. A captain
who stands ashore gets them too, counted as aboard, because fuel is bought there.

| Key | Meaning |
| --- | --- |
| `can_depart`, `depart_blocked_text` | Whether `+ship/undock` with the same words takes her now, or the line with which it refuses. It is the departure's own check. When the tank or the locker is short, it says what to buy, and a second line names the `fuel=` that fits, or for a mining site the throttle, or says what is missing. From ashore it is always false |
| `plan_blocked_text` | Why there are no figures, for instance a rig that is out or a hold that is too heavy. Those that need a plan are then null |
| `route`, `waypoints`, `throttle_permille` | The way she would take, the places that she calls at before the end, and the throttle. For a place in open space the server may choose a lower one than was asked |
| `burn_t`, `crew_days`, `total_ic_secs`, `arrival_ic` | The fuel, the provisions and the time |
| `maneuver_t` | The fuel that the departure keeps aboard for maneuvers, beside `burn_t`: 1, and 0 from a place that sells no fuel, as a mining site's pad. It is still aboard when she arrives, if nobody used it. Null without figures |
| `coast_ic_secs` | How much of `total_ic_secs` she flies with the drive off. 0 for a flight under thrust all the way. The soonest arrival coasts too where its fuel is still to be bought and more would make her no sooner |
| `asked` | What `arrive` and `fuel` asked for: `arrive_ic` and `fuel_t`, each null when it was not named, and `is_met`. Null without them. When it cannot be met `plan_blocked_text` says why and the figures are null |
| `soonest` | `total_ic_secs` and `burn_t` of the soonest arrival, whatever was asked |
| `arrivals` | What the player can choose, a plain array: the soonest, with a null `arrive`, and those 4, 6, 8 and 10 hours after she leaves that are later. While its fuel is still to be bought, the soonest is on the least fuel that is as soon to a minute, and never on more than a full tank. `arrive` is what the parameter takes. Each has `total_ic_secs`, `arrival_ic`, `burn_t`, `crew_days` and `coast_ic_secs`, and in `tank_short_t` and `stores_short_crew_days` what is still to be bought for it. When the soonest takes more than is aboard, one more row has `fits` true: the soonest on what is aboard. The array stays when the arrival that was asked for is refused, and does not depend on it. One row means that there is nothing to choose: a hop on one body, a place in open space, or a clock that stands still. It is empty when nothing can be planned |
| `home_leg` | For a mining site: what the departure holds back for the leg home, since nothing is sold there. `laden` in it is that leg with `cargo_t` tonnes of ore, which is not held back. It is null for a ship that takes no ore, and its figures are null when she could not lift with it |
| `tank_t`, `tank_needed_t`, `tank_short_t` | What is in the tank, what this voyage needs with the leg home and `maneuver_t`, and what is missing. When something is missing, the weight of the fuel and the stores to be bought is counted, so she can leave once `tank_short_t` is bought, and `tank_needed_t` can be more than `burn_t` with the leg home and `maneuver_t`. What a haul has in the tank is counted in `tank_t` and in `tank_needed_t`, since she may not burn it. A need that is more than the tank takes means that she cannot leave for this arrival |
| `stores_crew_days`, `stores_needed_crew_days`, `stores_short_crew_days` | The same for the locker |
| `payload_kg`, `max_payload_kg` | Her load and the most she may leave with |
| `throttle_that_fits` | For a mining site alone, whose leg home is held back: the highest throttle at which **what is aboard** is enough, with the passage at it. Null when it is enough as asked, when no throttle fits, and for every other place: take the row of `arrivals` that fits |
| `duty_estimate_minor` | The duty at Kirkwood on what is aboard, or null when none is due |
| `room` | For each good that the other port deals in, how many units still fit in her, and in `cut_by_text` what stops more. The goods are those of the daily bulletin, with no price. The bulletin in `port.trade` has the prices |

### What a place is

`about` says what a port or a mining site is and why a pilot goes there. It has three texts, the same for
everybody: `kind`, a few words for a row of a list, at most 40 characters and with no full stop, `about`, and
`why`. The server takes them from `crates/tacsim/content/places.json`. **It is null for a place that has no
text there**, as for a port that a builder adds: show such a place without one, and write none in the client.

Three frames have it: `port.passage` in `from` and in each row of `destinations`, `body.ground` in each row of
`ground.sites`, and `sky.chart` in `chart.vantage` and in each row of `chart.routes` and of `chart.other_ports`.

### Filing a plan whole

`+ship/order file <order>; <order>; …` files up to 16 orders together, or none. `+ship/order check` takes the
same and files nothing. Both are typed commands and not queries: they are the player's own act, and a plan
does not fit in the 256 bytes of a query. Send no plan one order at a time, because a half-filed plan sails.

The player reads lines. **The connection that sent the command also gets one frame named `port.plan`.**
Nothing else sends it, and a query for it gets no frame. It answers one command, so of the usual keys of a
header it has `schema`, `enabled` and the two clocks alone, and it goes by no number.

| Key | Meaning |
| --- | --- |
| `act` | `"file"` or `"check"` |
| `filed` | Whether the orders are on the plan now. All of them are, or none |
| `refused_text` | Why the plan as a whole is refused, or null |
| `refused_count` | How many of the orders are refused |
| `orders` | A row for each order, in the order in which they were sent. `number` counts from 1, `typed_text` is what was sent, and `refused_text` is why this one is refused. `what` and `forecast` are those of a step in `port.fleet`. `id` is its number on the sailing plan once it is filed. Only a check has forecasts |
| `act_kind` | `"spending"` when a buy is among them, `"ending"` when a departure is and no buy, else `"plain"` |
| `most_minor` | The most that the buys with a price limit can pay, all together, or null when none has a limit. A `fill` counts as a full tank or locker. Each row has its own |
| `unlimited_buy_count` | How many buys have no `max=`. They pay what the board asks, and are not in `most_minor` |
| `forecasts_from_utc` | The second from which a check has forecasts again, for a player who asked too often. Null in every other case. It is one limit with that of `port.fleet` |
| `rev` | The revision of the sailing plan |
| `from` | The port where the first of these orders runs. Its keys are null for a ship in open space, or cleared for a place there |

**A plan that spends or departs takes a second press.** Send the check, show `most_text`, how many buys have no limit,
the forecasts and where she leaves for, and file on the second press. A plan that is `"plain"` can be filed at
once, and one with a value that you do not know asks too. The fuel of a
departure is bought by a buy, and a duty is in `port.passage`, so neither is in the total.

**Send `rev=` and `from=` with every plan that a button files**, before the first order, with the `rev` and the
`venue` of `from` that the check gave: `+ship/order file rev=4 from=ceres buy …; depart …`. The first refuses a
plan that was filed already, or one made before somebody changed the plan. The second refuses one that was
made for a port that the ship has left. Leave `from=` out when `venue` of `from` is null: she may dock at any
port, so nobody can say where the first order runs.

## Who may use whose vehicles

These rules are for `unit_grants` in `port.fleet`. A grant gives one person or organization one right,
its `capability`, over ships or rigs that are not theirs.

- **The rows are the grants that the player gave and those that were given to them,** as `@unitgrant/list`
  prints them. Nobody else reads of a grant, and `total` does not count others.
- **An empty list does not mean "no permission".** An organization can let somebody work on its ship by an
  office or a right in it, and no row here says so. A grant to an organization or to the leader of a
  mission is a row for the one who gave it, and not for those who act by it.
- **A row does not mean "permission" either.** It says what was given. When the title of the unit has
  passed to somebody else, or the grant that this one rests on was taken back, the row is still here and
  allows nothing. **To know whether the player may do something, send `@unitgrant/check
  <unit_id>=<capability>` when they press a button,** and show the sentence as it came. It answers for
  title, grant and organization together.
- **`is_expired`**: `until_utc` has passed. The command still prints such a grant as "active". It allows
  nothing any more, and the server removes it when somebody next issues a grant. A null `until_utc` has no end.
- **The feed says less than the command.** A grant that was taken back is left out, though
  `@unitgrant/list` prints it as "revoked" for a while. Neither does the feed say what a grant rests on, when it began,
  or that it holds for one part of an organization only.
- **`units`** are the ships and rigs. It is null for a grant over whatever an organization controls:
  `every_unit_of` names the organization then, and `except_units` what is left out. Both are null
  otherwise.
- **`given_to`** has a `kind`: `"object"` for a person, `"organization"`, or `"mission_leader"`, whoever
  leads the mission with the number `id`. That last one has no name.
- **`is_delegable`**: whoever has it may lend it on. **`is_return_only`**: the giver typed
  `return-only`, so the unit may be brought back after the grant has ended. Nothing in the game acts on it yet.
- **`can_revoke`**: whether `@unitgrant/revoke <grant_id>` takes the grant back. Only the giver can.
  `revoke_blocked_text` is the one line with which `@unitgrant` refuses everything.

**`can_lend` is a list and no flag.** It has a row for each unit that the player can lend now with
`@unitgrant/issue <unit_id>=<person> <capability>`. What is not in it is refused, but for the exceptions below.

- **When `parent_id` is not null, `parent=<parent_id>` must go with the command,** or it is refused. The loans
  of a rented rig are such grants. When it is null the unit is the player's by title.
- **What is lent on ends no later than the grant with that number,** whose row has the `until_utc`. Without an
  `until=` it ends together with it. `return-only` is taken only when that grant `is_return_only`.
- The same unit can have more than one row, one for each grant that it can rest on.
- A player who has 64 grants of theirs in force can lend nothing more, and a unit that 32 grants name cannot be
  lent again.
- **Whether the person can get it is checked later.** They must exist, and the same grant must not be in
  force for them already.
- **The list says less than the command here too.** It leaves out `unit.transfer_abandon_title`, because
  nothing in the game reads that right, and titles that are no ship and no rig. It has no row for what
  an organization would lend, which only `@unitgrant/json` can do, nor for a grant with `every_unit_of`.
- `can_lend` is null when `record_unreadable` is true.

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
  the player flies a rig on a sortie, that is the only one it reaches. `+tv/<slot> plan clear` reaches one
  more: without a rig to work, a lessee aboard the ship clears their own plan.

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
  settled at the counter, before the next lease or return of any rig, for every row with `past_term`. The
  price in `lease_offers` and `return_terms` do not have it, so name it beside them before the player
  agrees. Do not add it to the price. It is taken only when the account can pay all that is owed for that rig.
  Otherwise nothing is taken from the account for it, and Occator keeps its deposit. **No hint says that a term
  has ended.** Ask again when `term_ends_ic` passes, and for a rig that is late at the end of each further term,
  `(term_ends_ic - leased_at_ic) / terms_paid` long. Offer no lease and no return until that answer is there.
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
| A row of `parties` in `active_fields` | `can_mark` | `+field/mark <site>#<ordinal>/<party>=hostile`, `=friendly` or `=clear` |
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
  of another one `can_mark` is false, and the text names the field that the command would reach.
- **Send the form of `+field/mark` that has one meaning.** A party goes with the `site` and the `ordinal` of its
  row, because each site counts its own fields. A contact on open ground goes as
  `+field/mark bearing <bearing> [<band>]=hostile`. The server refuses either one where it does not fit. The
  short forms are for people who type: `E` is a party inside a field and a bearing outside, and it names no field.
  Offer neither mark while the list is old or its last read failed.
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
  null for the others, because `+salvage` does not print them. Every reader of the row gets `carrier_name`,
  which it prints.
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
- **`can_acknowledge`** of an order or a report: whether `+orders/ack` takes it from the reader now. An
  order that they sent never can be. The way back is chosen when the answer is sent, so a link that is
  full just then can still refuse it.
- **`tariff`** of `relays` is what the Exchange takes for each `unit_bytes` of a message, for each one
  who gets it, in the class `"standard"` and in `"priority"`. A part of a unit counts as a whole one.
  Traffic that nobody pays for goes as `"deferred"`. `is_on_sale` is false until the Exchange has its capital,
  and nothing can be bought before that. `tariff` is null where no paid service is.

## The relay foundry and the relief cruiser

These rules are for `relay_foundry` and `relay_fleet` in `port.network`. The foundry on Luna makes private relay
pairs. A pair is two halves, and each is put up at a place of its own. The relief cruiser carries one half of
a pair for the Concord Fleet.

- **`relay_foundry` has three parts for three readers.** The first keys, where the foundry is and whether it
  works, are for everybody. `blanks` and `can_issue_stock` are for an official of the foundry, or staff, while
  they stand there. To everybody else both are null, so show no count then, and not zero. `pairs` are the player's own.
- **How many private pairs there are is a secret.** No key tells it to anybody but an official, and `total` of
  `pairs` counts the player's own.
- **A row of `pairs`** is a pair that waits for the player at the foundry, with `state` `"to_collect"`, or one of
  which they hold a half, `"collected"`. An organization's pair goes to those who act for it. Staff read no more here
  than anybody. `can_collect` is null once there is nothing left to collect.
- **`halves`** are the player's own halves of that pair. When there is one and not two, the other is somebody
  else's or lost, and the feed does not say which. `place_name` is the room it is in, or the name of the ship
  when `is_aboard` is true.
- **`mounts_here`** are the halves that stand installed in the player's room, whoever's they are, when `look` at the
  mount shows them the half. A row does not say whose it is, where the other half stands or whether the pair
  works, so do not guess at it on the screen. `can_discover` does not say either that the pair may not be complete:
  `+relaypair/discover` says it to somebody who tries. The Concord Fleet's own pair is no private pair, and has no row.
- **One answer for every wrong number.** `+relaypair` says the same of a number that is no half and of a half that is
  somebody else's.
- **`relay_fleet`** is null when there is no such program. How far it is goes to everybody, as with `+relayfleet`.
  `repair_text` is why it stands still, and null while it does not.
- **`next_ic`** of `payments` is when the next payment is due. It goes to those who act for the Fleet. For them
  null means that nobody has authorized the payments, or that all are made.
- **`is_relaying`** is whether the cruiser relays now. While the pair is aboard it goes to those who act for the Fleet
  or may know of the link, and it is null for everybody else.
- **`refits`** are the whole pairs of the player who commands the cruiser. For everybody else it is empty.
  `can_refit` does not say that the relays have no room for one more pair. The command does.
- **Ask the player twice** before the consent and before a removal. The consent cannot be taken back.

## The Isidis operation

These rules are for `isidis_operation` in `port.network`, which has what `+operation` prints. The Republic declares an
operation to take over the Isidis Concession, and the Freeport defends it. Everybody reads the same, but for the
flags of `work` and `bid`.

- **`operation`** is null while none was ever declared. `phase` is `"notice"` until `opens_ic`, `"open"` until `closes_ic`,
  then `"settling"` and `"decided"`. **Only `"notice"` and `"open"` are active.** A decided operation stays here until the next
  one is declared, which can take months.
- **`outcome`** is `"republic"`, `"freeport"` or `"none"`, for one that ended with no change. It is null until the operation is
  decided. That holds while it settles too, because staff can still abort it then.
- **`stake_text`** is what the win of each side changes, and null without an `operation`.
- **`holder`** is who administers the Concession now, by `side`, and `terms_text` is what that puts on a sale there. It is
  null when neither side does.
- **`tank_farm`** decides the operation: the Freeport holds when `level_t` is at least `target_t`, both in tonnes, as the
  window closes. `level_t` is the last reading, and `read_ic_day` the IC day on which that level was first read, counted
  like `at_ic / 86400`. Both are null before the first reading.
- **`clocks`** are the fronts of the two sides. The Republic declares when its own is full.
- **`work`** is what the Freeport has open for it, while the operation is active. A row is one of
  [`board`](#jobs-and-crew) in `port.jobs`, with `port`, `venue` and `port_name` of its own, the port whose board has it.
  On that board the same row has the number of the operation as `for_operation`, which is null for every other job.
- **`bid`** is what the Republic buys so that it does not reach Isidis, at the port that the row names. It is null when the
  operation is not active or the bid is gone. `remaining` is what the bid still wants.
- **`past`** are the operations before this one, 16 at most. The one in `operation` is not among them.
- **Why the Republic could not declare** is not here. It is for staff.

## Factions and territory

These rules are for `port.network` too.

**The dossier of a faction comes only when the request names one.** In the list of all of them
`members`, `voices`, `resources` and the `receipts` of `standing` are null.

| Key | What it is | Who reads it |
| --- | --- | --- |
| `members` | `name`, `title` (empty for none) and `level` of each member | Everybody reads those whom `+faction` lists for them, and `total` counts no others. The `level` is for officers and staff |
| `voices` | The names of the characters who speak for the faction | Members and staff |
| `resources` | `kind` and `amount` of each pool | Officers and staff |
| `receipts` of `standing` | Why the reader stands as they do: `delta`, `reason`, `cause` and `is_voided` | The reader alone. Nobody reads another's, and staff do not either |

- **The order of `members`** says something only to those who read the `level`: the highest stands first
  for them. For everybody else it is by name.
- **`voices` and `resources` are null for somebody who may not know them**, whether there are any or
  not.
- **A `cause`** is the key of what the reader did. It is no command and no id to ask by. A receipt with
  `is_voided` no longer counts in `score`.
- **`standing`** is null for a faction that keeps itself hidden, to its members too.
- **`can_read_intel`** in a row of `my_memberships` is whether the player's level in that faction lets them read what
  its members share as intel.
- **`is_hidden`** marks such a faction for staff, so that they do not name it in public. It is null for
  everybody else.
- **`footprint`** of a region is the place on the map that it stands on: `kind`, `name`, how large it is
  (`width_m`, `height_m`) and its corner with the least x and y (`x_m`, `y_m`), all in meters. It is
  null for a region that is on no map. `atlas` is the id of that place and nothing to show.
- **A covert hold** of a region is in `control` for the officers of the faction that holds it, and for
  staff. To everybody else the region looks as if there were no such hold.

## Receipts of private sales

These rules are for `law_receipts` in `port.network`.

- **A row is the player's own copy** of the receipt that each side gets when a good that the port's law
  restricts is sold privately. `role` is their side, `"buyer"` or `"seller"`. `quote_id` is the number
  that `+law/report` takes, and `at_ic` is when the sale settled. The game keeps the newest 16.
- **`can_report`** is whether `+law/report <quote_id> go` takes it now: at the port of the sale, no more
  than one IC day after `at_ic`, against another side that lacked the papers. Whether the buyer still
  has the goods, and whether an earlier act of theirs is still on its way, is checked later.
- **`counterparty`** is the other side and **`hands_over_goods`** whether the reporter gives up what they
  bought. Both are what the preview, `+law/report <quote_id>`, tells. When it refuses it tells neither,
  and both are null. When `hands_over_goods` is true, say so before the player files the report.
- **What a report pays is not here.** The preview does not say it, because it is a share of a fine that
  is not set yet. The help of `+law` has the shares.
- **`is_reported`** is true on both copies once a report has landed. It does not say whose report it was.
- **A stranger does not learn that there was a sale.** Staff neither: they read their own receipts, as
  with `+law`.

## Jobs and crew

These rules are for `port.jobs`.

**`board`** is the job board of one port, as `+market/jobs` prints it: the one where the player stands,
or the one that `venue` names. Its `port`, `venue` and `port_name` say whose it is. Away from every
market, and with no `venue`, they are null and it is empty. It shows 32 jobs at most, the first in
its order of those asked for. `total` counts them all, and `more_posted` is true when there are more than 32.

**`work`** is the player's own jobs that are not over, whichever port they are for. They posted them or
took them, or an organization that they act for took them, and `roles` says which, with `"poster"`,
`"taker"` or both. **A haul or an escort that somebody posted for an organization is in the list of that
one member,** who is its `poster`, and not in the lists of the others who act for it. `+haul` and
`+escort` list them so too. A retrieval that an organization posted is in the lists of all who act for it.

A row of either has a `kind`, and `job`, the word by which the commands know it. The two together name a
job. What it is about is in the field that has the name of its `kind`:

| `kind` | `job` | What the field holds |
| --- | --- | --- |
| `haul` | `"12"` | The goods with `qty`, `mass_kg` and `volume_l` for all of them, `from` and `to`, and `pay_per_tonne_minor` |
| `escort` | `"12"` | `hull_name` and her `journey`. The name is null while the escort is for a haul that nobody has taken yet. On the board, `with` has the ships and rigs that the player could guard her with |
| `survey` | `"ahuna-a"` | The `site`, its `block` and the number of its pockets, `pocket_count`. In `work`, `pockets_done` too |
| `retrieval` | `"#901"` | The hull, where she `lies`, and the port that wants her, `to`. `lies` is null once Tycho Mutual has the job or she is handed over |
| `passage` | `"#901"` | The `traveler` and where they want to go, `to`. A booked passenger is in `port.fleet` and not in `work` |
| `crew` | `"#901"` | A player who offers to work for a wage: `person`, `rank` and `duties` |

- **The board is sorted, and never by what a job pays.** What the player can take comes first, with the
  people who offer to work, whose `can_take` is null. Then comes what is refused. Each of the two parts goes
  by the time left until the job must be done, the shortest first, and a job without a time (`on_performance`
  and `daily`) is last in its part. Jobs with the same time go by the word of their `kind`, then by the
  name of the good, ship, place or person, then by number. The sort is before the cut to 32, so a job with
  little time stays in however little it pays. `+market/jobs` prints the same jobs in the order of its
  own lists, and cuts that at 32. To put the jobs for one port on top, compare `to.port`, and keep the order
  within each part.
- **`pay_minor`** is what the job pays. When `is_negotiable` is true it is where the talk begins.
  `bond_minor` is what the taker leaves as a bond, and null when there is none.
- **`term`** is when it must be done by: `from_acceptance` with `term_ic_secs`, `by` with `deadline_ic`,
  `on_performance`, or `daily` for a wage.
- **`for_operation`** of a row of `board` is the number of [the Isidis operation](#the-isidis-operation) when the job is
  work for it, and null otherwise.
- **`deadline_ic`** in `work` is the end of the wait for a taker, and once the job is taken the end of its
  term. It is null for a retrieval that Tycho Mutual has.
- **`stage`** is where a job of the player's stands, and `stage_text` the same for people.
- **`crew_for_hire`** has the people whom `+sortie/crew` offers in the room where the player stands. A
  `rating` works a unit, and an `officer` can lead a detachment. **`terms_hash`** names the terms that
  the row shows. Send it with the hire, so that the player gets what they read or a refusal.
- **`crew`** has the people whom the player has hired. `daily_wage_minor` is null while no wage is charged,
  and `arrears_minor` is what the player still owes of it. `location` names a ship or a unit only when
  she is the player's to run, and of a hire in custody it says no more than `captured`.

| Object | Flag | Reason | The command |
| --- | --- | --- | --- |
| A row of `board` | `can_take` | `take_blocked_text` | By its `kind`: `+haul/accept <job> go`, `+escort/accept <job> with=<hull_id> go`, `+survey/accept <job> go`, `+salvage/accept <job> go`, or `+passage/offer <job>`, which asks for a fare |
| A row of `with` | `can_take` | `take_blocked_text` | `+escort/accept` with this one. The flag of the whole row is true when one of them will do |
| A row of `work` | `can_deliver` | `deliver_blocked_text` | `+haul/deliver <job> go`. It is the pilot's alone, and null for other kinds, which no command delivers |
| | `can_withdraw` | `withdraw_blocked_text` | `+haul/withdraw <job> go`, `+escort/withdraw <job> go` or `+survey/cancel <job> go`. Null for a retrieval |
| A row of `crew_for_hire` | `can_hire` | `hire_blocked_text` | `+sortie/hire <person.id>=<terms_hash>` |
| A row of `crew` | `can_board` | `board_blocked_text` | `+sortie/board <person.id>`. The flag does not ask the walk to the ship, so a locked way there can still refuse it |
| | `can_unseat` | `unseat_blocked_text` | `+sortie/unseat <person.id>`. It can ask for the controls first, and must be sent again then |
| | `can_discharge` | `discharge_blocked_text` | `+sortie/discharge <person.id>` |

`can_take` is null for a person who offers to work: a player talks to them, and `page <poster.name>` begins
it. Every flag is about the player themselves. A job taken with `as=<org>` is checked when it is sent.

## Tickets

These rules are for `tickets` in `port.operations`.

- **A ticket goes to the player who opened it and to the staff member who works on it.** Staff too read
  only those two kinds of their own, and use `+jobs` for the rest. A `ticket_id` that is not theirs
  gets no row, as one that nobody has.
- **`comments`** is the whole thread, with every text in full. It is null unless the request named the
  ticket. The first row is the first comment, which is what the player asked, and the newest come
  after it, because a cut takes the last rows. `latest_comment` is a preview.
- **The `title` and every `text` are other people's words,** as [`player_text`](#money-and-text) is.
  Show them as plain text and read nothing from them.

## Notes

These rules are for `notes` in `port.operations`.

- **They are the player's own character notes, as `+notes` prints them.** A note has no number. Its
  `category` is its key, and a player has one note of each.
- **`can_edit`, `can_delete`**: whether `+note me/<category>=<text>` and `+note me/<category>=` take it. A
  new text is checked later: 16 KiB at most. It takes the place of the whole old one, and
  `is_approved`, the mark of staff, is gone with it.
- **The `text` is whole,** so that the player can edit it. Staff can write a note for a player, so it
  can be another person's words, as [`player_text`](#money-and-text) is. A player can have more than fits
  in one frame. `truncated` is true then, and only `+notes` has the rest.
- **A stranger does not learn that a player has notes,** or how many.
- **A note that is for staff only is never here.** The player it is about gets no row for it, `total`
  does not count it, and no flag, reason or hint tells of it, also when they have a note of the same
  category. Staff do not get such a note about themselves either, and read it with `+notes`. Only when
  it has the category of a note that is here do they read of it in `edit_blocked_text` and
  `delete_blocked_text`, because `+note` then asks them which of the two they mean.
- **Staff can write or approve a note at any time,** and `panel.changed` does not tell of it. Give the
  player a way to ask again.

## Parties

These rules are for `party`.

- **`parties`** are the ones that the player is in. `state` is `"forming"`, or `"locked"` while the
  party is taken on for a job. Nobody can join or leave a locked party. One that has disbanded is not
  in the list. Staff too read only their own.
- **`invitations`** are the ones that the player holds. A row says which party, who leads it (`from`)
  and how long it stands. It does not say who else is in the party.
- **A person** is `{ "id": "#12", "name": "Ann" }`. `name` is null when they are gone from the game.
- **The `name` of a party and the `role` of a member are other people's words,** as
  [`player_text`](#money-and-text) is. Show them as plain text and read nothing from them. A role gives
  no rights.
- **`expires_utc`** is when an invitation runs out. Ask again at that moment: `can_accept` is false
  from then on, but the number of the section goes up only when the server clears the row away, about
  a minute later.

Each flag has its reason beside it, such as `invite_blocked_text`, by [the rule for all of
them](#what-the-player-may-do). Send the party's `id` with each command, because a player can be in
several.

| Object | Flag | The command |
| --- | --- | --- |
| The header | `can_create` | `+party/create <name>` |
| A row of `parties` | `can_invite` | `+party/invite <id> <who>` |
| | `can_uninvite` | `+party/uninvite <id> <who>`, for anybody in `invited` |
| | `can_set_role` | `+party/role <id> <who>=<label>`, for anybody in `members` |
| | `can_disband` | `+party/disband <id>` |
| | `can_leave` | `+party/leave <id>` |
| A row of its `members` | `can_kick` | `+party/kick <id> <who>`, for this member |
| A row of `invitations` | `can_accept` | `+party/accept <id>` |
| | `can_decline` | `+party/decline <id>` |

## Homes and guests

These rules are for `home`. Staff and landlords read no more here than anybody. They have `@tenancy`
and `@property`.

- **`homes`** are the ones that the player lives in as a tenant. An offer of a lease that is not in
  force yet is a contract and not a home, so it is in `contracts` of `port.finance`.
- **`guest_of`** are the places that let the player in as a guest. A row has the name of the place and
  nothing else, so do not show who lives there or how to reach them.
- **When `is_under_review` is true, the row has `tenancy_id` and `property` and nothing more.** The records of
  the home contradict each other, and staff have to repair them. Until then nobody but staff gets in,
  and no rent is taken. A guest gets no row for such a place, and `total` does not count it.
- **`property`** is the name of the place. `tenancy_id` is the number that the commands take.

| Key of a row of `homes` | Meaning |
| --- | --- |
| `status` | `"active"`, then `"grace"` after a period that was not covered, `"delinquent"` and `"eviction_pending"`. The tenant keeps the key in each of them |
| `is_with_staff` | Staff were asked to decide about the home. It does not end by itself |
| `tenants`, `guests` | Everybody who lives there and everybody who is let in, each as `{ "id": "#12", "name": "Ann" }`. `name` is null when they are gone from the game |
| `max_guests` | How many guests one home can have |
| `funding` | `kind` is `"exact"` where rent is paid from an account, and `contract_id` and `obligation_id` are then the lease and the rent. The amount and the next date are in `obligations` of `port.finance`. It is `"abstract"` where no money moves, and `standing` then says how the tenants carry the home: `"supported"`, `"strained"` (only just), `"unsupported"` or `"unknown"`. What does not belong to the `kind` is null |
| `inspection` | Null, or who may come in beside the tenants and their guests: `who`, a [holder](#ids), and `when`, `"always"` or `"while_delinquent"` |
| `can_admit_guest` | Whether `+guest add <who> home=<tenancy_id>` can take one more, with `admit_guest_blocked_text` beside it |
| `leaving_ends_it_for_all` | The other tenants lose the home too when the player moves out, because the player pays the rent. False for somebody who lives there alone |

**Two commands have no flag, because they refuse no tenant.** `+guest remove <who> home=<tenancy_id>`
sends a guest away: take the guest's `id` for `<who>`, which works for a guest whose `name` is null
too. `+home/leave <tenancy_id>` moves the player out.
That cannot be undone, so ask for a second press, and say there when `leaving_ends_it_for_all` is
true.

## Travel and stake-outs

These rules are for `atlas.travel`. It has no list of roads: `+travel` prints one. `journey` and `watch` are
one object each, and `journey` is null when the player is on no journey. Staff too read only their own.

| Key of `journey` | Meaning |
| --- | --- |
| `kind` | `"road"`, on the player's own feet; `"vehicle"`, aboard one that is under way, such as the tour bus; `"ship"`, aboard a ship that is; or `"stranded"`, when their journey ended on the road. They go on from there with `+travel` |
| `vehicle` | The name of the vehicle or the ship. Of a ship there is nothing more here, and `ship` of `port.trade` has her passage |
| `way` | The name of the road. Null for a path between two rooms that takes time, which has none |
| `at`, `next` | The checkpoint or the room that they passed last, and the one ahead: `name`, and `due_ic`. Of somebody who is stranded, `at` is where they stopped, and it is null after a restart, which forgets it |
| `arrival_ic` | When the journey ends |
| `held` | Null, or who stopped it, `by_name`, which is `"Someone"` for a hidden person, and since when, `since_ic`. As long as it is held, `due_ic` and `arrival_ic` are null |
| `destination` | Where the player goes. It is null for a passenger, because the vehicle goes there and not they |
| `can_cancel` | Whether `+travel/cancel` ends a journey, with `cancel_blocked_text` beside it. False for a passenger |
| `turns_back` | Canceling takes them back to the room they left. When it is false and `can_cancel` is true, they stay where they are on the road, so say that before the press |

| Key of `watch` | Meaning |
| --- | --- |
| `watching` | Null, or the `checkpoint` where the player watches, and the `ways` that pass it. Somebody who steps off a vehicle there watches too, because whatever comes stops for them. `+stakeout/end` ends it, and until then every `can_watch` is false |
| `checkpoints` | What `+stakeout` lists from here, with a `name` and `ways`. `can_watch` is about `+stakeout <name>`, with `watch_blocked_text` beside it |
| `waiting_for` | Null, or whom the player waits for by `+intercept`, as `{ "id": "#12", "name": "Ann" }`. `+intercept/release <id>` ends it |
| `holding` | What the player holds where they stand: `id`, `name`, the place `at`, and `by`, `"intercept"` or `"stakeout"`. `+intercept/release <id>` lets it go. A hold by a stake-out goes over to somebody else at the checkpoint when its maker leaves |
| `ends_utc` of a row of `holding` | When a hold by `+intercept` ends by itself, 10 minutes after it began. It is null for a hold by a stake-out, which lasts as long as somebody stays at the checkpoint: say that |
| `vehicle_here` | Null, or the vehicle that stands where the player does, with its `id` and `name`. `can_hold` is about `+intercept <id>`, with `hold_blocked_text` beside it |

- **An order to wait says nothing about the other.** Do not show that they are on their way, near or late,
  and do not say so when the order ends. It ends when the player releases it, waits for another, leaves the
  room or the game, or has them, and when the other is deleted from the game.
- **The commands that end something have no flag:** `+stakeout/end` while `watching` is not null, and
  `+intercept/release` for `waiting_for` and each row of `holding`. Only a scene, a fight or a captor can be in the
  way, which the feed cannot tell: they can keep the player at the checkpoint, or whoever they hold on foot. The
  server then refuses with a line, so show it, and the row stays. Nothing keeps a player from ending an order to
  wait.
- **`can_watch` does not cover everything that the command checks.** A scene, a fight or a captor can keep
  the player where they are, and only so many can watch at once. The server then refuses with a line, so
  show it.
- **`can_hold` is false for 5 seconds after a vehicle was let go,** and nothing tells when they are over.
- **Send `+stakeout` the whole `name` of the row.** The command takes a whole name before a part of another's.

## Declared operations

These rules are for `campaign`, and [its seats and its muster](#seats-and-the-muster) have more.
`operations` has a row for each operation that `@op/list` shows the
player, those that are over too. Staff read all of them, theirs first.

- **`lens` says how much of it the player may read.** With `"notice"` the row has its `id`, `opens_ic`,
  `closes_ic` and `notice_ic`, and with `"plan"` all that `@op/full` prints. The plan is for the
  declarer, the sides that they name, and whoever commands a unit in it.
- **A notice is there from the activation on.** Until then the hours can still move, and only those who read the plan
  have the row. One that was dropped before never comes to anybody else.
- **A notice does not say who declared the operation,** unless it is public or its terms say so.
  `declarer` is null then. Say that the declarer is not disclosed. It does not say either whether the
  operation has begun, was called off or is over, so do not show it as running: every key of the plan is
  null, and the times are all there is.
- **`state`** is `"declared"`, `"activated"` (the notice runs), `"running"` (the window is open),
  `"resolving"`, `"resolved"` or `"aborted"`. While it is `"resolving"`, `pending_count` is what is still
  outstanding. An operation that has stopped has `paused_text`, and staff know of it.
- **`bond_state`** is `"none"`, `"not_placed"` before the activation, or `"reserved"` from then on. It stays
  `"reserved"` when the operation is over and the money has gone back or been paid.
- **`units`** are those that the player commands. `unit_count` counts the others too, and nobody is told
  which they are. An organization's ship that has docked is among the others, also for whoever flew her, until a
  passage is filed. No hint tells of that.
- **`terms`** is for whoever may set them, the declarer and staff, and null for everybody else.

| Key of `terms` | Value |
| --- | --- |
| `objective_kind`, `visibility` | The word that `@op/terms <id>/objective.kind=` and `/visibility=` take. The words of the objective are `objective` in the row, and the targets `legal_targets` |
| `notice_ic_hours`, `window_ic_hours` | Whole IC hours, as `/notice=` and `/window=` take them |
| `defenders` | Who may defend, and reads the notice from the activation on, unless `visibility` is `"covert"` |
| `other_readers` | Who reads the notice and is no defender any more. `/visibility=audience` makes the list anew |
| `sides` | `{ "name": "ally", "principal": … }`. Each side reads the plan |
| `stakes` | `{ "kind": "front", "region_id": 7, "control": "orbit" }`, or `{ "kind": "outcome", "contract_id": 3, "outcome": "success" }` |
| `bond` | Null, or the account, the amount, and who gets it if the operation fails, with their account. `forfeit_to` is null when it always comes back. `hold_id` is the reservation while the money is held |

A name in `terms` is null when the player could not learn it otherwise: that of a hidden organization, or
of a thing that they do not command.

**To activate an operation reserves its bond.** So let the second press name the operation, `amount_text`
and `forfeit_to`. To drop one costs nothing, but it cannot be taken back. To concede one pays the bond to
`forfeit_to`.

`objective`, `legal_targets`, the `name` of a side and the words of a stake are the declarer's own, as
[`player_text`](#money-and-text) is.

| Object | Flag | The command |
| --- | --- | --- |
| The header | `can_declare` | `@op/declare <objective>` |
| A row | `can_amend` | `@op/terms <id>/<field>=<value>` |
| | `can_activate` | `@op/activate <id>` |
| | `can_join` | `@op/join <id>=#<unit>`, for a unit of the player's own that is in no operation. A ship is theirs while they command her, by charter or by title. An organization's ship is theirs from the filing of a passage until she docks. Staff may commit any unit, and whoever holds `force.command` on a formation may commit the units in it. The flag does not cover the unit. For a ship, look at `is_captain` of [her row](#a-ship-and-her-crew), and for staff at `max_live`, which is null |
| | `can_withdraw` | `@op/withdraw <id>=#<unit>`, for any of `units`. A declarer may take out any unit that is in it |
| | `can_concede` | `@op/resolve <id>=failure` |
| | `can_drop` | `@op/resolve <id>=abort`. For the declarer only before the activation, for staff until it is over |

Each has its reason beside it, by [the rule for all of them](#what-the-player-may-do). `live_count` in the
header is how many operations of the player's are not over, and `max_live` how many there may be, null for
staff. One that they dropped counts until it is settled, within a minute or two. `can_activate` asks the
account for the money. It does not know of an approval that the account's own rule asks for: then the
command files the request, says its number and reserves nothing. The operation stays declared, and the same
command activates it once the request is approved. When too many requests are open already it files none, and
says so. How often a player may declare in an hour runs out by
the clock, and no hint says so.

### Seats and the muster

`seats` has a row for each seat that is offered to the player on a unit of an operation, and for the one
that they drive. It is what `+seat/list` shows. In a seat they direct an NPC at a station of the unit,
and their own character stays where it is.

- **`state`** is `"open"`, `"taken"` by somebody else, `"yours"` when the player took it, or `"driving"` when
  they direct the NPC now. Nobody is told who has a taken one, nor whether it is driven. Do not guess at it.
- **To accept a seat consents to the row:** the unit, the NPC, the station and `mission_order`, which is
  the declarer's own text. An offer ends at `expires_ic`, 28 IC days after it was made.
- **A row goes** when its offer or its operation is over, and when somebody gave the seat up: nobody can
  accept that one any more. **The seat that the player drives stays** until they leave it, and one that
  the lock of the roster kept (`is_locked` below) stays until the operation is over. `expires_ic` may lie in
  the past in both.
- **After a restart of the server a taken seat is `"open"` again,** because the server does not know any
  more who took it. Whoever had it accepts it again, and so may anybody else to whom it is offered.
- **Whoever drove a seat and lost their connection for good** comes back to `"yours"`, and activates it again.

`muster` says who crews the units of one operation, the one that the parameter `operation` names. It has
only the units that the player commands. It is null for an operation whose plan they do not read, and for
one that does not exist. A ship has a station once her captain gives it to somebody with `+helm/station`, so
`slots` can be empty although `units` of the operation has her. Nothing says when somebody sits down or leaves: give the player a Refresh button.

| Key of `muster` | Value |
| --- | --- |
| `is_locked` | Whether the roster is locked. Then nobody can accept or activate a seat of the operation, but for one that was driven when it was locked and that nobody gave up since: that one is taken up again after a restart of the server or a lost connection, also when its offer has run out, by somebody whose account has no other station of the operation and took no other of those seats. Of two seats at one station that is the driven one alone. The roster cannot be opened again |
| `vacancies` | How many of the `slots` are vacant. A vacancy stops nothing |
| `slots` | `{ "unit": { "id": "#9", "name": "Atlas" }, "station": "pilot", "filled_by": "ai_npc" }` |
| `filled_by` | `"player"`, `"human_directed_npc"` (somebody took a seat there, also when they have not activated it, and the server still knows who), `"ai_npc"`, `"automation"` or `"vacant"` |

| Object | Flag | The command |
| --- | --- | --- |
| A row of `seats` | `can_accept` | `+seat/accept <operation_id>/<seat_id>` |
| | `can_activate` | `+seat/activate <operation_id>/<seat_id>` |
| | `can_leave` | `+seat/leave`, which names no seat. So it is true in the row of the driven one alone |
| `muster` | `can_lock` | `+muster/lock <operation_id>`, once for each operation: false when `is_locked` |

**Two of them say less than their command does.** `can_activate` does not cover where the unit is, nor
whether somebody holds the station. `can_lock` does not cover whether two seats are of one player, nor
whether one is taken and not yet activated. The command refuses then, so show its sentence. Whoever already
drives a seat and activates another gives up the first.

## The site builder

These rules are for `build`. A player asks for a site in a sentence, a model plans it, and nothing is built
until the player says so. All of it is the player's own business: staff too read only their own.

**`proposals`** has a row for each proposal of the player's, those that are over too, until the server drops
them. The list has the start of a long `brief`. `pack`, `changes`, `findings`, `questions` and `feedback`
are null in it. Send `proposal_id` to get one proposal with all of that. A number that is not the player's
gets an empty list, whether there is such a proposal or not.

| Key | Meaning |
| --- | --- |
| `status` | `"planning"`, `"needs_answers"`, `"needs_work"`, `"ready"`, `"capped"` (it spent its money), `"failed"`, `"applied"` (it is built) or `"withdrawn"` |
| `status_text` | Why it failed or needs work, and null otherwise |
| `kind`, `request_id` | What was asked for, such as `"site.park"`, and the `id` of its row in `requests`. Both are null for what staff propose without a request |
| `from_pack` | The pack that staff want remade, `{ "id": "neighborhood.block", "version": 1 }`. There is no `brief` then |
| `cost_usd`, `rounds`, `model` | What the planning has cost in real dollars, how many calls it took, and the model that did it. Round the cost to cents. `model` is null until one has answered |
| `pack` | The plan: `entries` has a row for each thing in it, with `id`, `kind` and `name`. The name is null for a thing without one |
| `changes` | What the plan would change of the pack that stands under its id: `{ "id": "room.pond", "kind": "room", "change": "create" }`, or `"update"` or `"retire"`. What stays as it is has no row. Null when there is no such pack, which is so for what a player asks for |
| `findings` | What the check of the plan found. The plan cannot be built while one has `is_blocking` |
| `questions` | `number`, `text`, and `answer` or null. The planning goes on when each has an answer. After that, to answer one again starts another round |
| `feedback` | What the player told the builder, oldest first |

**The words of a question, of a finding and of the names in a pack are a model's or a player's.** Treat them as
[`player_text`](#money-and-text) and say on the page whose they are.

**`standing`** is what the player may ask for. `used` of `cap` requests are open, and `cap` is 0 once
`strikes` has reached the limit, until staff set it anew. A row of `requests` has `kind`, the name of the `place`, and
a `state`:

| `state` | Beside it |
| --- | --- |
| `"generating"` | |
| `"proposed"` | `proposal_id`. It stays when the player steers that proposal again |
| `"activated"`: the site stands and waits for its review | `ticket_id`, the ticket of the review |
| `"needs_changes"`: the reviewer wants something changed | `ticket_id`. Their words are in the ticket |
| `"approved"` | |
| `"withdrawn"`, `"struck"` | `reason` |

**`places`** are the neighborhoods that take sites. `used` of `allowed` sites stand there or are spoken for,
by anybody. `id` is the word for the command, because another place can have the same name. No hint tells of this
section: ask for it when the desk opens and after the player's own act, and give them a Refresh button. `can_place`
depends on the player's standing and `is_here` on where they are: ask when `build/standing` changes too, and when
the player comes to another room.

`max_brief_bytes` and `max_answer_bytes` in the header are the most that the commands take. The second is for
feedback too. They count bytes and not characters.

| Object | Flag | The command |
| --- | --- | --- |
| A row of `proposals` | `can_send_feedback` | `+build/feedback <id>=<text>` |
| | `can_build` | `+build/go <id>` |
| | `can_withdraw` | `+build/withdraw <id>` |
| A row of its `questions` | `can_answer` | `+build/answer <id>/<number>=<answer>` |
| A row of `places` | `can_place` | `+build/place <kind> <id>=<brief>` |

**`can_build` says that the plan is ready, and no more.** The ground can have changed since. Then the
command refuses, so show its sentence, and the proposal needs work. The other gates also go by the clock: how
often a player may ask or withdraw in an hour, and the minute to wait after a second withdrawal. No hint tells of
that.

## Null, absent and unreadable

- **`null` means "not for you" or "does not apply".** The feed does not say which of the two.
- **An absent section was not asked for.** It is not an empty one.
- **`"record_unreadable": true` means that the server could not read the record behind that object.**
  Show "cannot be read". Every field that comes from the record is then null or absent, and nobody
  knows its value, so never show zero, "no" or "none". A field that comes from somewhere else still
  holds: in a row of `bay` the hull's name, port, right, condition and parts, and in `voyage` the
  `passage`, the `legs` and `stopped_text`.

Three places need a rule of their own:

- **A list can carry the flag**: `orders` and the `offers` of `core_shop` in `port.industry`, `hulls`, `passengers`,
  `captives`, `unit_grants`, `rigs`, `claims`, `known_salvage`, `custody`, `open_fields`, `active_fields`, `lots`,
  `assets`, `vaults`, the `pairs` of `relay_foundry`, the `work` of `isidis_operation` and the four of `port.jobs`. When it
  is true, `total` is null
  and rows may be missing, so do not say how many there are. The rows that were sent are good. With
  `orders`, `open_contract_count` is null too, unless the missing order is known to be closed or to
  be booked by somebody else.
  In `active_fields`, `open_fields`, `claims`, `salvage`, `passengers`, `captives`, `unit_grants`, `work` and `pairs`
  nobody can tell whose the missing row is, so every player gets the flag, and it does not mean that the row is theirs. While the server
  holds its records of space for repair, `custody` alone is marked, because the hulls under tow are
  missing. With `passengers` and `unit_grants` no row is sent then, because one booking or grant that cannot be read
  makes them all unreadable.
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
line for a slot. `blanks` in `relay_foundry` is `{ "record_unreadable": true }` and nothing else. So is
`coop`, and that is not a player who never enrolled.

Some records that cannot be read are still left out without a word. The server drops them when it
starts and logs each one, or can no longer tell whose they are:

- `port.industry`: a facility, and an order whose contract no longer says who booked it.
- `port.finance`: an account, a debt, a contract, a price series, an offer in `order_depth`, and a row of
  `my_listings` or `my_orders`.
- `port.operations`: a rig lease that no longer names its pilot, a ticket, and a note.
- `port.network`: a faction, a membership, a stance, who holds a region, a relay link, an order or
  report, and all the `law_receipts` of a player.
- `party`: a party, with its invitations.
- `campaign`: an operation, a seat and a muster.
- `build`: a proposal and a request.
- In every feed, a port whose own map does not read, with the ships and rooms that are listed in it.

## What the player may do

Each of these flags is the answer of the command's own check. When it is false, the text beside it is
the reason, in the words of the command. A command can still refuse what only the moment decides, such
as a second act while the first is being recorded. Where the table names no feed it is `port.industry`.
[The bay](#the-bay), [the fitting shop](#the-fitting-shop),
[`port.operations`](#rigs-billets-claims-and-the-license), [`port.jobs`](#jobs-and-crew),
[`party`](#parties), [`home`](#homes-and-guests), [`atlas.travel`](#travel-and-stake-outs),
[`campaign`](#declared-operations) and [`build`](#the-site-builder) have a table of their own each, and
the [orders of the bridge](#what-the-reader-may-order) are a list in `space.cockpit`:

| Object | Flag | Reason | The command |
| --- | --- | --- | --- |
| A row of `orders` | `can_deliver` | `deliver_blocked_text` | `+works/deliver <order>=all`, or `+yard` |
| | `can_buy` | `buy_blocked_text` | `+works/buy <order>`, which buys for the first line of the bill that is short |
| A line of its `bill` | `can_buy` | `buy_blocked_text` | `+works/buy <order>=<good>` |
| A row of `orders` | `can_collect` | `collect_blocked_text` | `+works/collect <order>` |
| | `can_cancel` | `cancel_blocked_text` | `+works/cancel <order>` |
| A facility | `may_order` | `order_blocked_text` | `+works/order <recipe>`, for the player |
| | `may_order_for_operator` | `order_for_operator_blocked_text` | The same with `=<org>`, for the facility's operator. Null to those who do not act for it |
| A row of the `organizations` of a facility | `may_order` | `order_blocked_text` | `+works/order <recipe>=org:<organization_id>`, or `+yard` |
| A row of `organizations` in the `fund` of a recipe | `can_fund` | `fund_blocked_text` | `+yard/fund <recipe>=org:<organization_id>` |
| `end_user` in `port.operations` | `can_apply` | `apply_blocked_text` | `+enduser/apply go` |
| A row of `obligations` in `port.finance` | `can_pay` | `pay_blocked_text` | `+debts/pay <id>` |
| A row of `my_listings` in `port.finance` | `can_withdraw` | `withdraw_blocked_text` | `+market/withdraw <id>` |
| A row of `my_sales` in `port.finance` | `can_ask_again` | `ask_again_blocked_text` | `ask_again_command`, as it is |
| A row of `unit_grants` in `port.fleet` | `can_revoke` | `revoke_blocked_text` | `@unitgrant/revoke <grant_id>`. [`can_lend`](#who-may-use-whose-vehicles) beside the rows is a list |
| A row of `envelopes` in `port.network` | `can_acknowledge` | `acknowledge_blocked_text` | `+orders/ack <id>` |
| A row of `law_receipts` in `port.network` | `can_report` | `report_blocked_text` | `+law/report <quote_id> go` |
| A row of `notes` in `port.operations` | `can_edit` | `edit_blocked_text` | `+note me/<category>=<text>` |
| | `can_delete` | `delete_blocked_text` | `+note me/<category>=` |
| `relay_foundry` in `port.network` | `can_issue_stock` | `issue_stock_blocked_text` | `+relaypair/stock` |
| A row of its `pairs` | `can_collect` | `collect_blocked_text` | `+relaypair/collect <work_order>` |
| A row of the `halves` of a pair | `can_load` | `load_blocked_text` | `+relaypair/load <id>` |
| | `can_unload` | `unload_blocked_text` | `+relaypair/unload <id>` |
| A row of its `mounts_here` | `can_discover` | `discover_blocked_text` | `+relaypair/discover <half_id>` |
| `relay_fleet` in `port.network` | `can_fund` | `fund_blocked_text` | `+relayfleet/fund` |
| | `can_consent` | `consent_blocked_text` | `+relayfleet/consent yes` |
| | `can_remove` | `remove_blocked_text` | `+relayfleet/remove` |
| A row of its `refits` | `can_refit` | `refit_blocked_text` | `+relayfleet/refit <work_order>` |
| `bid` of `isidis_operation` in `port.network` | `can_sell` | `sell_blocked_text` | `+market/sell <listing_id>=all`. The flags of its `work` are those of [`board`](#jobs-and-crew) |

## The works and the yard

[The treasury](#the-treasury) has the flags of contracts, accounts, signatures, held money and what a
creditor can do, [the assets](#the-assets) those of a thing that somebody owns, [the vaults](#the-vaults) and [the goods in them](#the-goods-in-the-vaults) those of a vault and a lot, and [the Co-op](#the-co-op) those of its
desk.
The flags of a ship, her crew and her sailing plan are [above](#a-ship-and-her-crew).
`every_gate_of_a_sample_is_in_the_table` in `crates/tacsim/tests/domain_economy/port_feed_rules.rs` holds
every flag in the samples to its command: each is in one table there, with the command or the test behind it.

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
| `port`, `venue`, `port_name` | The port of the order, where its `facility_id` stands and every act on it is made, as [everywhere](#ports). `at_current_port` says whether the player is there. All three are null when the facility is in no port |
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
| `facility` | Where she would be worked on. Its `class` is `"workshop"` or `"carrier bay"`. When `away` is true no port's workshop has a part in it, nobody is paid, and every price is null. Without a `facility`, `facility_blocked_text` says why. `workshop_name` is the room of the workshop, whether she is docked at its port or berthed in it, and `room_entry` the entry of that room on the map of its station. Both are null for a carrier's bay |
| `sections`, `components` | Her sections with their points, and the part in each slot with the rounds of its magazine. A section is `"intact"` while its inner structure is, so judge its armor by `points` and `points_max`. `part` is what the workshop stocks for the slot, with its price |
| `magazines` | The magazines of a ship, which are no parts of hers. Empty for a rig. The last row is her decoy canisters: its `mount` is `"decoys"`, and its `good` is `"decoy_canister"`, which is drawn and bought as any other magazine's is |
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
  order pays `cost_minor` alone, and takes the row's own `duration_ic_secs`: away from port that is twice
  what the job has, which is a workshop's time. `fits` is null for other jobs, while the `can_order` of the
  hull's row is false, and where no hold serves the player and her.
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
they hold a right over her, or are the one she is held for. To anybody else, one who only stands by her
or is held aboard her, both `+bay` and the row tell her condition, her sections and her parts, and no
quote. What `+bay` would not tell them is null. Of a hull that they cannot see in the room they are told
nothing, also not when `hull_id` names her. The one who booked the last order reads that order whole and has
`can_cancel`, also when they hold no right over her any more.

## The fitting shop

`core_shop` in `port.industry` is what `+core` does for the player, wherever they are. It is null on a
world with no fitting shop. All of it is the player's own.

| Key | Meaning |
| --- | --- |
| `shop_name`, `place_name` | The shop and where it stands. `place_name` is null when nobody can go there. `place_entry` is the entry of that room: two stations can have a room of one name, and their entries differ |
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
| A row of `offers` | `can_accept` | `accept_command`, as it is. Both are null for the seller |
| | `can_withdraw` | `+core/offer <object_id>=withdraw`. Null for the buyer |

`object_id` of an offer is what these commands name: the hull when she is sold with it, and the core
otherwise. `accept_command` also names the price and when the offer was made. When the seller has made another
offer since, the command is refused with the price that stands now, and nothing is paid. Without those terms,
`+core/accept <object_id>` shows them and the command that takes them.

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
| `cause` | What it is for: `"berth"`, `"locker"`, `"wage"`, `"relay"` (a relay service), `"release_fee"`, `"fine"` (an inspection's), `"port_fine"` (what port security levies), `"charge"` (a rig lease's or a transit duty. A port's fine from before it had its own word is one too), `"contract"` or `"other"` |
| `due` | The deadline of the next payment, or null when none will be taken: the debt is delinquent or suspended, or its date passed while it was suspended. The last is still owed |
| `repeats` | Whether the amount falls due again and again. `repeat_ic_secs` or `repeat_utc_secs` is the period, by the clock it is on |
| `missed_total` | How many payments were ever missed. A debt that does not repeat, is `"active"` and has one missed is overdue: it was put back for one more try |

`in_debts` says whether `+debts` lists the debt, so it is what the player can pay by hand. `can_pay` is
false for all the others: a charge that repeats, and an organization's debt. The text of a charge says what
becomes of it: it is taken from the account when it falls due, or again once the account covers it when it
was missed too often, or not at all while it is stopped. The lease of a chartered ship or a rig has a
placeholder rent that never falls due. It is no debt, and not in the list.

**A row of `contracts`** has all that `@contract/show` tells a party of who is in it and of the money:

| Key | Meaning |
| --- | --- |
| `parties` | Everybody who has to agree. `is_yours` marks the player and the organizations they act for. `has_accepted` is about the terms as they stand: one who agreed before they changed has not accepted. An organization that is hidden from the player has neither an `id` nor a `name` |
| `accepted_by_you` | Whether the party of the row, which `is_personal` and `organization_id` name, has accepted. It is the one for whom the player would accept next. Whoever speaks for more than one party sees the next one here when the first has accepted |
| `accept_as` | That party as `as=` of the command takes it. Send it always, so that the money comes from the party on the screen. Without it the command acts for the same party each time, and is refused once that one has accepted |
| `you_pay_minor` | What that party puts in when they accept |
| `outcomes` | Each way in which the contract can end well, with what it pays that party. A contract with one such end has one row without a `name` |
| `deadline` | When it closes. Time that the server was away is added to one in real time |
| `conditions` | What has to be true before it pays, in the words of `@contract/show`. `is_met` is true once it was attested, or once the server saw that it holds, which it looks for every half minute. `number` counts from 0 and is what `@contract/attest` takes. `can_attest` is null for a condition that nobody attests, such as a time |

`you_pay_minor` of the row, and `you_get_minor` in each row of `outcomes`, are null while the terms of a draft do not add up.

## The Co-op

`coop` in `port.finance` is the player's own charter, and null for somebody who has none on the books.
`coop_offer` is what the Co-op offers, the same as `+coop` tells anybody anywhere. It is null in a world
without the program.

`status` in `coop` is what the Co-op's books say, and `in_force` is whether the ship's lease stands. Only
while it does can the pilot fly her under the charter: a disputed lease has `"active"` beside `false`.
`title_is_own` is whether the ship is the player's now. A captain who bought her out may have sold her since,
and then `"graduated"` stands beside `false`.

`buyout_gap_minor` in `coop` is what the pilot still has to save, and zero when they have enough. It is
null when there is nothing to save for, because the buyout is filed or done or the charter is not in
force, and when the account that would pay cannot be read.

`release_forfeits` in `coop` is what stays aboard when the pilot hands her back now: `reaction_mass_t` and
`crew_days`. One that cannot be read is null. The whole is null when there is no charter in force to hand back.
The stake stays the pilot's.

| Key of `coop_offer` | Meaning |
| --- | --- |
| `stake_minor` | The working cash that the Co-op pays a new captain |
| `pays_stake` | Whether it would pay it to this player. It stakes an account once, so it is false after the first charter of any of its characters. Null when the books of the account cannot be read |
| `share_permille`, `share_words` | The Co-op's share of the trading margin, for one who signs now |
| `buyout_minor` | The price of the ship, for one who signs now |
| `dormancy_utc_secs` | A charter ends after this long without a departure, and the Co-op takes the ship back. It counts from the signing or from the last departure. Tell the player before they sign |
| `free_ship_count`, `ship_count` | How many ships are free, and how many the program has |
| `ship_class`, `cargo_limit_kg` | The class and the cargo hold of the ship that is next. Null when none is free |
| `office_name`, and the keys of the port | Where one signs |

A captain's own terms were frozen when they signed. Take them from `coop`, and never from `coop_offer`. The one exception is
`dormancy_utc_secs`: the Co-op goes by the span that the program has now, also for a charter that is signed.
- **When a charter ends** is known only while `voyage.last_seq` of its ship in `port.fleet` is 0. Then it is `leased_utc` of
  `coop` plus `dormancy_utc_secs`. After the first departure no feed says when the last one was, so say the rule and no hour.
- **Ask for `coop_offer` again** when the player opens the desk and after each `+coop/enroll`, also a refused one, since no hint tells
  that somebody took a ship.

| Object | Flag | Reason | The command |
| --- | --- | --- | --- |
| `coop` | `can_buy_out` | `buy_out_blocked_text` | `+coop/buyout` |
| | `can_release` | `release_blocked_text` | `+coop/release`. She is gone with what `release_forfeits` names, so let the player confirm it |
| `coop_offer` | `can_enroll` | `enroll_blocked_text` | `+coop/enroll <a name for the ship>`. The name is checked when it is typed |

## The treasury

`organization_name` in a row of `accounts`, `approvals` or `holds` is null when `is_personal` is false and
the organization is hidden from the player: somebody can be asked to sign for an account without being
told whose it is. So it is, and `organization_id` too, when the account is another person's.

**`approvals`** has the payments that wait for the player's signature, as `@econ/approvals` lists them. The
one who asked for the payment does not find it there, unless they may sign too.

| Key | Meaning |
| --- | --- |
| `requested_by` | Who asked. When `requested_by_you` is true the player can sign, and it does not count |
| `accounts` | Each account that is to pay, with how much, `approved_count` signatures that count for it now, and the `needed_count` that its rule asks for. A signature stops counting when its writer loses the right to give it. Show the signatures of each account, because one payment can need them on two |
| `payees` | Who or what is paid. `kind` is `"account"`, `"object"`, `"organization"`, `"system"` or `"contract"`. An account has a `name` only when the player may look at it, and its `id` also when the payer typed the number. When a debt falls due, a player who may not look at the account of its creditor reads neither. A contract that the player may not read has neither `id` nor `name` |
| `requested_utc`, `expires_utc` | When it was asked for, and when it lapses. After that the one who asked has to ask again |
| `approved_by_you` | Whether the player has signed. They can still deny it |

A request from before the server kept them has null amounts and no `payees`. When the last signature is in,
nothing is paid yet: the one who asked gives the command again.

**`holds`** has the money that is set aside and still stands. One that was taken or given back is not in it.

| Key | Meaning |
| --- | --- |
| `role` | `"payer"` when it lies on an account of the player's or their organization's, `"payee"` when it is for them, `"placer"` when they only set it aside. `is_personal` and `organization_name` say which of the two it is |
| `account_id` | Null when the player may not look at the account |
| `purpose` | `"contract"` for the escrow of `contract_id`, `"reservation"` for what a part of the game keeps, `"manual"` for one by `@hold/place`. All four keys about it are null when the contract is not the player's to read |
| `reason`, `beneficiary` | What it is for, in words, and who is to have it. Null for a contract, which says both itself |
| `expires` | The deadline after which it is given back by itself, or null |

**The flags.** Each is the answer of the command, as [above](#what-the-player-may-do):

| Object | Flag | Reason | The command |
| --- | --- | --- | --- |
| A row of `contracts` | `can_accept` | `accept_blocked_text` | `@contract/accept <id> as=<accept_as>`. It counts the money that this puts in. When the account needs signatures first it is true, and the command asks for them |
| | `can_dispute` | `dispute_blocked_text` | `@contract/dispute <id>` |
| | `can_agree` | `agree_blocked_text` | `@contract/agree <id>=settle` or `=refund`. Whoever speaks for more than one party adds ` as=org:<name>` for the second |
| | `can_cancel` | `cancel_blocked_text` | `@contract/cancel <id>` |
| A row of its `conditions` | `can_attest` | `attest_blocked_text` | `@contract/attest <id>=<number>` |
| A row of `obligations` | `can_advance` | `advance_blocked_text` | `@obligation/advance <id>`, for the creditor of a debt on a manual clock |
| | `can_reinstate` | `reinstate_blocked_text` | `@obligation/reinstate <id>`, for the creditor of one that is delinquent |
| | `can_cancel` | `cancel_blocked_text` | `@obligation/cancel <id>`, for the creditor |
| A row of `approvals` | `can_approve` | `approve_blocked_text` | `@econ/approve <id>` |
| | `can_deny` | `deny_blocked_text` | `@econ/deny <id>` |
| A row of `holds` | `can_release` | `release_blocked_text` | `@hold/release <id>` |
| | `can_capture` | `capture_blocked_text` | `@hold/capture <id>=<account> <amount>`, into an account of the player's. Only the one it is for can |
| `credit`, and a row of `accounts` | `may_spend` | none | `@econ/pay <id>=<account> <amount>`. It says that the player may pay from it at all. How much the account has, signatures and the limit of a grant are for the payment itself |

The three acts on a debt are the creditor's. A debtor's row has them too, always false: do not offer them
there.

## The assets

**`assets`** in `port.finance` has a row for each thing that somebody holds title to: a ship, a rig, a governed
core, and whatever else has an owner on record. It has what the player owns, wherever it is, what is assigned to
them, and what an organization owns that lets them assign or transfer it. A ship under a charter of the Co-op is
not in it: her pilot has her by the charter, and [`coop`](#the-co-op) has that. What is written off is left out.

| Key | Meaning |
| --- | --- |
| `object_id`, `object_name` | The number that the commands take, and a name for people |
| `kind` | `"ship"`, `"rig"`, `"core"`, `"facility"` or `"other"` |
| `owner` | Who holds the title: a person, an organization or the game. An organization that is hidden from the player has neither `id` nor `name` |
| `is_personal` | Whether that is the player |
| `lifecycle` | `"active"`, or `"abandoned"` when the owner gave it up |
| `is_frozen` | Whether staff, or the loss of somebody who is named in its record, have stopped it. Nothing can be done with its title then. Why is for staff |
| `assignment` | Who has it on loan, in `to`, with the `purpose` in the owner's words and `until_utc`. Nothing ends the loan by itself at that time: the owner takes it back. Null when nobody has it |
| `stolen` | The theft report that stands on it, when the player may read it: `visibility` (`"public"`, `"restricted"` or `"covert"`), `reported_by`, `reported_utc` and `reason` |
| `encumbrance_count` | How many claims stand on it. While there is one it cannot be transferred, abandoned or written off |
| `encumbrances` | The claims, for the owner, whoever acts for them, and staff. **Null for everybody else,** also for one who has the thing on loan, and for an officer who may assign it and not spend for the organization |

**A covert report is for the owner, their insurer and staff.** To anybody else `stolen` is null, the claim that comes
with the report is not counted, and no hint is sent. So a client must not tell the player that a thing is
clear: it can only say what the row says.

The `kind` of a claim is `"lien"` (money owed to `to`, `amount_minor`), `"dispute"` (`to` says that it is theirs, for the
`reason`), `"lease"` (`to` leases it out, by `contract_id`) or `"collateral"` (pledged under `contract_id`). A key that does
not belong to the kind is null. `purpose` and `reason` are other people's words, as [`player_text`](#money-and-text) is.

| Flag | Reason | The command |
| --- | --- | --- |
| `can_assign` | `assign_blocked_text` | `@asset/assign <object_id>=<who> <purpose>`, for anybody but its owner. When somebody has it already, they lose it |
| `can_unassign` | `unassign_blocked_text` | `@asset/unassign <object_id>`. Null when nobody has it |
| `can_deposit` | `deposit_blocked_text` | `@vault/deposit <object_id>=<vault_id>`, with a vault of `deposit_into` |

**`deposit_into`** lists the vaults that take the thing now, each with `vault_id`, `vault_name` and `contract_id`. The
player must have it in their hands, or beside them when it is theirs or lent to them. Let them choose one, so that nobody
types a number. A contract in force can ask for the thing in a vault of the other party. That one is in the list
with its `contract_id` and no name, because the player may not look into it. A ship and a rig go into no vault.
`port_finance_assets.json` is a sample.

## The vaults

**`vaults`** in `port.finance` has every vault of the player's that is not closed, wherever they stand, and those
of an organization that lets them look into its vaults. Wherever a command asks for a vault of the player's,
offer this list, so that nobody types a number.

| Key | Meaning |
| --- | --- |
| `vault_id`, `vault_name` | The number that the commands take, and a name for people |
| `kind` | `"hold"` of a ship, `"locker"`, `"scrap"` that a workshop left there, `"order_escrow"` for the goods of an order, `"lost_ship"` for what is aboard a ship that never arrived and has not been put at a berth since, or `"other"` |
| `hull_id`, `hull_name` | The ship, for a hold and a lost ship. Else null |
| `last_seen` | Of a lost ship: `place_name`, the ground where she lies or the last point of her route that she reached, and `site` when it is a place that can be mined. Null for everything else, and for a player who may look into her hold and not see the ship |
| `status` | `"active"`, or `"frozen"` when staff have stopped it: nothing goes in or out then |
| `has_goods` | Whether any goods lie in it, as a lot or as a mere quantity. Null when that cannot be read. `lots` has the lots, and `stowage` and `locker` of `port.trade` the quantities |
| `objects` | The things in it that are no goods, such as a mind's core, each with `object_id` and `object_name`. Null when nobody can say. A person who stands in the vault is not in it, nor is what they carry |
| `is_personal`, `organization_id`, `organization_name` | Whose it is, as in a row of `contracts` |

| Object | Flag | Reason | The command |
| --- | --- | --- | --- |
| A row of `vaults` | `can_close` | `close_blocked_text` | `@vault/close <vault_id>`. A hold, a locker, an order's escrow and the stores of a facility never close for a player, and while staff have a vault frozen, only staff close it |
| A row of its `objects` | `can_withdraw` | `withdraw_blocked_text` | `@vault/withdraw <object_id>=<vault_id>`, into the player's hands |

**The cargo of a lost ship** is chosen from `lots`, where the rows that lie aboard her have `lost_ship_id`.
`can_recover` says whether `@salvage/recover <lost_ship_id>/<vault_id>/<lot>=<vault_id>` brings the lot in, and
`recover_into` lists the vaults that it may go into now: a hold or a locker of the player's at the port where
they stand. Let them choose one of these. `recover_blocked_text` is the reason when there is none, such as a
charter of the Co-op, under which her cargo stays with her, or that staff have frozen her hold. The escrow of an
order takes no cargo, so somebody with no other vault reads that they need a hold or a locker. All three are null for a lot that is not aboard a lost
ship. The command can still be refused when it is carried out, for want of room. Goods that lie there as a mere
quantity cannot be brought in. `port_finance_lost_ship.json` is a sample.

## The goods in the vaults

Most goods lie in a vault as a mere quantity: the `stowage` and `locker` of `port.trade` have those. Some
lie there as a **lot** of its own, with a grade: a part, or what was bought or set apart as one.
**`lots`** in `port.finance` has a row for each of them, in every vault of the player's that is not closed (a
ship's hold, a locker, the escrow of an order), wherever they stand, and in those of an organization that
lets them look into its vaults.

| Key | Meaning |
| --- | --- |
| `lot` | The word that the commands take, as [below](#ids) |
| `good`, `good_label`, `quantity`, `grade` | What it is, how much of it, and how good |
| `vault_id`, `vault_name` | Where it lies. `@inv/lots <vault_id>` prints the same rows |
| `lost_ship_id`, `recover_into` | The lost ship that it is aboard, and the vaults that it [can be brought to](#the-vaults). Both null for any other lot |
| `is_listed` | Whether it is held for a listing that sells it. Nothing else can be done with it until the listing is taken down. Null when that cannot be read |
| `is_personal`, `organization_id`, `organization_name` | Whose vault it is, as in a row of `contracts` |

| Flag | Reason | The command |
| --- | --- | --- |
| `can_split` | `split_blocked_text` | `@inv/split <lot>=<n>`. It is asked for one unit, so a lot of one cannot be split |
| `can_merge` | `merge_blocked_text` | `@inv/merge <lot>,<lot>`, with 16 lots at most |
| `can_dissolve` | `dissolve_blocked_text` | `@inv/dissolve <lot>`. It is a mere quantity after that |
| `can_recover` | `recover_blocked_text` | `@salvage/recover`, as [above](#the-vaults) |

Two lots can be merged when both say `can_merge` and they agree in `vault_id`, `good` and `grade`. The flag is
null when no other row could be merged with this one, so offer no button there.

One who may look into a vault and take nothing out of it reads `There is no such lot.` beside each flag, as
the command answers them. A command can still be refused when it is carried out: when the vault can take no more
lots, or when a hold is over its limit already and a lot is to be dissolved in it.

`+market/post <lot>` sells a lot for the owner of its vault, and for nobody else. When `is_personal` is false,
add `as=#<organization_id>`. When it is true, leave `as=` out.

## The player's own listings and orders

`my_listings` in `port.finance` has every listing and bid of the player's own and of the organizations they
act for, at every port and from anywhere. `my_orders` has what the player buys. Both have the port of the
market in their rows.

| Key of `my_listings` | Meaning |
| --- | --- |
| `side` | `"ask"` for goods or a hull that is offered, `"bid"` for goods that are wanted |
| `is_open` | False when it has run out or is sold. Such a row stays until its goods are out of the listing, and `withdraw_blocked_text` says when they are on their way to a buyer |
| `expires_utc` | When it runs out |
| `private_to` | The one person it is offered to, or null when it is for everybody |
| `object_id`, `object_name` | The hull or facility that is for sale. Null for goods |
| `open_listing_count`, `max_listings` | Beside `rows`: how many open listings the player has of their own, and how many they may have. An organization has places of its own |

`can_withdraw` can still be refused in the moment after another entry of the player's, because the
market takes one at a time.

`state` of an order is `"open"` while its price can still be taken up with `+market/accept <id>`, `"paid"`
from then until the goods are in, and `"settled"` after that. An open order that nothing can come of any
more has no row, though `+market/orders` prints it a while longer. A sale into the player's own bid is
an order of theirs too. `expires_utc` is there while it is open, and `settled_utc` when it is settled.

`my_sales` in `port.finance` is what the player sold into a bid, until the sale settles. When the goods do not
leave their store, the player can ask for them again: `can_ask_again`, with `ask_again_blocked_text`, says whether
they can now, and `ask_again_command` is the command. It pays nothing and moves nothing twice. The row does not
name the buyer.

`is_personal` in the `listings` of `port.trade` says that a person or an organization posted a row, and not
a house. Whether the reader did is in `my_listings`.

## Past prices

`market_history` has the price at which the port's houses offered each good and bid for it in each IC week,
the oldest week first. `latest_ask_minor` and `latest_bid_minor` are what a house asks or bids now, the
lowest ask and the highest bid that the port's houses have on the board. They are null while no house has
that side there, because it is sold out or buys no more. Seized goods that the port's authority sells are
no house's: `order_depth` has them.

The weeks are in `periods`. The newest one does not say whether the good can be had: a house that is sold
out records its weeks, and one that is in arrears leaves its bid as it stands and records none. Nor does it
say what a house pays: a week's bid is worked out from how long the way to the good is that week, and a bid
whose factor stays the same is left on the board at its old price. So `latest_ask_factor_permille` with
`ask_delta_minor`, the trend, and the same two of the bid are those of the newest week that has the side.
They are null when its price is not the one on the board.

## The order book

`order_depth` in `port.finance` is the board of the port the player stands in, and the same for everybody
there. A private offer is not in it, even for those who deal in it: `port.trade` lists it for them. Away
from every port it is empty, and so is `market_history`. The daily bulletin in `port.trade` is the one
view of another port's board.

- `last_trade_minor` is the price of the last sale, and `traded_minor` the money that changed hands, both
  within the last `window_utc_secs`, which stands beside `rows`. `traded_minor` counts whole tens of units,
  so that it tells nobody's quantity. `band_low_minor` and `band_high_minor` are the lowest and the
  highest price that the good is offered at. `+market/depth` prints the same. A good that was sold here
  within that time has a row even when nobody offers it now.
- `asks` can be bought in any amount. `grade` is null for goods that have none.
- `whole_lots` are sold only whole, one row for each lot. They count in neither `best_ask_minor` nor
  `cumulative_qty`.
- In `bids`, `funded_qty` is what the buyers take and can pay for now, and `unfunded_qty` is what they
  ask for beyond that. `net_unit_minor` is what a unit is worth to whoever sells it: the port takes a part
  of a sale into a person's bid, and an import duty of some goods into any. It is rounded down, and a
  share that the seller owes the Co-op is not taken off. Two bids at one price with another
  `net_unit_minor` are two rows. `best_bid_minor`, `spread_minor` and `cumulative_qty` count the first alone. A
  house pays for all its bids from one account, so a sale of one good can lower what it can pay for
  another. Ask again after a sale. A person's bid counts no more than their store holds when it is
  empty. The feed does not say what lies in it, so a sale may still be refused for room.

## Ids

A field whose name is `id` or ends in `_id` holds an id, or null. The name before `_id` says of what.

- **A game object** (a person, ship, room or facility) is a string with a number sign: `"#901"`.
- **A numbered record** (a contract, account, work order, booking, ticket, organization, faction, region,
  party, tenancy or operation) is a JSON number: `901`.
- **A lot of goods** is a word, `"lot#00000000000025e8"`, which the commands take as it is. A JSON number
  cannot hold every lot's number. Its field is `lot`.
- **A code from the game's content** (a good, recipe, site, relay link or ship design) is a word:
  `"water_ice"`. Its field is named for the thing, `good` or `site`, and never ends in `_id`.
- **A work order of the foundry** is a word, `"wo#00000000000000d1"`, because its number is too long for a JSON
  number. The commands take it as it is. Its field is `work_order`.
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
| `_ic_days`, `_ic_hours` | A length in IC days or hours |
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
- **In a line of the game the same words are a span with the tag `player_text`.** What somebody says, poses,
  emits, whispers, pages or writes on a channel is one, and so are mails, notes, tickets, descriptions and the messages on
  things and exits. What an NPC says is not: those are the game's words, and they are still for people to read. The span can
  have an `author`, `{ "id": "#12", "name": "Ann" }`, where the line names the writer anyway. Without one it says
  only that a person wrote it, so do not guess who. An event with an `actor` of its own has the writer there. The
  `subject` of a `mail_notice`, the `title` of a channel line and `doing` in the WHO list are always a player's words,
  and have no tag.
- **A long text is a preview** of 512 bytes at most, cut between two characters, and the field
  beside it says whether it was cut: `charter` and `charter_truncated`. The `text` in the thread of a
  ticket and the `text` of a note are the exceptions. They are whole.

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
| `approvals` | 32 | Not signed by the player before signed, own, then the one that lapses first |
| `holds` | 48 | Own, then newest |
| `assets` | 48 | Own by title, then on loan to the player, then of an organization; then lowest number |
| `encumbrances` and `deposit_into` of an asset | none | As recorded; own vaults by number, then those of a contract |
| `vaults` | 48 | Own, then lowest number |
| `objects` of a vault | 24 | As they lie |
| `lots` | 192 | Own, then by vault, good and grade, so that two that can be merged stand together |
| `conditions` of a contract | none | By number |
| `obligations` | 48 | Own, then in grace or delinquent, then newest |
| `contracts` | 48 | Live before finished, own, newest |
| `my_listings` | 64 | Open before closed, own, newest |
| `my_orders` | 48 | Not settled before settled, then newest |
| `market_history`, `order_depth` | 64 | By the good's code |
| `asks`, `whole_lots` and `bids` of a good | 12 | Best price first. A bid with no `funded_qty` comes after the rest |
| `port.fleet` `hulls` | 16 | `active_hull_id`, `commanded_hull_id`, own, lowest number |
| `refit` of a ship | none | By its word, `"standard"` last. A plain array |
| `steps` of a sailing plan | none | Still to do before finished, then queue order. `position` is the place in the queue, from 1 |
| `recent_log` of a sailing plan or a rig | 8 | Newest line first |
| `passengers` | 32 | Live before finished, newest |
| `captives` | none | By the person's number |
| `unit_grants` | none | In force before expired, then newest |
| `can_lend` | none | The player's own by title, then by `parent_id` |
| `port.operations` `rigs` | 16 | Running or owned, forfeit, returned; then bay slot; then newest |
| `stations` | 64 | By unit and station, then the seat of a crew member that the player directs |
| `claims` | 64 | Standing or under paper before run out, own, then by site and block |
| `known_salvage`, `open_fields`, `active_fields` | none | By site |
| `custody` | 32 | Held by the reader, last recovered first; then the rest by number |
| `used_hulls` | none | By port, then the lowest number |
| `tickets` | 32 | Open before closed, last touched first |
| `comments` of a ticket | 32 | The first, then newest |
| `notes` | none | By category |
| `port.network` `pairs` | none | By code |
| `private_grants`, `my_memberships` | none | No order to rely on |
| `envelopes` | 32 | Orders the reader is under, then live before finished, newest |
| `factions` | 64 | Own, then by name |
| `receipts` of a standing | 10 | Newest |
| `members` of a faction | none | Highest level for officers and staff, else by name |
| `regions` | 64 | Held by an own faction, then by name |
| `stances` | 128 | Own, then no order to rely on |
| `law_receipts` | none | Newest |
| `pairs` of `relay_foundry` | none | To collect first, then no order to rely on |
| `mounts_here` | none | Lowest number |
| `refits` | none | No order to rely on |
| `work` of `isidis_operation` | 32 | As `board` in `port.jobs` |
| `past` of `isidis_operation` | 16 | Newest |
| `port.jobs` `board` | 32 | What the player can take, the shortest time left, then by name |
| `work` | none | Hauls, escorts, surveys, retrievals; then the oldest |
| `crew_for_hire`, `crew` | none | By the number of the person |
| `party` `parties`, `invitations` | 20 | Lowest number of the party |
| `campaign` `operations` | none | Own, then with the plan, then notices; those that are over last, a notice when its window has closed; then newest |
| `seats` | none | The driven one, those that the player took, the open ones, the taken ones; then the lowest number |
| `muster` `slots` | 64 | By unit, as they joined |
| `build` `proposals` | none | Still worked on before finished, then last touched first |
| `entries`, `changes` | none | By `id`; in `changes` those that are retired last |
| `findings`, `questions`, `feedback` | none | As they were found, asked and said |
| `requests` of a standing | none | Those that hold a slot first, then last touched first |
| `places` | none | Where the player stands, then by name |
| `home` `homes`, `guest_of` | none | Lowest number of the tenancy |
| `atlas.travel` `checkpoints` | none | By road, then as the road passes them |
| `holding` | none | On the road, then at a stop |

## tacsim.marks

`tacsim.marks` is no port feed. It says **who has something for the player, now, in the room where they
stand**. The server pushes it when it changes, and a client asks for it once, when it connects. It has
no sections and no parameters. A sample is `web/src/lib/fixtures/port/tacsim_marks.json`.

```json
{
  "schema": { "id": "tacsim.marks", "version": 1, "retain": "latest" },
  "room_id": "#42",
  "marks": [
    {
      "npc_id": "#31",
      "npc_name": "Leila",
      "marker": "passenger",
      "title": "Seeking paid passage to Ceres Freeport",
      "command": "+passage/offer #31",
      "count": 1
    }
  ]
}
```

| Key | Meaning |
| --- | --- |
| `room_id` | The room that the marks are about. The frame can come before the view of that room or after it, so draw the marks only while that room is shown. Keep the frame when another room is shown, as after a `look` at a room elsewhere: the server does not send it again until something in it changes. |
| `marks` | One row for each person who has something. A person without a row has nothing. The whole list comes each time. |
| `marker` | What they have, the first of these that fits: `turn_in`, `available`, `in_progress` (quests), `passenger` (work), `crew_hire` (a person for hire). |
| `title` | The quest's title, or a line about the service. |
| `command` | What the mark leads to. The server makes the mark from the check of this command, so it is not refused at that moment. |
| `count` | How many quests of this kind they have. 1 for a service. |
| `quest_key`, `category` | Of the first quest. Missing for a service. |

`in_progress` means that the next step of the quest can be recorded with this person now. A quest under
way with nothing to do here has no mark, and is in the player's journal (`tacsim.quests`).

## What a quest asks for

Each row of `checkpoints` in `tacsim.quests`, in `active` and in `available`, has an `objective`: what the
step asks for, as data. A client takes its buttons and its places from it, and not from the words of the step.

```json
{ "kind": "market_purchase", "market": "ceres", "commodity": "provisions", "quantity": 10 }
```

| `kind` | Its other keys |
| --- | --- |
| `market_purchase`, `market_sale` | `market`, `commodity`, `quantity` |
| `trade` | `origin`, `destination`, `commodity`, `quantity` |
| `works_order` | `market`, `recipe`, `runs`: so many runs of that recipe, ordered at the works of that port and collected |
| `ship_refit` | `unit` |
| `survey` | `mode`, which is `"scan"` or `"sound"` |
| `surface_mine` | `commodity`, `quantity` |
| `paid_passage` | `origin`, `destination` |
| `prospecting_license`, `rig_aboard`, `coop_enrolment`, `survey_commission`, `observation`, `contact`, `passenger` | None. A person whom the step names is in its words |

Each row of `checkpoints` in `active` has two more keys:

```json
"also_rooms": ["#211", "#214"],
"progress": { "have": 12, "need": 20, "pending": 8, "stage": "sell" }
```

- **`also_rooms`** has the ids of the other rooms where the step can be done, in the form of `room_id`. For a
  `market_sale` and for the sale of a `trade` they are the rooms of that port where its bid takes the goods. For a
  `works_order` they are the rooms where the works is served. For every other step the list is empty. A player who
  stands in one of them needs no way to another room. The check of a step that is met can still need the room of
  the step: `next_room_name` and `can_check_now` say so.
- **`progress`** is there for `market_purchase`, `market_sale`, `trade`, `works_order` and `surface_mine`, and
  null for every other kind.
  - `have` is what the server counts now, by the rule that decides the step, and never more than `need`.
  - `pending` is what is on its way: a purchase or a sale that is agreed and not settled, or runs that are ordered
    and not collected. It is never more than what is missing. A mined load has none.
  - `stage` of a `trade` is `buy` or `sell`: which side the numbers speak of. A trade is of one hold, so they
    are of the hold that is furthest. Of a `works_order` it is what the player does next: `collect` a finished
    order, `supply` one whose bill is not covered, `order` the runs that are missing, or `working` when there is
    nothing to do but wait. It is null for the other kinds, and once `have` is `need`.

The server pushes the feed when any of these numbers changes, with the write that moves the goods. It is the
reader's own business and nobody else gets it.

**Where a load counts is in `objective`**, and never in the words of the quest: `market` of a `market_purchase` and of a `market_sale`,
`origin` and `destination` of a `trade`. A client marks a bid for the quest only at the port of the sale, however much is aboard, and
an offer only at the port of the purchase. A `trade` is of one hold, so what is bought for it into a locker does not count, and `stage`
stays `buy`: mark its offers only while the ship is there. While she lies there and is cleared to leave, nothing can be bought into her. A sale
for a quest needs the ship too, and she must not be cleared to leave: the houses of a port buy only out of a hold. What a person buys or sells
counts for no quest (`party` in [`port.trade`](#porttrade)). What the flight of a quest lacks comes from [`port.passage`](#a-voyage-before-it-is-filed).

The steps can be met in any order. `live_ready` of a row says that it is met now, and the server pushes the
feed when that changes for any row. A step that is met is recorded by `check_cmd`, in the order of the
list: one check records every step up to the first that is not met.

**`can_check_now` alone does not say what comes next.** While a later step is open, that one comes first, and one check records
both of them afterward. The exception is a step that is met in person (`contact`, `observation`, `passenger`): when either
of the two is one, the check comes first. `next_room_name` and `next_step` go by the same rule.

**A command about a quest has no answer of its own.** The next frame shows what became of it. A refusal is a line with the tag
`error`, and it does not say which command it belongs to. So take it for the answer only when no other command went out
at that time. One that can belong to either of two purchases frees neither button: ask for the section of each, which says
what became of it.

`instructions` of a step, and `next_instructions`, begin with a sentence of the server while something that the player traded
does not count for the step. It says why, and what to do instead. Goods that went into a locker while the step is a `trade`,
and trades with a person, are named only when they would be all that is missing. Else it is about goods that were bought
before the quest was accepted, however few they are. A purchase
for a `trade` that goes into a locker also has a line of its own when it settles, while the hold does not have enough yet.

## The rigs of the player's ship

`ambient.tacsim` of a room aboard a ship has `rigs` when the reader commands her: one row for each of their own
rigs of that ship, by slot.

```json
{ "mode": "interior", "settled_pad": true, "rigs": [{ "slot": 1, "state": "bay" }] }
```

- **`state`** is `bay`, `out`, `held` or `parked`, the word of `rig.state` in `tv.status`. A later `tv.status`
  changes one slot, and each room view replaces them all.
- **An empty list means that there is no rig.** A missing key means that it is not known, as for a guest aboard: say
  nothing about rigs then.

## What a rig does now

The `rig` of a `tv.status` frame has `doing`, and so has each row of `site.rigs` in `site.map`. It is for a
progress bar:

```json
{ "kind": "mine", "started_ic": 91200, "due_ic": 93000, "k": 2, "cycles": 4, "ore": "carbon ore" }
```

- **`kind`** is `launch`, `drive`, `scan`, `sound`, `mine`, `recover`, `unload` or `dump`. Show a word that you do
  not know as it is.
- **`started_ic` and `due_ic`** are when it began and when it is due, as in "Times". An act that goes down the
  ramp first is one act over the whole time. The server can take a few seconds to record an end, so a bar that
  is full stays full until the next frame.
- **`k`, `cycles` and `ore`** are of a `mine` only, and its two times are those of the cycle in flight. `run`
  beside it has the rest, such as `blind` for a core and `stop`. A stop pushes a frame, and `doing` stays as it
  is until the cycle ends.
- **Null means that the rig does nothing now**, or that it works for somebody else. Between a recover and the
  unload that follows it there is a moment of null.
- **`home_ic`**, beside `doing`, is when the rig comes home by itself with no other order. It is 1 IC day after its
  last act, and it moves with each act. It is 28 IC days after that act for as long as the drill's question is
  open, also after a scan or a sounding at the hole, and after a core with ore left below it. Null while the rig
  does something, has an unload queued or works a plan, when it is parked, and in the bay. Null too for a rig that
  does not come home by itself as things stand:
  - one that cannot drive, which lies there until it is towed, and one that a field crew works,
  - one on a site with an open field, unless it has left the field at its ramp, and one that is in tow, tows, or
    is at work on a tow. The server refuses the return until that is over,
  - one whose charge does not cover the way to the ramp, and one whose operator is not aboard.
- **At the trial site** `ask` has the question in `text`, and the same in three parts: `question`, `advice` (what
  only the first question says too, else null) and `full` (why there is no order in `yes`, else null). `depth_t`
  is what has been drilled out of that hole. `core` is what the last core told, until the next act: `addr`,
  `line`, and `echo`, what made an odd echo, or null.
- **A scan or a sounding from a drilling rig comes before the run.** `run` is still there, and `doing` is the
  `mine` again when the reading is done.

The server pushes `tv.status` to the rig's operator, and to nobody else, when an act or a cycle begins and when
it ends, whoever set it going: the player, a plan, the rig itself or staff. A frame is of one rig. Each
client that logs in or comes back brings one for each of the player's rigs, to all their clients, so keep
`doing` by `rig.tv`, since each of two ships can have a rig 1. When staff cancel what a crew member does with somebody else's rig, both are told.

## tacsim.people

`tacsim.people` is no port feed. It says **who is in the player's room**, each time that somebody comes or
goes. The server pushes it, and no line of text goes with it. A client starts from the room view, so there is
nothing to ask for: a `PanelSubscribe` gets one line and no frame. A sample is
`web/src/lib/fixtures/port/tacsim_people.json`.

```json
{
  "schema": { "id": "tacsim.people", "version": 1, "retain": "latest" },
  "rooms": [
    {
      "room_id": "#42",
      "contents": [{ "id": "#31", "name": "Leila" }, { "id": "#57", "name": "Ann" }],
      "occupants": { "npcs": ["#31"], "players": ["#57"] }
    }
  ],
  "next": [
    {
      "room_id": "#43",
      "name": "Arrivals",
      "pack": "neighborhood.ceres_freeport",
      "entry": "room.c03_arrivals",
      "contents": [{ "id": "#32", "name": "Maren" }, { "id": "#58", "name": "Bo" }],
      "occupants": { "npcs": ["#32"], "players": ["#58"] },
      "looks": { "#58": "v1:..." }
    }
  ]
}
```

| Key | Meaning |
| --- | --- |
| `rooms` | One row, the room where the player stands. Find the row by `room_id` and pass over any other. |
| `contents` | The `contents` of the room's view, for this player: the whole list each time. |
| `occupants` | The `ambient.occupants` of the view: which of them are `npcs`, `dormant`, `players` and `things`. A list with nobody in it is missing. |
| `next` | The rooms beside it with somebody whom the player sees there. Missing when there is none. |
| `next[].pack`, `next[].entry` | Where the room is on the map. Aboard a ship there is no `pack`, and `entry` is the word of `ambient.tacsim.room`. |
| `next[].contents`, `next[].occupants` | The people alone: `npcs` and `players`, at most 16 of each. |
| `next[].looks` | The saved looks of these players, as `tacsim.avatar` has them. A player who is missing has none, and so has everybody when the key is missing. |

- **Put both into the view that you hold,** and draw the people from it again. The rest of the view stays. It
  is no arrival: the player stands where they stood.
- **Drop a frame for a room that is not on screen,** as after a `look` at a room elsewhere. The next view of
  the player's own room has its people.
- **Close a talk window whose person is gone,** and say so. What it sends would be said to the whole room.
- **The reason is not told.** A person who hid is gone in the same way as one who walked out. Nobody gets a
  frame because of somebody whom they do not see.
- **After each room view the people come once more,** within about a second, though nothing changed. A frame
  can reach the client before a view that was made earlier, and the view has the older people.
- **Four changes of a room in one second are sent at once.** After that the last state comes within about a
  second.

**The people of `next` are not present.** Draw them where they stand, and offer nothing with them: no talk, no
mark, no target. They do not hear the player.

- **A room is next when the player could step there now:** ashore through a public door, gate, ramp, hatch or open
  threshold on the same floor, aboard through any one exit. A stair, a ladder, a hidden way and a way that takes time
  do not count.
- **A room without a row says nothing.** It can be empty, dark, locked or private. Do not guess which.
- **A step between the player's room and a next one is one frame at once,** with both. Any other coming and going in
  a next room comes within about a second, and a lock, a look or a new name within about five.
- **When the player crosses, keep the figures.** The frame of a step can come before the view of the new room or
  after it. Until it is there, the room that the player left is still in sight.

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

## mail

`mail` lists one folder of the player's own box. The parameter `folder` names it, and it is the inbox
without one. A second parameter, `message_id`, takes the `id` of a row in `entries`, and the frame then
has `message` beside the list:

| Key | Value |
| --- | --- |
| `id` | The number of the letter |
| `from`, `to` | A person as `{ "id": "#12", "name": "Ann" }`, and a whole array of them. `name` is `"(vanished)"` when they are gone from the game |
| `sent_utc` | When it was sent |
| `subject`, `body` | Whole. They are the sender's words, as [`player_text`](#money-and-text) is |
| `reply_to` | The number of the letter that this one answers, or null |
| `delivery_text` | To the sender: what they know of each copy. Null for everybody else, and for a notice that the game put in the box at once |

- **`message` is null when the letter is not in the player's box**, whether somebody else has it or
  nobody does. That holds for staff too, and for a letter that is still on its way. Any folder counts,
  also one that is not listed in the same frame, and the trash.
- **`message` is absent when no `message_id` was sent.**
- **Asking does not mark the letter as read.** Send `@mail id:<id>` when the player opens it.
- Ask with `PanelSubscribe`. The older `MailList` request takes only a folder.

## scenes

`scenes` is pushed to each member of a scene when something in it changes, and to the staff who stand in
its room. It can be asked for. It has no `params` and no sections.

- **The answer is the scene that the reader is in.** Staff who are in none get the scene of the room they
  stand in, because they can end it. Everybody else gets null. Nobody tells staff who walk in or out, so
  ask again when `ambient.scene` of their room names another scene, or none. The lists of `participants`
  and `observers` say whether the reader is in it.
- **A scene that is over** is pushed with the `status` `"closed"`, and again with each answer that comes
  late, but only to somebody who is in no other scene by then. An answer never has it.

Two of its keys follow the rules above:

- **`pause_reason`** is `"facilitator"` when the facilitator or staff paused the scene, and
  `"server_restart"` when the server did as it came back. Then nothing goes on until the facilitator
  resumes it. It is null while the scene is not paused.
- **`votes`** is who gave which answer when the scene asked for consent: `who`, `about`, `choice` and
  `round`. It goes to the facilitator and staff. For everybody else it is null, also for their own
  answer, and `consent` has the counts. `who` is `{ "id": "#12", "name": "Ann" }`, or null for somebody
  whom the reader may not see.

## site.map and body.ground

These two frames are maps, with rules of their own. Beside their lines of text they have what a client
used to read out of them:

| Frame | Where | Keys |
| --- | --- | --- |
| `site.map` | A row of `site.rigs` | `hopper_kg` and `hopper_capacity_kg`, both null when the hopper does not read. `doing`, `home_ic` and, at the trial site, `core`, as in "What a rig does now" |
| | | `ores`: the ores of the pocket under the rig, by the player's own sounding, as words that the `family` parameter takes. Null when they have not sounded that pocket or the rig is not on the ground, and an empty list when they have and it is barren |
| | `site.read_blocks` | The letters of the blocks that a plan of this player may name: one with a pocket that they sounded, or with a field that they scanned |
| | `site.readings` | The player's own readings of the family, the 12 nearest first. One that is worked out says `worked_out: true` and is no one of the 12: those that are nearer than the last of these stand between them, 12 more at most. In the drive view too they are of the whole site, so `cell` can be off the map that is shown. `m` is from the rig there, and from the pad in the site view |
| | A row of `site.readings` | `family`, a word that the `family` parameter takes, and `grade`, which is `"lean"`, `"fair"` or `"rich"`. A field can read two words, with the truth one of them: `grade_low` is then the worse one, which can be `"barren"`, and otherwise the same |
| | A row of `site.ground` | `number`, which `+tv/<slot> pickup` and `+tv/<slot> scrap` take. Null for a wreck, and for what is only remembered |
| `body.ground` | A row of `ground.sites` | `passage_ic_secs`, `passage_burn_t` and `passage_loaded` (true at the load of the player's own ship, false with a full hold, as in [`sky.chart`](#skychart)), null when no passage is planned. `passage_tank_needed_t`: the fuel that must be aboard of that ship for it, with the way home that the departure holds back and the 1 t for maneuvers. Null when that much is aboard, when no ship of the player lies here, and when no passage is planned. `best_family`, `best_grade` and `best_grade_low` of the player's best reading, where `best_grade` can also be `"barren"`, and null means that they have none. `open_block_count`, `commons_block_count`, `claimed_block_count` and `held_block_count`, 16 in all. `about` is [what the site is](#what-a-place-is) |

## sky.chart

The solar chart. **Every time and every burn in it is for a ship with cargo or fuel aboard,** and none
burns more than a full tank: where the soonest arrival would, it is the soonest one on a full tank, with a
coast. Only `loaded` to a mining site is not cut to the tank, since the departure holds the leg home back
too: ask `port.passage` whether she can go. Where she cannot carry the fuel for both ways, it is the way out
alone.

| Key of `chart` | Meaning |
| --- | --- |
| `vantage.load` | `"aboard"` when `loaded` is for the player's own ship, which lies at this port and is theirs to command. `"full"` when they have none here, or when their ship cannot be read: `loaded` is then the same as `full` |
| `vantage.hull` | The name of that ship, or the design of the hull with the full hold |
| `vantage.payload_kg` | What is aboard of her now. With a full hold, the cargo and one soul, without the fuel |
| `vantage.maneuver_t` | The fuel that a departure from this port keeps aboard for maneuvers beside every burn in the frame, as in `port.passage`: 1, and 0 where no fuel is sold, as on a mining site's pad. The need of a flight is its burn and this |
| `routes[].loaded` | `total_s`, `burn_t` and `crew_days` of the passage now, for the weight that she leaves with, as in [`port.passage`](#a-voyage-before-it-is-filed) |
| `routes[].full` | The same with a full hold and the fuel for that trip, and in `cargo_t` that hold. It is for a hull of the player's own ship while she lies here, else for a Dray. **Take a trade run from this one.** To a mining site it is the way out alone |
| `routes[].direct` | The straight way at the weight of `loaded`. Null on the same body, and beside a passage on a full tank |
| `other_ports[]` | The other market ports, which no route from here leads to: `port`, `venue`, `port_name` and `about`, [what the port is](#what-a-place-is). It has no time and no burn, and no mining site is in it |
| `window[]` | `now`, `fastest`, `cheapest` and `worst` of the next 365 IC days, all with a full hold |
| `routes[].empty` | Only for clients from before: a hull with nothing aboard. Show it nowhere as the time of a trip |

A passage that cannot be planned is null. Nothing in the frame is of another player's ship.

## port.trade

`port.trade` keeps the names its clients read. Its sections are `listings`, `open_quotes`,
`market_bulletins`, `ship`, `locker`, `berth`, `simulator` and
[`simulator_history`](#the-last-matches). It breaks these rules:

- **Asking.** A request without `sections` gets every section but `simulator_history`, and neither
  `params` nor `revisions` nor `started_utc` in the header. One that names some gets those and the three,
  and `[]` gives the header alone. `next_after` comes with `listings`.
- **The balance** is in the header. Its number is in `revisions` as `port.trade/balance`, whatever was
  asked for, and it cannot be named in `sections`.
- **Ports.** The header has `venue` and `port_name` but no `port`, and `aboard_docked_port` is a name.
  An open quote's port is `market`, which is the `venue` word. The `port` key is `port_entry` in
  `berth` and `port_id` in a market bulletin.
- **Times.** An open quote's `expires_at` does not say its clock. It is UTC.
- **Lists.** They are plain arrays, and `listings` comes in pages. Send `next_after` back as the
  parameter `after` for the next one.
- **Pages.** A page has the next 20 rows of the port. The rows of a shop with a list of its own, the
  minerals and finds of Ceres, come beside those, so a page can be longer. `next_after` is right for both.
- **Shops.** `shops` comes with `listings`: the shops of the port where the player stands, in the order to
  show them, and `[]` aboard, on a pad and away from every port. A shop is a view over the goods of the
  port. `shop` of a row is the `id` of the one that deals in its good, whoever posted the row, and null when
  none does. A shop has its `name`, `keeper_id` and `keeper_name`, its `rooms` (`room_id`, `room_entry`, the
  entry of the station's pack, and `room_name`), the keeper's first, and `is_here`, whether the player
  stands in one of them. `own_list` marks a shop whose list stands apart, as in `+market/list`: a window on
  the whole port shows of its bids only those for goods in the player's hold, and one line for the others. The keeper is null while this world does not have that person. **No shop refuses a
  trade:** every row can be traded from any room of the port, so `is_here` is for the look of a window and
  not for a button. An answer without `shops` is from an older server, which has none. The shops of every port
  are also in the clients' reference data, under `ports.<venue>.shops`, with the goods of each.
- **Size.** A frame that is too large is refused, not cut.
- **A bid's quantity.** `available_qty` of a bid is what its buyer takes and can pay for now, the
  `funded_qty` of [the order book](#the-order-book). `funded` is false when that is zero. `wanted_qty` is
  all that the buyer asks for, and null on an ask. `net_unit_minor` is what a unit is worth to the seller,
  as in the order book, and null on an ask.
- **Who posted a row.** `party` of a row in `listings` is `"house"` for a vendor of the port, `"organization"` or
  `"person"`. It is in `bid_here` of a hold row too. A quest counts trades with a house or an organization only,
  so a client does not mark a row of a person for one, not as seller and not as buyer. The player can still trade
  with it by hand. An answer without `party` is from an older server.
- **What a hold row sells for here.** `bid_here` of a row in `items` of the ship's `stowage` is the bid at the
  port where the player stands that pays them most for that good now, and null when they can sell it into
  none: `listing` for `+market/sell <listing>=all`, its `party`, `unit_price_minor`, `price_text`, `net_unit_minor` as in
  `listings`, and `qty`, what one sale into the bid can still take: 1 for a part, because parts sell one at a
  time, and `=all` sells one. It does not go by the page of `listings`, so it is there when
  the bid is on a later one. It counts only bids that they may see and sell into from that hold: not their own, not
  one offered to somebody else, not one that the law of the port refuses them, and not one that takes nothing of
  what lies there free to sell (a port's own bid takes no worn part). Aboard the ship it is null, because
  nobody trades from there. How much a buyer can still pay for can change without a hint, and so can
  the law, and which parts are held for another sale.
- **The sale of a hold row.** `can_sell` of `bid_here` is the gate of `+market/sell <listing>=all`, and
  `sell_blocked_text` says why it is closed. `sell_waits` is true when it opens by itself: the player has
  as many sales open as are taken at once, 12 with one buyer and 16 in all, and those settle in a minute or two. That
  comes without a hint, so a client that waits asks for `ship` again. Unity does that every 5 seconds while a row that it shows has to
  wait. `handing_over_qty` of the row is how much of its `qty` is sold and has not left the hold yet, 0 most of the time. The next sweep of the
  market, within about a minute, asks again for goods that did not leave. So a sale is taken when `qty` less
  `handing_over_qty` is smaller than before it, and nobody has to sell those goods again. Those goods can still be in
  `movable_qty`, so take `handing_over_qty` off it before you offer a sale.
  A row in `items` of `locker` has `handing_over_qty` too, for what was sold out of the locker. No hint tells of
  such a sale before the goods leave, so ask for `locker` again after one. A server from before 2027 does not send the field there.
- **What the sales of the hold bring.** `sales` in `stowage` has what the player sold into bids out of that hold, the
  newest 64 by their `id`: `net_minor` is what the player gets for it, after the Co-op's share and the fees. It is
  there as soon as the sale is made, before the money comes. A sale that is given back leaves the list. So the sales of
  a run are those with an `id` above all that were there when it began.
- **What a sale out of a chartered hold brings.** While `charter_locked` is true, the Co-op takes its share of what the sale pays over a
  reference price: the fixed price of the program where it names one, else the ask of the house that it names, else the price of the
  table of goods. `reference_minor` of a lot is the last of these, so do not take it before the other two. The share is
  `share_permille` of the player's own `coop` in `port.finance`, which can differ from that of `coop_offer`. A sale out of a locker pays none.
- **The runs of the bulletins** need no question for each: `market_bulletins` has the prices, and [`sky.chart`](#skychart) the flights
  from the port where the ship lies. Unity asks for either once more when it is too old while the player looks at them.
  `web/src/lib/fixtures/spreads.json` holds the sums of the web and of Unity to each other. Its `share_permille` makes the hold of a case a
  chartered one, and `share_minor` is what the Co-op takes of both sales of a round trip.
- **What a hold takes at all.** `accepts` in the ship's `stowage` lists the kinds of stowage that any part of the ship takes, such as `stow.bulk`,
  `stow.ore`, `stow.propellant` and `stow.provisions`. A good whose own `stowage` is not among them has no place aboard, however much room there is:
  the hold of a Dray takes no ore, and that of a Dray-P does. A server from before 2027 does not send it, and then `@inv/move` answers.
- **`stays_aboard`** in `stowage` is why the cargo cannot go into a locker, in the words that `@inv/move` refuses it
  with, and null when it can. `charter_locked` is true with it.
- **`ship`** is the ship that the player is aboard, whoever's she is, and then the one they act from. Her
  `berth_state`, and `arrival_ic` and `is_held` of her `voyage`, are those of `port.fleet`
  ([above](#a-ship-and-her-crew)). In free flight her `voyage` is still the passage that she left, with a
  null `arrival_ic`, so read `berth_state` first.
- **A passage** has other names, and two of its times are texts. `port.fleet` sends the same passage
  by the rules of this page:

| `port.trade` | `port.fleet` | Value |
| --- | --- | --- |
| `origin` | `from_port_name` | Name of the port |
| `destination` | `to_port_name` | Name of the port |
| `eta_real_seconds` | `remaining_utc_secs` | Whole seconds |
| `eta_ic_days` | `eta_ic_days_text` | Text |
| `eta_utc` | `eta_text` | Text such as `14:05 UTC today`, not a moment |

### The last matches

`simulator_history` is what `SIM HISTORY` tells where the player stands. It is null away from a
simulator. In one, it has two arrays: one is null, and the other is whole and newest first:

- **`matches`**, in the simulator center: at most 20. Everybody there reads the same rows, but for
  `you_flew` and the replay.
- **`runs`**, in the simulator bay of a ship: at most 10, of this ship alone. A run has no replay.

| Key of a match | Value |
| --- | --- |
| `match_id` | Its number, as `SIM REPLAY <match>` takes it |
| `outcome` | `red`, `blue`, `draw`, `timeout`, `abort` or `void` |
| `outcome_text` | The same with the reason, such as `blue won (red eliminated)` |
| `mode` | `skirmish`, `hold` or `range`. Null when the record does not say, as after a restart |
| `arena_ms` | How long it lasted, in milliseconds of the simulator's own clock |
| `red_count`, `blue_count` | How many units each side had. Both are 0 when a restart ended it |
| `ended_utc` | When it ended |
| `you_flew` | Whether the player flew in it |
| `can_replay`, `replay_blocked_text` | Whether `SIM REPLAY <match>` shows it, and if not, the line that it answers with |

A replay can still be refused when `can_replay` is true: the server looks at the ground of a match only
when somebody asks for its replay. Ask for the section again after a refusal, and it is told.

| Key of a run | Value |
| --- | --- |
| `label` | What was flown, ready to show |
| `outcome` | How it ended, ready to show |
| `elapsed_ms` | How long it lasted, as `arena_ms` |
| `score` | Points of a drill. Null for any other run, and for a drill that was aborted |

No change of this section is told. Ask when the player opens the list, and give them a way to refresh.
The samples are `port_trade_matches.json` and `port_trade_ship_runs.json`, beside those of the other feeds.

## The score of a match

The server counts shots, hits and kills, and it puts them in words. A client prints those words and
counts nothing: not from the notices, and not from the rows of a replay. The code is
`crates/tacsim/src/arena/score.rs`.

- A **shot** counts when its round comes down. One still in the air does not count yet.
- A **hit** is a round that landed on the other side.
- A **kill** counts for the one unit whose round destroyed a unit of the other side.

**During a match**, `arena.cockpit` has `score` for the pilot's own unit alone: `shots`, `hits`,
`kills` and `text`, such as `5/9 shots hit (55%), 2 kills`. It is null until a round of theirs has come
down. One frame is enough, so it survives a reload and a restart of the server.

It says no more than the pilot's notices did. `Hit.` and `Target destroyed.` are told whether or not the
sensors hold the target, but whose side it is on is not. So a round on the pilot's own side is left out
only while their own platform reads that contact as friendly. On any other target it counts, since a count
that stood still after `Hit.` would give the friend away.

The frame also says what the world knows beside it. Every frame has it, whatever asked for it: the push, the
answer to a `PanelSubscribe`, `VIEW`, and a read order such as `SCAN` or `STATUS`.

| Key | Meaning |
| --- | --- |
| `time_left_ms` | How long the match still has. Left out in an open field, which has no end |
| `objective.hold_s` | In a hold: the whole seconds for which the square has to be held, as `SIM MODE` prints them. The square is `2 * radius_cells + 1` cells wide |
| `leads` | In the simulator center: whether the pilot leads their side, so whether `SIM CONCEDE` takes it from them. It is there for every pilot with a slot, also in a detachment and in a wreck, and left out elsewhere |
| `command` | In the center: whom `ORDER` takes an order for now, or left out for nobody. `{ "squads": [{ "id": "red-1", "units": ["RD", "RT"] }], "wingman": null }` for who leads and has machines, `{ "squads": [], "wingman": "RB" }` for a pilot beside whom a machine flies. In a detachment it is left out: `detachment` has the prefills there |
| `ship_sim` | Aboard a ship: the simulator bay, its drill and the voyage |
| `ship_sim.others` | Whether another person sits in a pod of this bay now. With the last one who leaves the match ends |

`t_ms`, `age_ms` and `ready_in_ms` are of the moment when the arena made the frame. A read order sends the same
frame again, so a client counts them from the time when it first saw that `t_ms`, and not from each arrival.
The samples are `cockpit_hold.json` and `cockpit_detachment.json` in `web/src/lib/fixtures/cockpit/`.

**After a match**, `arena.replay` has the whole count, wherever the playback stands and even when shots or
keyframes were cut from the replay. Every round on one's own side is left out here.

| Key | Value |
| --- | --- |
| `score` | `[shots, hits, kills]` of each unit, in the order of `roster` |
| `score_text.units` | The same in words, a line for each unit |
| `score_text.red`, `score_text.blue` | The score of each side, such as `Red: 6/11 shots hit (54%), 2 kills` |
| `score_text.best`, `best_unit` | The unit with the best score, in words and as an index of `roster`. Three points for a kill and one for a hit. Null when nobody hit anything |
| `score_text.report` | A report of the match to copy |

A match kept from before the score has none in the store. The server then counts the rows that it kept, so
a client gets the same keys. If shots had been cut from that replay, they are missing from its score.
So is what a lost page of the tape held (`cut` has `page`).

The sample is `web/src/lib/fixtures/replay/replay_score.json`. Its rows do not add up to its score, so a
client that counts for itself fails the test. All three clients are held to it.

## The bridge in space.cockpit

`space.cockpit` goes to everybody aboard a ship: at once when one of these keys changes, once a second
while she is in a bubble, in free flight or at a cluster, every five seconds on a passage, when a held
link is attached again after a restart, and as the answer to a `PanelSubscribe`. It is always a whole
keyframe, so a client forgets what the frame before it said. A reader who is aboard no ship gets `{ "active": false }`, and so does one
aboard a ship that has neither a berth nor a passage. No line of text is needed for any of these keys,
and none should set them.

| Key | Meaning |
| --- | --- |
| `mode` | What the ship is doing: `docked` (also on a pad), `passage` (to a port), `free_flight`, `cluster`, `bubble`, or `adrift` for a wreck whose passage failed |
| `speed_mps` | Her speed, m/s. On a passage it is her speed along the leg, by the law that gives the time of arrival: it grows until the middle of the leg and falls after it. It is 0 for a wreck, on a leg to a place on the same body, and when staff sent or diverted her, because then she flies no plan |
| `thrust_permille` | The throttle of the main drive. On a passage it is the one that the plan is flown at |
| `bridge` | The reader's own bridge, or null for a person who holds no station |
| `bridge.seat` | Their station, by the word that `+helm/station` takes |
| `bridge.assigned` | `false` for a captain who has the command only because nobody else holds it. `+helm/station off` then has nothing to vacate |
| `bridge.guidance` | The guidance mode, by the word that `+helm/guidance` takes, in free flight and in a bubble. `manual` when only the crew steers her. Null elsewhere, where no mode is taken |
| `bridge.can_intercept`, `bridge.can_match` | Whether `+helm/guidance intercept` and `+helm/guidance match` work for the reader now. In a bubble they steer against the lock |
| `bridge.intercept_blocked_text`, `bridge.match_blocked_text` | The line with which the command would refuse, or null when it would not |
| `bridge.autopilot` | The name of the place where the ship flies by herself: the port of a passage, or the cluster or body of a free flight. Null when only the crew flies her |
| `thrust_permille` | The thrust she makes now. In free flight it is the throttle that her pilot has set, which holds until it is changed, or the part of her drive that a timed burn takes |
| `tow` | The derelict on the tow line: `{ "hull_id": "#42", "name": "Drifter", "contact_id": "picket.14.1" }`, or null |
| `tow.contact_id` | Her `id` among the `contacts` of this frame and of `space.holotank`, which is another word than `hull_id`. Null when no contact is hers, as out of a bubble |
| `clamp` | The derelict in the collar, in the same form. `+helm/tow` takes no other, and it stays while she is on the line |
| `goes_on_in_s` | The real seconds until the voyage goes on, while it waits beside a disabled ship after an encounter: 30 to 1. Null when nothing waits, and while `hold` is there |
| `hold` | What keeps the ship beside a disabled one, an approach or a collar: `{ "id": "raider.14.1", "flies": true, "left_s": 42 }`, or null |
| `hold.id` | The disabled ship, by its `id` among the `contacts`. Null when her sensors do not hold it |
| `hold.flies` | Whether the approach flies the ship. An order of thrust ends that, `+helm/thrust 0` too, and so does a hostile ship or its fire that her sensors hold. The hold runs on |
| `hold.left_s` | The real seconds until the hold ends by itself. Each `+helm/approach` sets 60. Null when it has no end by itself |
| `picket` | Customs at Kirkwood, always an object: `{ "hailed": true, "pending": null, "by": "customs.14.1", "under_mps": 10, "run_past_m": 35000 }` |
| `picket.hailed` | Whether a picket holds her now, neither cleared nor run |
| `picket.pending` | The order of hers that customs has yet to record, `submit` or `run`, or null |
| `picket.by` | The corvette that hails, by its `id` among the `contacts`. Null when her sensors do not hold it, and when nobody hails |
| `picket.under_mps`, `picket.run_past_m` | The speed against the corvette under which customs inspects, m/s, and the distance from it past which she has run, m. They are there at all times |
| `interdictor` | The hail of an interdictor, where no customs picket is: `{ "id": "picket.14.1", "state": "hails", "under_mps": 10 }`. Null when her sensors do not hold it, and when it is disabled |
| `interdictor.state` | `hails`, `let_go`, or `again` when it has let her go once and she took up the fight again |

**What these keys do not say.** The wait begins by what her own sensors hold: a disabled ship, and no hostile ship
and no shot. Somebody may be there in the dark. The seconds, the hold, the row of `+helm/resume` and its answers are
then the same as with nobody there, and after the last second the encounter stays open. So a client says nothing of
the voyage while `goes_on_in_s` is null, and never that somebody is there or that an approach waits. A key that is
missing is an older server, and null is an answer. Between two frames a client may count the seconds down itself.

`voyage_waits.json` beside those samples holds the sentences of our clients, and `bridge_keys.json` what `hold.flies`
and a hail change for the keys W, S and H. `H` without a lock sends `+tac/lock` with the id of the ship that hails, and
then `+helm/guidance match`. `can_match` in that frame is no answer to the second line, since the frame has no lock yet.

The samples are `space_cockpit_waiting.json`, `space_cockpit_approach.json` and `space_cockpit_customs.json` in
`web/src/lib/fixtures/space/`.

A person with no station is told what the ship does and what she tows, as the room tells them. The guidance mode
and the autopilot are the crew's, as in `+helm/status`.

A person commands one ship of all that they may fly. So a frame goes also to the crew of another ship, when a
charter, a title or a passage gives a person aboard her the command, or takes it.

One change waits for the next frame: the right to fly a ship comes or goes because a grant is given or taken back,
or because an assignment to her reaches its end. It can change who has the command of that ship, or of another ship
that the person is aboard.

### What the reader may order

`orders` has a row for each order that makes sense for the reader in this `mode`. An order with no row makes
none, so a client offers no control for it.

| Key | Meaning |
| --- | --- |
| `orders[].order` | The line that gives the order, up to what the player picks. `+helm/heading` stands for `+helm/heading 90`, and `+helm/thrust 0` is the whole line |
| `orders[].can_give` | The answer of the command's own check, for the reader and now. Null when this frame cannot say |
| `orders[].refusal` | Only when `can_give` is false: the place, from 0, of the reason in `order_refusals` |
| `order_refusals` | The lines with which the commands would refuse. Each is there once, however many rows point to it |

| When | Rows |
| --- | --- |
| Always | `+helm/station`. A person with no station gives no other order, and has no other row |
| Not `adrift` | `+helm/emcon` |
| `passage` | `+helm/decouple`, `+helm/dock` |
| `free_flight` | `+helm/heading`, `+helm/roll`, `+helm/guidance`, `+helm/thrust`, `+helm/thrust 0`, `+helm/burn`, `+helm/autopilot`, `+helm/dock`, `+tac/hail` |
| `cluster` | `+helm/autopilot`, `+helm/approach`, `+helm/match`, `+tac/hail`, `+mine/ping`, `+mine/stake`, `+mine/contest`, `+mine/laser`, `+mine/drones` |
| `bubble` | `+helm/heading`, `+helm/roll`, `+helm/thrust`, `+helm/thrust 0`, `+helm/repair`, `+helm/coolant`, `+tac/scan`, `+tac/lock`, `+tac/hail`, `+tac/beam`, `+tac/torp`, `+tac/railgun`, `+tac/pdc`, `+tac/decoy` |
| `bubble`, with a lock | `+tac/lock off` |
| `bubble`, with `picket.hailed` | `+helm/submit`, `+helm/run` |
| A derelict is in `contacts` | `+helm/approach derelict`, `+helm/dock derelict`, `+helm/tow` |
| A wait runs (`goes_on_in_s`), or `hold` is there | `+helm/resume` |
| A docking session is open | `+helm/dock abort` |
| `tow` or `clamp` is set | `+helm/tow release`, and `+helm/tow` until the derelict is on the line |

**A row does not judge what the player still has to pick.** The command judges the port, the rock, the contact
and the number, with what they cost, when the line is sent. So a line can be refused although its row says yes:

- `+helm/dock` does not say how near the port is.
- `+helm/autopilot`, `+helm/burn` and, in free flight, `+helm/thrust` do not say whether the tank and the locker
  are enough for the way that is picked.
- A command that puts something on record can ask for a moment while an earlier one is still on its way.

**Some rows are about one thing:**

- `+tac/beam`, `+tac/torp` and `+tac/railgun` are about the lock. They say no while no mount can fire at it, and
  the reason counts the seconds.
- In a bubble `+helm/thrust` is about a burn without `force`.
- `+helm/approach derelict` and `+helm/dock derelict` are about one ship: the lock when that is a derelict, else the
  nearest derelict in `contacts`. With an id the commands take the ship that is named. The rows judge only the ships and shots that her sensors hold. The command can still answer that the bubble is not secure, that
  ordnance is in flight, or that another ship has the derelict by clamp or tow, although the row says yes.
- `+helm/resume` is refused by what is her own alone: an open docking, or a derelict in the collar with no line on it.
  It never says that an encounter goes on.
- `+mine/laser` and `+mine/drones` are about the rock that she is matched to, and one drone. They say no when
  nothing is left in it, and yes when one family of its ore is. A line without a family asks for the main one, so it
  can still be refused. Whether the hold has room and the rock has ore is read only in a frame that the server sends
  by itself. In an answer to a `PanelSubscribe`, `can_give` is null when all but that is right. The next frame, a
  second later, says it.
- `+helm/match` says no while drones are out. The command would still take the rock that she is matched to.

**These orders have their answer elsewhere,** and so no row:

| Order | The answer |
| --- | --- |
| `+helm/guidance intercept`, `+helm/guidance match` in a bubble | `bridge.can_intercept`, `bridge.can_match` |
| `+helm/station off` | `bridge.assigned` |
| `+helm/dock tape`, and the single pulses of `+helm/dock` | The row of `+helm/dock abort` |
| `+ship/undock`, `+ship/order` | `can_undock` and `can_order` in [`port.fleet`](#a-ship-and-her-crew) |

`+helm/status`, `+tac/status` and `+mine/status` only read, and have no row either.

### The shots of a fight

`combat` is a list of what the crew was told of the last shots, oldest first. It holds up to 12 rows, and is empty
outside a bubble. Each crew gets only what the sensors of their own ship held when it happened, as in `contacts`.
Everybody aboard also reads each row once as a line of text, `[COMBAT]` and the row's own `text`. A client that
shows the rows need not read the lines.

| Key | Meaning |
| --- | --- |
| `seq` | The number of the row. It only grows for a ship, also over her fights. A client keeps the last number for each `callsign` and takes the rows above it, so it counts each once whatever frames it lost. The rows of its first frame may be old |
| `kind` | `launch`, `hit`, `intercept` (a torpedo was stopped) or `disabled`. A laser has no launch: its shot lands at once, so a client counts its hit as a shot too |
| `arm` | `torpedo`, `laser` or `railgun`. Null when the crew sees only that a ship was hit |
| `count` | The torpedoes of a salvo, or the shots that landed together |
| `shooter`, `target` | `{ "id": "raider.14.2", "name": "Raider", "you": false }`, or null when the crew does not hold that ship. `id` is her id among the `contacts`, and `you` is true for the crew's own ship |
| `section` | `hull`, `hold` or `drive`: where the crew's own ship was hit. Null for a hit on any other ship |
| `stopped_by` | `laser`, `point_defense` or `decoy`, when the crew's own ship stopped the torpedo. Null otherwise |
| `text` | The row in words |

No sensor holds a railgun round in flight. So only the crew that fired one is told of the launch, and the crew that is
hit is not told who fired. No row says that a round missed.

Samples of whole frames are in `web/src/lib/fixtures/space/`: `space_cockpit.json` in a bubble, and
`space_cluster_cockpit.json` at a cluster.
