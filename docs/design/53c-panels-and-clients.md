# 53c. Panels and clients — what the five port feeds still need, and how the clients move onto them

**Draft 0.3, 2026-12-23, docs only.** Follows Q-53-1, Q-53-2, Q-53-8, Q-53-9, Q-53-10 and Q-53-26 of
[doc 53](53-clients-and-studio-retrospective.md), and cuts its units CL.7 and CL.9 into pieces. Its nine questions,
Q-53-30 to Q-53-38, are ruled (§6). By Q-53-34 the small desks move in this round too, so that at the end no desk on
any client reads printed text (CL.42 to CL.62).

Read at `e93adf7f1`. `port.operations` and `port.network` were read at `70769acb8` (branch
`claude/w2-feeds-fleet`), where they are still being mended, so line numbers for those two feeds are from there.
Line numbers will drift. The plan itself was made without building or running anything. **CL.30 (§5.3), CL.34 (§5.7), CL.54 (§5.16) and CL.55 (§5.17) are built.**
**The small desks were read later, at `8341ef88d`,** so the line numbers in the units CL.42 to CL.62 and in rows 71 to 92
of the map are from there.

**Short names used below:**
- `T/` is `crates/tacsim/src/`.
- `E:` is `web/src/lib/tacsim/economy.ts`, and `U:` is
  `unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyParsers.cs`. A number after them is a line.
- A **desk** is one card or tab that a player works at. A **parser** reads the server's printed text.
- A **gate** is a flag such as `can_cancel` with the reason beside it, such as `cancel_blocked_text`.
- B-numbers point into [doc 53a](53a-review-findings-2026-12-21.md).

## 0. In brief

**Are the five the right panels? Yes. Keep all five, and do not split, merge, drop or rename one.** They are
right, but they are not the whole set. None of the six desks that Q-53-2 puts in order can move whole today.

| Feed | Right? | What it serves | What it still needs |
|---|---|---|---|
| `port.fleet` (#2367) | yes | the ship, her sailing plan, the people aboard | gates for each step, what is due next, captives; who may use a hull or a rig |
| `port.industry` (#2365) | yes | the Works & Yard tab | the bay's condition, quote and gates; the core shop |
| `port.operations` (#2368) | yes | rigs, claims, salvage, the field, licenses | its first gates: it has none; two lists moved or renamed; a ticket's whole thread |
| `port.finance` (#2366) | yes | history, debts, the Co-op's money, the treasury | own listings and orders, approvals, holds; assets and vaults; six open faults mended |
| `port.network` (#2370) | yes | factions, territory, the relay board, orders | the people and the receipts of a faction's dossier, and three small fields; the relay foundry, the relief cruiser and the Isidis operation. It serves none of the six ruled desks |

1. **A client asks by section, and only the sections it names are built.** So a feed is a folder. Splitting or
   merging folders saves no request and no code.
2. **Four things are missing beside the five.** Three are feeds: `port.jobs`, because no feed has the job board;
   `party`, because no feed has the party; and `port.passage`, a query that works out a voyage before it is
   filed. The fourth is one signal, `panel.changed`, that says "ask again" (§4). **The small desks need four more
   feeds:** `home`, `atlas.travel`, `campaign` and `build`. Each stands in the crate that owns its records (§3.14 to
   §3.17), because tacsim has no edge to three of those crates, and the fourth is below it.
3. **Change the wire first (§3.1).** No client reads the five yet, so names and homes are free to change. After
   the first client, each change costs three clients.
4. **What can move early:** the exchange board, price history, the credit line, the hold gauges and the proving
   bench. Intel notes and contacts need no new field either. Factions, territory, tickets and the scene wait for a
   few fields (CL.29).
5. **What the clients hold today:** 41 desk parsers on the web and 41 in Unity, about 480 patterns on each, and
   28 to 37 commands that go out when a player only opens a window (§1.1).
6. **The order.** The wire, the cost of a pull and one request layer on each client come first. Then the ruled
   order: sailing plan, bay, works and yard, jobs, party and field, treasury. A second chain for the World and
   Squad windows runs beside it. The small desks go to the ends of the two chains, and CL.41 comes last (§7.2).
7. **The first five questions are ruled** (§6): which desks get no feed, what happens to the two sortie desks, whether an open
   field is public, whether another port's job board may be read, and how far this round goes.
8. **So are the four about the small desks.** Three desks with nothing behind them go (Q-53-35: CL.55b, CL.57b). A
   captain may commit their ship to an operation that they declared (Q-53-36: CL.45). The cargo of a lost ship comes
   in only at the port where the player stands, and never under a Co-op charter (Q-53-37: CL.48a, CL.54a). The asset
   card keeps Assign, Unassign and Deposit (Q-53-38: CL.48b, CL.54b).

## 1. How it is today

**Since CL.41 (2026-12-24) no desk on any client reads printed text.** What §1.1 describes is how it was before. Every
line of the server is in the log, no window sends a command when it opens, and a batch goes by the sections of its acts.
No client reads a line for a value or for a button since CL.10b, and a test keeps it so
(`client-text-readers.toml`).

### 1.1 What each client does with text

| | Web | Unity | Terminal |
|---|---:|---:|---:|
| Desk parsers | 41 (32 in `E:`, 9 for the World and Squad windows) | 41 (32 and 9, the twins of the web's) | 3 that take a value; 11 panes and one log show raw text |
| Patterns in those files | 474 | 487 | none: plain string tests |
| Commands sent when a player only opens a window or a tab | 35 | 37 | 28 |
| Rows on the list of commands that are hidden from the log | 144 (`chatOffers.ts:350-500`) | 150 (`TacSimUiCommandSanitizer.cs:39`) | 80 (`chat_offers.rs:716`, `:781`) |
| Readers that look at every line, whoever caused it | 29 | 76 | 21 |
| Decoders of the five port feeds | 0 | 0 | 0 |

**How it was counted.** Parsers, patterns, commands and rows were counted in the source. The readers of every line
come from an inventory of each client. The Unity one lists each pattern by itself, so its 76 does not compare with
the web's 29. Feeds that a client reads as data, `port.trade` first, are not counted.

**What holds the text together on the web:**
- A table ties 42 parser families to the commands that may feed them
  (`web/src/lib/stores/tacsim.svelte.ts:337`). A family listens for 6 seconds after its command.
- A dispatcher waits for "Queued." and "Done." to pace a batch (`E:6815`).
- A guard holds every hidden command back while a void offer is open (`game.svelte.ts:3764`).

Unity has a twin of each. The terminal hides replies for 2.2 seconds. All of it goes with the last desk (CL.41).

### 1.2 How a frame reaches a client

| Fact | Where | What follows |
|---|---|---|
| A query touches neither the idle time nor a void offer | `crates/mush-core/src/engine.rs:4957` (`handle_query`); `:4006` is the only production call of `session_input` | Q-53-9 is already true of every feed |
| A query sent after a command is answered after it | the same | "Act, then ask" shows the result, unless the act ends in a later tick |
| No port feed is ever pushed, and no frame says that something changed | `T/port_feed_wire.rs` | a client cannot know that it is out of date (§4) |
| A request that names no section gets all of them | `T/port_feed_wire.rs`, `Sections::asks` | each new section makes every careless request dearer |
| Panel requests share one allowance with typed lines: 10 a second, 30 at once | `crates/mush-session/src/manager.rs:75-76`, `:1433` | an open desk can use up the player's own commands |
| A throttled request is refused with a line on the web and in Unity, and dropped in the terminal | `crates/mush-gateway/src/web_bridge.rs:938`; `bridge_common.rs:1771` | every client needs a timeout |
| Unity and the terminal drop the request's id and keep one frame for each feed name | `MushWsClient.cs:777`; `crates/mush-net-ssh/src/tui/panels.rs:749` | two windows that ask for different sections empty each other |
| The web files a feed it has no case for under `tacsim.content`, and a refusal vanishes | `game.svelte.ts:389-396` | the port feeds need a case of their own |
| The terminal keeps 32 feed names, and more than 32 are registered | `panels.rs:27` | a new feed can be dropped without a word |
| The parameters take 256 bytes at most | `T/client_sync.rs:1737` | a draft of 16 orders does not fit in a query |
| The cost of a pull grows with the age of the world (B-555, open) | `T/port/coop.rs:610`; `T/store.rs:865` | no client may refresh by itself before it is mended |

**Most of a frame almost never changes.** In the sample files the recipes are 28.6 of the 31.8 KB of
`port.industry`. Price history and order book are 23 of the 25.8 KB of `port.finance`. The daily bulletin is 20 of
the 29 KB of `port.trade`.

### 1.3 Faults found on the way

Each is mended when its desk moves, or before. A search of doc 53a found none of them there, except that B-270
touches the third and B-535 the seventh.

| Fault | Where | Goes with |
|---|---|---|
| **My Crew has never worked, on any client.** All three send `+sortie/contract` with nothing after it. The server wants a person's number and refuses | `TacsimPortModals.svelte:5710`; `TacSimEconomyPanels.cs:6186`; `port_walk.rs:863`; `T/detachment/crew/commands.rs:31` | CL.24, CL.37 |
| **"File Sailing Plan" files nothing.** It sends `+ship/plan`, which works out a passage and ends with "Nothing was written." | `TacsimPortModals.svelte:15602`; `T/port/voyage.rs:2354` | CL.34, built |
| **No button can attest a contract's first condition.** The server counts from 0, and the clients refuse 0. B-270 calls number 1 the first; it is the second | `E:7656`; `crates/mush-economy/src/contract_live.rs:3149` | CL.28c, CL.39 |
| **An approver signs blind.** The request keeps only a hash of the plan, so no command can show the amount or who is paid | `ApprovalRequest` in `crates/mush-economy/src/record.rs` | CL.28c |
| **Release is offered on contract escrow,** which nobody can release by hand | `E:7859`; `crates/mush-economy/src/commands.rs:4798` | CL.28c, CL.39 |
| **A charge that repeats carries the reason "You owe no debt #51"** beside its amount | `port_finance.json:754`; `T/surface/retrieval.rs:1418` | CL.28a |
| **`+market/history market=` still gives another port's prices.** `+market/depth` no longer does. Q-53-10 already rules this, so it is closed in the command | `crates/mush-market/src/history.rs:279` | CL.28a |
| **The terminal calls any fuel above zero enough** for a voyage, a client rule against Q-53-1 | `port_walk.rs:2330` | CL.34, built |

**The small desks have faults of their own.** Their surveys found these, and none of them is in doc 53a:

| Fault | Where | Goes with |
|---|---|---|
| **`@vault/close` does not see goods.** A full locker or a ship's hold counts as empty. Two presses close it, then nothing in it can be moved or sold, and only staff can open it again | `vault_close:4461` in `crates/mush-economy/src/commands.rs` | CL.48, as its first pull request, before CL.28c |
| **`@op/join` refuses every player's ship.** It asks who controls the object, and a ship belongs to the owner of the content | `may_commit_unit:139` in `crates/mush-campaign/src/commands.rs`; `T/port/hull.rs:12` | Q-53-36, the pull request after CL.45b (§3.16) |
| **To activate an operation reserves money that nothing names,** neither the second press nor any command (against Q-53-7) | `render:181` in `crates/mush-campaign/src/render.rs` | CL.45a, CL.55a, built |
| Unity writes DECLARED on every operation in the list, also on one that is running or over | the reader, which is gone | CL.55a, built |
| A taken seat shows Activate to everybody to whom it was offered. After a restart of the server even the one who took it is refused, and each press pages staff | `seat_list:373`, `seat_activate:551` in `crates/mush-campaign/src/seatcmd.rs` | CL.45b, CL.58 |
| Decline writes nothing, so the seat is back on the list with the next answer | `seat_decline:528`, the same file | CL.58 |
| By a bare name, a guest can be let in or sent away only when they stand in the same room. Else the answer is "No such player." By `#123` or `*name` it works from anywhere | `cmd_guest:2195` in `crates/mush-housing/src/commands.rs`; `match_object:35` in `crates/mush-core/src/matchit.rs` | CL.43 |
| Every normal home shows a "Notice", which is only the line about its funding. A home under review reads "You have no home" | `quartersAndRelay.ts:330`; `TacsimSquadModal.svelte:629` | CL.56 |
| A passenger on the tour bus gets "Turn Back / Stop", and the server always refuses it | `TacsimSquadModal.svelte:1022`; `TacSimSocialAndMailModal.cs:2263` | CL.57a |
| The relay card says "0 of 0" to everybody who is no official. The server told them no count | `TacsimSquadModal.svelte:930`; `TacSimSocialAndMailModal.cs:2511` | CL.59 |
| A decided Isidis operation stays "Active" on the web and "LIVE OPERATION" in Unity, for months | the two readers, which are gone | CL.60, built |
| The minutes left of a voyage are 24 times too many: the card adds IC seconds and calls them real | the two cards, which are gone | CL.53, built |
| A dash inside a question of the building agent makes the desk take it as answered. In Unity the player can then not answer it | the two readers, which are gone | CL.61, built |
| Why a proposal failed, how many requests are left and what a review said show neither on the web nor in Unity | the same two | CL.61, built |
| For 4 seconds after a letter is opened, Unity writes every line of the game into the letter | `TacSimSocialAndMailModal.cs:735`, `:2014` | CL.62, mended |

## 2. The desks

### 2.1 How to read the map

Each row is one desk. The three client columns name what reads its text today. A dash means nothing does. "raw"
means that the terminal shows the reply and takes no value from it. A row whose last column says "built" has moved: no
client reads its text any more.

| Verdict | Meaning |
|---|---|
| **ready** | every value is in a feed now |
| **fields** | the section exists and lacks fields or gates |
| **section** | the feed is right and needs a new section |
| **feed** | needs a feed that does not exist |
| **text** | only read by people: the window shows the server's words, and the parser goes |
| **delete** | the window and its parser go, and the typed command stays. The system is off or empty, or another desk does the same (Q-53-30, Q-53-31). Three small desks go by Q-53-35 |
| **later** | another unit of doc 53 |

### 2.2 The map

| # | Desk | Web | Unity | Terminal | Served by | Verdict | Moves in |
|---|---|---|---|---|---|---|---|
| | **Sailing** | | | | | | |
| 1 | Filed sailing plan | — | — | — | `port.fleet` `hulls` | fields | CL.33, built |
| 2 | Choosing a passage | — | — | — | `port.passage` | feed | CL.34, built |
| 3 | Voyage strip: cleared, held, under way, docked, stopped | — | — | — | `port.trade` `ship`, with the hint | fields | CL.32, built |
| 4 | Ship status and her posture | — | — | — | `port.fleet` `hulls` | fields | where she is: CL.32, built. Her posture: CL.38b, built |
| 5 | Hold, tank and stores | — | — | — | `port.trade` `ship.stowage` | ready | CL.31, built |
| 6 | Berths, and what is owed for them | — | — | — | `port.trade` `berth`; `port.fleet` `hulls` | fields | CL.31, built. What an organization's ship owes waits for CL.21 |
| 7 | Hard dock and tow of a derelict | `tacsim.svelte.ts:327-331` | `TacSimMissionOverlays.cs:978-1067` | — | `space.docking`, `space.cockpit` | later | CL.8 |
| | **Bay** | | | | | | |
| 8 | Bay report | — | — | — | `port.industry` `bay` | fields | CL.35, built |
| 9 | Bay work: quote, order, cancel | — | — | — | `port.industry` `bay` | fields | CL.35, built |
| 10 | Strip, fit, scrap, stow, return the bale | — | — | — | `port.industry` `bay` | fields | CL.35, built |
| 11 | Dray refit | — | — | — | `port.fleet` `hulls` | fields | CL.35b, built. In the terminal `+coop/refit` is typed |
| | **Works and yard** | | | | | | |
| 12 | The fronts, recipes and quotes | — | — | — | `port.industry` `facilities`, `recipes` | fields | CL.36, built |
| 13 | My orders | — | — | — | `port.industry` `orders` | fields | CL.36, built |
| 14 | Core shop | — | — | — | `port.industry` `core_shop` | section | CL.36, built |
| 15 | End-user register | — | — | — | `port.operations` `end_user` | section | CL.36, built in the trade window and in the World window |
| 16 | Ship mind berth | `E:9390` | `U:8220` | — | `port.fleet` `hulls` | fields | CL.36b, built |
| 17 | Raw mind exchange, now the Market screen alone | — | — | — | `mind.market`, `mind.holdings`, the typed mind requests | fields | CL.36, built |
| 18 | Raw mind drafts, now the Mind Workshop alone | — | — | — | the typed mind requests | fields | CL.36, built |
| 19 | Proving bench | — | — | — | `mind.bulk` | ready | CL.31, built |
| 20 | Facilities and bare work orders | `E:8767` | `U:7656` | raw | nothing: `+works` does it with more checks | deleted | CL.30 |
| 21 | Ore deposits and the extraction license | `E:9120` | `U:8015` | — | nothing | deleted | CL.30 |
| 22 | Vendor list. The sale of one object to a vendor is row 79 | `E:3855` | `U:660` | — | nothing | deleted | CL.30 |
| | **Jobs and crew** | | | | | | |
| 23 | Job board, with its ranking and load sums | — | — | — | `port.jobs` `board` | feed | CL.37, built |
| 24 | My hauls, escorts, surveys and retrievals | — | — | — | `port.jobs` `work` | feed | CL.37, built |
| 25 | Crew for hire | — | — | — | `port.jobs` `crew_for_hire` | feed | CL.37, built |
| 26 | My crew and payroll | — | — | — | `port.jobs` `crew` | feed | CL.37, built |
| 27 | Passengers | — | — | — | `port.fleet` `passengers` | fields | CL.37, built |
| 28 | Salvage claims | — | — | — | `port.operations` `salvage` | fields | CL.37, built |
| 29 | Restored hulls for sale | — | — | — | `port.operations` `used_hulls` | section | CL.37, built |
| 30 | Sorties, two desks that read the same lines | `E:5918`, `:11534` | `U:4659`, `:10048` | — | nothing yet | deleted | CL.30 |
| | **Party and field** | | | | | | |
| 31 | Party | — | — | — | `party` | feed | CL.38a, built |
| 32 | Field, marks and the void offer | — | — | — | `port.operations` `active_fields`, `open_fields` | fields | CL.38a, built |
| 33 | Rigs | — | — | — | `port.operations` `rigs` | fields | CL.38a, built |
| 34 | Billets and station handoff | `E:11485` | `U:9927` | — | `port.operations` `stations` | section | CL.38a, built |
| 35 | A rig's posture, cab and loans | — | — | — | `port.operations` `rigs` | fields | CL.38b, built |
| 36 | Captives aboard | — | — | — | `port.fleet` `captives` | section | CL.38b, built |
| 37 | Pilot condition | — | — | — | `port.fleet` `crew_status` | fields | CL.38b, built |
| 38 | Mining claims and a site's registry | — | — | — | `port.operations` `claims` | fields | CL.38b, built |
| 39 | Words inside the quarry's frames | — | — | — | `site.map`, `body.ground` | fields | CL.38b, built |
| | **Money** | | | | | | |
| 40 | Exchange board, and one listing | — | — | — | `port.trade` `listings` | ready | CL.31, built |
| 41 | My orders on the exchange: open, paid, settled | — | — | — | `port.trade` `open_quotes` has the open ones; `port.finance` `my_orders` | section | CL.31, built |
| 42 | My listings and bids | — | — | — | `port.finance` `my_listings` | section | CL.31, built |
| 43 | Price history | — | — | — | `port.finance` `market_history` | ready | CL.31, built |
| 44 | Public depth | — | — | — | `port.finance` `order_depth` | fields | CL.31, built |
| 45 | Debts and fines | — | — | — | `port.finance` `obligations` | fields | CL.31, built |
| 46 | Credit line | — | — | — | `port.finance` `credit` | ready | CL.31, built |
| 47 | Lots of a vault | — | — | — | `port.finance` `lots` | section | CL.39, built |
| 48 | Co-op statement, buyout and release | — | — | — | `port.finance` `coop` | fields | CL.39, built |
| 49 | Enrolling in the Co-op | — | — | — | `port.finance` `coop_offer` | section | CL.39, built |
| 50 | Prospecting license | — | — | — | `port.operations` `license` | fields | CL.39, built |
| 51 | Treasury: accounts, approvals, holds | — | — | — | `port.finance` `accounts`, `approvals`, `holds` | section | CL.39, built |
| 52 | Treasury: obligations and contracts | — | — | — | `port.finance` `obligations`, `contracts` | fields | CL.39, built. The fines of the World window, from the same `obligations`: CL.40a, built |
| | **The World and Squad windows** | | | | | | |
| 54 | Factions, the dossier of one, and standing with its receipts | — | — | — | `port.network` `factions`, `my_memberships`, `stances`, `regions` | ready | CL.40a, built |
| 55 | Territory, with each region's place on the map | — | — | — | `port.network` `regions` | ready | CL.40a, built |
| 56 | Relay board | — | — | — | `port.network` `relays` | ready | CL.40a, built |
| 57 | Orders and reports | — | — | — | `port.network` `envelopes` | ready | CL.40a, built |
| 58 | Support tickets, with the thread of one | — | — | — | `port.operations` `tickets` | ready | CL.40a, built |
| 59 | Scene and time stop | — | — | — | `scenes` | ready | CL.40a, built |
| 60 | Intel notes | — | — | — | `intel` | ready | CL.40a, built |
| 61 | Sensor contact ledger | — | — | — | `tactics.contacts` | ready | CL.40a, built |
| 62 | Reading matter: clocks, chronicle, recap, relationship, lore, legal record, relay receipts, black box. Also notes and law receipts, which have buttons on their rows (§5.3) | the World and Squad readers | their twins | raw | the reply itself; for the last two `port.operations` `notes` and `port.network` `law_receipts` | text, done; the last two ready | CL.30; notes and law receipts: CL.40b, built |
| 63 | Corridor atlas, world clock, rules packs, teaching library | `E:10379`, `:12154` | `U:9087`, `:10592` | — | the reply itself | text, done | CL.30 |
| 65 | Loaners after a loss | `E:12667` | `U:11031` | — | nothing: switched off (`deploy/instance/mushd.toml.tmpl:289`) | deleted | CL.30 |
| | **The small desks (Q-53-34)** | | | | | | |
| 71 | Home and guests | — | — | — | `home` `homes`, `guest_of` | feed | CL.56, built |
| 72 | One's journey: by road, aboard a vehicle or a ship | — | — | — | `atlas.travel` `journey` | feed | CL.57a, built |
| 73 | The roads out of here, and setting out on one | — | — | — | nothing: no pack has a road that a player can take | deleted (Q-53-35) | CL.57b, built |
| 74 | Stakeout and interception | — | — | — | `atlas.travel` `watch` | feed | CL.57a, built |
| 75 | Seats of an operation, offered and driven | — | — | — | `campaign` `seats` | feed | CL.58, built |
| 76 | Muster and roster lock | — | — | — | `campaign` `muster`, with `operations` to choose from | feed | CL.58, built |
| 77 | Declared operations | — | — | — | `campaign` `operations` | feed | CL.55a, built |
| 78 | Order of battle | `economyLines.ts:3198-3203` | `U:11435-11444` | — | nothing: no pack authors a kind of formation, so nobody can make one, staff included | delete (Q-53-35) | CL.55b |
| 79 | Sale of one object to a vendor | `economyLines.ts:2370` | `U:8977` | — | nothing: the server refuses it to everybody | delete (Q-53-35) | CL.55b |
| 80 | The Isidis operation | — | — | — | `port.network` `isidis_operation` | section | CL.60, built |
| 81 | Relay foundry | — | — | — | `port.network` `relay_foundry` | section | CL.59, built |
| 82 | The relief cruiser's program (`+relayfleet`) | — | — | — | `port.network` `relay_fleet` | section | CL.59, built |
| 83 | Assets | — | — | — | `port.finance` `assets` | section | CL.54b, built |
| 84 | Vaults, with those of a lost ship | — | — | — | `port.finance` `vaults`, `lots` | section | CL.54a, built |
| 85 | Unit grants | — | — | — | `port.fleet` `unit_grants` | section | CL.54b, built |
| 86 | Pool ledger and reservations of a vault | — | — | — | the reply itself | text | CL.54a, built |
| 87 | Carrier journeys | — | — | — | `port.fleet` `hulls` | fields | CL.53, built |
| 88 | Simulator history | — | — | — | `port.trade` `simulator_history` | section | CL.52, built |
| 89 | Site builder | — | — | — | `build` | feed | CL.61, built |
| 90 | A letter in Unity's mail reader. The web and the terminal show it in the log | — | — | — | `mail`, with `message_id` | fields | CL.62, built |

**Not desks.** These listen to every line.

| # | What | Web | Unity | Terminal | Replaced by | When |
|---|---|---|---|---|---|---|
| 67 | Pacing of a batch: "Queued.", "Done.", refusals | — | — | — | the section of the act, and its gate | CL.41, built |
| 68 | Chips for fares, hires, surveys, cores and quotes | — | — | — | `panel.offers`, and the rows that it points at | CL.10, built |
| 69 | The space log, the seat, helm guidance, orbital mining | `space-fire.ts:2541-2619`, `:5505` | `TacSimSpaceCombatTactics.cs` | `space_tactics.rs:1219` | rows in `space.cockpit` | CL.8, and CL.38b for the assay in Unity, built |
| 70 | Urgent-line tests that decide what the log shows | — | — | — | nothing: no reply is hidden, so none is needed | CL.41, built |
| 91 | The ways in to the World and the Squad window, and the terminal's panes of raw text | — | — | — | a strip that shows replies and takes nothing from them | CL.62, built |
| 92 | The log of the terminal's drawer | — | — | — | the same: it stays a log, and nothing reads it | CL.52, built |

**Rows 53, 64 and 66 are gone.** They stood for the small desks, which now have a row each.

### 2.3 Where the two opinions differ, and the side taken

Two readers judged the cut from the same desk maps, apart from each other. **They agree** that the five are right,
on the ruled order, on renaming `jobs` to `tickets`, on moving the open fields out of `salvage`, on `party` and
`port.passage` as new, and on building nothing for the desks marked "delete". They differ here:

| Point | One said | The other said | Taken here, and why |
|---|---|---|---|
| How a change is told | a delta on the feed that changed | a feed of its own, `port.changed` | **A feed of its own, but in `mush-core`, as `panel.changed`.** Unity answers most deltas by asking for the whole feed (`MushWsClient.cs:983`). The resume store keeps only the last of a marked keyframe, and never of a delta (`manager.rs:364`). tacsim has no edge to `mush-party`, so a signal of tacsim's own could not serve the party |
| Home of the job board and the crew | new sections in `port.operations` and `port.fleet` | a new feed, `port.jobs` | **`port.jobs`.** The board is public and belongs to a port. The other two feeds are mostly the reader's own business. One tab then asks one feed for its main lists, and nobody writes in a file that is still being mended |
| A request that names no section | clients should always name them | change the server: such a request gets the header alone | **Change the server, now.** It is the last cheap day for it |
| The recipes | clients ask for them once | a section of their own | **A section of their own.** 1 KB of status is then no longer tied to 28.6 KB |
| The party's frame | asked for, with a hint | pushed whole on each change | **Asked for, with a hint.** One mechanism for all panels |
| The terms of the Co-op | fields in `coop` | a section, `coop_offer` | **A section.** `coop` is null for somebody who never enrolled |
| Restored hulls for sale | `port.operations` | `port.finance` | **`port.operations`,** beside `salvage`. The command is `+salvage/forsale`, and the desk is one card |
| A passage with no destination named | one short row for each port | one destination for each request | **One for each request.** Thirteen plans in a frame is dear. A list can be added later without breaking anything |
| Public depth and debts | early, to fill the wait | with the treasury | **Early.** They sit on a tab that moves early, and they hold up no ruled desk |
| Sections for `port.trade` | now | later | **Now.** It is one optional parameter, and each pull carries 20 KB of bulletin |

## 3. What the server still has to add or change

Each unit names the fields, the function that knows the value today, the file that gets the field, and the test.
The number after a function's name is its line.

**Three rules for every unit:**
1. **A gate is the command's own function, never a copy.** Many checks still sit inside the act. They are split out
   first, in a pull request that changes no behavior, as `T/port/works.rs` already did with `order_gate:1523`,
   `check_deliver:1888`, `check_collect:2209` and `cancelable:2730`.
2. **A query holds a read context and no `Ctx`.** A function that takes `Ctx` only to read must first take
   `&impl Reads`. `read_held_in:2875` and `read_pool_in:2973` in `T/port_tick.rs` are the models.
3. **Every gate has a row in one table.** A test of the unit runs the command behind each gate in the same world and
   compares its refusal with the blocked text. The tables are `gate_table.rs`, `bay_gates.rs`,
   `operations_gates.rs` and `people_gates.rs` in `crates/tacsim/tests/support/`, those of `port_feed_gates_jobs.rs`,
   `port_feed_gates_finance.rs` and `port_feed_gates_ship.rs`, and `HELD_BY_A_TEST` in `port_feed_rules.rs`, all in
   `crates/tacsim/tests/domain_economy/`. The last one names the test of a gate that has one of its own, in any crate.
   `every_gate_of_a_sample_is_in_the_table` in `port_feed_rules.rs` reads them all: a `can_` or `may_` key in a sample
   file must be in exactly one of them.

Each unit also adds its rows to [the feed page](../interface/08-panel-feeds.md) and its objects to the sample files
in `web/src/lib/fixtures/port/`. `port_feed_samples_match_the_live_frames` holds the files to a live frame. Test
files named below exist already, unless the text says "new".

### 3.1 CL.17 — the wire, before any client reads it

| Change | Where | Why |
|---|---|---|
| A request that names no section gets the header alone | `Sections::asks` in `T/port_feed_wire.rs` | §2.3 |
| `jobs` becomes `tickets`, and `include_closed_jobs` becomes `include_closed_tickets` | `T/port_operations_feed/` | a client author would take `jobs` for the job board |
| `recipes` leaves `facilities` and becomes a section | `T/port_industry_feed/` | §1.2 |
| `promoted_sites` leaves `salvage` and becomes a section, `open_fields` | `T/port_operations_feed/` | it is no salvage, and a client that asks only `active_fields` misses it |
| The header repeats the parameters of the request, as `params` | `FeedFrame::open` | Unity and the terminal drop the request's id |
| Written down: a new key or section does not raise the version | the feed page | a Unity build can be older than the server |
| `port.trade` takes `sections` too. Without it, it still sends everything | `PortTradeParams` in `T/port_trade_feed/mod.rs` | its clients exist |
| `relay.board` is removed | `crates/mush-propagation/src/service.rs:1072` | it sends printed lines, and nobody reads it |
| Panel requests get an allowance of their own, as large as today's: 10 a second, 30 at once **(provisional)** | `check_query_flood:1433` in `crates/mush-session/src/manager.rs` | §1.2. Not smaller: content packs come through the same door. After a login the web asks for more than 40 of them at about 11 a second, and a refused one waits 5 seconds |
| The files of the five port feeds are split, one file for each section, in a folder for each feed. `port.trade` leaves `client_sync.rs` in the same way | `T/port_*_feed/` | six units write in them at once. The frames do not change |

**Test:** the samples test; and in `port_feed_rules.rs`, one that sends each feed an empty request and reads a
header alone. In `mush-session`, one that uses up the panel allowance and then takes a typed line, and one that sends
what a login sends, a dozen feeds and 50 packs at the web's pace, with none refused.

### 3.2 CL.18 — the cost of a pull (B-555)

| Change | Where |
|---|---|
| `live_charter` reads the live contracts only, and one pull works out the reader's hulls and charter once | `T/port/coop.rs:610`; `live_contracts` of the economy's snapshot, made public |
| Works orders get an index by who booked them and who they are for, and are read by reference | `works_contracts:865` in `T/store.rs` |
| Accounts of the reader come from `accounts_of` | `accounts_of:135` in `crates/mush-economy/src/snapshot.rs` |
| Lots get an index by the place they lie in. Today one good is a walk of up to 4,096 lots | `unheld_lots_of:2524` in `T/port/works.rs` |

**Test:** a new one in `crates/tacsim/tests/cost_lane.rs`, `a_pull_does_not_read_finished_business`: 5,000 finished
contracts and orders, and a count of the records that each feed reads. It counts reads and not time.

**As built.** The test pulls all seven port feeds and asks `port.passage` for a voyage, for a captain and for
somebody with no business. Rig leases have an
index by pilot too, debts one by party that has the finished ones last, and the register one of its rigs. Every section
of later units is in the test too. The cost of a section that is null is not measured, so the test names those that
are. Five are null for everybody there: `berth`, `simulator` and `simulator_history`, because
nobody stands at a berth or a simulator, and `core_shop` and `end_user`, because that world has no launch. The last two
have a test of their own in the world that has one, `a_pull_of_the_shop_does_not_read_the_dies_it_sold`: the shop looks
for a die it can sell in its agent's stock, and no longer in the certificates of all dies that were ever cut. Of
`port.network` the test counts only what the two relay sections read, so of the other sections of that feed it says
nothing. These still read more than their reader has now:

- *The fitting shop* keeps its offers and orders in memory for good, and `core_shop` goes over them all. No test counts
  that.
- *The board of `port.jobs`* reads every contract that Occator is a party to, the finished ones too, for each survey on
  offer: a finished survey takes the offer off the board, and only the contract says so there.
- *Staff* act for every organization, so to find the ship that they command takes a walk of the whole register. With
  5,000 ships in it `port.operations` makes about 19 such walks, `port.trade` four, and the others two at most. The jobs
  on the board and the reader's own hires each ask for it again. To give them the `Sails` of the frame, the checks of
  `+haul/accept`, `+escort/accept`, `+passage/offer` and `+sortie/board` would have to take it.
- *A yard-built rig that is gone* keeps its row, and each pull of `port.operations` goes over all of them. A world has
  far fewer rigs than ships.

### 3.3 CL.21 — the sailing plan and the passage (`port.fleet`, `hulls`)

| Field | Who knows it | Note |
|---|---|---|
| `steps.rows[].at` {`port`, `venue`, `port_name`} | `ports_of_orders:1007` in `T/port/orders.rs` | B-541 |
| `next_due` {`step_id`, `state`, `due_utc`, `waits_for`, `text`} | `next_due:1203`, `depart_due:1058` | B-541. "When she docks at Ceres", "on the next tick" |
| `steps.rows[]` `can_strike`, `can_skip`, `can_move`, `move_min`, `move_max` | inside `order_cmd:1634`, to be split out | both clients keep a copy |
| `can_pause`, `can_resume`, `max_step_count` | the same; `MAX_ORDERS:62` | 16, held in both clients |
| `steps.rows[].forecast` {`units`, `unit_price_minor`, `seller`, `cut_by_text`} | `plan_queue:1336` in `T/port/executor.rs` | it makes sentences today |
| `what.good_label`, `what.via_label` | the goods table; the lane pack | |
| `berth_state`: `docked`, `settled`, `under_way`, `free_flight`, `elsewhere` | the free-flight book, then `berth_of:417` in `T/port/ship.rs` | B-540. In `port.trade` `ship` too, with the port's name |
| `passage.arrival_ic` | `passage_summary_json:802` in `T/port/voyage.rs`, which `port.trade` calls too | the rest is there: `leg` and `legs` are numbers, and `voyage.pending` and `voyage.departed` name the ports as objects |
| `passage.is_held`, `pending.held_text` | `launch_hold:4432`; `launch_warned` in `T/port_tick.rs` | a held clearance shows "departing" without end. The flag goes to everybody aboard, the reason only with the row of `hulls` |
| `can_board`, `can_leave`, `posture`, `may_set_posture` | `board:1027`, `leave:1122`, `posture:983` in `T/port/ship.rs`; `of:32` in `T/posture/record.rs` | |
| `berth_arrears.ports[]` `debt_id`, `can_pay` | `berth_debts:362` in `T/port/berth.rs`; `owed:1386` in `T/surface/retrieval.rs` | the id is dropped today |
| `no_ship_text` in the header | `no_charter:760` | why the list is empty |

The step gates and the forecast go to the plan's author alone, as the plan does (B-503). `port.trade` `ship` goes to
everybody aboard, as the lines of a voyage do today, and it gets `berth_state`, `arrival_ic` and `is_held` alone.

**Test:** `domain_economy/orders.rs` for the plan, `domain_world/voyage.rs` for the passage, with a held clearance,
a landing on a pad and a ship that leaves her lane, each read by the pilot and by a guest aboard.

**Built, with these differences:**
- A step has `port`, `venue` and `port_name` side by side, as the page has it for one port, and not under `at`.
- `berth` of a row of `hulls` is now `berth_state`, one name in both feeds. `due_utc` of a step is now in `next_due`.
- `seller` of a forecast is `vendor_name`, as `port.trade` calls the other side of an ask and of a bid. Its price has
  the text beside it that the page asks for. A departure has no forecast: `port.passage` (CL.7) has what it would do.
- Each gate has its text beside it. `posture` is null but for the ship that `+ship/posture` acts on.
- `berth_arrears.ports` is now `berth_arrears.debts`, one row for each debt. A ship that comes back to a port has a
  second debt there, and `+debts/pay` pays one at a time.
- `held_text` is the line that the pilot is told. The cause itself goes to the log of staff, as before.
- `+ship/plan` counted the trades after a departure at the counter on the board of the port she was leaving. It says
  now that they run at the next one, as the forecast has it.
- It also counted trades that the plan does not make: those of a step that takes all or nothing and comes out short,
  and of one that buys too little fuel for the next departure. The step and its dry run ask one function now. Both end
  at a step that would hold.
- The forecast has the limit of the sky chart, 8 at once and then one in 2 seconds. Before a departure for a mining
  site on another body, each buy plans the leg home for 31 days. Fifteen buys take about 35 ms in a release build.
  `forecasts_from_utc` of the plan is null, or the second from which a reader who asked too often gets it again.
- Nothing is forecast while a trade is at the counter, and `+ship/plan` says so. A sale is paid only when its
  contract settles, and for a buy nobody can tell whether the goods are in the hold yet: the market learns it later.
- A departure waits for `docking` while she is under way, and has its hour in `due_utc` as long as that is ahead.

**The marks of these fields** (`T/panel_marks.rs`):
- `launch_hold` in `voyage.rs`, where `launch_warned` takes her in: `port.fleet/hulls` and `port.trade/ship`. It writes
  no record, so nothing else can tell. What ends a hold goes through `put_voyage`, which has its mark from CL.19b.
  Staff who stand a held clearance down (`clear_cmd`) drop her from `launch_warned` themselves. The pilot can file
  again before the port's next fire, and that clearance was shown as held until she left.
- `put_orders`, which every edit and every step of a plan goes through: `port.fleet/hulls`, for its author alone, and
  for everybody who may see her when the hour at which she leaves changes (CL.19b).
- `set` in `T/posture/record.rs`: `port.fleet/hulls`, for whoever commands her.
- `ObligationChanged` for a debt of a berth: `port.fleet/hulls`, for whoever may see her and read her debts.
- None for a debt that grows by a day. The economy tells of a change of status and not of an amount, as with
  `obligations` (CL.28a). None for `can_pay`: the mark of `port.finance/credit` is the same news. The page says both.
- None for a forecast: the board moves with every trade of others. It is as old as the frame.

### 3.4 CL.7 — `port.passage`, and a plan filed whole

**The query.** Parameters `to`, `via` and `throttle`. One destination for each request, with a limit of its own like
the sky chart's. New file `T/port_passage_feed.rs`. `sky.chart` cannot do this: it plans an empty hull of the port's
class (`vantage_for_world:416` in `T/port/chart.rs`).

| Field | Who knows it (`T/port/voyage.rs` unless named) |
|---|---|
| `route`, `via_options[]` | `match_waypoint:1198`, `apply_options:1334` |
| `burn_t`, `crew_days`, `total_ic_secs`, at the ship's own load | `plan_on:1682`, `basis_with:1620` |
| tank and stores left or short, payload against the rating | `plan_block:2372` |
| `can_depart`, `depart_blocked_text` | `prepare_departure:3692`, with `site_gate:2974` and `bay_gate:3015` |
| `home_leg_burn_t` from a mining site | `site_reserve:1914`, `laden_home_line:2019` |
| `throttle_that_fits`, for the stock aboard and not for a full tank (B-575) | `throttle_hint:2622` |
| `duty_estimate_minor` | `estimate_line:158` in `T/space/duty.rs` |
| `room[]` for each good on the other port's board, from the bulletin | `room_line:2226` |

**The act** (Q-53-8). One function takes up to 16 orders, checks every route, good and slot, and files all or none. A
verb and a typed request both call it. The typed answer gives each refused order its number and its reason. It is
no query, because a draft does not fit in 256 bytes.

**Test:** a new one in `domain_world/passage.rs`, `the_passage_query_agrees_with_the_departure`: for every
destination, with a full, an empty and a short-fueled ship, `can_depart` is what `+ship/undock` then does. In
`orders.rs`, a run of 16 with a bad last order leaves the plan as it was.

**Built, with these differences:**
- `via_options` stands in `destinations` of the header, a list of the ports that she can clear for. CL.34 needs that
  list to hold no table of ports in a client, and no feed had it.
- `can_depart` runs `prepare_departure` itself, which reads through `&impl Reads` now, down to
  `depart_ineligible` in `mush-sim`. So the verdict is the departure up to its first write.
- `home_leg_burn_t` is `home_leg`, an object with the leg at an empty and at a full hold.
- `throttle_that_fits` counts what is aboard, and not a full tank.
- The act is a verb, `+ship/order file`, with `+ship/order check` for the total before it. **The typed request is not
  built.** It needs an arm of its own in `InvokeResult`, and the terminal matches that type without a wildcard in
  `app.rs` and `market.rs`, which another lane held. Instead the connection that sent the verb gets the typed answer
  as a pushed frame, `port.plan`. `draft_cmd` in `T/port/draft.rs` is where a request would call.
- A plan is added behind the orders that stand on the sailing plan. `rev=` keeps it from being filed twice, and
  `from=` from being filed for a ship that has left.
- A whole plan is refused also for a `fill` with no departure behind it, and for a good that she has no place for.
- An order that was filed after `+ship/undock` was shown at the port she was leaving, with a forecast from its board.
  The port runs it at the next one. `+ship/orders`, `+ship/plan` and `port.fleet` say so now, and that it waits until
  she docks. After a clearance for a place in open space nobody can name that port.
- The story of the query is in `domain_world/voyage_passage_feed.rs`, a part of `voyage.rs`, whose departures it repeats.

**No mark for `panel.changed`:** a passage is as old as the frame, as the sky and the hold move under it. So the
`revisions` in its header are empty, and the page says when to ask again. What a filed plan changes goes through
`put_orders`, which CL.21 names.

### 3.5 CL.22 — the bay (`port.industry`, `bay`)

This is the largest server unit. The checks of the bay's acts sit inside the acts. Functions are in
`T/port/bay_work/mod.rs` unless named, and `command.rs`, `strip.rs`, `scrap.rs`, `jobs.rs` and `magazines.rs` are
beside it.

| Field | Who knows it | Note |
|---|---|---|
| `right` {`kind`, `text`} | `right_in:684` | `standing` of the ship's own row is the word of `+ship`, not this |
| `facility` {`class`, `away`, `multiplier_permille`}, or `facility_blocked_text` | `facility_of:477` | the clients work the multiplier back from prices |
| `condition`, `needs_repair` | `doll:145` in `command.rs`; `needs_repair_here:940` | B-529: `damage_summary` misses armor, parts and jams |
| `sections[]`, `components[]` {`id`, `section`, `condition`, `rounds`, `rounds_max`, `part`} | `doll:145`; `part_of:87` in `T/hardware/bay.rs`; `part_price:245` | the clients guess the part from a copied table (`E:15301`) |
| `magazines[]`, `held_for` | `magazines:68` in `magazines.rs`; `held_for:2820` | |
| `quote.jobs[]` {`id`, `kind`, `target`, `text`, cost, `duration_ic_secs`, `part`, `can_order`, `order_blocked_text`} | `quote_here:968`, `store_part:273`, `allowed:730`, `workshop_refusal:440` | |
| `quote.total`, `quote.draws`, `quote.bale_after`, `quote.berth_cost_minor` | `order_goods:1029`, `split:188` in `magazines.rs` | `bale` is what she holds now. `order_goods` already returns what is left after the work |
| `can_order`, `can_cancel` | inside `take:1451` and `cancel_order:1834`; `require_hold_goods:1133`; `holds:387` in `T/port/ship_mind.rs` | |
| `scrap` and `bale_return` {`can`, `blocked_text`, credit} | `scrap:505`, `ready:63`, `buyer:393`, `return_bale:675` in `strip.rs`; `terms:99`, `sale_rows:190` in `scrap.rs` | **both show their figure only after the act today** |
| `components[].can_strip`, `quote.jobs[].fits[]` | `strip:221` in `strip.rs`; `fit_order:1351` | |
| `can_berth`, `stow_targets[]` | `berth:2628`, `stow:2723`, `free_bay_slot:3021`, `carrier_right:578` | |
| `active_order` becomes `last_order` | `build_bay_order_json` in `T/port_industry_feed/bay.rs` | what is left of B-528 |
| `refit[]` {`to`, `can`, `blocked_text`} in `port.fleet` `hulls` | `plan_refit:121` in `T/port/refit.rs` | about twelve checks; the clients make three |

- **`+bay/order` takes a job's `id`.** Today it picks by kind or by part (`select:277` in `jobs.rs`), so two jobs on
  one mount cannot be told apart.
- **The dear parts are built for one hull:** the one that `hull_id` names, or the first row.
- **What `+bay` tells anybody goes into `TOLD_TO_ANYBODY:122`** in `T/port_industry_feed/bay.rs`: condition, sections,
  components and scrapped.

**Test:** `domain_field/bay_gc8.rs` and `domain_economy/yard_in9.rs`, with a ship that has lost armor and a jammed
mount; and the gate table for each of the bay's acts.

**As built.** The rules for a client are in [the feed page](../interface/08-panel-feeds.md#the-bay). It differs from
the table above in this:

- A job's `id` is called `selector`, because an `id` on the wire is a number or an object. It is the word that
  `+bay/order` takes, as `unjam:turret.cannon`. A row of `fits` has one too, for `+bay/fit`.
- A lot is a word, `lot#` and 16 digits, and no number. The commands take that form, and a JSON number loses the last
  digits of most lots. The `lots` of CL.28d need the same.
- `quote`, the flags and what stands beside them go to one whose business the work is. One who only stands by the hull
  gets her condition, sections and parts.
- `fits` tells what is in somebody's hold, so it goes only to one who may order there now, on a berth that still
  stands. It is a list with `total` and `truncated`. The same question decides whether a title holder is told which
  carrier the hull came off, in `stow_targets` and in `berthed`. Where her last order was worked goes to the one who
  booked it, the ship's crew and staff.
- A job has the price of an order for it alone. The price of several needs the answer of `check_order` for the jobs that
  the player picked, and the feed has no parameter for them. CL.35 adds up where the sum is the price (§5.8).
- An order that the player cannot pay is refused before a contract is written, and a stow into the bay she came from
  before anything moves when its slot is taken. So the flags can say so.
- The change of a hull is told to one who works on her by a grant over that hull alone only for their own orders. Org's
  registry answers for nobody but its caller.
- **`refit[]` stands in `port.fleet` `hulls`** (CL.22b), for the ship that the reader commands, and is null in every
  other row. Its flag is `can_refit` with `refit_blocked_text`, as the table of gates wants it. It has no price, no
  time and nothing that is forfeited: the yard takes none, and `+coop/refit` has no preview. A refit has a mark of its
  own (§4), because it changes the class of the ship for everybody who reads it. `damage_summary` there is now
  `structure_damage`, as it is called here. No client read it.

### 3.6 CL.23 — works, the core shop, the end-user register

| Section | Field | Who knows it | Note |
|---|---|---|---|
| `recipes` | with the parameters `recipe` and `quantity`: `quote` {`bill[]`, `work_units`, `ic_days`, fee, booking fee} | `quote:1391` in `T/port/works.rs` | B-531. Fee and days are rounded once for the order, so a client that multiplies is wrong |
| `facilities` | `fund[]` {`organization_id`, price, `ic_days`, `can_fund`, reason} | `order_price_minor:1634`, `build_days:1604`, `request:617` in `T/port/pools.rs` | the button spends a treasury and shows no price |
| `orders` | `can_buy`, `buy_blocked_text`; `bill[].next_purchase` {`seller`, `quantity`, unit price} | `buy:2029` in `works.rs`; `buy:1994`, `unit_minor:2119` in `pools.rs` | Pay Bill has no gate |
| `orders` | `bill[].private_offer`, `bill[].deliverable_units` | the same; `delivery_source:1859` | |
| `orders` | `cancel_forfeit_minor` | `cancel_forfeit_minor:563` in `crates/mush-industry/src/money.rs` | for the second press (Q-53-7) |
| `orders` | `commission` {`mark`, `step`, `is_ship`, `hull_id`, `hull_name`} | `commission:258` in `T/port/commission.rs` | the card acts on a mark before the hull exists |
| `core_shop` | `shop`, `cores[]`, `classes[]`, `fit`, `work_under_way`, `offers[]`, each with price and gate | `cores_in_hand:312`, `status:491`, `buy:593`, `fit:662`, `working:772` in `T/hardware/counter.rs`; `quote:282` in `T/hardware/sale.rs`; `offers:1346`, `accept:1256` in `T/hardware/sale/resale.rs` | `offers` walks every offer: index it by buyer |
| `end_user` in `port.operations` | `status`, fee, `can_apply`, reason | `standing_line:109`, `end_user_cmd:165` in `T/launch/end_user.rs` | |
| `mind.holdings` | `renewal_offer` {price, `term_days`, `expires_ic`}; `offers[]` made to the reader | `status_view:489` in `crates/mush-market/src/mind_renewal/mod.rs`; `resale_offers:1488` in `mind_commands.rs` | |
| `mind.holdings` | the parameter `organization`; `attest` among the actions of an owner's row | `HoldingsParams` and `owner_actions:462` in `T/minds/market_commands/query.rs`; `org_for:257` in `mod.rs` beside it | |
| the typed mind requests | rate, file, update and claim, with an answer | `MindRequest` in `crates/mush-proto/src/invoke.rs` | without these the raw draft desk cannot go |
| the same | attest, fork, and an `organization` on each act whose command takes `org=` | `MarketAction` in `invoke.rs`; `attest:385`, `fork:411` in `T/minds/market_commands/author.rs` | without these the raw exchange cannot go. Attest renews the owner's license of a filed mind |

`@mind/launch`, a button on the raw draft desk, gets no request. Only the publisher named in the server's settings can
use it (`import:240` in `T/launch/registration.rs`). It stays a typed command.

**Test:** `domain_economy/in3_order_contract.rs` for a quote of 3 against three quotes of 1, `in10_pools.rs` for the
next purchase, `domain_field/ex2b_core_resale.rs` for the offers, `domain_field/m8_end_user.rs` for the register. The
tests of `T/minds/market_commands/` for each new act, once as a person and once for an organization.

**As built.** The rules for a client are in the feed page, under
[the works and the yard](../interface/08-panel-feeds.md#the-works-and-the-yard) and
[the fitting shop](../interface/08-panel-feeds.md#the-fitting-shop). It differs from the table above in this:

- `fund` stands in the row of the recipe that the client names, beside its `quote`, and not in `facilities`: its
  price is the price of one recipe. `recipe` cuts the list to that one, so a quote does not send the menu again.
- The daily cost of a facility left `facilities`. It is the operator's own cost, and no command tells it.
- `bill[].private_offer` is the word `offer` in `next_purchase`, because a good can also be one that no ask offers
  yet: then the first press lists it for the player, and the second buys it. Each line of a bill has a gate of its own.
- A buyer who was short of credit was told that nobody sells the good. Now they are told that they are short.
- `commission` has `is_done` and not the yard's inner `step`. The hull is named only while she is titled to the one
  she was built for.
- The offers of cores are found through a book of whom they name, kept in RAM. `object_id` of an offer is what the
  commands take: the hull when she is sold with her core.
- The number of `orders` also goes up when the works finds an order in another state than at its last look, so bought
  goods and the start of the work are told, with some seconds' delay. No write of the contract tells either. The
  record of a hull (`put` in `T/port/commission.rs`) counts too: the order is closed before the yard lays her up.
- `mind.holdings` answers for an `organization` with the acts that the command takes `org=` for, and no others. Its
  `offers` are those of licenses. The offers of a filed mind's charter (`+minds/charter/accept`) are not in it: the Roll
  finds them by the filed number alone, so a list of them needs an index there. The seller is in none of them, as in
  the command.
- `mind.market` takes `organization` too, and its `own` is then the quotes that the reader made for that one, and all
  of its purchases that wait. Another member's quote is not there, because only its maker can pay it.
- The list of `offers` in `mind.holdings` passes over licenses whose offers have all expired. `more_offers` is also
  true when the read had to end before the last license.
- **The server and the gateway speak IPC 16**, because an older server cannot read the new requests.
- The market's own read `mind_market_commands` is version 4, with two new kinds of question. The snapshot of what the
  market registers (`ct0_registration.snap` in `T/composition/mind_commerce/`) was written again for it: seven lines, its
  name in six places and its description in one.
- **Still to do:** the terminal's market screen sends no `organization` yet.

### 3.7 CL.24 — `port.jobs`

New file `T/port_jobs_feed.rs`. `services_at:62` in `crates/mush-market/src/services.rs` already returns the board as
typed rows, 32 at most.

| Section | Fields | Who knows them |
|---|---|---|
| `board`, with the parameters `venue` and `kind` | id, kind, side, poster, pay, bond, term, `can_take`, reason, `more_posted` | `services_at:62`; the checks inside `accept_cmd:924` in `T/services/haul.rs`, `accept_cmd:1465` in `escort.rs`, `accept:630` in `T/surface/retrieval.rs`, `plan:577` in `T/port/survey.rs` |
| — for each kind, an object | haul: good, amount, tonnes, volume, `from`, `to`. Escort: hull, route or site. Survey: site, block. Retrieval: hull, where she lies. Passage: traveler, destination. Crew: whom to ask | `haul_of:479`; `escort_of:452`; `offers:125` in `survey.rs`; `order_of:291`, `lies_line:531`; `services:37` in `T/port/passenger/board.rs`; `services:886` in `T/detachment/crew/wages.rs` |
| — for an escort | the reader's hulls and rigs that fit, each with a reason | `holds:1230`, `escort_matches_journey:672` |
| `work` | the reader's jobs with a `kind`: stage, role, deadline, progress, `can_deliver`, `can_withdraw`, `can_accept` | `live_hauls:466`, `deliver_cmd:1024`, `may_withdraw:1066`; `live_escorts:439`, `may_withdraw:1556`; `show:651`, `block_pocket_count:640` in `survey.rs`; `jobs_cmd:1171` in `retrieval.rs` |
| `crew_for_hire` | person, rank, duties, daily wage, payee, `terms_hash`, `can_hire` | `offers:168` in `T/detachment/crew/mod.rs`; `daily_wage:147`, `payee:199`, `hiring_allowed:93` |
| `crew` | the reader's hires: person, wage, arrears, where they are, `can_board`, `can_unseat`, `can_discharge` | `contract_line:229`, `arrears_of:757`; `board:5` in `crew/boarding.rs`; `unseat_npc:362` in `T/port/boarding.rs`; `held_back:154` in `crew/discharge.rs` |

- **Own hires need an index by employer.** Today they are found only by walking every contract (`wanted:273`).
- **`+sortie/hire` takes the `terms_hash` from the feed.** Its short form refuses anybody who has not read the terms as
  text (`NOT_READ` in `crew/commands.rs`).
- **`can_deliver` is for the pilot alone.** A shipper no longer gets a Deliver button (B-251).

**Test:** `domain_economy/ex5_jobs.rs`, `ex6_haul.rs`, `ex7_wages.rs`, `ex7b_discharge.rs` and
`domain_field/ex6_escort.rs`, one row of each kind; and a new sample file, `port_jobs.json`.

**Built, with these differences:**
- It is a folder, `T/port_jobs_feed/`, with a file for each section, as the others are since CL.17.
- A row has `job`, the word that its commands take, and not `id`. A survey is known by a word and a retrieval by
  her hull.
- `work` has no `can_accept`. Whatever is in it was posted or taken by the reader, so nobody has it to accept. The
  open retrievals of other ports, which `+salvage/jobs` lists too, are on those ports' boards.
- `can_take` counts the bond and the account as well, and not only the checks inside the four commands. The join that
  they all end in made those checks after its first write, so they left it as `may_join_job` in `mush-economy`.
- A fare has its gate too, from the check behind `+passage/offer`. A person who offers to work has none, because no
  command takes them.
- The board was ranked as the clients ranked it, but for the route that a player is planning, which the server does not
  know. A client puts the jobs for that port on top by itself. Since 2026-12-31 it goes by what the reader can take, then
  by the time left, then by name, and never by pay (an owner's ruling).
- `services_at` answers with the whole board, and its readers cut it to 32. The feed sorts it first, and a kind that
  is asked for is found behind any number of other jobs, by `+market/jobs` too.
- A haul or an escort that a member posted for an organization is in that member's `work` alone, as in `+haul` and
  `+escort`. The other officers may withdraw it by its number, and none of their own lists shows it to them.
- `crew_for_hire` is what `+sortie/crew` offers in the room where the reader stands, and not the whole port's.
- The index of the hires is in RAM, `T/detachment/crew/hires.rs`. It is filled at the boot.
- The captor and the place of a hire in custody are left out, and so is a ship that is not the employer's. Where a
  lost hull lies is left out once Tycho Mutual has the job, because no command tells it then.
- Whose board a player reads (Q-53-33) is one function, `board_to_read` in `crates/mush-market/src/services.rs`, for
  the command and the feed. It is the proposed default until the owner rules.
- The gates are held to the commands by `domain_economy/port_feed_gates_jobs.rs`, and the samples are three:
  `port_jobs.json`, `port_jobs_passage.json` and `port_jobs_crew.json`.

### 3.8 CL.25 — the people of `port.fleet`, and the ship's mind

| Section | Field | Who knows it | Note |
|---|---|---|---|
| `passengers` | `fare_reserved`, `payment_settled` | `active:340`, `settled:363` in `T/port/passenger/economy.rs` | B-538. "Booked" covers both today |
| | `can_board`, `can_cancel` | `board:222`, `cancel:318` in `movement.rs` | |
| `crew_status` | always there, with `"condition": "fit"`; `record_unreadable` | `T/field/crew.rs` | null means two things today |
| | names of the carrier and the captor; `waiting_for_bed` | `name_of:536` in `T/port/coop.rs`; `status_line:2304`; `medical_beds:107` in `T/port/medical.rs` | |
| `captives` (new) | person, carrier, condition, `since_ic`, `can_release`, `released_to` | `captives_of:2544`, `release_cmd:2611` in `T/field/crew.rs` | for the captor and the carrier's captain; null for a captive |
| `hulls` | `mind` {`state`, `name`, `license_id`, `holds_hull`}, `can_seal`, `can_unseal` | `status_line:1301`, `mind_cmd:1339`, `holds:387` in `T/port/ship_mind.rs` | |

**Test:** `domain_world/passengers.rs`; `crew_custody.rs`, `crew_treatment.rs` and `mw13_ship_mind.rs` in
`domain_field/`.

**As built.** The rules for a client are in
[the feed page](../interface/08-panel-feeds.md#a-ship-and-her-crew). They differ from the table above in this:

- **The fields of `passengers` were there before this unit.** `payment_settled` is called `paid`, and it is false for a
  passage that was canceled, whose contract settles too.
- **A person is `person_id` and `person_name`,** flat as the other names in `port.fleet`.
- **`captives` is null for anybody whom `+ship` refuses,** so also for somebody who waits for a pickup.
- **A crew record that cannot be read marks `captives` for everybody,** because nobody can tell whose captive that
  person is. `+sortie/condition` and `+sortie/extract` say it to the person now. They said "fit" and "not stranded".
- **The hint of `captives` goes out only when a row of the list is another one.** That a captive has asked for
  extraction is written in the same record, and nobody tells the captor of it. When the last record that could not be
  read is replaced, everybody who has a list is told.
- **A change of command is in no crew record, so `captives` gets no hint of it.** A pilot who files a clearance takes
  an organization's ship from her other pilots, and a charter ends. A client asks again when `hulls` changes and when
  `commanded_hull_id` is another one. So the marks of `hulls` (CL.19b, CL.21) must reach those who lose or gain the
  command.
- **The hint of `passengers` has two sources:** the booking's own record, and the contract that holds and pays the fare.
  The second is an observer of the economy. Add one to `domain_econ_observers` in `T/composition/mod.rs`: the server
  takes that list whole.
- **`mind` goes to whoever `+ship/mind` answers,** and is null in the row of every other ship and for a captive. An
  `unfit` mind has no `license_id`, because the command prints none.
- **A mind's state changes in the ship's epoch record and in the claim book,** some seconds after the command. The mark
  of `hulls` listens to both: `minds_written` in `T/panel_marks.rs` reads the key of the epoch, and asks the IC host
  which units the claims are on. It goes to whoever `command_refusal` does not refuse, as `mind` does. `port.trade`
  tells nothing of a mind, so its `ship` is not counted. Not told: that a mind no longer fits. No record says it until
  the port has asked to close its claim, some seconds later.

### 3.9 CL.26 — `port.operations`, and the quarry's frames

Four parts, each with its own section file after CL.17.

| Part | Field | Who knows it | Note |
|---|---|---|---|
| **a. Rigs** | `charge_pct`, `hopper_kg`, `hopper_capacity_kg`, `posture`, `where` | `rig_row:2508` in `T/port/site_map.rs`; `hopper_load_with:1445`, `rig_state:3090` in `T/port/tv.rs`; `of:32` in `T/posture/record.rs` | B-548 |
| | `slots[]` of the bay, empty ones and strangers' too; `is_reached_by_tv` | `status_lines:2880` | slot numbers repeat across ships |
| | `owed_minor`, `terms_due`, `lease_ended` | `owed_of:3369`, `economy_lease_live:1587` | B-547 |
| | `lease_offers[]`, `can_return` with the charge | `plan_take:4058`, `plan_return:4595` | |
| | `loans[]`, `loan_offer`, `cab` | `loans:274` in `T/port/equipment.rs`; `console:26` in `T/port/boarding.rs` | |
| | `quiet_soundings`, once for the list | `tv_quiet:1123` in `T/store.rs` | the Mute Soundings button turns it on or off |
| **a. `stations`** (new) | unit id and name, station, role, focused, `can_focus`, `can_release`, `can_handoff` | `cmd_stations:2133` in `crates/mush-sim/src/commands.rs`; `station_handoff:478` in `station.rs`; `proxy_drive_of:408` in `focus.rs` | the printed row has no unit number (B-080) |
| **b. Claims** | `worked_t`, `floor_t`, `renew_fee_minor`, `can_renew`, `can_release`, `can_contest`, `contest_until_ic` | `worked_and_floor:2270`, `plan_renew:1357`, `plan_release:1480`, `plan_contest:1586` in `T/port/claims.rs`; `contest_open:207` in `T/surface/tenure.rs` | B-548 |
| | `venue`, `claims_held`, `max_claims`, `can_stake` | `account_claims:882`, `plan_stake:1074` | `is_own` covers an organization's claim too, so Renew opens on `can_renew`. The kind of `holder` tells the two apart |
| | `sites[]` {`site`, `open_block_count`, `commons_block_count`} | `registry_lines:2358` | the last line of `+registry`. The rows are only the blocks that are held or under paper |
| **b. License** | fee, term, `can_buy` | `plan_buy:776`, `fee_minor:552` in `T/port/licence.rs` | B-548 |
| **b. `site.map`, `body.ground`** | hopper in kg; `grade` and `family` of a reading; the number of a thing on the ground; the passage and the tenure as figures | `rig_row:2508`, `best_reading:1563` in `site_map.rs`; `plan_at:469` in `chart.rs`; `tenure_parts_now:395` | added keys; their clients exist |
| **c. Salvage** | `custody` `can_file`, `can_contest` | `claim_cmd:2748`, `open_window:2948`, `contest_cmd:2984` in `T/surface/claim.rs` | |
| **c. `used_hulls`** (new) | hull, class, where she lies, price, `can_buy` | `for_sale:108`, `sale_spec:153`, `buy_cmd:219` in `T/port/house_sale.rs` | |
| **d. Fields** | `void_offer` {`changes[]`, `until_ic`, `can_void`} | `void:478`, `open:404`, `within_return:419` in `T/field/standing.rs` | the query reads `last_input`, where the command reads `prev_input` |
| | `parties[]` {`letter`, `is_own`, `mark`, `is_hostile_by_stance`}, `can_mark` | `mark_in_field:344` in `T/field/commands.rs` | the mark lives only in the field's own task. The server must keep a copy when it sends one |

**Test:** `excursions.rs`, `escort_lease.rs`, `field_fr2.rs` and `salvage_close.rs` in `domain_field/`; `claims.rs` and
`mining.rs` in `domain_economy/`. One story sends `port.operations` ten times while a void offer is open, and
`+field/void` still takes.

**Parts a and b as built.** The rules for a client are in
[the feed page](../interface/08-panel-feeds.md#rigs-billets-claims-and-the-license). They differ from the table above
in this:

- **The slots are not on a rig's row.** `rigs.bay` has the ship whose slots `+tv` numbers, and a row for each slot. Of
  another person's rig in it the reader gets the mark and no number of the object.
- **`can_stake` is asked for each rig,** in `claims.stakes`. With two rigs the bare command answers "Which rig?", which
  is no gate.
- **The two fees are beside the rows,** because they are the same for every claim.
- **`can_contest` is false, with a text of its own, for a claim at another site than the ship's.** The command takes a
  block and no site, so there it would be about another block.
- **`loan_offer` is `can_sign_loans`,** null once the loans are on record.
- **The number of a thing on the ground is that of a crate or of remains.** A wreck has none: no line tells whose it is
  before a tug is beside it, and the number would.
- **A field can read two words,** so a reading has `grade` and `grade_low`.
- **The hint of `claims` goes to the holder, and to the one who lost the claim by a contest,** of that contest alone.
  The holder gets another when the Registry takes the fee. Each change of a rig is a hint of `claims` too, because
  `can_stake` and `can_renew` go by what the rig has read and mined. The pocket records could not tell of the tonnes:
  their keys name no holder.
- **A change of `stations` has no hint, and not all of them are the player's own act.** A captain, the command station
  and staff can give a seat and take it away. The list in §4 says so now.
- **The landing of a rig's loans is not told.** All unit grants of the world are one record of Org's, which answers for
  nobody but its caller, so nobody can say whose grant changed. The client asks again after the command.

**Parts c and d as built.** The rules for a client are in
[the feed page](../interface/08-panel-feeds.md#salvage-and-fields). They differ from the table above in this:

- **`parties[]` goes to the leader of a party and to nobody else in it.** `+field/mark` tells the letters to a leader
  alone, and `+field` tells the others how many there are.
- **`can_mark` is on each row of `parties[]`,** and null for the leader's own, because the command takes one letter.
  Somebody who leads a party in two fields marks in the first. For the parties of the other field it is false, with a
  text of its own.
- **The server's copy of the marks has the ones that a field opens with too,** and after a restart it is read back out of
  the field's snapshot. A copy of only what `+field/mark` sent would have shown "no mark" for the party over which the
  field opened.
- **`void_offer` is beside the rows,** because the field is over by then. It has a `change_count` as well. The changes
  that a void cancels can be of two people, the leader and whoever organized their party, and `changes[]` has the
  leader's own alone.
- **`open_fields` no longer says when a field opened** (Q-53-32). Everybody who asks reads the row. The rule is one
  function, `may_know` in `open_fields.rs`.
- **A hint goes by what the reader's own row shows,** and not by who has a part in the record. A custodian does not hear
  that evidence was handed to somebody else, and one side of a field does not hear that a unit of the other left it. So
  the server keeps what it told last, by site and by reader, in memory.
- **A field that opens at the site changes `can_file` and `can_contest` without a hint of `salvage`.** Those with
  something there get one of `open_fields`.
- **The next command closes a void offer without a hint.** It is the player's own act, and the client asks again after
  each of those.

### 3.10 CL.27 — `party`

New file `crates/mush-party/src/panel.rs`. The crate needs `mush-proto` as an ordinary dependency. Its `Cargo.toml`
states the short list as a rule, so the comment there changes too. `mush-proto` is no game crate.

| Section | Fields | Who knows them |
|---|---|---|
| `parties` | id, name, state, leader, `members[]` with role, `invited[]` with `expires_utc` | `show_lines:457` in `commands.rs`; `Party` in `record.rs` |
| | `can_invite`, `can_kick`, `can_set_role`, `can_disband`, `can_leave` | `check_open:473`, `check_room_for_invite:498`, `is_leader:411` |
| `invitations` | party, from, `expires_utc`, `can_accept` | `invitation_of:405`, `check_room_for_member:486` |
| header | `can_create`, `create_blocked_text` | inside `create:507`; `MAX_PARTIES_PER_LEADER:74` |

Names and roles are other people's words. The page says so, as it does for `player_text`.

**Test:** `crates/mush-party/tests/e6a_party.rs`: a member, somebody invited and a stranger each read what `+party`
would tell them. New sample file `party.json`.

**Built, with these differences:**
- `can_kick` is on each member and not on the party. A leader cannot be kicked, and with one flag for all a client
  would have to know that.
- `can_uninvite` and `can_decline` are there too, because both desks have those buttons (desk 31).
- The header carries `revisions`, since these two sections are the first that are counted. CL.19b brought it to the port
  feeds.
- Somebody invited is told only when their own row comes, goes or reads differently, and not of every write. Else the
  hint would say that somebody else was invited or joined.
- The rules for a request, the header, the list and the size of a frame were written a second time in `panel.rs`,
  because neither crate could use the other's, and two tests in `mush-server` held them together. CL.42 (§3.13) ended
  that.

### 3.11 CL.28 — `port.finance`

| Part | Field | Who knows it | Note |
|---|---|---|---|
| **a. Prices** | null for a side that nobody posts this week | `build_market_history_json` in `T/port_finance_feed/market_history.rs` | B-500 |
| | `good` takes `tacsim:metals` too, and an unknown good is refused | `validate_good_filter:99` in `T/port_finance_feed/mod.rs` | B-534 |
| | `order_depth`: `last_trade_minor`, `traded_minor`, `window_utc_secs`, `band_low_minor`, `band_high_minor` | `projection:159` in `crates/mush-market/src/projection.rs` | `hidden_seller_orgs:157` must take a `World` |
| | `net_unit_minor` of a bid, in `port.trade` too | `sale_fee_rows:192` in `fees.rs` | the clients hold the port's cuts as constants |
| **a. `my_listings`** (new) | the reader's listings at every port and their organizations', with `expires_utc`, `private_to`, `can_withdraw`, `max_listings` | `personal_listings_of:490` in `store.rs`; `withdraw_own:1008` in `seller.rs` | `is_personal` in `port.trade` says that a person posted it, not that the reader did |
| **a. `my_orders`** (new) | the reader's orders, the newest first: `state` `open`, `paid` or `settled`, `contract_id`, good, quantity, price, total | `orders:1657` in `crates/mush-market/src/commands.rs` | `open_quotes` drops an order when it is paid, so it would vanish before the goods land. Paid ones do not go in there: a client in use reads each row of it as open |
| **a. Debts** | `in_debts`; for a charge that repeats, "taken from your account when it falls due" | `owed:1386`, `payable:1418` in `T/surface/retrieval.rs` | §1.3 |
| **b. Co-op** | `in_force`, `title_is_own`, `can_buy_out`, `can_release` with what is forfeited | `live:998`, `release_cmd:671` in `T/port/recall.rs`; `titled_to:649` in `coop.rs`; `plan_buyout:331` in `buyout.rs` | B-532 |
| **b. `coop_offer`** (new) | stake, share, buyout, how long a ship may lie idle, free ships, the ship's class and hold, `can_enroll` | `terms_lines:1223`, `free_hulls:888`, `plan_enrolment:1476` in `T/port/coop.rs` | |
| **c. Contracts** | `parties[]`, `accepted_by_you`, what the reader pays and gets, the extended deadline, a party's own staff-only contract | `contract_show:5093`, `may_view_contract:129` in `contract_live.rs`; `effective_deadline:1396` in `contract.rs` | B-533, B-536, B-537 |
| | `can_accept`, `can_dispute`, `can_agree`, `can_cancel`; `conditions[]` {`number`, `text`, `is_met`, `can_attest`} | `contract_accept:2280`, `contract_dispute:3570`, `contract_agree:3609`, `contract_cancel:4028`, `contract_attest:3128` | `number` counts from 0, as the command does |
| **c. Obligations** | `can_advance`, `can_reinstate`, `can_cancel` | `obligation_advance:5631`, `obligation_reinstate:5767`, `obligation_cancel:5599` in `crates/mush-economy/src/commands.rs` | for the creditor; the clients offer them to the debtor |
| **c. Accounts** | the organization's name, `may_spend` | `authorize:361` in `api.rs` | |
| **c. `approvals`** (new) | who asked, how many of how many, accounts, expiry, **amount and payee**, `can_decide` | `econ_approvals:2346`, `may_act_on_request:2192` | the record must first keep the amount and the payee |
| **c. `holds`** (new) | account, amount, purpose, state, expiry, `can_release`, `can_capture` | `hold_list:4968`, `may_view_hold:742`, `authorize_hold:696` | false on contract escrow |
| **d. `lots`** (new) | lot id, good, amount, grade, vault, held for a listing, `can_split`, `can_merge`, `can_dissolve` | `lots:582`, `divisible_lot_endpoint_text:975` in `crates/mush-inventory/src/commands.rs` | after the index of CL.18 |

**Test:** `port_feed_rules.rs` for a and d; `domain_economy/coop.rs` for b; `crates/mush-economy/tests/e4b2.rs` for c,
with a treasury that needs two approvals.

**Part a as built.** The rules for a client are in
[the feed page](../interface/08-panel-feeds.md#the-players-own-listings-and-orders). It differs from the table above in
this:

- **The market tells of its own records.** `my_listings` and `my_orders` are marked by the one writer of a listing and of
  a quote, through a new ear that the composition installs (`MarketWatch` in `crates/mush-market/src/module.rs`), and
  not by `ContractChanged` as §4 has it. A post, a withdrawal and a listing that runs out change no contract, and a
  purchase that is called off leaves the buyer's orders some seconds after its contract ended. `open_quotes` of
  `port.trade` uses the same ear. A sale into a person's bid is told to them when it is in force, and never when it
  is refused.
- **`obligations` is marked by `ObligationChanged`,** which the economy emits when the kind of the status changes. A
  charge that is taken again, one that is missed again, the arrears that grow with it, and a new rate change no kind,
  so nobody was told. Part c tells of each write.
- **A side's latest price is that of a house's listing on the board,** and not that of the last week: a house in
  arrears records none though its bid stands, one that is sold out records its weeks, and `weekly_step` records a bid
  with the premium of the week though it leaves one at a steady factor as it was posted. `+market/history` prints that
  week too. The factor and the trend are there when the last week has the listing's price. What an authority seized and
  sells is no house's ask.
- **`net_unit_minor`** has the import duty taken off too, which some goods pay in any sale at some ports. The clients
  hold that rate as a constant as well.
- **`my_orders`** has the orders that are not settled first and then the newest, as the other lists of business have
  it. A quote whose terms no longer stand is not in it.
- **`my_listings`** has `is_open`, the hull of a listing, and how many of their places the player has filled. A buyer
  whom an offer is made to is named to everybody who acts for the seller.
- **The sentence for a charge that repeats** is the command's too: `+debts/pay` says it. One that was missed too often
  and one that is stopped have their own.
- **The web and Unity history tabs ask for the port here alone.** The venue that a player picks beside them is of the
  public depth, which shows another port's bulletin.
- **Of part b,** `in_force` is in (B-532). **Of part c,** the contracts have their parties, who has accepted, the
  reader's money, the extended deadline and a party's own staff-only contract (B-533, B-536, B-537).

**Part b as built.** The rules for a client are in [the feed page](../interface/08-panel-feeds.md#the-co-op). It
differs from the table above in this:

- **The offer is for everybody,** as `+coop` is, and not only for one who never signed: a captain whose charter ended may
  sign again. `pays_stake` says whether the reader would get the stake, which an account gets once.
- **`can_enroll` asks what `+coop/enroll` asks of any name,** the debts of the reader first. The command checks the name
  itself when it is typed.
- **The class and the hold are those of the ship that is next,** which can be a refitted one. They are null when none is
  free.
- **How long a ship may lie idle** before the Co-op takes her back is `dormancy_utc_secs`, a cost of joining that `+coop`
  states too. It is the window that the recall itself goes by.
- **What is forfeited** is the reaction mass and the crew-days aboard, `release_forfeits`. It is null once the charter
  is over, because her hold is somebody else's then.
- **`coop` is marked in `put_enrolment`,** and also when the lease changes its state, because a dispute writes nothing in
  the books and `in_force` goes by it. A sale of a ship that was bought out is not told.
- **The readiness report is in two:** `desk_readiness` has the lines that can close the desk, and a feed can ask it.
  `readiness_in` adds the mills and the dispatchers, which never close it.
- **Free ships are looked for among what the Trust owns.** They were looked for in the register of every ship that a
  yard has built, so the offer cost more with the age of the world.

**Part c as built.** The rules for a client are in [the feed page](../interface/08-panel-feeds.md#the-treasury).
It differs from the table above in this:

- **The gates are in the economy,** in `crates/mush-economy/src/gates.rs`: each asks the check that its command asks,
  as somebody who has a world and no `Ctx` (`Asks`). `can_accept` also asks the engine whether it would post the
  escrow, so it counts the money, the grant's limit and the room for a request. An account that needs signatures is no
  reason against it.
- **`can_decide` is two gates,** `can_approve` and `can_deny`: one who has signed can still deny.
- **A request keeps what each account pays and whom the plan names** (`debits` and `payees` of `ApprovalRequest`). One
  that is stored without them reads as one that does not say. The payee of `@econ/pay` is the number that the payer
  typed. Its owner is named only to a reader who may look at that account, or a payment to any number would tell whose
  it is. A debt that falls due, or a hold that is captured, has a number that the payer did not type. It is told only to
  that reader, as `@obligation/show` has it.
- **`needed_count` is of each account** and not of the request, because a payment can need signatures on two.
- **`holds` has only what still stands,** so it has no `state`. Two indexes find it by account and by the two sides.
- **`may_spend`** asks for the smallest sum. It has no text: `@econ/pay` hides what it refuses.
- **Whoever shows a record hears of each write of it** (`on_written` of `EconomyObserver`), beside the events, which tell
  of a change of state and go to the inbox and the canon. It gets no `Ctx`, so it can post nothing. An approval has no
  event of its own. A closed action (a purchase of a license or a core, a fitting, a filing) installs its money with its
  own commit, so the economy tells of those transactions when that commit is announced (`tell_posts`). An offer to renew
  a license has no transaction, and is told of when it is paid.
- **`credit` and the balance in `port.trade` have one mark between them,** in `panel_marks.rs` (CL.19b), which goes by
  that same word on each write of the player's own account. So a freeze is told too.
- **A port's fine has the namespace `tacsim.debt.fine`** and the cause `port_fine`. One that was levied before stays a
  `charge`.
- **A fact that only some may read** is "a restricted external fact" in `conditions[]` to everybody. Whether the reader is
  one of them can be asked only by a command.
- **Every signature that counts, and every gate, is asked again at each pull.** A pull reads no hold, request or debt that
  is over.

**Part d as built.** The rules for a client are in
[the feed page](../interface/08-panel-feeds.md#the-goods-in-the-vaults). It differs from the table above in this:

- **A lot is the word that the commands take,** in `lot`, as in the bay.
- **Who reads what** is `may_view_vault_by_right` of the economy, which `@inv/show`, `@inv/lots` and `@vault/show` ask
  too (`may_view_vault`). Staff may look into every vault, and have in their list what is theirs by right. `+locker`
  tells only of the asker's own.
- **The lots come by the index of CL.18 alone.** Where a walk would be needed, because the index is behind, the list
  says that a record does not read.
- **The gates are one function with the commands,** `check_lot_act` in `crates/mush-inventory/src/commands.rs`. The
  commands asked before whether the lot is in reach and divides. They now ask also whether somebody holds it, whether
  something would be left of it, and whether it was split and merged too often, and say so at once. They found that out
  only when the act was prepared, with the same words. What only the preparation can see is not in the gate: the room of
  a pool, a vault that is full of lots, and what the industry's own refit and core protocols have reserved.
- **`can_merge` is null for a lot without another to merge it with.**
- **A command on a lot can name the first 64 vaults that its actor may take from,** and staff may take from all. So a
  gate of theirs says no in a vault of their own that comes later, as the command does. For anybody else the feed asks
  only the vaults that it lists.
- **The inventory tells whose lots changed** (`LotWatch`), and not `ActionStateChanged` as §4 has it: the index knows
  where a lot lay before the commit and where it lies after. So the keys that a feed read need no keeping for this
  section. A pool that changes alone is no news here. `ship` and `locker` of `port.trade` show pools too, so they
  ask `changed_places` of the same crate (CL.19b).
- **That a vault changes hands or its status** is told by CL.48a (§3.19).
- **Not in it:** `can_recover` came with CL.48a. A list of more than 192 lots is cut, and `@inv/lots` pages through
  the rest.

### 3.12 CL.29 — `port.network`, the ticket and the scene

| Section | Field | Who knows it | Note |
|---|---|---|---|
| `envelopes` | `rows[].can_acknowledge` | `order_ack:804` in `crates/mush-propagation/src/commands.rs` | |
| `relays` | `tariff` | the "Retail tariff" line of `+relay`, `crates/mush-propagation/src/service.rs:712` | |
| `factions`, when `faction` names one | `standing.receipts[]` {`delta`, `reason`, `cause`, `is_voided`} | `history:813` in `crates/mush-faction/src/reputation.rs` | why the standing changed. Ten at most, as now |
| the same | `members[]` {name, `title`, `level`}, `voices[]`, `resources[]` | `cmd_faction_info:1455` in `crates/mush-faction/src/commands.rs`; `membership_visible:651` in `data.rs` | who reads what is as `+faction` has it: levels and resources are for officers and staff, voices for members too. Everybody else gets the names by the alphabet, because an order by rank gives the ranks away |
| `regions` | `rows[].footprint` {`kind`, `name`, `width_m`, `height_m`, `x_m`, `y_m`} | `cmd_territory:1625`; `extent_m:91` in `crates/mush-atlas/src/place.rs` | `atlas` is only the id of the place |
| `tickets` of `port.operations` | with the parameter `ticket_id`: `comments[]` {who, `at_utc`, text} | `job_detail:436` in `crates/mush-jobs/src/commands.rs` | what a player asked is the first comment, and the list sends only the latest, cut at 512 bytes. The first goes first and then the newest, because a frame that is too long loses its last rows |
| `scenes` | `pause_reason`; `votes[]` {who, `about`, `choice`, `round`} | `show_scene:1766`, `consent_lines:1807` in `crates/mush-scenes/src/commands.rs`; the fields go into `keyframe:50` in `panel.rs` | the votes are for the facilitator and staff alone. The others keep the counts |

A faction's holdings are in `regions`, its stances in `stances` and its accounts in `port.finance`. Three values are
dropped from the screens and not built: how many members are known, in the list of all factions; the relay losses
that a faction condemns; and the number of hops of an order. The typed commands still print them.
`port.finance` does not say which faction an account belongs to, and a charter is cut at 512 bytes. So the
dossier has a button that reads `+faction` in the server's words (CL.40a).

**Test:** the feed's own tests, and `domain_world/port_feed_samples.rs`. An officer, a member and a stranger each read
of one faction what `+faction` tells them. In `mush-scenes`, a participant reads no voter's name.

**Built, with these differences:**
- `can_acknowledge` has `acknowledge_blocked_text` beside it, by rule 1 of §3. The gate asks the allowance for
  acknowledgements too. It cannot know whether a link on the way is full, because the way is chosen when it is sent.
- The test `what_a_reader_can_acknowledge_is_what_the_command_takes` in `T/port_network_feed/envelopes.rs` holds
  `can_acknowledge` to `+orders/ack`. The table of rule 3 in §3 names it.
- `tariff` says too whether anything can be bought (`is_on_sale`). The board prints that in the line above the prices,
  and the web shows both lines as one.
- The members, the voices and the pools are null in the list of all factions, and so are the receipts. Staff read no
  receipts of anybody else, because `+standing` shows them none.
- The voices go to members and staff, the levels and the pools to officers and staff, as `+faction` has it.
- `tickets` stays the reader's own: those they opened and those they are assigned. A `ticket_id` of anybody else's gets no
  row, for staff too, who have `+jobs`. A thread has 32 rows at most.
- `who` in `votes` is null for a voter who is dark to the facilitator, as the command says "Someone".
- Staff read `is_hidden` on a faction (B-551).
- Two new sample files, `port_network_faction.json` and `port_operations_ticket.json`, because the two whole samples name
  neither a faction nor a ticket.

### 3.12b CL.29b — notes and law receipts

Found while CL.30 was built: a note has Edit and Delete on its row, and a law receipt has Preview and File Report. So
the two are no reading matter, and the text parsers behind those buttons need a feed.

| Section | Field | Who knows it | Note |
|---|---|---|---|
| `notes` of `port.operations` | `rows[]` {`category`, `text`, `is_approved`, `can_edit`, `can_delete`} | `own_notes` in `crates/mush-jobs/src/commands.rs`, which reads what `+notes` prints | the reader's own. A note that is for staff only stays out |
| `law_receipts` of `port.network` | `rows[]` {`quote_id`, `role`, `counterparty`, `good`, `quantity`, the port, `at_ic`, `is_reported`, `can_report`, `hands_over_goods`} | `receipts_of` and `report_terms` in `T/port/law_report.rs`, which `+law` and `+law/report` ask | the reader's own side of each sale |

**Built, with these differences:**
- A note has no number, so none is sent. Its category is its key.
- The check of `+note` is one for an edit and a deletion. It can refuse for two reasons: the category is one that nobody can
  type any more, or a staff member has an open and a hidden note of that category.
- A hidden note stays out for staff too, although `+notes` prints a staff member's own.
- The time of a sale is `at_ic`, because the receipt keeps the IC clock alone.
- `counterparty` is null for a sale that cannot be reported. `+law` names nobody, and only the preview of `+law/report` does.
- What a report pays is not sent, because the preview does not say it. What the preview does say, that a buyer hands over
  the goods, is `hands_over_goods`.
- The check behind `go` asks more than the preview: the port needs an authority that takes the report. `can_report` asks
  it all. It cannot know of an act of the reader's that has not settled.
- The table of gates (§3, rule 3) is not on this branch. The merge owes it three rows:
  `port.network/law_receipts/can_report`, held by `port_feed_gates_match_the_commands` in
  `domain_economy/port_feed_gates_law.rs`, and `port.operations/notes/can_edit` and `/can_delete`, held by
  `own_notes_are_those_of_the_character_and_say_what_the_note_command_would` in `crates/mush-jobs/tests/jobs.rs`.

### 3.13 CL.42 — the wire in one place

`party` had to copy the rules of the port feeds, because `mush-party` has no edge to tacsim (CL.27). The four new
feeds would each make another copy. So the part that knows nothing of ports moves first, to a new file
`crates/mush-core/src/panel_wire.rs`, beside `panel_changes.rs`.

| What moves | Where it is now |
|---|---|
| the sections of a request, and the check of their names | `Sections:34` in `T/port_feed_wire.rs` |
| the closed parameters, 256 bytes at most, from a player who is still there | `decode_closed_params:1789` in `T/client_sync.rs` |
| the header, with `params` and `revisions` | `FeedFrame:156` in `T/port_feed_wire.rs` |
| a list that can be cut, and a text that can be cut | `capped:246`, `preview:264` in the same file |
| the cut of a frame that is too large, and the answer | `fit_frame:275`, `panel_reply:221` in the same file |

What names a port, a venue, a site, a person or an organization stays in tacsim. `mush-party` deletes its copy. No
frame changes.

**Test:** the unit tests of `port_feed_wire.rs` move along. Every sample file stays as it is. The two tests of CL.27
that hold the copy to the original go.

**Built, with these differences:**
- The frame of a feed that is switched off and the mark of a list whose record does not read (`disabled_frame`,
  `marked`) moved too. Neither knows of ports, and a new feed needs both.
- The shared header has `started_utc`, so the four new feeds send it. The answers of `party` never had it, and
  `panel.rs` takes it out again, because this unit changes no frame.
- The head of `panel_wire.rs` shows the authors of the four new feeds how to use it.

**For the four new feeds:** rule 3 above holds in the crate of each. Its table test stands beside its own tests, and
its sample file is new: `home.json`, `atlas_travel.json`, `campaign.json`, `build.json`. A client keeps them in the
same store as the port feeds (CL.20).

**A flag may cover less than the command checks, for two reasons only.** The rest of the check would build something or
needs the act itself: `can_build`, `can_watch`, `can_replay`. Or the rest would give away what the command tells only to
somebody who tries: `can_activate` and `can_lock` (§3.16), `can_discover` and `can_refit` (§3.18). The table test names
each of the seven. The window shows the sentence when the server refuses all the same.

**A frame also speaks by what it stops saying, and by when the hint comes.** So a row that ends because of somebody
else is held against the same question as a field: may this reader know that it happened? The order to wait for
somebody (§3.15) and a covert theft report (§3.19) are the two cases found so far.

### 3.14 CL.43 — `home`

New file `crates/mush-housing/src/panel.rs`. The crate has `mush-proto` and `mush-economy` already. Functions are in
`commands.rs` of that crate unless named.

| Section | Field | Who knows it | Note |
|---|---|---|---|
| `homes`, where the reader is a tenant | `tenancy_id`, `property`, `status`, `tenants[]`, `guests[]`, `max_guests` | `cmd_home:1941`, `property_name:1797`; `live_tenancies_of_tenant:602` in `module.rs`; `MAX_GUESTS:38` in `record.rs` | every person with number and name, so that the button names the guest by number |
| | `funding` {`kind`, `standing`, `contract_id`, `obligation_id`, `is_accepted`} | `assessment_word:1806`; `is_pending_lease:64` in `econ.rs` | the rent is a row of `port.finance` `obligations`. The level behind the word stays staff's |
| | `inspection` {`who`, `when`}, `is_with_staff` | `render_tenancy:1825` | the second says that staff were asked to decide. Both clients drop that line today. It has no date: `StoryWindow:557` in `record.rs` keeps the number of the rent period in which it opened, and no time |
| | `can_admit_guest` | inside `cmd_guest:2195`; `add_guest:931` in `record.rs` | sending a guest away has no check of its own |
| | `can_leave`, `leaving_ends_it_for_all` | `my_tenancy:2025`, `home_leave:2134`, `is_rent_payer:2096` | for the second press: moving out cannot be undone |
| | `is_under_review` | `is_quarantined_tenancy:496` in `module.rs` | then only this, the number and the name are sent |
| `guest_of` | the name of the place | `guest_line:424` | nothing about who lives there. A home under review is left out |

- **`+guest` finds a player by their bare name from anywhere,** as `page` does, in the same unit. It asks
  `resolve_player:864` in `crates/mush-core/src/world.rs` when `match_object` finds nobody, and not in its place: only
  `match_object` reads `#123`, and that is what the button sends.
- **`+home` prints `@tenancy/resolve` to staff alone.** Today it names that command to the tenant, who may not use it.
- Staff and landlords read nothing more here. They have `@tenancy` and `@property`.

**Test:** `crates/mush-housing/tests/e5b.rs`: the tenant who pays, another tenant, a guest and a stranger each read
what `+home` tells them, and a home under review.

**Built, with these differences:**
- **There is no `can_leave`.** `+home/leave` refuses nobody who lives there, so the flag would always be true. As for
  sending a guest away, the page says that there is no check. `leaving_ends_it_for_all` is about the other tenants, so
  it is false for somebody who lives alone.
- **There is no `is_accepted` in `funding`.** A tenancy is live only when its lease is in force and its rent is bound
  (`activate_lease` in `econ.rs`), and the section has live ones alone, as `+home` has.
- **A hint compares the row.** `put_tenancy` runs too when somebody's level of support changes, which is staff's to know,
  and a hint for each write would tell the other tenants of it. So a reader is told only when their own row comes, goes
  or reads differently.
- **Two more writers mark `homes`,** because `standing` goes by them: `put_assess`, which counts the periods that a plan
  is old, and `put_property`, for the tier.
- **`+guest` asks `resolve_player` first** and then `match_object`, which still reads `#123`. The other way round, "Ann"
  would have let in an Annabel who stands in the room.
- **`+guest remove` takes the number of a guest who is gone from the game.** Such a guest still takes one of the 16
  places, and the feed sends them with a `name` that is null. The command answered "No such player."
- `@tenancy/show` prints the same lines as `+home`, so a landlord's officer does not read `@tenancy/resolve` there
  any more either. A tenant and an officer read that staff were asked to decide.
- The line about the last notice ("waiting for you") is not in the feed. It is there only while the tenant is away.

### 3.15 CL.44 — `atlas.travel`

New file `crates/mush-atlas/src/travel_panel.rs`. The feed `atlas.map` is another kind of thing: a grid that is
pushed. Functions are in `travel.rs` of that crate unless named.

| Section | Field | Who knows it | Note |
|---|---|---|---|
| `journey`, or null | `kind` `road`, `vehicle`, `ship` or `stranded`; `vehicle`, `way`, `at`, `next` {`name`, `due_ic`}, `arrival_ic` | `journey_of:564`, `position_line:3172`, `here:372`, `next_due:366`, `arrival_at:360`; `stranded_on:367`, `aboard_line:336` in `travel_cmd.rs` | of a ship only kind and name. Her passage is in `port.trade` `ship` |
| | `held` {`by_name`, `since_ic`} | `HoldReason:209` | |
| | `destination` | `destination:394` | the reader's own alone |
| | `can_cancel`, `turns_back` | inside `cmd_travel:134` in `travel_cmd.rs`; `abort:1997` | false for a passenger: the journey is the vehicle's. `turns_back` is true before the first checkpoint. After it, stopping leaves them on the road |
| `watch` | `watching` {`checkpoint`, `ways[]`}, `can_end` | `watches:539`, `end_watch:2737` | |
| | `checkpoints[]` {`name`, `ways[]`, `can_watch`} | `watchable:489` in `travel_cmd.rs`; `begin_watch:2817` | false while the reader watches one |
| | `waiting_for`; `holding[]` {`id`, `name`, `at`, `by` `intercept` or `stakeout`, `ends_utc`, `can_release`} | `intercepts:543`. What is held has three sources: the journeys whose `HoldReason:209` names the reader, with the start in `intercept_hold_started:558`; and `held_by:497` with `held_since_real:499` of a bus at its stop. `intercept_release:821` in `travel_cmd.rs` | **no command reads these back,** so a client forgets them with a reload. A hold by `+intercept` ends by itself after 600 s (`MAX_INTERCEPT_HOLD_REAL_S:81`), on the road and at the stop. **A hold by a stakeout does not:** it lasts while somebody stays at the checkpoint (`sweep_patches:2604`), and `ends_utc` is null. The help must say both |
| | `vehicle_here` {`id`, `name`, `can_hold`} | `vehicle_here:276`, `cmd_intercept:697` in `travel_cmd.rs` | |

- **Three things that no frame may say:** where another traveler goes, that a hidden road exists, and whether the
  person one waits for is under way. The order to wait is repeated and nothing else.
- **So the order to wait outlives the journey,** which is a change of this unit. Today `retire:2089` drops every order
  to wait for somebody whose journey ends. A `waiting_for` that turns null would then say "they were traveling, and have
  just stopped", and `+intercept` takes the full name of any player who is not hidden, wherever they are. From this unit
  on the order ends by the one who waits: a release, another order, a step out of the room, a hold that lands, going
  offline. Then it does what its own sentence says: "if it comes this way, you stop it."
- The hooks of scenes, tactics and custody need a `Ctx`, so `can_watch` cannot ask them.
- `+stakeout` takes the whole name of a checkpoint before a part of another's (`matches_name:124` in `travel_cmd.rs`).
- **When a pack brings a road that players can take,** its desk comes back with a third section, `routes` {`place`, `mode`, `way`, `takes_utc_secs`,
  `leaves_from`, `can_depart`}, from `options_from:3393` and `route_real_s:3515`. Its test needs a pack with a road.

**Test:** `crates/mush-atlas/tests/travel.rs`, on the tour of the starting lot: a passenger, a player who watches a
checkpoint and holds the bus, which has no end, a player who blocks the bus at its stop, which has one, and a stranger.
And B waits for A, and A arrives somewhere else: the `watch` of B and its revision stay as they were.

**Built, with these differences:**
- **There is no `can_end` and no `can_release`.** Only the hooks of a move can refuse `+stakeout/end` to somebody who
  watches, or `+intercept/release` to somebody who holds a traveler on foot, and the feed cannot ask them. Both flags
  would always be true, like `can_leave` of `home`. The page says so, and that a client shows the line of a refusal.
- **`+intercept/release` ends one's own order first, whoever holds the other by then,** so that `waiting_for` can
  always be ended. It takes whatever one waits for or holds, the vehicle of a hidden road too, so that every row can
  be ended.
- **A hold is of somebody who stands there.** When its maker leaves a checkpoint where somebody else stays, the hold is that
  one's from then on, with the row, and they can end it (2026-12-24). It went on in the name of the first, who could let the
  traveler go from anywhere and learned by the answer whether they still stood there. A hidden person gets it only when
  nobody else stays, and is `Someone` to whoever may not see them.
- **`vehicle_here` names the vehicles of public roads alone,** and to staff every one, as `+intercept` does. `+travel`
  takes the same function now, so it no longer names the vehicle of a hidden road.
- **`can_watch` does not say that too many watch already.** That is 256 for the whole world, and the frame of a stranger
  would change with it. So it leaves this out besides the hooks.
- **Blocking a vehicle spends the order to wait for it,** or the order would still stand when it is let go. And
  `+intercept/release` finds whom one waits for when they have hidden since.
- **`+intercept` says of a vehicle that is stopped on the road where one stands that it is already stopped.** It used to
  wait for it, and `can_hold` would have had no command to agree with.
- **Those aboard get a hint for `watch` too** with each change of the journey, because nobody can go and watch a
  checkpoint while they are under way.
- **That a ship leaves or docks gives no hint here.** `mush-sim` has no event for it, and `port.trade/ship` tells it.
- There are two samples, `atlas_travel.json` and `atlas_travel_passenger.json`, because nobody rides and watches at
  once. No shipped road can be walked, so the `road` and `stranded` rows are in the tests alone.
- **Not repaired, because no pack has a road where it can happen:** whoever stops twice on one road is counted from
  where they set out the second time, in `+travel/status` and in `at`. The description of a checkpoint's room names
  every road that passes it, a hidden one too.

### 3.16 CL.45 — `campaign`

New file `crates/mush-campaign/src/panel.rs`. The crate needs `mush-proto` as an ordinary dependency, and the comment
in its `Cargo.toml` changes. `mush-sim` brings it in already. The feed is not called `operations`, because
`port.operations` exists. Two parts, in this order. Functions are in `commands.rs` for a, and in `seatcmd.rs` for b,
unless named.

| Part | Field | Who knows it | Note |
|---|---|---|---|
| **a. `operations`** | `id`, `lens` `notice` or `plan`, `opens_ic`, `closes_ic`, `notice_ic` | `lens_for:119`, `render:181` in `render.rs`; `OperationDoc:1037` in `record.rs` | the lens decides which fields a reader gets, but for the next one |
| | `declarer`, or null | `announces_issuer:165` in `render.rs` | a reader of the plan gets it. **A reader of the notice gets it only when the operation is public or its terms say so,** and `op_declare:341` sets "no". Who comes for them is what a defender must not get for free. Null then, and the page says why |
| | `state`, `objective`, `legal_targets[]`, `unit_count`, `stake_count`, `bond_state` `none`, `not_placed` or `reserved`, `paused_text`, `pending_count` | `render:181` in `render.rs` | for a reader of the plan, as `@op/full` prints them. `pending_count` is what is still outstanding while the operation is settled. The numbers of the bond's account and of its hold, which `@op/full` prints too, stay with `terms` |
| | `units[]` | `may_commit_unit:139` | those that the reader commands. The others stay unnamed, as today |
| | `terms`, with the bond's amount and who gets it | `apply_field:696`; `live_hold:115` in `bond.rs` | the declarer and staff. `@op/full` prints them too from then on |
| | `can_amend`, `can_activate`, `can_join`, `can_withdraw`, `can_concede`, `can_drop` | inside `op_terms:441`, `op_activate:890`, `op_join:985`, `op_withdraw:1113`, `op_resolve:1161`, beside `may_amend:113`, `may_roster:125` and `may_resolve:175` | |
| | header: `can_declare`, `live_count`, `max_live` | inside `op_declare:341`; `live_operations_for:303` in `store.rs` | |
| **b. `seats`** | `operation_id`, `seat_id`, `unit_name`, `npc_name`, `station`, `mission_order`, `expires_ic` | `seat_list:373` | who is asked to consent reads what they consent to. `+seat/list` prints it too from then on |
| | `state` `open`, `taken`, `yours` or `driving` | `audit_is:91` in `seatstate.rs`; `active_grant_of:805` | whose a taken seat is stays secret. This ends B-341. The row that says `driving` is built from the reader's grant, and not from the list of offers |
| | `can_accept`, `can_activate`, `can_leave` | inside `seat_accept:432`, `seat_activate:551`, `seat_leave:779`; `may_take_seat:133`, `roster_locked:543` | |
| **b. `muster`,** with the parameter `operation` | `is_locked`, `vacancies`, `slots[]` {`unit`, `station`, `filled_by`}, `can_lock` | `cmd_muster:991`; `take_muster:196` in `seatstate.rs` | only the units that the reader commands |

- **Two gates say less than their command, so that they give nothing away.** `can_activate` covers what the driver
  knows: their own grant, its time, an open roster. That the unit is not at its place yet, or that somebody else holds
  the station, stays for the refusal. Asked for silently, the flag would tell when a hidden unit arrives. `can_lock`
  leaves out the check that two seats belong to one account, because it would tell who plays whom.
- **A declarer can drop an operation that was never activated,** with `@op/resolve <id>=abort`, and `can_drop` says so.
  Today `may_resolve:175` keeps that word for staff, and a player with 32 operations is told to abandon one first
  (`op_declare:341`). Before the activation no money is reserved and no defender was told.
- **A defender whom the terms name, and anybody of a public operation, reads the notice from `@op/activate` on,** and not
  while the operation is only declared (2026-12-24). They could not tell a draft from a real one, its hours still moved, and a
  dropped draft stayed in their list. The feed, `@op/show`, `@op/list` and the hints ask one lens, so they agree. The
  chronicle keeps a dropped draft for staff. Seats are as they were: whoever is offered one learns of the operation by
  the offer, because a crew is found before the activation.
- **`can_accept` is true again for a seat whose taker the server has forgotten.** That list is in memory and is lost
  with a restart.
- **`seat_list` leaves out** an offer that has lapsed and an operation that is over, **but never the seat that the
  reader drives.** `expire_grants:429` in `seatstate.rs` ends a lapsed offer's grant only while nobody drives on it. A
  driven seat goes on, and its row is the only place with Leave. An offer stands 28 IC days and not 7
  (`SEAT_OFFER_TTL_SECS:44` in `seat.rs`): 7 IC days are 7 real hours. The notice of an operation is as long, so a seat
  that is offered at the declaration lapses about when the window opens.
- **A captain's ship** (Q-53-36). `mush-campaign` cannot ask tacsim who commands her, so the composition root gives it
  the rule, as it gives tacsim the operations (`crates/mush-composition/src/campaign_operations.rs`). **Three places
  ask it,** those that ask `perm::controls` today: `may_commit_unit:139`; `may_seat:91` in `seatcmd.rs`, by which the
  muster shows a unit; and the clause of `lens_for:119` for a unit that is committed. With the first alone the muster
  stays empty, and a new captain of a committed ship cannot take her out, because `op_withdraw:1113` wants a reader of
  the plan. `+seat/offer` asks `may_seat` of the NPC too, so it still takes an NPC that the player controls. This is a
  pull request of its own, and the feed does not wait for it.
- **When a pack authors kinds of formation,** the order of battle comes back with a third section, `formations`: the rows by
  `may_read_formation:1603`, the kinds that a pack authors, and why none can be made.
- The Isidis operation is one of these records too. Both feeds send its number, so that a client can draw it once.

**Test:** `crates/mush-campaign/tests/e7c9.rs` for a: the declarer, a side, a defender and a stranger each read what
`@op/full` tells them, but for the two numbers of the bond. The defender's operation does not announce its issuer, and
their row names nobody. `e7c10.rs` for b: the driver, somebody else to whom the seat was offered, a restart, a unit
that is not at its place yet, and an offer that lapses while its seat is driven: the row stays, with `can_leave`. For
the captain's ship: she is committed, she stands in the muster, and her next captain withdraws her.

**Part a is built, 2026-12-23, with these differences:**
- **The captain's ship is not in it.** The table in §1.3 names CL.45a for it. The list in §7.1 and the text above make it
  a pull request of its own after part b, because it needs `crates/mush-composition/` and writes in the files of b.
- `terms` has `other_readers` too. A visibility keeps the defenders of the time when it was set, so somebody who was
  taken off the list still reads the notice, and no command said so.
- `@op/terms` takes any number for a side or a defender. So a name in `terms` is null when the reader could not learn it
  otherwise, or a declarer would read the names of hidden things by counting.
- `can_activate` of an operation covers the money too: `may_place_hold` in `crates/mush-economy/src/api.rs` asks what the
  placement of the hold asks. It leaves out the approval that an account's own rule can ask for, because the act itself
  files that request.
- `@op/activate` did not keep that request: it answered that the account could not fund the bond, and a refused command
  writes nothing. It now says the number of the request, that nothing is reserved, and to use the command again once the
  request is approved. When the economy keeps no more open requests of that player or for that account, it says that.
- `can_declare` covers a full world too. The mint could not make room when one finished operation still had a driven seat
  and another could go. It can now.
- An operation that is being settled refuses to be conceded with a sentence of its own. The old one said that staff had been
  told why, which was not so.
- `@op/full` prints the terms on one line for whoever may set them, and the amount of the bond and who gets it on the
  line of the bond, where both clients already show it. The answer of `@op/activate` names them too.
- Of a notice the feed does not say that the operation is over, and neither does its place in the list: there the end of
  the window decides, and not the state.
- An operation that leaves the list because 64 newer ones are over is not hinted.
- The hidden organization that declared a public operation keeps its number and loses its name. `@op/show` prints that
  number to everybody already.

**Part b and the captain's ship are built, 2026-12-23, with these differences:**
- **They are commits of one branch, and the ship is one of its own.** The rule is `helm_holder` in `T/port/coop.rs`,
  which the bay and the field ask already, so nothing changes in tacsim. `CampaignLink` hands it to the
  campaign. The three places ask one function, `commands` in `crates/mush-campaign/src/captain.rs`.
- **An organization's ship has a captain only from the filing of a passage until she docks,** by that same rule. So
  nobody but staff, and whoever holds `force.command` on a formation that she is in, can commit one that lies in port with
  nothing filed, and a pilot who has docked her reads the plan no more. The declarer can always take her out.
- **A seat that was driven at a restart is open again too.** `+seat/accept` took only one that was not activated yet.
- `+seat/activate` on a seat whose taker is forgotten says to accept it again, and pages nobody.
- To activate the seat that one drives already is refused. Before the tick had seen it driven, the command said the
  same words and counted as done.
- `+seat/activate` asks first whose the seat is. Somebody else read "You are already driving that seat." of a driven one.
- **A seat that somebody gave up, or that was revoked, leaves the list.** It read as free, and nobody could accept it.
  The commander offers another.
- An offer whose operation is over cannot be accepted. The tick ended such a grant within a quarter of a minute.
- `+seat/list` keeps its line for each seat, because both clients read it until CL.58, and has the rest in a second one.
- The muster is asked for by the number of the operation, and is null when there is none that the reader may see. It
  counts at most 64 stations, and those of the reader's units alone, so that others do not push theirs out.
- `can_lock` leaves out one thing more: that somebody took a seat and does not drive it yet. The lock is refused then,
  because nobody can say whose seat it will be.
- A seat of an operation that a player may not read stays hidden from them, as before, also when `to:` names them. An
  operation that was just declared is one of those: only its declarer reads it.
- **A locked roster keeps the seats that were driven when it was locked.** A restart would else end each of them for
  good, because a lock is never opened. Whoever takes one up again must have no other station on the roster by their
  account, which is what the lock made sure of, and no other of those seats, or the first to come back could take them
  all. **Such a seat may be taken up again as long as the operation runs, also when its offer has lapsed meanwhile**
  (2026-12-24), because nobody can offer it again. The lock notes which seat was driven at each station, because two may be taken at one.
- **A second `+muster/lock` on a locked roster is refused** (2026-12-24), and `can_lock` is false then. It took a new count,
  and after a restart that shut out every driver who had not come back yet.
- **Whoever lost their connection and comes back can activate their seat again.** The epoch of a grant that the tick had
  seen driven refused them until somebody revoked it, so no gate compares it any more: the focus says who drives.
- The tick notes a seat as driven only when somebody drives it. The lease of its NPC, by which it went, outlives a
  restart and every driver.
- A driven seat whose offer lapsed was ended by the tick at a station of several channels. It stays now, as this section
  wants.

### 3.17 CL.46 — `build`

New file `crates/mush-worldgen/src/panel.rs`. The feed `worldgen.draft` is something else: it is pushed to staff who
use `@gen`. Functions are in `proposal.rs` of that crate, or in `hydrate.rs` of `mush-atlas` where the table says so.

| Section | Field | Who knows it | Note |
|---|---|---|---|
| `proposals`, the reader's own. With the parameter `proposal_id`, one of them whole | `id`, `status`, `status_text`, `kind`, `brief`, `request_id`, `cost_usd`, `rounds`, `model` | `ProposalRec:295`, which `show_lines:1912` prints | `status_text` is why it failed or needs work. The list sends a preview of the brief |
| | `pack` {`id`, `version`, `entries[]`}, `changes[]`, `findings[]` {`text`, `is_blocking`} | the same | |
| | `questions[]` {`number`, `text`, `answer`}, `feedback[]` | the same | |
| | `can_answer`, `can_send_feedback`, `can_build`, `can_withdraw` | inside `answer:1418`, `feedback:1506`, `go:1626`, `withdraw:1558` | `can_build` says that it is ready. The ground can have changed since, and then the command still refuses |
| `standing` | `cap`, `used`, `strikes`, `requests[]` {`id`, `kind`, `place`, `state`, `reason`, `proposal_id`} | `standing_lines:464`, `cap_of:451` in `hydrate.rs` | |
| `places` | `name`, `used`, `allowed`, `is_here`, `can_place` | inside `request:724` in `hydrate.rs`; `check_player_create_gates:847` | only neighborhoods that take sites. Today that is one, the OOC Area, with one site for the whole world |
| header | the longest brief and the longest answer | the limits of the two acts | the clients cut both at 400 characters. The server takes 4,096 and 1,024 bytes |

- Questions, findings and the names in a pack are the words of a model or of a player. The page says so.
- `mush-atlas` tells `mush-worldgen` when a request changes, through one more hook in `AtlasHooks:1802`.

**Test:** `crates/mush-worldgen/tests/plan.rs`: a proposal that failed, one with a question that holds a dash, and one
of another player.

**Built 2026-12-24, with these differences:**
- **`can_answer` is in the row of each question,** and not in that of the proposal. To answer again is a round of
  feedback, and the first answer is none, so two questions of one proposal can have two answers.
- **The list has no `pack`, `changes`, `findings`, `questions` or `feedback`,** which are null there. The rows of
  `changes` say what each entry becomes, and leave out what stays.
- **A place has an `id` too,** the word that `+build/place` takes for it. The command looks for a region, a locality and
  then a neighborhood of the name, so a name alone can miss.
- A request has `ticket_id` too, because the words of a reviewer who wants changes are in that ticket and nowhere else.
  A proposal has `from_pack`, or what staff propose from a pack would have neither a kind nor a brief. `+build/status`
  and `+build/show` print both.
- **A proposal that nobody touched for a week does not count in `places`.** `+build/place` drops those of everybody
  before it looks, and only a new proposal does that. With one site for the whole world, one forgotten proposal would
  have kept the button off for all players for good.
- The header has `max_brief_bytes` 4,096 and not the 8,192 of `MAX_BRIEF_BYTES`: each request of `+build/place` goes
  through `mush-atlas`, which takes no more.
- Staff read only their own here too. `+build/show` reads them everybody's.
- The check that an old staff proposal is built by somebody who is still staff comes before the look at the ground now.
  Somebody who may not build it could turn it from ready to "needs work" by trying.
- An answer or a feedback that the proposal cannot take is refused for that before its length is looked at.
- A request that leaves the list because 64 newer ones are over is told as well.
- `gated`, which writes a flag and its reason, moved from the `campaign` feed to `panel_wire.rs`.

### 3.18 CL.47 — `port.network`: the relay foundry, the relief cruiser, the Isidis operation

Two parts. Both need `PortNetworkQuery:129` in `T/port_network_feed/` to take the read context, as `port.fleet`
does, to read the foundry's book and the checks of a job. That change goes first, in a small pull request that changes
no frame, by whoever starts first.

| Part | Field | Who knows it | Note |
|---|---|---|---|
| **a. `relay_foundry`** | `is_commissioned`, `is_ready`, `facility`, `place`, `owner` | `current:228`, `ready:242` in `T/relay_foundry.rs` | everybody |
| | `blanks` {`stock_issued`, `received`, `issued`, `limit`, `fabricated`}, `can_issue_stock` | `book:580`, `installable:125`, and inside `command:1099`, in `T/relay_foundry.rs` | an official who stands there, by `authorized:262`. Null for everybody else |
| | `pairs[]` {`order_id`, `state`, `can_collect`, `halves[]` {`id`, `place_name`, `is_aboard`, `can_load`, `can_unload`}} | inside `collect:943`, `freight:1050` in `T/relay_foundry.rs` | the reader's own pairs and nobody else's. No command shows them today |
| | `mount_here` {`half_id`, `name`, `can_discover`}, or null | inside `discover:1458` in `T/relay_foundry.rs`; `look_at:151` in `crates/mush-core/src/commands/look.rs` | a half that stands installed in the reader's room, when `look` at its mount shows it to them. **Not a word about the other half,** where it is or whether it is up. `can_discover` does not say either that the pair is not complete: that stays for the refusal |
| **a. `relay_fleet`** | `hull`, `steps_done`, `step_count`, `payments` {`made`, `needed`, `unit_minor`, `next_ic`}, `consent_given`, `is_refitted`, `is_mounted`, `is_relaying`, `repair_text` | `current:48`, `progress:25`, `mounted:506`, `active:526`, `clock_ok:129` in `T/relay_mobile.rs` | everybody. `next_ic` goes to those who act for the Fleet, and says that the next payment is authorized |
| | `can_fund`, `can_consent`, `can_remove`; `refits[]` {`order_id`, `can_refit`} | inside `command:398` in `T/relay_mobile.rs`; `fit_mobile:1587`, `remove_mobile:1741` in `T/relay_foundry.rs` | |
| **b. `isidis_operation`** | `operation` {`id`, `phase`, `declarer`, `defenders[]`, `declared_ic`, `opens_ic`, `closes_ic`, `outcome`}, `stake_text`, `holder` | `page:272`, `stake:133`, `holder_line:153` in `T/op_page.rs`; `status:111` in `T/isidis_op.rs` | everybody, as `+operation`. `phase` is `notice`, `open`, `settling` or `decided` |
| | `tank_farm` {`good`, `level_t`, `read_ic_day`, `target_t`}, `clocks[]` {`title`, `side`, `filled`, `segments`} | `arm:305` in `T/stockpile.rs`; `review_clock:119`, `hold_clock:125` in `T/concession.rs` | the level is the one of the last reading, and the page calls it "now" |
| | `work[]`, `bid` {`listing_id`, `remaining`, `unit_price_minor`, `venue`, `can_sell`} | `work_lines:215`, `bid_line:518` in `T/op_page.rs`; the rows and checks of CL.24; `bid_take:2657` in `crates/mush-market/src/trade.rs` | `work[]` has the form of `port.jobs` `board`, and that one gets `for_operation` |
| | `past[]` {`id`, `declared_ic`, `outcome`} | `IsidisOp:64` in `T/isidis_op.rs` | 16 at most |

- Why a declaration was refused is for staff, and stays out.
- **How many private pairs there are is a secret.** So `limit` goes with the officials' part. The commands give one
  answer to a number that does not exist and to a half that is somebody else's. Today the two differ
  (`discover:1458` in `T/relay_foundry.rs`), so numbers can be tried.
- **Where the other half of a pair stands is a secret too.** No command tells it to a stranger, and `relays` leaves out
  every private pair that the reader may not discover (`discoverable:136` in `crates/mush-propagation/src/access.rs`).

**Test:** the tests in `T/relay_foundry.rs` for a, with an official, the owner of a pair and a stranger. The stranger
stands at one end of a finished pair, and the other place is not in their frame.
`domain_economy/op7_operation.rs` for b, through the notice, the window and the result.

**Part a is built, with these differences:**
- `order_id` is `work_order`, the word that the commands take. The number has 64 bits, and a JSON number loses its end.
- `mount_here` is a list, `mounts_here`. Halves of several pairs can stand in one room, and each has its Discover.
- A pair has two states, `to_collect` and `collected`, and each half says `is_installed`. A half can be sold, so a pair can
  have two owners. A state of the whole pair would tell one of them what the other did.
- So a pair is in the list of everybody who has it to collect or holds the title of a half of it, with their own halves
  alone. `can_collect` is null once it is collected. Staff read only their own, though each command takes them for the owner.
- **`is_relaying` is not for everybody.** `+relayfleet` does not print it. The other half of that pair stands at the Lunar
  dock, where everybody can look at it. While the pair is aboard it goes to those who act for the Fleet or may know of
  the link, by `discoverable:136`.
- `can_refit` leaves out that the registry is full, because that tells how many private pairs there are. It is the seventh
  flag that covers less than its command (§3.13). `refits` has rows for the cruiser's commander alone.
- When the relay registry does not agree with the world, the commands said which pair is at fault. Now they say that it
  needs repair, and the log has the rest.
- **The commands give one answer now** to a number that nothing has and to somebody else's half: `/discover`, `/install`,
  `/collect` and `+relayfleet/refit` did not. `/load` and `/unload` did already. `/discover` takes a half only when `look`
  at its mount shows it, or a number could be tried for a hidden one. It also took the number of the other half, which
  told whoever tried it which number that is. `/refit` asks for the command of the cruiser first.
- `/claim` refuses an order whose pair is claimed already. Before, the repeat stayed among the proposals, and the next
  claim of somebody else sent the first owner a hint.
- `/load` says of a full bay what `+tv/lease` says of it.
- A discovery gives the owner no hint, and changes nothing in their row.
- The gates are rows of `gate_table.rs`, and `port_feed_gates_match_the_commands` in
  `crates/tacsim/tests/domain_world/port_feed_gates_relay.rs` holds them to the commands. There is one such test for
  each group of sections, and not one for all (§3, rule 3).
- One new sample file, `port_network_foundry.json`.

**Part b is built, with these differences:**
- `outcome` is null until the operation is decided. While it settles the campaign can still abort it, and the arm at
  Isidis waits for the same reason (doc 50b, item 4). `+operation` calls it decided already then, and when it has no outcome
  yet it says that nothing changed at Isidis. That is a fault of the page, and it stays for now.
- `holder` is `side`, `name`, `since_ic` and `terms_text`. `outcome` and `side` have the words of the record, `republic`,
  `freeport` and `none`.
- `for_operation` is the number of the operation, and null on every other job. The tag in the text of the board asks the
  same function.
- A row of `work` is a row of the board with the port of that board on it. The jobs come from the records of the Freeport's
  arm, without the board of any port, and are in the order of the board.
- The page says of each escort where to take it, but `+escort/accept` takes one from anywhere. So `can_take` can be true
  there from another port. A haul says no, and where its goods wait.
- `bid` has the buyer and the good too, which the page names. `work` is empty and `bid` null once the window closes, as on the
  page.
- `can_sell` is for a sale of all that the bid takes, `+market/sell <listing_id>=all`. `bid_take` covers half of what that
  command checks. So the checks of `sell_into_bid` up to the contract left the act, and `may_sell_all` in
  `crates/mush-market/src/trade.rs` asks them all. Then it asks `may_offer_contract` in
  `crates/mush-economy/src/contract_live.rs` what the offer of the contract asks first: is the economy frozen, or have the
  seller or the buyer as many contracts as it allows? Last it asks whether the account of a house has room for one more
  escrow. It cannot know of an act of the reader's that has not settled.
- They read by a trait of their own, `Reads` in `crates/mush-inventory/src/reads.rs`, because the market has no edge to
  tacsim, where the other one is.
- `past` has the newest first, and the operation that is on or was last is not among them.
- The gates are rows of `gate_table.rs`, where a step `*haul` of a path takes the rows of one `kind`.
  `port_feed_gates_match_the_commands` in `domain_economy/op7_operation.rs` holds them to the commands, and the rest of the
  section to the page. One new sample file, `port_network_isidis.json`.

### 3.19 CL.48 — assets, vaults and unit grants

**First the fault, and it waits for nothing:** `@vault/close` refuses while goods lie in the vault, and it refuses a
ship's hold, a locker and the escrow of an order to everybody but staff. `mush-economy` cannot see goods, so the rule
comes in through a hook, as `MovePolicy:165` in `crates/mush-inventory/src/provider.rs` does. It lands before CL.28c
opens the same `commands.rs`, or as the first pull request of CL.28c.

Then three parts. a and b are sections of `port.finance`, one after the other, because the gates of both come out of
that one file. c is a section of `port.fleet`. Functions are in `crates/mush-economy/src/commands.rs` unless named.

| Part | Field | Who knows it | Note |
|---|---|---|---|
| **a. `vaults`** | `vault_id`, `name`, `kind` `hold`, `locker`, `scrap`, `order_escrow`, `lost_ship` or `other`; `hull`, `owner`, `status`, `has_goods`, `objects[]` with `can_withdraw`, `can_close` | `vault_show:4357`, `may_view_vault:900`; `vaults_of:224` in `snapshot.rs`; in `T/port/`: `hold_vault:480` in `ship.rs`, `is_locker:142` in `locker.rs`, `is_scrap_vault:758` in `bay_work/scrap.rs`, `is_works_escrow:537` in `works.rs` | by the owner's index, without the closed ones. Every desk that asks for one of the reader's vaults offers this list, so nobody types a number. A contract can name a vault of the other party, and `deposit_into[]` below brings that one |
| | `last_seen` of a lost ship | on the ground of a site, `ground_pose:850` in `T/surface/tow.rs`. Else the last point of her route that she reached: her journey stays in the book after it has failed (`get:770`, `cursor:486` in `crates/mush-sim/src/journey.rs`), and `waypoint_short:653` in `T/port/voyage.rs` names the point | the command names the room where the game keeps lost ships, not where she is. `sites:235` in `crates/mush-inventory/src/salvage.rs` knows only pairs of a ship and a vault |
| | `can_recover` on a row of `lots` (CL.28d) | `sites:235`; inside `salvage_recover:357` in `commands.rs` beside it | by Q-53-37 |
| **b. `assets`** | `object`, `kind`, `owner`, `lifecycle`, `is_frozen`, `assignment` {`to`, `purpose`, `until_utc`}, `stolen`, `encumbrance_count` | `asset_show:3970`, `asset_list:4089`, `may_view_asset:546`, `visible_encumbrances:3757`, `may_view_stolen_report:3912` | everybody who may see the asset, as the two commands tell them. Why it is frozen stays with staff |
| | `encumbrances[]` {kind, to whom, amount, `contract_id`} | the part of `asset_show:3970` that staff read; `render_encumbrance:4062` | staff, and whoever acts for the owner. **New:** the command tells an owner only how many there are. From then on `@asset/show` prints them to the owner too. Nobody else reads what an owner owes, not even who has the thing on loan |
| | `can_assign`, `can_unassign` | `authorize_asset:434` in `api.rs`, behind `asset_assign:3647` and `asset_unassign:3680` | the other acts by Q-53-38 |
| | `can_deposit`, `deposit_into[]` {`vault_id`, `name`, `contract_id`} | `resolve_custody_ops:1782` in `engine.rs`, which asks `authorize_vault:550` in `api.rs` and `may_deposit:348` in `custody.rs`; then `container_move:205` there | the thing is in the reader's hands, or lies beside them and is theirs. A ship and a rig are refused: they are placed, not carried. A vault of the other party is in the list when a live contract asks for this thing there (`custody_lock:365` in `snapshot.rs`), with the contract and without its name |
| **c. `unit_grants`** | `grant_id`, `capability`, `units[]`, `given_by`, `given_to`, `until_utc`, `is_expired`, `is_delegable`, `is_return_only`, `can_revoke` | `UnitAuthorityReader:114` in `crates/mush-org/src/unit_authority/reader.rs`, which a read context can ask; `name_of:536` in `T/port/coop.rs` | the giver, and the character it was given to. `@unitgrant/list` calls a grant "active" after its end |
| | `can_lend[]` {`unit`, `capabilities[]`, `parent_id`} | the same; `loans:274` in `T/port/equipment.rs` | what the reader can lend now. No client sends `parent=`, so lending a rented rig to a hired person is refused every time |

- **`assets` joins three sources,** and `may_view_asset:546` is asked of each row: the reader's own titles
  (`assets_of:174` in `snapshot.rs`); what is assigned to them, by an index that this unit adds beside
  `assets_by_owner:56`; and the titles of each organization in which they hold `asset.assign` or
  `asset.title.transfer`. The owner's index alone would lose the row of a captain whose ship was assigned to them.
  `@asset/list` looks at the first 1,024 titles of the world, and then says "No assets."
- A gate that the command takes from a hook, such as a hull held in the bay, asks the same hook: the context of a query
  holds the registry. It needs one small reader for a carry, as `can_perceive:651` in `crates/mush-core/src/module.rs`
  is one for sight.
- Staff get their own by right, and everything with `include_every_organization`, as accounts have it.
- `@unitgrant/list` keeps its words: the bot reads them (`crates/mush-bot/src/mine/detachment.rs:333`).
- The clients offer the permission "transfer or abandon title". Nothing in the game reads it, so it leaves the form.
- An organization can let somebody work on its ship without a unit grant. So an empty list does not mean "no
  permission", and the page says so. **Check Access stays, as a press.** The player picks a unit and a use, and the
  server answers in one sentence for title, grant and organization together (the request `Authorize`, `reader.rs:52`).
  The window shows the sentence as it came. As a field it would be six uses of every unit, for one question that is
  rarely asked.
- The pool ledger and the reservations of a vault get no field. They are only read, and `movable_qty` of `port.trade`
  already says how much is free.

**Part a as built.** The rules for a client are in [the feed page](../interface/08-panel-feeds.md#the-vaults). It differs
from the table above in this:

- **`name` is `vault_name`,** as in `lots`, and `hull` is `hull_id` with `hull_name`. The stores of a facility and the
  hopper of a rig are `other`.
- **A row of `lots` has `recover_into` and `lost_ship_id` beside `can_recover`.** The command asks for a ship and for a
  vault to bring the lot into, and which vaults it takes depends on where the player stands. All three are null for a lot
  that is not aboard a lost ship.
- **Q-53-37 is a rule of the command,** `admit_recovery` of `PortMovePolicy` in `T/port/market.rs`. Of the vault that the
  goods go into it asks what `@inv/move` asks. So a facility's stores at that port take them too, if they are the
  player's. Nothing leaves a ship under a charter of the Co-op, whose cargo the pilot has only when the charter ends. A lot
  that is held is refused at once, and with the reason.
- **`last_seen` goes by `may_see` of `T/port/ship.rs`.** Who may look into a hold for an organization and not see its ship
  knows that she is lost, and not where. A port that she left is named as a port, a waypoint by its full name.
- **`has_goods` needed an index.** `@vault/close` walked every pool in the game for one vault. The pools now have the
  index by place that CL.18 gave the lots.
- **A person is no content of a vault, nor is what they carry,** for the commands as for `objects`. The stores of a
  facility are backed by its room, so `@vault/show` listed what each visitor had in hand, and `@vault/withdraw` took it.
- **`can_close` of a vault that is no hold, locker, escrow or store** goes over the work orders in the game, as the
  command does. A player has a few such vaults at most: one for scrap at each workshop.
- **The event is `Written::Vault`,** beside those of CL.28c, with the vault as it was when it changes hands. Six writers
  tell of it: the three of the table in §4, the end of the object that a vault is in, a thing that is put in or taken
  out, and the closed sale of a ship with a core, which hands over her hold by itself.
- **While staff have a vault frozen, only staff close it.** Its owner reads why in the feed, and the command says the
  same (R1-03-04 of the second outside review, 2026-12-24).
- **Nothing is recovered out of a vault that is frozen or closed,** as `@inv/move` has it. Staff may.
- **A lost ship that staff put at a berth is not lost any more,** though her last journey still says that it failed. A
  pad on a site is the field, so a wreck there stays one. The hook that tells of her helm (`helm_changed`) marks
  `vaults` and `lots` for a ship whose journey failed or was diverted.
- **The command looks up the lost ship that is named, or those of the asker** (unit SF1). It knew the first 32 of the
  world, and no journey of a lost ship ends before staff or a tow bring her in, so the owner of the 33rd was refused.

**Part b as built.** The rules for a client are in [the feed page](../interface/08-panel-feeds.md#the-assets). It differs
from the table above in this:

- **One index serves two of the three sources:** `assets_with` in `snapshot.rs` has what a person holds title to or has
  assigned, the written-off last. The feed leaves those out, as `vaults` leaves out the closed, so `lifecycle` is
  `active` or `abandoned` there. The organizations are those in the reader's reach, and `views_asset_by_right`, which
  `may_view_asset` asks too, says of each of their titles whether the reader may see it.
- **A pilot of the Co-op has no row for the ship under their charter.** She is not assigned to them, and `@asset/show`
  knows no such asset for them. `coop` and `hulls` have her.
- **Who reads the claims** is `may_view_claims`: staff, and who acts for the owner, for an organization by the right to
  spend for it. An officer who may only assign its things reads how many claims there are.
- **`stolen` is the report itself** or null, and a claim has the `reason` of a dispute beside the fields of the table. The
  commands print both. `object` is `object_id` and `object_name`, and `is_personal` says whether the title is the reader's.
- **`can_unassign` is null for a thing that nobody has.** The command takes it all the same, and clears nothing.
- **`until_utc` ends nothing.** No rule reads the end of an assignment, and the page says so.
- **The event is `Written::Asset`,** beside that of the vaults. A closed action, such as the sale of a ship with a core,
  writes its titles itself, so the place where a post changes an asset notes how it was (`Delta::apply_to`). The feed
  makes the row of each player who is on before and after, and tells those to whom the two differ.
- **A custody provider says before a deposit whether it would make it** (`check_move_into`), as it does before a
  withdrawal since part a. That the simulation takes the thing is found out by the move alone.
- **Where a thing goes to is not told by a hint of `assets`.** It moves with the player, the thing, the vaults and the
  contracts, and the page says when to ask.
- **`deposit_into` has the escrow of an order too,** because the command takes it.
- **Whether `@asset/transfer` and `@asset/abandon` of a ship should refuse while cargo lies in her hold** is open with the
  owner. Nothing about it changed.

**Part c is built, with these differences:**
- **`can_lend` is a list with `rows`, `total` and `truncated`,** so that a frame that is too large can be cut there. It
  is the one `can_` that is no flag. The table of gates has it all the same, because the command must take each of its rows.
- One read answers the whole section, `UnitAuthorityRequest::Desk` in `reader.rs`. The six questions for each unit
  would each have checked and copied the record of all grants. The rules are the command's: what an issue proposes
  (`proposed`), what allows it (`prove_unit_grant` in `resolve.rs`) and what a revocation leaves (`revoked`) came out
  of `evaluate` without a change. A craft that is titled to the reader costs a pull about five more reads of the titles, so
  the limit for one craft in `cost_lane.rs` is 15 and no longer 10. `loans` in `equipment.rs` is not asked: Occator's loans are grants like the others.
- `can_lend` leaves out the right to transfer or abandon a title, the titles that are no ship and no rig, the units
  of an organization, which only `@unitgrant/json` can lend, and a grant over whatever an organization controls, which
  names no unit. The page says so.
- A grant can also be for whatever an organization controls, or for the leader of a mission. So `units` can be null,
  with `every_unit_of` and `except_units` beside it, and `given_to` can be of the kind `mission_leader`.
- A grant that was taken back is left out, though `@unitgrant/list` still prints it for a while. One that has ended
  stays, as `is_expired`. A grant whose title or parent is gone stays too, as the command has it, and the page sends the
  player to Check Access for that.
- The gates are held in `domain_economy/port_feed_gates_grants.rs`, in a world with a real lease.
  `dt_unit_authority.rs` has no rigs. The story of the hired person is that of `dt_preparation_plans.rs` beside it, whose crew
  is now lent the rig with the `parent_id` of the feed.

**Test:** `crates/mush-economy/tests/e3b2.rs` for the fault, with a locker full of goods. `port_feed_rules.rs` for a and
b, with a pilot of the Co-op, an owner, an assignee who owns nothing, and an officer. The assignee reads the count of
the claims and no creditor. A covert theft report changes neither their row nor their revision. A party to a contract
finds the other party's vault in `deposit_into[]`. For c, `dt_unit_authority.rs` in
`crates/mush-server/tests/split_boundary/`: a rented rig is lent to a hired person with the `parent_id` of the feed.

### 3.20 CL.49 — the last matches (`port.trade`, `simulator_history`)

New file `T/port_trade_feed/simulator_history.rs`.

| Field | Who knows it | Note |
|---|---|---|
| `match_id`, `outcome`, `outcome_text`, `mode`, `arena_ms`, `red_count`, `blue_count`, `ended_utc`, `you_flew` | `history:603` in `T/match_/mod.rs`; `HistoryRow:1420`, `outcome_words:1735`, `pilot_unit:1615`, `side_size:1637` in `T/match_/record.rs` | everybody who stands in the center. No pilot's name, no unit's number, never the seed. `you_flew` is for the reader alone |
| `can_replay` | inside `answer:1723` in `T/match_/replay.rs` | not ended by a restart, a replay was kept, and the reader watches no match. A ground that is not loaded is told only when that is known already |
| in a ship's own simulator: `label`, `outcome`, `elapsed_ms`, `score`, and no replay | `ShipSimHistoryRow:585` in `T/match_/ship_sim.rs` | |

It is a section of its own, because the web asks for `simulator` again on any line in the lobby.

**Test:** `domain_arena/replay.rs`: a hold match, one that a restart ended, one without a replay, and a ship's own bay.

**Built, with these differences:**
- The section has two arrays, `matches` in the center and `runs` in a ship's bay. The other one is null.
- `replay_blocked_text` stands beside `can_replay`, by rule 1 of §3. `replay_gate` in `replay.rs` decides both, and
  `SIM REPLAY` asks it first.
- Only a request that names the section gets it. An older client names none, and a new section must not make
  its requests dearer.
- The test of the matches is in `domain_arena/cockpit.rs`, where the rig is that plays one.

### 3.21 CL.50 — the legs of a voyage (`port.fleet`, `hulls`)

| Field | Who knows it |
|---|---|
| `voyage.legs[]` {`to_name`, `ic_secs`, `due_ic`, `is_done`} | `leg_secs:370`, `leg_due_at:517`, `cursor:486` in `crates/mush-sim/src/journey.rs`; `waypoint_short:653` in `T/port/voyage.rs`, as the line of a passage names them |
| `voyage.stopped_text` | `anomaly:496` in `journey.rs`, without the commands for staff that it names |

Whoever reads the row of the ship reads them. That is more than `@journey` allows: it asks for a seat on the bridge
(`crews:2818` in `crates/mush-sim/src/commands.rs`), so it tells a captain without one "No carrier journeys." about
their own ship under way.

**Plan and Depart of that desk get no field.** The game refuses a manual departure on every route that a pack has
(`refuse_manual_departure:67` in `T/composition/sim_routes.rs`). A ship leaves with `+ship/undock`, and the dry run is
`port.passage` (CL.7).

**Test:** `domain_world/voyage.rs`: a captain with no seat on the bridge, a ship that is stopped, and a passenger, who
reads none of it.

**As built.** The rules for a client are in [the feed page](../interface/08-panel-feeds.md#a-ship-and-her-crew).

- **A leg that is done has no `due_ic`.** When a picket holds her, the whole journey moves back, the legs behind her too,
  so the record no longer says when she passed them. So the card of CL.53 shows a time for the legs ahead and a mark for
  the others.
- **`stopped_text` is the reason alone.** The rest of the anomaly is commands, and the error that can stand in it in
  brackets names objects and commands of staff. How to recover the cargo is for `port.finance/vaults` to say (CL.48a).
- **A ship that was towed or placed at a port has neither,** though the record of the stopped journey stays.
- **`hulls` and `port.trade/ship` are counted at every stop and start** outside a waypoint and an arrival. The space
  tick told of a fight that disabled her or let her go. `passage_changes`, a new hook of `mush-sim`, tells of the rest:
  a journey that the clock stopped, a divert, and staff who place her or take her away. It is asked before the change, so
  the gallery of the berth that she leaves is told as well as that of the berth where she comes to lie, and so are the
  officers of an organization to whom she is lost or comes back by it. Not told: that a picket holds her, because her
  arrival then moves with every tick and nothing in the row says that she is held. Nor that staff wake or stand down the
  whole domain she is bound for (`write_journey_promotion` in `crates/mush-sim/src/tick.rs`), which holds and lets go of a
  ship the same way.

### 3.22 CL.51 — one letter (`mail`)

The query `mail.list` takes a `message_id` and then sends `message` {`id`, `from`, `to[]`, `sent_utc`, `subject`,
`body`, `reply_to`, `delivery_text`} beside the list. `message:240`, `entry:246` and `delivery_text:216` in
`crates/mush-mail/src/data.rs` know them, as `read_cmd:447` in `cmds.rs` prints them. Only a letter in the reader's own
box is sent. Asking does not mark it as read. The client still sends `@mail id:<n>` for that.

**Test:** `crates/mush-mail/tests/mail.rs`: a letter of somebody else, and one that stays unread.

**Built, with these differences:**
- One file more: `web_bridge.rs` in `crates/mush-gateway/src/`. Neither request of a web or Unity client could carry the
  `message_id`. `MailList` has only a folder, and a subscribe to `mail` dropped its `params`. It passes them on now, as
  for every other feed, so CL.62 asks with a subscribe. The terminal could send any parameter already.
- `message` is null for a letter that is not in the reader's box, and absent when none was asked for.
- `from` and each of `to` are `id` and `name`, as `from` is in `entries`.
- `letter` in `data.rs` decides who may read a letter, for the query and for `@mail <n>`.

## 4. How a client learns of a change

**One signal for every panel: `panel.changed`.** The data stays asked for. The signal says only which sections
changed for this reader.

```json
{
  "schema": { "id": "panel.changed", "version": 1, "retain": "latest" },
  "started_utc": 1797967200,
  "revisions": { "port.fleet/hulls": 12, "port.jobs/work": 3, "party/parties": 1 }
}
```

**On the server** (CL.19, new file `crates/mush-core/src/panel_changes.rs`):
1. A module registers each section by name and gets a handle. It marks a change with that handle and the reader. The
   count is kept in memory, for connected players only.
2. **The mark is made where the record is written,** beside the single writer (the table below). That writer knows
   whose record it is. A crate below tacsim does not know tacsim's sections. For its records tacsim listens to what
   that crate already tells: `ActionStateChanged` for goods, and an `EconomyObserver` for money
   (`on_economic_event` in `crates/mush-economy/src/observer.rs`). An account or a hold is told of beside it, by
   `on_written`, on each write.
3. **A hint is itself a fact.** Who gets one is decided by the function that decides who reads the row. The sender of
   an order gets none when it arrives, or the leak of B-482 is back.
4. A tick once a second **(provisional)** sends one keyframe to each reader with a mark. It holds every revision of
   theirs and not only the new ones, so only the last frame matters. `retain: "latest"` keeps exactly one for a
   resume (`retained_latest_feed:364` in `crates/mush-session/src/manager.rs`), as `tv.status` does today.
5. `started_utc` is when the server started. The counts begin again then.
6. The header of each port feed, and of `port.trade`, carries `revisions`: a number for each section it sends, from
   the same count. CL.19 adds it, because the count is its own.

**On a client** (CL.20):
1. Keep, for each section, the frame and its revision.
2. When a hint shows another number than the one held: if the section is on screen, ask for it. If not, mark it old.
   Compare for "different" and not for "larger".
   One section is asked for on a hint also when it is on no screen: `active_fields`, for the void offer (CL.38a).
3. **Ask at four moments and no other:** when a tab opens, right after the player's own act, on a hint, and once when
   a time on screen has passed. There are no timers.
4. An act that ends in a later tick, such as a purchase or a bay job, is shown by its hint.
5. Ask only for the sections on screen, in one request for each feed. Wait 250 ms to gather several **(provisional)**.

**Who marks what:**

| Section | Marked beside | For whom |
|---|---|---|
| `port.fleet/hulls` | `put_voyage:3229` in `T/store.rs`, which every stage of a clearance and a launch goes through; `boundary:96` and `arrived:176` in `T/composition/sim_routes.rs`; each place in `T/space/` that puts her into `free_flights` or takes her out; `launch_hold:4432` in `voyage.rs`, which writes no record | whoever may see the hull |
| `port.trade/ship`, for the voyage | the same places | everybody aboard, and whoever has her as their `ship` |
| `port.trade/ship`, for the hold; `/locker` | `ActionStateChanged` for `inventory_pools` and `inventory_lot_tally` | who may view her stowage; the locker's owner |
| `port.finance/lots` | the index of the lots by place, `LotWatch` in `crates/mush-inventory/src/places.rs` | who may view the vault |
| `port.trade/berth` | `put_voyage` and `arrived` | those who stand in the gallery |
| `port.trade/balance`, which is in the header and so in every answer; `port.finance/credit`; `port.finance/accounts` and `/holds` | `on_written` of `EconomyObserver` (`Written::Account`, `Written::Hold`), in `panel_marks.rs` and in `port_finance_feed/changes.rs` | the owner of the account for the balance and the credit line; who may read the row for the other two |
| `port.trade/open_quotes`; `port.finance/my_orders`, `/my_listings`, `/contracts`, `/obligations` | `ContractChanged` and `ObligationChanged` | the buyer; the seller; the parties |
| `port.finance/approvals` | `put_approval:1895` in `crates/mush-economy/src/api.rs`. It needs an event of its own | who may decide |
| `port.finance/coop`; `port.operations/license` | `put_enrolment:2700`, `put_licence:2730` in `T/store.rs` | the pilot; the holder |
| `port.fleet/hulls`, for the plan | `put_orders:3263` in `T/store.rs` | the plan's author alone |
| `port.fleet/hulls`, for her posture and her berth debts | `set` in `T/posture/record.rs`; `ObligationChanged` | whoever commands her; whoever may read her debts |
| `port.fleet/hulls` and `port.trade/ship`, for a refit | `refit_cmd` in `T/port/refit.rs` | whoever may see the hull, and everybody aboard. What `can_refit` asks of the hold is told by the marks of `port.trade/ship`, of the rigs in her bay by those of `port.operations/rigs`, and of bay orders and repairs by those of `port.industry/bay`. A refit marks neither of the last two, though her row and her `bay` there change with it: the page says when to ask |
| `port.fleet/passengers` | `stage_transition:392` in `T/port/passenger/store.rs` | the captain |
| `port.fleet/crew_status`, `/captives` | `put:591` in `T/field/crew.rs` | the person; the captor and the carrier's captain |
| `port.industry/orders`, `/bay`, `/core_shop` | `put_works:2762`, `put_bay_hull:2882` in `T/store.rs`; the works' own look at an order's state and escrow (`step` in `T/port/works.rs`); the counter's own writes; `ActionStateChanged` for the offers of cores | as each row's reader |
| `port.jobs/work` | `put` and `delete` in `T/services/haul.rs` and `escort.rs`, `put_retrieval` in `T/store.rs`; `ActionStateChanged` for the surveys, and `ContractChanged` for their pay; a docking with goods aboard | who posted it and who took it; of a docking the pilot |
| `port.jobs/crew` | `ActionStateChanged` for the crew contracts; `ObligationChanged` for a wage and its debt | the employer |
| `port.operations/rigs`, `/claims`, `/salvage` | `put_tv_lease:3065`, `put_tv_rec:3097` in `T/store.rs`; `ActionStateChanged` for tenure and sites | the lessee; the holder; the roles in `custody` |
| `port.operations/active_fields` | a field opens, takes a party in, settles, offers a void | each party's leader, pilots and crew aboard |
| `port.operations/open_fields` | the same | by Q-53-32 |
| `port.network/envelopes` | an order arrives | the one who gets it, never the sender |
| `port.network/law_receipts` | `put_book` in `T/port/law_report.rs`, which every write of a receipt goes through | the party whose book it is |
| `party/parties`, `/invitations` | `put_party` in `crates/mush-party/src/module.rs`, which every write of a party goes through | members; the invited when their own row changes |
| `home/homes`, `/guest_of` | `put_tenancy:662`, `put_assess` and `put_property` in `crates/mush-housing/src/module.rs`; `revalidate:259` in `quarantine.rs`, for a home that goes under review or comes back | the tenants, before and after, and a guest, each only when their own row changes |
| `atlas.travel/journey`, `/watch` | `persist:947`, `abort:1997`, `retire:2089` and `on_moved:2916` in `crates/mush-atlas/src/travel.rs`. A watch, a hold and an order to wait are written in about ten places there and in `travel_cmd.rs`: they first get two functions that write and mark | the traveler, or the players aboard; the one who watches, holds or waits, and nobody else. **When a journey ends** (`abort`, `retire`), those who wait for its traveler get none: their order stays (§3.15). Those aboard get both hints with a journey, and whoever moves gets those of the two that read differently in the new room |
| `campaign/operations`, `/seats` | `put_operation:982`, `put_seat_offer:1046`, `put_seat_grant:1066`, `put_muster:1103` in `crates/mush-campaign/src/store.rs` | each connected player whose own row reads differently after the write (`connected:1097` in `crates/mush-core/src/world.rs`). The public gets none for a public operation |
| `build/proposals`, `/standing` | `persist:742`, `del_proposal_keys:785` in `crates/mush-worldgen/src/proposal.rs`; `request:724`, `update_request:988`, `add_strike:547`, `set_cap:521` in `crates/mush-atlas/src/hydrate.rs` | the author. Planning ends minutes after the press, and today no client learns of it |
| `port.finance/assets` | `Written::Asset` in `crates/mush-economy/src/observer.rs`, from each writer of an asset, with how it was before: every post, that of a closed sale or a seizure too, `set_asset_frozen` in `api.rs`, and the end of somebody whom the record names | those who act for the owner, whoever it is or was assigned to, and the officers who may see it, each only when their own row reads differently after the write. A covert theft report changes nothing that the assignee reads, neither when it is filed nor when it is lifted, so they get no hint |
| `port.finance/vaults`, and `/lots` with it | `Written::Vault` in `crates/mush-economy/src/observer.rs`, from each writer of a vault; `changed_places` in `crates/mush-inventory/src/places.rs` for the goods (`vaults` alone) | who may view the vault, now or before it changed hands |
| `port.network/relay_foundry` | `save` in `T/relay_foundry.rs`; `ActionStateChanged` for its book | each player whose own pair reads differently after the write. For the book, the officials who stand there, and the owner of the pair that was claimed. Somebody who only stands at a mount gets none |
| `port.fleet/hulls`, for her mind | `ActionStateChanged` for the ship's epoch and for the claims of the Roll | whoever commands her and is not held captive |
| `port.fleet/hulls` and `port.trade/ship`, for a voyage that stops or goes on | the calls in `T/space/tick.rs` after `fail_carrier_journey` and `resume_carrier_journey`; `passage_changes` in `T/composition/sim_routes.rs` | whoever may see the hull, before or after. `port.trade/berth` for those in the gallery that she leaves or comes to. Who may view her hold gets one for `port.finance/vaults` and `/lots` too, and again when she is towed in |

`ActionStateChanged` already carries the keys of the records that changed (`crates/mush-core/src/module.rs:1021`), so
a module can tell whose they are. **Goods are the exception.** Their key is a hash of the place and the good
(`pool_key:110` in `crates/mush-inventory/src/pool.rs`), and nobody can read a place back out of it. So the feed notes
the keys that it read for each reader, and the mark looks the changed keys up. It asks again whether the reader may
still see the hold.

**No hint, on purpose.** A client asks for these when the tab opens, and gives the player a Refresh button:
- *Public or slow:* `listings` and `market_bulletins` of `port.trade`; `market_history` and `order_depth`; `recipes`
  and `facilities`; `board` and `crew_for_hire`; `used_hulls`; `factions`, `my_memberships`, `regions`, `stances` and
  `relays`; `coop_offer`, whose terms are fixed; `relay_fleet` and `isidis_operation`; `simulator_history`; `places` of
  `build`.
- *Changed by the reader's own act or by the clock:* `end_user`. `tickets` too, and a reply of staff comes with a
  notice. `notes` too, though staff can write or approve one without a word to the player. `unit_grants`: all grants are one record, so a change does not say whose. `muster`, because `mush-sim`
  tells nobody who sits at a station. `vehicle_here` of `atlas.travel`, because the bus comes by the clock.
- *Changed by the reader's own act, and now and then by a captain or staff:* `stations`. `mush-sim` writes the seats
  and has no event for it.
- `simulator` of `port.trade` keeps today's refresh. While a player stands in the lobby, the web asks again on any
  line, but now for that section alone.

A section that is in neither list may not ship. The unit that builds it adds its mark, or its line here.

**What it replaces:** the voyage patterns on the web and in Unity, the field and void patterns, the pilot's condition
lines, "Agreed. Contract #" in Unity, and the refresh of `port.trade` on any line at all
(`tacsim.svelte.ts:2752`). The last two go with the first half of CL.31, when the marks of `port.trade` are in: a
purchase lands in a later tick, and until then only they fill the gauges. `tv.status` and the mail notice stay as
they are.

**Test:** in `mush-core`, that two marks in one second give one frame. In `mush-session`, that a resume brings the last
one only. In `port_feed_rules.rs`, that a voyage changes its pilot's `hulls` revision when she is cleared, sealed,
under way and docked, that a guest aboard gets the same for `port.trade/ship`, that a stranger gets nothing, that a
purchase changes the buyer's `ship` when the goods land, and that the sender of an order gets nothing on its arrival.

## 5. How the clients move

### 5.1 The rules of a move

1. **The desk is the unit of a move.** A tab is done when opening it sends no command.
2. **The parser goes in the same pull request,** on the web and in Unity together. C# tests read the web's fixture
   files, and `trade_twin_parity.json` is shared, so one side alone can break the other.
3. **A decoder is tested against the server's sample file,** on each client, and never against a frame that the
   client's own tests made up.
4. **A button is drawn from its gate.** When the gate is false, the button is off and shows the blocked text. When the
   server refuses all the same, the window shows its sentence.
5. **A field that is not there is "unknown",** never zero and never "no".
6. **The commands keep their words.** The bot reads some of these lines (`crates/mush-bot/src/mine/minds.rs`), and so
   does `deploy/instance/launch-bringup.py`.
7. **The terminal gets lists, gates and reasons.** It gets no planner (Q-53-26).
8. **A card whose command only prints what a desk shows from its feed opens that desk** and sends nothing. The table is `deskOf` in
   `TacsimPortModals.svelte`, and the start of `TacSimEconomyPanels` and `ShowMovedDesk` in Unity. These commands stay on cards,
   because their desks have not moved, or because no desk shows the same: `+ship`, `+ship/orders`, `+chart`,
   `+chart/ground`, `+mine`, `+license`, `+coop`, `+locker`, `+quest`, `+market/vendors` and the staff commands
   of the treasury and the vaults.

**Some parsers have a reader outside the trade files.** A move that forgets one does not compile, so search for the
name first:

| Parser | Also read in | Goes with |
|---|---|---|
| `parseDebtLines` and its twin | `TacsimWorldModal.svelte:184`; `TacSimSceneAndIntelModal.cs:2351`. Both take the amount of a fine | CL.31 |
| `parseAccountStandingLines` and its twin | for the license: `ChartScreen.svelte:108`, `TacsimSceneDeck.svelte:2094`, `TacSimMissionOverlays.cs:2865`, `TacSimSolarSystemMap.cs:1221`. For the credit line and the license: `TacSimCharacterSheet.cs:1265` | CL.31 the credit, CL.39 the rest |
| `ParseCoopStatementLines` | `TacSimCharacterSheet.cs` | CL.39, gone |

**The list that keeps it so.** CL.20 adds `crates/mush-contract-tests/client-text-readers.toml`: one row for each
parser, listener and hidden command, with its client, its file and the unit that deletes it. A test in
`tests/ci_policy/` counts them in the source, as the wait budget does. A reader that is not on the list fails it. A
row that no code matches fails it. So the list can only get shorter, and no new text parser gets in (Q-53-2).

**The done test of every move** is these four, and what its own table adds. CL.20 writes the tests:

```
cargo test -p mush-contract-tests --test ci_policy client_text_readers
cd web && npx vitest run src/lib/stores/portFeeds.test.ts
dotnet test unity/CI~/TacSim.CI.csproj --filter FullyQualifiedName~TacSimPortFeedTests
cargo test -p mush-net-ssh --lib tui::
```

The first passes only when no row names the move's unit. The other three open each moved tab against a recorded server
and fail on any command that goes out.

### 5.2 CL.20 — the request layer, before the first desk

| Client | What | Files |
|---|---|---|
| a. Web | One store that keeps a frame for each feed and section, ties an answer to its request, gives up after 5 seconds and asks once more, and shows a refusal in the window | new `web/src/lib/stores/portFeeds.svelte.ts`; `game.svelte.ts:389`, `:1002` |
| b. Unity | The same. The request's id is kept when a reply is unwrapped. A delta no longer asks for a whole port feed | new `PortFeedStore.cs`; `MushWsClient.cs:777`, `:983` |
| c. Terminal | The same. More than 32 feed names | `crates/mush-net-ssh/src/tui/panels.rs:27`, `:749`; `app.rs` |

Each also gets one helper that draws a button from a gate, and one that asks for the sections on screen when a hint
comes. The recorded server and the four tests above come with it. **Nothing is deleted.**

**Done when** two windows that ask one feed for different sections both stay filled, on each client, and a request
that nobody answers shows "no answer" and not an empty list.

### 5.3 CL.30 — subtraction

**Built 2026-12-23 on all three clients, as far as no player loses by it.** Q-53-30 and Q-53-31 are still open, so
nothing went that works for a player today. Each typed command answers as before, and the server did not change.

| | |
|---|---|
| Server must have | nothing |
| Gone from the web and from Unity | recovery loaners; ore deposits and the extraction license; bare work orders and facilities; the vendor list; both sortie desks; the cards and buttons of the advisor that rest on them |
| | the two bay presets, Flight-Ready and Combat-Ready. They chose repairs from word lists in the client, which Q-53-1 forbids. The card that fits repairs to the cash used the same lists: it stays, and takes the cheapest job first |
| | the warning of an unescorted haul on the contracts card. It read the last corridor that the player had looked up, and not the lane of the haul |
| Gone from Unity only | the quest journal's tabs for fares, surveys and claims. They never got a reply, because lines reach the journal only while a quest command waits |
| Gone from the terminal | the row `@facility/list`, and the counters that counted again at each refresh. A pane now shows a long line whole and keeps its indentation |
| Now the server's own words, on a press | clocks, chronicle, recap, relationship, lore, legal record, relay receipts, black box, corridor atlas, world clock, rules packs, teaching library. No window asks for one of them by itself. The web shows the answer in the log of the dialog, Unity in the pane that had the cards (`TacSimReadingPane.cs`), and the terminal in the log of the desk. Each holds a whole page of an archive. The web and Unity show it from its first line, and the terminal from its last |
| Kept, because a player acts on it | the fines of the legal record, with a button for each; the offer of a vendor who holds the payment; contacts and envelopes (CL.40); billets and the driven station (CL.38a) |
| Kept, although this plan called it reading matter | **notes and law receipts.** A note has Edit and Delete on its row, and a law receipt has Preview and File Report. A desk that a player acts on reads a feed, so both got a section (CL.29b), and stayed on their text parsers until CL.40b |
| Stays, by the ruling on Q-53-30 | declared operations and the muster, which move with CL.55a and CL.58. The order of battle and the sale of one object to a vendor stayed too, until CL.55b |
| New names | what is left of three parsers: `parseStationLines`, `parseContactsAndTrafficLines` and `parseVendorCustodyLines`, with the families `stations`, `contactsAndTraffic` and `vendorCustody` |

### 5.4 CL.31 — the exchange and the history tab

These are not ruled desks. They fill the wait, prove the request layer on simple data, and hold up nothing: CL.32 does
not wait for them (§7.2).

| | First half | Second half |
|---|---|---|
| Server must have | CL.17, CL.18; CL.19 with its marks for `port.trade` and the credit line; B-500 and B-534 mended, the first lines of CL.28a | the rest of CL.28a; berth debts from CL.21 |
| Desks | board, price history, credit line, gauges, berth names, proving bench | depth, debts, my listings, my orders |
| Web deletes | `parseMarketHistoryLines`, `parseMarketDirectoryLines`, `CREDIT_LINE_RE`, `MIND_PROVE_RUN_RE`, the refresh of `port.trade` on any line (§4), and the three commands that stand in for it (`requestPortTrade` in `tacsim.svelte.ts`) | `parseMarketDepthLines`, `parsePersonalMarketLines` with `OPEN_QUOTE_ROW_RE`, `parseDebtLines` |
| Unity deletes | the twins; the five gauge patterns and the listing rows in `TacSimTradeAndShipState.cs`; the refresh on "Agreed. Contract #"; `ExtractBerthBoardHullNames`; the fallback commands in `TacSimGameCoordinator.cs:4791-4815` and `:4953` | the twins |
| In the World windows | nothing | a fine takes its amount from `port.finance` `obligations` by its number, one lookup on each client. If CL.40 has landed, this is done |
| Terminal deletes | `parse_price_history_lines` | the raw rows for `+market/mine` and `+debts`, which become lists |
| Lists | families `marketHistory`, `marketDirectory` | families `marketDepth`, `debts`, `personalMarket`; 8 hidden commands in all |
| Tests | the history cases in `tacsim.test.ts` and `economy.test.ts`; half of `TacSimWavePATriangleLoopsAndHistorySignalTests` | `TacSimWaveNXTradingDepthTests`, `TacSimWavePDPersonalBookAndBaleLogisticsTests` |
| Done when | a good whose bids stopped shows "none" and not last month's price; a purchase that lands in a later tick fills the gauge with no press | my listings at a second port show at the first; an order that is paid stays on the desk until its goods land; Pay Fine still names its amount and takes the second press |

**Built, with these differences (CL.31).** Both halves landed as one, and each of these holds on all three clients where
none is named:
- **Every purchase at a named price shows its total and takes a second press** (Q-53-7): on the board, in the hold, on
  the sky chart and in the talk window of Unity. The plan left single purchases to CL.11. A sale from the board stays one
  press, because it spends nothing. After the second press the button is off until the board was read again.
- A listing and a bid cost a fee at once, and a bid holds its whole sum. So the forms of the web and Unity name both and
  take a second press too. The terminal has no form for them.
- The balance has a number but is no section, since it stands in the header of `port.trade`. The request layers count it
  beside the sections and ask for it with an answer that has none.
- The clients read `my_orders` and not `open_quotes`, because the orders have the open ones too. The terminal's board
  still reads `open_quotes`. An order has no gate for Accept: `open` says that its price can be taken.
- `order_depth` is of the port where the player stands. For another port the web and Unity show its best price from the
  daily bulletin and say so (Q-53-10).
- No hint tells that a price ran out or that a repeating charge was taken. The clients reckon the next such moment and
  ask once when it has passed. A proving run has no number either, so its desk has a button that asks again.
- `port.trade` `locker` counts the opening of a locker too. An empty one that was opened was told to nobody.
- The terminal had none of these lists. They are a desk of their own, Exchange, over the drawer.
- **Left:** what an organization's ship owes for her berth waits for CL.21, and the license beside the credit line for
  CL.39.

### 5.5 CL.32 — the voyage strip (sailing plan, part one)

| | |
|---|---|
| Server must have | CL.19 with its marks for `port.trade/ship`; from CL.21 `berth_state`, `arrival_ic` and `is_held` |
| Web | the strip, the departure view and the arrival card read `port.trade` `ship`, and ask for that section alone. Deletes `UNDER_WAY_RE`, `CLEARANCE_RE`, `LOCK_SEALS_RE`, `AT_PORT_RES`. When she turns to docked or settled, the store clears free flight, guidance, autopilot, clamp and combat tally, which today only the arrival line does (`tacsim.svelte.ts:1886-1890`) |
| Unity | the same. Deletes `ShipUnderWayRegex`, `ClearanceGrantedUnderWayRegex`, `ShipClearedRegex`, `ShipAtPortRegex` with `IsHullAtPortLine`, and their readers in `IngestServerLineScoped` and at `TacSimMissionOverlays.cs:1066`. The flight state is already cleared from the view of the room (`TacSimGameCoordinator.cs:5883`) |
| Terminal | reads `port.trade` already, and now asks again on the hint |
| Tests | the voyage cases in `web/src/lib/stores/tacsim.test.ts`; those of `IngestServerLine` and `IsHullAtPortLine` in `TacSimDoc48EconomyTests`, `TacSimEditModeTests` and `TacSimSecondPressTests` |
| Done when | a recorded voyage with its text removed gives the same strip: cleared, held, sealed, two legs, docked; and one that ends on a pad. **A guest, and somebody seated aboard who owns a docked ship elsewhere, see the flight of the ship they are in.** A ship that docks with her autopilot on shows no autopilot |

**The strip shows the ship that a player is aboard, and not the one they command.** That is why it reads `port.trade`
and not `port.fleet`. A guest, a passenger and a captive get no row in `hulls` (`may_see:318` in
`T/port_fleet_feed/hulls.rs`), and for somebody who flies in another's ship the first row can be their own at a berth.

**Built, with these differences.** Each of these holds on all three clients where none is named:
- **The words are the same on all three,** and `web/src/lib/fixtures/voyage_strip.json` holds them beside the frames
  that they are of. The three tests read that file. Its frames are what the server sent to a guest aboard in the
  voyages of `domain_world/voyage.rs`. No sample file of `port.trade` has a ship under way.
- **The strip follows `berth_state`.** `voyage` alone does not say where she is. Off the lanes it still names the passage
  that she left, and it is null for a ship that has stopped as well as for one that lies at a berth.
- **"Stopped" is all that it says of a ship at no port and on no passage,** also while she is towed. The feed has no reason
  and no tow for those aboard. Her `stopped_text` is in `port.fleet/hulls`, for whoever has that row, and comes with
  CL.53. When she is towed in, that is an arrival like any other.
- **There is no "sealed".** The lock seals when she leaves, and the feed says `under_way` from then on.
- **The departure view opens when she leaves her berth.** It opened at the clearance, and a clearance that is held stayed
  in it. The arrival card comes when she lies at a port again, and not whenever her voyage ends: a ship that stopped
  had one. It stays away on a pad. The terminal has a line for the arrival and no view.
- **A ship that stops keeps the outside view, and her drive goes out.** The web and Unity show the burn of a passage while she
  is on one, and else by her throttle. A departure is played to its end. On the web only a change of the voyage, or a new
  look at the room, turns the view: an answer about her hold does not.
- **An answer that was asked for ashore is of the ship that the player commands.** So the clients compare its `hull_id` with
  the one of the room. Until the right one comes, the room says whether she lies at a berth, and nothing else.
- **Her time and her progress count on from the answer,** because hints are rare now. `port.trade` has no clock in its
  header: `eta_real_seconds` is the time left when the answer was made. Nothing tells that something on the way holds her,
  so when her time has passed the clients ask for her once.
- **The web and the terminal ask for the ship aboard on every screen,** and not in the scene alone: the chart, the quarry and
  the palette go by her too. Unity asked for her always.
- **At a berth Unity and the terminal clear the flight too.** The view of the room cleared it in Unity only when the player
  went ashore. The mode becomes `docked`, as the frame of the bridge has it.
- **What a voyage forbids is as it was:** the buttons still go by `voyage`, which is there from the clearance on.
- `TacSimMissionOverlays.cs` had no reader of the arrival line any more, since CL.8 took the tow and the clamp from the
  cockpit's frame.

### 5.6 CL.33 — the filed plan (part two)

| | |
|---|---|
| Server must have | the rest of CL.21 |
| Web | rows from `orders_plan`, with move, skip and strike from their gates. The profit line reads `what` and never `summary`. Deletes `parseSailingPlanLines`, `foldSailingOrderLines` and `resolveSailingPlanTerminalPortId` |
| Unity | the same, in the trade panels and in `TacSimHudController.cs:8322`. Deletes `ParseSailingPlanLines` and the sentence half of `TryEvaluateSailingPlanPnl` |
| Terminal | rows, state and the gates. Deletes `parse_sailing_orders`. A held plan no longer looks like one that runs |
| Lists | family `sailingOrders`; 2 hidden commands |
| Tests | the plan cases in `economy.test.ts`, which call the two parsers 23 times; those in `TacSimDoc48EconomyTests`, `TacSimSecondPressTests` and `TacSimTradeMoneyTests`; the two calls of the parser in `TacSimWavePIClaimReserveAndLoopAutopilotTests`, whose other half goes with CL.34 |
| Done when | a plan with a step of each kind, a held one and an empty one draw from the sample files, and each step shows the port where it runs |

**Built, with these differences.** Each of these holds on all three clients where none is named:
- **The words are the same on all three,** and `web/src/lib/fixtures/sailing_plan.json` holds them: a sample file of
  `port.fleet` with some of its values changed, and what a client says of it. The three tests read that file.
- **It is the plan of the row with `is_commanded`,** as `+ship/orders` has it, and not of the ship that a player is aboard.
  Somebody else's plan reads as none of the player's own (B-503).
- **A step says where it runs and why it waits.** The next step has the reason from `next_due` or `hold`, and each of the
  others waits for the one before it. Where the port cannot be known yet the step says so, and does not leave it out.
- **Finished steps are not listed, only counted.** The clients do not ask for `include_completed_orders`. So Up and Down take a
  step to the place of the one beside it on the list, and not to its own place less or more one.
- **A reason stands once,** after the names of the buttons that it turns off, and not beside each step.
- **`can_order` gates Clear, which has no gate of its own, and each new step.** No step can be filed before the plan was read
  either: an empty plan and one that nobody has read yet looked the same on the web. A run that has too few places left says
  how many there are. The shortcuts of the terminal's Trade tab, which does not show the plan, leave it to the server.
- **The profit line takes the server's forecast where a step has one,** on the web and in Unity. Behind the next departure
  it uses the daily bulletin as before, but keeps to the price limits of a step, which it did not read. It says "before
  fuel, stores and duty", since it counts none of them.
- **The forecasts are asked for once more** at `forecasts_from_utc`. A forecast without a price has either a whole sentence in
  `cut_by_text` or only the word for what runs short, as when nobody sells the good. The clients tell the two apart by the
  "it would" at the start.
- **In Unity the plan and the answers of the game share one area.** The plan scrolls from where 80 units are left for the
  answers.
- **The terminal has the steps on the Exchange desk,** as a tab that `o` opens. The desk has nine tabs, so this one is
  called Plan and the first one Prices: longer names do not fit its title line. Enter on a step shows the rows that act on it.
  The Sailing tab of the drawer keeps the first two lines and the keys.
- Unity's character sheet and its directory showed the lines of the reply. They show the plan of the feed. The two buttons
  "Clear Queue" and "Pause Plan" are rows of the plan now.
- `+ship/hold` was hidden though no window sent it by itself. Its reply shows in the log now, and so does that of
  `+ship/orders`, which stays on a button of the web and of Unity: it prints the plan with its log.
- **Two P3s of doc 53a.** B-256 needs nothing more: the planners that it names have weighed a unit by its good since the web's
  advisor cards were mended on 2026-12-22, and Unity's do the same. B-336 ends in CL.34 and not here. It is in the preview
  of a sale into a bid, and its cure is on the wire already: `net_unit_minor` of a bid in `port.trade` has the duty taken
  off (CL.28a), and neither the web nor Unity reads it.

### 5.7 CL.34 — choosing a passage (part three)

| | |
|---|---|
| Server must have | CL.7 |
| Web | the verdict, burn, stores and reason come from `port.passage`. The button files the whole plan. Deletes `CORRIDOR_DESTINATIONS`, `supportsKirkwoodViaOption` and the readiness sums. The loop autopilot returns, with the player's own price limits. **Every other reader of `burn_t` from the chart moves too** (B-574): the quest tracker and its dialog, the sheet, the scene deck, the port window and the fuel that `tradePlans.ts` holds back. The chart screen alone keeps the figure for an empty ship, and says so |
| Unity | the same for Corridor Readiness on the character sheet, and for every other reader (B-574): the quest journal, the helm strip and top-up of the HUD, the palette, the directory, the map, and the fuel that the quick buy holds back |
| Terminal | shows the verdict and the reason. Deletes `quest_sailing_preflight_readiness` and the badge of B-576 with its sums in `quests.rs` and `app.rs` |
| A P3 of doc 53a | B-336: the preview of a sale reads `net_unit_minor` of the bid, on the web and in Unity |
| Tests | the route-table cases in `tacsim.test.ts` and `economy.test.ts`; the autopilot half of `TacSimWavePIClaimReserveAndLoopAutopilotTests` |
| Done when | no client file holds a list of ports, and a run whose tenth order is refused leaves no order behind. With 45 t of cargo, 42 t of fuel and an answer of 59 t, the tracker, the helm strip and the top-up of each client all say 59 t |

**Built, with these differences:**

- **The words are the same on every client,** and two files of cases hold them: `fixtures/passage.json` for the web, Unity
  and the terminal, and `fixtures/plan_draft.json` for the web and Unity. A card shows a tag such as `[READY TO LEAVE]` or
  `[FUEL SHORT]`, what the voyage takes with what is short, the time, the server's reason, and the throttle at which what
  is aboard is enough. Only `can_depart` clears a ship. A figure that is not there is `?`.
- **`can_depart` is always no for a player ashore,** since a ship is undocked from aboard. The card says so in the server's
  words, and still shows what is short.
- **When it is asked again.** Nothing counts a passage. So a client asks again when the hint names `port.fleet/hulls`,
  `port.trade/ship` or `port.trade/balance`, and for the Check Again button of the web and Unity. It also asks when the player
  comes into another room, because no hint tells that they came aboard. In the terminal a press of `u` that is refused asks
  once more. The passage of a ship that
  has left is asked for by nobody. When the server says to wait (`ask_again_utc`), what is held stays, marked old. The web's
  slider asks when it is let go, and a throttle button of Unity asks once.
- **No list of ports to undock for is left in a client.** They come from `destinations`. The names of ports in the quest
  texts still come from `reference.json`, or on the terminal from a list that a test holds to it. A route through a place on
  the way comes from `via_options`.
- **A later leg can go anywhere.** Once a departure is on the plan, or she is under way, the leg builders of the web and Unity
  and the Sailing tab offer every port of `reference.json`. The server checks the route when the leg is filed. Before that
  they offer `destinations` alone.
- **When the answer to a plan that was filed is lost,** the client keeps the revision that it was filed for. If the next check
  finds another one, it says that the orders may be filed already, and files nothing until the player presses. That holds
  too when the player drops the run or presses the button of a run again, also before the answer came. An answer
  that comes late is still taken.
- **A plan is filed with the two verbs of §3.4,** `+ship/order check` and then `+ship/order file`. The typed answer is the
  pushed frame `port.plan`. A plan that spends waits for a second press, with a box for each price limit. So does one with
  a departure, by the owner's ruling of 2026-12-26. One that neither buys nor departs is filed as soon as the check is
  good. That is the client's own process, as Q-53-7 leaves it.
- **Before a departure each client shows one line of figures** from `port.passage`, in the words of
  `fixtures/passage.json`: the port, how long it takes, when she is there, and what it takes of her fuel and
  provisions. The second press matches the command and not the figures, and the question does not wait for them. They are
  left out when another departure on the plan comes first, since they would be those of another leg, and while the plan
  has not been read again after a change. When the plan stands still or has any other order first, the line has no time of
  arrival and starts with "At her load now".
- **The loops are back,** and with them each button that queues a run, on one desk where it is checked. The switch that hid
  them (B-002) is gone. A loop shows only when she can clear for its first port. What the ports after it clear for, the
  check of the whole plan says.
- **The terminal files no runs** (Q-53-26). Its Sailing tab lists the ports, with the verdict and the reason of the one that it
  is on, and `u` does not undock her until the server lets her go. Its bars have room for the tag and the supplies only.
- **What still reads the sky chart:** the chart screens, which say "empty hull", the ranking of the clusters of rocks on them,
  and the times in the advisor of payroll, which counts no fuel. The rows of the ground chart show the words of their own
  frame, and reckon with its figures (CL.38b).
- **The sums for a round trip are gone.** They doubled the figure of an empty hull, and a voyage home burns by what is loaded
  there. The server counts the leg home from a mining site itself.
- **B-336:** the preview of a sale reads `net_unit_minor` and takes only the share of the Co-op from it.

### 5.8 CL.35 — the bay

| | |
|---|---|
| Server must have | CL.22 |
| Web | condition, sections, quote and the acts from the row. An order names job ids. Deletes `parseBayLines` with its patterns, `parseBayQuoteCreditsMinor`, `parseBayQuoteMinutes`, `partForSlot` and its price table, `buildBayStripVsRepairPlan`, and each planner card that works a tariff back from prices |
| | two cards that judge a ship by the bay report go with it, though their other values move later: `buildFleetBayReadinessAdvisor`, which makes up a percentage, and `buildHullResaleReadinessAdvisor`, which decides whether she can be sold. It checks four things of about a dozen. `+market/post` checks them all and says what stands in the way (`admit:118` in `T/port/hull_sale.rs`) |
| Unity | the twins, with `EvaluateCoopDrydockReadiness` |
| Terminal | nothing to delete. `+bay` stays a typed command |
| Lists | family `bayReport`; 1 hidden command |
| Tests | `worksAndYard.test.ts` and `TacsimBayDesk.test.ts`, rewritten on the sample; 15 C# files name `ParseBayLines`, most of them a wave of advisor tests each. For the two cards: the readiness half of `TacSimWavePCMiningRigAndFleetReadinessTests`, the resale half of `TacSimWavePTSurfaceSitesAndHullResaleTests`, and their cases in `boardsAndDesks.test.ts`, `deskFigures.test.ts`, `economy.test.ts` and the twins of the first two |
| Done when | a ship with whole structure, no armor and a jammed mount shows as damaged; scrap shows its price before the press; two jobs on one mount can be ordered apart |

**Built, with these differences (CL.35).** Each of these holds on all three clients where none is named:
- **The three make the same rows with the same words,** and one file holds them to it: `bay_desk_words.json` beside
  the web's fixtures has the row of a hull and the lines, acts and reasons that each client must make of it. The
  rules are in `bayDesk.ts`, `TacSimBayDesk.cs` and `exchange_desk/bay.rs`.
- **The terminal has the desk too.** The plan gave it nothing. It is a tab of the Exchange desk, which the last row
  of the drawer's Works tab opens. It orders one job, or all of them. For some it has the typed command.
- **An act that spends or ends something takes a second press, which names what it does, what it costs and how long
  it takes:** an order, a part fitted or stripped, a hull scrapped, a bale sold and an order canceled. A berth and a
  stow are plain and go out on one press. In the terminal every key that changes something asks again. A changed
  price asks anew.
- **It goes out once:** no act of the desk is offered again until the bay has been read after it. A key that is held
  down is one press on the web, and in the terminal on each row that a feed gives, on every desk with tabs. There a
  second Enter counts when a second has passed since the first: a keyboard waits up to 660 ms before a held key comes
  again. The terminal's fixed rows, which only the World and Squad desks have, still take a held key for two.
- An act whose price the server did not send is off, and says so.
- **Several jobs go into one order** where the client knows its price: the sum of the jobs, if no two of them load
  the same rounds into a ship's magazines and at most one takes a part from the stores. Else the button is off and
  says why. `all` has the server's own price.
- The kinds of work have no buttons of their own any more (Rearm, Repair Armor, Mend & Unjam, Rebuild & Replace, Full
  Repair). They sent an order whose price nobody had shown. The jobs are picked, or all are ordered.
- **A row of `fits` has its own `duration_ic_secs`,** which this unit added to the server. Away from port a crew takes
  twice the workshop's time that the row of the job has, and nobody is paid there, so the time is the price.
- **The fee of a canceled order goes back to whoever paid it.** Others than the one who booked it may cancel it, and the
  feed does not say who paid, so no client promises the money to the player.
- A part is fitted from the list of what lies in the hold. The boxes for a slot and a lot are gone.
- A hull is shown by her number, or by a name of the list. A name that is not in it can only be typed after `+bay`.
- Gone too, on the web and in Unity: the strip or repair card, the tariff audit and the labor schedule. The repair
  budget puts into one order what the balance pays for, the cheapest job first, and names the hull. The cards for
  parts, rounds, spares, materials and a release read the feed. Their buttons show the desk and send no `+bay`.
  A bale that was not read is unknown: the card for spares then calls nothing ready or short.
- What the bay can do depends on what is in the hold, and no hint tells the bay of that. So the clients ask for it
  again after the player's own trades and in another room, and there is a Refresh button.
- `parseBayQuoteCreditsMinor` had readers that belong to CL.36, CL.37 and CL.39. It went with the last of them.
- `+bay` is hidden no more. Who types it reads the answer in the log.
- The refit of a Dray came later, with CL.35b.

**CL.35b is built, with these differences.** Each of these holds on the web and in Unity:
- **The Co-op's yard has a desk on the Works & Yard tab,** as the berth for a mind has. In Unity it stands behind the
  category "Co-op Yard", which was "Co-op Drydock". It has a row for each fit in `refit[]`, with the server's reason when the yard does
  not take her. The two make the same rows with the same words, and `refit_desk_words.json` holds them to that. The
  rules are in `refitDesk.ts` and `TacSimRefitDesk.cs`.
- **A refit has no figures:** the yard takes no money and no time, and the feed says neither. It goes out on the
  second press all the same, because the command has no step to confirm. The first press says that it is free and
  done at once.
- **Gone:** `evaluateCoopDrydockReadiness` with its three checks, the figures of the two holds beside it, and the card
  "Dray ↔ Prospector Variant Refit Economics" of the advisor, which compared nothing.
- **It asks for her again** when an answer about her hold, the bay or her rigs is new, as
  [the feed page](../interface/08-panel-feeds.md) wants, so the desk asks for `rigs` too. The window reads the hold
  again after each act and each walk.
- **The quest guide sends no refit from these windows.** It still says whether the hold is clear of cargo, because it leads the
  player to a buyer. It no longer says "ready to refit", and its button shows the desk. So do the buttons of the
  conversation with a steward, those of the window of the Co-op, the quick actions of the Registry and the quest tracker of the
  web, and in Unity those of the target frame and the yard's service desk. The quest journal and the search box only put the
  command in the box, where the player sends it.
- **The terminal has no such desk and gets none.** Its quest line tells of the hold and offers the command.
- **The decoy canister** (CL.13b) is a job of the bay like any other. All three clients show it by the server's
  words; a magazine without a good says no more what is in it. The munitions planner of the web and of Unity has it,
  and so has the terminal's list of goods, which had no round for a ship at all. The counts on the
  buttons of the works catalog are counted now: "Munitions (7)" had become eight.

### 5.9 CL.36 — works, yard, core shop, minds

| | |
|---|---|
| Server must have | CL.23; for the mind berth, CL.25 |
| Web deletes | `parseIndustryOrderLines`, `parseIndustryQuoteLine`, `parseIndustryOrderShortfalls`, `YARD_COMMISSION_RE`, `PRIVATE_ASK_LISTED_RE`, `parseCoreLines`, `SHIP_MIND_*`; then the raw mind exchange and the raw draft desk, whole. First the Market screen gets attest, fork and the choice of an organization, and the Mind Workshop gets rate, file, update and claim |
| Unity deletes | the twins; `RxOwnBuyLine`, which reads the client's own echo; the line reader in `TacSimMindTerminal.cs:832` |
| Terminal | own orders with their three gates in place of the raw reply. `+core` stays typed |
| The World window | its card of the end-user register reads `end_user` too: `foldComplianceAndTicketsOutput` and its Unity twin go, and the terminal's row draws from the section (§5.13) |
| Lists | families `industry`, `coreDesk`, `mindMarket`, `complianceAndTickets`; 16 hidden commands |
| Tests | the works cases in `economy.test.ts`; `TacSimWaveOLMindMarketExchangeTests`, half of `TacSimWaveONJourneysAndMindWorkshopTests` |
| Done when | three units in one order show the fee and the days that the order then takes, and Pay Bill names the seller and the price before the press. On the Market screen a player renews the owner's license of a filed mind, forks an open one, and buys for an organization |

**Built, with these differences (CL.36).** Each of these holds on all three clients where none is named:
- **The three make the same rows with the same words.** `works_desk_words.json`, `mind_registry_words.json` and
  `market/form_words.json` beside the web's fixtures hold them to it. The rules are in `worksDesk.ts`, `coreDesk.ts` and
  `mind-registry.ts`, and in their twins. The two-press rules are those of the bay (§5.8): the second press names what an
  act does, what it costs and how long it takes, a changed price asks anew, an act without its price is off, and nothing
  more goes out until the section was read again.
- **Pay Bill names the seller, the units and the price.** Where the goods are not listed yet, the line says so. That
  press lists them for the player and pays nothing, and the next one buys.
- **No card books an order without its price.** The tables of recipes, the ore chains and the cards of the profit advisor
  had Order buttons. They have Quote alone, which shows on the desk what so many runs take, and the order is booked there.
- **The terminal has the desks too.** The plan kept `+core` typed there. They are two tabs of the Exchange desk, Works
  and Cores, which the first two rows of the drawer's Works tab open. A row there adds a run or ten. An order for an
  organization, and a private offer of a core, are written in the box. In the terminal a row whose price is on the
  screen sends nothing on the first Enter, also when its command ends in `go`.
- **An order for an organization goes out as `=org:<name>`,** as the server reads it. The player types a name or a number,
  and the desk writes the prefix. The help of `+works` and `+yard` says it now.
- In Unity too the pages of the mind market are asked for again when the receipt of an act comes. What the buyer needs
  for an offer stays on the screen once the server took the offer.
- **For an organization on the Market screen the player types its number.** The typed requests take a number, and no feed tells the player for
  which organizations they act. Offers, forks, listings and withdrawals are for the player alone, and the server says so.
- A quote and a renewal are paid only while their price is on the screen. A renewal needs `renewal_offer` of CL.23.
- **What the Registry takes for a filing is in no feed.** File and Update ask twice, and say that the server does not
  say how much it is.
- In Unity the mind terminal has what the raw desks had: offers of a license and of a charter, taking one up, the form
  and the royalty of a listing, and a copy from any source.
- Three advisor cards are gone on the web and in Unity, because they only said the desks again: the queue of orders, the
  planner for a core, and the money of mind licenses. The card for supplies reads the open orders and the quote.
- The hull that an order made stands with the finished order. The bay tab has her, so the card to stow her is gone.
- The proving bench stays in the trade window, with a box for the mind's name. `@mind/launch` and `@mind/doctrine` are typed.
- Left for CL.36b: the ship's berth for a mind.

**CL.36b is built, with these differences.** Each of these holds on the web and in Unity:
- **It is a desk of its own on the Industry tab,** "Mind aboard", and the button Ship Mind opens it. It shows the ship that the player commands, `is_commanded` of `hulls`, and no other. `mind_berth_words.json`
  beside the web's fixtures holds the two clients to the same words. The rules are in `mindBerth.ts` and `TacSimMindBerth.cs`.
- **The words are those of `+ship/mind`.** The class of the core that the command prints is not in the feed, so it does not show.
- Seal and Unseal are drawn from `can_seal` and `can_unseal`, and take the second press, which says what each does. The
  button that asked for the server's own preview is gone. An organization that the command cannot take turns Seal off. The clients
  left it out before, and sealed the mind for the player alone.
- **Unity's mind terminal reads the same section** above the holdings. The Seal Ship button of each row and the three for the
  posture follow the gates of the ship. What the game answers to such a command stands on the status line for some seconds, as plain
  text, because only that line says what is wrong with a license. The box for the license starts empty, and not with 1.
- The terminal has no desk for it. `+ship/mind` is typed there, as before.
- `+ship/mind` is hidden no more. With CL.54a that ended the family `wreckAndLedger`.

### 5.10 CL.37 — jobs and crew

| | |
|---|---|
| Server must have | CL.24; `passengers` of CL.25; part c of CL.26 |
| Web deletes | `parseJobBoardLines`, `parseActiveContractsLines`, `parseActiveRosterLines`, `parseSalvageDeskLines`, `parseDailyCrewWageMinor`; the tables `SURVEY_OFFERS` (`E:955`) and `ESCORT_FIELD_SITES` (`E:977`); the tables of mass and volume for each good |
| Unity deletes | the twins; the search for a survey id (`TacSimEconomyPanels.cs:5420`) |
| Terminal | the Jobs tab draws rows, and the drawer's log is no longer a source |
| Lists | families `jobBoard`, `activeContracts`, `activeRoster`, `salvageDesk`; 10 hidden commands |
| Tests | the job cases in `economy.test.ts` and `chatOffers.test.ts`; `TacSimWaveOYCargoMixAndContractStackingTests`, `TacSimWavePBCrewPayrollAndCoreUpgradeTests`, `TacSimWaveOZSalvageDealTests` |
| Done when | **My Crew lists a hired person, for the first time**; a player who offers to crew shows on the board; a shipper sees no Deliver button |

**Built, with these differences (CL.37).** Each of these holds on all three clients where none is named:
- **The three make the same rows with the same words,** and `jobs_desk_words.json` beside the web's fixtures holds them to
  it. The rules are in `jobsDesk.ts`, `TacSimJobsDesk.cs` and `exchange_desk/jobs.rs`. Those for a press are of the bay
  (§5.8).
- **Taking a job names what it pays and what bond the player leaves.** A job whose pay or bond was not sent cannot be
  taken. Taking, hiring, discharging, withdrawing, buying and a claim take a second press. Asking a traveler for their fare,
  inviting somebody aboard and handing goods over take one, except in the terminal.
- **An escort has a row for each ship and rig that can guard her,** with its own gate. The clients put the player's own
  ship into the command before, whether it would do or not.
- **Whether a job fits is the server's word.** `can_take` counts the hold, the bond and the account. The sums that the web
  and Unity made of a job's sentence are gone, with the tables of goods that they looked it up in. Takeable Only goes by
  the gate.
- **The jobs that end at the port on the Sailing tab come first,** because the server does not know that port. The terminal
  has no planner (Q-53-26), so it keeps the server's order.
- **Deliver shows for whoever took the haul, and Withdraw for whoever posted it.** An officer who did not fly it sees
  why they cannot deliver. A person who offers to work has no gate, and the press writes the first words of a page.
- **The terminal has a desk of its own, Jobs,** with five tabs, and not more tabs of the Exchange desk, whose title line
  is full. The rows of the drawer's Jobs tab open it, the first five on the board with one kind of job. The rows for the
  player's jobs, the passengers and the salvage are new. The board of another port is typed there.
- **The table of the four surveys is gone,** with the picker, and so are the boxes for a job's number. In Unity one is left
  for the haul that an escort is posted for. `ESCORT_FIELD_SITES` stays: since CL.6 it is made from the server's own figures,
  and the form that posts an escort needs it.
- **Two advisor cards are gone** on the web and in Unity, because they only said the desks again: the contract portfolio and
  the salvage deals. The second also compared a restored hull with the materials of a new one, and found the recipe by words
  in her name. The cards for the cargo mix and for the payroll read the feeds. The first plans with jobs that the player can
  take now, and with no pay that is still to be agreed. The second says so when what the crew costs was not read, or when a record in one of the lists cannot be read.
- A card that sent `+passage`, `+salvage`, `+sortie/crew` or `+survey` opens the tab in its place.
- A contest on a ground of the player's choice, the black box and the hand-over of evidence have no gate in the feed. They
  stay on the web and in Unity as a form, and the server says what they do. In the terminal they are typed.
- `known_salvage`, what the player surveyed, is on no client yet, as before.
- What the player can take hangs on their hold and on where they are, and the board has no hint. So the clients ask again
  after the player's own trades, after they post a haul, an escort or a retrieval, and in another room. There is a Refresh
  button too.
- The `+sortie/crew`, `+haul` and `+salvage` commands are hidden no more, and neither are the others of this unit. Who
  types one reads the answer in the log. The offer chips of a hire, a survey and a passage stay for CL.10.

### 5.11 CL.38 — party and field

| | a. The Squad window | b. In the trade window and at the quarry |
|---|---|---|
| Server must have | CL.27; parts a and d of CL.26 | CL.25; parts a and b of CL.26 |
| Desks | party, field, rigs, billets | postures and loans, captives, pilot condition, claims, the quarry's words |
| Web deletes | the parser in `fieldAndRigs.ts`; the party patterns of `squadAndLog.ts`; `BILLET_ROW_RE`; `parseStationLines` | `parseAutonomyAndCaptivesLines`, `parsePilotConditionLines`, `parseMiningClaimsLines`; the grade, hopper and passage readers of `quarry.ts` and `trade.ts` |
| Unity deletes | the parser in `TacSimFieldAndRigsParser.cs`; the party half of `TacSimSquadAndLogParser.cs` | the twins; the readers in `SurfaceMiningController.cs` and `TacSimGroundChartModal.cs` |
| Terminal deletes | the Party and the Field & Rigs panes as raw text. **Opening them no longer ends a void offer** | `classify_sounding_yield_grade` |
| Lists | families `fieldAndRigs`, `stations` | families `autonomyAndCaptives`, `pilotCondition`, `miningClaims`; 13 hidden commands in all |
| Tests | `fieldAndRigs.test.ts`, `TacSimFieldAndRigsTests`, the party cases of both Squad tests | the claims, condition and captives cases of `economy.test.ts`; `TacSimWaveOJAutonomyCaptivesAndRigPermsTests` |
| Done when | a void offer stays open while the player goes through both tabs | a captive past the bound can ask for extraction on both clients |

**Built, with these differences (CL.38a).** Each of these holds on all three clients where none is named:
- **The Station Control desk of the trade window is gone whole** (TL1), with the family `stations` and the hidden commands
  `+stations` and `@station/show`. The Squad window has all of it but `@station/cancel`, which has no gate: who wants to
  withdraw a handoff that nobody has answered yet types `@station/cancel <unit>/<station>` on the command line.
  `help @station` says so.
- **The client knows of a void offer when no window is open.** It asks for `active_fields` from the first hint that names
  the section, whatever is on the screen, because a question that some other window sends as a command would end the offer.
  This is the one exception to rule 2 of §4. While an offer is open no client sends a question of its own, on any tab. The
  hint comes up to a second after the offer, and a window that opens in that second can still end it.
- An offer ends in the window with any command that the client sends, an order from the picture too, and when its ten IC
  minutes are over by the clock of the answer. The client asks once after each.
- The Squad window of the web, the Squad desk of the terminal and the World window of Unity open on the offer.
- No party letter is picked any more. The leader has the marks beside each other party of the field, and nobody else has any.
- To mark a contact or fire on one by its bearing has no gate. It opens a field, and inside one the server reads N, E, S and
  W as parties. So it is off while a field holds the player, and also while nobody knows whether one does.
- A lease and a return show what they cost from the row and take the second press. The preview lines and their Sign buttons
  are gone. When the server does not say what one comes to, the button is off (Q-53-7). Each of them first settles every
  rig of the player's that is past its term, and neither the price nor `return_terms` has that. So the clients
  name each rig, what is owed for it, and the deposit that is lost when the account cannot pay. The sum of a lease is its
  fee and deposit alone, because nothing is taken for a rig that the account cannot pay for. Both are off
  while the list is cut, has a record that cannot be read, or does not say what is owed. The first Enter of the terminal
  also asks for the server's own preview, as on its other desks.
- **An act that ends or spends something goes out once.** Its button waits until the list has been read again. In the
  terminal this holds for every row of the three desks that sends something.
- `can_handoff` and `can_release` have buttons here for the first time. On a station that the player does not drive the
  server says only "No such station.", so there are none there.
- The name of a new party, who is invited and a role stay in their boxes until the feed has them. In the terminal the line
  comes back with Up.
- What a player may do with a rig or at a console goes by where they stand, and no hint tells of an arrival. So the clients
  ask for `rigs` and `stations` again when the player comes to another room.
- Posture, the plan and the way in and out of the bay have no gate. The web and Unity have their buttons as before. The
  three for the posture are off while `+tv/<slot>` does not reach the rig. Clear Plan is off only when the number is
  another rig's, because a lessee aboard clears their plan without the helm. The terminal never had them (Q-53-26).
- `crew_status` is read by no desk of this part. It is of part b.
- `+party`, `+field`, `+tv` and `+focus` are hidden no more. Who types one reads the answer in the log.

**Built, with these differences (CL.38b).** Each of these holds on all three clients where none is named:
- **The words are shared.** `field_desk_words.json` holds the web and Unity to the same lines, acts and reasons for the
  condition, the posture, the captives, the claims, the registry, the loans and the grades, and the terminal for the last two.
- **Each desk stands in one place.** A rig's posture, cab, bay and loans are in the World window of Unity and the Squad window
  of the web, and the trade window has a button there. It keeps the launch of a rig with a mind, which no other window has.
  The claims are at the quarry on the web and in the ground chart in Unity, and a card that names `+claim` opens them. The
  pilot's condition is in the window of the Co-op on the web and on the character sheet in Unity.
- **The terminal has no desk for the posture, the captives, the condition and the claims** (§2.1 gives it none). They are typed
  there, and `+sortie/condition`, `+claim/list` and `+registry` are hidden no more. A row of a rig there shows its loans, and
  the player signs for them on it.
- **An act on a claim goes out with `go` on the second press,** which names the block, the site and the fee. The previews are
  gone from the windows. Without a price from the server the act is off. Unity keeps its button that renews all claims at once.
  The stake button of a rig there opens the claims. The one at the quarry on the web types `+claim/stake`, which is a preview.
- **A block whose record cannot be read is not counted as a claim of the player's.** The advisor says that it may be one.
  The server then does not say how many claims the player holds, so the advisor shows no number of open slots.
- The posture of a ship is ordered on one press, because an order is taken back by another. Whether it reached her is in no
  feed, so that line of the server shows in the log. The advisor of rigs no longer counts the jammed ones.
- **A list that is not read yet is not an empty one.** The advisors of the claims say so, and the customs card says that a claim
  is not checked.
- **The map of a site does not say whether a rig that is not on it is in the bay or away.** Its line did. The clients take that
  from `where` of `rigs`, by the mark. While it is unknown they offer neither a launch nor an unloading.
- A grade is the server's word. "Trace" was one of the clients' own and is gone: a reading without a grade is "Unknown", and a field
  that reads two says "Fair or lean". A pocket or a site counts by the best that it can be.
- Which ore a reading is of, how full a hopper is, what a passage burns and how many blocks are free come from the figures
  of the frames.
- **No hint tells of three things.** That a captive may ask for extraction: the clients ask once when that time has come. That
  the ship lies at a port, where a captive is set down: they ask for `captives` again after each new `hulls`. That the loans
  of a rig have landed: they ask again two seconds after the player signed.
- Unity takes the assay of a rock from `space.holotank` (CL.8e), and the name, the zone and the bloom of its cluster from
  `space.cockpit`. Its stage shows a scan, a sounding or a cycle of the drill when the row of the rig says that one has begun,
  and no longer when a line in the log has such a word.

### 5.12 CL.39 — the Co-op and the treasury

| | |
|---|---|
| Server must have | parts b, c and d of CL.28; the license fields of CL.26b |
| Web deletes | `parseCoopStatementLines`, the rest of `parseAccountStandingLines`, `parseWavePpLicenseState`, `parseTreasuryGovernanceLines`, `parseInventoryLotsLines`, and the fixed card of the free ship |
| Unity deletes | the twins |
| Terminal | the Co-op tab draws rows |
| Lists | families `coopStatement`, `accountStanding`, `treasuryDesk`, `inventoryLots`; 11 hidden commands |
| Tests | `TacSimWaveOETreasuryAndGovernanceTests`, half of `TacSimWavePFTreasuryLiquidityAndWreckLogisticsTests`, `TacSimWaveOSRoundTripAndBuyoutForecastTests`; the treasury and Co-op cases of `economy.test.ts` |
| Done when | an approver sees the amount and the payee, escrow has no Release button, and the first condition can be attested |

**Built, with these differences.** The words are the same on all three clients, and each has the same tests against
`port_finance.json` and `port_operations.json`. They stand in `treasury.ts`, `TacSimTreasury.cs` and
`treasury_desk.rs`.
- **Every act that spends or ends something takes a second press,** and the first names its figures from the frame. When a
  figure is not there the button is off (Q-53-7). When it changes, the press asks anew. The act goes out once, and waits
  until its section was read again. Signing on with the Co-op, a buyout, a hand-back and a term of the license count here
  too. To deny a request without its amount is allowed.
- **Splitting and merging lots take one press on the web and in Unity,** because each undoes the other. In the terminal a
  merge takes two, as every act of a desk does there, and how many to split off is typed in the input box.
- **A merge takes all the lots that are alike,** 16 at most, and names how many. The boxes to choose some of them are gone.
  `@inv/merge` still takes any.
- **A hold for the player is taken whole,** into an account of the one whom it is for, with a button for each. A part of it
  is for the typed command. An escrow has no button at all, and says which contract moves it.
- **An act on a contract that belongs to another state has no button,** unless the server allows it: a contract in force
  has no Accept. The three acts on a debt are not offered to the one who owes.
- **Accept goes out with `as=` and the `accept_as` of the row,** and the first press names that party. When the row is of
  another party now, the press asks anew. The button is off when the row does not say which party it is.
- **Paying and setting money aside have a form on the web and in Unity.** The terminal puts the beginning of `@econ/pay`
  into the input box, and has no form for a hold.
- **The license stands in the desk of the Co-op (in Unity on the character sheet), and also beside the belts of the sky
  chart and at the mining collar.** The web has it with the prospector and in the bay too. All show the same section, with the same button. While it is in force the chart and the collar
  have no button. Nobody presses to check it any more. In the terminal the first press sends nothing, because its price is
  on the screen. In Unity the detail windows of the bay and of the
  prospector have it. The quick bar's "[Q] Buy License" sends `+license/buy` without its `go`, which only asks the price.
- **Signing on is in the drawer in the terminal,** where the ship gets her name. The rest is a desk of its own, Treasury,
  over the drawer. Its key on the Co-op tab is `s`. Under a picture the drawer has five or six rows, so the terms of the
  second press, the ship's name and the keys come first, and the log makes room for the terms. The offer is cut there, and
  says so. Where the terms do not fit whole, nobody signs. An offer that changes takes the old
  terms off the screen, and the log says so.
- **In Unity** the charter is on the character sheet, the offer in the window of the Co-op's desk, and the treasury and
  the lots on the History tab. A press in the box of the name is a press of the button.
- **No hint tells that a time has passed.** The clients ask once, one minute after a request lapses, a hold is given back,
  a contract closes, a payment is due, or a term or the grace of the license ends. Every place that shows the license does
  it, and each list goes by its own frame, so that one that was read again does not put off another.
- **The planners of the trade window** read the charter and the license from the feeds. The buyout is called ready by its
  gate and not by the player's cash. The advisor of the treasury offers the act of the desk itself. In the net worth
  an account of the player's own counts once: it was in the cash and in the treasury.
- `@econ/history`, `@inv/lot` and `+coop` are only read, on a press, and their answer shows in the log. `+license` and
  the ten commands of the treasury and the statement are hidden no more.
- **The wait after an act** ends with the read that belongs to it. An older read that failed does not end it, and neither
  does a change of the tab. In the terminal a first press runs out after eight seconds, on the desk and on the Co-op tab.
- **Left:** the tick box "approval rule" of an account is gone, because `accounts` does not say it. `approvals` says how
  many signatures each account needs. Recovering a lot from a lost ship came with CL.54a.

### 5.13 CL.40 — the World and Squad windows, beside the trade desks

| | |
|---|---|
| Server must have | CL.17, CL.29, CL.29b, and `port.network` merged in its mended form. Fines read `obligations`, which is there |
| Moves | factions, territory, relay board, orders, tickets, fines, scene, intel, contacts, notes, law receipts. The end-user register waits for CL.23 and goes with CL.36 |
| Shown as text | the reading matter (desks 62 and 63) already is, since CL.30. Notes and law receipts have buttons on their rows, so they draw rows from CL.29b |
| Web deletes | those readers in `worldAffairs.ts`, `complianceAndTickets.ts`, `sceneAndNpcIntel.ts`, `quartersAndRelay.ts`, `travelSeatsOrders.ts` and `squadAndLog.ts`; `parseContactsAndTrafficLines` |
| Unity deletes | the same parts of the six twins; the reader of a contact's detail (`TacSimSceneAndIntelModal.cs:1740`) |
| Terminal | the matching panes of `world_desk.rs` and `squad_desk.rs` draw rows |
| Lists | families `contactsAndTraffic`, `complianceAndTickets`, `sceneAndNpcIntel`, and `squadAndLog` with CL.38a. Those of the other three files end with the small desks (CL.56 to CL.60); 16 hidden commands for the moved desks |
| Tests | the matching cases in the six web test files and their Unity twins |
| Done when | an order's words, a note's words and a ticket's words make no button on any client; the dossier of a faction shows its receipts and its people; a player reads their own request after staff have replied; the facilitator sees who gave which consent |

**Built, with these differences (CL.40a).** Notes and law receipts are CL.40b, below. The rest reads the
feeds on all three clients, and each of these holds on all three where no client is named:
- `scenes`, `intel` and `tactics.contacts` have no sections and no header. The request layers of the web and Unity
  learned to carry such a feed whole, and take what the server pushes of `scenes`. The terminal asks for `scenes` and
  `intel` through its older store, which counts no seconds: a lost answer there reads "(loading... r asks again)".
- `scenes` gives staff who are in no scene the one of the room where they stand, because they can end it. The server
  pushes each change to them too. Nobody tells them when they walk in or out, so Unity and the terminal ask when the
  room shows another scene, or none.
- A scene that is over stays to be read until another begins, with who agreed to its end. Nothing can be done in it. No
  answer has it, so it is gone after a new login, and staff who were not in it or in its room at the end read it with
  `+scene`.
- The facilitator has no Leave button, because the server refuses it to them: they end the scene.
- The feed calls a port's fine a `charge`, as it calls a transit duty. So the World window has a button for each fine
  and each charge that the player owes and that does not repeat. What an organization owes stays in the treasury
  (desk 52). The terminal has no treasury, and lists every debt in one place.
- The dossier leaves out the accounts of a faction and the end of a long charter. The web and Unity have a button that
  reads `+faction` in the server's words, and the terminal a row that puts it in the box. In the terminal the reader's
  own standing and membership come first, because its pane is short.
- The list of tickets holds the reader's own, for staff too. "Read Queues" shows `+jobs` in the server's words. No
  window opens a ticket of a queue that is not theirs: staff type `+job <number>` and
  `+job/comment <number>=<text>`, or take it first with `+job/assign`.
- The list of orders and reports holds the reader's own traffic, for staff too. The trade windows of the web and Unity had
  a box for another subject. Staff type `@prop/envelopes <subject>` for that now. Unity's list of contacts, with its
  report button, is in the World window and no longer in the trade window.
- The words of an order, of a new request and of a reply to a ticket stay in the box until the feed has them, because
  the server can refuse them. An order that somebody gives from a proxy seat is the unit's own and not in their list, so
  its words stay too. A closed ticket takes no reply. The terminal has no box for a reply, and no buttons for a scene (Q-53-26).
- An empty list says what the typed command says. A list that came without its rows says that what is in it is unknown,
  and a list that was cut says how many rows are not shown.
- Intel is narrowed on the client by the name of its subject. The frame has no number to narrow by, and no clock, so its
  ages go by the player's own.
- Tickets are asked for with closed ones and orders with finished ones, as the typed commands list both.

**Built, with these differences (CL.40b).** Notes and law receipts read their sections on all three clients:
- **The end-user register stays on text.** Its section is not built (CL.23). Its last two readers and its hidden command
  go with CL.36, which moves the same register in the trade window. *Built: the card reads `end_user` on all three clients,
  and the window sends no `+enduser`.*
- File Report sends nothing on the first press. It shows whom the report names and that a buyer hands over the goods, both
  from the row, and the exact command. So Preview is no button of its own. In the terminal the first Enter also asks for
  the game's own preview, as it does for every command that ends in `go`.
- When the server says that a report can go but not whom it names or whether goods are handed over, the button is off
  (Q-53-7). Edit is off in the same way when the text of the note is not there.
- A sale is reported at its own port, and no hint tells of an arrival. So the clients ask for the receipts again when the
  player comes to another room while they are on the screen. That a receipt is a day old shows after a Refresh.
- A category is the key of its note, so a saved note is told by its category and its words together. When the note
  already reads so, the box empties too. The client checks the category by the server's rule and leaves the length of the
  text to the server. A command is one line, so a line break in a text becomes a space when it is edited.
- Unity had no Edit, and has one now. It shows every receipt and every note, where it showed four of each.
- The terminal puts the whole note into the input box, where the player changes and sends it. A line that the server
  refused comes back with Up. A note that is longer than the box takes is not edited there, and says so.
- Staff read a note about themselves that is for staff only with `+notes`. The window says nothing of it but the
  server's reason, when both have one category.
- `+law` and `+notes` are hidden no more. Who types one reads the answer in the log.

### 5.14 CL.52 — simulator history

A small unit for a gap of the trade chain. All three clients use this desk today: it is the way to every replay.

| | |
|---|---|
| Server must have | CL.49 |
| Web deletes | `parseSimHistoryMatchLines`. Replay is drawn from `can_replay`, so a ship's own simulator shows none |
| Unity deletes | `IngestSimHistoryOutput` and its call (`TacSimGameCoordinator.cs:6703`) |
| Terminal deletes | `is_sim_history_header`, `parse_sim_history_lines`, the only reader inside `observe_sys`. The function then only appends to the drawer's log, and this unit gives it a name that says so. CL.31, CL.33, CL.36, CL.37 and CL.39 stop drawing their tabs from that log, and do not touch the function |
| Lists | family `simHistory` |
| Tests | the history cases of `groundCombatTactics.test.ts`, `TacSimArenaAndSpaceCockpitFixTests`, `TacSimEditModeTests` and `ground_tactics.rs` |
| Done when | a match that a restart ended has no Replay button, and a hold match says who won |

**Built, with these differences.** The words of a row are the same on all three clients, and each has the same test:
- **A blocked replay keeps its button, off, with the server's reason,** by rule 4 of §5.1. A run in a ship's own simulator has
  no gate and no button.
- The lists are whole: twenty matches, or the ten runs of the ship. The clients used to keep four, or the newest one.
- A row has the result, the length, the sides, the date and whether the player flew. A match has no score in this section:
  `arena.replay` has it, and every client prints that already. A run has its points.
- On the web the list is a part of the simulator window. In Unity it opens over the console with HISTORY, and in the
  terminal in place of the rows of the Sim tab with `H` or `e`. It asks when it comes onto the screen, on its Refresh
  button or `r`, and after a walk, and at no other time.
- In the terminal, `e` replayed the newest match at once. It now opens the list on that match, and a second `e` replays it.
- Under the station walk the drawer of the terminal is narrower than most rows. The row under the cursor and the reason
  below the heading wrap there and stand whole, and the frame of the Sim tab names the key `H`. When the drawer is too
  short for that, the notes keep one line each, and the row is there before them.
- `observe_sys` of the drawer is now `show_in_drawer`.
- The other buttons of Unity with this name send `SIM HISTORY`, as the typed command, and its answer shows in the log.

### 5.15 CL.53 — carrier journeys

| | |
|---|---|
| Server must have | CL.50 |
| What happens | **the desk goes, and its legs move to the ship's own card,** beside the voyage strip of CL.32. Plan and Depart go with it (§3.21) |
| Web deletes | the journey half of `parseJourneyAndMindWorkshopLines`, and so the last of it; `buildCarrierJourneyAdvisor` with its card |
| Unity deletes | the twins |
| Terminal | the ship's drawer gets the legs. Nothing to delete |
| Lists | family `journeyWorkshop`; 3 hidden commands |
| Tests | the journey half of `TacSimWaveONJourneysAndMindWorkshopTests` and of `TacSimWavePGHullVariantRefitAndJourneyAdvisorTests`; their cases in `economy.test.ts` |
| Done when | a captain without a seat on the bridge sees every leg of their own ship, each with a real time from the server's clock, and a docked ship shows none |

**Built, with these differences.** Each of these holds on all three clients where none is named:
- **The legs stand over the filed sailing plan,** on the Sailing tab of the trade window and of the terminal's port drawer. The
  strip shows the ship that the player is aboard, and anybody aboard reads it. The legs are in `hulls`, which has the ships of the
  player, and the filed plan reads that section already. So the legs show wherever the player stands.
- **Every ship on the list shows, and not the commanded one alone.** `@journey` listed them all too.
- **The words are the same,** and `web/src/lib/fixtures/voyage_legs_words.json` holds them, with the second at which each
  client asks again. The rules are in `voyageLegs.ts`, `TacSimVoyageLegs.cs` and `voyage_legs.rs`.
- **A leg says "passed", or in how much real time she arrives, in the words of the strip.** The seconds are worked out by
  the function that the travel desk has, from `due_ic` and `now_ic`, less the time since the answer. When that time is over it
  says "due now". A leg without a time says that it is unknown.
- **A ship that stopped shows `stopped_text`,** the legs that she passed and the ones not reached.
- **In the terminal a long line wraps,** and the legs take the rows that the filed plan, the check of the departure and the chosen
  port leave free. The lower edge of the drawer says how many lines have no room. Under the station walk on a terminal of 34 rows
  that can be all of them, and the wide drawer without the walk has more rows.
- **In Unity the times are drawn anew each second,** and a price limit that the player is typing stays as it is.
- **When the end of a leg has passed for a minute the ships are asked for once more.** No hint tells that a picket holds her,
  and the real answer is then a later time. Nothing is asked when the answer itself says that the time is over.
- **The length of a leg does not show.** The old desk had it in IC seconds, and the time of arrival tells more.
- **The proving bench stood in the same desk and stays,** with its button "Mind Bench". It opens on the press alone now: a line of
  a journey opened it too.
- The three commands are typed as before, and their replies show in the log.

### 5.16 CL.54 — vaults, assets, unit grants, the cargo of a lost ship

Two parts, one after the other. The web and Unity have one card and one parser for all of it. The terminal has no such
desk, and gets none.

| | a. Vaults, and the cargo of a lost ship | b. Assets and unit grants |
|---|---|---|
| Server must have | CL.48a, and `lots` of CL.28d. | CL.48b and CL.48c |
| Web deletes | the vault half of `parseFleetCustodyLines`; the rest of `parseWreckAndLedgerLines`; `buildWreckRecoveryLogisticsAdvisor` with its card | the rest of `parseFleetCustodyLines` with `tryParseUnitGrantJson` |
| | each field where a player types the number of a vault or a lot becomes a list to choose from, the vault of Deposit too | the acts by Q-53-38, each on the row of its asset. **Deposit** (`custodyDepositPreviewCmd`, `TacsimPortModals.svelte:1261`; `TacSimEconomyPanels.cs:6045`) goes there from the form, with the vaults of `deposit_into[]` |
| Unity deletes | the twins | the twins |
| Shown as text | the pool ledger and the reservations of a vault, on a press | the answer of Check Access, on a press |
| Lists | family `wreckAndLedger`; 5 hidden commands | family `fleetCustody`; 4 hidden commands |
| Tests | the wreck half of `TacSimWaveOIWreckLotsAndShipMindTests`; the wreck half of `TacSimWavePFTreasuryLiquidityAndWreckLogisticsTests`; the vault and wreck cases of `economy.test.ts` | `TacSimWaveOFFleetCustodyAndGrantsTests`; the asset and grant cases of `economy.test.ts` |
| Done when | a full locker has no Close button, and the cargo of a lost ship is chosen from a list | a rented rig is lent to a hired person from the window; a player whose titles come late in the world's list sees them, and so does one who only has a thing on loan; a thing that a contract asks for goes into the other party's vault without a number typed |

**Part a is built, with these differences.** The words are the same on the web and in Unity, and both have the same tests
against `port_finance_lost_ship.json`. They stand in `vaults.ts` and `TacSimVaults.cs`.
- **The desk is called Vaults.** On the web it stands below the treasury, in Unity on the History tab, behind Custody. It
  has a row for each vault, with what it is, whether goods lie in it, its things, and where a lost ship was last seen. In
  Unity each thing has a row of its own below the vault, because the buttons of one row do not wrap there. The
  lots that lie aboard a lost ship are listed below, with one button for each vault that `recover_into` names.
- **A vault that stays has no Close button,** and the reason of the server is a line of the row. Closing one and bringing a
  lot in take a second press, which names the vault. A thing is taken out on one press. It goes into the player's hands:
  the gate is for that alone, so the button for `to=here` is gone, and the typed command has it.
- **The clients ask again when the player comes to another room,** on each client by the id of the room.
- **The pool ledger and the reservations** are a press on the row of the vault, and their answer shows in the log, a further
  page too: the server's line names the command for it. The five commands are hidden no more.
- **The list to choose from** is what an ask on the exchange sells. The vault of Deposit was a second one,
  until part b. The list has the lots that no listing holds, and from `assets` the ships and the facilities, because `+market/post` takes those by title. What
  is only lent to the player, given up or frozen is not offered.
- **What an ask sells says who sells it.** A lot or a ship of an organization goes out with `as=` and its number, so the
  field for the organization is gone from the ask. An organization's thing is offered to those who act for it, which are
  those to whom the server names the claims on it. The first press names the thing and whose it is, and the listing fee.
  The fee is reckoned from the size of the lot in the feed, and a ship or a facility counts as one piece. When the thing
  or the fee changes, the press asks anew.
- **A choice that is gone** from its list is no choice any more. The field no longer begins with the number of the player's
  ship, so nobody offers her by mistake.
- **The family `wreckAndLedger` is gone.** CL.36b took what `+ship/mind` prints.

**Part b is built, with these differences.** The words are the same on the web and in Unity, and both have the same tests
against `port_finance_assets.json` and `port_fleet_grants.json`. They stand in `assets.ts` and `TacSimAssets.cs`.
- **There are two desks, Assets and Unit Grants.** On the web they stand below the vaults, in Unity behind the button Assets
  of the History tab, which was Custody. The button for the vaults stands there still.
- **An asset has Assign, Unassign and one button for each vault of `deposit_into`.** On the web the two boxes for who is to
  have it and what for stand on its row. In Unity they stand once above the rows, and each vault has a row of its own,
  because the buttons of one row do not wrap there.
- **What takes a second press:** Unassign, Assign of a thing that somebody has already, because they lose it, and a thing that
  goes into the vault of the other party of a contract. That vault is named by its contract. One's own vault takes one press.
- **A state that the server does not tell is never called good.** No row says that a thing is free of claims or not reported
  stolen, because a covert report is not told to everybody.
- **The assets are asked for again** when the player comes to another room, and when `vaults` or `contracts` changes. So the
  desk holds those two sections while it is open.
- **A loan is made from `can_lend`:** the player chooses the unit, with the grant that it rests on, and then the right. The
  number of that grant goes with the command, and the second press says when the loan ends. The person is still typed by
  number.
- **Neither client speaks of `return-only`.** The game notes it on a grant, but nothing acts on it yet: a grant that has
  ended allows nothing. So the form does not offer it, and no row promises that a unit may be brought back. The typed
  command still takes it.
- **After Lend and Revoke the list is asked for twice,** at once and two seconds later, because no hint tells of a grant. It is
  asked for again when a grant on the screen has ended.
- **Check Access has a list of the ships and rigs** of `assets`, `hulls` and the grants. A rig of an organization that is in
  none of them takes the typed command. It no longer asks whether the right may be lent on, because `can_lend` says that.
  Its answer shows in the log.
- **The typed lists `@asset/list`, `@asset/show`, `@unitgrant/list` and `@unitgrant/check`** are hidden no more. No window
  sends the first three. The buttons for them on the two cards about a ship's readiness and her sale are gone, and the first
  card no longer counts assets and grants. Both went with CL.35.
- **`startDeskList` keeps no page of a list any more.** Only the assets and the grants had pages.

### 5.17 CL.55 — declared operations, and what goes with them

Two parts: a is the move, and b only deletes, so it can land at any time. The terminal has no such desk, and gets none.

| | a. Declared operations | b. The order of battle, and the sale to a vendor |
|---|---|---|
| Server must have | CL.45a | nothing |
| Web deletes | the half of `parseCampaignForcesAndOpsLines` that reads operations, with the `OP_*` patterns of `economyLines.ts`. When b has landed that is the whole function | the rest of that function, and the order of battle with its buttons; the sale with `parseVendorCustodyLines` and `VENDOR_CUSTODY_OFFER_RE` |
| | the form shows the terms as they stand, and the second press of Activate names the operation and the bond. **Drop** is new, from `can_drop`, and asks twice | — |
| Unity deletes | the twins | the twins |
| Lists | the operations' part of the family `campaignForcesOps`; 4 hidden commands | families `campaignForcesOps`, `vendorCustody`; 2 hidden commands |
| Tests | `TacSimWaveOPOperationsTests`, and the operations' cases in `economy.test.ts` | the formations of the same file; the sale in `TacSimWaveOKCorridorAtlasAndClockTests`; their cases in `economy.test.ts` |
| Done when | a running operation is not called declared; a declarer reads back every term that they set, and drops an operation that they never activated | no window shows a formation or sells to a vendor, and the typed commands still answer |

**a is built, with these differences.** The words are the same on the web and in Unity, and both have the same tests
against `campaign.json`. They stand in `operationsDesk.ts` and `TacSimOperationsDesk.cs`. What the Squad window reads of
`campaign` they take from the readers of CL.58.
- **The whole plan is in the row,** so Inspect Full and Full Plan are gone. A reader of the plan who did not declare it gets no
  terms and no button for its state. A notice says that its declarer is not disclosed, and that it does not tell whether the
  operation has begun, was called off or is over.
- **What the second press names:** for Activate the operation, the amount of the bond, its account, and who gets it if the
  operation fails, with their account. When the server left one of these out, the button is off. Concede names the same, Drop
  the operation, and to take a unit out the unit. Commit takes one press.
- **A name that the feed does not send** leaves the number that the declarer typed, as `#5` or `org:5`.
- **The window of an operation that is only declared has no time yet:** the row says how long after the activation it opens.
- **A bond is not called reserved when the money has gone,** though `bond_state` stays "reserved": `hold_id`, or an operation
  that is over, decides. The second press of Drop follows the same rule: it promises the bond back only while the money is held.
- **The operation and the term are chosen from lists.** Below them stands how the term is set now and what it takes. Those that
  only clear something need no words. The words of the box go when another term is chosen, and the default "public" is gone.
- **Commit Ship is on the row,** by the same function as in the Squad window. Any other unit goes in and out by its number,
  because the feed does not name those of others. The player's own have a button to take them out. In Unity each has a row of its
  own.
- **The operations are asked for again** when `hulls` or `accounts` changes, because no hint tells what `can_activate` and
  `can_join` ask of them, and once when a time of a window has passed. That an account's own rule asks for an approval the
  window learns from the answer, which is in the log.
- **To declare takes one press on both clients.** It costs nothing, and one that was not activated can be dropped. The box is
  emptied when the list has the new operation. It takes 240 letters now, as many as the server does, and not 160.
- **`@op/list`, `@op/show`, `@op/brief` and `@op/full` are hidden no more.** Who types one reads the answer in the log. The
  special care for a typed `@force` on the web is gone with the family. The list of the Unity coordinator keeps `@op`, beside
  `@formation` and `@force`, for the reason below.
- **`startDeskList` has gone with the captives** (CL.38b), which were its last list.

**b is built, 2026-12-23.** Three things that the table does not say:

- **Join takes a unit, and no formation any more.** The box of an operation offered `fm1` too. The typed
  `@op/join` still takes one.
- **Staff can register a vendor that buys,** with `@market/vendor create`, at 30% of the reference price unless they
  say otherwise (`crates/mush-market/src/commands.rs`). No script of ours does. The typed commands then do the whole
  sale: `+market/sell`, `@contract/accept`, `@vault/deposit`.
- **`@formation` and `@force` stay in one list of the Unity coordinator,** the one of the trade window's questions.
  While such a question waits, the coordinator keeps lines that begin like its answer out of the log, and "No
  formations exist." begins like one. The list keeps a typed answer in the log. The web store has the same care for
  `@force` alone (`recordOutboundCommand`): its "Permission denied." reads like an answer to `@op`. That goes with the
  family `campaignForcesOps`, in a.

### 5.18 CL.56 — home and guests

| | |
|---|---|
| Server must have | CL.43 |
| Web deletes | `TENANCY_HEAD_RE`, `GUEST_LINE_RE` and their branches, the last ones of `foldQuartersAndRelayOutput` |
| Unity deletes | the twins |
| Terminal | rows for homes and guests, with Admit, Send Away and Move Out for the first time. The tab no longer sends `+guest`, which refuses everybody without a home |
| Lists | family `quartersAndRelay`; 2 hidden commands |
| Tests | the home cases of `quartersAndRelay.test.ts` and `TacSimQuartersAndRelayTests` |
| Done when | a guest in another room can be sent away; a home under review says so; the second press of Move Out says when it ends the home for everybody |

**Built, with these differences.** Each of these holds on all three clients where none is named:
- **No button acts on a home under review.** Its row has only the number and the name, so nobody can say what a move ends
  there. `+home/leave` still works for who types it.
- **Move Out is off while the server does not say whether it ends the home for everybody** (Q-53-7). Moving out goes out once,
  as the acts of CL.38a do. In the terminal the second press does not name the home, which stands on the row, so that a long
  name cannot push the rest off the line.
- Send Away takes one press, as Uninvite does. In the terminal every row takes two. It names the guest by number, so it
  reaches one who is gone from the game too, and that one reads "somebody who has left the game".
- The name of somebody to admit stays in the box until the home has them. In the terminal the line comes back with Up.
- Unity has one box for all homes. With more than one home the player selects which it is for, as before.
- The rent shows the numbers of the lease and of the obligation. The amount and the date are with the debts.
- **No hint says that the rent is owed by somebody else now** (§3.14), so what Move Out says of the others is as old as the
  answer. Refresh asks again.
- The command builders of a home are left, in `quartersAndRelay.ts` and `TacSimHomeCommands.cs`, and none of them goes without the
  number of the home. The first also has the commands of a station, which the trade window reads.
- `+home` and `+guest` are hidden no more. Who types one reads the answer in the log. The line "waiting for you" shows there
  alone, as it is not in the feed.

### 5.19 CL.57 — travel and stakeout

Two parts, as in CL.55, and for the same reason.

| | a. The journey, the checkpoints, what is held | b. The roads, and setting out on one |
|---|---|---|
| Server must have | CL.44 | nothing |
| Web deletes | the patterns from `STANDING_VEHICLE_RE` to `STOP_WAITING_RE` in `travelSeatsOrders.ts` with their branches, but for the two of part b | `ROUTE_ROW_RE` and `STRANDED_ROW_RE` with their branches; the list of roads and Depart |
| Unity deletes | the twins | the twins |
| Terminal | rows for the journey, the checkpoints, what is held and whom one waits for | nothing: it lists no roads |
| Lists | 2 hidden commands, in the terminal 3 | 1 hidden command, `+travel` |
| Tests | the travel cases of `travelSeatsOrders.test.ts` and `TacSimTravelSeatsOrdersTests` | the road cases of the same two files |
| Done when | a passenger on the bus has no Turn Back button; a watch and a hold are still there after a reload; a hold by `+intercept` shows when it ends, and one by a stakeout says that it lasts while somebody watches | no window lists a road, and `+travel` still answers |

**Built, with these differences.** Each of these holds on all three clients where none is named:
- **Every time is a real one, and counts down between two answers.** It is reckoned from the clocks in the header of the
  answer, and the player's own clock only counts what has passed since. The rate is 24 to 1, as for the void offer. A time
  that has passed reads "now": each checkpoint that a journey passes and the end of a hold have a hint, so nothing asks by itself.
- **A passenger has no button at all.** The server's reason would tell somebody aboard a bus that they do not travel. The
  same goes for a ship and for somebody who is stranded.
- **The button is Turn Back or Stop Here,** and a line beside it says where that leaves the player. It is off while the
  server does not say which of the two it is (Q-53-7). The terminal asks for a second press, as on every row, and the others do not.
- **Of a ship there is her name alone** (§3.15), so the line says that `+travel/status` has the rest. Of a road that
  somebody is stranded on it says that `+travel` lists the two ends: no window has Depart any more.
- **An order to wait repeats the name and what it does,** "If they come to where you are, you stop them." When it is gone the
  window says "You wait for nobody" and not why. A test on each client puts more about the other into the row and reads the
  same words.
- **Every release goes by number from its own row.** So the box for a name only intercepts, and has no Release. Somebody who
  has left a checkpoint while their hold goes on has no row (§3.15), and types `+intercept/release <name>`.
- A typed name stays in the box until the watch has it, because the server can refuse it. A vehicle counts by a part of its
  name, as the command takes it. In the terminal the line comes back with Up.
- Watch sends the whole name of the checkpoint. The builder cut a name at 64 characters.
- **Two changes have no hint,** so a line on the card says that Refresh looks again. The bus comes and leaves by the
  clock (§4): "No vehicle stands here" has the line, and so has the card of a vehicle that stands here. A press on Hold
  Vehicle after it has left is an order to wait for it, in place of the order before. A ship docks (§3.15): the card of
  a ship under way has the line. When she leaves port, "You are not traveling." stays until a Refresh.
- **The family `travelSeatsOrders` is left for CL.58,** with the seats alone in it. Its files still have the commands of a
  journey, a watch and an order to wait. `refreshTravelSeatsOrders` of the web's store keeps its name, because the test of
  the World window calls it.
- `+travel`, `+travel/status` and `+stakeout` are hidden no more. Who types one reads the answer in the log.

### 5.20 CL.58 — seats and the muster

| | |
|---|---|
| Server must have | CL.45b |
| Web deletes | the four `SEAT_*` patterns, and with them `foldTravelSeatsOrdersOutput`, unless CL.57b still waits; the three `MUSTER_*` patterns. Decline loses its button. The muster's operation is chosen from the list and not typed |
| Unity deletes | the twins |
| Terminal | rows for the seats, with Activate and Leave for the first time, and for the muster |
| Lists | family `travelSeatsOrders`; 3 hidden commands |
| Tests | the seat cases of the same two files; the muster cases of `relayFoundryAndMuster.test.ts` and `TacSimRelayFoundryAndMusterTests` |
| Done when | after a reload the driver of a seat can still leave it, also when its offer has lapsed; a seat that somebody else took has no Activate button; the seat names the unit, the NPC and the task |

**Built, with these differences.** Each of these holds on all three clients where none is named:
- **A seat has the one button of its state:** Accept while it is open, Activate once it is the player's, Leave Seat while they
  drive it, and none when somebody else has it. The other gates of a row are false for a reason that says nothing there.
- **Leave Seat asks twice, and so does Activate while the player drives another seat,** because whoever gives a seat up cannot
  accept it again (§3.16, Q-53-7). The second press names the seat that goes. The billets have the same Leave Seat, for a member
  of the crew whom the player directs, and it asks twice there too.
- **An offer shows how long it still runs, in the player's own hours.** No hint says that it has run out, so the window asks
  once by itself then. A driven seat has no such time.
- **The operations to choose from are those of which the player reads the plan.** One that is resolved or aborted is not
  listed, and neither is one of which they read only the notice. Nothing is chosen when the tab opens, so the muster is asked
  for on the press.
- **The declarer commits their ship from the same list** (Q-53-36). The button is there while `port.fleet` says that they
  command a ship which is not in the operation. It is drawn from `can_join`, and off with the reason. **An organization's
  ship in port with nothing filed has no captain** (§3.16), and the operation does not name her when she is in it. A hull says
  it with a new flag, `is_captain`, from the `helm_holder` that the campaign asks. The window has no button for her then, and
  says that the player can commit her from the filing of a passage until she docks. Staff have the button always, because `@op/join`
  takes any unit from them: `max_live` is null in their header. Whether she is in another operation the server says when it
  refuses. For any other unit, for a ship that the player commits by `force.command` on her formation, and to take one out,
  there is the desk of the declared operations.
- **An operation without a station says which of two it is:** none of the player's units is in it, or none of them has a
  station yet, and then it names `+helm/station`.
- A line under the muster says that nothing tells when somebody sits down or leaves. Refresh asks for it again, and so does
  each act on a seat.
- A roster that is locked has no Lock button. The command refuses a second lock (§3.16). Whoever
  reads the plan of somebody else's operation has none either.
- In the terminal the seats stand on Travel & Cmd and the muster on Foundry & Muster. Enter on an operation shows its muster
  below it. Each station is a row for the cursor, because the list scrolls with that alone.
- **The family `travelSeatsOrders` is gone.** Its files keep the commands of a seat, a journey, a watch and an order, and the
  command of the lock is in `relayFoundryAndMuster.ts` and its twin. The family `relayFoundryAndMuster` has the foundry and
  the cruiser alone in it, for CL.59.
- `+seat/list`, `+crewcall/list` and `+muster` are hidden no more. Who types one reads the answer in the log. `+seat/decline`
  still answers who types it, and has no button.
- **A test of the World window used the seats** to show that the refresh after a refused command hides nothing. It uses the
  relay foundry now.

### 5.21 CL.59 — the relay foundry and the relief cruiser

| | |
|---|---|
| Server must have | CL.47a |
| Web deletes | the `FOUNDRY_*` patterns, `RELAY_CARGO_RE`, `FLEET_STATUS_RE`, and with them `foldRelayFoundryAndMusterOutput`. The Postmaster's consent and Remove Pair ask twice |
| | in the trade files: the two buttons that send these reads on each of three relay planner cards (`economy.ts:21654`, `:24841`, `:26449`), and the words that a player can make a pair there |
| Unity deletes | the twins |
| Terminal | rows in place of the raw reply |
| Lists | family `relayFoundryAndMuster`; 2 hidden commands |
| Tests | the other cases of `relayFoundryAndMuster.test.ts` and `TacSimRelayFoundryAndMusterTests` |
| Done when | a player who is no official sees no count, and not zero; the owner of a pair gets the Collect button, and an official who does not own it gets none; somebody at one end of a private pair can press Discover and reads nothing about the other end |

**Built, with these differences.** Each of these holds on all three clients where none is named:
- **The relay planner cards of the trade window send no command of the foundry or of the cruiser** (TL1), because the Squad
  window has both. Each of them says that only officials of the lunar foundry can order blanks and pairs there. So does a fourth
  card, the one on the manufacturing chain, which said "Pair(s) Ready" and named `@wo/draft`.
- **Nothing is typed any more.** A pair and a half are rows, and a command takes its number from the row. A half has the one
  act of where it is: Load, or Unload while it is aboard, and none once it stands installed. The other gate is false then for
  a reason that says nothing there.
- **A half is "your half", with its number.** When a player has one half of a pair, no line says that there is another. The
  name of a half that stands installed is the one that `look` shows, and it says which of the two it is.
- **The first refit asks twice too** (Q-53-7). The cruiser takes no other pair after it, and that pair can be put up nowhere
  else. When it goes back after a removal, one press does it. In the terminal each act takes the second Enter.
- **Discover asks twice too, and says what it does.** The first discovery of a pair goes into the public chronicle for good,
  with the name of whoever found it, and advances the Concord's campaign. The owner of a pair can press it at their own half.
- The second press of Fund Fleet has the number and the size of the payments from the feed.
- Whether the cruiser relays has no line when the server sends null. That is no "unknown", because the feed then says that it
  is not for this player.
- **The vault of the foundry and the lot of each pair show in no window.** The feed has neither, and both are in the answer of
  `+relaypair`, which an official needs for the orders of the industry anyway.
- The two sections are asked for again in another room, because no hint says that a player came to the foundry or to a half.
- In Unity the foundry and the cruiser stand between the relay board and the receipts, on the tab of the homes, and each act
  of the program has a row of its own. In the terminal they stand below the muster, and the six rows of commands there are
  gone: `/install`, `/claim` and `/receive` were never among them, and stay typed.
- In Unity `IngestSystemLineScoped` and `IngestMailReadOutput` went too, since the foundry was the last desk of that window
  that read a line. The letter still takes every line for 4 seconds, and the list names that until CL.62.
- Tests that used the foundry as an example of a desk that reads text use the sailing plan now (`+ship/orders`, CL.33). One
  of them is in a test file of the World window.

### 5.22 CL.60 — the Isidis operation

Of the small desks this one matters most to a player today.

| | |
|---|---|
| Server must have | CL.47b |
| Web deletes | the five `OP_*` patterns and the branch for the operation, the last one of `foldWorldAffairsOutput` |
| Unity deletes | the twins |
| Terminal | this desk for the first time. Its row promises Isidis today and sends `+territory` |
| Lists | family `worldAffairs`; 1 hidden command |
| Tests | the operation's cases of `worldAffairs.test.ts` and `TacSimWorldAffairsTests` |
| Done when | a decided operation is not called active; a job that starts at another port has its button off and says where to take it; the past results show |

**Built, with these differences.** The words are the same on all three clients, and each has the same tests against
`port_network_isidis.json`:
- The terminal's row did not send `+territory` any more but `+operation`, on a press. It is gone. The rows stand on the
  tab "Clocks & Map", above the territory.
- **An escort is told from its fields and never from its `subject`.** While nobody has taken the haul that it was posted
  for, the clients say "whoever takes the haul". The server named object 0 there: on the board, in the list and the preview
  of `+escort`, and in its answers to a post and an accept. It says the same words as the clients now.
- An escort has a button for each ship of `with`, each from its own gate, and the command names that ship. Before, it took
  the ship that the client held for the player's own. When no ship will do, there is one button with the reason of the row.
- A job goes out on the second press and once, as the sale into the bid does. The first press names what it pays, its bond
  and its term, from the row. When one of those is not there the button is off (Q-53-7). On the web and in Unity the first
  press no longer asks for the preview of the command. That preview has one thing more for a haul, the declared value of
  the goods, which the section does not have. In the terminal the first Enter still asks for it.
- "Sell All" cannot say how much will be sold: the section does not say how much the player holds. It names the most that
  the bid takes and the price of a tonne.
- **No hint tells of this section** (§4). The clients ask when the tab opens, after the player's own act, when the player
  comes to another room, when their ship docks or leaves (the number of `port.trade/ship`, because a pilot who arrives
  stays in the same room aboard), and one minute after `opens_ic` or `closes_ic`, because the server moves an operation
  on once a minute at the slowest. How long it settles is not known, so its result shows after a Refresh or when the tab
  opens again.
- The time until the window opens and closes is by the IC clock and in real hours, at 24 to 1, as the void offer has it.
- Unity shows every job, where it had room for two.
- The colors of a standing were in the reader that Unity deletes. They are in the World window now.
- `+operation` is hidden no more. Who types it reads the answer in the log.

### 5.23 CL.61 — the site builder

| | |
|---|---|
| Server must have | CL.46 |
| Web deletes | `foldWorldgenBuilderOutput` with its five patterns |
| Unity deletes | `TacSimWorldgenBuilderParser.cs` |
| Terminal deletes | its pane of raw text. The tab sends the same command twice today, as `+build` and `+build/status` |
| Lists | family `worldgenBuilder`; 3 hidden commands |
| Tests | `worldgenBuilder.test.ts`, `TacSimWorldgenBuilderTests` |
| Done when | a question that holds a dash can be answered; a proposal that failed says why; a plan that is finished shows without a press |

**Built, with these differences.** The words are the same on all three clients, and each has the same tests against
`build.json`. That sample has one proposal whole. For the list, the tests take from it the five parts that §3.17 says
are null there.
- The terminal did not send `+build` twice only: it had seven rows that sent or prepared a command, with the number left to
  the player. They are gone. Each act stands under its proposal or on its place, with its gate and its number.
- **An answer, feedback and a brief go out whole.** The web and Unity cut them at 400 characters without a word. Now they count
  the bytes, as the server does, and the button is off with the two numbers when there are too many. The words stay in the
  box until the feed has them, because the server can refuse them. In the terminal a refused line comes back with Up.
- **Each question has a button of its own,** also one that is answered. Unity had one button that took the first open question.
  Its one box serves every question and the feedback, as before, and empties when another proposal is opened. The web keeps
  the words for each question and each proposal.
- **Build It takes a second press now** (Q-53-7), because nobody can withdraw a proposal that is built. Withdraw had one
  already. Both name the proposal and what it ends, and go out once. A brief, an answer and feedback take one press.
- A place comes from the list and goes out by its `id`. The kind is one word; two words turn the button off, where before
  the second one was dropped. In the terminal, Enter on a place puts `+build/place shop <id>=` in the box, and the player
  changes the word. It cannot leave a gap in the middle of a line.
- **The words of a reviewer are in the ticket.** The web and Unity have a button on the request that opens it on the tab of the
  tickets. The terminal names the ticket and the tab.
- **No hint tells of `places`** (§4), but `can_place` depends on the player's standing. So the clients ask for the places when
  the number of `build/standing` changes, when the player comes to another room, after their own act, and on Refresh. The
  limits that go by the clock show after a Refresh only.
- The page says once that the names in the plan, the findings and the questions are the words of the building agent, which
  is a model, or of a player. No client reads anything from them.
- What staff ask for without a request has no review, so Build It does not promise one there.
- `+build`, `+build/status` and `+build/show` are hidden no more. Who types one reads the answer in the log.

### 5.24 CL.62 — the ways in, and the letter

The last unit of the second chain. By now no desk of the two windows reads a line.

| | |
|---|---|
| Server must have | CL.51 |
| Web | the World and the Squad window get the strip of replies that the trade window has (`serverLines`, `TacsimPortModals.svelte:3061`), if CL.40 has not brought it. Nothing to delete |
| Unity deletes | `IngestServerOutput`, `IngestServerOutputScoped`, `IngestRecapLineOnly` in `TacSimSceneAndIntelModal.cs`; the 4 seconds of `AppendMailReaderLineOnly` in `TacSimSocialAndMailModal.cs`. The other two ways into that window went with CL.59. The mail reader shows `message` of the feed |
| Terminal | both `observe_sys_line` only append now, and get a name that says so |
| Tests | the scoped cases of the Unity tests of both windows |
| Done when | somebody who arrives right after a letter is opened does not stand in the letter |

**Built, with these differences:**
- **CL.36 took the last way in.** It moved the card of the end-user register, so no desk of the two windows reads a line,
  and `IngestServerOutput` and `IngestServerOutputScoped` are gone. `IngestRecapLineOnly` was gone before.
- **The web needed nothing.** CL.40 has brought the strip to both windows. The mail panel of the web and the mail screen of
  the terminal open a letter in the log, as row 90 says, so only Unity asks for `message`.
- The reader shows the headings that `@mail id:<n>` prints, and below them the letter as the words of another person: in
  their own color on each line, so that a `From:` written into a letter does not look like a heading. The whole letter
  can be read, where the reader kept its last 24 lines. The window still sends `@mail id:<n>`, because the feed does not
  mark a letter as read, and that prints the letter in the log too.
- A letter that is not in the box says so, and so does a lost or refused answer. Nothing hints that a letter changed, and
  only what became of its copies can change. Refresh asks for that again.
- **`mail` has a sample file now,** `mail_letter.json`, which a test in `crates/mush-mail` holds to the server. Unity's
  tests read it, as rule 3 of §5.1 wants, and change it for a forged heading, a null and a key that is not there.
- The terminal's desks share one function, which is `append_lines` now. No desk there sends a command when a tab opens, so
  the list of such commands (`refresh_queries`) is gone.
- Gone with it, because nothing used them: the folder list and the delivery text that Unity kept and never showed, and
  three test hooks of its World window.

### 5.25 CL.41 — last

When every row but those of CL.10 is gone:
- the 6-second windows of Unity and the 2.2-second one of the terminal. On the web nothing reads a reply for a desk any more,
  so `classifyPendingParserFamilies` and its windows went when CL.38b, CL.39 and CL.53 to CL.55 came together, with the families
  that the gate looked for and with the urgent-line test of the web;
- `SequentialBatchDispatcher` and `TacSimBatchCommandQueue`. A batch then sends one act, asks for the section, and
  goes on when the answer is there. An act that ends later waits for its hint;
- the urgent-line tests of the other two, and what is left of the three lists of hidden commands;
- the guard that holds commands back while a void offer is open.

The small desks use all of these too, so this unit comes after CL.52 to CL.62. With it no desk on any client reads
printed text.

**Built, with these differences:**
- **A batch** is `batchRun.svelte.ts` on the web and `TacSimBatchCommandQueue.cs` in Unity. The terminal has none. One
  table there says for each command which section shows that it is done, and by what:

  | Act | Section | Done when |
  |---|---|---|
  | `+market/withdraw` | `port.finance/my_listings` | its row is gone, or cannot be withdrawn any more |
  | `+market/accept` | `port.finance/my_orders` | its order is not open any more |
  | `+market/buy` | the same | an order with a higher number than any before is paid. A refused one can leave an open order, and that is no purchase. An old order that leaves the list is none either |
  | `+market/sell`, `@inv/move` | `port.trade/ship` | the hold holds something else |
  | `+works/collect`, `+yard/collect` | `port.industry/orders` | there is nothing to collect, and nothing is `settling` |
  | `+claim/renew`, in Unity | `port.operations/claims` | the term ends later |

- **A run stops** when the gate of the next act is closed, with the server's reason, or when an act does not show within 8
  seconds **(provisional)**. The act that was refused has its own line in the log at once, but nothing tells the run
  sooner: a section that has not changed yet can still change with a later tick. The player reads "2 of 3 went out. Not
  sent: ..." in the window and in the log, also when the window closes or the connection is lost.
- An act can show in its section a moment before the server is free for the next one: a listing is gone before its goods are
  back. The next act goes out a quarter of a second later at the earliest. If that is ever too early, the server refuses it
  and the run stops. This was not tried against a live server.
- **The first act of a run waits for its section** when no window shows it. That is a quarter of a second.
- **Unity's quest journal** sent `+quest` each time it opened, and showed the reply for a server without the quest feed.
  It asks for the feed `tacsim.quests` now, and REFRESH does too. It was the last command that a window sent when it opened.
- **The bounds of a mail and of a recap** went on the web and in Unity. The server marks what another person wrote
  (`player_text`), and no chip comes from that. In Unity a line with such words no longer goes on the walls of the
  station, or a letter would stand there. `@mail/read` marks the names in `From:` and `To:` too, for the same reason.
- **One guard stays, in Unity.** At a login it sends two commands that nobody typed: `+avatar/set`, for a look that was
  picked at the login, and the step out of limbo. Each would end an open void offer, so they wait until the server has said
  that there is none (`MayHoldVoidOffer`). It can go when the server takes the look with the login and lets a new
  character begin at the port. The guard on a window's own questions is gone on all three clients.
- The logs at the foot of Unity's trade tabs stay. They only show, so their way in is `ShowTabLog` now.
- The list of readers keeps the rows of CL.10 alone. The part that listed hidden commands is gone, and its test now refuses
  any of the names that hid a reply.

### 5.26 What stays text, and why

| What | Why |
|---|---|
| Every sentence that a command prints to the log | text is for people (doc 53 §5, rule 2) |
| A refusal | the server's words are the best ones; a client shows them and takes nothing out |
| Receipts: paid, filed, withdrawn, struck | the section shows the result; the sentence is for the log |
| The reading matter | nobody acts on a value in it. Notes and law receipts are not in it (§5.3) |
| Lines on each waypoint, wall gauges, notice boards | scenery. Nothing is decided from them |
| What people say, and the gestures it causes | it is speech |
| The history of one account, one lot's lineage | typed commands. No button needs a value from them |
| The pool ledger and the reservations of a vault | only read, on a press. How much is free is `movable_qty` of `port.trade` |
| The answer of Check Access | one sentence, on a press, about a unit and a use that the player picks (§3.19) |

**Built 2026-12-24 (CL.10b):** the offer chips were on this list until the clients read `panel.offers`. Their buttons
come from it now, and no line of the game makes one. `+passage/board`, `+sortie/board` and the jobs of a board have their
buttons in the Jobs desk of each client, from the gates of `port.jobs` and `port.fleet`. The goods of the player's
own sale are asked for again from their row of `my_sales` in `port.finance`, below the orders of each exchange desk.

The words of a traveler or of a person with a quest still have their command whole in the log and over their heads. A
client cannot leave it out yet: the server tags a command as an offer in the reply to a command and not in what a person
says aloud, and the list of the offers comes up to a second after the words.

### 5.27 CL.6 — the server's figures in one file

**Built 2026-12-23.** `crates/tacsim/src/client_reference.rs` writes `web/src/lib/tacsim/reference.json` from the
packs and constants of the server, and fails when the two differ. A changed goods row, port, hull or constant fails CI
until somebody runs `TACSIM_BLESS=1 cargo test -p tacsim --lib client_reference`. The web reads the file through
`reference.ts`, whose types are the file's own keys, so a wrong name does not compile. Unity reads it through
`TacSimReference.cs`, where a wrong name throws, and the builder puts it into the player.

These copies of a server value are gone. Each was typed on both clients:

| Copy | Was in | Who computes with it |
| --- | --- | --- |
| Mass, volume, stowage and catalog price of the goods | `economy.ts`, `trade.ts` and both C# files, five tables | haul size, hold mix, locker, customs duty, every cost of materials |
| Works and yard recipes, hull bills | `economy.ts`, `tradePlans.ts` and both C# files, nine tables | the catalog of the works tab; refining, smelting, craft-or-buy, yard and relay planners |
| Bids and asks of the houses | `trade.ts`, `tradePlans.ts` and `TacSimTradeAndShipState.cs`, eight ladders | payout of a cargo, ore return, works margin, sale hints, while no bulletin is read |
| Routes and their hazard, and how far each body is from the sun | `economy.ts`, `tradePlans.ts`, `trade.ts` and both C# files, five tables | the threat card, the relay lag of a voyage |
| Terms of the Co-op, the relief office, Occator's leases, licenses, claims, the locker | `economy.ts`, `trade.ts` and both C# files; the license's price also in `ChartScreen.svelte`, `TacsimSceneDeck.svelte`, `TacSimMissionOverlays.cs` and `TacSimSolarSystemMap.cs` | the Co-op's share, lease or build, claim and site cards; the buttons that buy a license |
| Hulls, fits, mounts, magazines, tools, cores, sensors | `economy.ts`, `TacSimEconomyParsers.cs`, about thirty tables | bay, ordnance, rig, landing and interior cards |
| Shops, tariffs, fees, polity duties, orgs, raiders, relays, people for hire | the same two files | workshop, facility, duty, liquidity, threat, relay and crew cards |

The readers are the cards of `TacsimPortModals.svelte` and `TacSimEconomyPanels.cs`, but for four: the ore return
(`TacsimSceneDeck.svelte`), the wash market (`QuarryScreen.svelte`), the profit of a passage (`ChartScreen.svelte`) and
the ports of the plan (`game.svelte.ts`). Of the trade figures the terminal types only its list of
ports and what a locker holds. One test compares both with the file. Its cards of the simulator's hulls and its
docking limits are no trade figures, and are typed as before.

**What a client does without a live price.** Until a bulletin is read, a planner takes the posted price of the file.
Once one is read, a port without a quote has no price, and its row, its rank and its plan button go: the posted one
never stands in beside live ones. A posted bid counts for no more than the house takes. The outer trade legs, the
bunkering atlas and the hint beside an ask give posted prices at any time, and say so. The cards of what a works makes
take the posted buyback of a part where the port here has no bid for it.

**The chart alone knows a passage.** The table of days and burn for fifteen pairs of ports was invented (Ceres to Titan
in 28 days; the lane has no such leg). It is gone. The `base_s` of a route's legs is no answer either: the planner reads
it only for a hop on one body, and between Ceres and Stickney it is nearly three times the real passage. So the file has
no time of any route. A run that the chart in view does not show has no net a day, and is listed after those that have
one. The two passenger cards, the corridor card and the outer trade legs take their days from that chart, and without
one they show no days, no stores and no order for stores. The threat card and the Co-op's specs of a Dray show no time.

**Still typed:** the names and the count of the port's people (`buildSixPortCastDirectory`), what a card says in words
(whether a screen stops a lone salvo, what a hull is good for), and the integrity of a torpedo, which is a number inside
`space/bubble.rs`.

**The golden files.** `trade_twin_parity.json` has a Rust reader for each of its groups. Of the 159 sections of
`studio_twin_parity.json` two had one, the odds of a shot and the range of a laser. **CS.10c** did the rest: the file
holds nine sections, and `crates/tacsim/src/client_reference/studio_twin.rs` works each out by the server's rules. A new
section that has no reader fails that test. [Doc 53 §7.1](53-clients-and-studio-retrospective.md#71-the-units) says
what became of the others.

## 6. Questions for the owner

Numbered on from doc 53. **All were ruled on 2026-12-23. Q-53-35 to Q-53-38 came with the small desks.** Four things that look like questions are not, because a ruling answers them: another port's price
history closes (Q-53-10), the two bay presets go (Q-53-1), the terminal gets no planners (Q-53-26), and a plan is filed
by one act (Q-53-8).

**Q-53-30 — Which desks get no feed?**
- **Proposed default:** two groups.
  - *Shown as the server's text:* clocks, chronicle, recap, relationships, lore, notes, legal record, receipts, black
    box, corridor atlas, world clock, rules packs, teaching library. The player presses a button and reads the reply.
  - *Deleted from the clients, for three different reasons.* The typed commands stay. A desk comes back when its
    system is in play.
    - *Off or empty:* loaners are switched off. The ore deposits that the game opens are for the rigs and for orbital
      mining, and `@extract` refuses them. Only staff can open another, so the extraction license has nothing to work
      on.
    - *Another desk does it:* bare work orders, which `+works` does with more checks. The vendor list, whose rows only
      fill in the search of the exchange.
    - ***It works, and any player can use it,*** but it is no part of play now: declared operations, with the order of
      battle and the muster, and selling one object to a vendor. The web has a form that declares an operation and
      activates it.
- **Alternative (a):** the first two reasons only. The desks of the third stay as they are, on their text parsers,
  until the small desks move.
- **Alternative (b):** a typed section for each, with a decoder on each client.
- **Why:** a player acts on no value in the first group, so a few cards only lose their layout. The third reason is the
  one to weigh: a player loses a form that works, and has the typed `@op` until operations are in play.
- **Expensive to reverse:** no. Text can become a feed at any time.
- **Ruled 2026-12-23: at the default, but the two desks of the third reason stay.** Declared operations, with the order
  of battle and the muster, and the sale of one object to a vendor keep their windows, and move to a feed with the
  small desks of Q-53-34. *Found since: of these only the declared operations and the muster can work. The other two
  go, by Q-53-35.*
- **Built 2026-12-23 (CL.30).** A note has Edit and Delete on its row, and a law receipt has Preview and File Report. So
  these two are not reading matter. They get a section each (CL.29b) and keep their buttons.

**Q-53-31 — What happens to the two sortie desks?**
- **Proposed default:** both go for now. No client can make a draft; only a typed line of JSON does. So both are
  empty until somebody types one. They come back as one desk, together with a form that makes a draft and a
  `sorties` section with its gates.
- **Alternative:** build the form and the section now, as part of party and field. It is one of the largest sections,
  and it holds that step and the treasury back.
- **Expensive to reverse:** no. The typed commands stay as they are.
- **Ruled 2026-12-23: at the default.**
- **Built 2026-12-23 (CL.30):** both desks are gone.

**Q-53-32 — May every player know that a field is open at a mining site?** (B-544)
- **Proposed default:** yes to those who ask, as `+salvage/ask` tells anybody today. The `open_fields` section gives
  the site and the field's number and leaves out when it opened. The live hint goes only to players with a ship, a
  rig, a claim or a place in the field there.
- **Alternative:** only those players see the row at all, and `+salvage/ask` gets the same check.
- **Why:** doc 32 calls an open field a fact for everyone on the site. The feed made it a list of all sites at once,
  for a player who sits in a bar at Ceres.
- **Expensive to reverse:** yes, after launch. Players will build on what they can see.
- **Ruled 2026-12-23: at the default.**

**Q-53-33 — May a player read another port's job board?**
- **Proposed default:** yes, as `+market/jobs market=` allows today. `port.jobs` takes a `venue`. A trader can then
  plan the way back.
- **Alternative:** only the port they stand in, in the feed and in the command, as Q-53-10 rules for prices. Word of
  work becomes something that travels, or that somebody sells.
- **Why:** a job is an offer looking for a taker, and its poster wants it known. A price is worth something because it
  is not known.
- **Expensive to reverse:** yes, after launch. Closing it takes away what players then use to plan.
- **Ruled 2026-12-23: at the default.**

**Q-53-34 — How far does this round go, and may two chains run at once?**
- **Proposed default:** Q-53-2 says one desk at a time. That holds inside a chain. The World and Squad windows run as a
  second chain beside the trade desks, because they use other files and most of their data is in a feed already.
  The small desks that have no feed would wait until after the treasury, for a round of their own: home and guests,
  travel, stakeout, seats, relay foundry and fleet, the Isidis operation, the site builder, carrier journeys, asset
  custody, simulator history. Until then they keep their parsers, held by a Rust test as Q-53-2 rules.
  Two units are not in the order of Q-53-2: the subtraction (CL.30) and the exchange tab (CL.31). They run only while
  the next ruled desk waits for its server part, and no ruled desk waits for them.
- **Alternative (a):** strictly one desk at a time. Simpler to review, but the work on `port.network` stands idle until
  the treasury is done.
- **Alternative (b):** the small desks in this round too, so that no desk parser is left at the end. It takes about
  eight more sections or feeds.
- **Expensive to reverse:** no.
- **Ruled 2026-12-23: two chains, as in the default, and alternative (b): the small desks move in this round too.** At
  the end no desk reads printed text on any client.

**Q-53-35 — Three small desks have nothing behind them. Do they go?**
- **Proposed default:** yes, all three, as Q-53-30 ruled for what is off or empty. The typed commands stay, and a desk
  comes back when its system is in play.
  - *The order of battle.* No pack authors a kind of formation; the only ones are in a test fixture. So nobody can make
    a formation, staff included, and the list is always empty.
  - *The sale of one object to a vendor.* Every vendor that the game makes is registered with a buying rate of 0
    (`T/port/vendor.rs:667`, `T/port/seized.rs:166`), so the answer is always "That vendor is not buying that."
    Q-53-30 kept this desk and the one above because this document said that they work. That was wrong.
  - *The list of roads, and setting out on one.* The packs hold one road, the studio tour, and only its bus may take
    it. Between ports a player travels by ship (doc 18, Q-18-6). The other half of that desk stays: the bus that a
    player rides, and the stakeout.
- **Alternative:** a section for each (§3.15, §3.16; the vendors in `port.trade`). The order of battle would then show
  why nothing can be made, and the sale a refusal.
- **Why not the others that are empty today:** a home and a seat are given by staff, with commands that exist. The
  relay foundry is run by officials, whom staff appoint.
- **Expensive to reverse:** no.
- **Ruled 2026-12-23: at the default.** The deletions are parts of their own, CL.55b and CL.57b.

**Q-53-36 — May a captain commit their ship to an operation that they declared?**
- **Proposed default:** yes, whoever may command her. Today `@op/join` asks who controls the object, and no player
  controls a ship, so it refuses every one of them. An operation then has no effect in play, and its muster is empty for
  every player. The declarer alone moves the roster, so this is about their own ship and not about an ally's. The same
  rule then shows her in the muster. And as for any other unit today, whoever becomes her captain while she is committed
  reads the plan of the operation, and can take her out of it.
- **Alternative:** no. Both desks move as they are.
- **Why:** the ruling kept this desk as one that works.
- **Expensive to reverse:** yes, after launch. Players will build on it.
- **Ruled 2026-12-23: at the default.**

**Q-53-37 — May the cargo of a lost ship come in from anywhere?**
- **Proposed default:** yes, wherever she drifts, but only into a hold or a locker at the port where the player stands,
  and never cargo that is under a charter of the Co-op. `@inv/move` asks this already (`PortMovePolicy:934` in
  `T/port/market.rs`), and `@salvage/recover` does not.
- **Alternative:** as today: into any vault that they may use, at any port. A pilot of the Co-op then gets the cargo of
  a lost ship past the Co-op's share.
- **Why:** the command is older than that rule, and asks for four numbers. A list with a button makes it easy.
- **Expensive to reverse:** no.
- **Ruled 2026-12-23: at the default.**

**Q-53-38 — Which acts of the asset card keep a button?**
- **Proposed default:** Assign, Unassign and Deposit. The typed commands of the others stay.
  - *Deposit* works. It puts a thing that the player carries, such as a governed core from the shop
    (`cores_in_hand:312` in `T/hardware/counter.rs`), into one of their vaults, and Withdraw, which keeps its button,
    takes it out. It is also how a party to a contract hands over a thing: the contract alone lets them put it into a
    vault of the other party (`authorize_vault:550` in `crates/mush-economy/src/api.rs`).
  - *Transfer Title and Release Claim* are refused to nearly everybody who sees them. A person must take a title
    themselves, so an owner cannot give one away. From the window only an officer gets through, who takes a title of an
    organization in their own name (`authorize_title_receipt:523`, the same file). To give one to an organization takes
    a `scope=` that the window does not send. Only staff lift a claim, or a creditor, who cannot see the card.
  - *Set Upkeep* changes nothing. No rule reads the account that it sets.
  - *Write Off and Report Stolen* work, and harm only the owner. A ship that is written off is lost to them for good.
    A report stops the bay and every sale until staff lift it.
- **Alternative:** the last two keep a button, with a second press that says what is lost.
- **Expensive to reverse:** no.
- **Ruled 2026-12-23: at the default.**

**Seven more rules came with a review of the panels from outside.** All were ruled on 2026-12-24, at the default, and none
is expensive to reverse. The number of the finding stands behind each:
- **Q-53-39 — What does `+bay` tell somebody who only stands by a hull, or is held aboard her?** What the panel tells
  them: condition, sections and parts. No quote, and nothing of her hold (R1-02-01).
- **Q-53-40 — May a seat of a locked roster be taken up again after its offer lapsed?** Yes, as long as the operation
  runs (R1-04-02).
- **Q-53-41 — May a locked roster be locked a second time?** No (R1-04-04).
- **Q-53-42 — When does a defender read the notice of an operation?** From its activation on, and not while it is only
  declared. Whoever is offered a seat sees that seat before (R1-04-06).
- **Q-53-43 — Is the Concord Fleet's own relay pair a private pair?** No. Nobody is offered to discover it (R1-03-03).
- **Q-53-44 — Do the keys of the bridge do the same on all three clients?** Yes (R1-08-08). `help space` has the table.
- **Q-53-45 — Who closes a vault that staff have frozen?** Staff alone (R1-03-04).

**Decided here, and cheap to change:**
- Somebody who is offered a seat reads the unit, the NPC and the task, because they are asked to consent.
- A seat offer stands 28 IC days. The owner's rule for a wait on a player
  ([doc 10b](10b-e7-implementation-plan.md) §16) would let it stay short, because nothing is taken when it lapses. But
  7 IC days are 7 real hours.
- A declarer, and staff, read back all the terms of an operation. A declarer can also drop one that they never
  activated, which only staff can do today (§3.16).
- An order to wait for a traveler stays when their journey ends (§3.15). The hold of a stakeout still has no end of its
  own: it lasts while somebody watches there, however long. The window says so.
- An owner reads who has a claim on their thing, and for how much. Today only staff do (§3.19).
- Check Access stays, and shows the server's sentence (§3.19).
- Two cards that judge a ship's readiness go with the bay report, and get no gate in their place (§5.8).
- The desk of carrier journeys ends, and its legs go to the ship's card (§5.15). Its Plan and Depart never work for a
  player, and the rest is about their own ship.

**What is expensive to reverse in the rest of this plan,** without being a question: the home and the name of a
section once a client reads it, a fact once it is public, and who gets a hint. New fields, gates, limits and rates
are cheap to change at any time.

## 7. Units

### 7.1 The list

The numbers go on from CL.16. **CL.7 keeps its number** and means §3.4. **CL.9 is now the sum of CL.31 to CL.40 and
CL.52 to CL.62,** and its own test still closes it: opening a moved tab sends no command, and its parsers are gone.
**CL.42 to CL.62 are the small desks:** CL.42 to CL.51 on the server, CL.52 to CL.62 on the clients.

| Unit | What | Owns (one writer) | Waits on |
|---|---|---|---|
| **CL.17** | The wire (§3.1), without `revisions` | `T/port_feed_wire.rs`; the feed files; `client_sync.rs`; `manager.rs`; `service.rs` of the relays | the mended `port.operations` and `port.network` on main |
| **CL.18** | The cost of a pull (§3.2) | `T/port/coop.rs`; the indexes in `T/store.rs`, `crates/mush-economy/src/snapshot.rs` and `crates/mush-inventory/` | CL.17 |
| **CL.19** | `panel.changed`, in two parts (§4). a: the count and the frame. b: `revisions` in the header, and the marks for `port.trade`, for `hulls` and for the credit line. Later units add their own | a: new `crates/mush-core/src/panel_changes.rs`. b: `T/port_feed_wire.rs`; the writers in `T/store.rs` and of `free_flights` in `T/space/`; `T/composition/`, with a new observer of the economy | a: nothing. b: CL.17, CL.18, CL.19a |
| **CL.20** | The request layer: a web, b Unity, c terminal; and the list of text readers (§5.1, §5.2) | the transport and store files of each client; `crates/mush-contract-tests/` | CL.17 |
| **CL.21** | Plan and passage fields (§3.3), and the mark of a held launch | `T/port/orders.rs`, `ship.rs`, `voyage.rs`, `executor.rs`; the `hulls` file; the `ship` file of `port.trade` | CL.17; its mark after CL.19b |
| **CL.7** | `port.passage`, and a plan filed whole (§3.4) | new `T/port_passage_feed.rs`; then `voyage.rs`, `orders.rs` | CL.21 |
| **CL.22** | The bay (§3.5) | `T/port/bay_work/`; the `bay` file; `T/port/refit.rs` | CL.18 |
| **CL.23** | Works, core shop, register, mind offers (§3.6) | `T/port/works.rs`, `pools.rs`, `commission.rs`; `T/hardware/`; `T/launch/end_user.rs`; `T/minds/market_commands/`; `mind_renewal/` and `mind_commands.rs` of the market; `invoke.rs` | CL.18 |
| **CL.24** | `port.jobs` (§3.7) | new `T/port_jobs_feed.rs`; `T/services/`; `T/port/survey.rs`; `T/surface/retrieval.rs`; `T/detachment/crew/` | CL.17 |
| **CL.25** | People and the ship's mind (§3.8) | `T/field/crew.rs`; `T/port/passenger/`; `T/port/ship_mind.rs`; the `passengers`, `crew_status` and `captives` files | CL.17; its `hulls` fields after CL.21 |
| **CL.26** | Rigs, claims, salvage, fields, in four parts (§3.9) | a: `T/port/tv.rs`, `equipment.rs`. b: `claims.rs`, `licence.rs`, `site_map.rs`. c: `T/surface/claim.rs`, `house_sale.rs`. d: `T/field/standing.rs`, `commands.rs` | CL.17 |
| **CL.27** | `party` (§3.10) | `crates/mush-party/` | CL.19a |
| **CL.28** | Finance, in four parts (§3.11) | a: `crates/mush-market/src/` `projection.rs`, `history.rs`, `seller.rs`, `fees.rs`, `trade.rs`; the `listings` file of `port.trade`. b: `T/port/buyout.rs`, `recall.rs`. c: `crates/mush-economy/`. d: `crates/mush-inventory/` | CL.17; b, c and d on CL.18 |
| **CL.29** | Network, the ticket and the scene (§3.12) | `crates/mush-propagation/`; `crates/mush-faction/`; `crates/mush-scenes/src/panel.rs`; `T/port_network_feed/`; the `tickets` file | CL.17 |
| **CL.29b** | Notes and law receipts (§3.12) | a new file of `port.operations` for `notes`, with a read function in `crates/mush-jobs/`; a new file of `port.network` for `law_receipts`, with one in `T/port/law_report.rs` | CL.29 |
| **CL.30** | Subtraction (§5.3): **built** | the trade files, the World and Squad windows, the quest journal; the terminal's desk files | nothing |
| **CL.31** | Exchange and history (§5.4) | the trade files; one lookup in each World window | the first half: CL.18, CL.19b, CL.20 and the first lines of CL.28a. The second: the rest of CL.28a, and CL.21 |
| **CL.32** | Voyage strip (§5.5): **built** | the trade files; the scene deck; the bridge with `TacSimMissionOverlays.cs` | CL.19b, CL.20, CL.21 |
| **CL.33** | The filed plan (§5.6): **built** | the trade files; `TacSimHudController.cs` | CL.32 |
| **CL.34** | Choosing a passage (§5.7): **built** | the trade files; the character sheet | CL.7, CL.33 |
| **CL.35** | The bay (§5.8): **built** | the trade files | CL.22 |
| **CL.35b** | The refit of a Dray from `refit[]` (§5.8): **built** | the trade files | `refit[]` in `port.fleet` `hulls` (§3.5), CL.35 |
| **CL.36** | Works, core shop, minds, the end-user register (§5.9): **built**, but for part b | the trade files; the register in the World files; the Market screen and the Mind Workshop on the web, the mind terminal in Unity | CL.23, CL.35 |
| **CL.36b** | The ship's berth for a mind (§5.9): **built** | the trade files; the mind terminal in Unity | CL.25, CL.36 |
| **CL.37** | Jobs and crew (§5.10): **built**, before CL.53 | the trade files | CL.24, CL.25, CL.26c, CL.36 |
| **CL.38** | Party and field, in two parts (§5.11) | a: the World and Squad files. b: the trade files; the quarry | a: CL.20, CL.26a, CL.26d, CL.27. b: CL.25, CL.26a, CL.26b, CL.37 |
| **CL.39** | Co-op and treasury (§5.12): **built** | the trade files; the readers of the license in §5.1 | CL.26b, CL.28, CL.38b |
| **CL.40a** | World and Squad windows: factions, territory, relay board, orders, tickets, fines, scene, intel, contacts (§5.13): **built** | the World and Squad files | CL.20, CL.29 |
| **CL.40b** | The rest of them: notes and law receipts (§5.13): **built** | the Squad files | CL.29b, CL.40a |
| **CL.42** | The wire in one place (§3.13) | new `crates/mush-core/src/panel_wire.rs`; `T/port_feed_wire.rs`; `crates/mush-party/src/panel.rs` | CL.19b, CL.27 |
| **CL.43** | `home` (§3.14) | `crates/mush-housing/` | CL.42 |
| **CL.44** | `atlas.travel` (§3.15) | `travel.rs`, `travel_cmd.rs` and a new file in `crates/mush-atlas/src/` | CL.42 |
| **CL.45** | `campaign`, in two parts (§3.16) | `crates/mush-campaign/`. The rule for a captain's ship: `crates/mush-composition/` | a: CL.42. b: CL.45a. The captain's ship: CL.45b, whose files it writes in |
| **CL.46** | `build` (§3.17) | `crates/mush-worldgen/`; `hydrate.rs` in `crates/mush-atlas/src/` | CL.42 |
| **CL.47** | Foundry, relief cruiser and Isidis operation, in two parts (§3.18) | first, by itself: the query in `T/port_network_feed/`. a: `T/relay_foundry.rs`, `relay_mobile.rs`. b: `T/op_page.rs`; `trade.rs` of the market; one field in `T/port_jobs_feed.rs` | a: CL.29. b: CL.24, CL.28a, CL.29 |
| **CL.48** | Vaults, assets and unit grants, in three parts (§3.19) | the fault: `vault_close` and its hook. a, b: `crates/mush-economy/`, and a new file of `port.finance` each; for a, `salvage.rs` in `crates/mush-inventory/src/`. c: a new file of `port.fleet` | the fault: nothing. a: CL.28c, CL.28d. b: CL.48a. c: CL.26a |
| **CL.49** | The last matches (§3.20) | `T/match_/replay.rs`; a new file of `port.trade` | CL.17 |
| **CL.50** | The legs of a voyage (§3.21) | the `hulls` file | CL.21, CL.22, CL.25 |
| **CL.51** | One letter (§3.22) | `crates/mush-mail/src/query.rs` | nothing |
| **CL.52** | Simulator history (§5.14) | the trade files; the ground and simulator files of each client | CL.20, CL.49 |
| **CL.53** | Carrier journeys (§5.15): **built** | the trade files | CL.32, CL.36, CL.50 |
| **CL.54** | Vaults, assets, grants, the cargo of a lost ship, in two parts (§5.16): **built** | the trade files | a: CL.39, CL.48a. b: CL.48b, CL.48c, CL.54a |
| **CL.55** | Declared operations; the order of battle and the sale to a vendor, in two parts (§5.17): **built** | the trade files | a: CL.20, CL.45a. b: nothing |
| **CL.56** | Home and guests (§5.18): **built** | the Squad files | CL.38a, CL.40, CL.43 |
| **CL.57** | Travel and stakeout; the roads, in two parts (§5.19): **built** | the Squad files | a: CL.40, CL.44. b: nothing |
| **CL.58** | Seats and muster (§5.20) | the Squad files | CL.40, CL.45b |
| **CL.59** | Relay foundry and relief cruiser (§5.21): **built** | the Squad files; four cards in the trade files | CL.40, CL.47a |
| **CL.60** | The Isidis operation (§5.22): **built** | the World files | CL.40, CL.47b |
| **CL.61** | The site builder (§5.23): **built** | the World files | CL.40, CL.46 |
| **CL.62** | The ways in, and the letter (§5.24): **built** | the World and Squad files | CL.38a, CL.40, CL.51, CL.56 to CL.61 |
| **CL.41** | Last (§5.25): **built** | the stores and coordinators of all three clients | every other unit of this list |

**The trade files** are `economy.ts` with `economyLines.ts`, `trade.ts` with `tradePlans.ts`,
`TacsimPortModals.svelte`, `TacSimEconomyParsers.cs`, `TacSimEconomyPanels.cs`, `TacSimTradeAndShipState.cs`,
`port_walk.rs` and `trade_desk.rs`. Since 2026-12-23 (CL.15), `economyLines.ts` holds the part of `economy.ts` that
the login page loads, and `tradePlans.ts` the part of `trade.ts` that it does not. The line numbers above are from
before that. **The World and Squad files** are the nine readers beside `economy.ts` with their windows, their nine
Unity twins with `TacSimSceneAndIntelModal.cs` and `TacSimSocialAndMailModal.cs`, and `world_desk.rs` and
`squad_desk.rs`. **The shared client files** are in neither group, and every move writes in them:
`tacsim.svelte.ts`, `chatOffers.ts`, `TacSimGameCoordinator.cs`, `TacSimUiCommandSanitizer.cs`, `chat_offers.rs` and
`app.rs` of the terminal. For the small desks, **the World files** alone are `TacsimWorldModal.svelte`,
`TacSimSceneAndIntelModal.cs` and `world_desk.rs` with their parsers, and **the Squad files** are
`TacsimSquadModal.svelte`, `TacSimSocialAndMailModal.cs` and `squad_desk.rs` with theirs.

### 7.2 What can run side by side

| Step | Beside each other | Why they do not meet |
|---|---|---|
| 1 | **CL.17**; **CL.19a**; **CL.30** | the feed files, one new core file, client files |
| 2 | **CL.18**; **CL.20a**, **b** and **c** | four sets of files |
| 3 | **CL.19b**, **CL.21**, **CL.22**, **CL.23**, **CL.24**, **CL.25**, **CL.26a** to **d**, **CL.27**, **CL.28a** to **d**, **CL.29** | after CL.17 each section has its own file. The small overlaps are named below |
| 4 | the **trade chain** and the **second chain** below | the two groups of client files. They do meet in the shared client files, by the rule below |
| any time | **CL.49**, **CL.51** | one new file, one query |
| before CL.28c | the fault of **CL.48** (`@vault/close`) | both write in `commands.rs` of `crates/mush-economy/src/`. If CL.28c is under way, the fault is its first pull request |
| after CL.42 | **CL.43**, **CL.44**, **CL.45a**, then **b**, **CL.46** | each has a crate to itself. CL.44 and CL.46 both write in `crates/mush-atlas/`, in different files |
| after what they wait for | **CL.47a**, **CL.47b**; **CL.48a**, then **b**; **CL.48c**; **CL.50** | each section has its own file. Where two of them meet all the same is named below |

- **The trade chain, one at a time:** CL.32, CL.33, CL.34, CL.35b, CL.36, CL.36b, CL.53, CL.37, CL.38b, CL.39, CL.54a,
  CL.54b, CL.55a, CL.55b. CL.30, the two halves of CL.31 and CL.52 go into its gaps. All of them write the trade files.
  `economy.ts` has 26,527 lines and `TacsimPortModals.svelte` 23,258, so two writers there would spend their time on
  merging. Within one move, the web, Unity and the terminal can each have a writer, and they land together. CL.52 also
  writes in `TacSimMissionOverlays.cs`, so not while CL.32 or CL.8 holds that file.
- **The second chain, one at a time:** CL.40, CL.38a, CL.60, CL.61, CL.56, CL.57a, CL.58, CL.59, CL.57b, CL.62. The
  first two write in both windows. CL.40 is likely to be ready first. The order of the small desks is by how much a
  player has of them today. The one lookup that CL.31 changes in each World window goes in between two units of this
  chain.
- **In both chains a unit whose server part is late, or whose question is open, lets the next one pass.**
- **There are two chains and not three** (Q-53-34). Once the trade chain is done, the World desks (CL.60, CL.61) and
  the Squad desks (CL.56 to CL.59) can run beside each other: after CL.40 and CL.38a they share only the shared client
  files.
- **A family of parsers that several units share goes with the last of them,** in whatever order they land.
- **CL.41 comes last, after all of them.**
- **Some code of the second chain sits in the trade files:** the contact ledger, the envelopes, the atlas, the
  billets (`E:10379`, `:11485`, `:12686`) and the relay planner cards of CL.59. Those deletions are done by whoever
  holds the trade files then.
- **Seven overlaps on the server.**
  - The `hulls` file is CL.21's. Then `refit[]` (CL.22), `mind` (CL.25) and `voyage.legs[]` (CL.50) go in, one after
    another.
  - `T/surface/retrieval.rs` is CL.24's, and CL.28a changes one sentence there.
  - CL.7 follows CL.21 in the same files.
  - CL.19b writes no line in `voyage.rs`: every stage but one goes through `put_voyage`, and the mark of the held
    launch is CL.21's.
  - `commands.rs` and `api.rs` of `crates/mush-economy/src/` have four writers, in this order: the fault of CL.48,
    CL.28c, CL.48a, CL.48b. The last three split gates out of the one file, and CL.48 changes its events.
  - `trade.rs` of the market is CL.28a's, and CL.47b comes after it.
  - The query of `port.network` takes the read context once, before both parts of CL.47.
- **A ruled desk goes first.** The first is CL.32. It waits for its own server part and for the request layer (CL.20),
  and for no other client unit. CL.30 and CL.31 are for the time before that, and for later gaps. When a ruled desk is
  ready, the unit under way lands, and the ruled desk is next.
- **Some places have one writer at a time:** the feed page, the sample files, `client-text-readers.toml`, and the
  shared client files of §7.1. Each unit adds or removes its own rows there in its last commit, and the lead merges
  one after another. A family of parsers has its rows, its buffer and its fold to itself, so two units there touch
  different lines. The marks in `T/store.rs` and `T/space/` are added the same way.
- **Do not let the server run far ahead.** A section is built in the step before its tab moves. The first client that
  reads it settles its shape.
- **CL.8, CL.10 and CL.11 of doc 53** touch the same client files. CL.8 can run beside the trade chain, except while
  CL.32 holds the scene deck, the bridge and the voyage patterns of `tacsim.svelte.ts`: the tow and clamp patterns
  that CL.8 deletes stand right below them. CL.11 takes its prices from CL.22 and CL.23, so it comes after CL.36.
  CL.10 comes after CL.37, when the rows behind the chips exist.

### 7.3 Risks

| Risk | What holds it |
|---|---|
| A hint tells somebody what they may not know | who gets one is decided by the row's own reader rule, and the stranger's test of §4 |
| A gate drifts from its command | one function for both, and the table test of §3 |
| Splitting a check from its act breaks live money or ship code | a pull request of its own, with no change of behavior, before the fields |
| A desk reads both text and feed for a while and jumps between them | a move switches the source and deletes the parser in one pull request |
| An empty list reads as "nothing" when the answer was lost | the timeout of CL.20, and `record_unreadable` |
| A parser goes, and a screen in another file still read it | the table in §5.1, and a search for the name first |
| A flag that is asked for silently tells what the command tells only to somebody who tries | the three gates of §3.13 that say less than their command, and the stranger in the test of every feed |
| A row that goes away, or a hint at a telling moment, says what no field says | §3.13; the traveler who arrives (§3.15) and the covert report (§3.19), each with a test that nothing changes for the others |
| A new feed copies the rules of the wire once more, and the copies drift | CL.42 comes before the four new feeds |
| Work goes into desks that no player can use today: home, seats, most of the relay foundry | their units are small and stand near the end of their chain. Three desks with nothing behind them go (Q-53-35) |
| A move makes easy what a command should not allow | Q-53-37: `@salvage/recover` gets the rule in CL.48a, before the window of CL.54a |
| A unit lands and blanks a window that still stays | CL.55 and CL.57 have a part b with rows of its own in `client-text-readers.toml` |

## 8. What was checked, and what was not

- **Every function in §3 and §4 that has a line number was looked up** in the code by a script. What each one knows
  comes from four surveys of the desks. The claims in §1.2 and §1.3 and the reasons in §2.3 were read again in the
  source.
- **The counts of §1.1** are from the source, except the readers of every line.
- **Not timed:** what a frame costs in an old world. B-555 counts it from the code. Time it after CL.18, before a desk
  refreshes by itself.
- **Two reviewers then held the map against what each desk shows on the screen.** That moved five desks from "ready" to
  "fields" or "section", and put the ship that the player is aboard, not the one they command, behind the voyage strip.
- **The small desks** (rows 71 to 92, §3.13 to §3.22, §5.14 to §5.24) come from four surveys, a day later.
  A script looked up every function with a line number at `8341ef88d`. The faults in §1.3, who may read what, and the
  reasons in §6 were then read again in the source. Nothing was run: "the server refuses it" is read in the code. Two
  reviewers then held these units against the code, for what a player does with a desk today and for what a stranger
  could learn. That split CL.55 and CL.57, brought back Deposit, and took the other end of a relay pair, the declarer
  of a hidden operation and the creditors of a thing on loan out of frames that would have told them.
- **Not judged:** how a moved desk should look.
- **The desks of `port.network`, and part of the salvage desk,** were mapped from the inventories of the three clients
  and the code of the feed. The four surveys did not cover them.

## 9. Added on 2026-12-26: the people in the next room

The owner ruled on 2026-12-26 that a player should see people in the next room. `tacsim.people` got the key `next` for it
([the feed](../interface/08-panel-feeds.md#tacsimpeople)), and its schema version stays 1. These defaults are accepted:
- **Ashore a room is next through a public door, gate, ramp, hatch or open threshold between two rooms on one floor.** A
  stair, a ladder, a way that takes time, a hidden way and the way from Limbo do not count.
- **Aboard, every compartment one exit away counts,** on another deck too. Nobody ashore sees into a ship, and nobody aboard
  sees the station.
- **Whoever may not enter a room now does not see into it.** The checks of the step decide (`mush_atlas::next_through`), so it
  covers locks, staff rooms, private homes, scenes and custody. It goes one way where the right goes one way: a tenant sees
  the corridor, and the corridor does not see the tenant.
- **`contents_shown` decides whom they see there,** as for a look from outside. Only active NPCs and players go out, at most
  16 of each. An empty, dark, locked or private room has no row, and nothing says which it is.
- **These people are not present.** They are in a key of their own, so that no client offers a talk, a mark or a target.
- **Unity** draws their figures, at most 32 for all next rooms together, and each keeps its figure when somebody crosses. A
  person who goes from one room in view to the other walks through the door. Between two decks they are there at once.
- **The web** has one plain line in the room band, with at most four names a room. Its 3D deck stays with the player's room.
- **The terminal does not change.** Its station map has the names of the people in each room.
