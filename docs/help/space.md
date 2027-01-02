# Space Flight, Tactical Combat, and Asteroid Mining

While aboard a carrier hull, bridge crew operate the vessel through three station-gated command families:

- **`+helm`** — bridge stations, standing orders, attitude, propulsion, flight guidance, docking, and towing.
- **`+tac`** — passive and active infrared sensors, fire-control locks, the space ordnance triad, and point defense.
- **`+mine`** — zero-G orbital cluster prospecting, Freeport Registry claims, mining lasers, and collector drones.

All three commands require you to be physically aboard a carrier hull and seated at a bridge station (`command`, `helm`, `tactical`, `ew`, `engineering`, or `flight_ops`) that grants the corresponding control channel (`movement`, `sensors`, `fire`, `damage_control`, or `flight_ops`; a captain or crew member at `command` controls all five). On the graphical terminal and web client, press `v` on the chart screen to cycle between the bridge holotank (`space.holotank`), the pilot canopy (`space.cockpit`), and the docking approach view (`space.docking`).

---

## Bridge Stations and Flight Controls (`+helm`)

Assign or claim a bridge station before issuing flight or tactical orders:

```text
+helm/status
+helm/station <seat>[=<crew>]
```

- `+helm/status` (or bare `+helm`) shows bridge station assignments, standing orders, attitude, velocity, propellant reserves, and active bubble or free-flight state.
- `+helm/station <seat>[=<crew>]` assigns an aboard crew member (or yourself when `=<crew>` is omitted) to a bridge station (`command|helm|tactical|ew|engineering|flight_ops`), or `off` to vacate.

### Attitude, Thrust, and Flight Guidance

 Commands on the `movement` channel update the ship's continuous standing orders and maneuver state:

```text
+helm/heading <yaw_deg>[,<pitch_deg>]
+helm/roll <roll_deg>
+helm/thrust <permille>[,<way>|,<x>,<y>,<z>] [force]
+helm/burn <accel>,<way> [<s_ic>] [force]
+helm/burn <ax>,<ay>,<az> [<s_ic>] [force]
+helm/guidance <attitude_deg|mode>
+helm/decouple [go]
+helm/emcon <ghost|passive|standard|combat>
+helm/repair [<radiator|drive|pdc|sensor>]
+helm/coolant
```

- `+helm/heading <yaw_deg>[,<pitch_deg>]` sets nose attitude in degrees (`yaw_deg` `0..360`, optional `pitch_deg` `-90..90`) and writes `StandingOrder::Heading`.
- `+helm/roll <roll_deg>` sets bank angle in degrees (`-180..180`) to rotate fresh armor facets toward incoming fire.
- A way is `ahead`, `astern`, `port`, `starboard`, `up` or `down`, and it is always relative to the ship: `ahead` is where her nose points, and her sides and her top turn when she turns or rolls. In free flight the guidance mode points her nose: `prograde`, `retrograde`, `radial_in`, `radial_out`, `normal` and `anti_normal` each give it a course. In any other mode her nose is where your last `+helm/heading` put it. A new `+helm/heading` sets the mode back to `manual`.
- `+helm/thrust <permille>[,<way>|,<x>,<y>,<z>] [force]` sets main-drive throttle in permille (`0..1000`) and writes `StandingOrder::Thrust`. She burns ahead unless you name a way, such as `+helm/thrust 500,astern`. `same` is the way she burns already. Three numbers are a direction along the axes of the map instead. The throttle holds until you change it, along the way that she was turned when you gave the order. In free flight it also ends, and the bridge is told so, when the next burn would go into the return reserve or no port is in reach; it ends when you dock, when the autopilot takes her, when you give a `+helm/burn`, and when nobody of the crew has a link. `force` overrides the return-reserve warning. In free flight that is one burn of 60 IC seconds and does not hold.
- `+helm/burn <accel>,<way> [<s_ic>] [force]` executes a timed reaction-mass burn in free flight, such as `+helm/burn 5,port 10`: `<accel>` is `1..100` m/s². Here `<way>` can also be `brake`, such as `+helm/burn 5,brake 10`: it burns against her course, wherever her nose points. `+helm/burn <ax>,<ay>,<az> [<s_ic>] [force]` is the same burn along the axes of the map (`-100..100` per axis). A burn asked above the drive's rating for the ship's mass flies at that rating, which is under 1 m/s² for a laden Dray, and a derelict on your tow line counts as mass. It lasts `<s_ic>` IC seconds (`1..86400`, default `60`) and spends `stow.propellant`. Pass `force` to burn into the return reserve.
- `+helm/guidance <attitude_deg|mode>` sets a guidance yaw (`0..359`) or flight-computer mode (`manual`, `prograde`, `retrograde`, `radial_in`, `radial_out`, `normal`, `anti_normal`, `intercept`, `match`). In free flight, after `+helm/decouple`, it takes every mode.
- In an encounter `+helm/guidance intercept` and `+helm/guidance match` steer the ship against the contact that your crew have locked (`+tac/lock`). `intercept` flies her to it and stops about 250 m from it. `match` takes off her speed against it, and keeps it off while the contact burns. A difference of 5 m/s or less is left alone. Your nose stays where you put it, so `+helm/roll` and the guns are yours.
- The ship never burns into her return reserve under guidance, and `intercept` gains no more speed than she can still brake from. It is refused when she cannot fly to the contact, stop there and keep her reserve, as when the contact opens faster than her spare Δv allows. Guidance ends when the lock is lost, when the reserve is reached, when the contact gets out of reach in that way, when the ship is disabled, or when you steer her yourself with `+helm/heading`, `+helm/thrust`, `+helm/approach`, `+helm/dock` or `+helm/guidance manual`. The bridge hears one line that says why, and the drive is cut unless your own order is a burn. While nobody of the crew has a link she coasts, and the order goes on when one of you is back. It ends if the backup mind takes the helm first. It goes on after a restart of the server.
- The cockpits show which one is active, and offer each button when the server would take the order from you now. When it would not, they give the reason.
- `+helm/decouple` decouples the ship from a corridor transit leg into 3D heliocentric free flight. The fuel of the passage that she has not flown yet is credited to her next `+helm/autopilot`, and the answer and `+helm/status` say how much. When that, the tank and the locker take her to no port she would drift, so it says what is short and asks first: `+helm/decouple go` does it all the same.
- `+helm/emcon <ghost|passive|standard|combat>` sets emissions posture (`silent`, `nominal`, and `full` are accepted aliases) and writes `StandingOrder::Posture`.
- `+helm/repair [<radiator|drive|pdc|sensor>]` patches a damaged system in a fight. A patch takes 30 real seconds. Damage control works on one system at a time, in the order you ask, and a new hit on a system stops the work there. With no name it takes the first damaged system that has no patch in hand. Ask again to see the seconds left. A patch holds until the fight ends, unless a new hit damages that system again. It mends nothing for good: when the fight ends the damage is back on her record, and a bay repairs it and bills it. `+bay <ship>` shows each one with its price: `mend pdc`, `mend sensor`, and `mend power` for the drive and the radiator. `+bay/order <ship>=mend` orders them all. A mind that flies the ship while no crew has a link asks for the same patches by itself. The command needs a station with the `damage_control` channel (`engineering` or `command`), and a ship that is not disabled.
- The cockpits show what the ship is doing, your own station, the guidance mode, where she flies by herself, and the derelict on her tow line. A passenger sees neither the guidance mode nor the autopilot.
- The cockpits list every damaged system, in a fight or out of one, with the seconds left on a patch. They offer repair, coolant and a decoy only in a fight, and show the heat of mining as its own bloom figure, which coolant does not lower.
- `+helm/coolant` vents coolant in a fight: it spends 250 kg of reaction mass and takes 450 permille off your heat. It needs the `damage_control` or the `movement` channel.

### Navigation, Customs Pickets, Docking, and Towing

```text
+helm/autopilot <port|cluster_id>
+helm/approach <rock|derelict>
+helm/resume
+helm/match <rock>
+helm/submit
+helm/run
+helm/dock [<port|derelict> | tape <session_id> <rle> | abort]
+helm/tow [<derelict_id> | release]
```

- `+helm/autopilot <port|cluster_id>` plans and flies a passage from live `(pos, vel)` to an open port, an orbital asteroid cluster (`ceres_halo`, `kirkwood_gap_3_1`, `pallas_inclined_belt`, `saturn_b_ring_edge`), or an outer-system body (`ceres`, `jupiter`, `saturn`, `titan`, `enceladus`, `uranus`, `neptune`, `triton`). A button for it asks for a second press, because it takes the fuel and the stores at once.
- `+helm/approach <rock|derelict>` executes a braking approach toward asteroid pocket `A`, `B`, or `C`, or toward a disabled derelict in the current bubble. It is refused, and burns nothing, for the rock you are already matched to, unless you stand within 250 m of it: then it takes you back out to 600 m.
- **After a won encounter** the voyage waits 30 real seconds (12 minutes of the game) when your sensors hold a disabled ship, whoever disabled it, so that you can choose what to do about it. Each ship waits on its own, also while nobody is at the controls, and a restart of the server takes at most two seconds off the wait. Where no disabled ship is in sight the voyage goes on at once. A new fight ends the wait, and there is another one after it. So does a docking, and when it ends without a clamp, or you let the disabled ship out of the collar with no tow line on it, the wait begins anew.
- `+helm/approach derelict` flies to your lock when that is a disabled ship, else to the nearest one in sight; `+helm/dock derelict` means the same ship. Name another by its id, its number or its callsign. The order holds the voyage for 60 real seconds, and each press counts them anew. Each press also spends 12 m/s of reaction mass, out of your return reserve too, and the way there takes more. An order of thrust ends the flight, `+helm/thrust 0` too, and so does a hostile ship or its fire that your sensors hold: order the approach again when the fight is over; what is left of the 60 seconds runs on.
- `+helm/resume` goes on with the voyage now: it ends the wait, and an approach with its 60 seconds. It is refused while a docking session is open and while a disabled ship is in the collar with no tow line on it. A tow line ends the wait as well. The cockpit of each client counts the seconds down. The web and the 3D client have a button for the order, `Go on`, and the full-screen TUI has it in its palette.
- `+helm/match <rock>` locks an RCS velocity match (`|Δv| < 5 m/s` within `2,000 m`) with rock `A`, `B`, or `C`.
- From a berth, `+ship/undock` sails for a cluster or an outer body as it does for a port; `+helm/autopilot` is for a ship already in flight. If the tank cannot cover the burn at full thrust, she is planned at a quarter of her thrust (250 permille), and for an outer body, or from a berth, at 180 permille if that still does not fit: a longer passage that takes more provisions. `+ship/plan` does not plan these passages and nothing is held back for the way home, so carry the reaction mass and the provisions for both ways.
- `+helm/submit` heaves to and submits the hull's cargo manifest to a customs picket inspection; `+helm/run` refuses inspection and runs the picket.
- You owe the stop at Kirkwood when you left port by way of it (`via=kirkwood`), also after you leave your route and go back onto it. You owe it too when you leave Ceres and then make for Voltaire Anchorage or Isidis Concession in free flight, where no free lane leads from Ceres. A trip that left Ceres for Stickney on the direct lane owes none.
- The picket at Kirkwood looks for one thing: strategic ore carried without a prospecting license and a live claim on a strategic rock (`help law`). Ore you mined from a cluster needs a claim on each rock you took it from. You must be under 10 m/s against the corvette to submit. The fine is 500 cr a tonne, at least 1,000 cr, and you keep the ore. If your account cannot cover the fine, all of that ore is taken instead, ore you carry for a haul included. Going more than 35 km from the corvette uncleared counts as a run, as `+helm/run` does: the corvette turns hostile, and the run costs you 10 points of standing with the Republic if it held the Kirkwood approach when you filed the passage (`+territory`), and with the Freeport if it did not. From neutral, one run is enough for the Freeport to refuse your strategic ore at Ceres and bar your account from a prospecting license (`help law`).
- Customs answers in two steps. `+helm/submit` tells you what the corvette found; the ruling itself (clearance, a fine, or the unlicensed ore taken from your hold) follows a moment later, once it is on record, and you are not cleared until it does. `+helm/run` is logged the same way, and the corvette turns on you when the run is on record. While a ruling is on its way, a second `+helm/submit` or `+helm/run` is refused. If a ruling cannot be recorded you are told, nothing is settled, and you may submit again. If a fine cannot be collected you are not cleared; submit again.
- The web and Unity cockpits show a customs banner for as long as the picket holds you, also when you connect after the hail. Submit and Run stay locked while customs is recording your last order.
- An interdictor at a waypoint hails first. Bring your speed against it under 10 m/s and it stands you down: the fight between you and it is over, whoever fired, and you are free to go. While your velocity is changing against your drift past it, it holds its fire and its drive and lets you heave to; hold your course, or speed up, and it closes and fires. It stands hulls down one at a time: a ship that heaves to beside you does not clear you, and you do not clear her. It stands a hull down once. Fire on it afterwards and you are hostile again, and heaving to will not clear you a second time.
- `+helm/dock [<port|derelict> | tape <session_id> <rle> | abort]` initiates a 60 fps 6-DOF docking approach (`space.docking`) against an open port at leg end or a disabled derelict within `500 m`, submits a recorded `<rle>` input tape for `<session_id>`, or aborts an open docking session. The approach opens at no more than 15 m/s of relative speed.
- The clamp takes hold when all of these are true at once: no more than 500 mm from the collar; no more than 250 mm off its line each way, sliding at no more than 300 mm/s; nose within 2 degrees and roll within 3, turning at no more than half a degree a second; and closing at 100 to 800 mm/s. Reach the collar with any of these wrong and she bounces: the attempt ends and her front armor loses 15 points, and 1 more for each full 50 mm/s above 800. You have 60 real seconds; after that the approach breaks off and you may start again. Her thrusters burn a little reaction mass whether or not she clamps.
- `+helm/tow [<derelict_id>]` attaches a salvage tow line to a derelict after a verified hard-dock clamp, and files your salvage claim on her when someone answers for her title. Without an id it takes the derelict in your collar; with any other id it refuses. The line takes a derelict of at most twice your own ship's dry mass. A clamp with no tow line lets go after a minute.
- `+helm/tow release` lets the derelict go. If she has not been brought into a port, your custody of her ends and the salvage claim on her is withdrawn; a claim is only ever awarded on a derelict a port has.
- An open docking session cuts your own main drive and leaves you coasting; every other ship in the bubble keeps flying. `+helm/dock` is refused while a hostile contact is operational in the bubble, whether or not your sensors hold it.
- A passage's reaction mass and provisions are drawn from the hold when it is engaged. Days of provisions that an earlier flight paid for and that you have not lived on yet count for the next one: the locker gives only what is missing, and the answer says how much. Time adrift uses them up too. `+helm/autopilot` is refused while an earlier action of the captain's is still committing; type it again. If the draw cannot be made, the drive is cut and the ship drifts where she is.
- If every crew member aboard loses their link, the drive is cut for a five-minute grace (an autopilot flies on); point defense stays on AUTO. Crew are whoever holds a bridge station and the captain; a passenger's link does not count either way. The five minutes run from the last of the crew to drop. Past it a backup mind has the helm until one of you is back or the ship has docked. A ship on her way to a cluster or a body flies on and waits there, and one that is at either stays: she is held in place without burning anything, and her visit to the cluster does not end, until one of you is back. At a body she is held with you aboard too, until you burn by hand: after that she drifts. A ship that burned by hand there, and any other ship in free flight, it takes to the port she filed for (the port she left, if she filed for none), paid from her tank and locker like any passage; if she cannot afford that it takes the nearest open port she can; if she can afford none it holds where she is and waits for a tow. Stopped by a customs picket, it heaves to and submits her to inspection, and you pay the fine or lose the ore as if you had typed `+helm/submit`. Stopped by an interdictor, it heaves to and is stood down. It never fires first, and returns fire only as her posture says (`help ships`); it does not mine or trade. The moment your link is back the helm is yours, and any burn the mind had ordered is cut. Quitting while in space hands her to the backup mind at once.

---

## Tactical Sensors and Combat (`+tac`)

Tactical commands require a bridge station with the `sensors` channel (`+tac/status`, `+tac/scan`, `+tac/lock`) or the `fire` channel (`+tac/beam`, `+tac/torp`, `+tac/railgun`, `+tac/pdc`). `+tac/decoy` takes either, and `+tac/hail` works from any station.

### Sensors and Target Locks

Vacuum detection resolves through light-lagged infrared propagation, comparing target thermal signature, drive plume bloom, and emissions posture against inverse-square range and observer sensor aperture. Undetected contacts do not appear on scans or bridge displays and cannot be locked.

```text
+tac/status
+tac/scan
+tac/lock <contact|off>
```

- `+tac/status` (or bare `+tac`) shows your lock, point-defense mode and heat, then one row a mount and a row for the lock (see "Reading your mounts" below), and last the decoys left.
- `+tac/scan` runs a passive/active infrared sensor pass with light-lag across the active space bubble.
- `+tac/lock <contact|off>` acquires or clears a fire-control lock on a detected contact.
- `+tac/hail <contact|port>[=<message>]` sends a radio hail from any bridge station. In a bubble it goes to a contact on your scope; from free flight or a cluster it goes to an open port. The range is measured, and a hail to a distant port arrives after the light has crossed (minutes between Ceres and Mars). At most four of your hails are in flight at once.

### Space Ordnance Triad and Point Defense

Space engagements combine three offensive mount classes with distinct flight profiles and counterplay:

```text
+tac/beam [<contact>]
+tac/torp [<contact>[=<count>]]
+tac/railgun [<contact>]
+tac/pdc <auto|manual|point|offense>
+tac/pdc <laser>=<point|offense>
+tac/decoy
```

- `+tac/beam [<contact>]` fires your lasers in offense at a detected hostile contact. Its effective reach is `25 km`: inside it a pulse does at least half its close-range damage, and past it less and less. A pulse still lands out to the laser's full reach (`150 km` on a turret, `100 km` on the customs corvette's heavier laser), but there it is a token, a point or two: enough to answer fire, not to hurt a hull. Lasers are for drones and soft targets; the torpedoes and the spinal gun hurt a hull. A laser in offense cycles in `5 s`, and each pulse builds hull heat.
- `+tac/torp [<contact>[=<count>]]` launches a torpedo salvo (default `1`) at a detected hostile contact (`10–500 km` envelope, accelerating under 3D proportional navigation before ballistic coast).
- `+tac/railgun [<contact>]` fires spinal or turret railguns at a detected hostile contact along a world-frame lead solution (`10–250 km` envelope; countered by lateral jinking thrust during time-of-flight).
- `+tac/pdc <auto|manual|point|offense>` configures point-defense autocannons or dual-mode laser mounts to intercept incoming torpedoes automatically, stand in manual/point mode, or switch dual-mode mounts to offensive fire. Each laser says whether it switched: one her fit does not allow in that mode stays as it was.
- `+tac/pdc <laser>=<point|offense>` switches one laser by its id, so one can stand in point defense while another fires.
- `+tac/decoy` launches a decoy that draws incoming torpedoes for 15 seconds. It works only in a fight, and one decoy is up at a time: a second launch is refused, says how long the first still lasts, and spends nothing. You carry a few canisters: the reply says how many are left, and a used one stays used until a workshop loads more.
- A salvo or a round the ship refuses (cycling, an empty magazine, too hot, a lock past reach) says so and why; nothing left the mount.
- A line that starts with the word COMBAT in brackets tells everybody aboard what your ship and her sensors made of a shot: a launch, a hit, a torpedo that was stopped, a ship that is disabled. You read which section of your own ship was hit. Of another ship you read only that she was hit, and only while your sensors hold her. A ship that runs dark is not named, and nobody sees a railgun round come.

When fire disables a hull's drive or structure, the vessel remains in place as an open-epoch derelict with its flight recorder and cargo intact for salvage and towing.

### Reading your mounts

Space has no chance roll. A mount that reads `ready` fires when you tell it to, and an offense laser that fires lands, with less damage the farther off its mark is. Torpedoes and the spinal gun's round fly to their mark, and a hull that burns while they fly can be elsewhere when they arrive. So the rows show facts, not odds. `+tac/status`, the pilot canopy's lower-left panel and the terminal client's MOUNTS column under the canopy or the holotank show the same rows:

```text
Mount          Kind      Rounds/mode     Ready       At the lock
laser_dorsal   laser     offense         ready       7 a pulse
laser_ventral  laser     defense         in 0.6 s    7 a pulse
torp_bow       tubes     16/16           ready
rail_spinal    spinal    31/32           in 2.4 s    flies 2.2 s
pdc_port       point def 4000 left       ready
Lock raider.7.1 (Belt Raider): 42.0 km, her top band faces you.
```

- **Rounds/mode** shows the rounds left of what your fit stows. A laser keeps no magazine, so it shows its mode: `offense` fires at your lock, and `defense` stops incoming torpedoes inside `45 km` on its own, on its own `4 s` cycle. Switch with `+tac/pdc offense` or `+tac/pdc point`; your fit says which modes each laser may take. A switch never fires early: the new mode's cycle starts when you switch, so a laser switched to defense stops nothing for `4 s`, and one switched to offense waits `5 s`. Switch back to offense within `5 s` of its last offense pulse and it keeps what was left of that cycle instead. Point defense shows the rounds left in its drum; a rotary fires a burst every `0.5 s` at a torpedo in its last `4 km`.
- **Ready** shows `ready`, how long the mount's cycle has to run, or what holds it back: `empty`, `down` (damage has put a rotary out of action), `too hot` (one more shot would take your heat past its ceiling), or `past reach` (your lock lies beyond the mount's reach).
- **At the lock** shows, for a lock your sensors hold within the mount's reach, the damage one laser pulse lands at that range, and how long a spinal round takes to fly there. The longer it flies, the more time she has to burn out of its path.
- **The lock row** shows how far off your lock is, and which of her five hull bands faces you: `front`, `left`, `right`, `rear` or `top`. That band takes what you land. If your sensors lose her, the row says so.

A ship mind reads the same figures: `space_mount(v, id)` gives one of her mounts, and in a bubble `Contact.aspect` gives the band of five.

### Magazines

Your ship's magazines are hers to keep. The torpedoes, spinal rounds and point-defense rounds she fires stay fired: when the fight ends her magazines hold what she left in them, and they still hold it at the next fight and after a server restart. Her decoy canisters are kept in the same way. A bay repair mends her and does not rearm her. In a fight, `+tac/status` shows what each magazine holds, and its last line says how many decoy canisters are left.

Rearm her docked at a port with a workshop. `+bay <ship>` quotes the rounds each magazine is short and where they come from, and `+bay/order <ship>=rearm` loads them. The torpedoes, spinal rounds, point-defense boxes and decoy canisters come from her hold where it carries them, and what her hold lacks is bought from the workshop's stores at the goods' price. You pay the workshop's labor on top, and the work takes its time on the IC clock. Rounds load in whole units: a point-defense box holds 500 rounds, so a rotary short by fewer than 500 waits until it is short by a whole box. A workshop makes no canisters of its own. The one at Stickney Yards sells all four goods from the yard's stock. The one at Ceres Freeport keeps none, so load them into her hold first: the yard board at Stickney Yards sells them (`+market/buy decoy_canister <count>`), and a works makes them (`+works/quote decoy_canister`). An order that is short of one good is refused as a whole, so order the other work by name: `+bay/order <ship>=armor`, or `+bay/order <ship>=rearm:pdc_dorsal` for one mount.

A patrol is resupplied. The customs corvette and the belt raider you meet on a leg sail with full magazines and decoys every time, whatever an earlier fight cost them.

### The keys of the bridge

At a bridge station the keys do the same on the web, in the 3D client and in the full-screen TUI. Each order key sends the line you could have typed. A letter does the same with Shift.

```text
Space or F1      fire the lasers
T or F2          launch torpedoes
F or F3          fire the railguns
G                fire everything that is ready
R                scan
P                point defense: auto or manual
K                the next emissions posture
W                more thrust, while you fly her by hand
S                less thrust, while you fly her by hand
X                cut the thrust
U                leave the corridor for free flight
O                point the ship along her course
B                point the ship against her course
J                point the ship at your lock
H                match speed with the rock, or in an encounter with your lock or the ship that hails
Y                approach the rock or a locked derelict, or intercept your lock
Tab              lock the next contact
Shift+Tab        lock the previous contact
```

`W` and `S` go through four steps: 0, 350, 700 and 1000 permille. `W` burns ahead, and `S` eases off the burn she makes, whichever way it goes. They give nothing while she flies by
herself, on a passage, under autopilot, on an approach or while guidance steers her against your lock, and nothing beside a rock,
where `H` and `Y` move her.

While customs or an interdictor hails and you have no lock, `H` locks the ship that hails and then matches speed with
it: two orders, and neither goes out when one is refused. With another lock, `H` stays with that one.

When the ship is matched to the rock already, `H` and `Y` say so and send nothing. Nearer than 250 m to
that rock she cannot launch drones, so there `Y` does send the approach: it takes her back out to 600 m.

These change only what you see:

```text
V                the next view
Z                the next zoom of the holotank
=                zoom in
-                zoom out
, or A           turn the holotank left
. or D           turn the holotank right
```

In the docking view the keys fly the ship:

```text
W                slide the ship up
S                slide the ship down
A                slide the ship left
D                slide the ship right
Up               turn her nose up
Down             turn her nose down
Left             turn her nose left
Right            turn her nose right
Q                roll left
E                roll right
R                close faster
F                close slower
X                the dampeners on or off
Backspace        break off the docking
```

`+` opens the command line, as it does everywhere. On the canopy of the web and of the TUI, `,` and `.` turn your look. On the web the order keys work while the Tactical strip is open. A fight opens it.

The rock of `H` and `Y` is the one that the client shows. On the web that is the one you approach, or else the nearest. In the 3D client it is the one you clicked, or else the first. In the TUI the key line names it: it is the nearest, until you choose another with `Tab` or `Shift+Tab`.

A client can have keys of its own beside these. In the TUI `m` sets the torpedoes of a salvo (one, two or four), `_` zooms out as `-` does, `v` goes to the next view while she docks too, `L` copies the log of the fight, `PgUp` and `PgDn` scroll the comms, and `Esc` closes the picture or gets you up from the helm. The other two clients have buttons for the salvo and the log. In the 3D client the window keys work on the bridge too, but for `G`, `O` and `J`, and `?` shows the keys, because `F1` fires.

The fire keys send nothing while your lock is not a hostile, and tell you what it is.

---

## Asteroid Mining (`+mine`)

When your carrier arrives at an orbital resource cluster, use `+mine` to prospect asteroid pockets, stake or contest Freeport Registry claims, and extract ore into `stow.ore`.

```text
+mine/status
+mine/ping [<rock>]
+mine/stake <rock> [<family>]
+mine/contest <rock>
+mine/laser <rock> [<family>]
+mine/drones <rock> [<1..4>] [<family>]
```

- Staking, contesting, `+mine/laser` and `+mine/drones` each need a Registry prospecting license in your name, in force or in its grace (`+license` reads yours). The laser and the drones also need a Dray-P (`+coop/refit prospector`; `help coop`), and a velocity match with the rock first. The Ceres Halo is commons: anyone with the ship and the license may mine it, and nobody can stake it.
- `+mine/status` (or bare `+mine`) shows the active orbital cluster, velocity-matched rock, extraction cycles, and `stow.ore` hold usage.
- `+mine/ping [<rock>]` pings asteroid pockets (`A`, `B`, `C`) for spectral class (`C-type`, `S-type`, `M-type`), ore reserves (`metal_ore`, `ice_ore`, `carbon_ore`, `strategic_ore`), and claim tenure.
- `+mine/stake <rock> [<family>]` stakes a 168-day Freeport Registry claim on an open pinged asteroid block (requires a live Registry prospecting license).
- `+mine/contest <rock>` contests an existing player claim within the 30-day Registry contest window.
- `+mine/laser <rock> [<family>]` starts a timed 60 s mining-laser extraction cycle on rock `A`, `B`, or `C` into the hull's `stow.ore` hold.
- `+mine/drones <rock> [<1..4>] [<family>]` launches up to 4 collector drones (`ExcursionId`) against rock `A`, `B`, or `C`. Each drone flies itself: out to the rock, lifts ore a tonne at a time until its hold of 4 t is full or the rock is worked out, and back to its bay. What it brings into `stow.ore` is what it lifted and carried home, and you are told when it is back aboard. A sortie takes a minute or so. A drone that has not made its bay after four minutes is reeled in empty. While any drone is out the ship holds her station: `+helm/approach`, and `+helm/match` on another rock, are refused until they are back aboard. If you leave the cluster with drones out they are left behind and bring nothing. Launch from at least 250 m off the rock (an approach leaves you at 600 m). While your whole crew is away, drones that are out lift nothing and come home.

---

## Staff: the doctrines the NPC ships fly (`@mind/cast`)

The customs corvette, the raider that lurks beside it, the waypoint interdictor and the collector drones a prospector launches are each flown by a doctrine: a mind written in Rhai. The game's content names each one's doctrine together with its digest, the fingerprint of its exact text. Staff can publish other text and tell an actor to fly it. The verb is for staff with the simulator-admin power, and for Royalty.

```text
@mind/cast
@mind/cast <corvette|raider|interdictor|drone>=<your mind>@<revision>
@mind/cast <corvette|raider|interdictor|drone>=<digest>
@mind/cast <corvette|raider|interdictor|drone>=PACK
```

- `@mind/cast` lists the four actors: the doctrine each flies, its digest, and whether that is the content's own or one staff selected. An actor whose doctrine the server does not hold reads REFUSED, with the digest it is missing.
- To change what an actor does, publish the new text as a mind of your own with the workshop (`@mind/new`, `@mind/paste`, `@mind/save`; see `help mindcraft`). `@mind/save` prints the revision number and its digest. Then select it: `@mind/cast interdictor=<your mind>@<revision>`. Any staff member can select a revision someone else saved by giving its digest in full. A digest selects whatever text the server holds under it, so check it is the doctrine you mean.
- `@mind/cast <actor>=PACK` clears the selection, and the actor goes back to the doctrine the content names.

What to expect:

- **The next encounter flies it; one already under way does not change.** An encounter takes its ships' doctrines when it opens and keeps them until it closes, across a restart as well. Select a doctrine while a carrier is being stopped and that picket finishes as it began; the next carrier to cross meets the new one.
- **A doctrine is never edited in place.** Changed text is new text with a new digest. The old text stays on the server under the old digest, and nothing can be saved over it.
- **The selection is the world's, not the content's.** It survives a restart and a content upgrade. After an upgrade `@mind/cast` shows both the digest you selected and the one the content now names, so you can see whether to keep yours.
- **An actor with no doctrine does not sail.** If the server does not hold the text an actor is to fly, the server says so in its log when it starts, `@mind/cast` shows the refusal, and carriers cross that actor's waypoint without being stopped until staff select a revision the server holds. It does not quietly fly something else. The same goes for a selection the server can no longer read: the actor stays in port until staff select again or clear it.
- **A drone takes its doctrine when it is launched.** `+mine/drones` launches the doctrine selected at that moment, and a drone that is out keeps it until it is back aboard. With no doctrine for the drone, `+mine/drones` launches nothing and says why.
- A revision that does not compile as a mind is refused when you select it. One that compiles and then does nothing useful is selected: the actor will do what the text says, so try a new doctrine on a quiet lane first.

The backup mind that flies a crewless ship home is not in this list.
