# The desks: facts for boards 9 to 13, 34 and 35

Part of [the brief](README.md). Sample values come from recorded frames of the server or from the content, read at `2198fab05` on 2026-12-29 and checked a second time. Names in `code` are fields of the feeds in [08-panel-feeds.md](../08-panel-feeds.md).

**One rule for time:** the player reads real time first and time of the game in brackets. One day of the game is one real hour.

## Board 9a. Works: the pattern for a section
**What it is for** One layout that serves Refining, Munitions, Parts, Modules, Light yard and Heavy yard. The player picks a recipe, sees what an order takes, books it, supplies it and collects the result. It is the "Works & yard" tab of the port terminal.

**Must show**
- The fronts: "Yard Maintenance Spine", works, 2 of 2 slots free, booking fee 847.00cr. "Yard Observation Gallery", heavy yard, 2 of 2 free, booking fee 1631.00cr (`facilities.works`, `facilities.yard`: `free_slots`, `max_slots`, `booking_fee_text`, `is_heavy_yard`).
- Open orders: 1 of 16 (`open_contract_count`, `max_open_contracts`).
- Catalog rows (`recipes.works.rows`, 29; `recipes.yard.rows`, 17). Counts by section: Refining 5, Munitions 8, Parts 13, Modules 3, Light yard 6, Heavy yard 11.
  - Fittings: 5 structural alloy stock + 1 carbon ore -> 5 yard fittings. Fee 265.00cr, 1 IC day.
  - Hauler power plant: 25 alloy stock + 8 fittings + 2 carbon ore -> 1 plant. Fee 21165.00cr, 20 IC days.
  - Mk2 biped hull kit: **8 inputs** (longest bill), heavy yard, fee 6115.00cr, 3 IC days.
- Quantity in runs, with the most that one order takes (`max_order_qty`): for example 100 for refining, 32 for modules, 6 for the light power plant, 3 for the pods and the machine gun mount, 1 for every hull. It is a value of each recipe, not of a section.
- Quote (`recipes.*.rows[0].quote`), recorded for a Dray hull, which belongs to the Light yard: 163 alloy stock, 55 yard fittings, 1 hauler power plant. Fee 24459.00cr, booking fee 1631.00cr, 12 IC days, 288 units of work.
- Optional second price in the quote (`fund`): "For Meridiani, from its treasury: 165582.00cr", 32 IC days.
- Order card (`orders.rows`): "Order 170: fittings x1 at the works", "booked, short 1 of carbon ore, run-of-mine" (`phase_text`), fee 265.00cr, booking fee 847.00cr.
- Bill lines on the card (`bill`): alloy stock 5 of 5; carbon ore 0 of 1, "Stickney Yards can list 1 for you, for 60.00cr" (`next_purchase`).
- Progress (`progress_units` of `total_units`: 0 of 6) and free storage left (`storage_grace_remaining_ic_secs`; `storage_grace_ic_days` is 28).

**Acts**
- Quote -> asks for the bill and the price of so many runs. Spends nothing.
- Book -> books the order. **Second press**; the armed text names both fees and the days.
- Fund -> an organization orders the hull for itself. **Second press.**
- List it / Pay bill -> gets one missing good. **Second press.** "List it" only makes the port offer the good to you; the next purchase pays.
- Deliver -> hands over what your docked hold has. One press. Off in the sample: "That hold carries none of order 170's short bill goods."
- Collect (Commission for a hull) -> into your docked hold. One press. Off: "No hold of yours is docked here."
- Collect all (n) -> appears when two or more orders are ready.
- Cancel -> **second press**: "lose the booking fee of 847.00cr", plus the work done if it runs.
- Show / Hide finished orders.

**States to draw**
- Catalog with one recipe picked and its quote beside it.
- Order: booked and short; supplied, waiting for a slot; running ("2 of 12 work units"); ready to collect with free storage left; storage now costs money.
- Armed Book button, then "Sent" until the server answers.
- Quote refused: "One order takes 1 to 100 runs."
- Order at another port: readable, no buttons.
- Fee risen: a warning that the order will be canceled and everything comes back.
- No order yet; loading; "There is no works and no yard here."

**Limits**
- One IC day is one real hour (`ic_rate` 24). Show both, or the player misreads "12 IC days".
- Fees and days are rounded per order. Never multiply the figure of one run.
- The feed has no profit figure. Margins are worked out on the client "before works fee" and must say so.
- Reasons for a closed button are server sentences of up to two lines. Leave room; there is no tooltip component today.
- Ore chains (3) has another row shape: ore -> stage -> stage, with a value at each. Draw one row of it too. The bay and the core shop have boards of their own, and the mind sections move to the Minds window.

**Open question** Do open orders stand in every section or in one? Recommendation: one "Your orders" strip above the catalog in all six sections, since the 16 places are shared.

## Board 9b. Works: ship bay
**What it is for** Repairs, rearming, parts and scrap for a ship or a rig. The player opens it after a fight or before a run, with the hull docked or in a workshop.

**Must show**
- Hull list when there are several, each with its condition. Main sample (recorded): rig "OWP-ES-01" (#588), "unarmed, needs repair" (`condition`, `needs_repair`).
- Where she stands: a workshop at 1.2 times the base labor rate, berthed in "Dockmaster's Office" (`facility.multiplier_permille`, `berthed`). Your right: "title (everything)" (`right.text`).
- Work list (`quote.jobs`), each with labor, part price and time:
  - armor hull 1380.00cr, 11h30 (off)
  - unjam cannon 240.00cr, 2h00 (on)
  - replace machine_gun 480.00cr and 2500.00cr for the part, 4h00 (off)
  - rearm cannon, 24 of 105 mm HE rounds, 7.20cr, 0h30 (off)
- All the work: 6011.20cr, 29h42 (`quote.total`). It draws 24 rounds, 1 yard fittings and 2 alloy stock from the hold (`quote.draws`).
- Sections as bars (`sections`): hull 200/1350, turret 150/1080, left track 100/220, right track 100/220, engine 120/120.
- Parts (`components`): cannon jammed 0/24 rounds, new one 28000.00cr; machine_gun destroyed, new one 2500.00cr; power intact; visual sensor intact.
- Magazines of a ship (`magazines`), sample Passenger Moth: pdc_dorsal 2000/2000, pdc_ventral 2000/2000 point-defense rounds.
- Work under way (`last_order`), sample Salt Moth: "Order 1 in a workshop for 950.00cr: open, done in 1h58 IC time", jobs "armor bow" and "fit drive with a part".
- Scrap value 33010.00cr (`scrap.credit_text`).

**Acts**
- Order (one job) -> **second press**, shows price and time.
- Pick on several jobs, then "Order the picked (2)" -> one order. **Second press.**
- Order all -> **second press.** Off: "The workshop has no coaxial machine gun in its stores; +market/list the yard, or bring one in the hold."
- Fit -> uses a loose part from the hold; you pay labor only. **Second press.**
- Strip -> takes a part off into the hold. **Second press.**
- Cancel -> the fee goes back to whoever paid it. **Second press.**
- Berth / Stow in Salt Moth -> out of, or back into, a carrier's bay. One press.
- Return bale -> sells loose repair material. **Second press.** Off: "Her bale holds nothing to return."
- Scrap -> "Break her up for good". **Second press**; keep it away from the repair buttons.

**States to draw**
- Damaged rig: a long list where most buttons are off, each with its reason.
- Work under way: only Cancel is on, everything else says "held for work in progress".
- Healthy ship: "Nothing needs doing." Sample Passenger Moth: drive 250/250, hold 570/570.
- Two or three jobs picked, with one price.
- Away from port: her crew works, "no fee", and some jobs say "only in a workshop".
- No hull here: "No ship and no rig of yours is here."
- Salvaged hull: "At your risk: the claim on her is open, and a failed claim repays nothing."

**Limits**
- Bay times are hours of the game: 11h30 is about 29 real minutes. Lead with the real time.
- The sum of job prices is not the price of an order. When two jobs load the same rounds, the price of the two together is unknown.
- A section reads "intact" while its armor is gone. Judge by the points, not the word.
- Only the first hull in the list comes with all her data; the others need a press and a short wait.
- Only an owner may scrap or strip. A chartered pilot reads "Only the hull's title holder may scrap it."
- Section and part names are raw words (`left_track`, `pdc_dorsal`). Draw them as plain labels.

**Open question** A picture of the hull, or lists? Recommendation: lists with bars. No bay art was found, and the list must serve every ship and rig.

## Board 10a. Money desk
**What it is for** What the player has, what is set aside, what they owe, and what waits for a signature. Today it hides behind the tab "24W HISTORY", then "Treasury" or "Assets", then "Vaults".

**Must show**
- Credit line (`credit`): 23493.00cr available, 997.00cr set aside, 24490.00cr in all.
- Accounts (`accounts.rows`): #43 Captain, own. #47 Larkline/root, 50000.00cr, "You may not pay from it" (`may_spend` false).
- Waits for you (`approvals`): Purser asks for 12500.00cr from account #47 to Captain; 1 of 2 signatures; lapses in about 24 real hours.
- Set aside (`holds`): #12, 847.00cr, "booking fee of works order 170". #16, 150.00cr for Purser, "the berth at Ceres".
- Debts (`obligations`): #52, 5.00cr to Stickney Yards, for the berth, every IC day, due in 23 IC hours.
- Contracts (`contracts`, 4): #18 "Letters to Ceres", offered, you get 200.00cr. #19 "market sale #7 to bid #87", active, you get 260.00cr, 0 of 2 conditions met.
- Assets (`assets`): "sextant" (#835), on loan to Mate for "the night watch", 2 claims on it, reported stolen.
- Loans of ships and rigs (`unit_grants` of `port.fleet`): grant #7, Operate Crew on OWP-TV-01, Captain to Mate.
- Vaults (`vaults`): "FPC-D-0403 hold" of the Passenger Moth; "Order 170 escrow"; "locker at ceres" with a ring (#836) in it.
- Cargo of a lost ship (`lots` with `lost_ship_id`): Grey Tern, last seen at Ceres Freeport, 2 lots of 2 metal concentrate, grade 2.

**Acts** (**second press** unless noted)
- Pay -> from one account into another. Set aside -> holds money for somebody.
- Approve / Deny a request.
- Release / Take it, on a hold. Off on #12: "it is released when that is settled and by nothing else."
- Pay now, on a debt. Off on #52: "#52 is taken from your account when it falls due."
- For a debt owed to you: Advance, Reinstate, Forgive.
- Contract: Accept, Attest, Dispute, Agree to settle, Agree to refund, Cancel. Show only those of its state.
- Asset: Assign (one press; second press when somebody loses it), Unassign, Put into a vault (one press).
- Lend a ship or rig, for one of five uses; Revoke. Check access -> the answer comes in the log.
- Vault: Withdraw (one press), Close. Off: "That is Passenger Moth's hold. It stays with the ship, empty or not."
- Bring in lost cargo -> into "locker at ceres".

**States to draw**
- Overview: balance on top, then only what needs the player (a signature, an offered contract, a debt).
- Nothing waits: "No payment waits for your signature.", "No money is set aside."
- A delinquent debt (red).
- The pay form: empty, filled, armed with amount and both accounts, refused.
- A contract with long condition text; one condition in the sample is over 100 characters. Cut it, with a way to open it.
- An organization's rows beside your own, clearly marked as not yours.

**Limits**
- "Loans" here are rights to use a ship or rig, and things lent out. There is no borrowing of money.
- Never call a thing "clear" or "not stolen". Some reports are secret, and the feed does not tell.
- Escrow of a contract has no button.
- A recorded debt that is paid by hand: not found in the samples.
- Server amounts read "23493.00cr", without a thousands mark. The client may format them from the `_minor` number, but must not drop cents.

**Open question** One page or a sidebar? Recommendation: a sidebar as in Works (Overview, Accounts, Debts, Contracts, Assets and loans, Vaults), opening on Overview with a count of what waits.

## Board 10b. Market desk
**What it is for** The trader's own book and the price record of this port. It is for posting offers and for judging whether a price is good, not for a quick purchase, which stays on Exchange.

**Must show**
- Good picker: 20 goods today, from Volatiles and Metals to Torpedo and Decoy.
- House prices by IC week (`market_history`), one ask and one bid line, up to 24 weeks. Structural alloy stock at Stickney: ask 450.00cr, bid 449.00cr.
- Order book here (`order_depth`), same good: ask 450.00cr x 6,989; bid 449.00cr x 10; last sale 450.00cr; traded in 7 days 4500.00cr; one whole lot, 20 of grade 4 at 300.00cr each.
- Bids that a buyer cannot pay in full: water ice, 200.00cr, takes 3,023 now and wants 6,577 more (`funded_qty`, `unfunded_qty`).
- Your listings (`my_listings`, 1 of 32): ask #88, 20 structural alloy stock at 300.00cr, Stickney Yards, 14 real days left.
- Your orders (`my_orders`): #6, 1 alloy stock, 450.00cr, open; #4, settled.
- Sales that wait for their goods (`my_sales`): #7, 1 metal concentrate for 280.00cr.
- Lots (`lots`): 4 metal concentrate, grade 4, in "FPC-D-0403 hold", twice (they can be merged); 20 alloy stock, grade 4, held by a listing.
- Locker at this port (`locker` of `port.trade`): not open; 20 t and 40 m³; 1.00cr per tonne per IC day.

**Acts**
- Post ask -> lot, price each, days, private buyer, other market. **Second press**, naming the listing fee: 1%, at least 10.00cr.
- Undercut / Match ask / Match bid -> fills in the price only.
- Post bid -> good, quantity, price, days, private seller, market. **Second press**: holds the whole price at once, plus the fee.
- Withdraw -> ends a listing and loses its fee. **Second press.**
- Accept quote -> pays the order. **Second press.** Off when short of credits. "Accept all (n)" from two up.
- Ask again -> asks for the hand-over of a sale once more. **Second press**; pays nothing.
- Split off, Merge with n alike, Crystallize (makes a lot out of loose goods) -> one press. Dissolve a lot -> **second press.**
- Open locker -> one press.
- Buy on Exchange / Sell held -> jumps to the Exchange tab on that good.

**States to draw**
- One good: chart, book, and your own rows for it.
- One week of data only. Every good in the recorded frame has a single week, so this is the normal state of a young world.
- One-sided goods: metal concentrate has bids only, 30 mm AP rounds have asks only.
- Post forms: empty, valid with its fee, armed, refused. Bid without a locker: "Open a Port Locker here first".
- Away from a port: "Past prices are kept at a port. You stand at none."
- Another port chosen: only the daily bulletin, one bid and one ask with its age. No chart, no depth.
- "You have nothing listed.", loading, too many requests.

**Limits**
- An IC week is 7 real hours, so 24 weeks are about 7 real days. The volume window and the listing days are real days. Label both clocks.
- A lot is sold whole. Private offers are not in the public book.
- A bid delivers into a locker, never into a hold.
- No recorded chart with many weeks was found. Mark any drawn curve as invented.
- The client prints "buy" and "sell" signals today. They compare with an average and are no forecast.

**Open question** Where do "your listings" and "your orders" live? Recommendation: the first section of this desk, with a count on its tab; the chart is second.

## Board 11. Jobs and crew
**What it is for** Paid work posted at a port, the player's jobs in hand, hired crew, passengers and salvage. It is the "Jobs & crew" tab of the port terminal.

**Must show**
- Board (`port.jobs` `board`, 9 rows in the sample). One row holds kind, what, where it ends, pay, bond, time limit and poster:
  - Haul 19: 3 metal concentrate to Stickney Yards, 200.00cr (66.66cr a tonne), bond 150.00cr, 3000 kg and 1200 L, from Shipper.
  - Retrieval #585: bring OWP-TV-08 to Ceres Freeport, 20000.00cr, bond 4000.00cr, "She lies elsewhere".
  - Escort 20: Ceres Freeport to Stickney Yards, 300.00cr. It lists your hulls: Sentry can, OWP-TV-02 cannot.
  - Survey kerwan-f: block F of Kerwan Floor, 256 pockets, 500.00cr.
  - Passage #805: Nadia Okafor-Sato to Stickney Yards, 300.00cr, to be agreed.
  - Crew #836: Hand, a rating for mining and technician, asks 10.00cr an IC day.
- Time limit: 28 IC days from taking it (`term`), which is 28 real hours.
- In hand (`work`, 4): Haul 18 "aboard, held for the job"; Escort 2 "taken, waiting for her journey"; Survey ahuna-a 0 of 256 pockets; Retrieval #564 "taken". Time left: 27 IC days.
- For hire in this room (`crew_for_hire`): Rook Adeyemi, rating, combat, 10.00cr an IC day; Sana Okonkwo, officer, mining and recovery, 20.00cr.
- Your crew (`crew`): Ilya Mendes, rating, mining and recovery, in port at Ceres Freeport, 0.00cr owed.
- Passengers (`passengers` of `port.fleet`): Leila Mensah-Kovács to Ceres Freeport, fare 350.00cr held until arrival, aboard the Passenger Moth.
- Salvage (`salvage`, `used_hulls` of `port.operations`): Belt Raider, claim filed, contract #12; for sale OWP-TV-02, 21415.00cr from Tycho Mutual Assurance & Salvage.

**Acts**
- Filters: All, Haulage, Escort, Survey, Retrieval, Passage, Crew; a separate switch "Only what I can take"; whose board (here, Ceres, Stickney, Luna, Deimos, Isidis, Titan).
- Take -> **second press**: names the pay and "leave a bond of 150.00cr". An escort is taken with one named hull.
- Ask fare -> asks what the passenger pays. Page -> starts a message. One press each.
- Deliver haul -> one press. Off: "Your hull is not docked at Stickney Yards, the haul's destination."
- Withdraw a posted job / Give up a survey -> **second press.**
- Post haul: good, quantity, fee, declared value, destination, organization. Post escort: a passage, a posted haul, or a field site. **Second press.**
- Hire, Discharge -> **second press.** Board, Unseat -> one press.
- Invite aboard -> one press. Cancel passage -> **second press.** Off: "Cancel before departure, alongside the original port."
- File claim, Contest, Buy hull, Post a retrieval, Authorize somebody, Hand over evidence -> **second press.** Read black box -> one press.

**States to draw**
- Board with takeable and closed rows. Closed: "Your account already has an unfinished survey commission."
- Jobs in hand with a deadline; one that can be delivered now; one whose time is over.
- Post haul blocked: "No Port Locker open here (+haul ships from your locker)." with a fix button "Open locker". Also ready, and short of goods.
- Empty: "No job is posted here.", "You can take none of these jobs now.", "Nobody here is for hire."
- Crew captured or with wages owed; "You are not at a market. Choose whose board to read."

**Limits**
- **The post forms have no destination field today.** They silently use the port picked on the Sailing tab. The new form must show and set it.
- A haul ships from your locker, never from the hold, so at most 20 t and 40 m³.
- The board shows at most 32 jobs, already sorted: what they can take, then by the time left. Jobs for the planned port may come first; add no "best" mark.
- "For hire" is only the room where the player stands.
- The "Medical" button prints the player's condition in the log. It belongs to the Dossier.

**Open question** One long list or parts? Recommendation: a sidebar with Board, In hand (count), Crew, Passengers, Salvage and Post a job, with filters on Board only.

## Board 12. Dossier additions
**What it is for** What the first Dossier board left out: the player's own words, their physical condition, a clear reset of the look, and the tabs Space fit, Ground rigs and Sheet.

**Must show**
- Two texts, in the order others read them: first the game's line (`self_line`), then the player's own description, a box of up to 8,000 characters. Sample line: "Blue eyes, fair skin and dark brown hair. Wears a steel blue pressure suit and a backpack."
- Look status: "PREVIEW ONLY. Press SAVE to keep this look." / "SAVING..." / "SAVED. This is the look others see."
- Condition (`crew_status` of `port.fleet`). Healthy: "You are fit." Hurt: "You are injured", in processing at Ceres Freeport and free in about 25 IC hours, under treatment and fit again in about 24 IC hours.
- License (`license`): in force, 168 IC days for 2500.00cr, grace of 28.
- **Space fit** (`space.cockpit`), Salt Moth: hull 91%, 4 decoys, emissions COMBAT, point defense MAN. Mounts: laser_dorsal and laser_ventral ready; pdc_dorsal and pdc_ventral ready, 2000 rounds each.
- **Ground rigs**, own rig (`rigs` of `port.operations`): OWP-TV-01, slot 1, out at Ahuna Flank, charge 100%, hopper 0 of 12 t, posture return, lease 1400.00cr with a deposit of 5000.00cr.
- **Ground rigs**, simulator unit (`tactics.cockpit`), only during a match: RA, line tank, match 7, cannon 14/20 rounds, machine gun 380/500, heat 40 of 100.
- **Sheet** (`tacsim.sheet`): Name, Callsign, Concept; Gunnery, Piloting, Sensors as dots from 1 to 5; approval state. Every rating starts at 1. A recorded sheet with values: not found.

**Acts**
- Save look. Save description -> on only when the text changed.
- Revert -> back to the saved look. New button; one press, nothing is sent.
- Remove my look -> deletes the saved look and the game's line on the server. Today this is "RESET", on **one** press. Draw it apart from Save, with a **second press.**
- Request extraction -> **second press**: "your unit, its cargo and its log stay where they are". Off: "You are not stranded: extraction is for a character left in a hull that cannot bring them home."
- Buy / Extend license, 2500.00cr -> **second press.**
- Step out of character / Return to character -> one button by state.
- Space fit: Scan, emissions Ghost, emissions Standard. Off sample: "Your bridge station (tactical) does not control the movement channel."

**States to draw**
- Description: empty ("You have written none."), edited and not saved, saved, very long.
- No saved look: "None, as you have no saved look."
- Condition: fit (one quiet line); injured and in treatment; stranded with the button on; held captive.
- Space fit in port: empty today ("No live mount frames received yet").
- Ground rigs: no rig; a rig out; a match running.
- Sheet not received; sheet pending approval.

**Limits**
- A line break in the description becomes a space. Do not promise paragraphs.
- The game's line covers the **saved** look only. A line for an unsaved look needs a client copy of the wording.
- Sheet has no health, experience or money by design, and the game sends no vitals for a character. Staff fields (certifications, reputation) are not shown to players.
- Raw words such as "Waiting for live *.sheet frame" must go. Say "guns" or "mounts" in titles.
- Keys taken: C Sheet, I Cargo, J Journal, M Chart, G Ground, N Nav, O Social, L World, T Contacts, F10 Minds.

**Open question** What does Space fit show in port? Recommendation: her mounts and magazines from the ship bay (sample: pdc_dorsal 2000/2000), and live state only in space.

## Board 13. Cargo window
**What it is for** What is aboard, what it cost, who pays for it, and the port locker. It opens with the key I, anywhere.

**Must show**
- Header: ship, port, age of the price bulletin, credits. Sample: Salt Moth, Ceres Freeport, 25000.00cr.
- Four gauges (`ship.stowage`): hold mass of 100 t, volume of 120 m³, tank of 80 t, stores of 120 crew-days. Give each its number.
- A hold bar cut by good, with free space.
- A row per good (`stowage.items`): metal concentrate, 3 t, 3000 kg, 1200 L, paid 200.00cr/t, 600.00cr in all.
- Where the cost came from (`cost_source`): bought, mined, mixed or unknown.
- What sells here (`bid_here`): "Sells here: 70.00cr/t" (from a test feed, not a recorded server frame).
- Published prices for the picked good (`market_bulletins.by_good`): Stickney Yards bids 280.00cr for 2,142; Aitken Highport 270.00cr for 800; Ceres Freeport asks 200.00cr.
- What each port pays for this cargo, before fuel, with the flight time. Nearest first.
- Locker (`locker`): not open; 20 t, 40 m³, 1.00cr per tonne per IC day. A recorded locker with goods in it: not found.
- Two flags: goods sold but not yet handed over (`handing_over_qty`), and goods that may not move (`movable_qty` below `qty`).

**Acts**
- Sell n (+cr) -> sells into the bid here. One press. Off under way and while docking.
- Top up fuel / Top up stores / Both -> **second press** with the total.
- Stash / Load, Stow all / Load all -> moves goods between hold and locker. One press.
- Open locker -> one press. Check debts -> shown when rent is owed.
- Plot course -> opens the sailing plan for that port. Exchange, Works, Jobs -> jump there.
- Filters All, Cargo, Supplies, Ores, Parts; "Sells here"; search; sort by value, profit, mass or name.

**States to draw**
- Full chartered hold: 51 t metal ore that sells here at 70.00cr/t, and 35 t metal concentrate that does not (test feed).
- Charter lock: "Cargo on a Co-op charter is sold from the ship, so the Co-op gets its share. It cannot go into a locker." Show the reason once and no stash buttons.
- Nearly empty: 3 t of 100. Also fully empty, with a hint of what to do.
- Locker: not open; open, with both lists side by side; rent owed; not known.
- Under way: read-only, no sales and no top-up.
- Cost unknown; sale sent and waiting; no ship.

**Limits**
- Units differ. Ammunition counts in rounds and boxes, provisions in crew-days. Never print "t" for all.
- Prices elsewhere come from the daily bulletin and have an age. They are no promise.
- Port houses buy only from a docked hold. Only a player's bid takes goods from a locker.
- No command to throw cargo overboard was found. Draw none.
- The ore-ready Dray-P has an 86 t hold, so gauges must take other limits.

**Open question** Today's window says "Best Offer" and "Est. Best Value". The ruling is that no run is marked best, and flights are never hidden. Recommendation: drop both. Keep the plain port list, nearest first, each with price, wanted amount and flight time.

---

## Board 34. Core shop

**What it is for** The Basin fitting shop in the Visiting Berth Gallery builds, fits, buys and trades the cores that a ship's mind runs on. It is a section of the Works tab today.

**Must show** (recorded, `port.industry` `core_shop`)
- Three classes: I, 3000.00cr, 24 game hours (1 real hour). II, 8000.00cr, 48 game hours. III, 25000.00cr, 96 game hours.
- The player's cores: "Reserved Mind core", class II, #902.
- Fitting: 100.00cr and 2 game hours, into the Salt Moth.
- Offers between players: #902 to Core Buyer for 90.00cr. The seller gets 86.40cr after 0.90cr levy and 2.70cr for the shop.
- Work under way, when there is some.

**Acts**
- Buy a core, Fit, Offer to a player, Accept an offer -> **second press**, with the price.
- Sell to the shop, Withdraw an offer.

**States to draw**
- Class III off: "A Class III core is built only for a registered end user; +enduser/apply registers you." Give it a way to the register.
- Sale off: "The fitting shop cannot pay for that core just now."
- No core owned. A core being built. No shop at this port.

**Limits** The register of end users is in World affairs (board 27). Link to it.

---

## Board 35. Captives, posture and declared operations

**What it is for** Three small sections of the Works tab that belong to the ship and not to a port: who is held aboard, what the ship does when nobody flies her, and operations that an organization has declared.

**Must show**
- Captives (recorded, `port.fleet` `captives`): Ash, fit, held aboard the Passenger Moth, would be let go at Stickney Yards. Birch, aboard the Red Moth, would be let go into her own carrier. Yara cannot be let go here.
- Posture of a ship, as a sentence: "a mind flies her on RETURN."
- An operation, such as "hold the refinery", with its seats.

**Acts**
- Release -> **second press**, with where the person goes.
- Set the posture. Launch a rig with a mind.

**States to draw**
- Release off: "Yara has no way off this ground; hand them over at a port."
- Nobody held. No operation declared.

**Open question** Where do they live? Recommendation: captives and posture in the Dossier's ship tab, operations in the Squad window (board 26). The atlas and the world clock go to the Nav directory. The advisors name winners, so they go.
