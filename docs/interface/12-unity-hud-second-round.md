# 12 — The Unity HUD redesign: the second round of boards

**2026-12-29.** The design session answered batches 1 and 2 of [the brief](unity-hud-brief/README.md): 22 new boards, and changes to
all 13 of the first round. This page says what can be built, what has to be different from the drawing, and what comes next.
[11](11-unity-hud-assessment.md) stays the page for the rulings and the first round.

**How it was checked.** All 35 boards were rendered at 1600 by 900 in the real IBM Plex fonts. The design session had no web fonts and
could not check the fit of its text: nothing is cut off. Seven readers compared the boards with the brief, the feeds and the
code, and two more tried to refute what they found: of 97 findings, 79 stood, 17 stood in part, and one fell. Only the first
state of each board was looked at as a picture. The others were read in the source.

## 1. Verdict

The round is good and answers nearly all that was asked. No ruling is broken in a way that needs a new drawing of a whole
board. **The frame, the side panel, the Exchange and the chart can be built now**, with the changes of §3. Three parts of the
Sailing tab and the chart need one short drawing first (§4). The runs list needs the server unit DP.3 for its money columns, and
can ship its first step without them.

Works, Helm, Rig, Combat, Simulator and Dossier got the new frame and nothing else, as planned. **Do not build those six
from the present files.** Their rows in the correction table of the brief still stand, for batches 3 to 5.

## 2. Decisions taken

None of them changes a ruling. The owner can overrule each.

| # | Decision | Why |
|---|---|---|
| 1 | Esc on a question from the game sends nothing. The question goes back to its waiting card, and a button "Do not answer" says no. A question always arrives as a card | Today Esc counts as an answer: in a scene it abstains for good. The facts file said that the server waits for an answer. It does not |
| 2 | Reconnecting is not amber. A dashed ring and the word carry it, and every act that sends is off with the reason | Rule 6. The facts file was wrong |
| 3 | On the page `Filed plan`: Check is the first press, File the second, no Confirm and no countdown. "Tonight" has one press, `Add to the plan`, which leads there (§12) | The server already refuses a stale file |
| 4 | The runs list has a row for each trade run and one row for the mining grounds of a body | Ceres has six, all 4 minutes away |
| 5 | A belt gets the warning that nothing is held back for the way home, with the fuel left on arrival. Nothing more for now | As the brief says |
| 6 | The log search filters, as today. It does not jump from match to match | Nobody asked for jumping, and it costs more |

## 3. Build it so

### Frame and small windows

| Board | Drawn | Build |
|---|---|---|
| All with a window | "Esc Close" and "Esc Menu" at once | Menu loses its cap while a window is open |
| Esc menu | Quit over a fight says that the ship flies on | In a match: the unit goes to its mind, and BOARD takes it back. Quit sends `QUIT` first: a plain close leaves the character standing for 5 minutes |
| Offers | Two of eight kinds, in new words | One row form for all: subject, second line, figure. The words stay the shared ones of `offer_buttons.json`, split into parts for all three clients. "5 more" opens the list in place |
| Offers, header | "until 10:15" and "08:13 station time" beside a log in real time | Time left for an offer. The player's own time first in the header |
| Input row | Only Command is drawn | The mode stays until changed. Page shows "Page to <name>". A line with `+`, `@` or `/` is always a command |
| Quick actions | Four short entries | Up to nine with a quest step in front: two rows, short labels |
| Deck map | The Public Deck of Ceres | Draw the rooms of the floor from the pack, on any port and in the ship. Short names are in no data: wrap, or add a field |
| Update chip | 0.1.0 → 0.1.1 | There are no versions. "Update · 84 MB", with the build date. Add a failed state |
| Marks over people | A diamond on Main, a box elsewhere | The box for people, the diamond for places |
| Talk prompt | "Open her shop" | "Open shop". No feed says he or she, so no button and no label may |
| Main | "E Talk to Maren" at 11 m | E reaches 4.2 m. Farther away: the target frame with "Walk closer" |

### Talks, offers, questions

| Board | Drawn | Build |
|---|---|---|
| Quest in hand | Bare titles of its steps | One step row for offer, quest and Journal: each opens to its instructions, the next one by itself. The introduction behind "What this is about" |
| Closing words | A band of two lines, cut | The whole text as the first block that scrolls. Step 5 has 361 characters and an instruction |
| Quest, Journal | Neither scrolls | Head and foot stand, the rest scrolls. Real texts reach 1,230 characters. Never shorten the server's words |
| Checking | No way out | Refused: the server's line, and the button back. No answer after 5 seconds: Try again |
| Questions | One, with "Scene #12 asks" | Up to 32 can wait: nearest deadline first, "N more". The frame carries no scene, place or total time, so the title is "A question for you". Opening a window must never answer one |
| Shopkeeper | No sells, no readiness line | Sells in the same row as buys. The readiness line in the quest row. Keep 200 units for the talk |
| Tour finished | Dov's quest is offered from anywhere | The feed knows the offers of this room only. Leave the row out until the server sends it |
| Recover rig | "Ahuna Flank" on each step | The feed names the Exchange Hall. No place until the objective has a site |
| Recover rig | The red outline of an end | The filled amber button: it is the next step |
| Steps | Done, Recorded, Met, Ready | "Recorded" and "Ready" |
| License step | "Exchange Hall" and "Anywhere" | "Anywhere", from `objective.kind`, in one place for all windows |
| Journal, plan | "Once you depart she carries it out" | A filed plan runs by itself from its first order, also while the player is away. Title and state from `orders_plan` |
| Journal, charter | A countdown to its end | Right before the first departure only. After it: "ends after 7 real days without a departure" |
| Co-op desk | Signs with an empty name | Off: "Give the ship a name first." |

### Choosing a trip

| Board | Drawn | Build |
|---|---|---|
| Runs | Soonest flight beside the net of the 8 h arrival | All figures of a row belong to one arrival, and it is named |
| Runs | The reason for the hour never changes | It follows the time that the player has, and goes when the player picks another |
| Runs | "A night" leads to a plain draft | `Plan the night` on each run that can be planned opens Tonight, whatever time is picked. `A night` only sets the heads of the groups (§12) |
| Runs | One gain in green, long runs faded | One color for all gains. Nothing fades |
| Runs | "Sells here at 60" | That is the house's asking price. "Sells at" is the best bid, 50 |
| Runs, Tonight | Net figures | Of three different skies. Never use them as test values |
| Tonight | "9,085 cr at most" with "fill" | A fill without a price limit has no bound, so the page shows no sum. The fills stay without one all the same: a limit under the price of that hour keeps the ship at the berth all night. The server says at `Check` what the purchases can cost (§12) |
| Tonight | Unsold cargo holds the plan | It is passed over today. Needs a new `short=` behavior |
| Tonight | "The morning after" with amounts | The feed has sentences. Show them without a sum |
| Plan | A draft or the filed plan | Both can stand: the filed orders, and "To file" under them. See §4 |
| Plan | Fill and All for a buy of goods | All is for a sale, Fill for fuel and provisions |
| Plan | "Load for the way back" ranks nothing | Today it picks the best profit. Make it a list to pick from |
| Plan | UTC alone in the orders | `TacSimOwnTime.Said`, as today |
| Plan | No Skip on a row | Add it |
| Sailing | Transit duty 2% as a fact | Only while the Republic holds the lane. Show `duty_estimate_text` |
| Sailing | The sentence about later arrivals is fixed | It follows the pick, by the client's rule |
| Sailing | An hour more than 12 h away | The server asks for `go`. Send it with the second press |
| Exchange | No room, tank or stores | The one line of the Sailing board, and "Buys go to your locker here" without a ship |
| Exchange | Minerals and finds under For sale | Under Wanted: "22 bids at the Registry & Co-op Desk" |
| Exchange | No seller and no other prices | A second line in each row |
| In hold | Gains before the Co-op's share | `NetProceeds` less the cost. Nothing where the cost is not known |
| In hold | No blocked sale, no buyer for a part | `can_sell`, `sell_blocked_text`, `bid_here.qty` |
| Exchange | "Top up · 3,160 cr" without a trip | For the picked trip, by its name. No button without one |
| Exchange | "Prices still show aboard" | Aboard there are none, only the bulletin |
| Exchange | No search, no typed amount, no Refresh | All three exist today and stay |
| Spreads | A sort by a figure that no column shows | Add "An hour". Say "with a full hold, at the soonest arrival". Cut the load by cash |
| Exchange, Spreads | "Runs from here" | Built in cut 8, behind the pills. The button of a run reads `Add to the plan` in every window |
| Belts | "Time and fuel are not known" | They are: `port.passage` answers for a belt. The brief was wrong |
| Belts | Dead or missing buttons for Pallas and Saturn | "Undock for <belt>" by `port.passage`, "Go to the port near it" by the routes |
| Belts | Saturn pays in ice ore | Metal ore, by the class of its rocks |
| Chart | Rheasilvia Commons as a port | A mining site: 68 t out and 40 t held back, more than her tank |
| Chart | A site without fuel, stores or Queue depart | The card of a port, with survey, tenure and the way home |
| Chart | "2 t held back" for Ahuna | 1 t out and 1 t held back |
| Chart | "4 d" and "13 d" | Crew-days and real days. Say "crew-days" |
| Chart | "Puts a departure on her plan" | Say that she leaves at once, or what she waits for |
| All | "1 rig" in amber on the hull plan | Plain text |

## 4. One short drawing first

All three were drawn in the third round, and are built: 1 and 2 in cut 8 (§11), 3 in cut 7 (§10).

1. **Plan:** the filed orders with "To file" under them, and the three missing forms of the order builder: Sell, Wait for rigs, Depart.
   Depart is the largest: where to, when to leave, when to be there, the route, and the most fuel to burn.
2. **Sailing:** the open list "To" with its nine places, the layout for a landing site (one fuel bar in two parts, a button
   for the throttle that fits), a picked "At an hour", and the card under way with the time left and the hour of arrival.
3. **Chart:** the crowded case with 15 ports, labels of bodies that stand close, one card for ports and sites, and the view from a pad.
   Drawn as board C of the third round, and built in cut 7 (§10).

Each can be one more state of an existing board.

## 5. Server work

Nothing here holds up the next cuts.

| Item | For | Size |
|---|---|---|
| DP.3, the row of days: 14 values for a pair of ports. The planner already works them out and throws them away | Days | M |
| DP.3, the runs: net with its parts, the hour to open at with its reason, how sure, the next runs | Runs, Tonight | XL |
| What a draft lacks to leave, as a field of `port.plan`. Today it is a line in the log | Plan | M |
| When a charter lapses | Journal | S |
| The chart from the port ahead while under way | Chart | S |
| What a sale brings after the port's part and the Co-op's share, as a field of `bid_here`. The server works it out already. Until then the client does, and says `about` | In hold, Wanted, talks | S |
| The flight home of a pair of runs | Spreads, runs | with DP.3 |
| Offers that wait in other rooms, and a site on the survey and mining objectives | Tour, quests | M |
| Source, place and meaning of silence on a question | Questions | S |
| That a question was answered elsewhere, and the open questions after a new sign-in | Questions | S |
| The role of the people of a quest and of those aboard, and roles that are cut at 93 letters | Talks, prompt | S |

## 6. Order of work

| Cut | What | Size | State |
|---|---|---|---|
| 1 | Scale of the board, smallest window, pictures at 1600x900 | S | written |
| 2 | Palette, flat look, IBM Plex | M + M | written |
| 3 | Typed log lines, panel bar and Esc menu, windows beside the left column | M + M + M | written |
| 4 | Kit of buttons and lists, left column, deck map, offers, target frame, talk prompt | XL | written |
| 5 | Side panel: talks, offers, questions, tracker, Journal, Co-op desk | XL | written |
| 6 | Terminal shell, Exchange, Spreads | L + L | written |
| 7 | Chart and belts | L | written |
| 8 | Sailing: runs from here, departure, filed plan and "To file" | XL | written |
| 9 | Helm, rig, combat, works, Dossier, simulator | XL | the quiet helm (§13), the works (§14), the rig (§15) and the Dossier (§20) are written. The rest waits |

## 7. What cuts 2 to 8 leave for the later ones

- **Colors.** The windows still write their old colors into the code. `TacSimSkin` gives each one its role when it is drawn. A cut that
  rebuilds a window writes `TacSimPalette` roles itself. Gold that never meant a quest, such as "4x DRONES", stays a dim amber until then.
- **Texts.** The colors inside rich text are the old ones. Figures are in Plex Mono only in what cuts 4 to 8
  rebuilt, since it is wider.
- **The left column at the controls.** The player's frame and the minimap keep their old measures and looks in a fight, on the
  ground and in the arena. On foot and at the quiet helm the header stands in their place, with the map of the deck or the card of the ship.
- **The log.** The words before a line of the server (Quest, Ledger, Clearance) need a topic from the server. The player's half
  of a page is found by its form, because a tag of its own would be dropped by the Discord bridge.
- **People.** No feed says the role of the people of a quest, nor of those aboard, so the prompt says `Offers a quest` or
  the distance alone.
- **Short names of rooms** were in the data after all, as the labels of the exits (`Tycho` for `Tycho Mutual`). Compartments have the
  names of the data. Rooms for the staff are left out of the map.
- **The time that is left of an offer** is in Unity only.
- **The Journal** has no page for a filed plan nor for a charter. Their rows open the desks that have the acts. The buyout and
  the hand-back of a ship are in the Dossier (§20).
- **The vehicle bay, the hold and the crew quarters** have the plain form of the side panel, with all their acts and no board of
  their own. The jobs board, the haul board and the escort jobs are in the trade terminal (§18).
- **The sum of a sale.** The counter of a talk and the trade terminal show what the player gets (`TacSimSale`). The quick act `Sell ashore` is still before the port's part and the Co-op's
  share. The cargo window sells nothing any more (§16).
- **The tabs of the terminal** all have their own slice now (§14, §17, §18). The help page is in the new look.
- **The advisors of the works** are gone from Unity, with the strip `REFINING MARGINS` and the list `Ore Chains`: each named a best run
  or port. The rows of the catalog say how many runs the hold covers and where the product sells, and leave the choice to the player.
  One card was a warning and no pick: raiders work Ahuna Flank and Urvara Reach, who they are, and that a raid can come when 3 or more
  units are out and their rigs carry 1 t of ore or more. In Unity only the typed `help field` says it now. Its place is at the site
  in the ground survey chart, before the player goes there, and no board has it yet: the slice of the open field (board 15c) takes it. The
  web and the terminal keep what they have, and the web's advisors still reckon a way home with the whole price of the first sale.
- **The other two clients** say `0/5 collected` where Unity says `0 of 5 runs collected`, and days of the game first. They still mark
  the bid of a quest while the ship is elsewhere or cleared to leave, though nothing can be sold then. These rules are the same in all
  three: the sale of the whole hold leaves aboard parts, munitions, kits, what a quest wants elsewhere and what it sells here while a
  person bids the most for it, Esc answers no question, and a row of a person is for no quest. One thing is not the same there: the own
  button of that last lot sells to the best house in Unity, and to the person in the other two, which say beside it that the sale does
  not count.
- **The words of the content.** The instructions of a step still name commands to type, such as `+license/buy`. The client shows
  them whole, beside a button that does the same.
- **The helm strip** has its old look in an encounter, a belt, free flight and while the ship docks by hand, until their boards.
- **The fight.** The small buttons of the lock card still break inside a word. The Combat board replaces that card.

## 8. Cut 5 as it is built

One side panel has the talks, things and small desks, the questions, the Co-op desk, the pages of the quests and the Journal.
What it does is in [07](07-unity-client.md#talks-questions-and-quests). The pictures to put beside the boards:

| Board | Pictures |
|---|---|
| Detail-shopkeeper, Detail-states | `person-*`, `detail-note`, `thing-acts`, `main-offers-talk` |
| Detail-questions | `main-ask-*` |
| Offer-tour, Offer-states, Quest | `quests-offer`, `quests-offer-optional`, `quests-in-hand`, `quests-checking`, `quests-refused`, `quests-ready`, `quests-recover-rig`, `quests-complete`, `quests-long` |
| Offer-tracker, Main | `main-tracker-*`, `quests-tracker-works`, `main-map-steps` |
| Journal | `quests-log`, `quests-log-plan`, `quests-log-here`, `quests-log-completed` |
| Coop | `coop-sign-on*`, `coop-signed` |
| The panel alone | `kit-panel`, `kit-panel-place` |

### What differs from the boards

This comes on top of §3. The owner can overrule each.

| Board | Drawn | Built | Why |
|---|---|---|---|
| All with an act | The deed and the refusal under the button | Over the row of the button. Only a reason why it is off stands under it | The button would jump away from the pointer |
| Questions | Confirm and Decline, Submit | `Yes` and `No`, `Send` | Confirm is the word of the second press, and the other clients say yes and no |
| Questions | The panel opens by itself when no other is open | Never | Decision 1 of §2 |
| Questions | `12 m 40 s left of 15 m` | `12 min left`, and a bar | The feed has the end and not the length |
| Co-op desk | A box with "Sign the charter" and "Not yet" | The one button, which reads Confirm | One look for every second press |
| Co-op desk, signed | Board | `Walk to your ship`. `Board` only in the gallery | The server takes nobody aboard from this room |
| Quest | Wayfinder, and "Verify and turn in · 1 of 4 met" that is off | `Show route`, and `Verify and turn in` only when a check helps | A large button that does nothing says nothing |
| Quest | The room where the player stands is a link | Plain words, `you are here` | It would lead nowhere |
| Quest | No sign that a step opens | A small chevron behind the place, where the right end has a price or an act | Nobody would know |
| Quest | "turn in to her here" | `Turn in here`, or `Turn in to:` with the name | No label says he or she |
| Journal | The plan and the charter under rooms | A group of their own, `Plan and charter` | They run anywhere, and no feed gives them a room |
| Offer-tracker, fourth card | The head and the ticks of the tour over an optional quest | The head `Quest` and how many of its steps are recorded, without ticks | The ticks made it look like step 7 of the tour |
| Offer-tracker, tour finished | Dov's quest under the card | Only what this room offers | §3 |
| Tracker | No way to make it small | A button for it stays | The player has it today |
| Map of the deck | A number on the license step | None | It can be got anywhere |

And what no board has: the scene that the player is in is a pill in the middle of the view. The banner of the quests is gone.
What it said stands on the page of the quest, in the tracker, or in a line that fades.

### What holds for the next boards

1. **On foot the world goes on beside a panel.** Walking, E, F, the keys 1 to 9 and the strip of figures stay live, so a board
   draws them. In every other mode the panel holds the keys.
2. **The panel always has its full height**, also with few words. Its head and foot stand. Of a talk at least 144 is left for
   what is said, as the board has it and not 200 as in §3, and the acts scroll.
3. **The middle is narrower beside a panel.** The quick bar may take three rows at 1600 there.
4. **A panel does not close a terminal.** The terminal steps back, and Esc brings it back. The exception is a talk, a thing or a
   small desk: these and the trade terminal close each other, and Esc brings neither back.
5. **F always talks, and E opens the quest** when the person has one.
6. **One act is amber on a page**, the next step of the quest. Each page has a way on, or says what is waited for.
7. **The tracker accepts nothing and hands nothing in.** It opens the page, where the terms, the closing words and the refusals
   stand.
8. **`Ready` and `Recorded` are the two words for a step.** The line over the title says the state of the quest, so that no state goes by
   its color alone.
9. **The player's own time stands first**, and the time of the game behind it in brackets: `6 d 23 h left (167 game days)`. A
   sentence of the server stays as it is.
10. **A figure says what it counts**: `0 of 5 runs collected`, `0 of 16 t sold`.
11. **A sale shows what the player gets**, and says what the port and the Co-op take off.
12. **An act that cannot work is not there**, or it is off with its reason: no `Enroll a ship` with a charter in force, no
    `Open shop` at a person who keeps none.

## 9. Cut 6 as it is built

The trade terminal has the frame of the boards, and the Exchange its four views, the band of the quest and the supplies for a picked trip.
What it does is in [07](07-unity-client.md#the-trade-terminal). The pictures to put beside the boards:

| Board | Pictures |
|---|---|
| Exchange | `trade-exchange`, `trade-exchange-whole-port`, `trade-quest-lot`, `trade-wanted`, `trade-shop` |
| Exchange-states | `trade-sale-*`, `trade-exchange-loading`, `trade-exchange-no-answer`, `trade-exchange-empty`, `trade-exchange-full-hold`, `trade-quest-ready`, `trade-quest-works`, `trade-top-up` |
| Exchange-hold | `trade-hold*` |
| Spreads | `trade-spreads*` |
| The other tabs and the help | `trade-history`, `trade-jobs*`, `trade-works`, `sailing-*`, `trade-help` |
| The table alone, with pills, segments and a chooser | `kit-table`, `kit-table-long` |

### What differs from the boards

This comes on top of §3. The owner can overrule each.

| Board | Drawn | Built | Why |
|---|---|---|---|
| All with the terminal | `Freeport Commodity Exchange` | `Commodity Exchange`, or the name of the open shop | No feed has the name of a market |
| All with the terminal | Credits alone in the head | Beside them hold, volume, tank and stores of the ship, on all five tabs | §3 asks for that line, and the row of the views has no room for it on Spreads |
| All with the terminal | `Help` alone at the right of the tabs | `Refresh` beside it, on the Exchange | The player has it today |
| Exchange | Rows of 31 with one line | Rows of 44 with a second line that wraps and is never cut | §3 asks for the seller and the other prices |
| Exchange | The button as wide as its words | The amount and the button at one place in all rows | A press on `+` must not move what lies under the pointer |
| Exchange | A lot for all rows | The lot, and in each row an amount to step or type. 20 lie between the last figure and that box | The amount can be typed today |
| Exchange | `have 5 t of propellant aboard · 0 of 5 t` | `buy 5 t of reaction mass · 0 of 5 t aboard`, by the name that the row has | A figure says what it counts, and the band and its row say the same |
| Exchange | `Top up fuel and stores` | `Top up for Stickney Yards`, or `Fuel for ...` when the money covers that alone. Nothing without a picked trip | §3 |
| Exchange, foot | How many rows are read | Also where the other prices come from, and in Wanted that the figure on `Sell` is after what is taken off | The second line needs its source |
| Exchange-hold | "Showing only what is in your hold. 10 offers to buy are hidden." | Nothing | It is a view and no filter, and the count is wrong while pages are missing |
| Exchange-hold | "the highest price is here", `Sail to the buyer` | Every other buyer on a line of its own, each a link to the sailing plan | A button for one buyer picks for the player |
| Exchange-hold | A gain in place of an unknown cost | No gain, and `you get` stands under it | §3 |
| Exchange-hold | A lot and a chooser of shops | Neither | The view has the whole hold, and each lot its own buttons |
| Spreads | `Her load` | `Load`, with what limits it: `79 t · cash` | No label says he or she |
| Spreads | `By what is left a day` | `By what is left an hour`, and a column `An hour` | The player's own time |
| Spreads | "Refine first" beside the good, by the price here | Under a run, by what the port of that run pays for the refined good | It promised a gain at a port that buys none |
| Spreads | One row `Out and back`, without an act | Every pair of runs, each with `Add to the plan` | One row would pick for the player |
| Spreads | `Runs from here` | The same, since cut 8 | |

### What a designer has to know for the next boards

1. **The window is 1116 by 802 at 1600 by 900** and grows with the screen, in both directions. Say which column grows. In the tables it is
   the name, and in In hold "Where else it sells".
2. **The head and the tabs stand on every tab.** What is under them has 1066 by 663 on the four other tabs, and the Exchange also has its
   row of views there.
3. **The head of the columns stands while the rows scroll.** Name each order there: `by shop`, `by flight time`.
4. **No order is a rank.** No row is marked, faded or colored as the best or the worst. Green is any gain and red any loss, always with
   the sign.
5. **What the second press does stands under its row in a table and over the buttons in a foot**, so nothing moves away from the
   pointer. It can have a second sentence: that the goods go into the locker and do not count for the quest. A sentence about the picked
   trip can follow it.
6. **A reason that is short stands on the button** in place of its name. The words of the server stand whole under the row.
7. **The quest speaks once**, in the band over the views, with one act at most. The rows that it means have the diamond and the fill, and say
   it in words. The diamond is 10 wide in the terminal, wherever it stands. A row of a person never has it, for such a trade counts for no quest,
   and with a ship that is cleared to leave no row has it.
8. **Any window over the terminal hides it whole.** Do not draw the terminal behind another window. The world behind the terminal is dark.
9. **A shop is a filter of For sale and Wanted.** In hold and Spreads have none. All four pills are always there.
10. **A state for "nobody has told" is not a zero.** Draw `unknown` for the hold, the tank, the money and an amount.

### Left

- The money that a run keeps for its flight is an estimate by the bulletin, and leaves out the berth, the duty and the fuel for the way home.
- `Add to the plan` buys no fuel. One more press under "To file" does.
- What has to be looked at in a running client: the caret while a number is typed, a click on `Sell` right behind the typing, and
  the time that a long board takes to draw.

## 10. Cut 7 as it is built

The solar chart has the window of board C, with the sky, the ports and sites, and the belts. What it does is in
[07](07-unity-client.md#the-solar-chart). Board C is of the third round, the board of the belts of the second. The pictures to put beside them:

| Board | Pictures |
|---|---|
| C1 | `chart-quest`, `chart-top-up`, `chart-port`, `chart-port-short`, `chart-port-armed`, `chart-shared`, `chart-crowded` |
| C2 | `chart-cargo`, `chart-site-far`, `chart-site`, `chart-body`, `chart-sky` |
| C3 | `chart-pad` |
| C4, its inset for today | `chart-voyage` |
| Belts | `chart-belts*` |
| Without a board | `chart-tilted`, `chart-zoomed`, `chart-no-ship`, `chart-none` |
| The table and the card alone | `kit-chart`, `kit-chart-reasons` |

### What differs from the boards

This comes on top of §3. The owner can overrule each.

| Board | Drawn | Built | Why |
|---|---|---|---|
| C1, foot | A sentence about the shortage beside `Top up` | `You undock from aboard the Salt Moth.` in gray | The server says no more to a player ashore. The red row says what lacks |
| C1, sky | Routes in a dark blue-gray | A lighter one | The drawn one has 2 to 1 on this ground |
| C1, sky | No word about the scale | A line: log scale, drag, scroll | The picture misleads without it |
| C1, table | Columns of 116 for the loads | 106, and 122 for one alone | `Shipyard on Phobos, Mars` has one line then, and one row more is in sight |
| C1, table | A second line for ports without a route | The same, over all columns that have no figure | On one line of the first column it would wrap |
| C2, cargo | Sum and gain | Also what the sum is made of, and that the Co-op took its share or the port takes no more | Price times amount is not the sum |
| C2, Rheasilvia | No texts, no ground, two rows of the window | All of it | The data is there |
| C2 | A site without `Slowest` | Always three rows | It looked like a fault |
| C2, `Trade there` | A line of the card | A caption with the link under it | An empty hold has the count with a link, and no good is named (ruled 2026-12-31) |
| C3, sky | One ring at Ceres | Two, and the name in cyan | The home port is picked, and it lies there |
| C3, foot | `Recover rig first`, off | `Add to the plan`: the filed departure waits until the rig is aboard | The server takes it. Only a quest that wants its rig home turns it off |
| C4, large | The chart from the port ahead | Today's form, the inset | The server has no chart from there |
| C4, trade | The count with 67 t in the hold | What the cargo brings | One rule for the table and the card |
| Belts | Rows of 39, `by distance` in the line over the table | Rows of 44, and `Belt, by distance` as the head of the column | The rows of the kit, and the head names the order |
| Belts | `To the body near it`, no time | Flight, fuel and what is left on arrival | The server plans it |
| Belts | `Her free hold`, `Pays most`, `Go to the port near it` | `Your free hold`, `Highest price`, `Show the port near it` | No label says she, none calls a price the best, and the button flies nowhere |
| Belts | No button for a license in force | `Extend license` with its price | The player has it today |

Gone from the window: `Plot course` and `Launch windows`, which only wrote into the log what the card shows (`+ship/plan` and `+chart` can be
typed), the rows of the bodies, whose names in the sky can be pressed now, the marks for a best belt, and two more buttons. `QUEST`, which picked
the port of the quest: its diamond stands in the sky, where a press picks it, and on its row. `GROUND [G]`, which opened the ground under the ship:
`Ground chart` stands at each site, and G opens it as before. **The owner has not ruled on the two
buttons.** To put one back takes an act in `TacSimChartActs.Of` and its place in `Left`.

### What a designer has to know for the next boards

1. **The right side is 482 wide at 1600 by 900**, and all that a wider window has goes there. The sky is a square of 560, and grows with the
   height alone.
2. **The table and the card share the room by one rule.** The card has at least 371, and the table what is left, 276 at 1600 by 900: its head and
   about six rows. No pick moves a row. What a short table leaves goes to the card.
3. **The middle of the card scrolls, and its head and foot stand.** At 1600 by 900 fuel, provisions and the whole launch window are in sight with
   two reasons of two lines each, or while a press waits. A cargo takes two lines more. With two reasons of three lines, as at Rheasilvia Commons, only fuel and provisions are. Put
   what decides the trip first. That the figures are for an arrival picked under Departure stands behind the window for that reason.
4. **Reasons that would leave the middle less than 72 stand in it**, at its top, and scroll.
5. **A press on a row picks, and a press on a link or a button in it does not.** The row under the mouse is lighter, the picked one filled.
6. **A name in the sky tries right, left, above, below.** What is picked, "here", the ship, the quest's place and each body with a port keep their
   names always. Any other is left out where no side is free, and its dot can still be pressed. The name of the ship tries the corners too, since
   its way goes through the middle of it.
7. **A dot is 5 or 8 across and a line 1 to 1.5.** The sky is one mesh with soft edges. A shape out of a texture that is 5 pixels wide came out as
   a square.
8. **The small line over the title of a card drops "the quest's place" as a whole** where it has no room for it, as at `The ship lies here · Bonded
   anchorage on Deimos, Mars`. The diamond and the amber title say it too. 452 is the room at 1600 by 900.
9. **A figure is in Mono and a sentence in Sans**, also with a figure or a command in it. One text has one font.
10. **The chart steps back whole under any other window**, and the world behind it is dark.
11. **At another scale of the screen all letters are drawn again.** Before this cut those that did not change were only made larger, in every
    window at 2560 by 1080, and the bar at 1920 by 1080 too, and looked blurred. Older pictures of these sizes show it.

### Left

- **From the server:** the chart from the port ahead for a ship under way (§5).
- **To look at with a real server:** `Undock` for a belt, and `port.passage` for one. By the code a port that a berth does not clear for can be read
  as a belt: `titan` from Ceres is Saturn B-Ring Edge. The client asks for no such port.
- **Not recorded:** a chart from a pad, one under way, and a flight to a belt. Their pictures and tests stand on frames made by hand.
- **The other two clients** still order the belts by value and mark a best one, and count the hours of the launch window in game time.
- **What has to be looked at in a running client:** the mouse on a row and on a name in the sky, the wheel, and the time that a frame takes while the
  sky is turned.

## 11. Cut 8 as it is built

The tab `Sailing plan` has the three pages of boards A, B and D, and that of board E (§12). What they do is in [07](07-unity-client.md#the-sailing-plan). The pictures to put
beside the boards:

| Board | Pictures |
|---|---|
| A1 | `sailing-draft-held`, `sailing-form-sell` |
| A2 | `sailing-draft-crowded`, `sailing-plan-armed`, `sailing-form-depart` |
| A3 | `sailing-draft`, `sailing-draft-refused`, `sailing-draft-new`, `sailing-draft-limit`, `sailing-draft-filed`, `sailing-form-buy`, `sailing-form-rigs`, `sailing-way-back`, `sailing-plan-away`, `sailing-plan-held` |
| B1 | `sailing-to-list`, `sailing-route` |
| B2 | `sailing-site`, `sailing-site-far` |
| B3 | `sailing-arrivals-short`, `sailing-hour`, `sailing-hour-too-soon`, `sailing-hour-armed` |
| B4 | `sailing-legs`, `sailing-under-way`, `sailing-stopped` |
| B5 | `sailing-ashore-armed`, `sailing-pad`, `sailing-heavy`, `sailing-cleared` |
| D1 | `sailing-runs`, `sailing-runs-open`, `sailing-runs-night`, `sailing-runs-thin`, `sailing-runs-mining`, `sailing-runs-no-ship`, `sailing-runs-under-way` |
| Without a board | `sailing-no-pick`, `sailing-free-flight`, `sailing-no-ship`, `sailing-runs-none`, `sailing-plan`, `sailing-plan-none`, `sailing-plan-arrow`, `sailing-form-places`, `trade-journeys` |
| The parts alone | `kit-plan`, `kit-plan-cards`, `kit-flight` |

### What differs from the boards

This comes on top of §3. The owner can overrule each.

| Board | Drawn | Built | Why |
|---|---|---|---|
| All | No band of the quest | 44 or more, with 10 under it | The tracker stands behind the window, and six acts of the quest would have no place |
| All | No `Refresh` on Runs and on the plan | At the right of the pills | Forecasts of a player who asked too often come only with it |
| A3 | A set that only waits or stops files itself after the check | `File` is always pressed | Ruled on 2026-12-31 |
| A3 | `File` off while the orders may be filed already | On, with that sentence before the summary | The player can look at the plan and decide |
| A1, A2 | Pills and limits move while a state changes | They have columns of their own, 122 and 103 wide for the pills | No button may move under the mouse |
| A1 | What a draft lacks to leave, for the load after its own purchases | `At the load now: ...` under the next departure | The server does not say it yet (§5) |
| A1, A3 | `To file` stands there only with orders | Always, while the ship can take orders | The way back begins from it |
| A3 | `Cut to 9 t` on no board | Beside the amount of a purchase that does not fit | The player had it as `CLAMP` |
| A3 | `Rig 1`, `Rig 2` | As many as the client has heard of, and before that 4 | No feed says how many places a bay has |
| A | No other ships | `Your other ships` at the end, with their legs | The player had them there |
| B1 | The list 6 to the right of its box | At its left edge, 4 under it | It belongs to the box |
| B1, B3 | `Step ashore to refuel` | `Step ashore to restock` | Provisions too |
| B3 | `At 11:30 the flight takes 8 h 01 min. ...` | Nothing under a typed hour that holds | The row has its fuel, and the bars have the need |
| B4 | The burn solid, one burn for two legs | Hatched one way, the brake the other, and as many parts as there are | The feed has up to six, and a solid burn looks like a coast |
| B4 | `Nothing here can be pressed.`, `Fuel for this trip is already spent.` | `This trip takes 31 t of fuel and 8 crew-days of provisions.` | Fuel will burn in flight (doc 55), and these would be false then |
| A2 | What a second press does stands under its order | Also in the foot, where the list ends before that line | Else the button reads `Confirm`, and nobody sees for what |
| B5, cleared | Only its foot | The card of the place, with the orders beside it | No feed has its hours before the ship leaves |
| B5, ashore | The reason over the button | Under it | All reasons of a foot stand in one place, so that no button moves |
| B2 | No word on a throttle that is picked | `These figures are for throttle 520 of 1000.` | Else nobody sees why they changed |
| D1 | A night is picked, and the first run is opened | Nothing is picked and nothing opened | Ruled |
| D1 | A disk before each run | None | It said nothing |
| D1 | A run that buys over the bid, in red | Not there | It is no run. One that loses after its fuel stands there in red |
| D1 | `Put it on the plan` | `Add to the plan` | One name in every window |
| D1 | `Arrive at` | It is on the pages `Departure` and `Tonight` | An hour of arrival needs the flight beside it |

Gone with the old tab: `Queue Top Loop`, `Queue Backhaul`, `+ Buy Metals`, `+ Sell Volatiles`, `+ Sell Alloys`, which picked for the player, `Standing Orders`
(`+ship/orders` can be typed, and the palette has it), and the texts `EMPTY HOLD TIP` and `DEST TOP BIDS`. **The owner has not ruled on these six.**

### What a designer has to know for the next boards

1. **A page of the tab is 1066 by 617 at 1600 by 900, and 563 high under the band of the quest.** Draw both. The band is higher when its words wrap.
2. **Two columns on each page**: 642 and a card of 400 on Departure, 690 and 352 on Runs, 712 and a form of 330 on the plan. What a wider window has goes to
   the left one.
3. **The foot of a page card** has one button over the whole width and a row of two halves under it. Reasons, and what a second press does, stand between
   them and push the middle up, and never a button.
4. **A table column with a ring** is 26 wide. The names of the arrivals begin at 34, and the head of the column stands over them.
5. **A row of a list with a second line is 44 high, one without is 32**, also in the same list. The kind of a place is in the server's words and
   is not cut: `Bonded anchorage on Deimos, Mars` has no room beside its name and its flight at 440.
6. **There are 43 goods for an order**, in six groups. A Dray can carry 16 of them. What the hull cannot take stays in the list and is off, with the reason.
7. **A plan has 16 orders at most**, with the new ones. A sentence of an order wraps to three lines at 1600 by 900, such as a departure with an hour, a
   route, a throttle, an hour of arrival and a limit for the fuel.
8. **The form of a departure has seven fields and scrolls** at both heights. Under the band the first five are in sight.
9. **Figures of a departure exist for the next one from this berth alone.** Behind another departure or a stop there are none, and the page says so.

### Left

- **Open for the owner:** whether Runs may show `Is left` and `An hour` before all costs are known, whether what a player types should wait under "To file" too, and
  whether the web should follow: there a single order still files at once.
- **From the server:** what a draft lacks to leave for the load after its own purchases, and how many places for rigs a bay has.
- **To look at with a real server:** ` go` behind an hour that is far off, a departure more than 23 hours ahead, `fuel=` in an order, a real answer for an hour that is
  too soon, a held clearance, and an order for a mineral. None of them was run against one.
- **Not recorded:** provisions that lack, a duty, two legs with a coast, a throttle that fits, a ship that is too heavy, a rig that is out. Their pictures and tests stand on
  frames made by hand.
- **What has to be looked at in a running client:** typing in a limit while an answer comes, Esc in the search of a list, the wheel over the left side of Departure, and the
  time that a frame takes with the list of 43 goods.
- **The cards of the helm and the chart** still say `Fuel for this trip is already spent.` That changes with the server (doc 55).
- **The other two clients** have their old sailing desks, and say `she`.

## 12. The page Tonight (board E) as it is built

What it does is in [07](07-unity-client.md#the-sailing-plan). The pictures to put beside E1: `sailing-night`, `sailing-night-early`, `sailing-night-late`,
`sailing-night-short`, `sailing-night-limit`, `sailing-night-ashore` and `sailing-night-crowded`. Without a board: `sailing-night-empty`, `sailing-night-list` and `sailing-night-under-way`.

| Drawn | Built | Why |
|---|---|---|
| `Check`, `File all 4` | `Add to the plan`, which opens `Filed plan` with the orders under "To file" | Every order has one way in (ruled on 2026-12-31) |
| `Save as my night` | Nothing | It needs the server |
| Four orders | Five: the provisions have a fill too, and six when the ship has to come back first | A night that lacks provisions never leaves |
| `buy reaction mass, fill, not over 40.00cr/t` | No limit, and one sentence says so | At a price over the limit the ship would stay at the berth all night |
| `sell water ice, all` | The load of the run | Another lot of the good can be aboard for a quest |
| `At an hour` | `When I am back` | The hour stands three fields higher already. For another one there is the form `Depart` |
| `6 h after leaving`, `8 h after leaving` | `4 h`, `6 h`, `8 h`, `10 h` | So all six choices have room. The hint says from when they count |
| One field less | `If only a part can be had`, with `Hold the plan` in force | It decides whether the ship leaves with an empty hold. A hold of that kind is never tried again by the server |
| The strip with three hours | The sentence under the orders | It has the same three hours |
| A later arrival `burns less` | `can take less fuel, and it takes more provisions` | The bodies move, so the fuel need not fall with each hour |
| The unsold load `would stay aboard` | `may stay aboard` | The order sells to one buyer, once. The intake of that one can have filled again by the docking |
| `A Dray takes 85 t of water ice, a Dray-P 73 t.` | The price of today, and where the limit comes from | The load is that of the own ship already |
| No band of the quest | The band, and the page 54 lower | As on the other pages |

**Orders that are not filed** go with the client. The menu on Esc, the two ways out in it and the update of the client say so (pictures `esc-orders`,
`esc-orders-armed`, `update-orders-armed`, `update-orders-ready`). That holds for every draft, not only for one of this page.

**What is not known there** is left out: the fuel of a picked arrival, the money that the night costs, and what is left after it. The server says at `Check` what each purchase
would buy and what all of them can cost. The money for fuel and provisions is taken off the load only for the soonest arrival, whose need the chart has.

**Run against the verbs, the tick and the market of the server in memory** (45 stories, Ceres to Stickney Yards, the player logged off): arrivals up to 24 h ahead, also
over midnight UTC, fills that need nothing, a price over the limit, a player ashore, little money, and a sale with little room. What came of it stands on the page:
- **A purchase that cannot be had holds the plan until `Resume`**, also when the price falls again. The page then says that the ship stays, and names no hour of docking.
- **Without enough fuel or provisions the ship stays too**, whatever is picked for a part, and the cargo is paid by then.
- **Ashore the purchases are made only when no departure, no stop and no held plan stands before them.**
- **The soonest flight can dock with only the 1 t that is kept for maneuvers.** So the page says when no order buys fuel for the way back that a set of six begins with.

**Still open:** a real client over a socket, Redis, a restart of the server in the night, other ports than these two, a fight on the way, and a flight of more than 14 h into
stores that are full, where the price can fall by more than the 10% of the limit.

## 13. The quiet helm (boards S1, 18 and 19) as it is built

What it does is in [07](07-unity-client.md#the-helm). The pictures to put beside the boards:

| Board | Pictures |
|---|---|
| S1 | `helm-ops`, `helm-ops-berth`, `helm-ops-decouple`, `helm-ops-drift`, `helm-beside-panel`, `helm-log-open`, `helm-no-station`, `helm-damaged` |
| 18-1, 18-2 | `helm-pad`, `helm-pad-works`, `helm-pad-recover`, `helm-pad-home`, `helm-pad-rig-out`, `helm-pad-no-rig` |
| 18-3 | `helm-berth`, `helm-berth-armed`, `helm-berth-short`, `helm-berth-none`, `helm-berth-plan`, `helm-berth-sail` |
| 19-1, 19-3 | `helm-voyage`, `helm-voyage-legs`, `helm-voyage-last`, `helm-voyage-due`, `helm-voyage-no-hour`, `helm-voyage-untold`, `helm-cleared` |
| 19-2 | `helm-arrived`, `helm-berth-quest` |
| 19-4 | `helm-held`, `helm-wreck` |
| Without a board | `helm-voyage-tow`, `helm-voyage-collar` |
| The parts alone | `kit-helm` |

### What differs from the boards

The owner can overrule each.

| Board | Drawn | Built | Why |
|---|---|---|---|
| All | A panel 220 high at 602 | Its lower edge is 14 over the bar, and each state has its own height | No button moves when the sentence of a second press comes |
| All | The reason beside `Depart` | Under the row, in a place of two lines that is kept free | The server can have two lines, each whole |
| S1 | `Holotank:` and its three choices in one line | Over them, with `Reset the view` beside it | 380 has no room for all |
| S1, 19-2 | `1 Step ashore, in the bar` | Without the cap | The number belongs to the bar, and is dim beside a side panel |
| 18-1 | `Hold: 86 t of room unreserved.` | Not there | The line at the upper right has the hold |
| 18-2 | The figures of the way home beside `Depart` | The trip at the right as at a berth, and a gray line over the button | One form for both boards |
| 18-3 | `Resupply ashore` | `Step ashore to restock` | One name in every window |
| 18-3 | `On the fuel aboard the ship is there ...` | `With the fuel aboard: there about ...` | The first is the server's line, which can stand under the button too |
| 18-3 | Only a trip | `Sail to Stickney Yards` while the quest wants that flight and nothing is picked | The card of the quest gave that act up. It picks the trip and sends nothing |
| 19-1, 19-3 | A legend with the lengths of burn, coast and brake | The words under the parts that have room | One bar for both windows. With one leg and a long coast only `Coast` fits at 1600 by 900. The line of the drive says what runs now |
| 19-1 | `Nothing here needs you until the brake.` | `The drive is off until the brake. The ship brakes and arrives by itself, also while you are logged off.` | It says what happens without the player |
| 19-2 | `The flight took 8 h 00 min`, 9 t of fuel | Not there | No feed has it after the arrival |
| 19-2 | `Cargo and bids` at the right of the goods | In the row at the foot | Every button has one place |
| 19-3 | The panel in an encounter, and how much later the ship is there | The older helm | It comes with the boards of the fight. The server does not send the second |
| 19-4 | `No act here moves the ship. The plan stays filed.` | The second sentence only while a plan is filed | `Depart` at the helm is a clearance, and the server can hold one without any plan |
| 19-3 | `The berth lets go` | From a landing pad `The ship lifts off the pad` | There is no berth there |
| 19-4 | Burn and brake in the bar of a wreck, and the mark of the ship | A plain piece for each leg, the passed ones light | Nobody says where the ship lies |

### What the player had at the helm and finds elsewhere

- **The sum of a sale** (`Sell ashore: ~N cr`, and on the line of an arrival) is on the page `In hold` of the Exchange, and on the quick act of the decks.
- **`Recover rig` at a berth** is gone there. The pad and the vehicle bay have it.
- **`Zoom +` and `Zoom -`** are the keys Z, `=` and `-` and the wheel, and `HOLO` is three choices in `Ops`.
- **Throttle, guidance, `Scan` and the presets** were there on a passage and at a berth, where the server takes none of them. `+helm/dock` on a passage can be typed.
- **`Plan`, `Depart` and `Depart / undock`** are gone from the older helm too. They were on its rows in free flight, where nothing can undock. `Sailing plan` stands there.
- **The line `Space Helm | No route picked`** over the strip is gone in every mode: it named the port of a quest as if somebody had picked it.

### Left

- **Open for the owner:** whether a departure of the filed plan can go from here. Built: no, since a clearance by hand fulfills no step of the plan, and the filed one would still stand there.
- **The boards of the encounter, the belt, free flight and docking**, with the radar and the contacts. The header there still says `Where she is: unknown`, in the words of all three clients.
- **The sums in the line at the upper right** read `0/100 t` while nobody has said what the hold has.
- **Not run against a real server:** the offer after `+helm/decouple`, a passenger in the ship of somebody else, a wreck on the line, a held clearance and the order of the two feeds at an arrival.
  Their frames are made by hand.

## 14. The desk with a sidebar, the works, the bay, the core shop and the operations (boards 9a, 9b, 34 and 35) as it is built

What it does is in [07](07-unity-client.md#the-works). The pictures to put beside the boards:

| Board | Pictures |
|---|---|
| 9a-1 | `trade-works`, `works-rest`, `works-ten-runs`, `works-strip-two`, `works-quest-order`, `works-no-ship`, `works-booked` |
| 9a-2 | `works-orders`, `works-orders-goods`, `works-orders-finished`, `works-orders-settling`, `works-orders-move-failed`, `works-orders-elsewhere`, `works-quest-supply`, `works-quest-collect` |
| 9a-3 | `trade-works-quote`, `works-org`, `works-refused`, `works-asking`, `works-heavy-away` |
| 9a-4 | `trade-refit`, `refit-cargo`, `refit-dray-p`, `refit-away` |
| 9b-1 | `trade-bay-workshop`, `bay-elsewhere`, `bay-armor`, `bay-scrap`, `bay-stow` |
| 9b-2 | `bay-under-way`, `bay-field`, `trade-bay` |
| 9b-3 | `bay-whole`, `bay-salvaged`, `bay-for-sale`, `bay-away`, `bay-aboard`, `bay-none` |
| 34-1 | `trade-cores`, `cores-away`, `cores-working`, `cores-two`, `cores-none`, `cores-offer` |
| 35-1 | `trade-operations`, `operations-notice`, `operations-terms`, `operations-bond`, `operations-people`, `operations-units`, `operations-drop`, `operations-declare`, `operations-settling`, `operations-none`, `operations-other` |
| Without a board | `works-aboard`, `works-funded`, `works-no-front`, `bay-launch-mind`, `bay-launch-minds`, `trade-bench`, `trade-mind-berth` |
| The parts alone | `kit-desk` |

### What differs from the boards

The owner can overrule each.

| Board | Drawn | Built | Why |
|---|---|---|---|
| All | A box with the server's replies at the foot | Gone | The log beside the window has every line, and a refusal stands under its row too |
| All | `9 units of work` | `23 min (9.0 game hours)` | The player's own time first |
| 9a-1 | `Deliver` in the band as an outline | Filled | It is the real act. An outline only leads somewhere. One amber button at most |
| 9a-1 | `quote open` with a chevron | White and bold, without one | The row is open already, and a link would promise an act |
| 9a-1, 9a-3 | The reasons over `Book` | Under it | As on the pages of the sailing plan. The button does not move |
| 9a-1, 9a-3 | What the server has against an order under the title | On the card | Under the title it would move each row when a quote opens |
| 9a-2 | A thin bar of progress in the row | Words: `about 25 min left (10.0 game hours)` | The server counts whole units of work and does not tell of each |
| 9a-2 | A row of two lines | Three, with the fee on a line of its own | The fee that was fixed at the booking is on no board, and the player had it. About six orders show at 1600 by 900 |
| 9a-2 | The price beside the button and on it | On the button, and the price of one in the text | The same sum stood there twice |
| 9a-4 | Cards 285 high, `Confirm refit` | 320 high, `Confirm` | The sentence of the second press has its room from the start |
| 9b | `Order all` over the jobs | In the foot beside `Order 2 jobs` | Its second press and its refusal need a place, and the way to the workshop stands at the top right |
| 9b | `Order` in each job, `2 of 7 jobs ticked`, `Yours, here` | None of them | A tick and the foot do it, and the button says how many. The pills need the room |
| 9b | The time of a job alone | With its game time. In the row of a part from the hold the time stands under the words | The player's own time first, game time in brackets |
| 9b | Intact parts in one line | A row for each part, with `Take off` | Any part can come off |
| 9b | `Sell the loose material` | `Sell` under the head `Loose material` | The column is 330 wide |
| 9b | The time left and its bar on one line | The bar under the time | It keeps its length while the time gets shorter |
| 9b | `Order 1 in a workshop for 950.00cr: open, ...` | `In a workshop, for 950 cr.` | The line of the board is what `+bay` prints, and no field |
| 9b | The reason of an open order over the other work | In the card, under `Cancel` | It is said once for the whole page |
| 9b | Sentences under `Nothing needs doing.` | None | As the brief says |
| 34 | The form between the cards and the offers, in a card | At the lower edge, without a card | At 1600 by 900 with the band of the quest the sentence of its second press would push its own button |
| 34 | Three fields in one line, with their labels inside | Three rows | One form row in the whole client |
| 34 | `Offer it`, a line of words | A button `Offer` that fills the form | Its reason is seen before anything is typed |
| 34 | `Register as an end user` in the first card, under a line on its own | A row `Class III end user` with `Register` | The button stands beside its price |
| 34 | All acts off away from the shop | Each follows its own flag | As the brief says |
| 34 | `Every act of this section takes a second press ...` | Left out | The button says so |
| 35 | `Declare` at the top right | The form stands at the right while none is open, and `Declare a new one` under the list brings it back | It is there where nothing stood |
| 35 | The card sets a term alone, and a unit has no place | Two halves, `Set a term` and `Units` | Units are added and taken out by number too |
| 35 | No labels beside the fields | `Term`, `Account`, `Amount`, `Who` and others | One form row in the whole client |
| 35 | Nothing for a long name | Two lines and then `…`; all of it stands in the list | The terms need the room |
| 35 | Nothing for a long sentence of the foot | The card is away while `Activate`, `Concede` or `Drop` waits and the terms would keep less than 64, and comes back as it was | Nobody confirms what they cannot read |

### What the player had at the works and finds elsewhere

- **`Launch Mind`** is in the vehicle bay, on a pad alone. Before, it could be pressed from anywhere.
- **`Ship Mind`** and **`Mind Bench`** are in the window of the minds, the seal with its box for an organization. **`Rigs & Cabs`** is in the World window.
- **The corridor atlas, the world clock and the rules packs** are typed.
- **A hull that is in no list** of the bay, an organization for which a player orders by rank, and a core or a ship of no list in a private offer are typed:
  `+bay #77`, `+works/order ...=org:<name>`, `+core/offer`. The boxes for a typed name are choosers now.
- **In the terms of an operation** the readers are picked from five words. `staff` and `defenders`, which the server takes as other words for two of them, are typed with
  `@op/terms`. A typed number for the bond, who gets it, a side or a defender stands behind `Type a number`, one press further than before.
- **`Cancel`, `List it` and `Pay bill` on an order that a colleague booked** have no button. `+works/cancel` is typed.
- **A quest that is ready in this room but not tracked** stands over the works only while the tracked one has nothing to say there, as over the Exchange. The quick bar always has it.

### Left

- **A rig in the bay of its carrier** has no way to a workshop and no figure of what lies aboard: the feed names neither.
- **Which ship has a fitted core** is told nowhere, so every own ship stands in the box for a private offer and the server answers.
- **The account of another person** is typed in the terms of an operation: the client has no feed of it.
- **A buyer whose name has a space** cannot be named in a private offer: `+core/offer` ends the buyer at the first space. Unity says so and asks for the number of that
  player, which it cannot look up. The web still sends the name and gets the usage line back. The server would have to split the price off at the end.
- **The server takes the same defender, side, target or stake twice** (`apply_field` in `mush-campaign`), and then only all of them can be cleared. Unity empties its card
  once the list has the entry.
- **The web does not say** under `Activate` that an account with a signature is only asked for it, and that the operation stays declared until then. Unity does.
- **At 1600 by 900 with the band of the quest** one whole private offer is in sight and the next ones scroll.
- **Not from the server:** how long an order waits for its place, every condition of a refit at once, which yard is heavy, in which room the Co-op yard signs a
  refit, and that a made good does not fit into the hold. The client works out the last one, has the yard and the room as constants that tests hold to the lane,
  and says what it knows of the others.
- **The web and the terminal** still say `A colleague booked it.` of an order that the yard agent of an organization booked with the money of its treasury. Here it reads
  `Booked for Meridiani.`
- **Not run against a real server:** every state of an order but the recorded one, the works of Ceres, a second character, an organization, a signature and a stopped operation. Their frames are made by hand.

## 15. The rig on the ground (boards 14 and 15a) as it is built

What it does is in [07](07-unity-client.md#the-ground). The pictures to put beside the boards:

| Board | Pictures |
|---|---|
| 14-1 | `trial-ask`, `trial-two-rigs`, `trial-first`, `trial-crushed`, `trial-ring` |
| 14-2 | `trial-coring` |
| 14-3 | `trial-full`, `trial-since`, `trial-late`, `trial-left`, `trial-hole-left`, `rig-trial` |
| 15a-1 | `rig-run`, `rig-rest`, `quarry-site`, `rig-four`, `rig-line` |
| 15a-2 | `rig-plan`, `rig-plan-home`, `rig-plan-ended`, `rig-plan-old` |
| 15a-3 | `rig-bay`, `rig-full`, `rig-home`, `rig-none-read`, `rig-plan-form`, `rig-plan-fields`, `rig-plan-ore`, `rig-plan-sixteen`, `rig-plan-refused`, `rig-log-open` |
| Without a board | `rig-map-whole`, `rig-map-wide`, `rig-posture`, `rig-untold`, `rig-drives`, `rig-step-row`, `rig-step-slot`, `rig-unread`, `rig-cold`, `rig-dump`, `rig-more`, `rig-scrap`, `rig-field`, `rig-line-lost`, `ground-raiders` |
| The parts alone | `kit-ground` |

### What differs from the boards

The owner can overrule each.

| Board | Drawn | Built | Why |
|---|---|---|---|
| All | The view goes when the picked rig is in the bay | It stays while any rig is out | Else the state `In the bay` could never be seen |
| All | `RETURN TO BAY` calls the rig home | `Back to the ship` closes the view and sends nothing. Slot 6 calls the rig home | One button did two things |
| All | A panel at the right beside the slots | It takes the place of column and foot | The slots have no room in what is left |
| 14, 15a | Rings at 100 and 200 m, `600 m across` | A bar of 100 m or 500 m, `280 m` and `whole site` | The map is a square of ground, and the server sends no more of it |
| 14 | No card of the rig at the trial site | A low one, with `Plan` and `Dump the hopper` | The two acts had no place on the board |
| 14 | `It waits 28 h` | The hour at which the rig goes home | It is the server's own: 28 game days after its last act for as long as the question is open, also after a scan or a sounding |
| 14-1 | `Go deeper` and `Leave it` 44 high | 40 | The card of the flight recorder would be higher than 340 |
| 15a | `a run of 4` on slot 3 | `as many as fit` | The server works that out at the start and says it then |
| 15a | Slot 3 is off on a pocket without a reading | `Core metal ore`, by the open tab | The server takes it, and the help tells of it. In a pocket that was read, at the trial site too, it is an ore that the pocket has |
| None | | A name in the view is left out behind a card and on another name | It was text on text |
| None | | With an open field the card says nothing of the way home | The server sends no rig home then |
| None | | `other, crater` is one swatch | Both have one tone. The line under the pointer tells them apart |
| 15a | `yours` beside the square of the rig | The posture there, `Room in the hold` under it | As ruled in 09 |
| 15a-1 | The charge in the chip's line | On a bar at its foot | It can be read without the words |
| 15a-2 | `The plan has ended` as a state | A block under every state, with `Close` | The plan stays on the rig after the next launch, and as a state it would hide the others |
| 15a-3 | `Sound it first ...` at each field | Once, over a group of the fields | The same sentence stood there up to twelve times |
| 15a-3 | `worth 855 cr` and `by worth` | `by worth · 855 cr` | No room for both |
| None | | Tow, load, pick up, scrap, release and the whole plan in the menu `More` | They wait for the card `On the ground here` (board 15b) |
| None | | An open field as a red row over the slots | It waits for its band (board 15c) |
| None | | `Raiders: ...` in the card of the site in the ground survey | The warning that the older chart had |

### What the player had on the ground and finds elsewhere

- **The buttons of the rigs** are the chips. **The four ores** are the tabs over the readings. **`STAKE CLAIM`** is `Claims`.
- **`DRIVE QUEST POCKET`** is the row with the diamond, or the button under the line of the quest. **The strip `1. SCAN` to `5. RECOVER`** is the diamond on the slot or the row of the step.
- **`QUIET SND`** is `quietly` in slot 2. **`POST: GUARD`** is the list in the card of the rig.
- **`STOP RUN`, `CLEAR PLAN`, `DUMP SPOIL`** are on the card: `Stop the run`, `Clear the plan`, `Dump the hopper`. **`TOW`, `LOAD`, `PICKUP`, `SCRAP` and `PLAN`** are in `More`.
- **The way home, the fuel and the provisions** are on the panel of the helm, once the last rig is in. Keys 7 and 8 do nothing on the ground.
- **The minimap, the list of contacts, the brackets, the strip with heading and speed, the unit frame and the tracker** step back on the ground. The map, the readings, the card of the rig and the line of the
  quest have what they had. Heading is the arrow on the map. The speed is gone.
- **Gone by the rule that nothing is picked for the player:** `DRIVE NEAREST POCKET`, `AUTO-FILL`, the filter `RICH`, `FLEET TRIAGE`, the line with the best port and the sum of all hoppers, and
  the colors of the ground by what a reading is worth.
- **Gone by the owner's ruling on the wait:** the sentence that a scan or a sounding shortens it. It does not any more.
- **Typed:** `+tv/1/permissions`, `+tv/quiet on`, `+tv/1 tow #<hull>`, and a scrap or a pick up of a number that is not in reach.

### Left

- **Boards 15b and 15c**, which take `More` and the red row of a field away.
- **Not from the server:** the cell of the ramp, so slot 6 says `the drive and 13 s` also beside it, what a rig has in tow, whether the player may mine a claimed block, and how much is left in a pocket.
- **Not run against a real server.** Maps and states come from recorded stories and frames made out of them.

## 16. The sale from the locker, and the cargo window (boards 13-1 to 13-3) as it is built

What it does is in [07](07-unity-client.md#the-cargo-window). The pictures to put beside the boards:

| Board | Pictures |
|---|---|
| 13-1 | `cargo-charter`, `cargo-hold`, `cargo-hold-full`, `cargo-locker`, `cargo-charter-locker`, `cargo-charter-all` |
| 13-2 | `cargo-own`, `cargo-many` |
| 13-3 | `cargo-under-way`, `cargo-aboard`, `cargo-empty`, `cargo-no-ship`, `cargo-rent` |
| Without a board | `trade-wanted-locker`, `cargo-cleared`, `cargo-pilot`, `cargo-no-place`, `cargo-stopped`, `cargo-lost-connection` |

No locker with goods in it was ever recorded, so the frames of all lockers are made.

### What differs from the boards

The owner can overrule each.

| Board | Drawn | Built | Why |
|---|---|---|---|
| None | | Under `Wanted` a row under each bid of a person: `from your locker` | The cargo window stops selling, and the Exchange could not sell from the locker while the ship is there |
| None | | The locker sells while the ship is cleared to leave | The server asks nothing of the ship for it |
| All | `Selling is on the Exchange, under In hold: one place, with one sum.` | `Refresh` stands there | The sentence speaks of the screen, and what lies in the locker sells under `Wanted` |
| 13-1 | The rent as a line of the table | `Its rent is 1 cr a started tonne each hour (each game day).` | It has no room beside its name |
| 13-2 | The volume in a column of its own | Under the mass where goods can move | The acts need the room |
| 13-2 | `All`, off when the typed amount is too much | `All 14 t` or `What fits, 4 t`, whatever is typed | As ruled |
| 13-2 | A lot of the locker goes back whole | The same acts on both sides. In the locker they stand on a row under the name | They have no room beside it at 362 |
| 13-2 | Fuel and provisions have no act | On an own ship they go into the locker too | It was so before |
| 13-3 | The small states beside the list | Away from a port the list has the whole width | There is no locker to show |
| None | | A press on a row opens it | The card at the right had that. Its place is the locker's |

### What the player had and finds elsewhere

- **`SELL`, `SELL HERE`, the best offers and what each port pays** are in `In hold`. **`SELL LOCKER`** is the row under a bid in `Wanted`.
- **`TURNAROUND`, `FUEL`, `STORES`, `ALL`** are the top-up of the Exchange and of `Departure`. `Fuel and stores` leads to the shop.
- **`STASH`, `LOAD`** are `Into the locker` and `Into the hold`. **`STOW ALL`, `LOAD ALL`** are `All that fits`. `LOAD ALL` counted the tonnes alone, and the server refused the rest.
- **`CHECK DEBTS`** is `Pay the rent`. **`CO-OP / REFIT`, `WORKS / YARD`, `CREW & JOBS`** are on the panel bar and in the tabs.
- **Gone by the rule that nothing is picked or praised:** the worth of the cargo and of the locker, the gain, what each port pays for all of it, the sorts by worth and by gain,
  the reference price, and what refining would bring.
- **Gone:** the filters by kind of good (the search finds them, and the supplies stand apart), the icon, the category and the code of a good, its share of the hold in percent, and the rent for seven days.

### Left

- **Not from the server:** why a part of a good is held, and out of which store a listing sells. A sale out of the locker sends no hint for `port.trade/locker` before the goods leave, so the client asks by itself after its
  own sales, and one that was typed in another client shows only then.
- **What a ship takes at all** (`accepts`) counts in the cargo window alone. The Exchange still offers ore to a ship that has no place for it, and the server refuses the sale.
- **The two links to the jobs** open `Board` and `In hand` of §18. `Pay the rent` and the credits open the debts under `Money` (§17).
- **With rent that is owed** and three goods in the locker the card scrolls by half a row at 1600 by 900.
- **Not run against a real server:** a sale out of the locker beside a docked hold, a pilot of an organization, a ship for sale. Nobody pressed it by hand.

## 17. Money, and prices and listings (boards 10a and 10b) as they are built

What they do is in [07](07-unity-client.md#money). The pictures to put beside the boards:

| Board | Pictures |
|---|---|
| 10a-1 | `coop-treasury`, `money-quiet`, `money-late`, `money-none` |
| 10a-2 | `money-contracts`, `money-contract-raw`, `money-disputed` |
| 10a-3 | `money-accounts`, `money-set-aside`, `money-pick`, `money-signatures-wait` |
| 10a-4 | `coop-assets`, `coop-loans`, `coop-vaults` |
| 10b-1 | `trade-history`, `prices-one-week`, `prices-one-side`, `trade-depth`, `prices-goods`, `prices-away` |
| 10b-2 | `trade-listings`, `trade-listings-confirm`, `trade-listings-refused`, `yours-states`, `yours-ship` |
| 10b-3 | `offer-ask`, `offer-ask-org`, `offer-ship`, `offer-bid`, `offer-unread`, `offer-away` |
| Without a board | `money-signatures`, `trade-debts`, `prices-lots` |
| The parts alone | `kit-prices` |

### What differs from the boards

The owner can overrule each.

| Board | Drawn | Built | Why |
|---|---|---|---|
| 10a-1 | `lapses in 23 h (23 game days)` | `lapses in 23 h 57 min`, real time alone | A signature runs on the real clock, and no minute is hidden |
| 10a-1 | The berth under `Needs you` with `Pay now` off | A quiet line at the foot of the account, with the link `Debts` | It pays itself, as the brief says. It comes under `Needs you` when the account does not cover it or it is late |
| 10a-1 | `Needs you` as a title, the other accounts in a frame | A head and rows of one list | The list scrolls as one |
| 10a-1 | `It is the last signature` for every payment | Only for a payment out of one account | With several the server does not say for which the player signs |
| 10a-1 | `Release and Take it stand in Accounts.` | Left out | As the brief says |
| 10a-2 | A sum held for the other side | Rows of the parties alone | The feed has no such sum |
| 10a-3 | `Who may use it` | `Rule for signatures` | It is what the command prints |
| 10a-3 | People as who gets a payment, and a reason | `Pay` picks an account, and has no reason. Both stand in `Set aside` | The server pays into accounts and keeps no reason |
| 10a-4 | `20 cr an hour when full` beside a vault, its port | The port of a hold alone | No rent and no place in the feed |
| 10a-4 | Things and vaults on one page | A section each | The sidebar has both |
| 10a-4 | `Put in` and `Withdraw` beside the vault | Beside the thing. Where it can go into several vaults, a list of them | The server moves one thing at a time. The pick in the list is the first press, and into the player's own vault it sends |
| 10b-1 | No title | `Prices`, with the port beside it | The frame has one for every section |
| 10b-1 | `nobody sells it now` | `no house sells it now` | The figure is of the houses alone. A player can sell it all the same, and stands in the book beside it |
| 10b-1 | The scale of the chart | Its lowest line is never over the lowest price | The line under the chart says where the scale starts, and that has to be true |
| 10b-1, 10b-2 | `13 d left (312 game days)` | `13 d 23 h left, in real days` | A listing runs on the real clock |
| 10b-1 | `a house` in each row | Only when the board has just as many listings as the row says | The feed of the book names nobody. A port with more than 20 offers can show none |
| 10b-2 | `listing fee 60 cr, paid` | Left out | No field has it |
| 10b-3 | The field for another market | Gone | As the brief says. It can be typed |
| 10b-3 | `14` in the field for the days | Empty, with a pale 14 in it, and beside it `1 to 90, real days; 14 when empty` | 14 is the server's own. The older form wrote 7 |
| 10b-2 | `4 that are open` | `4 open or paid for` | An order that is paid and a sale that waits for its goods count too |
| 10b-2 | `bought` at an order that is still to be paid | `offered at Ceres Freeport`. `bought` stands at a paid one | Nothing is bought until it is paid |
| 10b-3 | The name of a long lot on one line | It stands whole under its box where the box has no room | Two lots can differ in the grade or the owner alone |
| 10b-3 | The sums over the whole card | They scroll between the fields and the foot where there is no room | No button moves at the first press |
| None | | No box at the foot for the server's replies, which the older tab had | The log has every line, and a refusal stands under its row. What an act only prints has under its button `The answer comes in the log.` |
| None | | The credits in the head are a link to the money | As the brief proposes |

### What the player had and finds elsewhere

| Before, in `24-week history` | Now |
|---|---|
| `Treasury`, `Assets`, `Vaults`, the cards of the debts | The tab `Money` |
| Twenty chips of goods, `Load Quest Trend` | The box of the good, which opens on that of the quest |
| `Depth: Here` with six ports to step through | `The book here` and `Other ports` |
| `Post Ask`, `Post Bid`, `Lots`, `Open Locker` | `Post an offer` and `Lots`. The locker is opened beside the bid |
| `WITHDRAW`, `ACCEPT QUOTE`, `ACCEPT ALL`, `ASK AGAIN` | `Yours`: `Withdraw`, `Pay`, `Pay all`, `Ask again` |
| `Crystallize`, `LINEAGE` | `Make a lot`, `Where it came from` |

- **Gone by the rule that nothing is picked for the player:** `UNDERCUT` by 1 percent (`1 under the ask` is 1 cr now), `WITHDRAW ALL STALE`, the signals to buy and to sell, percents against the average, how many
  the money buys, what the hold is worth, the best port, the mark `TOP OF BOOK`.
- **Gone as figures:** the band of prices, the average by amount, the sums up to a price.
- **Typed:** `+market/quote` for a listing by its number, `+market/show`, a listing at another port (`+market/post ... market=`), a payment out of an account that is in no list of the player (`@econ/pay`), and a thing lent to a
  typed name.

### Left

- **Not from the server:** the port of a vault, who may use an account, for which accounts of a payment the player signs, why an organization's debt cannot be paid, which port takes an import duty, who stands behind a row of the book, and how many places for
  listings an organization has left.
- **Nothing tells of a signature that came** but the log: the form keeps the payment, and the player sends it again.
- **Aboard, `Post an offer` can have `Step ashore` twice:** in the band of the quest and on the page.
- **That a bid for a part is delivered into a locker** was read in the code and not followed to its end.
- **Not run against a real server.** The 24 weeks of the chart are invented, since the recorded world is a week old. Most crowded frames are made by hand.

## 18. The fight on the ground, with squad and orders (boards 16a and 16b) as it is built

What it does is in [07](07-unity-client.md#the-fight). The pictures to put beside the boards:

| Board | Pictures |
|---|---|
| 16a-1 | `fight-cold` |
| 16a-2 | `fight`, `cockpit-seat`, `fight-heat`, `fight-lost-gun`, `fight-two-guns` |
| 16a-3 | `fight-hold`, `fight-map-near`, `fight-map-whole`, `fight-crowd`, `fight-crowd-open` |
| 16a-4 | `target-read`, `target-unread`, `target-far`, `target-unknown`, `target-friend`, `target-neutral`, `target-wreck`, `target-no-lock`, `target-none`, `target-rule-asks` |
| 16a-5 | `fight-more`, `fight-more-cold`, `fight-concede`, `rules-none`, `rules-four`, `rules-six`, `rules-percent` |
| 16b-1 | `squad-leader`, `squad-two`, `squad-ordered`, `squad-run-out`, `squad-holds-fire`, `squad-places`, `squad-support`, `squad-refused`, `squad-unread`, `squad-pair` |
| 16b-2 | `squad-to-me`, `squad-to-me-short`, `squad-answered` |
| Without a board | `fight-hurt`, `fight-body-tank`, `fight-body-biped`, `fight-drill`, `fight-short`, `fight-wreck`, `fight-field`, `fight-field-line`, `fight-map-window`, `fight-no-map`, `fight-log-open`, `fight-optics`, `fight-jammer`, `fight-immobile`, `fight-exit-center`, `fight-exit-bay`, `fight-refused`, `fight-line-lost`, `fight-beside-panel`, `fight-alerts`, `fight-clean`, `rules-no-room`, `rules-rom`, `rules-and-order`, `fight-palette`, `fight-directory`, `fight-directory-now`, `fight-signals` |
| The parts alone | `kit-fight` |

The compact HUD changes nothing in a fight, so it has no picture. A test holds that.

### What differs from the boards

The owner can overrule each.

| Board | Drawn | Built | Why |
|---|---|---|---|
| All | 1 to 4 set the speed | 1 to 3 fire the gun of their slot. W and S set the speed | As ruled |
| None | | The chance of each gun in one line of the target card, and in no other place | As ruled. It is the server's own figure, and nothing is ordered by it |
| All | `Space` under the cannon | It goes to the next gun when the cannon is shot off | That is the gun that the server fires then |
| 16a-3 | The zone to hold as a ring | A square, on the map and on the ground | The server asks for a square |
| 16a-5 | `Fire by rule` | It sends the rule alone. The line says `Holding fire, 3 rules wait` while the fire is held | It took back the player's own `Hold fire` before |
| All | A hostile contact as a red diamond | A red triangle that points down. One that is not told apart has a broken ring, a friend a dot, a neutral one a square and a wreck a cross | The diamond is the quest's, and each side can be told without its color |
| All | The places as square keys | Round pills | No key drives there |
| 16a-4 | `intact` in green for each part, over a whole bar | `mostly whole`, `damaged`, `badly damaged`, `destroyed`, over three steps | The reading has four grades and no percent |
| 16a | The sides in red and blue | The words `red team` and `blue team`. Red is hostile, with a mark for each side | Red had two meanings |
| None | | An open field has the same screen, without a match, without `Concede` and with `Exit` off | The server sends the same feed there, and no board says a word about it |
| 16b-1 | The squad aboard a ship | It stands in the center alone, and only for who may order somebody | The server lets nobody order aboard |
| 16b-1 | | An order says how long it stands, and when it has run out | In the server's own words |
| 16b-1 | Five orders with a second line in a row | Engage, Advance to and Hold with theirs, then the four others | No room in 352 |
| 16b-1 | `An order is advice. ...` | Not there | It is a note, and an answer `Wilco` is no deed |
| 16a | The line over the strip is cut beside a panel | It wraps and grows upward. While a list is open it stands beside the list | No sentence of the server is cut, and nothing lies over `Startup` |
| 16a | The list `More` with a thick white line | The chevron and the line of the other lists | One look for all lists |
| 16a | The reason of a slot that is off | In a strip over the line, for what the pointer is on, with the full load of a gun | No slot has room for it |
| 16a | `Space` in the slot of the main gun at all times | Not while it loads or is out of reach | No room for rounds, word and key. `Fire` has the key |
| 16a-4 | Two guns out of reach one by one | `Laser 80% · out of reach: Cannon, Machine gun` | No room |
| 16a-4 | Four buttons without a lock | `Next` alone | The slots and the keys have the others |
| 16a | The own machine drawn from above | Its parts in words with bars, and a sign where a quarter or less is left | The server tells plates and no drawing |
| 16a | `Your body` at any height | 180, or one line of 36. The rest of the room goes to the contacts | It has nothing to show between the two |
| None | | A drill says `14:41 until the match ends` too | The limit runs there as well, and no wait is hidden |
| 16a-3 | Two rings around the machine | One, the sight, at its true size | The other one was the reach of a gun, and picked one |
| None | | No tracer and no side when an own plate is hit. The edge of the picture lights at the side of the plate | The server names nobody, and the client had guessed the nearest one |
| 16b-1 | `Support` with every unit | Who gets the order is not in the list where a squad or the one machine of a pair is picked | The server makes an order to support oneself into one to engage |
| 16a | `seen 2 s ago` counted on | It is the age that the newest frame tells | The sensors see a contact anew each second and the server sends no frame for that. It sends one as soon as the age passes a second |
| 16a-1 | The third size of the map reads `whole field` | `all loaded` while a large ground comes in windows | The rest is not loaded |

### What the player had in a fight and finds elsewhere

- **`FIRE BEST`, `FIRE MAIN`** is `Fire`, and **`VOLLEY`** is `Volley`, both in the card of the target. **The gun buttons** are slots 1 to 3, with seconds and no bar, since the whole time of a reload is not sent.
- **`STARTUP`** is on the line of alerts, **`ALL STOP`** on the strip, **`SCAN` and `HOLD/FREE`** are slots, **`EMCON`** is the jammer in `More`. **`CAM VIEW`, `OPTICS`, `EXIT POD`** are the last three slots.
- **`NEXT`, `NEXT FOE`** are `Next`. **`FACE`, `DRIVE`, `FLK L`, `FLK R`, `BREAK`, `ANGLE`** are in `More`, against the lock. **`VENT`** is `Hold fire` on the line. **The places** are the pills, and the poles in the view.
- **`AUTO-LOCK`, `AUTO-FIRE`, `ODDS`, `RULES`, the chips and `CLEAR ALL`**, and **the strip with profiles and postures**, are the drawer. The foot of `Your body` opens it, and so does `Rules and mind` in the palette.
- **The squad buttons** are the card of the squad. **`WILCO` and `NEGATIVE`** are on the order. The slots of a detachment pick who is ordered, and no longer write into the line of the log.
- **The log of the fight** is the tab `COMBAT`. **Both drawings of armor** are `Your body` and the parts of the target. **The strip at the top, the compass, the minimap, the list of targets, both frames and the tracker** step back: header, card, map and lists
  have what they had.
- **Gone by the rule that nothing is picked for the player:** `LOCK BEST`, the order by the chance to hit, the closest threat, the exposed rear, the advice on the range, the forecast of the heat, cover and line of sight by the client's own sums, and the better side of the own armor.
- **Gone since nobody can know it:** `RED ALIVE`, `BLUE ALIVE`, and who holds the zone.
- **Gone:** `REV`, `50%`, `MAX`, `HDG`, `EVADE`, `AMBUSH`, `ASSAULT` (speed and heading by the keys), the filters, the number of the match, the words that drifted over the view, the beam to the lock and the disks under the machines.
  `DRIVE HOLD` and `DRIVE OFF` are typed.
- **Gone until the simulator is drawn anew:** the card after the own loss, with `REPLAY`, `COPY DEBRIEF` and `MATCH HISTORY`. The window of the simulator has the history. The ghost, the leader and the medals of a drill stand on its page.

### Left

- **The end of a match** (board 16c) and the window of the simulator (17a). The view closes at the end as before.
- **Not from the server:** who holds the zone, the whole time of a reload, what a slot was ordered by somebody else, and how a player answered an order.
- **Orders on the map** of the sites of a field (claims, crates) are not drawn.
- **Not run against a real server**, and nobody pressed it by hand. The frames are recorded stories and what is made out of them.

## 19. Jobs and crew (boards 11-1 to 11-5) as they are built

What they do is in [07](07-unity-client.md#jobs-and-crew). The pictures to put beside the boards:

| Board | Pictures |
|---|---|
| 11-1 | `trade-jobs`, `jobs-escort`, `jobs-long`, `jobs-mine`, `jobs-away`, `jobs-other-port`, `jobs-quest` |
| 11-2 | `trade-jobs-work`, `jobs-withdraw` |
| 11-3 | `trade-jobs-crew`, `crew-hire`, `crew-owed`, `trade-jobs-passengers`, `passengers-finished` |
| 11-4 | `trade-jobs-salvage`, `salvage-contest`, `salvage-authorize`, `salvage-retrieval`, `salvage-evidence` |
| 11-5 | `post-haul`, `post-haul-empty`, `post-haul-short`, `post-haul-no-locker`, `post-haul-org`, `post-haul-typed`, `post-escort`, `post-escort-haul`, `post-escort-field` |
| Without a board | `post-haul-aboard` |

The server was recorded without goods in a locker, a claim of somebody else, and ships and rigs of the player's own. Those frames are made.

### What differs from the boards

The owner can overrule each.

| Board | Drawn | Built | Why |
|---|---|---|---|
| 11-1 | No title | `Job board`, as every section has one | One frame for all tabs |
| 11-1 | What can be taken first, then by pay a tonne | What can be taken first, then by time left, in the order of the server | As ruled. Before, the client also moved the jobs for the planned port to the top. Now they say `ends at the port of your plan` |
| 11-1 | The mark stands at the Salt Moth | At no ship while more than one can go | No pick for the player |
| 11-1 | `Hand` `10 cr an hour` | `asks 10 cr`, `you pay it, by the hour` | The other figures of the column are what the player gets |
| 11-1 | The reason over the surveys: `It holds up the three surveys.` | `It holds up the 3 jobs under it.` | It can stand over several kinds |
| 11-1, 11-2 | `3 t metal concentrate` | `3 t of metal concentrate` | The words of the other tabs |
| 11-1, 11-2 | No band | The band of the quest, as on the other tabs. For a quest that wants a survey `Show the surveys`, or `Show the survey in hand` | Before, every quest that mines had `Filter Surveys`, and the end of the tour `Browse Haulage` |
| 11-2 | In the order of the game | By time left, what is over first | As ruled |
| 11-2 | `posted`, `waits for a taker`, no time | The words of the server, and until when it waits | As the brief says |
| 11-2 | `your fee of 250 cr is held` | `the fee of 250 cr is held` | The feed names the member who posted a job and not the organization for which they did |
| 11-2 | A job that is over has `Its time is over.` alone | The words of the server too. No time where the work is done, or where a retrieval still waits on the board | The time is over then, and the job is not |
| 11-3 | Crew and passengers on one page | A section each | The sidebar has both |
| 11-3 | `Hand` under `For hire` | On the board, under `Crew`, and `For hire` has a link there | The feed has a player who offers to work there |
| 11-3 | `Ask to leave the rig`, off | Not there | Nobody can leave a rig who does not sit in one |
| 11-3 | `last aboard OWP-TV-01` of somebody who is captured | Nothing | No field has it |
| 11-3 | The fare in the second line | A column of its own | It has five states |
| 11-4 | A form `File a claim` with a list of hulls | `File claim` in the row of the hull | The server sends a row for each hull that the player can claim |
| 11-4 | `Hand over evidence` in the row, and the other acts as a text | Buttons at the foot, each of which opens its form (`Hand over evidence` only for who holds some). `Contest` and `Read the black box` stand in the row | A form needs a person, a port or a fee |
| 11-4 | No grounds of a contest | Four rows with a mark under the hull | The pick can be changed, and the reason of the server has room |
| 11-4 | No fee of a retrieval | It has to be typed. `Ask for the quote` has the answer in the log | No feed has the quote of the recovery house, and the second press has to name the sum |
| 11-5 | The form filled in | Empty | Before, it opened with 10 t of volatiles for 250 cr |
| 11-5 | No limit for the declared value | `The declared value is at most what the goods are worth by the game's own reference, and that when it is empty.` | No feed says that price. The refusal names it |
| 11-5 | The lines about the locker under the fields | Beside the form, with how long it waits for a taker | Under the eight rows of an organization they would have to be scrolled to |
| 11-5 | `For`, one player | `you`, or an organization. One that the accounts do not name can be typed, here and under `Into vault of` | The server has no haul for one player. It lets members post who cannot see the account, and deliver into the vault of another organization |
| None | | No box at the foot for the replies of the server | The log has every line, and a refusal stands under its row |

### What the player had and finds elsewhere

| Before | Now |
|---|---|
| `All Jobs`, `Haulage`, `Escort`, `Survey`, `Retrieval`, `Passage`, `Crew Jobs`, `Takeable Only`, `Board: Here` | The pills, the tick and the box of `Board` |
| The rows of jobs, work, hire, crew, passengers, salvage and hulls | Their sections, with every act |
| `Post Haul`, `Post Escort`, `Job #`, `Good`, `Qty t`, `Fee cr`, `Value cr`, `As org`, `Into org`, `Site` | `Post a job`. The haul to be guarded is picked from a list |
| `[HAUL READY]`, `[HAUL BLOCKED]`, `OPEN LOCKER`, `STOW` | The hints and reasons of the form, `Open a locker`, `Move 6 t into the locker` |
| `RETRIEVE`, `AUTHORIZE`, `HAND OVER EVIDENCE` with typed fields | The three forms of `Salvage` |
| `BLACK BOX`, `Ground`, `CONTEST` | The row of the hull |
| `Refresh Jobs`, `REFRESH` | `Refresh` in the head |
| `Medical` | The sheet (C) |

- **Gone by the rule that nothing is advised:** what the haul would bring at the other port, and the net of it. `Prices` has what other ports pay.
- **Gone:** the numbers of jobs, hulls and persons, except where two rows read the same. To whom the wage of somebody already hired goes, and the contract number of a claim.
- **The first press of a form** sent its line without `go`, and the log had the server's preview. The second press names what the client knows of that. Two sums are missing, since no feed
  has them: the declared value and the bond of a haul whose value was left empty (the sentence says that it is the highest one that the game allows, and that the hauler leaves a quarter of it),
  and the quote of Tycho Mutual for a retrieval (`Ask for the quote` has the answer in the log).

### Left

- **Not from the server:** for which organization a job was posted, the worth up to which a haul can be declared, the quote of the recovery house, how many jobs of each kind a full board has, and flags for the grounds of a contest and the black box.
- **The wait of a retrieval** can be set on a server (`retrieval_window_ic_days`). The client says 28 game days, as the server does when nobody has set it.
- **Typed:** `as=` when a job is taken for an organization, `+salvage/ask` and `+salvage/refuse` for the consent of a landholder, `until=` of an authorization, and the log of the registry. Also an escort for the ship or the rig of an organization whose things the player cannot see: an
  organization can be typed in `For`, and no ship.
- **While one kind of a board with more than 32 jobs is open,** `All 41` is the number of the last whole board.
- **The quest `Work worth signing`** still tells the player to finish within seven game days. The server gives 28.
- **The web and the terminal** keep their own desk of the jobs, and `jobs_desk_words.json` holds those two alone.
- **Not run against a real server:** a claim, a hire, an organization, a second player. Nobody pressed it by hand.

## 20. The Dossier (boards 12-1 to 12-5) as it is built

What it does is in [07](07-unity-client.md#the-dossier). The pictures to put beside the boards:

| Board | Pictures |
|---|---|
| 12-1 | `sheet-pilot`, `look-none`, `look-celeste`, `look-remove`, `license-grace`, `license-none`, `license-other` |
| 12-2 | `avatar-hair`, `avatar-gear`, `avatar-colors`, `self-held`, `self-stranded`, `self-treated` |
| 12-3 | `coop-charter`, `charter-desk`, `charter-enough`, `charter-walk`, `charter-ended`, `charter-not-in-force`, `sheet-ship`, `trade-posture`, `trade-captives`, `ship-none`, `ship-stopped`, `ship-berth-owed` |
| 12-4 | `sheet-space-fit`, `space-fit-port`, `space-fit-work`, `space-fit-untold` |
| 12-5 | `sheet-ground`, `rigs-two`, `rigs-past-term`, `rigs-none`, `rigs-no-bay`, `sheet-page`, `sheet-refused`, `sheet-missing` |
| The parts alone | `kit-dossier` |

### What differs from the boards

The owner can overrule each.

| Board | Drawn | Built | Why |
|---|---|---|---|
| All | `Step out of character` always on | By the room: off with its reason aboard and in the field, and `Return to character` out of it | The server refuses it there |
| 12-1 | A body and an outfit that are picked have a line and a fill | Their name stands beside the label too | No state by color alone |
| 12-1 | `1 of 6` faces | `1 of 3` | So many has that body |
| 12-1 | Suit colors with a tick | `as the outfit` and no tick, until the outfit is `Custom Trim` | Every other outfit has colors of its own |
| 12-1, 12-2 | `Saved` after the press | `Sent`, and `Saved` when the server holds it | It can refuse. Without a connection nothing is saved, not even on this computer |
| 12-2 | The game's line for the look on the screen | Left out, and the line says that it is about the saved look | The board calls it proposed |
| 12-3 | Both acts of the charter and the posture on together | Never together | A ship is handed back at the desk, and the posture is set aboard |
| 12-3 | No way to the desk | `Walk to the Registry & Co-op Desk`, ashore at its port with the ship there | It is the one thing that the player can do about the reason |
| 12-3 | One ship with its charter | A charter that is not in force stands under the rows of the ship at the top, with its figures and the reasons of the server | The server lists no ship without a charter in force |
| 12-3 | The rate of a berth always | Only where one debt and one berth are all there are | The debt names neither port nor ship |
| 12-3 | `Confirm` for a release | Red, `Confirm release` | It cannot be undone, as in the works before |
| 12-4 | `Sensors intact` | The damaged systems alone, and else `No system is damaged.`, or `Its systems are not told to you.` | The server sends faults and no list of what there is |
| 12-4 | One patch | Damage control works on one, and each of the others says what it follows and how long both take | Its own time stands still until its turn |
| 12-4 | One state | `As the helm has it now.` or `As the ship bay has it.` | The cockpit knows the guns only in an encounter |
| 12-4 | Scan and emissions | Left out | They are at the helm |
| 12-5 | `Vehicle bay` ashore | Aboard alone, and it walks. Elsewhere a line says where the acts are | The server refuses them ashore |
| 12-5 | Two pages on one board | Each over the whole width, in two columns | |
| 12-5 | Chassis and vitals | Left out, and Unity no longer asks for them | This game has no vitals, and the sections stand in the ship bay and in the fight |
| 12-5 | A sheet | Where there never was one, the words of the server, `+chargen` and `Try again`. One that came before stays, paler, under the line of the server | A character has none until the player makes one |

### What the player had and finds elsewhere

| Before, in the sheet | Now |
|---|---|
| `SAVE`, `RESET` | `Save look`, and for the second `Undo changes` and `Remove my look` |
| `STEP OOC`, `RETURN IC` | One word at the tabs |
| `BUY HER OUT`, `HAND HER BACK` | `Buy the ship`, `Hand the ship back` |
| `EXTRACT`, `MEDICAL / CONDITION` | The condition on `Pilot and look` |
| `Posture and captives` of the works | `Ship` |
| The credit line with what is posted and held | `Money`, `Accounts` |
| Quest, tour, next command | The tracker and the Journal |
| `TAC SCAN`, `EMCON GHOST`, `EMCON STANDARD` | The helm |
| `SIMULATOR HONORS` | The window of the simulator |
| Rover and arena rig | `Rigs`; the rest on the screens of the rig and of the fight |

- **Gone by the rules:** `BUYOUT FORECAST`, the chances to hit, the damage at the lock, the time of flight.
- **Gone as figures:** `Corridor Readiness`, the estimated pay of the cargo, the relay lag, the ships at the berth, the chassis and the vitals.
- **Typed:** `+ship`, `+ship/orders`, `+tv/1`, `+tv/1 scan`, and in a fight `STATUS`.

### Left

- **Not from the server:** whether `+ooc` is open and why not, the rent of a berth on the row of its ship, the kind of a reason that an act is off.
- **The bought figures were not in the pictures**, so bodies, faces and hair have to be looked at in a running client.
- **Not run against a real server.** Most crowded frames are made by hand.
