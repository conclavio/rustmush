# Detachment preparation

Use `+sortie/plans` to see your private presets and editable mission drafts.
Use `+sortie/invitations` to see drafts that assign you a player slot. These
commands prepare a plan. Activate a complete draft to reserve its assignments,
then use `+sortie/launch` at a surface berth with a ramp and vehicle bay.

To hire an NPC, meet them at a port and use `+sortie/crew`. It lists the available
people in your room, their agreed duties, whether they can command a detachment,
and the wage they are paid.
Accept with the `+sortie/hire #<NPC>` command printed beside their terms; the
NPC's name works too. It accepts exactly the terms `+sortie/crew` last showed
you: if they have changed since, the hire is refused until you read the list
again, and after a server restart you read it once more before hiring.
Scripts may name the terms outright as `+sortie/hire #<NPC>=<terms hash>`.
`+sortie/contract #<NPC>` shows your accepted agreement, even after leaving port.
Only the employer and the hired character can inspect that contract.

Hiring does not move the person or assign them a vehicle. Use `+sortie/board <npc>`
to arrange boarding under your recorded crew contract. Give their local name or
a # followed by their numeric ID; the contract display prints the boarding command. As with passenger
boarding, you may arrange this from the ship's current port or aboard your ship,
while it is alongside and before filing departure clearance. The crew member
walks through real station exits to the berth, uses the airlock and settles into
the crew compartment. Locked routes and full berths can stop boarding; clear the
problem and invite them again. This is an explicit boarding action, not an ongoing
follow order.

Preparation and launch will check who is currently inside
the carrier.

A hire is paid a wage every IC day from your own account to the hiring port,
for as long as the contract stands: 10 cr an IC day for a rating (a unit
operator) and 20 cr for an officer (a detachment commander). At the live clock
an IC day is one real hour, so that is 240 cr or 480 cr a real day. A day you
cannot pay is not lost: it is owed as arrears, which your account pays as soon
as it is funded. After 28 unpaid IC days the wage is delinquent and the hire ends:
the crew member leaves your ship and goes back to their hiring port's hall. If they
are on a sortie, in an open field or in custody, it ends when that is over. What you
owe stays owed. To hire at a port that charges wages you need a credit account of
your own, no delinquent obligation and no unpaid crew wages.
`+sortie/contract #<NPC>` shows the wage and any arrears.

To end a hire, stand in any port's station and use `+sortie/discharge #<NPC>`.
Only the employer can. The hall settles the final wage at once: the IC day in
progress is charged whole, beside any arrears, and paid to the hiring port. If
your account cannot cover it, the discharge still goes through and the amount
stands as your debt, collected as soon as your account covers it. No further
day is charged. The crew member leaves any seat in a unit standing in your
carrier's bay, leaves your ship, and is back at their hiring port's hall, on
offer there again. A crew member who is out on a sortie, in an open field, or
in custody cannot be discharged until that is over.

Duties are mining, combat, recovery and technician. A technician is hired and
paid like any crew member; no sortie activates for that duty yet.

To offer yourself as crew, stand in a port's station and use
`+sortie/available <duty>[,<duty>] [officer]`. While you are in that port,
`+market/jobs crew` lists you, asking the scale wage. An employer pages you to
agree terms; the listing is not a contract. `+sortie/available` alone shows your
listing, and `+sortie/unavailable` withdraws it.

Renting a unit does not supply its operating rights. For Occator's actual rental,
request the separate four-right equipment agreement at the counter with
`+tv/<n>/permissions go`, then inspect its committed loans. Lend the hired NPC
OperateCrew through the printed operating loan ID using
`@unitgrant/issue #unit=#npc operate_crew parent=<loan>`. See
[unit permissions](unit-grants.md) for delegation and revocation.

From the carrier's cargo hold, use `+tv/bay in` to reach its vehicle bay.
After returning and leaving your rig, `+tv/bay out` takes you back to the hold.
This access stays inside the actual carrier and does not cross its ramp.

A player can take their own rental's physical helm with `+tv/<n> board` while
standing in the carrier's vehicle bay. This requires current OperateCrew permission
and a vacant billet. It prints the real unit ID and the `+focus` and
`@station/handoff` commands to choose and request control personally. Boarding
itself grants no control lease. Take the station before marking the draft ready.

A plan has up to six numbered command slots. Loading a preset creates an
independent draft, so editing a mission does not rewrite your saved preset.
Several plans may refer to the same unit without reserving it.

| Command | Purpose |
|---|---|
| `+sortie/crew` | Inspect NPCs currently available for hire in this port room |
| `+sortie/hire #<NPC>` | Accept the employment terms `+sortie/crew` last showed you |
| `+sortie/contract #<NPC>` | Inspect your recorded crew agreement |
| `+sortie/board <npc>` | Arrange boarding for an NPC you hired, using the ship's real berth |
| `+sortie/discharge #<NPC>` | End a hire of yours from a port's station and settle its final wage |
| `+sortie/available <duties> [officer]` | List yourself for crew hire at this port |
| `+sortie/unavailable` | Withdraw your crew-hire listing |
| `+sortie/preset <name>=<plan JSON>` | Create a private preset |
| `+sortie/copy <preset>:<revision>=<name>` | Copy one of your presets |
| `+sortie/load <preset>:<revision>` | Create a draft from a preset |
| `+sortie/draft <plan JSON>` | Create a draft directly |
| `+sortie/plan <draft>` | Read your draft and current preparation report |
| `+sortie/plan <organizer>:<draft>` | Read a draft that assigns you a player slot |
| `+sortie/edit <draft>:<revision>=<plan JSON>` | Replace your draft's material selections |
| `+sortie/workpoint <draft>:<revision>=<x>,<y>` | Name the field cell an NPC commander advances the detachment to (`=none` names none) |
| `+sortie/save <draft>:<revision>=<name>` | Save a private preset copy |
| `+sortie/discard <draft>:<revision>` | Discard your draft and its invitations |
| `+sortie/drop-preset <preset>:<revision>` | Delete your private preset |
| `+sortie/activate <draft>:<revision>=mining\|combat\|recovery` | Accept the current assignments and reserve their units and people |
| `+sortie/chat` | Show your accepted detachment's IC channel and personal alias |
| `+sortie/chat [<organizer>:]<draft>:<activation>=<message>` | Queue a chat line to that accepted detachment |
| `+sortie/active <draft>` | Inspect your accepted roster and release command |
| `+sortie/active <organizer>:<draft>` | Inspect an accepted roster that assigns you a player slot |
| `+sortie/deactivate <draft>:<activation revision>` | Release the accepted assignments |
| `+sortie/preflight <draft>:<activation revision>` | Inspect current launch facts for your accepted roster while aboard its carrier |
| `+tv/<n> board` | Take your own rental's physical helm billet from the carrier's bay |
| `+tv/<n> leave` | Release your own control, then step into the bay and give back your billet |
| `+sortie/unseat <npc>` | Invite your contracted operator out of a returned unit |
| `+sortie/seat <draft>:<activation revision>=<slot>` | Arrange an accepted NPC operator's physical unit console and control request |
| `+sortie/launch <draft>:<activation revision>=all` | Admit the unlaunched members of your accepted roster |
| `+sortie/launch <draft>:<activation revision>=<slot>` | Admit or retry one unlaunched member |
| `+sortie/operation <draft>:<activation revision>` | Read the operation's saved progress and flight references |
| `+sortie/field <draft>:<activation revision>` | Read the last saved field leadership identity and command term |
| `+sortie/refresh <draft>:<activation revision>` | Recheck the operation's current field leadership |
| `+sortie/orders <draft>:<activation revision>` | Read your sent field messages, arrived replies and personally received orders, and the orders your roster's NPC leader gave |
| `+sortie/command-grants <draft>:<activation revision>` | Print grants that a unit's owner or authorized lender can issue to this mission's current leader role |
| `+sortie/recover <draft>:<activation revision>=<slot>` | Bring a unit physically beside the ramp back into the carrier |
| `+sortie/cancel-launch <draft>:<activation revision>=<slot>` | Cancel a departure that is still physically aboard |
| `+sortie/end <draft>:<activation revision>` | End coordination, canceling only departures still aboard |
| `+sortie/history <unit>:<flight>` | Read an authorized flight's departure and return history |

## Detachment chat

An accepted roster has its own private IC channel. Use `+sortie/chat` to see
its name and your personal alias, normally `dt`. If that alias already belongs
to another channel, use the alias printed for you. All six assigned people may
participate; organizing or owning the carrier alone does not join the channel.

```
+sortie/chat
+sortie/chat =Ready beside the ramp.
dt Ready beside the ramp.
dt :signals to the crew.
@channel/recall dt
```

Use the printed alias in place of `dt` where necessary. You can also select a
roster explicitly with `+sortie/chat <organizer>:<draft>:<activation>=<message>`.
Normal channel tabs and recall show only lines that have actually reached you.
"Queued for IC transit" confirms submission, not reception by another member.
Lag, jamming, outages and transport capacity apply through the ordinary
communications system. Pending lines and your received history survive restart.

Chat text is conversation. Writing `HOLD` or `WILCO` in chat does not issue or
acknowledge an order; keep using the existing fenced order and response commands.
The channel does not show remote connection or listening status.

Chat is available during preparation, deployment and recovery. Ending operation
coordination does not close it while its accepted roster remains active.
Deactivating the roster closes chat and cancels outstanding traffic; a new
activation gets a separate channel and no previous activation's history.

You may leave with `delcom <alias>`. Use `+sortie/chat` again to request rejoining
while you are still assigned. After that request commits, repeat the command to
see your alias. Rejoining starts with new traffic and does not recover missed
or previously discarded lines. Accepted rosters from before chat was installed
can use the same command to request their channel without changing assignments.

`+sortie/active` prints the preflight command for the accepted activation. Preflight
uses those accepted assignments even if you subsequently edit the draft. It
checks current containment, reservations, NPC agreements, unit condition, your
Deploy right and the assigned operator's OperateCrew right. It also checks for
a bay-equipped carrier settled at a field site and a filed departure clearance.
Unit power, control, movement and weapons are reported separately; an unarmed
mining vehicle is not treated as an armed combat vehicle. This is an inspection,
not launch permission. Actual station control, crew capability and any selected
mind still require admission at launch. Preflight moves nobody and stores no
readiness flag.

Launch requires the assigned operator inside the real unit at its helm console,
with its actual control lease. NPCs need a real helm billet as well as their
employment agreement; hiring and activation do not create a station or take
control. The carrier must be settled at a field site, with the unit in its
vehicle bay. You need Deploy and the operator needs OperateCrew. Launch uses
the existing 300 IC second ramp transit. Returned units may launch again within
the same operation, creating another flight and hull epoch.

Departure progress is saved separately for each unit. If someone leaves their
station or a physical step refuses, departed units stay out and the remainder
stays pending. Restore the prerequisites and retry, or cancel that member while
it is still aboard. Already departed members are reported and never launched
twice. Recovery requires RecoverLoad and a unit actually beside the carrier's
ramp; it does not drive or teleport a distant unit home or repair damage.
After a confirmed return, use `+tv/<n> leave` for yourself and
`+sortie/unseat #<NPC>` for your hired operator. If the operator still holds K6
control, the first call requests their own release through the normal handoff
state machine. Once that release settles, repeat the command to step into the
bay and give back the billet. A player may also use `@station/release #unit/pilot`
explicitly while still at the console. Nobody is moved before control release
commits. Exit cannot race an open ramp transit; cancel a departure first or wait
for return confirmation. Field units must physically recover before anyone can
step into the carrier.

The rental counter and charter repossession inspect the rig's current room
contents and refuse to take it to the shed while anyone is inside, including
people inside carried containers. NPC unseating needs the employer aboard the
actual carrier and the recorded crew contract. No boarding history is required.

Ending an operation leaves field units and their epochs unresolved until a real
return. Saved progress describes confirmed events, not a remote casualty sensor.

`+sortie/plan` prints the current accept, ready and decline commands for your
assignment. Use the complete printed command. Accept first, then mark ready
while personally seated at your unit's helm aboard the selected carrier.
The organizer cannot accept or mark ready for you. If a command is stale, read
the plan again. Changing units, controllers, command priority, commander,
profiles or financial selections requires renewed acceptance and readiness.
Declining removes that draft from your invitation list and frees a slot. You
can still read the assigned draft by its reference and accept again. An edited
plan may invite you again.

You can keep eight presets and eight drafts. The first interface uses explicit
plan JSON. Object IDs below are examples; replace them with your carrier, unit
and player IDs. Slots must be in ascending order, from one to six. Include
optional fields as `null` when no selection is made.

```json
{
  "carrier": 100,
  "slots": [
    {
      "slot": 1,
      "unit": 101,
      "controller": { "kind": "player", "character": 42 },
      "role": "scout",
      "mind": null
    }
  ],
  "npc_commander": null,
  "financial_terms": null
}
```

A plan may also name its **work point**, the field cell an NPC commander
advances the detachment to: `"work_point": [140, 118]`, a column and a row, each
from 0 to 511 (a 256-cell site takes 0 to 255). Leave the key out to name none.
`+sortie/workpoint <draft>:<revision>=140,118` sets it on a draft without
retyping the plan, and `=none` clears it. Like any edit it moves the draft's
revision, so declarations are made again. `+sortie/plan` shows the work point in
words. A plan is made before its site is known, so a cell that turns out to lie
off the site the detachment flies to is not used, and the commander falls back
to its default.

A missing unit may be `null`; an unassigned controller is
`{"kind":"unassigned"}`. A real NPC preference uses
`{"kind":"npc","character":43}`; an automated preference uses
`{"kind":"automated"}`. A mind preference is
`{"licence":7,"profiles":{"role":"scout"}}`. These are selections for later
validation, not proof that a person, unit, license or profile is available.

The report checks current physical presence and your current unit permissions.
It also identifies prerequisites that preparation cannot establish yet.
While the organizer is aboard the selected carrier, the report resolves each
NPC slot against current hull occupants and that organizer's crew contracts.
It reports missing people, missing employment and commander scope that the
agreement does not cover. Leaving the ship changes the next report immediately;
returning through ordinary movement restores current presence. Invited players
can inspect the plan without seeing the organizer's private employment terms.
These observations do not reserve a unit or establish pilot capability or health.
An accepted or ready declaration does not grant control, reserve equipment,
hire crew or authorize a launch. Permissions and control are checked again
when activation and launch are admitted.

Activation requires the organizer, each real unit and each assigned person
currently aboard the chosen carrier. Each NPC must be hired by the organizer
under a contract covering the selected duty and any commander assignment.
Players must be ready for this exact draft and remain at their actual helm
with a current control lease. The organizer needs deploy permission for each
unit; its operator needs operate/crew permission. Hiring does not grant those
unit permissions. Automated controllers, mind selections and financial terms
remain unavailable for activation in this first cut.

Activation reserves the selected units and people exclusively and saves the
accepted roster. Editing the draft does not change that roster or release its
reservations. Inspect `+sortie/active` and use its release command before
activating another revision. Release remains available if someone leaves or
permissions change; it does not move people or units. Ordinary walking remains
available while reserved. Activation establishes assignments, not launch
readiness: launch still needs current containment, control, capability/health
and the applicable mission-role grants.

Launch requires each operator inside their assigned unit at its real console
with a current helm lease. For an accepted NPC slot, use `+sortie/seat` while
you and the hired person are aboard the selected carrier. Its unit must be in
the actual vehicle bay and have an authored helm console. You need Deploy
permission and the NPC needs OperateCrew permission; employment alone grants
neither. An occupied billet or another operator's control prevents taking over.
The NPC boards the unit and requests control through its existing station.
An armed rig's console carries the helm, the sensors and the fire channel, and
the NPC takes control of all three; only a crew member on a combat duty (a
plan activated for combat, under a contract that covers it) may sit at a
console that fires. Anyone else flies an unarmed rig.
Preflight and launch check current facts again after that request settles.
Each departure takes the existing ramp duration;
units complete independently. A blocked departure remains pending and can be
retried or canceled while still aboard. Inspect `+sortie/operation` for confirmed
progress and individual flight references. History is available to the original
organizer and assigned player participants; it is not a remote casualty sensor.

Recover a mobile unit after bringing it beside the carrier's ramp. Recovery
requires current recovery permission and preserves damage. Disabled units need
physical towing or loading. Ending an operation leaves field units and their
epochs unresolved; it does not recall them. Returned units may launch again.
Assigned operators can use `<organizer>:<draft>:<activation revision>` to identify
their operation when recovering a unit or reading its history.

At the Slack Line in Ceres, `+sortie/crew` lists Ilya Mendes, a mining/recovery
operator, and Sana Okonkwo, available under commander-capable mining/recovery
terms. They are permanent people. Once hired or away, they are not replaced by
another copy at boot. Use the printed acceptance command, then `+sortie/board`.
Hiring supplies the contract only; unit rights and actual control remain separate.

After a mining deployment, the physical operator of a leased stock rig can use
its individual `+tv/<n> drive`, `scan`, `sound`, `mine`, `recover`, `dump` and
`unload` controls. They must remain at the rig's real console with control and
permission to operate it. A hired mining operator uses their own readings and
the employer's mining license and claim rights; field leadership supplies
neither. A loaded recovery unloads into the carrier after the physical return
is confirmed. Launch the next flight with `+sortie/launch` before starting more
field work. Field crews use individual orders rather than the carrier's
multi-trip `+tv/<n> plan` controls.
An idle field crew waits for orders rather than recalling the unit automatically.

OOC practice continues to use `+sortie/practice` and `+sortie/roster`, described
in [cockpit help](cockpit.md).

Field leadership follows the accepted numbered slots. The first available player
with a real physical helm station and current control lease leads; launching or
organizing the operation confers no field priority. A nominated NPC can take over
only with the accepted command employment scope and current unit command rights.
An unavailable roster has no leader. A leader whose link is lost still leads
while the server keeps their session (its link grace, five minutes by default);
when the session ends they give up their console, and the lead with it. Inside a
running field they stop leading no later than the field's own five minutes, when
their unit passes to its mind (`help field`). A leader who quits, or who is
knocked out in their unit, stops leading at once. A returning player leads again
once they hold their unit's console (`+focus`, and `@station/handoff` if the
helm passed on) and have settled briefly. A restart retains the command term and
reconnect timers, then rechecks current sessions and control.

An NPC who leads commands. Inside a running field, with no player leading, the
plan's NPC commander gives the roster one posture at a time, as ordinary roster
orders on the same transport yours use: ADVANCE to the work point while nothing
Hostile is in the commander's own sight, HOLD while something is, and WITHDRAW
once the roster has lost a unit. The work point is the cell the plan names
(`+sortie/workpoint`), or, when the plan names none or names a cell off the
site, a default six cells out from the carrier's ramp. A posture stands for at
least thirty seconds before the commander changes it, so a Hostile passing in
and out of its sight does not turn the roster back and forth; a loss is the
exception, and the WITHDRAW that follows it is never delayed. Each posture goes
to one slot at a time and can be delayed or stopped by interference like any
other order.

While it holds, the commander also names one contact for the roster's armed
units to concentrate on (FOCUS, below): the nearest Hostile in its own
sight. A unit that carries nothing to fire, a mining rig, is left holding. It
keeps to that contact until the contact is destroyed or out of its sight, then
names the next. It concentrates only on a contact of a party the roster already
holds Hostile. An NPC leader marks nobody Hostile and never sets a player's
POSTURE, so a roster it leads fights only a party that has fired on the roster
or on a friend.

The organizer, and any player flying a slot, can read what the NPC leader
ordered: `+sortie/orders` lists its last sixteen orders, oldest first, each with
the slot, the order as a leader would type it, and the answer once that answer
has reached the leader. Nobody outside the roster can read them.

If the commander's own unit is destroyed or disabled, the first other hired NPC
in slot order leads in its place under a new term; the role grants from
`+sortie/command-grants` follow whoever leads. A player who becomes active again
takes the lead back after the usual settling, and the NPC gives no further order.
A roster with no nominated commander is never led by an NPC. On open ground an
NPC leader gives no orders.

If the leader goes away inside a running field, an ENGAGE, a FOCUS or an
ADVANCE they gave a hired crew lapses when their own unit passes to its mind: five minutes
after a lost link, at once on a quit or a knock-out. A hired crew is not flown
for you while you are away and keeps its own doctrine, but the attack you
started does not run on without you. The unit stops where it is and holds its
fire. Once it is hit it answers from where it stands, firing on a Hostile in
front of it; it does not turn to cover its rear. A HOLD FIRE on the lapsed order
is kept, and such a unit answers nobody. Every other order stands: a HOLD, a
SCREEN, a SUPPORT, a WITHDRAW or a mining run you left is still what the unit
does. Whoever leads next, the next active player and then the plan's NPC
commander, can give the unit a new order, which replaces the stand. You are told
what lapsed when you log in and in `+sortie/orders`, and the order stays lapsed
after you return until you give it again. If you were not at the controls of a
unit in a running field when you went away (you had recovered to the carrier, or
no field was running), there is no such clock and your orders stand.

`/field` is the saved operation record, not a live casualty or position report.
The flight tick refreshes changed leadership; `/refresh` requests the same durable
check explicitly. Neither command issues an order or moves a unit. These records
do not themselves move a unit.

Use `+sortie/orders` for the current `ORDER DT:<detachment>:<revision>:<term>`
prefill. Assigned players can identify the operation as
`<organizer>:<draft>:<activation revision>`. The current leader can send to a
numbered slot or `ALL`, using the same line vocabulary as practice:

```text
ORDER DT:12:1:3 ALL HOLD
ORDER DT:12:1:3 2 ADVANCE 40,50
ORDER DT:12:1:3 2 ENGAGE
ORDER DT:12:1:3 ALL FOCUS BK
ORDER DT:12:1:3 2 SCREEN 90 HOLD FIRE
ORDER DT:12:1:3 2 SUPPORT 1
ORDER DT:12:1:3 2 WITHDRAW EXPIRES 60
ORDER DT:12:1:3 2 MINE metals
ORDER DT:12:1:3 2 POSTURE GUARD
ORDER DT:12:1:3 2 RELEASE
```

Replace the example identity and term with the printed prefill. ADVANCE takes a
field cell within the site (256 or 512 cells a side). SUPPORT takes an accepted slot. ENGAGE may
include a contact prefix from your own observation; a hint grants its recipient
no contact knowledge or targeting permission. Orders stand until replaced,
released or completed; an optional expiry suffix limits them in IC seconds.

FOCUS is the focus-fire order: you name one contact, and every unit
ordered concentrates on it. `ALL FOCUS BK` goes to the whole roster in one
line, and a numbered slot takes it too. The contact is one in your own cockpit
inside a running field, by its designator, and you must have identified it: a
provisional number such as X2 is yours alone, and no other unit could find it.
It differs from `ENGAGE BK` in three ways. `ALL` reaches every unit that can take
the order now, and is not refused because one slot cannot (every other order to
`ALL` still is). A hired unit that does not hold that contact in its own
observation answers NEGATIVE and keeps the order it had, where an ENGAGE it
cannot resolve leaves it fighting on doctrine. And when the contact is destroyed,
or the unit loses it, the unit goes back by itself to the order it had before:
a unit that was holding holds again. The order hands nobody a contact: each unit
finds the named contact in what it sees itself. It takes no HOLD FIRE and no
EXPIRES: it ends with its contact, or when you order otherwise. If the leader
who gave the order a unit goes back to has since gone away, the unit goes back
to a HOLD instead. `+focus` is
a different thing, the command that takes a console; FOCUS here is only ever
the second word of an ORDER line.

POSTURE sets the standing word of another player's unit on the roster: RETURN,
GUARD or HOLD, what the unit's mind does when its player is not at its controls
(`help field`, *Postures*). It takes a numbered slot a player flies; a hired
crew's unit takes none. It travels like any other order, so a jammed relay holds
it. When it arrives the unit's record is set and the unit answers WILCO by
itself; the player cannot answer it for the unit, and a NEGATIVE is not a way
to refuse it. Its player is told who set it and to what, at once or at their
next login, when it changed the word the unit held. The player's own later set
wins: an order the unit has answered is not applied again, and only a new order
from you sets it again. An expiry on the order only limits how late it may
arrive; a posture that has been set stays set. You can order it while that
player holds the unit's seat, the five minutes after a lost link included, and
after the unit has passed to its mind: then the order goes to the mind, which
flies the new word under the same limits as any unit whose player is away. It
answers a unit that fires on it, never fires first, and on RETURN keeps going
home while it answers. POSTURE is the one order that reaches a unit whose player
has gone; any other order to it is refused ("command authority does not cover
the target unit"). It is not given from an OOC room.

Sending requires current leadership, physical station control and command rights
for every selected unit. Admission checks the entire `ALL` set before sending;
`ALL FOCUS` alone is sent to the units that pass and refused only when none
does.
For the usual mission lending arrangement, use `+sortie/command-grants` after
activation. Each printed `@unitgrant/json` command lends command permission for
one accepted unit to this exact mission's current leader. The unit's owner can
issue it directly; another authorized lender supplies its real parent grant or
organization root in the JSON. Printing a command grants nothing, and the
organizer cannot lend a unit's rights without that authority.

The mission role follows eligible human succession without creating personal
command grants. It cannot be delegated onward and conveys no crew, deployment,
recovery or title right. A changed accepted activation needs fresh grants.
Owners can revoke their role grants through the existing unit-grant commands.
Existing direct command grants continue to work.

Messages use the existing communications transport, including its routing,
latency, interference and queue limits. Arrival rechecks current assignments,
leadership term and permissions before changing the recipient's last delivered
order. A delayed obsolete or expired replacement leaves that older order intact.

An assigned player reads their own arrived directive and can use the printed
`WILCO DT:<detachment>:<revision> <sequence>` or `NEGATIVE ...` response. These
are advisory responses. They never operate the player's unit, report an attempt
or claim completion. The sender sees a response only after its return message
actually arrives. Field transport receipts are retained for 30 IC days; older
recipient history remains readable but cannot manufacture a missing reply path.
Contracted NPC mining crews execute delivered HOLD, ADVANCE, WITHDRAW and MINE
orders through their real controls. MINE [family] is one finite trip: use their
own scan and sounding, try up to eight nearby known ore pockets, mine one cycle,
recover and unload. A failed action or no reachable known ore produces NEGATIVE. Send a fresh
order for another trip after the next DT launch. HOLD and RELEASE stop a mining
run after its current cycle; admitted movement still settles at its actual end.
On open ground, `ENGAGE` at a flight on the presence picture is the leader's
Hostile mark and opens a combat field; other combat and support objectives there
receive NEGATIVE. Inside a field the field host carries them out (`help field`).
Players continue to control their own units.

Executable orders belong to the exact deployed flight and site. A delayed message
cannot become a command for a later launch. WILCO, attempted work and completion
remain separate: only actual source action admission records an attempt, and only
matching movement or inventory receipts record completion. The commander sees only
replies whose return messages arrived; the report keeps execution unconfirmed
rather than exposing the recipient's private work history as instant telemetry.

When a shot is fired or a hostile is marked on a site, every unit on it is
admitted to a combat field, and the roster fights as one party. `help field`
covers marks, combat orders, withdrawal up the ramp, crew state and extraction.
