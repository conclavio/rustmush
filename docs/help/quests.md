# Quests

Some NPCs offer optional work and introductions. Conversation can introduce
them, but the quest service checks eligibility, records the work and confirms
completion. You can use the commands with the model disabled. Starter invitations
are independent; some later favors require an earlier completed quest or offer
a choice of paths. The invitation states those terms. Ordinary services remain
available without accepting a quest.

  +quest [<giver>[=<quest-key>]]    Read your own progress or available work.
  +quest/offer <giver>[=<quest-key>] Read eligible invitations or one exact offer.
  +quest/accept <giver>=<token>    Accept the exact invitation printed by the service.
  +quest/decline <giver>=<token>   Permanently decline that exact invitation.
  +quest/check <giver>[=<quest-key>] Record an objective at its required location.
  +quest/finish <giver>[=<quest-key>] Return to the giver and finish that work.
  +quest/abandon <giver>[=<quest-key>] Permanently abandon accepted work, even remotely.

Acceptance and finishing require the giver to be present and mutually
perceivable. A check requires you to be in the objective's named room. In the
guided series a step that a receipt proves, such as a purchase, is checked from
anywhere, as soon as the payment settles. One check records every objective in the
journal's order that is met there. The service verifies the actual work:
saying you did it does not record a check. Goods that you bought before you took
the job do not count for a step that buys or carries them: the check and the
journal say so, and you buy them again.
`+quest` and the quest trackers name what you have to do next. When that is done
and only the record is missing, they name the place where `+quest/check` works.
Your progress and service answers are private to you. Use the acceptance command
printed by the offer, then read `+quest` to confirm your committed journal.
An NPC can offer several quests. Use the full quest key printed by the service
when a command needs to distinguish them; it never guesses between active jobs.

The full-screen TUI, the web client and the 3D client put a mark on a person who
has something for you now. When more than one fits, you see the first of these:

  ?   You can finish a quest with them.
  !   They have a quest to offer you.
  ?   They can record the next step of a quest (drawn dimmer than the first).
  $   They want passage on your ship, which is docked here.
      `+passage/offer <person>` asks for their fare.
  #   They are crew for hire. `+sortie/crew` prints their terms.

A mark goes when somebody else takes the passenger or the hand. A quest that is
under way, with nothing to do here, has no mark: read `+quest`. Somebody who
gives quests but has none for you says so when you ask, and says what a `$` or a
`#` over them means. The talk window of a person marked `$` or `#` has a button
for it; in the full-screen TUI it is `p` on the Talk page of the port drawer.

In the 3D client a gold diamond hangs over the desk of a room while the quest
you track needs that desk.

Declining or abandoning is terminal for that quest and gives no reward or
relationship penalty; only the guided series can be taken up again. Decline an unaccepted offer with its exact token; abandon
work you already accepted. Neither command undoes ordinary trades, bookings or
other gameplay you performed along the way.

Finishing grants **+10 personal trust and +5 disposition with the giver**, once
per quest. There is no quest credit or faction-standing reward. Normal market
payments, passage fares and survey commission rewards keep their own rules.
Restarting or repeating a command cannot repeat the completion bonus.

## The guided series

It starts with Maren Halvorsen in Port Watch Arrivals at Ceres
(`+quest/offer Maren`). Its 8 quests come one after another:

1. Sign with the Co-op.
2. Refit your Dray as a Dray-P.
3. Fit out for the surface: a prospecting license, a rig in the bay, 10
   provisions and 5 t of propellant. What you already have counts.
4. Scan, sound and mine carbon ore. A site on Ceres is a few minutes away. You
   work the rig from aboard: the lock stays sealed on a pad.
5. Sell all your ore at the Ceres Exchange, which buys metal ore, ice ore and
   carbon ore: the next cargo needs the room. Hand the rig back for its deposit
   (`+tv/1 lease return go`).
6. Fill the locker and the tank for the long haul.
7. Buy 60 t of metal concentrate and carry it to Stickney.
8. Bring 20 t of crated fittings home.

In the last two, purchases add up and so do sales. What you sell counts as far
as you bought it before, after you took the quest, into the same ship.

The first six keep you at Ceres. The last two are long hauls, about 3 to 6 real
hours each: `+ship/plan` gives today's figure. File the run aboard, for example
`+ship/order file depart stickney; sell metals all`, and log off there. The ship
flies and sells without you (`help orders`).

Each giver tells you the next step. You can abandon one of these and take it up
again later, on the terms that the giver has then.

## After the tour: make your ore worth more

When the last step is done, Dov Akintola in the Co-op Chandlery has a job for
you: `+quest/offer Dov`. It shows what the works at Ceres does for your own ore,
and the profit is yours.

1. Have 50 t of metal ore milled into 20 t of metals: `+works/order metals 5`,
   `+works/deliver <order>=all`, and `+works/collect <order>` when it is ready.
2. Have the 20 t of metals refined into 16 t of structural alloy:
   `+works/order structural_alloys 4`, and the same two commands.
3. Sell the 16 t at any trade counter on Ceres.

You can do all of it at Dov's counter, with your ship docked at Ceres. The ore can
come from several trips and go into several orders. Only what you order and sell
after you took the job counts. The works goes on while you are logged off: the
milling takes about half a real hour and the refining about an hour and a half.
Collect within 28 real hours after an order is ready: after that the works charges
847 cr an hour for storage, and keeps the goods when your account cannot pay.

After the fees of the works and the Co-op's share you keep about 5,800 cr. The
same ore, sold as it is, brings about 3,060 cr. If you gave your rig back, a new
lease costs 1,400 cr, and a deposit of 5,000 cr that you get back; a new license, if
yours has run out, costs 2,500 cr. The 5,800 cr do not have these taken off.
`help works` has the commands.

## Independent invitations at Ceres

| Giver and location | Invitation | What it verifies |
| --- | --- | --- |
| Ilse Oduya-Brandt, Registry & Co-op Desk | The papers behind a captain | Your own active Co-op enrollment, real charter and stake payment. |
| Yusra "Ma" Petrossian, the Slack Line | Someone at the next table | Meeting Nadia Okafor-Sato in person and learning her public route. |
| Rosalind Qureshi-Mbeki, Exchange Hall | Wide first, then close | A fresh ordinary surface scan and sounding on a real site. |

At the respective desk or bar, use `+quest/offer Ilse`, `+quest/offer Yusra` or
`+quest/offer Rosalind`. Rosalind's is for a pilot who does without the mining step
of the guided series: she does not offer it while you have that step, or after you
have done it. These first names work as object
name prefixes; the service also prints exact commands using the giver's object
number.

A new pilot has a guided series of quests, and four optional offers at Ceres stay
off the marks and the clients' lists until it has gone far enough. Rosalind's
readings are on them only if you took up the series and abandoned its first step.
While you are on the series, her commission stays off them until you finish the
guided ore sale. Ilse's waits until you finish the guided metals run. Ma's favor
about Nadia's passage waits until you enroll in the Co-op. `+quest/offer` shows
what somebody has for you at any time, and you can accept it.

Ilse's invitation is a reason to read `+coop` and decide whether the First
Captain program suits you. The Co-op stakes each account once; never enroll just
to clear a journal entry. A current qualifying enrollment can already exist when
you accept. `+coop/statement` reads your record, and `+quest/check Ilse` verifies
it at her desk.

Ma's introduction does not require booking a passage. Nadia initially sits in
the Slack Line, south of the Freeport Concourse. `+passage Nadia` shows her
current situation; use `+quest/check Yusra` with Nadia present to record the
meeting. Your own passage with her, unless it was canceled, proves the meeting
too, and then the check works from anywhere. She is one persistent person: she
may already be booked or have left, and the invitation never summons or resets
her. A fare discussion through `+passage/offer Nadia` is a separate choice.

Accept Rosalind's invitation before the scan and sounding. `help mining`
explains the license, refit and rig lease; choose a real site with
`+chart/ground`. Preview and submit the actual rig operations with `+tv/1 scan`,
`+tv/1 scan go`, `+tv/1 sound` and `+tv/1 sound go`. Successful manual or planned
operations count; quiet soundings also count. Both readings can be taken on the
same trip. Return to the Exchange and use `+quest/check Rosalind`, which records
both, then `+quest/finish Rosalind`. Your chart stays private. This practice
needs no paid survey commission or finite commission-board slot.

After any invitation's checks, return to its giver and use `+quest/finish`.

## Work worth signing

After you finish **Wide first, then close** or the mining step of the guided series,
Rosalind can offer a follow-up about completing paid survey work. At the Exchange,
ask:

  +quest/offer Rosalind=tacsim.quests.survey_work/quest.qureshi_signed_work

Choose any available job on `+survey`. Read its terms with `+survey <id>`;
`+survey/accept <id>` previews and `+survey/accept <id> go` files it. Wait for
funding, then complete fresh soundings of all 256 pockets in its block within
28 IC days. `help mining` explains equipment, coverage and quiet soundings.
An unfinished commission may already exist when you accept the quest. The
commission must finish after quest acceptance; old completed work cannot count
even if its payment arrives later.

Once the ordinary commission payment settles, return to the Exchange and use:

  +quest/check Rosalind=tacsim.quests.survey_work/quest.qureshi_signed_work
  +quest/finish Rosalind=tacsim.quests.survey_work/quest.qureshi_signed_work

The board has four shared, finite jobs. This invitation reserves none of them,
and is unavailable when there is no eligible unfinished or available commission.
Partial work, canceled jobs and refunds cannot satisfy it. Your chart stays
private. The quest adds Rosalind's once-only personal relationship bonus;
Occator's ordinary payment and reputation effects are separate. Commissions
remain available without either of her quests. Abandoning the quest leaves any
commission in place; canceling one uses the ordinary `+survey/cancel` command.

## Two people who ask for a mineral

While a server runs the trial at Ahuna Flank (`help mining`), two people at Ceres can
ask you for a mineral, once you have finished the mining step of the guided series:

  +quest/offer Dov=tacsim.quests.ahuna_minerals/quest.dov_smelling_salt
  +quest/offer Yusra=tacsim.quests.ahuna_minerals/quest.ma_bone_phosphate

Dov wants 5 cases of smelling salt, from briny ground. Ma asks for 3 cases of bone
phosphate for one of her regulars, from dark ground. Sell them to Matthias Kalu at
the Registry & Co-op Desk (`+market/list shop=assay`): his bid is the pay. Sales add
up, and only those after you accept count. Then record it with your giver and hand
it in with the commands of your journal.

## People who keep the port moving

Ma also offers an independent introduction to two people at Ceres: Dov at the
Co-op Chandlery, then Rosalind at the Exchange Hall. Ask for her exact offer:

  +quest/offer Yusra=tacsim.quests.port_connections/quest.ma_port_connections

Visit each person in order and use the `+quest/check` command in your journal,
then return to Ma. Each check verifies that you and the named NPC are actually
present and can see one another. It records a meeting, not a conversation you
did not have. You can chat with them about their work and services, but buying,
enrolling, surveying or accepting another quest is optional.

This introduction works alongside Ma's invitation to meet Nadia. Use the full
quest key if both are active. A person who has left, is hidden or is unavailable
cannot be credited through a same-named substitute.

## See her safely there

If a trip to Stickney fits your plans, Ma can offer a separate favor involving
Nadia's passage. Read Nadia's actual situation with `+passage Nadia`, then ask:

  +quest/offer Yusra=tacsim.quests.safe_passage/quest.ma_safe_passage

Accept before Nadia arrives at Stickney. A passage you have already booked, or
one with Nadia already aboard your ship, can count if arrival is still ahead.
The favor is unavailable once she has arrived or while she is booked with
another captain. She remains the same shared traveler; this quest never
reserves her for you or creates another passenger.

Negotiate, book and board her through the ordinary `+passage` commands. Use
`+ship/plan stickney` to check your route, fuel and provisions. After delivering
her and receiving the settled fare, return to Ma at the Slack Line and use:

  +quest/check Yusra=tacsim.quests.safe_passage/quest.ma_safe_passage
  +quest/finish Yusra=tacsim.quests.safe_passage/quest.ma_safe_passage

Arrival alone does not prove payment, and a journey completed before accepting
does not count even if its fare settles later. The quest adds Ma's usual
once-only personal relationship bonus. Nadia's fare, agreement and destination
keep their ordinary rules. You can carry her without this favor, and abandoning
the favor does not cancel a booking or change your passenger obligations.

## A second reading

After bringing Leila Mensah-Kovács home on a completed, paid passage, meet her
again at Ceres's Visiting Berth Gallery. She is the same person you traveled
with. `+quest Leila` checks whether her follow-up is available to you; an arrival
whose fare is still settling is not yet a paid passage.

Leila asks for a fresh observation of the Exchange Hall's sample tap. Read the
offer, accept its exact token, then follow its directions. At the Exchange use
`+quest/check Leila`. Return to her and use `+quest/finish Leila` to share the
recorded observation. This is a small exercise in looking carefully, not a
repair, water-safety test or delivery of an imaginary tool.

The check records the sample tap's current public description. Merely looking
at it or remembering an old description does not record the observation.
Finishing gives Leila one verified work experience and the same once-only
personal relationship bonus. Another character cannot claim your passage or
your progress, even if they have the same name.

## Leila's next piece of work

After you complete **A second reading**, meet Leila again at Ceres's Visiting
Berth Gallery and use `+quest/offer Leila`. She offers **Two scales of looking**:
after accepting, complete an ordinary surface scan and sounding, then acknowledge
them at Rosalind's Exchange desk with
`+quest/check Leila=tacsim.quests.leila_followup/quest.leila_survey`.

This is Leila's invitation even though you record the work at another desk.
Return to her to finish, using the same full quest key with `+quest/finish`.
The readings need no paid commission and disclose no private chart.

Leila's trade with fittings and Dov's small cargo are offered no more. If you
accepted one before, it is still in your journal: finish it on its own terms, or
abandon it.

## Authoring a quest

A `quest` entry binds to an ordinary `npc` entry. Omit `npc_pack` for a giver in
the same pack, or name an explicitly required pack to use its existing NPC.
External binding adds only the `quest` interface and `+quest` command reference,
preserving the profile's other services, personality, affiliation and ownership.
For a same-pack giver, include those capabilities in its authored profile.

The default prerequisite, `paid_passage`, requires that giver's completed, paid
passage with the asker to `destination`. Use `"prerequisite": "open"` for an
independent invitation at that port. Let the service supply the asker's actual
invitation and progress; do not put completion claims into public lore, persona
or fallback text.

For a follow-up, use an exact completed source key and, optionally, a choice:

```json
"prerequisite": {"completed": {"quest": "tacsim.passengers.stickney/quest.leila_second_reading"}},
"choice": {"group": "tacsim.leila_next_work", "path": "trade"}
```

Two more forms name other quests by their keys:

```json
"prerequisite": {"any_of": {"quests": ["pack.one/quest.a", "pack.two/quest.b"]}}
"prerequisite": {"not_completed": {"quest": "pack.one/quest.a"}}
```

`any_of` opens the quest when one of up to eight others is completed, and that one
is its receipt. `not_completed` opens it to anybody who has neither completed the
other quest nor has it under way; somebody who abandoned or declined it counts as
without it. What a player has accepted stays theirs either way. Neither form needs
the packs that it names in `requires`.

The prerequisite belongs to the current character's durable completed journal.
Use a stable, namespaced group and distinct path identifiers for alternatives.
Acceptance reserves that group permanently; declining an offer does not.
Choice groups are supported on open and completed-quest prerequisites. Multiple
later quests may share the chosen path; a different path in that group stays
unavailable. Keep groups specific to an authored choice, not ordinary services.

```json
{
  "quest.second_reading": {
    "kind": "quest",
    "def": {
      "npc": "npc.visitor",
      "title": "A second reading",
      "introduction": "Would you check the sample tap and bring back what you observe?",
      "destination": "ceres",
      "checkpoints": [
        {
          "id": "sample_tap",
          "title": "Read the Exchange Hall sample tap",
          "room_pack": "neighborhood.ceres_freeport",
          "room_entry": "room.c07_exchange",
          "detail": "sample tap",
          "instructions": "Visit the Exchange Hall, use +quest/check on this giver, then return."
        }
      ],
      "completion": "My former captain checked the sample tap and returned to compare the recorded observation with me."
    }
  }
}
```

This is an entries fragment. Declare each referenced room or NPC pack's exact
installed version and optional digest pin in the manifest's `requires`. Its
applied dependency must be healthy and active. The engine derives the source
identity and object IDs; authors do not supply `schema`, `key` or numeric `room`
fields. A quest may have up to eight checkpoints, with distinct IDs.

An omitted `objective` means a local public Atlas `detail`, as above. Other
checkpoint objectives use these source shapes:

```json
{"kind": "coop_enrolment"}
{"kind": "trade", "origin": "stickney", "destination": "ceres", "commodity": "industrial_parts", "quantity": 1}
{"kind": "market_purchase", "market": "ceres", "commodity": "propellant", "quantity": 74}
{"kind": "market_sale", "market": "ceres", "commodity": "structural_alloys", "quantity": 16}
{"kind": "works_order", "market": "ceres", "recipe": "metals", "runs": 5}
{"kind": "passenger", "npc_pack": "tacsim.passengers.ceres", "npc": "npc.nadia_okafor_sato"}
{"kind": "contact", "npc_pack": "neighborhood.ceres_freeport", "npc": "npc.akintola"}
{"kind": "paid_passage", "npc_pack": "tacsim.passengers.ceres", "npc": "npc.nadia_okafor_sato", "origin": "ceres", "destination": "stickney"}
{"kind": "survey", "mode": "scan"}
{"kind": "survey", "mode": "sound"}
{"kind": "survey_commission"}
{"kind": "prospecting_license"}
{"kind": "rig_aboard"}
```

Each still needs its title, instructions and bound `room_pack`/`room_entry`:
that is where the player acknowledges the verified work with `+quest/check`. In
the guided series work that a receipt proves is acknowledged from anywhere.
`detail` may be omitted for these objectives. A passenger objective verifies a
local meeting with the real traveler, or the player's own passage with them
that was not canceled.
A `market_purchase` objective adds up purchases. Reaction mass and provisions
also count when they are already aboard a ship that the player has docked at that
market.
A `trade` objective adds up purchases at the origin and later sales at the
destination, all of one hold. Goods that went into a locker do not count, and
the player is told so. A sale counts only as far as the goods were bought
and paid for before it. A sale back at the origin takes away from what was
bought.
Purchases and sales count when the other side is a port house or another
organization, never when it is a person.
A `works_order` objective adds up the runs of one recipe that the player ordered
for themselves at the works of that port after acceptance, and collected. A
canceled order counts for nothing, and neither does one for an organization.
A `prospecting_license` objective is met while the player's own license is in
force or in its grace. A `rig_aboard` objective is met by a leased or owned rig
in the bay of the player's own ship. It must carry a scanner and a drill, its
lease must stand, and it must not be a wreck. What the player had before
acceptance counts for both, and losing it after the check does not undo it.
Trade and survey evidence must come from actual work after acceptance. Use
honest current availability when a shared traveler has already left.

A `contact` objective can name any authored NPC, including ordinary station
staff. Bind the NPC's pack as an explicit dependency and choose the room where
the meeting should happen. The live NPC must be enabled, mutually perceivable
and present with the player when the check commits. Previously acknowledged
meetings remain historical receipts if that NPC later moves. Contact checks do
not assert that dialogue happened, transfer items or sign up for services.

A `paid_passage` objective names an existing traveler and exact route. Its room
is where the player reports the completed journey; the traveler does not have
to return there. It requires the player's actual delivered booking and exact
settled fare receipt. Delivery must occur after quest acceptance; an unfinished
booking may already exist. Acceptance rechecks availability, and recording or
finishing rechecks the authoritative booking and payment. A changed booking,
unsettled or reversed fare, another captain's trip or old arrival cannot grant
completion. Declining or abandoning the quest never mutates the passage.

A `survey_commission` objective accepts any real commission from the finite
survey board. Its room is where the player reports the work. It requires all
256 pockets completed by this character after quest acceptance and the exact
settled reward receipt. An unfinished commission may predate the quest. The
service rechecks the authoritative commission and unreversed payment when
recording or finishing; a changed row, partial work, refund, another pilot's
work or old completion cannot grant credit. The invitation checks current board
availability without reserving a job. It neither reveals private chart data nor
changes ordinary commission payments or standing.

Up to eight quest definitions may bind to one NPC, within a 64 KiB catalog.
Definitions merge by full pack/entry key and preserve other packs' definitions.
Existing single-definition attributes still load; catalogs of multiple
definitions use a sorted array. The whole incoming pack is checked against the
limit before any capabilities are added. Invalid or non-source-owned catalogs
are refused rather than replaced.

Revisions preserve the NPC's identity, location, memories and existing progress.
Accepted work keeps its frozen definition; a source edit does not silently
change the invitation already accepted. Rebinding a source to another NPC is
refused. A version of the pack without the quest takes the offer off its giver:
nobody can accept it from then on, and accepted copies can still be finished or
abandoned.
Write `completion` as the giver's account of what actually happened; it becomes
their verified work experience and is labeled as their account in the journal.

The independent packs `tacsim.passengers.ceres@2` and
`tacsim.quests.first_steps@4` require Ceres v4 and Stickney v5. New worlds load
them in dependency order. Existing worlds with those versions install them at
boot; worlds with older station content wait for staff to plan and apply the
dependency upgrades. No existing station pack is automatically upgraded.
`tacsim.quests.leila_followup@4` separately requires Leila's passenger pack v3,
Ceres v4 and Stickney v5. It adds one definition to the same Leila without
replacing her earlier quest or resetting her journey.
`tacsim.quests.port_connections@1` requires Ceres v4 and adds Ma's optional
introductions without changing any station NPC's identity or ordinary services.
`tacsim.quests.safe_passage@2` requires Ceres v4 and Nadia's passenger pack v2;
it adds Ma's passage favor to her existing catalog.
`tacsim.quests.survey_work@4` requires Ceres v4 and the first-steps pack v4;
it adds Rosalind's paid-work follow-up without changing the commission board.
`tacsim.quests.ahuna_minerals@1` requires Ceres v4 and the tour v10. No boot installs
it: staff apply it with the trial at Ahuna Flank and retire it with the trial.

See also: `help passengers`, `help npc`.
