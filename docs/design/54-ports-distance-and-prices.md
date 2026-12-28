# 54. Ports, distance and prices — a sky worth reading, proposed

Draft 0.2, 2026-12-28, docs only. Read against `main` at `c8209e6c1` (lane v56, goods v11). It rests on three read-only surveys (the economy as built,
the setting, the player's day), three proposals (the ports, the prices, the captain's tools) and a price simulation. The questions are in §9.

**Draft 0.2, the same day, records the owner's rulings.** The six questions of §9.1 (Q-54-1, -3, -4, -8, -12 and -14) are ruled at option A. The nine of
§9.2 stand as working defaults, open to the owner at any time, except Q-54-9, which waits: Ceres keeps smelting alloy for now, because a new quest
teaches it.

**How to read the figures.** Hours are **real hours** unless a line says otherwise. The live clock runs at 24:1, so one IC day is one real hour. Each
figure is one of four kinds. **Read** comes from a file, with its place. **Calculated** is worked out with a copy of the passage formulas over the
lane's own orbits; the copy gives 109.9 and 102.1 IC hours for two empty flights where the game's chart says 110.0 and 102.1, and no loaded flight was
compared with the server. **Simulated** comes from the price simulation, with rule-following captains in an assumed world. A **guess** is a starting
value to be tuned.

"Today" in a flight figure is the IC date 2355-12-31. A "load" is a full Dray: 100 t or 120 m3, whichever fills first. An **owner** flies that ship and
keeps the whole margin. A **new captain** flies the tour's Dray-P (86 t, 103 m3) and pays the Co-op a quarter of the trading margin until the buyout. If
a figure does not say which, it is an owner's.

## 0. In brief

**The idea.** The six hours from Ceres to Mars are not the fault. The fault is that the game asks for that trip, back and forth, on days when the two
stand on opposite sides of the Sun. A good captain looks at the sky, sees who is close, and trades there while playing. Before logging off, the
captain sends the ship on one long run. The next week the sky has moved, and the answer is a different one.

**What is proposed:**
1. **Flight.** Ships may shut the drive off and coast. The captain names the hour of arrival, and the server works out the fuel. Ceres to Stickney
   today takes 6h00 on 73 t, or 8h00 on 31 t. Ceres to Kirkwood stays at 48 minutes. The drive stays at 1 g. **Nobody is forced to coast.** Full
   burn to Stickney stays possible and costs about 1,700 cr of profit. If far flights should be longer for everyone, choose C in Q-54-1.
2. **Ports.** More of them, each with its own job, and close neighbors first.
3. **Prices.** A small wage for distance that follows the sky and the need.
4. **Tools.** One list that starts from "how long do you have?".
5. **The tour.** It teaches how to pick a run, and names no port.

**A captain's day.** Today's sky, all proposed ports built, calculated:

| When | What | Flight | Net, owner | Net, new captain |
|---|---|---|---|---|
| Night | Ceres to Stickney with ice; she coasts and docks before breakfast | 8.8 h, 26 t | 3,790 | 2,000 |
| Morning | Stickney to Luna with fittings. Mars and Luna are close this week. | 2.1 h, 17 t | 2,240 | 1,160 |
| Midday | Luna to Voltaire with alloys and boards, then a hop of minutes to Stickney | 2.2 h, 20 t | 3,720 | 2,010 |
| Bed | Stickney to Ceres with fittings and alloys | 8.4 h, 25 t | 3,200 | 1,450 |

One real week later Stickney to Luna takes 3.6 hours at best, and 4.1 at the thrifty speed. The captain looks elsewhere.

**The price rule in three sentences.** A port pays what a good costs at the cheapest supplier, plus a wage for hauling it from there. The wage grows a
little with every hour of flight, grows when the port runs short, and shrinks when it is full. When two ports drift together the part for distance
falls almost to nothing, and when they drift apart it returns.

**An example.** Ice costs 100 at Ceres. Stickney pays 172 today, and 144 in 23 days when it is close. Kirkwood, next door, pays 126. About 18 of that 26
is a fixed wage for loading and docking, without which nobody would fly the short hop.

**The ports.** *Canon* is written in the repository; *new* is proposed.

| Port | In one line | From Ceres, soonest | Status |
|---|---|---|---|
| Ceres Freeport | the Belt's water and its paperwork | - | exists |
| Kirkwood Depot | the filling station where wrecks end up | 48 min, always | canon place, no market yet |
| Palermo Gardens | the farm that feeds the Belt | about 35 min, always | new |
| Vesta Landing | the metal mountain with no water | 1h12 to 6h32 | canon place, new port |
| Marcia Drift | the one wet rock near Vesta | near Vesta | new |
| Pallas | the Syndicate's strongroom | 5h30 or more, always | canon in name |
| Olbers Reach | where the Syndicate's workers live | near Pallas | new |
| Juno | the machine shop of the far side | 5h56 today | new |
| Hygiea | ice, carbon and silence | 6h28 today | new |
| Stickney, Phobos | the furnace and the yard | 6h00 today | exists |
| Voltaire, Deimos | the customs gate | by way of Luna | exists |
| Isidis, Mars | the free market nobody agrees about | minutes from Phobos | exists |
| Aitken, Luna | Earth's front door | 5h33 today | exists |
| Venus | a floating city that sells carbon | about 5 h today | canon power, new port |
| Ligeia, Titan | the company town at the end of the line | a very long way | exists |

**What comes first.** The coast, the "arrive at" choice, the runs list, a route from Stickney to Luna with a buyer for fittings there, and a small
market at Kirkwood (§10, units DP.1 to DP.5). With those five that day can be played, at prices set by hand. Vesta comes next, and the price law with
it. On today's ports the new law rewards looking around less than the present one does (1.4 to 1 against 2.1 to 1), so it waits for Vesta.

**The weak spot.** From Ceres the best day hop is always Kirkwood, whatever the sky does. A plan that strings near hops together would also beat every
far haul at night. So a near port must buy only about one load a real day for each captain who plays. After that, the captain has to look further.

**The three questions that weigh most:** how fuel should gate flight (Q-54-1), whether the game may invent small ports that share an orbit with a big
one (Q-54-3), and in which order the ports open (Q-54-4).

## 1. Why

The owner's words, shortened:
- "the problem isn't that ceres and mars are 6 hours apart, that's actually awesome .. any captain with half a brain would realize that trading
  between ceres and mars when they're exact opposite each other wasn't a good idea .. part of the gameplay is figuring out what the right trades are
  based on the current orbital dynamics"
- "the starter quest should teach the player how to identify those trades and be flexible enough to support trading between arbitrary ports"
- "the long term fix isnt to speed the game up, it's to offer more options and tools for the players to evaluate between them"
- "if a port that needs metal is far away from ports that provide it then the price should go up, and vice versa if two ports are right next to each
  other offering what the other needs the premium goes away"
- "the premium for ports being far away doesnt have to be huge because when i'm logging off for 6 hours, i want to identify a trade that's going to
  take 6 hours"
- "we could leave the acceleration times high but make the fuel the gating factor so flying between two local ports you get there at the higher
  acceleration but between longer ports you have to shut the engines off part way and coast"

**The tension to solve.** If a far port pays for the whole distance, every run earns the same by the hour, and the chart stops mattering. If it pays
too little, nobody flies far. The target used here:

| | By the trip | By the hour | Attention |
|---|---|---|---|
| A near run | thin | good | needs you there |
| A long run | richer | poorer | none, so it suits the night |

Two more conditions: the best pair must change from week to week, and no loop may earn forever without a look at the chart.

## 2. What exists

**Flight** (read).
- The Dray and Dray-P fly full thrust to the middle, turn, and brake (`DriveLaw::Flip`, `crates/tacsim/src/definitions/logistics.rs:249`; time in
  `src/port/passage.rs:608`). There is no coast between burns. The only other choice is `throttle=`, from 250 to 1,000 permille.
- They are rated at 1 g with 26,833 km/s exhaust and an 80 t tank (`content/units/dray.json`). Commit `920f4ac14` raised them from **0.05 g**. The
  owner remembers about 0.3 g and nearly 24 hours. The hours are right: 0.05 g gives 24h56 to Stickney today, loaded (calculated).
- Seven times the distance takes only 2.65 times the time. That is why far trips feel close and near trips do not feel near.

**Ports.** Six trade: Ceres, Stickney, Voltaire, Isidis, Aitken and Ligeia. Some routes run one way. There is none from Mars to Luna. Between hops of
a few minutes and flights of 1h40 there is no trade at all. Kirkwood Depot already rides in that gap and has no market.

**Prices** (read, `src/port/price.rs`). A bid carries a premium of at most 50%, set by the flight time against the median of its own season (D-19-14).
Time grows so slowly with distance that the premium reaches only about 5% on Ceres-Stickney (calculated). The emergency bids can never post on this
lane. The premium is read when a bid is posted, and a standing bid often keeps an old one. House prices step 5% an IC week with stock (Q-48-18).

**Money today** (calculated, authored prices plus the premium of the day). Luna to Deimos nets 9,880 cr in 2.15 hours, Ceres to Stickney 7,680 in 6.0,
and Stickney to Ceres 5,770 in 6.0. Four more faults stand out:
- Luna to Titan nets 40,690 in 9.9 hours: the most for the trip, and nearly the most for the hour.
- Luna's alloys have no producer. They end after 52 loads for the whole server.
- Metals bought at Ceres, refined at the public works and sold back to the same Exchange earn about 1,800 cr an hour for each slot, with no flight.
  This was read from the content and not run.
- Tour step 8, 20 t of fittings home, **loses** about 1,700 cr.

**Buyers that fill once and close** (read, lane v56). Four rows have no daily use and no refresh: Ceres's bids for alloys (7,000 t) and fittings (5,400
t), Stickney's for ice (9,600 t, about 113 loads for the whole server) and Luna's larger one for metals (800 t). And no good that Stickney sells can be
sold at Luna for a gain: Luna bids for metals, ice, carbon and strategic ore, and pays 650 for the ore that costs 850 at Stickney.

**What a captain can see.** Every port's best prices are free and at most an hour old. That is good and stays. But:
- The chart panels plan an **empty** hull, which understates a loaded trip by a quarter or more (4h35 against 6h00).
- The chart answers only from where the ship lies.
- The clients mark the biggest gross sale BEST SELL and hide nearer buyers of the same good.
- Nothing answers "I have 40 minutes" or "I log off for eight hours".

**What can be queued.** A sailing plan of 16 orders flies, sells, buys and flies on by itself. The night already works. It is the day that is empty.

## 3. The sky as a calendar

Soonest flight for a full Dray (100 t), with tonnes of fuel. Today's drive, calculated, with the detour around the Sun. A Dray's tank holds 80 t.

| Pair | Now | +1 week | +2 | +3 | +4 | +6 | +8 | +12 |
|---|---|---|---|---|---|---|---|---|
| Ceres-Kirkwood | 0h48, 11 | the same | the same | the same | the same | the same | the same | the same |
| Ceres-Vesta | 2h48, 36 | **2h20, 30** | 2h46, 36 | 3h13, 41 | 3h26, 43 | 3h34, 45 | 4h21, 54 | 5h54, 72 |
| Ceres-Stickney | 6h01, 73 | 5h52, 72 | 5h01, 62 | **3h30, 44** | 3h54, 49 | 5h21, 66 | 5h24, 66 | 5h14, 64 |
| Ceres-Luna | 5h33, 68 | 4h21, 54 | 4h50, 60 | 5h26, 67 | **3h44, 47** | 4h57, 61 | 5h09, 63 | 4h30, 56 |
| Ceres-Pallas | 5h33, 68 | 5h46, 70 | 5h53, 72 | 5h57, 72 | 6h02, 73 | 6h16, 76 | 5h45, 70 | 5h53, 72 |
| Stickney-Luna | **2h07, 28** | 3h47, 48 | 4h22, 55 | 4h01, 50 | 3h07, 40 | 4h04, 51 | 3h58, 50 | 4h22, 55 |
| Stickney-Vesta | 5h25, 66 | 5h25, 66 | 5h00, 62 | 3h46, 47 | **2h45, 35** | 4h27, 56 | 5h26, 67 | 2h49, 36 |
| Luna-Venus | 1h57, 26 | 2h46, 36 | 3h42, 47 | 2h53, 37 | **1h45, 23** | 3h23, 43 | 2h53, 37 | 3h27, 44 |
| Pallas-Juno | **2h15, 29** | 3h15, 41 | 3h46, 48 | 3h52, 49 | 3h35, 45 | 2h22, 31 | 3h33, 45 | 3h18, 42 |
| Pallas-Hygiea | 3h36, 46 | 4h12, 53 | 4h20, 54 | 3h55, 49 | 2h59, 38 | **2h31, 32** | 4h27, 55 | 6h16, 76 |

What the table says:
- **The sky moves at the right pace.** A flight changes by at most about 17 minutes a day and an hour and a half a week. A plan for today holds. A
  plan for next week needs a look.
- **The inner planets come around often**, the asteroids rarely: Stickney and Luna every 4.6 real weeks, Ceres and Vesta every 37, Pallas and Hygiea
  every 59.
- **Ceres and Pallas never meet.** Their years are nearly equal, so they keep opposite sides of the Sun for the life of the game. Pallas is a night
  run from Ceres. No text may promise a quick one.
- **More big asteroids do not make a day trade.** With all of them as ports, Stickney has a paying run under two hours 8% of the time, Juno 8% and
  Hygiea 4%. Only a place on the same orbit is always near.

## 4. The ports

### 4.1 Five rules that keep them different

1. A port sells at most three bulk goods and badly needs at least three others.
2. Each staple has two or more sources in different regions, so that the sky decides which one is best this week. Boards come only from Luna, and
   salvage only from Kirkwood.
3. Every source has a producer with a daily output, and every buyer has a daily use. Stock that never returns, or a buyer that fills for good, ends a
   route.
4. Shops in a port are specialists, by the owner's ruling.
5. Each port has one reason to visit besides trade.

### 4.2 The ports, by region

**Ceres and its orbit: always open.** Hops of half an hour to an hour.
- **Ceres Freeport** (exists). *Busy, neutral, proud.* The main source of ice; it alone sells claims and charters. It makes no food, no alloy and no
  fittings. Shops: Occator for ice and reaction mass; the Exchange for ore and metals; the Co-op's chandlery for provisions; the arms dealer; the
  Works. Besides trade: six mining grounds, the simulator. Whether its public works go on smelting alloy waits (Q-54-9).
- **Kirkwood Depot** (canon place). *The filling station where wrecks end up.* It rides two degrees behind Ceres. It sells salvage lots and a few
  cheap fittings from old hulls. The lots are the paid cargo home: 150 cr a tonne, half a cubic meter, about one load a real day for each active
  captain. The Exchange at Ceres buys them, at about 172 under §5, and breaks them for metals. These figures are guesses. It needs ice for its tank
  farm, food, and alloy for repairs. The Co-op pays, on Tycho's credit. Shops: Tank Farm Counter, Lantern Salvage, a canteen. Besides trade: salvage
  jobs, the picket, the assessor for ruined captains. The Republic contests it, and its 2% transit duty stays.
- **Palermo Gardens** (new). *The farm that feeds the Belt.* It rides one degree ahead of Ceres. It sells bulk food and needs ice, carbon and fittings
  for its domes. A growers' cooperative pays. No text says who feeds Ceres today, and canon leaves 2.2 million Belters without an address. Besides
  trade: families to carry, dome repairs, a festival.

**Vesta: joins Ceres and Mars for a season.**
- **Vesta Landing** (canon place, new port). *A claims town: everyone has a lawyer and a drill.* It sells the cheapest metals anywhere. It needs ice,
  carbon, food, fittings and alloy; its ground never bears carbon. Independent claim-holders pay through a common Assay House. The Vesta Carrying
  Company, a Ceres house today, gets a home here. Besides trade: the Rheasilvia ground, claim disputes, survey work.
- **Marcia Drift** (new). *Unlicensed, friendly, armed.* A dark wet rock one degree behind Vesta. It sells ice and small lots of strategic
  concentrate, and needs metals, fittings and food. Besides trade: minerals Vesta lacks, and jobs the Registry would not post.

**The far side: Pallas, Juno, Hygiea.** From Ceres this is always a night run.
- **Pallas** (canon in name). *Quiet, rich, watchful.* It is the main source of strategic concentrate, and it sells metals. It needs alloys, fittings,
  ice and boards. The Syndicate is the only buyer and pays promptly. Reopening it fills the row of dashes that stands on the Ceres price board now.
  Besides trade: escort work, and the paper claims at Occator Rim.
- **Olbers Reach** (new). *Loud where Pallas is silent.* The workers' home, one degree ahead of Pallas. It sells food and needs ice, carbon, fittings
  and metals. Besides trade: the union's jobs against the Syndicate's.
- **Juno** (new). *Craftsmen with old grudges against the Mars yard.* It sells fittings, and needs metals, alloys, ice and food. Besides trade: ship
  parts, and commissions that ask for given minerals.
- **Hygiea** (new). *Austere, courteous, takes no side.* It sells carbon and ice, and needs metals, fittings and food. Besides trade: a record house,
  shelter, dark-rock mining.

**The inner system.**
- **Stickney, Phobos** (exists). The one refinery and the hull yard. It sells alloys, fittings and later a few composites. It needs metals, ice,
  strategic, carbon and food.
- **Voltaire, Deimos** (exists). It sells reaction mass and stores only. It buys Luna's alloys and boards in bond, ice and carbon. A chain ends here:
  unload, then hop empty to Stickney.
- **Isidis, Mars** (exists). It gets one export, a little field food. The hop to Phobos takes minutes, so daily intake must limit it.
- **Aitken, Luna** (exists). It alone sells instrument boards; also light alloy and food. It needs metals, ice, carbon, strategic and heavy fittings.
  Its alloys need a producer.
- **Venus** (canon power, new port in orbit). *Elegant, neutral, a little unreal.* It sells carbon and composites, a canon family no port sells today.
  It needs metals, ice, fittings, food and boards. It is Earth's nearest neighbor, so the text that calls it "distant" must change. For day play on
  Luna's side it is the best single addition: a port within two hours 41% of the time instead of 16%.
- **Ligeia, Titan** (exists). It sells carbon, ice and the cheapest reaction mass, and needs alloys, boards, composites and food.

**Not now.** Mercury's own text says it is no trade port. Jupiter's moons have no people in canon. Earth trades through Luna by rule.

### 4.3 Who needs what from whom

**S** = sells, with a starting price in credits a tonne (a guess unless it is today's). **b** = buys. The bids carry no number, because the rule of §5
works them out.

| Good | Ceres | Kirkwood | Palermo | Vesta | Marcia | Pallas | Olbers | Juno | Hygiea |
|---|---|---|---|---|---|---|---|---|---|
| Ice | S 100 | b | b | b | S 120 | b | b | b | S 110 |
| Metals | S 230, b | | | S 180 | b | S 185 | b | b | b |
| Strategic concentrate | b | | | | S 950 | S 900 | | b | |
| Alloys | b | b | | b | b | b | | b | |
| Fittings | b | S 570, few | b | b | b | b | b | S 530 | b |
| Carbon | | | b | b | | b | b | | S 290 |
| Composites | b | | | | b | | | b | |
| Bulk food | b | b | S 320 | b | b | b | S 330 | b | b |
| Boards | b | | | | | b | | | |
| Salvage lots | b | S 150 | | | | | | b | |
| Reaction mass | S 40 | S 44 | S 46 | S 60 | S 60 | S 60 | S 60 | S 60 | S 40 |
| Ore from miners | b common, ice | | | b metal | b dark rock | b strategic | | b special orders | b dark rock |

| Good | Stickney | Voltaire | Isidis | Aitken | Venus | Titan |
|---|---|---|---|---|---|---|
| Ice | b | b | | b | b | S 60 |
| Metals | b | | | b | b | |
| Strategic concentrate | b | | | b | | |
| Alloys | S 450 | b | | S 400 | | b |
| Fittings | S 520 | | | b | b | |
| Carbon | b | b | | b | S 310 | S 270 |
| Composites | S 1,140, few | | | b | S 1,100 | b |
| Bulk food | b | b | S 355, few | S 330 | b | b |
| Boards | | b | | S 900 | b | b |
| Reaction mass | S 60 | S 60 | b | S 60 | S 60 | S 30 |

- **Sources:** ice and food have four each; metals, carbon and fittings three; alloys, strategic and composites two; boards and salvage one.
- **Ore is sold near where it is dug.** Concentrate travels. The wide list of minerals under test at Ahuna finds its buyers here: each mill wants a
  few of them. Ports are matched to families of ore for now, since the list of names was not ready.

### 4.4 Rounds worth flying

Under the proposed prices and flight, today's sky, each leg at the speed that earns most by the hour, with a tenth of an hour in port. Calculated, all
ports built.

| Round | Now | +1 week | +4 weeks | +8 weeks |
|---|---|---|---|---|
| Ceres, Palermo, Kirkwood | 2.7 h, 6,040 | 2.6 h, 6,040 | 2.7 h, 5,860 | 2.8 h, 6,185 |
| Vesta, Marcia | 1.4 h, 2,915 | 1.4 h, 2,745 | 1.2 h, 3,280 | 1.3 h, 3,185 |
| Pallas, Olbers | 1.4 h, 3,285 | 1.3 h, 3,095 | 1.2 h, 3,155 | 1.4 h, 3,225 |
| Ceres, Vesta | 6.6 h, 4,975 | 5.4 h, 4,765 | 7.4 h, 5,040 | 9.8 h, 5,505 |
| Luna, Venus | 4.7 h, 4,380 | 6.3 h, 4,285 | 3.9 h, 4,705 | 6.3 h, 4,480 |
| Hygiea, Pallas, Juno | 10.0 h, 8,140 | 11.8 h, 8,380 | 10.6 h, 8,040 | 15.9 h, 8,690 |
| Ceres, Stickney | 14.1 h, 6,060 | 14.4 h, 5,845 | 8.3 h, 5,560 | 13.1 h, 6,575 |
| Luna, Titan | 17.5 h, 16,800 | 20.4 h, 18,215 | 18.3 h, 16,395 | 19.7 h, 18,565 |

These figures are for the first load; the buyer's room then limits it. A new captain nets a little over half: 3,500 on the first round. From Kirkwood
the hold carries 65 t of salvage and 35 t of fittings for 2,560; salvage alone nets about 1,830.

The first three rounds take about the same time all year. They fill an evening, and small daily demand holds them back (§5.6). **Titan is still too
rich** in this table; see §5.7.

## 5. Flight and prices

### 5.1 Fuel as the gate: burn, coast, burn

**The law.** A ship burns to some speed, shuts the drive off, coasts, and brakes. Less speed means less fuel and more time. The captain chooses the
hour of arrival; the server finds the least fuel that makes it. A bare `depart` still means the soonest arrival, as today. The runs list opens at a
better one (§6.1).

The dial for one trip, full Dray, today's sky, calculated:

| Trip | Soonest | At 8 h | At 12 h |
|---|---|---|---|
| Ceres to Kirkwood | 0h48, 11 t | 1 t | - |
| Ceres to Vesta | 2h48, 36 t | 7 t, 94% of the way coasting | 4 t |
| Ceres to Stickney | 6h00, 73 t | 31 t, 70% coasting | 18 t |
| Ceres to Pallas | 5h33, 68 t | 26 t, 76% coasting | 16 t |
| Luna to Titan | 8h17 needs 98 t; about 10 h on a full tank | not possible | 36 t |

**What the gate is.** Not a cap, and not a smaller tank. It is the captain's own bill. With 85 t of ice from Ceres to Stickney under the proposed
prices, arriving in 8 hours instead of 6 nets 4,785 cr instead of 3,085. It is also the better hourly rate, 598 cr against 524. So it pays to fly
neighbors at nearly full thrust and far ports with the drive off for most of the way.

**This is softer than the owner's words,** which were that a far flight "has to" shut the engines off. Here the captain may refuse and pay. Only Titan
is out of reach at full burn. The way to force it is a smaller tank, choice C.

**The choices compared.** Full Dray, loaded, calculated:

| Choice | Kirkwood | Vesta | Stickney | Judgment |
|---|---|---|---|---|
| Today | 0h48 | 2h48 | 6h00 | far is too close to near |
| **Coast, today's fuel price** | 0h48 | 2h48, or 4h00 on 13 t | 6h00, or 8h00 on 31 t | **chosen** |
| Coast, fuel 2.5 times dearer | the same | the same | the same | breaks the night, see below |
| Tank cut to 30 t | 0h48 | 2h49 | about 8 h | a wall in place of a choice; no costly courier run |
| Drive back to 0.3 g | 1h27 | 4h59 | 10h30 | hurts the short hops most |
| 0.3 g, and a booster to 1 g for short hops | 0h48 | 2h48 boosted, 4h59 not | 10h30 not boosted | about the same result as the coast, but it needs a part to buy, and a beginner without it has slow short hops |

**Why fuel should not get dearer now.** The price proposal wanted reaction mass at 2.5 times its price. Its test asked only whether some night run
pays. A night run has a harder rival than an idle ship: **a near run flown slowly.** Ceres to Vesta can also fill eight hours, on 7 t of fuel. Dear
fuel helps that lazy run most. At 100 cr a tonne the best far run beats every stretched near one on 90% of nights from Ceres, but only 41% from Vesta
and 42% from Stickney. At today's 40 cr it does so on 99, 98 and 93%. Dear fuel also slows the short hops: at 100 cr the Vesta run earns far more by
the hour at 4 h than at 2h48.

There is one reason to look again later. By the house's own ratios, a tonne of reaction mass takes ice ore worth 109 cr, and Occator sells it for 40.
Q-54-1 offers 60 as a second step.

**What follows for the rest of the game:**
- **Throttle.** For the same hour of arrival, coasting always burns less. Ceres to Stickney in 8 hours with 86 t aboard takes 51 t by throttle and 29
  t by coasting. `throttle=` stays as an order for those who want it and leaves the clients' main form.
- **A loaded hull** is slower and thirstier. Every figure shown must be for the load aboard.
- **A bigger tank** helps only trips that empty it, such as Titan. **A better drive** is the real upgrade: 25% more exhaust speed cuts the soonest
  Stickney run from 73 t to 58 t, and an 8-hour one from 31 t to 24 t.
- **A booster** is not needed for short hops at 1 g. As a later upgrade it trades fuel for time: at 2 g, Vesta falls from 2h48 to 2h01 and takes 51 t
  instead of 36.
- **Kirkwood as a filling station.** Stopping there to refuel saves nothing on the way to Mars, since she must brake and start again. It earns its
  place by trade, and as the last tank for ships that work the rocks.
- **Provisions** are no limit: two more hours cost about 20 cr a head, and the locker holds 120 crew-days.
- **Other hulls** fly by the same law. A patrol corvette (3 g) needs 97 t for Stickney at full burn and holds 80; with a coast she arrives in 3h06 on
  a full tank. A relief cruiser (2 g) makes it in 3h55 on 935 t of her 1,800. A fast patrol hull still reaches a far port long before a freighter, so
  patrols stay a threat.
- **Interception.** Encounters open where a route's leg says so, at places such as the Kirkwood approach (`interdiction`,
  `content/lane/ceres_phobos.json:2394`), and they happen beside that place. A coast between ports changes nothing there. If a later design allows
  encounters in open space, a coasting freighter passes at about 1,200 km/s with a dark drive. That is hard to see and hard to match. A new design
  must decide what it means.
- **Orders under way** stay frozen at departure (D-18-46). A captain cannot change the arrival in flight.
- **House haulers** always fly the reference flight of §5.2.

### 5.2 The price rule

**The reference flight.** The rule needs one honest measure of distance: the time of a loaded Dray that burns **at most 20 t** and coasts. It is not
the captain's own flight. The first proposal used 30 t. Then the wage repays a near run for more fuel than it needs, and the stretched near run wins
more often.

**The formulas.** `share` is the part of a Dray's hold that one tonne takes: 1/100 for dense goods, 1.4/120 for ice.

```text
haul(from, to, now) = 1,500 + 350 x hours + fuel          credits for a full hold
need                = 1.5 - 0.5 x stock / target          held between 0.5 and 1.5
bid                 = the least, over all suppliers, of   supplier's ask + share x need x haul
ask                 = authored ask + share x 750 x (1 - stock / target)
```

- The hours and the fuel are those of the reference flight, today, from that supplier.
- `target` is 120 IC days (five real days) of the port's own use. A row without a daily use may not be posted under this rule.
- The wage counts **hold space**, never a percent of the price. A percent gives the haulier of dear goods several times the wage for the same trip.
- The three numbers 1,500, 350 and 20 t are data, to be tuned.
- **Hops under half an hour** get the 1,500 in proportion to their length. Otherwise a five-minute hop beside Mars would pay like a real voyage. This
  line is new here and was not simulated.
- A bid stays under the lowest local ask, as today. It also stays under what it costs to make the good at the same port. That ends loops that earn
  without flying.

**When.** Prices are worked out once an IC day, just before the bulletin. Each moves toward its target by at most a seventh of the ruled 5% an IC
week. The largest single move in the simulation was 0.8%.

**What replaces what.** The season median goes. The premium's cap goes. Stock moves the wage and no longer the whole price.

### 5.3 One worked example, in credits

85 t of ice fill the hold. Ceres asks 100 cr a tonne. The port's need is normal. Reaction mass costs 40. Calculated, with Ceres as the only supplier:

| | Near: Kirkwood | Far: Stickney today | The same, 23 real days later |
|---|---|---|---|
| Distance | 0.09 AU | 4.50 AU | 1.49 AU |
| Reference flight | 0.8 h, 11 t | 10.9 h, 20 t | 4.1 h, 20 t |
| Haul for a full hold | 1,500 + 280 + 440 = about 2,200 | 1,500 + 3,820 + 800 = about 6,100 | 1,500 + 1,440 + 800 = about 3,700 |
| **Bid for a tonne of ice** | **126** | **172** | **144** |
| Soonest flight: time, fuel, net | 47 min, 11 t, 1,665 | 5h53, 72 t, 3,085 | 3h15, 41 t, 1,965 |
| Flown thriftily | not useful | 8h00, 29 t, **4,785** | 4h00, 20 t, 2,805 |
| Net an hour, best of the two | about 2,100 | about 600 | about 700 |
| *A new captain (73 t):* soonest, net | 950 | 1,020 | 700 |
| *A new captain:* flown thriftily, net | not useful | **2,680** | 1,540 |

And a pair that drifts all the way, Ceres to Vesta:

| | Nearest | Today | Farthest |
|---|---|---|---|
| Bid for a tonne of ice | 130 | 140 | 180 |
| Soonest flight, net | 1h12, 1,795 | 2h44, 1,875 | 6h32, 3,560 |
| At 8 hours, net | no use | 2,985 | 5,230 |

The far run pays more than twice the near one for the trip and less than a third for the hour. When Stickney comes near, its bid falls by 28 cr and
Ceres-Stickney turns from a night run into an evening run.

### 5.4 The least premium that does the job

"Is there a run for the night?" has two tests. The first is easy: does any run of 6 to 9 hours pay? The second is the real one: does a far run pay
better than a near run stretched over the same night? Share of 180 half-weeks, all ports built, calculated:

| Wage an hour, full hold (dense goods, a tonne) | Who | Ceres: a night run nets 1,500 | Far beats a stretched near run: Ceres / Vesta / Pallas / Stickney | Best night run from Ceres, median |
|---|---|---|---|---|
| 100 (1) | owner | 0% | 12 / 19 / 37 / 4% | - |
| | new captain | 0% | 0 / 11 / 9 / 3% | - |
| 200 (2) | owner | 100% | 81 / 96 / 75 / 94% | 2,780 |
| | new captain | 17% | 62 / 49 / 44 / 21% | about 1,500 |
| **350 (3.5)** | owner | **100%** | **99 / 98 / 94 / 93%** | **4,565** |
| | new captain | **100%** | **98 / 96 / 90 / 85%** | **2,420** |
| 500 (5) | owner | 100% | 99 / 98 / 96 / 94% | 6,010 |
| | new captain | 100% | 99 / 97 / 95 / 85% | 3,320 |

At 350, the share of nights on which an owner's far run beats a stretched near one is lower elsewhere: Isidis 77%, Venus 76%, Olbers 79%, Juno 62%,
Kirkwood 53%, Marcia 50%.

- **The least that works is about 200 for an owner and about 350 for a new captain.** The proposal is 350. Even then a new captain finds a night run
  worth 1,500 cr from Isidis on only 54% of nights, and Ceres to Stickney or back at full burn earns next to nothing or loses.
- **A chain of near hops is the real rival.** A plan of 16 orders holds three or four legs. From Ceres a chain among Kirkwood, Palermo and Ceres nets
  about 8,900 in a night if every buyer has room, against 4,500 for the best far run (a new captain: 5,300 against 2,400). It won on every night at
  every wage up to 500. The far run beat such chains on 54% of nights from Vesta, 64% from Pallas and 26% from Stickney. **A higher wage does not mend
  this. Small room at the near ports does:** if the evening's play uses it up, the far run is the best that is left (§5.6).
- **It is small.** For alloys at 450 cr, ten hours of distance add 35 cr, or 8%. For bulky, cheap ice they add about 41 cr on 100, which is large as a
  percentage and small in the purse.
- **A night's run exists on every night** from Ceres, Palermo, Vesta, Marcia, Pallas, Olbers, Juno, Hygiea, Stickney, Luna and Venus. Titan and Isidis
  have one on 98 to 99% of nights, and Kirkwood on 98% with salvage to sell. Voltaire has none. There the captain first hops to Stickney, and the
  port's text should say so.
- **When the ship arrives early,** she sells by her plan and waits at the berth for 5 cr an hour. Nothing is lost, once the delivery
  slip of §5.6 exists. Until then the buyer may have filled up on the way.

### 5.5 What the simulation shows

A wide world of ten ports with an assumed trade table, **one captain alone**, ten real weeks. The ports buy about 1,190 t a real day for that one
captain, five times the demand proposed in §5.6, so this table compares the rules and not the incomes. Net credits a real day:

| Rule | Ceres-Mars always | Nearest always | Planner, day and night | Two hours each evening, and the night | Bids against authored |
|---|---|---|---|---|---|
| Fixed prices | 6.0k | 7.2k | 15.7k | 7.7k | 1.00 |
| A. Today's premium and weekly step | 5.3k | 36.1k | 66.6k | 27.6k | 0.54 to 1.14 |
| B. Haul cost only, at once | 5.8k | 6.3k | 14.1k | 8.0k | 0.88 to 1.13 |
| C. Stock only | 3.1k | 45.3k | 89.3k | 44.2k | 0.60 to 1.31 |
| **D. Proposed** | **3.7k** | **9.3k** | **20.5k** | **10.5k** | **0.88 to 1.32** |
| E. Distance paid in full | 21.7k | 13.1k | 48.0k | 28.0k | 0.93 to 2.17 |

All six fly with the coast at today's fuel price.
- **Under D the planner earns 5.5 times the Ceres-Mars shuttle here, but only because the captain is alone.** With 40 captains at 240 t each:

  | | Planner | Evening and night | Ceres-Mars always | Nearest always | Planner to shuttle, three starts |
  |---|---|---|---|---|---|
  | Fixed prices | 11.0k | 5.4k | 5.6k | 6.6k | 1.9 to 2.1 |
  | D. Proposed | 12.1k | 6.7k | 6.9k | 7.0k | 1.8 to 2.1 |

  In a crowd the law rewards planning no more than fixed prices do. Ports, the coast and the runs list teach planning. The law's own job is to make
  prices follow distance and need.
- **A and C pay absurdly for dear goods,** because they move the whole price. Today's lane hides this.
- **E** makes distance pointless, as feared: the shuttle earns more than the captain who picks near runs.
- **Day and night split well.** The planner's legs while awake last 0.9 h in the median and net 2,200. The legs flown while away last 5.7 h and net
  5,800. The ship waits 20 minutes for its captain.

**The same rule under today's flight and under the proposed one:**

| | Today's flight, no coast | Burn, coast, burn |
|---|---|---|
| Nights with a paying run of 5.5 to 9.5 h, eight ports | 35% | 100% |
| Planner, net a real day | 20.2k | 20.5k |
| Evening and night captain | 8.7k | 10.5k |
| Ceres-Mars always | a loss of 4.0k | a gain of 3.7k |
| How long the ship waits for the planner | 1.7 h | 0.3 h |

(Today's flight was priced by its own full-burn flight time.) The coast does not make good captains much richer. It makes the night fit.

**Does the best pair change?** Port by port, yes. The best destination by the hour changed in 14 of 15 week steps from Stickney, 11 from Venus, 9 from
Luna and Titan, 7 from Vesta and 6 from Pallas. **From Ceres and Kirkwood it never changed,** and Ceres-Kirkwood was the best short hop of the whole
world in all 16 weeks. The best single night was Luna to Titan in 14 of 16. Ceres is where every beginner starts, so there the owner's wish is met
only if Kirkwood's room is small enough that a captain looks further after a load or two. Titan needs the same (Q-54-10).

**Does any loop earn forever?** Yes, a little. A machine that flies only Ceres-Kirkwood and waits for room never stops earning. Demand keeps it small:
1,000 to 3,200 cr a real day among 40 captains, but 11,000 to 16,000 if the ports are sized for a crowd that is not there. So demand must follow the
captains who play. A machine that always takes the best next run earned about 28,000 a day, a third more than a person who plans. That is acceptable.

**A new captain** with 25,000 cr is not locked out: 19.3k a day for a planner alone in that world, 4.9k for the shuttle, before the Co-op's share.

### 5.6 Many captains

- **Demand matters more than the formula,** and it needs two numbers.
  1. **In all: about 240 t a real day for each captain active in the last real week.** That is under three loads, over all ports. At 120 t a planner
     nets 6.2k and the shuttle 2.2k; at 240 t, 12.1k and 6.9k; at 480 t, 17.6k and 13.8k, and the lazy shuttle is nearly as good as planning.
  2. **On top of that, at each near port** (Kirkwood, Palermo, Marcia, Olbers): **about one full load in and one out a real day for each active
     captain.** Without it an evening at Ceres is empty: Kirkwood's ice row used about 8 t a day for each captain, so one load filled it for ten days.
     With it, tried at Kirkwood only, the planner's paying hops under 3 hours went from 0.9 to 2.7 a real day. The planner netted 13.8k, the evening
     captain 8.3k and the shuttle 7.8k. The evening captain now beats the shuttle, though not by much, and with one login a day instead of three.
     Kirkwood alone thus brings the total to about 410 t.
- **The test for both numbers:** a captain who spends the evening at Ceres finds at least two paying runs under 3 hours, and after flying them finds
  nothing near that beats the best far run.
- **With no captains,** a few house haulers sail only where stock is under half its target. They never take a player's work. Bids stayed between 0.90
  and 1.19, but only because the need stops at 1.5: rows were nearly empty on 28% of days. Among the worst were boards at Voltaire (83%), fittings at
  Kirkwood (77%), carbon at Ceres (69%), and metals at Luna (66%) and Stickney (58%). Eight haulers do not feed ten ports. Their number must grow with
  the ports.
- **The delivery slip.** On departure the buyer sets aside the room and the money, at the price posted then. She gets that price or the posted one,
  whichever is higher. It holds until arrival plus 28 IC days. Without it, at 240 t a captain, about 1 trip in 75 lost money, and the worst lost 2,500
  cr. (If cargo that finds no buyer must go at half its cost, it is 1 in 25 and 41,400.) At 120 t it is 1 in 13. With the slip almost none did. So it
  is a comfort that can wait, not a repair. To stop captains from blocking a port, there is one slip a ship, for cargo that is aboard, to one named
  port. Dropping two in a real week closes slips to that captain for a week.
- **Buying out a supplier** raises a bid by at most 1,500 cr a hold, for about 294,000, since an empty supplier still counts.

### 5.7 Money, and the weak spots

- **The faucet must pay the real price.** Today it refunds the authored price, so any wage for distance drains the buyers. Refund what the house paid.
  With 40 captains at 240 t each that creates about 3.9 million cr a real day, or 96,000 for each. Doc 48 sized the faucet at 1.2 million. Most of it
  passes to houses that only sell.
- **Sellers pile up money.** Houses that only sell should return cash above their starting capital to the System each IC week. This was
  not simulated, so DP.7 has its own test: all money in the world grows by no more than the captains' net.
- **Income falls on the old routes.** Ceres to Stickney nets an owner about 4,800 cr where it nets 7,700 today. Prices, the Co-op's buyout (90,000 cr)
  and the tour's stake need one look together.
- **Titan.** Luna to Titan is still the best single night in most weeks, at 11,000 to 17,000 cr. It takes a full hold of dear goods and 11 hours or
  more. A small daily intake keeps it a prize (Q-54-10).
- **Fuel runs short before money does.** Occator makes 16 t of reaction mass an IC day, 384 t a real day. That is about 15 thrifty night departures.
  The simulation gave every port endless fuel. The mills for reaction mass and for ice must be
  sized with demand.
- **On today's ports the rule cannot shine.** Under the new rule and the coast the planner earns 21.4k and the shuttle 15.0k (1.4 to 1). Under today's
  rule and flight it is 12.0k and 5.7k (2.1 to 1). Ports come first.

## 6. The captain's tools

What is shown, not how it looks. The look waits for the owner's design session. One server answer feeds the web, Unity and the terminal, with the same
words, numbers and order.

### 6.1 The runs list

It opens with one question: **how long do you have?** "About an hour", "an evening (up to 3 hours)", "a night (6 to 10 hours)", or a clock hour such
as "back at 07:10". Then it lists what can be done from where the ship lies, with her real hull, hold, tank, cash and cargo:

| Shown for each run | |
|---|---|
| Where | with one line on what that port is |
| Load | the best mix that hold, cash, stock and room at the buyer allow; the captain can change it. The room left is shown. |
| Flight and arrival | loaded, in real hours, and on the player's own clock; it opens at the arrival that pays best within the time given: by the hour for a short stay, for the whole trip for a night |
| Fuel | tonnes and credits for that arrival |
| Net for the trip, and for an hour | after fuel, stores, berth, duty and the Co-op's share |
| How sure | *fixed*, *steady*, *thin* or *guess*, with the reason |
| How the places drift | "closing, nearest in 7 days at 2h17" |

**It informs; it does not decide.**
- No row is marked best, and BEST SELL goes. Rows stand in order of flight time.
- Runs that lose money are listed too, with the reason: "arrive an hour later and it pays".
- Choosing a row writes a draft plan. The captain reads it and files it.
- Below a run stand three runs that start where it ends. That is where a captain sees Mars to Luna.

### 6.2 "Arrive at"

Each run opens into a dial: soonest, 4 h, 6 h, 8 h, 10 h, or an hour the captain names, each with fuel and net. Under it stands one sentence: "Two
hours more saves 43 t of fuel."

In orders: `depart stickney arrive=07:10`, or `arrive=+8h`, or `fuel=30`. The arrival is worked out when she leaves, over the load she has. If she
left late and the hour cannot be met, she sails at the soonest arrival that keeps the filed fuel limit, and the log says so.

### 6.3 The sky, two weeks ahead

- Any two ports, from anywhere: "show Stickney and Aitken".
- A row of days for the next 14 real days, then the nearest and the farthest day of the season.
- Loaded times everywhere.
- A port's clerk says it in words: "Vesta is coming around. Two and a quarter hours this time next week."

### 6.4 Tonight

One saved form: when I am back, which run, what load, what she does on arrival. It becomes ordinary sailing orders. The same form offers the other
long builds with their real length: a rig's fill plan (up to 12 h), a works batch (about 5 h), a hull at the yard (12 h).
- **She is back first:** she sells at the captain's floor price or better, or at her slip. Then she waits at the berth. The form says it: "She docks
  at 05:40 and waits for you: about 10 cr."
- **The buyer is full and there is no slip:** the form shows the room left before she sails. If it is gone when she docks, the plan holds, the cargo
  stays aboard, and the reason stands first when the captain returns.
- **The plan stays at 16 orders** (Q-54-13). That still holds three or four near hops, so it is the small room at the near ports, not the plan, that
  keeps the far haul worth taking.

### 6.5 Far prices, and jobs that follow the sky

**The bulletin stays free, public and hourly.** Nobody should fly out to learn a price. What visits earn is depth: the ship's log of ports notes what
a place makes and uses, how fast its room returns, and what this captain earned there last time. It writes itself. A house officer who knows the
captain may send one line when the sky or the need changes, at most once a real day.

**Houses post jobs:** two or three hauls at every port, one to a port that is near now and one that suits a night. The goods belong to the shipper, so
a captain with little cash can take them. A **season order** asks for 300 t of metals in three real weeks **from any port**. Finding the right
supplier for the season is the game.

## 7. The tour

Steps 6 to 8 change. Today step 6 asks for 74 t of fuel for a trip nobody has chosen. Steps 7 and 8 fix two ports and two goods
(`crates/tacsim/content/quests/guided_onboarding.json`). The new steps name none.

| Step | What Ilse says | What the captain does |
|---|---|---|
| **6. Read the Sky** | "Ports move. A place that is two hours away this week can be four hours away next month. So a good captain does not learn a route. She looks at the sky and asks what is close today." | Ask for the runs list and say how long you have. Look at two ports: closing or opening? Pick a run. Fill the tank and the locker to that run's figures. |
| **7. A Run While You Are Here** | "You are at the console, so take something short. Near runs earn little each, but you can do several in an evening. Today these ports are near: {ports and times}." | Buy at least 20 t of one trade good. Sell it at one of those ports for more than you paid. |
| **8. A Run for the Night** | "Soon you will log off. Your ship does not need sleep. Give her the long one now. If she has all night she can coast, and that saves most of the fuel." | Pick any port. File the departure with an arrival at least 5 hours off, and the sale behind it. Then log off. |
| *Optional:* **Do Not Go Straight Home** | "The way back is only one of the ways on. Look at what is close to where you are now." | Make three paying runs in a row. The third must not end where you started. |

- **"Near" is fixed when the step is accepted:** every port within 3 hours, loaded, and always at least the two nearest. The sky cannot spoil a step in
  progress. Ilse shows two of them side by side, with time and net, and the player picks.
- **Kirkwood alone would teach a fixed route again.** So Ilse says: "Kirkwood rides with us and never moves. The others do. Look again next week." From
  Ceres the choice becomes a real one when Vesta or Palermo opens; until then the second port is often four hours away or more.
- **The bill at the end teaches:** "Bought for {a}, sold for {b}. Fuel {c}, stores {d}, the Co-op's share {e}. That leaves {f} for {g} hours."
- **Ilse takes the report by message** from any port. A single turn-in person would tie the step to one place.
- **Money.** A beginner has about 17,700 cr after the license, the rig lease, stores and today's step 6. That buys a full hold of ice and metals
  (10,400), a better load than the 60 t of metals of today's step 7.
- **Step 7 needs a near port.** With today's lanes Ceres has one within 3 hours on about 5% of days. The step should arrive together with Kirkwood's
  market.
- **Step 8 sets aside the buyer's room** for that one load. A first night run must not end in front of a full buyer.

**New quest objectives:** `runs_read`, `ready_for_run`, `run` (bought at any port, sold at another, for more than it cost), `run_chain`, and `deliver`
(this good to this port, from any origin). Two facts must be added to the records. The trade receipt holds no price
(`crates/tacsim/src/quest/evidence.rs:138-151`), and no passage receipt that a quest could read was found.

## 8. What this changes in earlier rulings

Nothing is overruled silently. If the questions in §9 are accepted, these change:

| Ruling | What it says | What happens |
|---|---|---|
| D-19-14, Q-19-5 | premium of 300 permille against the season's median, cap 500, never below the authored price | **replaced** by §5.2; a bid may fall below its authored price |
| D-19-14, emergency bids | post when the flight is 1.5 times the median | **replaced**: post when stock has stayed under a tenth of target for some time. The time comes from DP.6; without it, a quiet server would post them on a third of its rows |
| D-19-23 | a supplier is a port that sells the good and lists a direct route | kept; all suppliers are compared by landed cost, not only the fastest |
| D-19-8, D-19-9 | full burn and flip; throttle | **extended** by a coast; the default stays the soonest arrival |
| D-19-19, D-19-22 | which routes exist; Titan by throttle | **extended** by new routes; Titan by coasting |
| D-19-20 | no eleventh family of goods | kept; bulk food is a good without a family, as provisions are |
| Q-48-18 | 5% an IC week, within 50 to 200% of the authored price, premium on top | the 5% a week stays, taken in daily steps; the band and the factor on the whole price are **replaced** by the need factor on the wage |
| Q-48-20, Q-48-41 | house haulers, 10% margin | haulers sail only to rows below half their target |
| Q-48-22, Q-48-36, Q-48-40 | the faucet refunds consumers at the authored price, sized to capital | **amended**: it refunds the price paid, and is resized: about 3.9 million cr a real day for 40 captains against 1.2 million |
| Q-48-24 | players may refine at the public works | **amended** if Q-54-9 is accepted: no alloy at Ceres |
| D-18-24, D-18-25 | the Co-op's share reads the origin's ask; buyout 90,000 | kept; the buyout is sized again |
| D-18-26, D-18-27 | finite stock, no top-ups | kept; producers are added so that no good ends |
| D-18-39 | the best load is a mix | kept; its test runs again on the new prices |
| D-18-46 | plans and quotes freeze | kept; the delivery slip is one more frozen quote |
| Doc 10 1A | routes change and never close; travel "Belt: weeks; Titan: weeks to months" | the first half is kept; the times are out of date since 1 g, and so are lines in the help and the cast |
| Doc 11 §4.10 | the Pallas Syndicate has "Vesta/Pallas metals and strategic elements" | **amended** at Vesta by option A of Q-54-14 |
| Doc 11, D-19-19 | no route from Stickney to Luna; Venus "distant" | **amended** with a reason in the lore (Q-54-8) |

Rulings that hold without change: specialist shops; every destination says why one goes there; 28 IC days for any wait on a player; the 24:1 clock;
the free hourly bulletin (Q-53-10); house minds never trade; the look of windows waits. The time skip stays a staff and test tool.

## 9. Questions for the owner

Option A is always the proposed default. *Later* says what it costs to change the answer afterwards.

### 9.1 Ruled (owner, 2026-12-28): option A in all six

**Q-54-1. How should fuel gate the flight?** *Ruled: A.* Under A and B nobody is forced to coast. Full burn to Stickney stays possible and costs about 1,700 cr of
profit. If far flights should be longer for everyone, choose C.
- **A:** burn, coast, burn; the captain names the arrival; tank and fuel price stay as they are.
- **B:** the same, with reaction mass at 60 instead of 40. More pressure to coast, and a price nearer to what it costs to make. The far run beats a
  stretched near one as often as before from Ceres, but less often from Isidis (49% instead of 77%) and Venus (61% instead of 76%).
- **C:** a tank of 30 t. Far ships must coast: Stickney takes about 8 hours. A firm wall, no fast courier.
- **D:** a drive of 0.3 g with a booster to buy. Nearly the same hours as the coast, but a beginner without the booster has slow short hops.
- *Later:* A to B is one number. C and D touch every ship and every text about fuel.

**Q-54-3. May the game invent small ports on the same orbit as a big one?** *Ruled: A.* Palermo Gardens (Ceres), Marcia Drift (Vesta) and Olbers Reach (Pallas).
Kirkwood already works so.
- **A:** yes, all three.
- **B:** only Kirkwood. Then Vesta and the far side have almost no day play: a paying run under two hours 7% of the time at Vesta and 1 to 3% at
  Pallas.
- *Later:* easy to add, awkward to remove once players live there.

**Q-54-4. In which order do the ports open?** *Ruled: A.*
- **A:** Stickney-Luna route, Kirkwood, Vesta, Palermo, Venus, Marcia, Pallas with Olbers, Juno with Hygiea.
- **B:** Vesta first, because it is close now and drifts away for most of 37 real weeks. The first day trade then has an end date, and the tour has no
  lasting near port.
- **C:** the far side before Venus. The owner named it; Venus gives more day play for less work.
- *Later:* the order can change at any step, but Vesta's close weeks do not wait.

**Q-54-14. Who runs Vesta, and why did the Pallas trade stop?** *Ruled: A.* Canon gives the Syndicate the metals of Vesta and Pallas, and the Registry the open
ground at Rheasilvia. No text says who runs a town there, or why the trade stopped.
- **A:** the town belongs to independent claim-holders under Registry paper, with the Syndicate buying them out. The Pallas trade stopped over a quarrel
  that players can end, and that opens the port.
- **B:** a Syndicate town at Vesta, or a plain opening at Pallas.
- *Later:* lore, hard to take back once told.

**Q-54-12. Is the new tour right?** *Ruled: A.* Its order is choose, then fuel. A run passes if it sold for more than it cost, even if fuel ate the profit; the bill
says so.
- **A:** yes, and it waits for Kirkwood.
- **B:** ship it now, with "the nearest ports there are", 4 to 6 hours away on most days.
- **C:** fail a run that lost money after fuel.
- *Later:* cheap.

**Q-54-8. May yard goods leave Stickney straight for Luna?** *Ruled: A.* Today the lore gives no such route.
- **A:** yes. Concord goods still enter Mars in bond at Voltaire; Martian fittings may leave from the yard.
- **B:** only by way of Voltaire. It keeps the text and costs a stop.
- *Later:* cheap. A route, a help page, and the test that lists the routes.

### 9.2 Taken as proposed unless you object

| | Default (A) | The other choice | Later |
|---|---|---|---|
| **Q-54-2** Wage for distance | 350 cr an hour for a full hold, on top of a fixed 1,500 a trip | 200: enough for an owner, but a new captain at Ceres has a night run worth taking on 17% of nights. 500: richer nights; it does not beat a chain of near hops either. The 1,500 may be smaller if short hops pay too well. | one number |
| **Q-54-5** Bids | may fall below the authored price, and move a little each IC day; the 5% a week stays | authored price as a floor: near pairs then keep more of their premium than the 26% that is left on ice now | moderate |
| **Q-54-6** Delivery slip | yes, after the first slice | no: about 1 trip in 75 loses money at the proposed demand, and the cargo stays aboard | moderate; a new record |
| **Q-54-7** Demand | 240 t a real day for each active captain in all, and at each near port one load in and one out for each | fixed amounts set by hand: a machine earns over 10,000 a day when few play | numbers |
| **Q-54-9** Alloy at Ceres | **waits**; proposed: the public works stop smelting it, and the loop without a flight ends. Until then Ceres keeps smelting, and the quest about it stays true. | keep it, with Ceres's alloy bid under the local cost of making it | cheap; check Dov's milling quest |
| **Q-54-10** Titan | a prize with a small daily intake | an ordinary far port, or as today at about 40,000 cr a trip | numbers |
| **Q-54-11** Bulk food | a new good without a family, from about 320 cr a tonne; only houses turn it into provisions | trade provisions, at 2,500 cr a tonne too dear for thin margins | moderate once lots exist |
| **Q-54-13** Sailing plan | stays at 16 orders, three or four legs | more orders | easy to raise, hard to lower |
| **Q-54-15** News | Vesta, Pallas and Venus publish the hourly bulletin, though canon gives them no relay; a note to the player's device on docking, off until turned on | late news from there, and no notes | cheap |

## 10. Units of work

One lane file, so units that touch it go one after another. Each lane change needs a new lane version and digest. Port sizes are from ports already
built: the Isidis pattern is 5 rooms and about 1,350 added lines; the Aitken pattern is 12 rooms and about 3,000.

**The first slice that can be played: DP.1 to DP.5.** A captain at Ceres picks an evening hop to Kirkwood and a night run to Stickney from one list,
goes on to Luna in the morning, and learns it from the tour.

| Unit | What | Waits on |
|---|---|---|
| **DP.1 Honest figures** | loaded times in every panel; all destinations of a good; no BEST SELL; loop finders check every leg's route | - |
| **DP.2 The coast** | burn, coast, burn in the planner; `arrive=` and `fuel=` for plans and departures; the ticket records it; the other hulls; a check of the server's hours against §3 | - |
| **DP.3 The runs list and the row of days** | one server answer for all ports and any two ports; the three clients; the "Tonight" form; both show the room left at the buyer | DP.1, DP.2 |
| **DP.4 Routes, producers and consumers** | Stickney to Luna; a bid for heavy fittings at Aitken with a daily use and a purse; producers for goods that run dry; a daily use for the four rows of §2 that fill once; fuel and ice mills sized; Titan's intake | - |
| **DP.5 Kirkwood market, and tour steps 6 to 8** | three more rooms and three or four people (2 rooms exist); salvage lots with a daily output and their buyer at Ceres, a condition for opening; hand-set prices near §5.2; room for one load in and one out a real day for each captain expected; the new quest objectives; room set aside for step 8; the price on the trade receipt; the passage receipt | DP.2 to DP.4 |
| **DP.6 The simulator in the tree** | the price simulation as a tool that reads the lane and the server's planner; the acceptance figures of §5.4 to §5.6 as its report, with the test of the evening at Ceres and the time for emergency bids | DP.2 |
| **DP.7 The price law** | §5.2, daily steps, the faucet at the price paid, emergency bids by stock, the sweep of sellers' cash with its money test, haulers by need and by number of ports | DP.6, Q-54-2, Q-54-5, Q-54-7 |
| **DP.8 Vesta Landing** | a full port; the Assay House; the Carrying Company's home. It lands with DP.7. | DP.4 |
| **DP.9 The delivery slip** | the promise at departure | DP.7, Q-54-6 |
| **DP.10 Palermo Gardens and bulk food** | a small port and the new good | DP.8, Q-54-11 |
| **DP.11 Jobs by the sky** | house hauls, season orders, the log of ports, notes on arrival | DP.7, Q-54-15 |
| **DP.12 Venus** | a full port in orbit; composites | DP.10 |
| **DP.13 Marcia Drift** | a small port | DP.8 |
| **DP.14 Pallas and Olbers Reach** | a full port and a small one, opened together | DP.12 |
| **DP.15 Juno and Hygiea** | two middling ports of about 8 rooms | DP.14 |
| **DP.16 Old times in texts** | sweep lines that still speak of weeks and months, and throttle advice for Titan | DP.2 |

Two notes on order:
- **Players should judge the game after DP.10** and before the larger ports are built.
- **Before the first new port,** the theme of a station's walls and light should move from code (`StationWorldController.cs:775`) into its content
  file. Then each port can look its own way without a code change.

**Backburner** (the owner, 2026-12-28; not a priority, and in no unit above):
- **Weightless while she coasts.** With the drive off there is no "down". Aboard a coasting ship a captain floats through the rooms and does not walk;
  the burn and the braking put their feet back on the deck. It needs the phase of the flight (DP.2) and a way to move through a ship without a floor.

## 11. What was not checked

**The game was not run.** No figure in this document comes from a live server. The coast is new physics: no server figure for it exists. DP.2 must
confirm the hours and the fuel before prices are set by them.

**The simulation is a comparison, not a forecast.**
- Its ten ports and its trade table are guesses. Trust the order of the rules, not the incomes.
- Its captains know every price, never talk, and carry at most two goods.
- It leaves out the Co-op's share, crew pay, duties, berths, mining, passengers and works. It gives every port endless fuel.
- Its Kirkwood sold metals, which §4.3 does not give it, except in the test of near-port demand, where it sold salvage lots at guessed figures. Without
  either, Kirkwood's worth to a planner fell by nine tenths.
- It ran from one random seed and one starting date, for 4 to 16 real weeks; only the comparison with 40 captains ran from three. The five proposed
  ports that it lacks were tested only for flight and pay, in the calculations of §4.4 and §5.4.
- The calculations of §4.4 and §5.4 leave out the detour around the Sun. The simulation and §3 include it. Venus is affected most.
- In those calculations every port may supply every other. Titan's cheap ice then pulls Stickney's ice bid down to 159. With listed routes only, as in
  §5.3, it is 172. That is why the night run in §0 nets less than the one in §5.3.

**Rules not simulated:** the smaller wage for hops under half an hour, demand that follows the number of captains, the sweep of sellers' cash, and the
cap by local making cost.

**Read, not run:** the refining loop at Ceres; how an encounter treats a ship that coasts; whether the trade receipt can take a price without breaking
old records.

**Missing facts.** Juno, Hygiea and Venus have no gravity, size or ground data in the lane, and Pallas has no ground table, so there can be no mining
there yet. Palermo, Marcia and Olbers need body entries.

**Work in flight.** The specialist shops, the texts for destinations, Dov's milling quest and the mineral test at Ahuna are on other branches and were
not compared with this document.
