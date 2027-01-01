# Ships

The ship of the trade run is the **Dray**, a Stickney-built bulk hauler: slow,
efficient, lightly armed. Her two dual-mode lasers start in offense, short-reach
and weak against a hull, enough to answer fire; in defense they stop torpedoes,
beside her two point-defense rotaries (`help space`). A Co-op pilot flies one on
charter (`help coop`). `+ship` says where yours is, what its hold carries and how
your program stands, from anywhere.

## Aboard

A Dray is six rooms you walk like any others. Board it from the berth gallery
of the port where it is cradled:

  +ship/board   in the berth gallery: cycle the lock and go aboard (you are in
                the Airlock)
  in            the Airlock to the Central Passage
  up            the passage to the Bridge (and down again)
  crew          the passage to the Crew Compartment, galley and bunks
  hold          the passage to the Cargo Hold, and down again to Engineering
  passage       back to the passage from any of them
  airlock       the passage to the Airlock
  +ship/leave   in the Airlock, while the ship is docked: cycle out into the
                berth gallery

A prospector refit also has a vehicle bay. From the cargo hold, use
`+tv/bay in` to enter it and `+tv/bay out` to return to the hold. Rig boarding
and leaving use `+tv/<n> board` and `+tv/<n> leave` inside that bay.
Sailing and supplies count people currently inside the carrier, including
operators in its rigs. A plan read ashore includes the captain as well.

Every room aboard shows the ship's status line when you look: docked and where,
cleared for a port, or under way with the leg and the time it is due. In free
flight and at an orbital cluster it says only that she is under way. The rooms with
instruments show their readings as well.

While you are aboard, the ship is where you are: the exits of Limbo (`o`, `s`)
and `home` do not take you off it, and nothing you do crosses the hull under
way: your own moves out of the hold refuse until she docks. You leave by the
Airlock, in port.

While aboard, `+ship` also estimates the one-way physical radio lag to an
Exchange endpoint. Queue time and the returning acknowledgement add to that
figure. Orders and acknowledgements in flight keep their original arrival time
even if the ship progresses or the world rate changes. If your passage cannot
be located, traffic waits; the instruments report that the lag is unavailable.
OOC channels remain immediate.

## The hold

`+ship/hold` shows the hold good by good, in tonnes and cubic meters. The cargo
hold has **two limits**, a mass rating in tonnes and a packed volume in cubic
meters, and a load can meet either one first: dense goods weigh it out, bulky
goods cube it out. The reaction-mass tank and the stores locker are apart from
the cargo hold, each with its own limit; reaction mass goes only in the tank and
provisions only in the locker, and no cargo goes in either. When you buy, the
port routes each good to its place and refuses a quantity that will not fit,
before anything is charged.

## Planning and leaving

  +ship/plan [<port>]     a dry run of the passage: the hold's room by mass and
                          by volume, the payload, the burn of reaction mass,
                          the stores in crew-days and the passage time. With no
                          port it plans every port this berth clears for. It
                          says what each place is, and writes nothing.
  +ship/undock <port>     from aboard, docked: file the passage and take her
                          out now
  +ship/lift <port>       the same as +ship/undock: the word for lifting off a
                          pad (or out of a berth)

The burn is reaction mass. A Dray flips and burns: it accelerates to the
midpoint, turns, and decelerates, so a leg takes twice the square root of its
distance over the ship's acceleration, and the burn is what the rocket equation
charges for the speed it reaches — a farther port costs more time **and** more
reaction mass, a heavier hull accelerates less, and the sky moves, so the same
port is cheap one month and dear another. Every tonne aboard — cargo, the tank
itself, the stores — counts; the stores are crew-days for the souls aboard.
`+ship/plan` reads it all: plan it, do not assume it.

A departure keeps 1 t of reaction mass aboard for maneuvers, beside the burn:
the burn takes the tank down to it and no further. It is what she slows down with
when customs or an interdictor stops her. What you do not use is still aboard when
she arrives, and counts for the next departure. Only a place that sells no reaction
mass, as a pad or Isidis, does not ask for it: a ship takes off there with the burn
of her trip and nothing more.

  +ship/plan <port> throttle=<permille>   fly slower and cheaper: 500 is half
                                          thrust, 41 % longer, 29 % less burn
                                          (250 to 1000)
  +ship/plan <port> policy=cheapest       keep the listed route that burns least
                                          rather than the fastest
  +ship/plan <port> via=<place>           a route that calls at that place
                                          (Kirkwood Depot, for one)

A bare departure is there as soon as she can be: with the fuel aboard, under
thrust all the way. While you still have to buy fuel, the soonest flight is the one
on the least fuel that is as soon to a minute, since more fuel is only weight. So she
may coast for a while. For a mining site it is thrust all the way. Name an hour and
she burns, shuts the drive off, coasts and brakes, on the least fuel that is there
by then:

  +ship/plan <port> arrive=+8h            there 8 hours after she leaves (+Nh or
                                          +Nm, up to 24 hours)
  +ship/plan <port> arrive=07:10          there at the next 07:10, in UTC
  +ship/plan <port> fuel=30               the soonest arrival that burns 30 t at
                                          most

`arrive=` and `fuel=` go with `throttle=` and `via=`, not with `policy=`. Two
hours more often save half the fuel: the Later: line of a bare plan says what
some later arrivals burn. A longer passage takes more stores. A short hop on one
body has one time.

`+ship/undock` takes the same words. A clock hour that is more than 12 hours off, as
one that has just passed and is read as tomorrow's, is asked about once more: the
answer says how long it is, and the same line with `go` at the end leaves.
`+ship/plan` ends with a window line when the sky moves: the best departure in the
next thirty IC days against today's.

When the tank or the locker is short, `+ship/plan` prints one more line after the
stores, beginning Arrival:. It names the `fuel=` that fits what is aboard, and
when she is there on it, or it says how much she needs at least. So a captain with
no money for fuel can still leave, and is there later. When `+ship/undock` refuses
for a short tank or locker, it ends with this line too.

The plan is for the weight that she leaves with: the fuel and the stores that you
still have to buy are counted in the time and in the burn. The line of the burn says
how much fuel is short, and a refusal of `+ship/undock` says what to buy. That much is
enough. Where she cannot hold it, the refusal says how much she takes at most. A clock
hour comes nearer while you buy, so it can take a tonne more by then.

The line is advice and changes nothing: pass `fuel=` or `arrive=` yourself. A
sailing plan's departure that names neither waits and says only what it is short
of; `+ship/plan` has the line under that order. To send her on what is aboard, put
a new departure in its place, in this order, so that no later order runs at this
port (`help orders`):

  +ship/order depart <port> fuel=<tonnes>         filed last on the plan
  +ship/order move <new>=<place>                  to the place, counted from 1, of
                                                  the departure that waits
  +ship/order del <old>                           strikes the one that waits

  +chart                  the sky now from the port where your ship is docked, or
                          else from the port you stand at: every body's
                          distance, longitude and latitude, the light lag, and
                          each port's passage now (at your ship's load, with a
                          full hold, and the direct chord beside the listed
                          route)
  +chart <port>           the window: that passage, with a full hold, planned
                          on every IC day of the next year — the fastest, the
                          cheapest, the worst
  +chart/body <body>      one body and the elements it moves on
  +chart/ground [<body>]  the Registry's survey of a body: its sites by letter,
                          each with the survey's words, its tenure, the passage
                          now and your own best reading (`help mining`)
  +chart/ground map [<body>] [<family>]
                          the survey as a map: the body flat, 56 by 28, one
                          family's wash, the port and the sites by letter
  +chart/map              the sky as a flat map: the Sun, every orbit, the bodies
                          by letter, the listed routes dotted, you at @ — what the
                          TUI's chart screen (Alt+c) and the web's chart tab draw

The charts weigh your own ship while she is docked, with what is aboard, and with
the fuel and the stores that the passage takes when they are not aboard yet. A full
hold is all the cargo that a hull of her kind takes, one soul, and the fuel for that
passage. Without a ship of yours docked, everything is for a Dray with a full hold.
Where a full tank is not enough for the soonest arrival, the chart shows the soonest
one on a full tank: she coasts on the way.

`+ship/undock` files a clearance: the port checks the plan, the tank and the
locker, and on its next tick the burn is committed and the ship launches. If the
plan cannot go — the tank short of the burn and the 1 t for maneuvers, the locker
short of the stores, the hold over its limits, goods you bought not yet aboard —
it says why and nothing is burned. A clearance that cannot launch is held, you are told, and staff are
told; staff can stand it down, and nothing burned is returned. To leave at a
later hour, or while you are off watch, file a sailing plan (`help orders`).
The buttons of the clients ask for a second press before she leaves. A line that
you type goes out at once.

Docking is automatic: the ship arrives at the far port's berth gallery when it
is due, and every room aboard hears it. Under way, `+travel/status` aboard says
where the ship has got to. It and `+ship` say what she does now: burning, coasting
with the drive off and when she brakes, or braking.

## Settling at a site

A mining site is a Registry pad on open ground: six a short hop from the
Freeport on Ceres, and Rheasilvia Commons a passage away on Vesta (`help
travel`). A ship bound for one does not dock; it settles onto the pad, and
`+ship` and every room aboard read "settled on the pad". A hull that cannot lift
1.2 times its weight on a body cannot land there, so no Dray lands on Luna, Mars
or Titan, and a hop is never free: lifting off a pad burns at least a tonne.

Nothing sells reaction mass or provisions on a pad, so a departure for a site
holds back the leg home: `+ship/undock` (and a sailing plan's departure) refuses
unless the tank and the locker cover the passage out and the worst passage home
in the next thirty IC days, with the 1 t for maneuvers once for both, and `+ship/plan` prints that leg home with the
throttle it is held at — the least that lifts her. For a hull whose hold takes
ore it prints a second leg home, with the hold full of ore: the departure does
not hold that one back, but it is what to bunker for if you mean to come home
full (from Rheasilvia a full Dray-P burns twelve tonnes more on the way home).
For a site the line that says what fits begins Throttle: and
counts that leg home too: it names the highest throttle from the site's landing
floor at which the passage out and the leg home together fit the tank, or, when
none does today, the first day in the next IC year (the 365 days `+chart
<port>` scans) on which the floor does (Rheasilvia fits only throttled, and
only in its season); a refused
`+ship/undock` for a site ends with the same line, and the sailing plan
`+ship/plan` reads from the queue names a closed or short site's refusal as the
departure would. On a pad the Arrival: line
reads the tank and the locker as they stand, since nothing can be bought there. On the pad the stores line counts down: one
crew-day a soul for each IC day, charged when she lifts, and never below the
stores for the leg home; once it reaches them the crew are on short rations.
Nobody steps out onto a pad: the lock stays sealed until she docks. The crew
works the rigs from aboard (`+tv/1 scan go`, `help mining`), and
`+ship/lift <port>` takes her home. Aboard, the line of her landing says whether a
rig is in the bay: without one there is nothing to work at a site.

## The Dray-P and Occator's rigs

`+coop/refit prospector` turns a chartered or owned Dray into a Dray-P
(`help coop`): a two-slot vehicle bay aft of the hold, a stern ramp, and a hold
of 86 t and 103.2 m³ that takes bulk and ore. Her rail, tank, locker and drive
are a Dray's, and a Dray-P with two empty rigs plans exactly as a Dray carrying
the same weight.

Occator Water & Propellant leases terrain vehicles into the bay. At Occator's
counter in the Exchange Hall at Ceres Freeport, with your Dray-P docked,
`+tv/lease` shows the terms and signs nothing; `+tv/lease go` signs them:
1400.00cr for a term of 168 IC days, paid now, and a 5000.00cr deposit held on
your account while the rig is aboard. The rig rolls up the ramp into the lowest free
slot; `+tv/2/lease go` names slot 2. Two leases are two rigs. A lease needs a
prospecting license (`+license/buy`; `help coop`), in force or in its grace.
After buyout, the same terms apply to the current title holder.

`+tv` reads each slot anywhere: the rig, how long its lease has left and what
its hopper holds; `+tv/1` reads rig 1 alone. A term that runs out is re-debited
at your next `+tv/lease` act, even one your lapsed license refuses; if your
account cannot pay it, Occator keeps the deposit and the rig must go back.

`+tv/1 lease return go` at the same counter hands rig 1 back: the rig must be in the
bay and its hopper empty, and your deposit is released, less the repair of any
damage (`help field`). Without go it says what would happen. Ore leaves a hopper
only by the rig's own unload into the hold or a dump onto the spoil; a hopper never
sells.

A leased rig that lies on a site as a casualty or a wreck for 28 IC days is written
off without you: the lease ends, Occator keeps the deposit, and the cost of fetching
the rig is charged to you as a debt (`+debts`). A wrecked rig you leave in your own
bay is written off after the same 28 IC days. Anyone may tow a written-off rig, but
loading it hands it back to Occator, and no salvage claim can be filed on it.

With your Dray-P settled on a site's pad and you aboard, you work the rigs from
the bridge. `+tv/1 launch` says what sending rig 1 down the stern ramp would do
and commits nothing; `+tv/1 launch go` sends it: 300 IC s later it stands on the
ground at the foot of the ramp. `+tv/1 recover` brings it back up when it stands
beside the ramp, on the ramp's own cell or the next (300 IC s); a rig further off
drives to the ramp first, in the same act. A rig that comes home with ore in its
hopper then unloads it into the hold on its own (600 IC s); `+tv/1 unload go` does
the same by hand, for a rig in the bay. `+tv/1 dump go` empties its hopper onto the
site's spoil heap, for good. Without a number, `+tv/launch` addresses the rig you
named last, or your only rig. `+tv` shows where each rig is, its charge and any
act it is in the middle of. The Dray-P lifts only with every rig in her bay,
none working a fill plan, and every hopper empty: `+ship/lift`, `+ship/plan` and
a queued depart all say which rig holds her (`+tv/1 plan clear` ends a plan), and
on a site's pad name the unload and the dump; at a port, where neither works, only
staff can empty a hopper. Scanning, sounding and the rest of the mining loop are in
`help mining`.

## The box

Every hull keeps a black box: one line when it leaves a hangar for a trip and one
when it comes in, with the mind sealed for the trip, its class, whether it ran
under the governor, the state of its license and the first eight characters of
its seal. `+hull/box #<hull>` reads the last eight lines, oldest first;
`+hull/box #<hull> 20` reads the last twenty (thirty-two at most). When older
lines are sealed away, the last line says how many. You can read the box of a
hull whose title you hold, or the lines since your lease began on a hull you
lease; staff read any. A hull you cannot read answers that it has no box you can
read.

## A mind sealed aboard

A ship that carries a core can carry a mind of yours. A Dray as she is built
carries none: her drive ROM flies a filed plan and decides nothing.

  +ship/mind                          what is sealed aboard
  +ship/mind filed:<license> [go]     seal a filed mind you hold a license to
  +ship/mind filed:<license> org=<organization> [go]
                                      one an organization you act for holds
  +ship/mind off [go]                 unseal it

Seal it at your berth in a port, before you undock. The Registry admits the
claim over her as she lies there, and the mind is sealed at the class her core
gives it. It holds a seat of its license until she next docks at a port, where
the claim closes; to fly it again, seal it again. An unfiled draft is refused:
only a filed mind is sealed aboard a ship. She must be titled to you, leased or
chartered to you, or titled to an organization you act for.

While a mind is sealed aboard, or its claim is on its way, she is held as she is:
the workshop still quotes (`+bay`) but does no work on her, and she cannot be
refitted, listed or sold. Unseal it first, at her berth, with `+ship/mind off go`.
Only the character who sealed it can. Authors find her helm calls in `help
mindcraft-reference`.

The mind flies her only while her crew has no link. If you lose yours, then
after five minutes it has her helm and her sensors in place of the house
default, and it is held to the same limits: it never fires, it burns only to
heave to for a ship that stops her, and outside an encounter it may take her
to port or hold her where she is, but not from a mining belt or a body, where
she waits (below). It may lock a contact, which the house
default may not. Come back and the helm is yours at once.

If her core is changed, or she is no longer yours to fly it on, the mind
stands down and its claim is closed.

## Her posture

A ship holds a posture, as every unit does: the standing word a mind reads when
her crew has no link (`help field`, *Postures*). It is the same record and the
same three words.

  +ship/posture                       the posture she holds
  +ship/posture return|guard|hold     set it, from aboard her

Set it from aboard her before you leave her: no relay carries an order to a
ship. It is refused from an OOC room. `+ship` shows it when it is not RETURN.

- **RETURN**, the default. Five minutes after her last crew link drops (at once
  if you QUIT away from port) a mind makes for the port she filed for, if she is
  adrift in free flight. On her way to a mining belt or a body, or at one, she
  waits there instead (below). In an
  encounter she heaves to for a ship that stops her, and she returns fire on a
  ship that has fired on her and on no other. Answering does not end her
  return: she is on her way again when the encounter lets her go.
- **HOLD**. She stays. Adrift she holds where she is and makes
  for no port. In an encounter she heaves to, submits to customs and returns
  fire as on RETURN.
- **GUARD**. As HOLD, and she also returns fire on a ship that has fired on
  another ship of yours in the same encounter. A ship with nothing to fire
  flies GUARD as HOLD; one whose drive is destroyed flies it as RETURN. The
  word you set is kept.

Under every posture a ship that is flying to a mining belt or to a body such as
Europa flies on when her crew is gone, and waits there; one that is there already
stays. She is held in place and burns nothing, for as long as it takes, and no mind
takes her away. At a body she is held with her crew aboard too. An idle visit to a
belt ends after 7 game days (7 real hours) with one of her crew linked, counted from
when the first of them is back, and then she is held at the body near the belt.
There is one exception: a ship that burned by hand at a body is no longer held. She
drifts, and the word above says what the mind does with her, until `+helm/autopilot`
takes her to a place again.

Under every posture she never fires first, never fires on a ship that is only
marked hostile, and never fires on the customs or picket ship she has hove to
for. She does not mine or trade. A ship on a filed passage keeps it: if an
encounter opens on her way she flies her posture inside it, and she is on her
passage again when it lets her go.

If you have sealed a mind of your own aboard (above), it keeps her helm and
her sensors under every posture and has no fire channel. The house default
returns fire for her beside it, under the same rules: it fires her mounts and
nothing else, and her lock stays the one your mind set.

On the ground she is your carrier, and on her pad she stays whatever her
posture (`help field`).

To lift with a rig or a detachment unit still out on the ground, name it with
`leave=` on a live `+ship/lift` or `+ship/undock` (`help field`).

See also: `help orders`, `help ports`, `help travel-places`, `help trade`,
`help coop`, `help mining`, `help field`.
