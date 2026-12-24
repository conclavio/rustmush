# The simulator

The simulator center is an out-of-character annexe off the Welcome Hall where
two sides fly stock tanks against each other on the proving ground. Nothing that
happens in it is part of the story: it is practice, and a wrecked tank is put
back at spec afterwards.

`help cockpit` is the other half of this topic — what you type once you are in
a pod.

## Getting there

From Limbo, `ooc` takes you to the Welcome Hall; `simulator` takes you east down
the corridor into the Simulator Lobby. From the lobby, `red` and `blue` are the
two team rooms, and `lobby` (or `out`) is the way back.

The lobby has a console bolted to the counter: `look Simulator Selector` says
the same thing this topic does, in fewer words.

## Claiming a slot

  SIM TEAM red|blue   claim one pilot slot on a side. One slot per account,
                      six a side. Whoever claims a side first leads it; if
                      they give the slot up, are dropped at boarding, or leave
                      their tank once the match is running, the next who
                      claimed leads.
  SIM LEAVE           give your slot up; the last one to leave closes the match.
  SIM START           lock the pods and open boarding. A side's lead, or staff,
                      with at least one pilot a side.
  SIM ABORT           call the match off (any pilot in it, or staff). Before a
                      match is running there is nothing to abort: use SIM LEAVE.
  SIM CONCEDE         give the running match up for your side. Its lead only;
                      the other side wins and the result says so.
  SIM STATUS          the center: its state, its sides, its slots and its pods.
                      While a match runs you read your own side in full and
                      every other side by slot, callsign and pilot alone.
                      The bare word SIM is the same thing.
  SIM AI [n]          how many units a side fields when the machines fill in.
                      A side's lead or staff sets it, during selection; the
                      bare word reads the number for anybody in the center, in
                      any state. On a range it reads `AI fill: none on a
                      range.`: the machines fill no pod there.
  SIM UNIT [type]     which unit type your own slot fields. The bare word lists
                      what this server can field, for anybody in the center, and
                      adds what you are flying if you hold a slot. A choice the
                      center's compute cannot carry is refused with the
                      arithmetic: how much this tank would think a second, its
                      side's half of the pool, and what is spoken for.
  SIM MIND [mind]     which mind your own slot chooses for its tank, during
                      selection. The bare word reads your choice, what fits
                      your tank's core and your side's compute; see "Choosing a
                      mind" below.
  SIM AI MIND [mind]  which mind your side's machines are chosen to carry. Its
                      lead chooses from their own holdings, staff choose
                      Standard Doctrine's presets for either side, during
                      selection; the bare words read what you may know of it.
  SIM MODE [mode]     which rule the match is fought under: skirmish (eliminate
                      the other side) or hold (keep the ground's key spot
                      uncontested for its time). A side's lead or staff sets it
                      during selection; the bare word reads it and what this
                      ground supports, for anybody in the center.
  SIM RANGE [n]       set up a range: your side against n targets that neither
                      move nor shoot, on the other side's pods; the match ends
                      when every target is out of action, or on SIM ABORT. A
                      side's lead or staff, with a number, during selection;
                      the bare word reads it.
  SIM HISTORY         the center's last twenty matches, newest first: who won
                      and why, how long, how many a side, when; your own
                      callsign on the ones you flew.
  SIM REPORT [match]  your own debrief of a match you flew: the newest one
                      bare, or the match number SIM HISTORY printed.
  SIM REPLAY <match>  watch a finished match the center remembers, both sides,
                      one keyframe at a time: the match number, then next, prev
                      or a time like 1:30, and a callsign to center the window
                      on.

A slot belongs to your **account**, not to your character, so an alt cannot take
a second one. All of these work in the lobby, the two team rooms and the pods.
Aboard your ship most of them also work in Engineering, for the ship's own bay
(*Aboard your ship*, below).

## Choosing what you fly

Each pod has a tank of its own, and that is what you fly unless you say
otherwise. `SIM UNIT` says otherwise:

  SIM UNIT                    Fieldable units: biped_mk1, biped_mk2,
                              drone_mk1, heavy_mk1, line_tank,
                              line_tank_eccm, line_tank_ecm, line_tank_laser,
                              line_tank_thermal, scout_mk1, target_mk1.
                              Yours: line_tank.
  SIM UNIT biped_mk1          Slot red 1 will field biped_mk1.

It changes **your own** slot and only during selection, and everyone in the
center reads the line. `SIM UNIT line_tank` — the pod's own type — puts you back
to the default. A side fields at most one drone: the second pilot to ask reads
`A side fields at most 1 drone; pick another type.` And a side needs a gun:
`SIM START` refuses a side of drones alone, and a match whose side is left with
only a drone at the boarding deadline is called off. The pod's tank is actually
refitted when `SIM START` runs, and it is put back to the pod's own type the
moment your slot goes — you giving it up, the boarding deadline dropping you,
the center going idle after the match, or a staff `@arena/reset`. Every
`SIM START` also puts back any pod that nobody has chosen for, so nobody ever
inherits anybody else's choice.

Once the match has started the board stops printing anybody's choice: by then
the tanks have been refitted, and what another machine is remains something
your own sensors have to tell you. For the same reason it stops printing the
other side's *standing* while the match runs: your own side reads in full, and
every other side is its slot numbers, its callsigns and its pilots' names and
nothing more — no pod, no `seated`, no `left`. Whether the pilot on `BA` is
still in that tank is a thing your sensors have to earn. Staff read the whole
board with `@arena/status`.

## Choosing a mind

Your tank's core can fly it when you are not in the seat, and `SIM MIND` is
where your slot chooses which mind that is. Every character holds Standard
Doctrine, the Registry's own, and its six presets: Line, Sentry, Sniper,
Skirmisher, Hunter and Rearguard. A slot that chooses nothing stays Standard
Doctrine on Line.

  SIM MIND                    Yours: none; a tank you leave flies Standard
                              Doctrine on Line.
                              Fits line_tank (II): Standard Doctrine, up to two
                              of Line, Sentry, Sniper, Skirmisher, Hunter or
                              Rearguard.
                              Red's half of the center's pool is 244,000 ops a
                              second and 1,500 are spoken for.
  SIM MIND Standard PROFILE Sniper, Line
                              Your slot will carry Standard Doctrine (Sniper,
                              Line).
  SIM MIND none               clears it.

The profiles are presets of the mind you name, the first the one it would fly
and the rest the ones you could switch to; how many it keeps is the class it
thinks at on your tank's core (two at Class I), and a tank with no core flies
the ROM, which keeps one. Every line is said to you alone. You choose during
selection only; once the match has started the bare word reads your choice
and that selection is closed. A choice is refused with its reason: a mind you
do not hold, a profile it does not carry or that is named twice, more
profiles than the class keeps, a profile whose odds are under the server's
Compact floor on a tank that carries a gun, or a choice your side's compute
cannot carry. Changing your unit type with `SIM UNIT` fits your choice to the
new tank again.

On the board, during selection, your own row ends
`, mind Standard Doctrine (Sniper, Line)` for you and for staff on
`@arena/status`, and `, a mind` for everybody else; a slot that chose nothing
reads nothing. `SIM AI MIND` sets what a side's machines are chosen to carry
(`SIM AI MIND red` reads red's alone); its board row names the mind to that
side's lead and to staff on `@arena/status`, and reads `red fill: a mind` for
everybody else. Once the match has started no row names or marks a mind.

The match's start seals your choice onto your tank, and if you chose one your
seat reads a line naming it before `Good hunting.` In the cockpit `MIND` reads
it and `MIND PROFILE` switches between the profiles sealed on it, as
`help cockpit` says; after the match your `SIM REPORT` says when it flew your
tank. `help minds` is the whole of it: each preset's terms, the fit, and who
reads what.

What the shipped server can field:

  line_tank           the stock tank: a 105 mm cannon, a coaxial machine gun
                      and a Mk1 sight.
  line_tank_laser     the stock tank with a laser beside its cannon and its
                      coaxial machine gun. The laser is for drones and soft
                      targets: it does little to a tank's armor. It makes
                      heat, and a shot that would take the machine past its
                      ceiling is refused until it cools.
  line_tank_thermal   the stock tank with a thermal sight: it picks a stopped
                      machine out of cover that the eye would lose, at shorter
                      range, not through a canopy, and slower to tell apart.
  line_tank_ecm       the stock tank carrying a jamming pod, which shortens
                      everyone's sensor reach near it, friends included.
  line_tank_eccm      the stock tank carrying a counter-jamming filter, which
                      takes some of that back.
  biped_mk1           a two-legged machine: taller, quicker to turn and slower
                      flat out, and its sight sits nine meters up.
  target_mk1          the range's target: the stock hull with no gun, no sight
                      and no engine speed. It is what `SIM RANGE` puts on the
                      other side's pods; you may pick it for your own slot, but
                      it can do nothing but stand there.
  scout_mk1           a wheeled scout car with a 30 mm autocannon: 108 kph on a
                      road and quicker than a tank on the grass, thin, quick to
                      turn. Rubble, rock and the thick woods stop it, it takes
                      the ford slowly, and a slope a tank climbs can refuse it.
  heavy_mk1           a heavy tank: the stock gun and a missile rack on nearly
                      twice the armor, at two thirds the speed.
  biped_mk2           a two-legged machine with the stock cannon in one arm, a
                      laser in the other and a thermal sight in its head. The
                      laser makes heat, and the machine walks where a tank
                      will not: the thick woods and a face a tank is refused.
                      It pays less than a tank to cross rubble.
  drone_mk1           a small tracked drone: a sight on a mast, no gun, quick
                      and easy to kill. What it sees, its side sees. It holds
                      no ground and decides nothing: a side whose guns are all
                      gone is out of the match though its drone still runs, and
                      a side fields at most one.

Five things worth knowing before you pick one:

* a bare `FIRE` fires the **cannon** whenever the machine has one, and
  otherwise the first mount it carries. The laser machines carry a cannon
  too, so their bare `FIRE` is the cannon; name the mount (`FIRE laser`,
  `FIRE machine_gun`) and there is nothing to remember.
* every machine pays its own way across a cell. A walker takes the thick woods
  that stop a tank and pays less than a tank for rubble; a wheeled car is
  stopped by ground a tank crosses and is quickest on a road; and the slope
  each will climb is its own. Nothing goes faster than its own top speed, a
  road or not. Where you are held, the panel says so: `Held: the ground ahead
  will not take the tank.` or `Held: the slope ahead is too steep for the
  tank.`
* the machines that fill the unclaimed pods always fly the pod's own tank.
* the scout car's 30 mm autocannon fires three rounds a pull every ten
  seconds, out to 2 km: a little less than a cannon's damage over a minute, in
  small bites, so it strips a car or a drone quickly and a heavy slowly. Its
  bare `FIRE` is the autocannon; `FIRE mg` is still the machine gun.
* the heavy's missile rack is four rounds, one every thirty seconds, and a
  round is slow: 250 meters a second, so a shot at the edge of your sight,
  600 m, is two and a half seconds in the air and lands where the target was
  when you fired. A machine on the move walks out from under it; one that has
  stopped, or a target on the range, does not. The rack scatters badly inside
  600 m and is accurate past it, out to 3 km, so it is at its best on a contact
  a teammate is passing you. The heavy's bare `FIRE` is still the cannon:
  `FIRE missiles` names the rack.

## The ground

The proving ground is 2.56 km square: a river down its western third with one
ford, an east-west road over the ford and the crossroads, a north-south road
through the crossroads, three compounds, two woods and one bluff. The road and
the ground either side of it are level going; away from them the land rises
into hills — the northern highlands up to Signal Hill, some 100 meters over the
road, a knoll in the north-west, three hills in the open, The Bowl (a crater
south-west of the crossroads, its rim 23 meters up and its floor 9 down), a ridge through the
eastern woods and a raised shelf of bare ground in the south-east — and the
river runs in a valley away from the ford. A tank drives all of it; a car
keeps to gentler ground, and the roads are always its way through. A hill
hides what is behind it from everyone, the sim and your picture alike. `VIEW`
letters the named ground and the legend names it: A The Ford, B The Crossroads,
C North Barn, E East Compound, F The Bluff. `RANGE F` and `BEARING F` read them.

The Bluff (F) is a mesa north-east of the crossroads, seven meters above the
grass, with a ramp down its north side. Its west, south and east faces are too
steep for a tank or a car — `Held: the slope ahead is too steep for the
tank.` — and a walker climbs them. A tank takes the ramp. The map draws ground,
not height: `F` marks the top; the ramp is the two rows past its north edge,
eight and nine cells north of `F`, and a machine takes it from the north.
From the top a sight looks over the crossroads and the road east of it.

## Modes

Every match is a **skirmish** until somebody says otherwise: eliminate the other
side and you win. `SIM MODE hold` says otherwise, on a ground that supports it:

  SIM MODE                    Mode: skirmish. The Proving Ground supports:
                              skirmish, hold. SIM RANGE sets a range.
  SIM MODE hold               Mode set to hold: keep The Crossroads (B)
                              uncontested for 120 seconds to win; elimination
                              still ends it.

The proving ground's hold is **The Crossroads** (`B` on the map), six cells
round it, for 120 seconds: the side that has a unit within six cells of the
crossroads, with none of the other side's there, for two unbroken minutes
wins. A wreck or a disabled hulk holds nothing, and a single enemy still in the
fight inside the square stops the clock — it starts again from nothing when one
side is alone there once more. Elimination still ends a hold match, and so do a
concede and the clock.

Standard Doctrine drives for the spot when it has no hostile to fight, then
holds inside the square. An Advance order into the square hands back to doctrine
on arrival; a Hold order parks where the squad stands. A tank whose pilot has left
uses the same doctrine. A drone can drive there but cannot hold or contest it.
The board says the rule while a match is being set up, boarding and running:

  mode: hold — keep The Crossroads (B) uncontested for 120 s

and nobody is ever told who holds the spot, or for how long: the rule is public,
the clock is not. `SIM HISTORY`, `SIM REPORT` and `SIM REPLAY` tag a hold match
`[hold]` after its outcome.

## The range

A new pilot needs something to shoot at that does not shoot back. `SIM RANGE`
sets one up: your side against a number of targets on the other side's pods.

  SIM RANGE                   The range is not set; SIM RANGE <n> sets it in
                              selection.
  SIM RANGE 2                 Range set: 2 targets stand on the blue side; the
                              match ends when every target is out of action, or
                              on SIM ABORT.

Every claimed slot has to be on one side, and while the range is set the other
side cannot be claimed: its pods 1 to n are the targets'. A target is
`target_mk1` — the stock tank's hull, with no gun, no sight and no speed. It
powers up and stands where its pod put it, turning in place at most; it never
fires and never moves. It takes a round exactly as a tank does, and it is out of
action once it is a wreck, once both its tracks are gone, or once its engine is
killed through the rear of the hull. The match ends when every target is out of
action, or on `SIM ABORT`; running dry does not end it.

The range needs no second pilot and no AI fill: `SIM START` works with one of
you. The machines fill no pod on a range, not even your own side's empty ones,
and `SIM AI` says so. `SIM MODE hold` or `SIM MODE skirmish` leaves the range.
The board reads

  mode: range — 2 targets on the blue side

and `SIM HISTORY`, `SIM REPORT` and `SIM REPLAY` tag the match `[range]`.
`SIM REPORT` prints your hit rate in its head, on the line under the match's
losses: `You flew RA: intact; 14 shots, 6 hits (42%).` When the center goes idle
the targets' pods get their own tanks back.

The seat says so too, so a range is never mistaken for a fight: `STATUS` opens
`Callsign RA. On the range: targets on the blue side.`, `WATCH`'s header ends
`RANGE`, the TUI's and the web's status pane read `Callsign RA  RANGE`, and the
picture's header says `RANGE` beside the weapons gate. The targets still read
as blue contacts — the range is where `LOCK` and `CONTACTS` are learned.

## Fighting the machines

On a server with the AI fill switched on, the tanks of the pods nobody claimed
are flown by the simulator itself, and **one pilot is enough to start a match**.
Each side fields as many units as the larger side has claimed slots — so alone
you get a one against one, and two of you on red get two machines on blue. `SIM
AI 3` asks for a bigger game; it cannot go below what a side has already
claimed, or above the six pods a side — and if more pilots claim afterwards the
number follows them up, because both sides always field the same count. The
board says which it is:

  AI fill: each side fields 2; machines take the unclaimed pods.

A machine patrols, and when it sees you it closes: to about seven tenths of what
its own sight and its gun's inner band allow (420 m for the stock tank), where it
stops, turns onto you and shoots. A machine whose engine is gone cannot close, so
it shoots from where it stands at anything inside its sight and its gun's inner
band (600 m for the stock tank), however hurt it is. Open the range past its
sight and it comes after you again; let the ground hide you and it drives at
where it last saw you. Hurt badly enough it breaks off for its own entry zone —
but it is not out of the match: on the way home it turns and fights only what is
close (inside about 200 m) and only while it has armor left to do it with, with
an empty magazine it keeps driving, once home it shoots back at whatever comes
for it, and after twenty quiet seconds with nothing hostile in sight it turns
round and comes back in, once. A tank whose pilot left does the same, so a
disconnection leaves your side a teammate rather than a parked target. A machine
whose guns have been shot away drives home and never comes back; and a side that
came in armed and has no gun left — every tank it still has in action has had
its weapons shot off — loses there and then, yours included, so shooting off the
last turret ends the match.

A machine that loses you goes to where it last saw you before it goes back to its
patrol, and one that has seen nobody for a minute and a half crosses to the other
side's entry zone to look.

With the fill switched off, `SIM AI` answers `AI fill is off on this server.`
and both sides need a pilot of their own, as before.

If you claim into a center that is still showing the last match's result, your
claim clears the board first and puts the tanks back at muster. You do not need
staff for a rematch.

Two things cost the first pilots most of their duels: a tank on the move is seen
from further off than one that has stopped, and the face you show a shot decides
which plate takes it — the numbers are under Seeing in `help cockpit`.

## Boarding

`SIM START` answers `Match N is boarding.` Walk into your own team room (`red`
or `blue`) and type:

  BOARD               climb into the pod your slot holds and take its tank's
                      cockpit.
  EXIT                climb back out.

The match starts the moment every claimed slot is seated, or when the boarding
window runs out and the unseated slots are dropped. Everyone in the center reads
`Match N is running. Good hunting.` In the same moment each pilot is joined to
their side's radio, `RedNet` or `BlueNet`, with their callsign as the alias
(`ra hello`), until they climb out: `help cockpit`.

**`EXIT` once the match is running is final.** The seat, its control lease and
your focus are released, your tank's mind flies it for the rest of the match
(`help minds`), and you cannot board again.

While your link is down and the grace still runs (five minutes), the tank keeps
the heading, speed or `DRIVE` you last ordered and takes no new order. A rule you
had armed goes on firing unless you left it at `FIRE HOLD`.

Losing your connection past the link-dead grace, or quitting, is not final. Your
tank's mind flies it and the board reads `flown by its mind` beside your
slot. When you come back you are told so; type `BOARD` again, from your pod,
where you still are, or from your team room, and after a few seconds the tank is
yours again where it stands, at a new epoch, with what happened meanwhile said
to you. `EXIT` is still final, and the side's lead does not come back with you.

What happened meanwhile comes as one block, once, with the first frame after you
take the tank back, and it opens `Back aboard RA after 2 m 14 s away.` It says
how long you were away (counted from the moment your line dropped), what the
machine was doing and under what order, where the tank went, the contacts it
gained and lost, the sections that changed, the rounds it spent, and whether its
power is up.

## The match, and afterwards

While it runs, the cockpit is the whole of it: `help cockpit`.

If the server restarts during a match, the match goes on from its last save a
few seconds back: the machines fly every tank until its pilot comes back. You
will read that the match resumed and that your tank is flying on its mind;
`BOARD` from your pod or your team room takes it back a few seconds later, and
your first frame says what happened while you were away.

It ends when one side has nothing left that can fight — every tank of it a
wreck, or disabled, or with its guns shot away (an empty magazine is not a lost
gun; the board says `ended — red` for the side that won, and `SIM HISTORY`
`red won (blue eliminated)`) — when **neither** side has a round left to fire
(a draw: `ended — draw: both sides are out of ammunition`), when a side's lead
types `SIM CONCEDE` (`ended — blue wins: red conceded`), when a side keeps the
key spot in a hold match (`ended — red wins: held The Crossroads`; see Modes
above), when the match's fifteen minutes run out (`ended — timeout`, no
winner; `SIM HISTORY` says `timed out (the clock ran out)`), or when somebody
aborts it. Running dry on your own does not lose you the match — the other
side has to be dry too; losing your last gun does, and both sides losing
theirs at once is a draw.

A beaten tank is not always a dead one, and a match neither side can finish is
the reason `SIM CONCEDE` exists: it is a **result** and not an abort, so the
winner is recorded and the wrecks stand as evidence like any other end.

And a match every pilot has walked out of ends itself. `EXIT` during a running
match is final — the tank goes to its mind and you cannot take it back — so
once the last pilot has left, nobody is in it who could abort it. The center
gives it a few minutes and then closes it: `Match N ends: every pilot has left
it.`, and the board reads `ended — timeout: every pilot had left`. A pilot whose
tank has been destroyed but who stays in the pod is still in the match.

However it ends, everyone in the center reads
`Match N is over (red). Its units are checked in.`, the hatches open, and the
tanks stand where they stopped, damaged as they ended — that is the match's own
evidence, and `SIM STATUS` keeps showing the result until somebody starts the
next match. Staff can read the full record with `@arena/status` and the tanks
with `@unit/show`.

The center remembers its last twenty matches after the board has moved on.
`SIM HISTORY` lists them, newest first — one line each, with the match number,
how it ended, how long it ran, how many a side and when it finished:

  The center's last 2 matches, newest first:
    #2  blue won (red eliminated)  4 m 32 s  1 v 1  2026-09-24 14:02 UTC  (you flew RA)
    #1  aborted (the server restarted)  0 s  0 v 0  2026-09-24 13:02 UTC

`(you flew RA)` marks a match you piloted, with the callsign you flew it under.
The list is the public outcome and nothing more: it names no tank and nobody's
position.

`SIM REPORT` is your own debrief of a match you flew — the newest one, or
`SIM REPORT 2` for match 2. Under the public outcome and each side's losses it
reads what your cockpit read, in match time: your own shots and what became of
each (`cannon at BA: hit, turret.`, `cannon at a contact: miss: the round went
wide.`), the hits on your own tank and what they cost it, what your rounds
destroyed, how many rounds of each weapon you fired, and how your tank and the
match ended.

If you chose a mind with `SIM MIND`, or your tank's mind flew it while you were
out of the seat, a `Your mind` block comes after the report's opening lines and
before its timeline: the mind and its profiles as sealed, its switches, when it
flew your tank (never a wreck), the shots it fired and what they hit, and a
drop to the ROM with its cause. The block is yours alone: no other pilot's
report names your mind, and staff read it on their own pages (`help minds`).

It never tells you more than the cockpit did. A shot carries no range and no
damage figure, because the cockpit gave you neither. A target is named only as
your own sensors had told it apart when the round landed — a return you had not
identified, or had lost by then, is `a contact`, and its section stays unsaid.
Nothing of the other side is in it: not their ammunition, not their movement,
not what their sensors saw and not where anybody was. The fog does not lift
after the match.

A match older than the last twenty has no report, and neither has one the server
restarted during, or one played before the debrief existed.

`SIM REPLAY 2` watches match 2 back, and it is public: anybody in the center may
watch any finished match it remembers, whether they flew in it or not. Where the
report is your own cockpit's story, the replay is the arena's — every unit of
both sides where the arena recorded it every 5 s, drawn on the ground as `VIEW`
draws it (`o` red, `*` blue, `%` a wreck), with the shots fired and the tanks
wrecked since the keyframe before; the last keyframe runs on to the end of the
match, so it shows the shot and the wreck that ended it. It names every unit by
its callsign and nobody by name, and it reads nothing anybody's sensors saw.
`SIM REPLAY 2 next` and `prev` step through it, `SIM REPLAY 2 1:30` jumps to a
moment, and a callsign (`SIM REPLAY 2 BA`) centers the window on that tank. A
very long or very busy match is kept only in part, and every step of its replay
says which part. A running match
has no replay — `Match 3 is still running.` — and neither has one the server
restarted during, or one played before replays existed.

The simulator's window has the same list on the web, and in the 3D client under
History, with a Replay button for each match. Where a match has no replay, the
button is off and the reason stands with it. On the TUI, `H` on the Sim tab of the
port drawer opens the list: Enter watches the match under the cursor, and `r` asks
for the list again. The game does not tell these windows of a new match, so press
Refresh or `r` after one.

A replay on a screen carries the score of the match, counted by the server, so every
client shows the same: `5/9 shots hit (55%), 2 kills` for each tank, a line for
each side, and the Top Gun. It is the whole match's wherever you stand in it, even
when the shots themselves were kept only in part. A shot counts when it comes down.
A hit is a round that landed on the other side, and a kill counts for the one tank
that made it; a round on your own side is a shot and nothing more.

`SIM REPORT` counts in another way, so its figures can be higher or lower than
these. Every round you fired is a shot there, also one still in the air at the
end. A round that landed on your own side is a hit, and a tank of your own side
that you destroyed is on the report as any other is. A round that found nothing
left to break is not a hit.

On the TUI and on the web, `SIM REPLAY` opens the replay on screen 0 as well,
the cockpit's screen, which you have while it is open even out of a tank: the
ground with both sides on it, what happened by then, and every tank where it
stood. The TUI steps from keyframe to keyframe (`,` and `.`) and draws only
what the arena recorded. The web has a scrubber and plays at half the arena's
speed, at its own speed, or at two or four times it. There `[` and `]` jump to
the last or next hit, and `W` and `w` to the last or next wreck. Between two
keyframes it draws each tank on the straight line
between them — and says so under the map: `Between keyframes 19 and 20: drawn,
not recorded.` On both, `u` moves the focus to the next tank and `x` closes.

The next `SIM TEAM` clears the board, puts every tank back at spec, back at
muster and back to their own types, and opens selection again.

## Practicing a posture

A unit in the world holds a posture, RETURN, GUARD or HOLD: what its mind does
with it when you are not at its controls (`help field`, *Postures*). A match is
where to see one flown before you trust a rig to it.

  MIND POSTURE GUARD   set the practice posture of the tank you fly
  MIND AWAY            let go of the controls
  MIND BACK            take them again

`MIND POSTURE GUARD` answers "Red Tank 1 now holds GUARD for this match. MIND
AWAY lets its mind fly it on that word while you watch." The word is practice:
it belongs to this match, it is gone when the match is, and it sets nothing on
any unit of yours in the world. Until you let go it changes nothing about how
your tank is flown.

`MIND BACK` hands you the tank stopped, wherever its mind had taken it.

`MIND AWAY` hands the tank to its mind exactly as a rig is handed over when its
player is away. You stay in the pod and your cockpit goes on reading: `STATUS`
shows "posture GUARD" and "its mind has the controls; MIND BACK takes them
again", bare `MIND` says the mind holds every channel, and `VIEW`, `CONTACTS`,
`WEAPONSTATUS` and `WATCH` read as they always do. Until `MIND BACK` the seat
gives no order: "Refused: the seat gives no order while the mind flies the
hull; MIND BACK takes the controls." `MIND POSTURE` still works, so you can
change the word and watch what changes.

While you are away the tank is held to the rule a unit in the world is held
to. It never fires first, whoever is in range. On RETURN it drives to your
side's entry zone, which is home in a match, and stays there. On HOLD it stays
where its mind took it and returns fire only on a tank that has fired on it. On
GUARD it stays, and also returns fire on a tank that has fired on another unit
of yours.

Your other units in a match are the machines your side's lead fields. If you
lead your side when you let go, they are yours and your guard answers for
them. If you do not, they are your lead's, and fire on them is a stranger's
quarrel to your guard, as another player's rigs are in the world. A second
pilot's tank is never yours. The tank counts fire from the first time you let
go in the match: a tank that fired on you before that is not answered for it.

On a range nothing shoots, so a tank left there on GUARD or HOLD stands and
fires nothing.

`SIM REPORT` tells the two apart afterwards: its `Your mind` block says "It
flew your tank from 0:42 to 1:10, while you had let go of the controls." and
counts the mind's shots apart from yours.

**Losing your link is not practice.** If your link drops, or you `QUIT`, or
you `EXIT`, the practice ends there and the tank is handled as any pilot's
is: for the grace after a lost link it stands still and fires nothing, and
once you are gone it goes to its mind and fights for your side, bound by no
posture. `BOARD` takes it back after a drop as before. Coming back inside the
grace gives you the controls; type `MIND AWAY` to practice again.

## Aboard your ship

Your ship has a simulator bay of her own in Engineering, docked or under way.
Nothing in it touches your ship, your rigs or your money. A Dray or a Dray-P has
two pods and up to three machines a side; a naval hull has four pods and up to
four a side.

  SIM                     the bay: its pods, its mode and the last run
  SIM START               a match at once against machines; crew aboard claim a
                          pod first with SIM TEAM
  SIM DRILL <drill>       fly a scored drill: gunnery, gauntlet, ford_hold or
                          biped_duel
  SIM TOURNAMENT [drill]  the rankings, here or in the simulator center

`SIM UNIT`, `SIM AI`, `SIM MODE`, `SIM RANGE`, `SIM ABORT` and `SIM HISTORY` (the
last ten runs) work there too. `SIM START` and `SIM DRILL` seat you at once. The
bay keeps no report and no replay, its machines fly Standard Doctrine, and
everybody shoots at gunnery 4, whatever is on the sheet.

A drill gives everybody the same seed, the same tank and the same opponents. It
scores the win and the time left under par, each machine put out of action, the
armor and internals you have left, and hits for shots. The table keeps your best
run and the top 20 in each drill. Leave the pod or abort before the end and the
run is not scored.

## Hints

The first time an account plays, the simulator says one line at seven points —
walking into the lobby, when boarding opens, when the panel wakes, when power
comes up, when your sensors first tell an enemy apart, when the match is over,
and when you first save a mind — naming the verb to type next. Each opens
`Hint:` and is said once per account, so an alt does not read them again.
`@tutorial off` stops the ones you have not reached; `@tutorial on` starts them
again, and the ones you have read stay read; bare `@tutorial` says where you
stand. A hint is advice about a verb and never a word about the other side.

## When there is no simulator

`This server has no simulator center.` means the world was seeded before the
center existed; staff have to take the content upgrade.

`The TacSim layer is off on this server` means the arena and its tanks were
never applied; staff have to turn the layer on and restart. The center's rooms
and pods are there either way, which is why the refusal says so out loud.

See also: `help cockpit`, `help chargen` (the ratings the shooting reads),
`help getting-started`.
