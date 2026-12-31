# The frame and the small windows: facts for boards 1 to 4

Part of [the brief](README.md). Sample values come from recorded frames of the server or from the content, read at `2198fab05` on 2026-12-29 and checked a second time. Names in `code` are fields of the feeds in [08-panel-feeds.md](../08-panel-feeds.md).

**One rule for time:** the player reads real time first and time of the game in brackets. One day of the game is one real hour.

## Board 3. Detail window

**What it is for**
One side panel for everything small that needs the player for a moment: a talk with a person, a thing the player looks at, a short desk, or a question from the game. Today it is one centered window of 780 by 520 units with four parts: title, scrolling text, an optional input line, and a list of buttons. It opens on E or F at a person, on E at a plaque, or by itself when the server asks something.

**Must show**
- Title. For a person their name, `NADIA OKAFOR-SATO`. For a server question it is always `PORT / SYSTEM REQUEST`, which players should not have to read. Give it a plain title.
- Person: a role line, then the talk text "Speak directly with **Nadia Okafor-Sato**. Type a question below or choose a quick topic:".
- Person with a quest: next step, first objective, reward, and readiness lines such as `[RECOVER RIG FIRST] CARBON ORE: 0/1 t` (built by the client from `tacsim.quests` and the ship).
- Thing (`detail-note`): the room text from the pack. Exchange Hall begins "A long hall under a price board that fills the whole north wall, white figures on black" and runs to about 750 characters. Smaller things exist too: "sample tap", "roller door".
- Question from the game: `prompt`, `kind` and `options`. Real wording in the scene code: "It has been your turn in scene #12 for 10 minutes. Pass, or hold it?" with `Pass` and `Hold` (both numbers are fill-ins). Another ends "Do you agree with ending it here?"
- Shops of a keeper, from `port.trade` `shops`: `Ice and fuel` (Rosalind Qureshi-Mbeki), `Ship's stores` (Dov Akintola), `Metals and ore` (Margit Søndergaard-Achebe).
- License block when the window sells one: fee `2500.00cr` for `168` in-game days (`port.operations` `license.fee_text`, `term_ic_days`).
- Co-op sign-on. It costs nothing: the Co-op pays the captain a stake of `25000.00cr`, once for each account ("It pays an account its stake of 25000.00cr once, and yours has had it."). A charter ends after 7 days without a departure, and the Co-op takes the ship back. Also buyout `90000.00cr`, share "a quarter", free ships `5` of `8` (`port.finance` `coop_offer`).

**Acts**
- Confirm / Decline -> answers the question. One press.
- Pass / Hold (any `options`) -> sends that option.
- Submit, or Enter in the box -> sends the typed line.
- Cancel, Close or Esc -> answers the server with "cancel" today, which counts as an answer. **New:** Esc sends nothing and puts the question back on its card. A button of its own says no.
- Topic buttons, for example "Ask about bunks & crew calls" or "Who's in port?" (Ma Petrossian) -> speak that line to the person. Two to three topics each.
- "Open shop: Ice and fuel" -> opens that shop. Other desks read "Open desk: ...".
- "[$] Ask for a fare" (passenger), "[#] Crew terms" (person for hire).
- Up to two buy and two sell buttons for goods, with amount and total -> **second press**.
- Buy license -> **second press**. Lease surface rig -> the first press prints the terms, the **second press** signs. The lease costs `1400.00cr` and takes a deposit of `5000.00cr`; show both.
- Sign on (Co-op) -> **second press**. Off without a name: "Give the ship a name first."
- Offer buttons from this person (`panel.offers` with a `from`) also stand in this window, above the topics.

**States to draw**
- A person with no quest and no shop: text, two or three topics, input line.
- A shopkeeper with a quest: quest button first, then buys, then the shop, then topics. This is the fullest case, about eight buttons.
- Question with yes and no. Question with a text line. Question with named options.
- A thing: text only, no buttons and no input line.
- Waiting for the person: "Rosalind Qureshi-Mbeki is thinking..." under the talk. Replies stack under the text, 30 lines kept, scrolled to the newest.
- An act armed for its second press, one sent, and one off with its reason.
- Long text that scrolls, with the buttons still in sight.

**Limits**
- The kinds `text` and `target` (a name or #id) exist, but I found no game code that sends them. Only scenes send questions now, as yes/no or named options.
- The wording in the two test pictures ("Seal the outcome of this scene?", "Name this scene.") is made up for the pictures.
- A scene question lapses after 15 minutes and then counts as an abstention. The field `deadline_ms` reaches the client, but nothing shows it.
- Today a first press here changes only a line in the log, not the button. The armed button is new.
- Opening this window closes the trade window. Only one detail window exists at a time.
- Esc closes it. E and F are the use and talk keys and must keep working as letters in the input line.

**Open question** May a server question take the panel away from what the player has open? Recommended: no. Show it as a waiting card with the prompt, and open the panel on a click. Draw a remaining-time line, since the field is there.

---

## Board 4. Quest offer of a person

**What it is for**
A person offers a quest, checks progress, or takes it back. It opens on E at a person with a quest mark, from the target frame, and from the tracker. Every step of the tour goes through it.

**Must show**
- State mark and title: `!` for an offer, `?` for one in hand. Title `Fit Out for the Surface` (`available[].title`).
- Who: "Offered by Rosalind Qureshi-Mbeki" (`giver_name`), and "Turn in to: ..." when `turn_in_name` is another person.
- Step of the tour: `[Step 3/8]`. The client works it out from the quest key.
- Introduction (`introduction`), 282 to 696 characters in the tour and up to 1,230 elsewhere. The instructions of one step reach 930. "Your ship has a vehicle bay now. Before you fly, get four things: a prospecting license, a rig in the bay, provisions and propellant. ..."
- Steps (`checkpoints[]`): title, room and instructions. "Get a prospecting license", Exchange Hall. "Have at least 10 provisions aboard", Co-op Chandlery. The instructions carry commands and warnings, so they must be reachable.
- Per step in hand: done, ready to record, or open (`checked`, `live_ready`), plus counts from `progress`: `25/60 bought`, `12/20 sold, payment settling...`.
- Reward (`reward_summary`): "Guided Tour Step 3/8 + Pre-flight sign-off (+10 trust, +5 disposition with Rosalind Qureshi-Mbeki)".
- "Optional. You can abandon and restart it at any time" when `allow_restart` is true.
- What stands in the way of turning in: hold, stores, tank.

**Acts**
- Accept quest -> `accept_cmd`. One press, the window closes.
- Not now -> closes, sends nothing. The offer stays.
- Decline -> `decline_cmd`, **second press** ("Confirm decline"). It is permanent. Only for quests that cannot be restarted, so **tour steps never show it**.
- Verify objective -> `check_cmd`. Reads "Verify & turn in" when this person takes the quest. The client then goes on by itself, checks up to four more steps and turns the quest in, so draw a "checking" state and no second button.
- Complete quest -> `finish_cmd`.
- Recover rig -> `+tv/1 recover go`. Replaces Complete until the ore is aboard.
- Track on HUD -> when nothing can be done here.
- Show route -> draws the way and closes.
- Quest 1/2 -> next quest of this person. Turn-ins come first, then tour offers, then others.
- Open shop: Ship's stores -> closes this and opens the shop. One button per shop.
- Abandon quest -> `abandon_cmd`, **second press** ("Confirm abandon").

**States to draw**
- Offer of a tour step, four steps long, with a shop button (Rosalind, step 3).
- Offer of an optional quest with Decline: `Someone at the next table`, Yusra "Ma" Petrossian, one step.
- In hand, nothing to do here yet: one step done, one half done.
- Checking, after the press.
- Ready to turn in (green).
- Recover rig first (red). It goes ahead of everything else.
- Several quests with one person: `count` is 2 for Ma Petrossian in the recorded marks.
- Turn-in that unlocks the next: the window opens again by itself on the new offer of the same person.
- Between two tour steps (tracker and Journal, not this window): `NEXT GUIDED (8/8)`, "Return Load. Speak: Jonas Achterberg-Nkemelu (Receiving Counter)", with a route, or a Sail button when the person is at another port.
- Tour finished (tracker and Journal): "Corridor Captain. Guided Tour Complete (8/8)." with the jobs board. Dov Akintola then has one more optional quest, `Make Your Ore Worth More`.
- Another quest waits elsewhere: "Ready to hand in: A Return Load for Ceres (Ilse Oduya-Brandt)".

**Limits**
- The feed has no cost, no deposit and no step number. Costs stand only in the prose, and clients may not read prose for buttons or figures.
- Today the detail window has "ACCEPT NOW", which accepts without showing the terms. Drop it.
- No "Record" button per step. Steps are recorded in list order, and the client sends the check itself.
- The body is cut off at the bottom today without scrolling. The new one must scroll.
- The recorded sample frame still says "Step 5/7". The tour has eight steps.
- Esc closes. J opens the Journal, except where it flies the ship.

**Open question** Should the giver's closing words show after a turn-in? They are in the feed (`completed[].completion`: "License, rig, stores and fuel: all there. Take the next job from me before you fly."). Recommended: yes, as one green line at the top of the next offer, or as a short card when no offer follows.

---

## Board 2. Frame additions

**What it is for**
Parts of the always-visible frame that the first round left without a place: the menu, the connection, offers, the target, the talk prompt, notices and the tools of the log.

**Must show**
- **Esc menu**: Options, Minds & Sealing (F10), Report a bug (F12), World and scenes (L), Ground chart (G), Hide HUD (F9), Change character, Quit. A small Bug button stays outside it.
- **Connection**, five words: Online, Connecting, Reconnecting, Session ended, Disconnected.
- **Offers** (`panel.offers`), a row above the input:
  - `Accept Passage: Nadia Okafor-Sato (300.00cr)`, a fare paid to the player
  - `Accept Quote: 1 structural alloy stock (450.00cr)`
  - `Hire Rook Adeyemi (10.00cr an IC day)`
  - `Take Survey ahuna-a (500.00cr)`
  - Two fit today, then `OFFER +5:`. The recorded frame has seven.
- **Target frame**: a mark, name, one line, a distance line and up to three acts. Marks: `!` offer, `?` turn-in, `$` passenger, `#` crew. Line for a passenger: "Seeking paid passage to Stickney Yards". The longest recorded line has 87 characters: "Available for crew (detachment commander; duties: mining, recovery; hiring port: ceres)".
- **Talk prompt** with two keys: `[E] Ice and fuel   [F] Talk to Rosalind Qureshi-Mbeki`.
- **Mail**: unread count on Social, sample 2 (`mail` `folders[].unread`). A short notice also floats up: "IC MAIL: 2 UNREAD".
- **Update chip**: "Update available: <old> -> <new> (<size> MB)", then percent and "Verifying SHA-256 checksum...".
- **Log tools**: search with a count (matches / lines in this tab), timestamps on or off, older lines, "new lines below", an unread mark on each tab (All, Local, Comms, Combat, System).

**Acts**
- An offer that spends (`act` = `spending`: quote, hire, buy core) -> **second press**. The first press shows the whole deed: "Buy 1 structural alloy stock at Stickney Yards for 450.00cr".
- Take survey -> **second press** too, by the client's own list. Fare, quest, party and seat -> one press.
- X on the offer row -> hides these offers until their terms change. It declines nothing.
- Target acts by kind: another pilot Page, Look, Mail. Passenger Talk, Ask fare, Look. Crew Talk, Crew terms, Look. Quest giver Quest or Turn in, Talk, Look; with the quest in hand the second one opens the Exchange, the yard or the Co-op. Plain person Talk, Look, Say. Door or desk Use, Look. Docking Brake, Damp on/off, Abort.
- Update -> downloads, then **closes and restarts the game**.
- Older lines -> loads earlier history. It does nothing more once there is none.
- Quit, Change character -> **second press** (recommended; both are new).

**States to draw**
- Reconnecting: a dashed ring and the word, no amber (rule 6), all windows still open. The client retries after about 0.5, 1, 2, 5 and then every 15 seconds, or after 60 seconds when the server asks for a pause. Commands are **dropped, not queued**: "Disconnected - command not sent."
- Session ended: the whole HUD gives way to the sign-in screen with the server's reason in red, "Somebody signed in with this character elsewhere." Draw it on the sign-in card.
- Connecting and Disconnected: seen mostly around sign-in.
- Offer row: one offer, two plus "+5", one armed, one closed: "Accept Passage: Nadia Okafor-Sato (300.00cr): That ship has no free berth."
- Target too far: "WALK CLOSER". Target blocked: red, with the reason and Use off.
- Talk prompt: one key only (a person with a quest takes E), two keys, and the red "Recover Rig First".
- Esc menu over the station, and over a fight.
- Log with search open and few matches. Log scrolled up with new lines below.

**Limits**
- There is no menu, no quit and no character change in the game today. All three are new.
- Esc order: leave the input field, close the top window, stop the walk or clear the target, and only then open the menu. The menu does not pause anything.
- G, L, M and N are arena keys. G, J and O are helm keys. Show no cap for them on those screens.
- An offer has an end time (`ends`), but no client button shows it now.
- Offers come only from the feed. Never draw a button from a sentence in the log.
- Hide HUD must leave a "Restore HUD [F9]" chip.

**Open question** Should Update ask twice, since it restarts the game? Recommended: yes, "Restart now to update". Show the connection dot also while a terminal is open, at least when it is not Online.

---

## Board 1. Kit of states

**What it is for**
One set of looks for every list, button and field, so that a failed answer never looks like an empty list and a payment never goes out by accident. Every terminal uses it.

**Must show**
- Loading: "Loading..."
- No answer: "No answer from the game." The client asks twice and waits 5 seconds each time.
- Refused: the server's own line. The test pictures use "Too many requests. Wait a moment." A refused sailing order says "No good goes by that name; the goods are metals, volatiles, structural_alloys, ..." and runs to about 300 characters.
- Not for you: "There is nothing here for you."
- Stale: the old data stays, with "This may be out of date. No answer from the game." above it.
- Empty, each list in its own words: "Nothing is for sale.", "No payment waits for your signature.", "Nobody owes anything here."
- Cut short: "12 more not shown." (12 is a fill-in), or "There are more, which are not shown."
- Off with a reason (`..._blocked_text` beside each `can_...`):
  - "You are already aboard."
  - "Occator leases its rigs into a bay docked at Ceres Freeport."
  - "Order 4 is being carried out at the counter; it cannot be changed now."
  - "The work draws 1 of yard fittings, crated from the carrier's hold, which carries 0."
  - "The Brine Lark has no vehicle bay; +coop/refit prospector at the Co-op office in Ceres Freeport fits one."
- Unknown: "The server did not say whether you can." This is neither yes nor no, and the button is off.
- Long names: `Margit Søndergaard-Achebe`, `Belt Carriers' Cooperative`, `Tycho Mutual Assurance & Salvage`, `anti-armor missiles, canistered`, `Drill: Belt Gunnery Qualification`.
- Long tables: `listings` comes 20 rows at a time, with `next_after` for the next page. The works list has 29 recipes. Order depth has 30 rows.

**Acts**
- Try again -> asks again. Offer it wherever there is a trouble line. (Today: Refresh.)
- Any act that spends, destroys or ends something -> **second press on the same button**. At rest: its name and price. Armed: `CONFIRM (120.00cr)`, with the full deed beside it, "Press again to send: pays 2500.00cr for 168 IC days of the prospecting license".
- Load more listings -> the next page, at the end of the list. If it fails, the reason stands right above that button.

**States to draw**
- Button, all in one row: rest, hover, pressed, keyboard focus, armed, sent, off with reason, unknown. For three kinds: normal, spending, destructive.
- Armed: it lasts **8 seconds** and then falls back. Only one button in the whole client can be armed. It also falls back when the price or the target changes, or when the window closes. Show the time running out.
- Sent: the button reads "SENT" and stays off until the list has been read again. A second trade meanwhile gets "A trade is on its way already. Try again in a moment."
- Table: loading, empty, refused, stale, cut short, a page loading at the end, a page that failed at the end.
- Row with an act that is off: the reason on its own line under the row.
- Text field: empty, typing, sent and waiting, refused with the words kept.
- A long name in a table cell, on a button and in a title: which part gives way.

**Limits**
- The client has no hover or tooltip code today. Nothing important may be visible only on hover.
- The reason must be readable without a click. Reasons run from about 20 to more than 100 characters, so allow two lines.
- When the server sends null for a permission, the act is not for this player: draw no button at all.
- State must show by word or shape, not by color alone.
- Do not turn the server's reasons into the client's own words. They are shown as sent.
- After "SENT" there is no "done" signal of its own. The changed list is the sign, and the server's line in the log.

**Open question** Where does the full deed stand while a button is armed: under the button or in a fixed line at the foot of the window? Recommended: directly under the button, in one form for all. The button itself says "Confirm" with the total, or "Confirm" alone where there is no price. Today it differs: an offer shows the whole deed on the button, and a departure asks at the foot of the screen.
