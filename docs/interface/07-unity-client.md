# 07 — The Unity client

**Written 2026-12-21, from the code at `b0340b3b4`.** The Unity client is the 3D client. It shows the
same game as the web client and the TUI, with stations the player walks through, a bridge, and a
cockpit. It has no rules of its own and no offline mode: the server decides everything, and the client
draws what the server sends.

This page says what the client is and how to work on it. What a player types is in
[the help](../help/), and the keys are in the client's own F1 window. The survey behind the figures here
is [doc 53, §3.11 and §3.12](../design/53-clients-and-studio-retrospective.md#311-the-unity-studio-and-the-web-to-unity-mirror).

| | |
|---|---|
| Source | `unity/Assets/_TacSim/`; the scripts are under `Scripts/Runtime`, `Scripts/Editor` and `Scripts/Tests` |
| Engine | Unity `6000.6.7f1`, Universal Render Pipeline |
| Set-up notes | [`unity/Assets/_TacSim/README.md`](../../unity/Assets/_TacSim/README.md) |
| CI | the `unity` job in `.github/workflows/ci.yml` |

## How it connects

The client is an ordinary player connection. It uses the web server's doors, and it needs no port or
protocol of its own.

1. **Log in.** `MushAuthClient` posts to `/api/auth/login` or `/api/auth/register` and gets a token and
   the list of characters. A release build refuses to log in over plain HTTP unless the server is on
   the same machine.
2. **Open the socket.** `MushWsClient` opens `/ws?char=<key>` with the subprotocol
   `rustmush.v1.<token>`, and sends its capabilities.
3. **Fetch the content.** `TacSimContentSync` asks the `tacsim.content` feed for the packs it lacks,
   checks each by its SHA-256, and caches them. The feed sends only what a player may see. A
   standalone build carries a set of fallback packs for a first run.
4. **Play.** The panels read the server's feeds. The buttons send the same commands a player types.

**When the line drops**, the client reconnects with `resume=<last sequence>` and the server sends what
was missed. When the session is resumed, the client sends its last eight answers to questions of the game once more, since
nobody knows whether they arrived. The server drops an answer to a question that is closed. After a new sign-in none is sent.
The client waits 0.5, 1, 2, 5 and then 15 seconds between tries. Close code 4401 ends the session, and 4429 makes it wait a
minute.

**The server address** comes from `--server <url>` on the command line, or from the login screen.

## Windows and desks

`TacSimHudController.cs` owns the HUD, the command line and most of the keys. Each window is one class
in `Scripts/Runtime/UI`.

| Key | Window | Class |
|---|---|---|
| Ctrl+K | command palette | `TacSimCommandPalette` |
| C | [dossier](#the-dossier): the look and the papers of the character, the ship, the rigs, the sheet | `TacSimDossier` |
| I | [cargo](#the-cargo-window): the hold, the supplies and the player's locker at this port | `TacSimCargoWindow` |
| M | [solar chart](#the-solar-chart): the sky, ports, landing sites and belts | `TacSimSolarSystemMap` |
| G | ground survey chart | `TacSimGroundChartModal` |
| N | directory of rooms, people and operations | `TacSimOpsDirectory` |
| J | the Journal: quests, the sailing plan and the Co-op charter | `TacSimQuestJournal` |
| O | who is on, mail, channels, squad | `TacSimSocialAndMailModal` |
| L | scenes, contacts, factions, territory | `TacSimSceneAndIntelModal` |
| F1 or ? | keys, and four command macros for F5 to F8 | `TacSimKeybindHelp` |
| F9, F11 | hide the HUD; full screen | `TacSimDisplayOptions` |
| F10 | mind market, holdings and the seal of a ship, workshop, live trace, proving bench | `TacSimMindTerminal` |
| F12 | report a bug, with a screenshot | `TacSimBugReportModal` |
| Shift+F8 | Content Studio, for staff | `TacSimContentStudioModal` |
| PageUp, PageDown | scroll the chat, as the mouse wheel does | `TacSimCommsLog` |

**The panel bar** (`TacSimPanelBar`) stands at the top right, also while a window is open. It has the state of the
connection, a word for each window with the cap of its key, a Bug button and the menu. A key has its cap only where it
does that on the screen where the player is, and `IsKeyLive` is the one place that says so. The picture tool and the
tests press these buttons by their names in the scene, such as `Nav_Sheet` and `Menu_Quit`.

**One rule for the windows** (`TacSimWindowStack`): the one that was opened last lies on top, whoever opened it, and Esc
closes the one on top. A key or a word on the bar opens its window, brings it to the front when another lies over it, and
closes it when it is on top. The options close when another window opens. The canvases have fixed orders: the HUD 20, the bar
21, the minds 22 (15 while another window lies over them), the studio 23, the menu 24. The sign-in and the list of
characters have a Quit button of their own, with one press. A talk, a question, the Co-op desk, a quest and the Journal are
[side panels](#talks-questions-and-quests), which stop nothing while the player walks.

**Esc** leaves the input line or the field that the player writes in, then closes the window on top, then ends a walk or drops the
target, and only then opens the menu (`TacSimEscMenu`). The menu pauses nothing. "Change character" and "Quit" take a second press,
send `QUIT`, and wait two seconds at most for the server's goodbye. Closing the window of the client is no such clean way out: the
server then keeps the character in the world for some minutes, as after a lost connection.
- **Orders that are not filed are lost with the way out** (`TacSimNotFiled`), so the menu says how many there are as soon as it opens, over "Change character":
  `3 orders are not filed, 2 of them for the Passenger Moth`, with `Show` for those of the ship that the player commands. The first press of each
  way out names them again. With fewer of them the press still counts, and with more it asks anew. The X of the window asks nothing (ruled by the owner).
- **In every window the first Esc leaves the field**, the typed words stay in it, and a first press waits no longer. The next Esc
  closes the window. That holds for the palette, the options and the studio too, but an empty palette closes at once. On the sign-in Esc only leaves the field.
- **One place has this rule**: the engine would put the old text back on Esc, and `TacSimPlainField` does not. A new field needs
  nothing for it when it is made with `TacSimTextFields.AddTo`, and a test finds one that is made otherwise. `onEndEdit` hears the
  typed words on Esc, so it must not send anything.
- **What was not sent or saved still stands there** when the window opens again: a letter, a note, a ticket, a bug report, the own
  description, a program, a macro, a size of the window. The palette alone begins anew.

**What a player writes in the window of the mail stays in its box until the game has it** (`TacSimSocialAndMailModal.Send.cs`).
Without a connection nothing goes out, and the window says so.
- **A letter**: the server answers with a line of words, and no field of a frame says that it took the letter. But the letter then
  stands in the folder SENT. So the client reads that folder, sends the command and reads the folder again. Over the form it says
  that the letter is on its way, and then what became of it. The server's own answer stands at the bottom of the window.
- **Without an answer nobody knows whether the letter went out.** The button then says `CHECK SENT`, looks for it and sends
  nothing, so no letter goes out twice.
- **A line on a channel** stays until the player's own line comes back on that channel. On an IC channel the word of the game that it
  is on its way is enough, because the line itself comes later. A new channel stays in its boxes until it is in the list. A line
  with the tag `error` is a refusal. After five seconds without an answer, sending the same again takes a second press.
- **A note, an order, a guest and the names for a party** stay until their feed has them (`TacSimSentWords`).
- The words outlive the end of a session. They are gone as soon as another character plays, together with what is known of their
  way. The World window (requests, replies, proposals) empties its boxes by the same rule (`TacSimWordsOfOneCharacter`).

**The tabs of the log** go by the type of a line (`TacSimLogLine`) and never by its words. LOCAL has the room and what is
said in it, COMMS has pages, channels and mail, COMBAT has the fight and the controls, and SYSTEM has the commands and what the
server answers to them. The words of the player stand with those of the other: a page that they send is in COMMS, and a
whisper in LOCAL. The server repeats both with the tag `system`, so the client finds them by the line that it sent.
- **A command that the player types in LOCAL, COMMS or COMBAT opens the tab ALL**, since they would see neither the command
  nor its answer there. That ends a search in the log too. A line of speech (say, pose, page, whisper, a channel) leaves the
  tab alone, and so does a button.
- **The question before a second press opens ALL in the same way.** An offer beside the log is the exception: its question
  and the reason why it is shut stand in its row, so nothing goes into the log and the tab stays.
- **`+`, `/`, `@` and Enter write in the log**, but not while the options, the bug report or the studio cover it. Enter goes
  to the field of an open side panel first, when that has one. In the
  frame of such a key the cockpit takes none: `@` is also on the 2 key, and `+` on the `=` key.

**The log** (`TacSimLogPanel`, `TacSimLogRows`) is open on foot, under the map of the deck, and low at the
controls. The button beside the tabs changes each of the two for as long as the client runs. Each line has its time beside
it, which a button in the search row turns off for good. The search filters the tab. `Older lines` fetches earlier speech
from before the oldest that the log still has. While the player reads further up, a bar counts the new lines below.
- **The newest room has its exits as buttons**, each with its name and its way. A press walks there by the plan of the place,
  or sends `goto` where the client has no plan. In a seat they are words.
- **The input line has a mode that stays**: Command, Say, Pose, or Page to a name (`TacSimInputMode`). A line with `+`, `@`
  or `/` is a command in every mode, and `"`, `:`, `;`, `\` and the word of a channel win over Command, Say and Pose, as on
  the web. Over a page only a command wins, so that private words which begin with a mark never go to the room. Others see that
  the player is writing only in Say and Pose.
- **Without a connection** the words stay in the field, and the box says when the next try is. Esc leaves the field and
  keeps the words too.
- **The Enter that sends a line leaves the field**, so W, A, S and D walk again, and the next Enter opens it. When the field
  gets the keys, the cursor stands behind the words and none is selected (`TacSimLineField`).

**The offers** (`TacSimOfferPanel`) stand between the lines of the log and the input: two of them, and a pill that opens the
others in place. While the log is low there is one line without an act. Hide takes all of them away until their terms
change, and declines nothing. A mark tells a passenger (`$`), a quest (`!`), a person for hire (`#`) and any other offer (a
dot). Each says how long it still stands, in the player's real time and in whole units rounded down. The panel of a talk has
the offers of that person as the same rows. The rows move when the line of an offer comes or goes, and when an offer comes
or ends. For half a second after that no offer takes a press but the one that waits for its second press, and neither does
Hide (`TacSimKitDesk.IsHeld`).

**On foot the left column begins with the place** (`TacSimPlaceHeader`): port and deck, or class, mark and berth of the ship,
then its name, then the player's own time with the time of the game beside it. Under it stands **the map of the deck**
(`TacSimDeckMap`): the public rooms of the floor from the pack with their doors, open sides and stairs, or the compartments
of the hull. The room of the player has a box and `You`. The room of the quest is amber with a diamond, under its name or, in
a low room, beside it. When it is on another deck, it stands in the head of the map and at the stair that leads there. The open
steps of the tracked quest stand on their rooms as numbers, the same as in the tracker. A license can be got anywhere and
has none, and neither has a landing site. A press on a room walks there. Short names come from the exits that lead into a
room. At [the quiet helm](#the-helm) the place stands there too, with the card of the ship under it in place of the map. On the
ground and in a fight on the ground the header of that screen stands there. In a fight in space and in a replay the strip at the top, the frame of the player and the minimap are there instead.

**The line under the panel bar** has the ship, hold, tank, stores and whole credits. What the server has not said is left
out. Without a ship it says `No charter · no ship`.

**While the player walks, a click, Tab or TARGET in Nav picks a person or a thing** (`TacSimTargetFrame`). The frame at the top
in the middle says who it is, what they want and how far it is, and has their acts. What needs the player near is off until
they are. `Walk closer` walks there, stops in reach and opens nothing. The cross or Esc clears the target.

**The names over people** (`TacSimPeopleMarks`) have a mark: `!` offers a quest, `?` takes one in, a dashed `?` has one in
hand, `$` a passenger, `#` for hire. In a crowd the picked one keeps its place first, then one with a mark, then the nearest.
No panel is quite opaque, so a name that would lie behind a panel or a window goes up, and is not drawn where that does not help.
At the foot of the view E and F each have a block that can be clicked too (`TacSimTalkPrompt`), except for what is open in
the side panel already. An amber key is a quest, a red one is blocked and says why.

**On foot the acts of the room stand on the keys 1 to 9** in one panel in the middle (`TacSimQuickBar`), in two rows at most,
or three beside a side panel. An amber diamond marks what the quest asks for, red what is short of something, green what is
ready. At the quiet helm the same panel has the acts of the ship and begins beside the log. Without a connection the acts that send something are off, and a line over the bar says why. With
the HUD hidden the keys 1 to 9 do nothing, E and F still work, and only the button that brings the HUD back is drawn. It says
when the connection is lost.

**A new letter** shows for four seconds as a pill under the banners. The count stays on Social.

**The lines that drift up and fade** (`TacSimFloatingCallouts`) stand like subtitles over the place of the E and F blocks while
the player walks, the newest lowest. In every other mode they stand in the upper half of the view, below a large banner, such
as that of a departure, while it is there. That banner stands at the top in every mode, under the frame of the target, the other
banners and the pill of a letter.

**A button that spends or ends something** has one look for its second press in all windows (`TacSimKitLook`). `TacSimKitList`
draws a list from its `PortSectionView`: loading, no answer, refused, not for this player, empty, out of date, cut short, and a
further page. A failed answer never looks like an empty list, and wherever something went wrong there is Try again.
- **A table** (`TacSimKitTable`) is the same list with columns. It keeps the row that the player reads or presses where it is when
  others come above it. For half a second after its rows moved no other button takes a press.
- **A list that is out of date** says so under its head, also when the player has scrolled down.
- **A click counts for what stood on the button when the mouse went down.** When the act or its price has changed until the mouse
  comes up, nothing goes.

The trade terminal opens from a desk in the station, from a quest, from a chart or from the palette. [Its section](#the-trade-terminal)
says what it does.

**The palette can also send what you type.** The row `Send as typed` is always in sight. It is the
first row, and so the one that Enter runs, when no entry holds your words.

**Some letter keys are taken while you are at the controls**, so their windows do not open on them:
- at the helm in space, G, O and J, and F1, which fires the lasers (`?` still shows the keys);
- in a fight on the ground, G, M, N and L;
- while docking by hand, all eight letters in the table.

The panel bar and the menu show no cap for such a key there. A window that is already open still closes on its key, except G while docking.

**At a counter E opens the desk and F talks to who stands behind it** (`TacSimDeskTalk`). When that person has a
quest for the player, E opens the page of that quest, which has a button for the desk. F always talks.

**The keys of the bridge** do the same on all three clients. The table is in [the help on
space](../help/space.md), under "The keys of the bridge". The file
`web/src/lib/fixtures/space/bridge_keys.json` holds it for the tests: `TacSimBridgeKeyTests.cs` here,
`bridgeKeys.test.ts` on the web and `tui/pixel/bridge_keys.rs` in the terminal press every key of it.

**The stages.** The scene follows where the character is.

| Stage | Class |
|---|---|
| A station or a ship's interior, on foot | `StationWorldController`, `ShipInteriorController` |
| The bridge: flight, mining and space combat | `SpaceFlightController` |
| Docking by hand, at 60 steps a second | `DockingKinematics60Hz` |
| A rover on the surface | `SurfaceMiningController` |
| A fight on the ground, in the simulator or in an open field, and the replays | `OocArenaController`, `TacSimReplayControlsHud` |

**A button that says WALK walks there.** The character goes through the doors, around what stands in the rooms, and
the server follows as it does when the player walks (`TacSimFootWalk`). A movement key, Esc or a window that opens
ends the walk, but a side panel does not. NAV and 3D TRAIL only draw the trail.

**How the desks get their data.** Most panels read [a feed](08-panel-feeds.md). The windows on O and L read
nothing else. What a player only reads there, such as the clocks or the chronicle, is shown in the server's
words, and nothing is taken from it.

Nothing here takes a value or a command from the text of a line, and no reply is kept out of the log. The offers near the chat come from
[`panel.offers`](08-panel-feeds.md#what-is-offered-to-the-player-paneloffers). A wording can change without a
change to this client, and [a gate](../../crates/mush-contract-tests/tests/ci_policy/client_text_readers.rs) keeps it
so.

**Docking is a second copy.** The TUI and the web use the Rust docking code. Unity runs its own C# copy
and sends the keys it pressed. The server replays them with the Rust code, so a difference between the
two shows up as a refused docking.

## Talks, questions and quests

**The side panel** (`TacSimSidePanel`) stands at the right edge. Five windows have this one form: a talk or a thing, a
question from the game, the desk of the Co-op, the page of a quest, and the Journal. One of them is open at a time. The head
and the foot stand, and what is between them scrolls.
- **On foot it stops nothing.** The player walks on, and E, F and 1 to 9 work. Everywhere else it holds the keys, as any
  window does.
- **The first Esc leaves the field** of the panel and keeps the words. The second closes the panel.
- **A page about the room closes when the player leaves the room**: a talk, a thing, a desk, an offer. A question, a quest in
  hand and the Journal stay.
- **Another window over a panel hides it**, and Esc brings the panel back. The trade terminal is the exception: it and the
  panel of a talk, a thing or a small desk close each other, and Esc brings neither back. A question, a quest or the Journal hides
  the terminal, and Esc brings the terminal back.
- **For half a second** after a page comes, or after its rows have moved, its acts take no press.

**A talk** (`TacSimTalk`, `TacSimTalkView`) keeps the last 30 lines of the player and the person. What others say stands in the
log alone. When the server refuses an act of the panel, its line stands in the talk too. The panel has what the person offers,
their quest with the one act that it waits for, what one can ask them, and a field. Only a keeper has a counter and a button for the
shop. While the panel of a keeper is open, the client reads the rest of the board of the port, and the license and the rigs
where the panel shows them.
- **What spends asks for a second press on its own button**: a trade, the license, the lease of a rig. While one trade is out,
  the others wait.
- **The counter sells the loose units into the bid that the server names**, and shows what the player gets after the port's
  part and the Co-op's share. The trade terminal says the same figure, by the same rule (`TacSimSale`). The counter marks for the
  quest only what the terminal marks.
- **A plaque, the vehicle bay, the hold and the small desks** have the same panel, with a text and their acts.

**A question from the game waits as a card in the log** (`TacSimQuestions`), over the offers and in every mode. The one whose
time ends first stands there, with the number of the others. It never opens by itself. With the HUD hidden there is a small
line, `A question waits`.
- `Answer` opens it in the side panel. One press on an answer sends it. Then the next question comes.
- **Esc, Close and other windows put it back on its card and send nothing.** The words in its field stay. `Do not answer`
  tells the game so.
- When the time is up the game goes on by itself, and the page or the log says so.
- The client is not told when the player answers from a second client, or with `respond` in the log. The card then stays
  until its time is up.

**The desk of the Co-op** (`TacSimCoopDesk`) has the terms of the charter, the name for the ship and one button,
`Sign on as <name>`. Its first press says what the second one does, and Enter in the name is the same press. What the Registry
has against a name stands under it, and the name stays in the field. With a charter in force the panel leads to the ship, the Exchange, the
yard and the quest that is handed in there.

**The page of a quest** (`TacSimQuestPage`) is the same for an offer and for a quest in hand. Each step opens to its
instructions and has the one act that brings it on. The words of the server stand there whole.
- **Each page leads on**: by the act of the next step, else by one act in its foot. Else it says that the step is done here,
  or what is waited for. `Sell here` is there only with the goods aboard. `Show route` closes the page.
- `Accept quest` keeps the page until the game has the quest. A refusal stands over the button. After five seconds without an
  answer the button says `Try again`.
- The next quest of the same person opens by itself only while the player walks with no other window open.
- The command palette opens the terms of an offer. It does not accept.

**The Journal** has three tabs: `In progress`, `Available here` and `Completed`. The first lists the quests by where their next
step is, and then the filed sailing plan and the Co-op charter. A row opens its quest, or the desk that has its acts. The
Journal itself takes, records and abandons nothing. While the ship has never made a departure it says until when she has to
leave. After that, and for a ship that had another captain before, the client cannot know the end, and says the rule.

**The tracker** at the right (`TacSimTrackerPanel`, `TacSimTrackerCard`) names the next step, its room and how far that is.
- A press on the name of the room walks there. The button shows the way, or opens the desk where the step is done.
- **It never accepts and never hands in.** For that it opens the page of the quest. It says `Verify` only when a check brings
  the quest on.
- `Unpin` and `Not now` hold until there is something else to show, or until `Track on HUD`. The card of the finished tour does
  not come back.
- A press makes it small, and the compact HUD has it small.
- A quest that is not of the guided tour has the head `Quest` and none of the ticks of the tour.

**One function says where a quest goes on**, `TacSimQuestJournal.NextPlaceOf`. The page, the tracker, the map of the deck, the
trail and the quick bar go by it. A change to this rule belongs there and nowhere else.
- **Goods that are still to be bought for a run** come first: it is the Exchange of the port where the run begins, and from
  another port the flight there. The server names the room where they are sold in the end. The board is the same in every room
  of a port, so the page has `Open shop` in each of them, and the tracker has it in the Exchange and leads there from the others.
- **Ore that is not aboard has no room.** The tracker and the page have `Open sailing plan`, or on a pad the way to the vehicle
  bay, and the map marks no counter.

**News of a quest** drifts up as a line, such as `Quest accepted, step 3 of 8: Fit Out for the Surface`. The line does not come
while the page of the quest says it. That the quest goes on in this room is said only while neither the page nor the whole
tracker does.

**The scene that the player is in** stands as a pill in the middle of the view, with its title and whose turn it is. L or a press opens it.

## The trade terminal

**The window** (`TacSimTerminal`) has the room beside the left column and grows with the screen. Its head says the place, the title of
the open tab or shop, how full the ship is, and the player's credits. What nobody has told reads `unknown`. While the ship lies
at another port, the head shows the locker here when it is open, and else says that no ship of the player is here.
- **The six tabs** are the Exchange, [prices and listings](#prices-and-listings), [jobs and crew](#jobs-and-crew), [works and yard](#the-works), [money](#money), and
  [the sailing plan](#the-sailing-plan).
- **A press on the credits** in the head opens the money.
- **Another window over the terminal hides it whole**, and Esc brings it back. A run of trades goes on meanwhile.
- **Esc** leaves a field first, as in every window, then closes the list of the shops or the help page, then the window. A run of trades
  goes on when a field is left. Closing the window in any way stops the run. The keys 1 to 9 pick nothing here.
- **`Help`** puts the page of the open tab in place of the tab (`TacSimTerminalHelp`), and a second press or `Close help` brings the tab
  back. After five seconds without an answer it says so and offers `Try again`. A page that comes after the player closed it stays
  in the log.
- **`Refresh`** in the head asks again for what the open tab shows, on every tab but the sailing plan.

**The Exchange** (`TacSimExchange`) has four views, `For sale`, `Wanted`, `In hold` and `Spreads`, and one search for all of them. All
four can be picked at any time. In hold and Spreads are about the whole port and leave an open shop when the window opens on them, and a
press on Spreads leaves it too.
- **The window picks the view once, when it opens**, and only the player changes it afterwards. It is In hold for `Sell here` and
  `Clear the hold`, and when the quest only sells here. A shop that does not buy the good of the quest opens as named. Aboard and at sea
  it is the hold, or the spreads when the hold is empty. A shop with a list of its own opens on Wanted, and all else on For sale.
- **Another port or another character** begins anew: no search, the whole port and a lot of 1. Each list begins at its top when the
  window opens.
- **Nothing is marked or sorted as the best.** An order is a fact, and the head of the first column names it.

**For sale and Wanted** (`TacSimSaleBoard`, `TacSimSaleView`) are tables by shop. The shop with the goods of the quest stands first. Under
each good stand its seller, what the player holds of it, and what every other port pays, the nearest first.
- **The button has the price of the whole lot.** A purchase takes a second press, and a sale takes one. Off, the button says why:
  `Hold full`, `Room for 35 t`, `Locker full`, `No locker`, `Short 4,200 cr`, `Sold out`, `Unfunded`, `Cleared to leave`.
- **The amount of a row** can be stepped, typed or picked for all rows as a lot. `Max` is what is there, has room and is paid for.
  While a number is typed, the button beside it reads what a press would take, and a click that ends the typing takes just that.
  What is no amount changes nothing, and the last one holds.
- **The figure on `Sell` is what the player gets**, after the port's part and the Co-op's share. It is in whole credits wherever
  something is taken off the price.
- **What a buyer takes now** stands beside what was wanted: `5,166 of 5,400 t`.
- **`You hold`** in Wanted is what a sale here takes from. With nothing there it shows what lies aboard a ship that is not here, or else
  what is in the locker, and says where. In For sale the line under the good names each of these places.
- **Out of the locker** (`TacSimLockerSale`): with the ship here a sale takes from the hold, and the server takes one out of the locker too when the line names it (`from=`).
  So a bid of a person or of an organization of players has a row under it for what lies free in the locker, with an amount and a button of its own. The
  Co-op takes no share of it, and it stands while the ship is cleared to leave. A house buys only out of a hold, and has no such row. Both rows are one trade: when one is
  on its way, the other one is too. With the ship elsewhere the bid itself sells out of the locker.
- **A bid of the player's own**, or of an organization that they act for, reads `yours` and has no sale. `listings` does not mark it, so the client asks for
  `my_listings` while Wanted is open and the player has goods here. Until that is read no row for the locker stands, and when it fails the server answers the sale.
- **Without a ship here a purchase needs a locker.** The line over the table opens one with one press and says what it costs.
- **What the server says against a trade** stands whole under its row, and against the supplies over their button, until the next press.
  The log has it too. While two trades are out no row claims such a line, since it does not say which one it is about.
- **One lot is never sold twice from two windows**: a trade is on its way by its listing and not by its amount.
- **The client reads the board on by itself** up to 100 rows of the open shop. After that, and when a page failed, there is `Load more`.

**In hold** (`TacSimHoldSales`, `TacSimHoldView`) has the whole hold, whatever shop is open: what each lot cost, what it brings here, the
gain after the Co-op's share, and every other buyer. A press on a buyer picks that trip and opens its departure. Fuel and stores are
no rows here: the head and the cargo window have them.
- **`Sell all` takes two presses that are at least half a second apart.** It names what goes, what the player gets and what stays: what a
  quest wants elsewhere or for the works, finds, parts, munitions and kits stay aboard, and each has a button of its own.
- **The lots go one after another.** When the window closes, the rest stays aboard.
- **Goods that a quest sells here** bring what the best buyer pays whose purchase counts. When a person pays more, the note under the good says
  how much, and that it does not count, and `Sell all` leaves the lot: a run sells into the best bid. Its own button sells to the house.
  Where only a person buys, the row has that bid, and `Sell all` leaves the lot too.
- **A ship that is cleared to leave** neither loads nor sells, and the three views say so. That goes for fuel and stores too, also with an open
  locker: while the ship lies here, the server takes goods for its hold. A shopkeeper has the same acts off, with the reason.
- `Cargo and locker` opens the cargo window over the terminal. A sale of the whole hold goes on under it.

**Spreads** (`TacSimSpreads`, `TacSimSpreadsView`) lists every run of the free bulletin that sells for more than it costs, with the load
that the player can carry and pay for now, the flight in real time, its fuel and stores, what is left, and that for an hour of the
player's own time. A run that loses money after its fuel stands there too, in red with its sign. Long flights stand there like all
others.
- **A run starts where the ship lies.** Flights are known from that port alone, and the other runs say so.
- **The load is named by its limit**: `hold`, `cash`, `stock` or `buyer`. The money for the fuel and the stores that the flight still needs
  buys no cargo: `Keeps 2,300 cr for the fuel and stores still to buy.` It is an estimate by the prices of the bulletin,
  with a full hold. The server reckons with the live ones, so a plan can still wait.
- **`Out and back`** has every pair of runs that brings the player home with a load. On the Co-op's charter the load home is reckoned with
  what the player gets for the first sale, after the Co-op's share. The gains in its sentence are before the fuel and before that share. The
  flight home has no figure yet, and its fuel, the berth and the import duty are not in the sums.
- **`Add to the plan`** picks that trip and puts the run under ["To file"](#the-sailing-plan), behind what stands there already. It sells its own
  load and nothing that was aboard before. Nothing is sent. It buys no fuel: `Fuel and provisions for the departure` on that page does.
- **A good that the hull has no place for has no run**, here, in Runs from here and on the chart: ore needs a prospector, and no hull takes relay
  blanks.

**The quest has one band over the views** (`TacSimTradeCall`): what it wants here, what is in the way, and at most one act. It comes from the
data of the quest and never from its words. The tracked quest goes first, and another that is ready speaks only while the tracked one has
nothing to say. On Spreads the band is silent while it is about the board.
- **The band, the marked rows, the line of the ship, the notes in the hold, the counter of a talk and the tracker name the same good, port
  and amount.** `TacSimTradeQuestsTests` walks every quest that trades or has an order at the works through them. A sale is marked only at
  the port where the quest counts it.
- **What is traded with a person counts for no quest** (`party` of a row and of `bid_here`), as the server counts a trade with an organization
  alone, and the houses are organizations. Such a row stays and can be traded by hand, but has no mark, and no act for the quest names it. With no
  other buyer the band says `sold here, but only a person buys now, and that does not count`, without an act. A row without `party` counts as
  before.
- **Without the ship nothing is sold for a quest**, whatever lies in the locker, and what is bought for a run does not count. The band says
  `sold here once your ship is here` or `bought here once your ship is here` then, and has no act. No row, counter or desk is marked for
  it. The deed of a purchase by hand says before the second press that the goods go into the locker and do not count for the quest. While
  nobody has said where the ship is, the trade stands there.
- **With a ship here that is cleared to leave nothing is bought or sold for a quest** (`IsHeldByClearance`, `IsHoldOutOfReach`): `bought here, but
  your ship is cleared to leave`, without an act or a mark. The tracker says the same. It asks for no supplies then either.
- **A purchase that is a step of its own** (`market_purchase`) counts without the ship too, and stays marked. It waits for her only while a
  run of the same quest still wants the same goods from that port (`IsForRun`), or the player would have to buy them twice.
- **A step at the works** has the words of the tracker, its port when that is another one, and the count. In a room of the works
  `Open works` opens the desk in this window, elsewhere in the port there is `Show the way`, and at another port `Sail to ...`. It comes
  before what another quest trades here. While the works is busy there is only to wait: the time runs on without an act, and what another
  quest trades here goes first. What the works made goes only into the hold of a ship that lies there: `collect 20 t of metals once your
  ship is here`, or that she is cleared to leave, without an act.
- **What was aboard before the quest was accepted** does not count and is not kept for it.
- **Fuel and stores for the flight of a quest** are marked by what that flight lacks. Only without its figures the band says 10 crew-days
  and 5 t.
- **What was done and only has to be recorded** has its room and its way in the band. In that room it has `Verify`, which opens the page of
  the quest. `Turn in` opens that page too.
- **An act of the band clears the search**, or it could hide the goods. A press on another view keeps it.

**A trip is one that the player or the quest picked** (`TacSimTradeTrip`). The player's own pick goes first: a port on the sailing plan or a
chart, a link in a view, or a warning about supplies. It is over at the arrival, and when the quest goes to another port. With a trip,
For sale has one button for the fuel and the stores that the flight still needs. It buys both, or the one that the money covers.
A purchase that leaves too little for them says so and is not held back.

## The cargo window

Key I, at a port and at sea (`TacSimCargoWindow`). It shows what is aboard and what lies in the player's locker at this port, and moves goods between the two. **It
sells nothing and says nothing of what a good is worth.** Its foot leads to `In hold` of the Exchange and to the shop with fuel, and the credits in its head to the debts under [`Money`](#money). It fills the right area in a frame that
other windows can take (`TacSimWindowFrame`), and a run of sales on the Exchange goes on under it.

- **The head** has the ship, its class, where it is and, under way, the time that is left. Four bars show hold, volume, tank and stores. What nobody told is `unknown`
  on a dashed track. Under them the hold is one bar, cut by good (`TacSimHoldBar`).
- **A row for each good** (`TacSimCargoRows`) has its mass, its volume and what was paid, in the words of `In hold`. Three orders: by name, by mass, and by what was paid
  for a unit, where mined goods count as 0 and an unknown cost stands last. A press on the row, or on its part of the bar, opens it: what the good is, what one of it takes,
  and what was paid in all. One search goes through both lists.
- **A move** (`TacSimCargoMoves`) is `@inv/move`. The amount begins with what fits: the smallest of what can move, of the tonnes and of the cubic meters. Fuel goes by the tank
  and provisions by the stores. More than that is off with `Room for 4 t`. The second button has all that fits, whatever amount stands there. `All that fits, 14 t` over a list
  sends one good after another in the order of the list, and says so when that decides what stays behind. The moves go out one at a time and stop when the window closes or the server refuses one:
  its words stand under the row, also when the hold was read again before they came. A good that the ship has no place for at all (`accepts`, as ore in a Dray) is off with that reason and is left out of `All that fits`.
  A typed amount goes with the window, and with the hold or the locker that it was for.
- **What cannot move** has its reason in the row: `5 t going out` is sold and not handed over. The server does not say why a part is held, so the row says `held for the
  job` only when a haul that the player carries holds just as much, and `held by a listing` only when the player's own asks at this port add up to just that and the hold holds none of the same good.
  Else it reads `held and cannot be moved`.
- **On a charter** nothing goes into the locker: the sentence of the server stands once over the list. The way into the hold takes two presses, because nothing of it comes out again.
  With fuel or provisions in the locker the second press of `All that fits` says of them that they stay aboard, and only of the goods that they can be sold.
- **Nothing moves** aboard, on a pad, under way, stopped at no port, in free flight, while the ship is at another port, cleared to sail or for sale, and for a pilot who may fly the ship and not trade from its hold
  (`may_trade_hold`). One line says which it is. Aboard at a berth `Step ashore` stands in the foot.
- **The locker** (`TacSimLockerCard`) has its two bars, its rent by the hour and its goods. `Pay the rent` leads to the debts under [`Money`](#money), and nothing is paid here. Without a locker the card says
  what one is for and opens it on one press, on a charter too.
- **It asks** for `port.jobs/work` and `port.finance/my_listings` only while a part of a good is held or an own ship lies here, and for `port.fleet/hulls` while a ship lies here.

## The dossier

Key C and the word `Sheet` on the panel bar (`TacSimDossier`). It is about the player's own character alone, in the frame of the cargo window, with five pages. Each page is a file of its own and puts itself in
(`TacSimHudController.PutDossier*.cs`), and its sections of the feeds are asked for only while it is the open one (`TacSimDossierState`). It names other people in two places only: who holds the player, and whom the
player holds, with no more than the row of the server has.

- **The head** has the ship that the player commands, with hold, tank and stores, on every page, also while the page `Ship` shows another one. The credits lead to [`Money`](#money).
- **The way out of character** stands at the right of the tabs, one word by the room: `Step out of character` in a port, `Return to character` out of it. Elsewhere it is off and says why. The window stays open.
- **It opens on the page that was open last**, and in a fight and on the ground on `Rigs`.

**`Pilot and look`** has the look, what others read, the license and the condition. The look is a model of the client and not of the window (`TacSimLookDraft`), since the login picks one too. It is called saved only after the
server has sent it back. A look that is not saved goes when the window closes, and words that were typed stay. When the
server tells another look than the one that was sent, the picked one stays as not saved, and with the window closed the log says that it was not kept. Who is hurt, held or stranded reads that over the license, with who is on the way and what the treatment does
(`TacSimConditionRows`). `Request extraction` is there only when it is about the player.

**`Ship`** has one ship of the player, picked by name when there are several: its charter, its sailing plan, its berth, and at the foot the way to hand it back. What a charter act gives up and costs stands in its sentence, and
without one of the figures the act is off. At the right stand the posture and the people held aboard, on all ships together. What a berth costs comes from the debt, which names neither port nor ship: the rate stands only
where it can be about this ship alone. A charter that runs and is not in force stands with its figures under the ship at the top, since the list of the ships has none for it.

**`Space fit`** is about the ship that the player commands, and says from where it knows that. In an encounter and aboard it is the frame of the cockpit, and in every other case the record of the ship bay. It has no lock, no damage and
no mode of a gun. Damage control makes one patch at a time, so each of the others says which one it follows and how long both take together.

**`Rigs`** has all rigs of the player by ship and by place, each with its charge, its hopper, its posture and its lease. The acts of a rig are at the vehicle bay, and `Go to vehicle bay` walks there from aboard. In a match or a field
the machine stands on top with its rounds and its heat.

**`Sheet`** reads the schema of the server, with dots and a figure for each rating. It is asked for when its page opens, and not at the login. When that is refused, the sheet that came last stays, paler,
under the words of the server. Without one the page has those words and how to get a sheet with `+chargen`. Fields of the staff are
never shown.

The client no longer subscribes to `tactics.unit` and `tactics.vitals`: the sections of a unit stand in the ship bay and in the fight, and this game has no vitals of a character.

## The works

The tab `Works & yard` (`TacSimWorksTab`) has a sidebar with eleven sections, and the link `Minds` to the window of the minds. `TacSimDeskHost` is
the frame: the sidebar, the title, the band of the quest, the strip and the open section. Another tab can take it.
- **It picks nothing for the player.** The recipes stand in the order of the works, ports by flight time, and each head names its order. No quote is open
  before a press. The tab opens on the section that was open last, and a way in from a quest opens the section of its recipe.
- **Every act goes through one desk** (`TacSimWorksTab.Acts`), with one id wherever it stands. After one press the band, the strip and the list all read
  `Sent`, and a refusal of the server stands under the row of the act. What spends or cannot be undone takes a second press.
- **`TacSimWorksState` reads the feeds** for all sections: where the player stands, the recipes of this port alone, the orders and the quote. The works can
  give up a move long after the press. Its line is then kept under the row of its order until the next press on that order.

**The six sections with recipes** (`TacSimWorksCatalogView`) show what goes in and what comes out, the time, how far the hold reaches and who buys the product.
`Quote` opens the card beside the list, with the runs and, for who acts for an organization, whom the order is for. Nothing is booked before the second
press. `Fund` pays out of a treasury at once, and the yard agent of the organization books the order later: until then the card says that it was sent. A section that this port does not have says where it is and lists its recipes without a button. Aboard and at no port the page says so.

**The strip** over the recipes has up to two orders that lack goods or can be collected, that of the quest first. **`Your orders`** (`TacSimWorksOrders`) has all of them in
groups, by whom they are for: the state as a word, the words of the server, a row for each good that is missing with its seller and price, and the
acts. Whether what was made fits into the hold is worked out by the client, and the button reads `Room for 4 t` when it does not.

**The band of the quest** stands under the title of every section. One button on the screen at most is amber: that of the band, or `Book` and the refit while
they are the next step, and then the band has none.

**`Ship bay`** (`TacSimBayView`) has two columns under one head. The head has a pill for each hull, `Berth` and `Stow in ...` at its right end for a rig, the name with
what the hull is, and a line on where the work is done and by what right. At the left, 330 wide at every size, stand the sections as bars, the parts, the magazines and the
loose material (`TacSimBayHull`), and under them `Scrap`. At the right, and growing with the window, stand the jobs with boxes to tick, what they cost and take, and the foot
with both orders (`TacSimBayWork`). While the bay works on an order, a card over the other work has the time left and `Cancel` (`TacSimBayOrderCard`). What all of it says is
worked out by `TacSimBayTable`, which knows no window. What lies aboard is counted by the client (`AboardOf`), only for the hold of the ship that `port.trade` tells of, docked
here, and only while the last try to read it did not fail. `missing` is said only when less lies there than the work takes, since the server counts sold goods too. The name of each good opens the Exchange with that name in
its search. Ticks and a first press are about one hull: they go when another one stands on the page, also when the server puts another one first. The time left runs from when
the answer about that hull came.

**`Core shop`** (`TacSimCoreView`) has two cards beside each other: the cores to order with the registration, and the cores in hand with `Fit`, `Sell` and `Offer`. Under them stand
the private offers, which keep at least 100 in height, and at the lower edge the form for an offer. Its height counts the sentence of the second press from the start, so
nothing moves at the press. `Offer` beside a core fills the form and sends nothing. A buyer with a space in the name has to be
named by number, and the form says so. The register is a feed of its own, and what it lacks is said in its row.

**`Operations`** (`TacSimOperationsView`) is a list, and beside it the open operation: its name with its state, its times, its terms and units, one card that sets one term or moves one
unit (`TacSimOperationCard`), and the acts that move it on. With none open the form for a new one stands there. Accounts, people, organizations and readers are picked by name from
what the client knows (`TacSimOperationPicks`), and the last entry, `Type a number`, takes what the command takes. Credits are typed as credits. The parties of the player are
asked for only when somebody is to be picked. A term that adds an entry leaves the card empty once the list has that entry. The page knows nothing of the tab, since it can move to another window.

**What the three have in common:** before the first answer, without one and after a refusal one list stands over the whole page, with one `Try again`. While the last try to read a
page failed, it says once that it may be out of date, and no act goes out until there is news (`TacSimAct.WaitForNews`). The other sections and windows leave their acts on then, and
the server answers them.

**The other section:** `Co-op yard` has both fits of the Dray with their figures, and the refit. The posture of the ship and the people held aboard stand in the [dossier](#the-dossier). `Walk to ...` beside an act that is off leads to the room where it can be done. The bay and the core shop go by the entry of
the room that the server sends. The server sends none for the Co-op yard: its room is a constant of the client (`TacSimCoopYard.OfficeEntry`), and a test holds it to the lane.

**A refusal is about what was asked for.** It goes with the next press, and also when the player turns to another hull, quote, offer or operation or types another amount
(`TacSimActRefusals.Turned`). The log keeps it.

**Elsewhere:** a mind is sealed in the window of the minds, which has the proving bench as its fifth tab. Nothing tells when a run of the bench is over, so
`Refresh Runs` asks. A rig goes down the ramp with a mind from the vehicle bay, on a pad: name the mind (`filed:12`, `draft:name`) and press the button of the rig. The corridor atlas, the
world clock and the rules packs are typed (`@corridor/show`, `@tacsim/time show`, `@tacsim/pack list`).

## Money

The tab `Money` is a desk with a sidebar, as the works is. Its frame is `TacSimDeskTab`, the same class as that of [prices and listings](#prices-and-listings): the sections,
the one desk of all acts, and what the server has against them. It is read from everywhere. What needs a place, such as `Withdraw`, is off with the reason of the server.
- **`TacSimMoneyState` reads the feeds.** Accounts, signatures, held money, debts and contracts come with one question, whichever section is open. Vaults, things, lots and
  loans are asked for only while their page shows them. No hint tells that a debt can be paid now, so a new answer about the accounts asks for the debts and the contracts again, once.
- **The sidebar counts** the payments that wait for a signature, the contracts that are not over, and the debts of the player and of the organizations that the player acts for. Before the answer it counts nothing.
- **Nothing is sorted by amount, and nothing is called urgent.** Each list names its order. `Needs you` goes by the time that is left.
- **Time on the real clock** (signatures, loans) is said alone, and time on the clock of the game has the player's own time first. Hours stay beside days.
- **What an act only prints** comes in the log, and a line under its button says so.

**`Overview`** (`TacSimMoneyOverview`) has the player's own account with what is set aside on it, the other accounts, and `Needs you`: what waits for the player's signature or
word, and debts that can be paid, are late, or are not covered when they fall due. A charge that is covered and taken by itself is one quiet line at the foot of the account.
The act there is the act of the section, with the same id, so after one press both read `Sent`.

**`Accounts`** (`TacSimMoneyAccounts`, `TacSimPayForm`) has the accounts with what is set aside, and one form with two halves, `Pay` and `Set aside`. Accounts and people are
picked by name, and `Type a number` takes any other. After an answer that asks for signatures the form keeps its content and says so: the payment goes out when the player sends it again.

**`Signatures`** and **`Debts`** (`TacSimSignaturesView`) are tables. `It is the last signature` is said only of a payment out of one account: with several the server does not say
for which of them the player signs. A debt without a button has one sentence in its place. The reason of the server stands there only for a debt of the player's own, since of any other it
says that the player owes none. A request that has all its signatures still stands there until the one who asked gives the order again. It does not stand under `Needs you` then.

**`Contracts`** (`TacSimContractsView`) is a list, and beside it the open contract with its parties, terms and conditions. The conditions are numbered from 1, and the command counts from 0.
Over the list stands its order, also where the finished ones are. Raw words of a condition are cut to a line with `Show all`.

**`Things and loans`** (`TacSimThingsView`, `TacSimLendCard`) and **`Vaults`** (`TacSimVaultsView`) are tables over the whole width. The three forms stand behind three buttons at the
lower edge, one at a time. Where a thing can go into several vaults, the pick in the list is the first press. Cargo of a lost ship has a group of its own.

## Prices and listings

The tab `Prices & listings` is the other desk of that class. `TacSimPricesState` holds its feeds and the good that is picked.

**`Prices`** (`TacSimPricesView`) is about one good: four figures, the chart of past prices, the book of this port, the player's own rows, and the other ports. The box of the good has every good on
the board and in the hold, in three groups by name. It opens on the good of this session, else on that of the quest, else on the first by name. Away from a port it has the goods of the bulletin, and under it stand the player's own rows for the good and the other ports.
A ship or a facility that is for sale has a row in the book of the server too. It is no good of this box, nor of the box for a bid, and its offer stands on the Exchange.
- **The figures `A house asks` and `A house pays` are of the houses alone**, as the record of past prices is. So `no house sells it now` can stand over a book with a player's lot in it.
- **The chart** (`TacSimKitPriceChart`, `TacSimPriceScale`) has a mark for each week, and no line over a week that nobody kept. Its axis ends with this week, also when the record ends before. The lowest line of the
  scale is said under it, and is never over the lowest price.
- **The book** (`TacSimPriceBook`) has sellers from the lowest price and buyers from the highest, twelve rows a side at most. The server sends twelve prices for parts and twelve whole lots, and of both together the twelve lowest stand here, with one line for how many more there are. Who stands behind a row is not in the feed of the book. The client takes it from the
  board, and only when that one has exactly as many listings as the row says. While the board has a second page no row has such a word. The chip `yours` is found in the same way.
- **The other ports** stand by the time of the flight, each with its prices from the free bulletin. They have no gain and no link.

**`Yours`** (`TacSimYoursView`) has the player's listings and bids, orders and sales. An order is paid where it was made, and elsewhere the button says where that is.
An open one says where its goods go: into the ship that is docked there, else into the locker. Without both here it cannot be paid. A ship or a facility comes by its title and goes nowhere. Of a paid order nobody says where its goods go. `Pay all` takes the orders that can be paid here, one
after another, and meanwhile no other act of the tab goes out. Nothing says how a price compares with another.

**`Lots`** (`TacSimLotsView`) has the lots with their store: split, merge, dissolve, and `Sell it`, which opens the form with the lot. At the foot loose goods are made into a lot.

**`Post an offer`** (`TacSimOfferView`, `TacSimOfferForms`) has two forms beside each other. An ask sells a lot, a ship or a facility, and a bid waits for a seller. The fields and the foot stand still, and the sums between them scroll where there is no room.
A name that has no room in its box stands whole under it. When the lots or the ships did not come whole, the form says which, and never that the player has nothing.
The buttons at the price write it into the field and send nothing. The command carries a price for one unit in the smallest coin. An organization whose lot is sold pays the fee and gets the money, and its places for listings are not the player's 32.

## Jobs and crew

The tab `Jobs & crew` (`TacSimDeskTab`, `TacSimJobsState`) has a sidebar with six sections, and opens on the one that was open last. `Board`, `In hand` and `Passengers` have
their number there, and none while it is not known. Every act goes through one desk, and a refusal stands under the row of its act.
- **It picks nothing for the player.** No job is marked, sorted or colored for what it pays, no fee is proposed, and a form opens empty.
- **Nothing is asked for before it is seen.** The board, the jobs in hand and the passengers come with the tab, because the sidebar counts them. The rest comes with its section, and the
  lists of a form with the form. No hint tells of the board, so the client reads it again after an act, a walk, `Refresh` and a time that has passed. The passengers are read again when the ship has moved.
- **The quest** has its band over every section (`TacSimJobsBand`). When it wants a survey, `Show the surveys` turns to the board with that kind, and marks none of them. While the player has a survey in
  hand the server lets them take no other one, and the button reads `Show the survey in hand`.

**`Board`** (`TacSimJobsBoardView`, `TacSimJobRows`) keeps the order of the server: what the player can take first, then by the time left.
- **`Board of`** picks the market whose board is read. It goes back to the port here when the player comes to another one. Away from a market nothing is read until a port is picked.
- **The pills** filter by kind in the client. Only when the server sent a part of the board (32 jobs at most) does a pill ask for its kind alone, and then only `All` has a number. `Only what I can take` hides the others.
- **A row** has who posted the job, its facts, what it pays, the bond, and until when. `ends at the port of your plan` and `for the Isidis operation` are quiet facts in its second line.
- **An escort** has a low row for each ship or rig that could go, with the reason of the server where it cannot. The mark sets itself only when just one can go.
- **`Take`** takes two presses. The first names the job, the pay and the bond, and says to whom the bond goes when the job is not done. `Ask for a fare` only asks. `Write to ...` closes the window and begins the line in the log.

**`In hand`** (`TacSimInHandView`) is sorted by the time left, what is over first. A job whose work is done has the words of the server and no time. Whoever took a haul delivers it, and whoever posted one
can withdraw it. A survey counts its pockets with a bar.

**`Crew`** and **`Passengers`** (`TacSimPeopleView`): who can be hired in this room with the wage by the hour and for a real day, the player's crew with where each of them is, and the passengers with their fare in the words for
held, not held yet, paid, going back or unknown. Wages that are owed stand in red with a sign and the link `Debts`. `Ask to leave the rig` is there only for somebody who sits in one.

**`Salvage`** (`TacSimSalvageView`, `TacSimSalvageForm`) has each hull that the player has a part in, also before a claim. Whoever holds it files, and the others contest: `Contest` opens the four grounds, and the one that is
picked names the button. Before a claim is filed, while its time is paused and after it `Contest` is off, for the server takes none on any ground then. Of somebody who holds the title and no evidence the page says that
a title alone never defeats a lawful claim. Under them stand the restored hulls for sale. Buttons at the foot open a form: who may recover something of the player's, a retrieval, and, for who holds evidence, handing it over. A retrieval waits 28 game
days and cannot be withdrawn, and the form says so. Its fee has to be typed. `Ask for the quote` has the answer in the log.

**`Post a job`** (`TacSimPostJobView`, `TacSimHaulForm`, `TacSimEscortForm`) posts a haul out of the locker here, or an escort. That of a haul can be posted from anywhere, and the others at a market or while the ship that the player commands is docked. The form has a port of its own, and the one of the planned trip only bears the word
`your trip`. An escort begins where the ship lies. For an organization the goods come from its vault and the fee from its account, which the server checks. An organization that the accounts do not name can be typed. One that was picked stays picked
when the accounts cannot be read, and nothing is posted until they name it again or the player picks another: the job never turns into one that the player pays for. What the locker lacks has its remedy beside the reason: `Open a locker`,
or `Move 6 t into the locker`. How long a job waits for a taker stands beside the form.

## The sailing plan

The tab `Sailing plan` (`TacSimSailingDesk`) has three pages with a pill each, and a fourth, `Tonight`, that the runs lead to. The band of the quest stands over all of them, with the words that
it has over the Exchange (`TacSimCallBand` draws both). The window opens on `Runs from here`, and keeps its page while it stays open. A way in
from elsewhere names its page: the port in a link leads to `Departure`, the row of the plan in the Journal to `Filed plan`.

**No port is picked by the client.** Where a ship can clear for several places and the player has picked none, the page reads `Pick a place`.
Where there is one place alone, it is that one. The port of the quest stands there while the player has picked none. Neither of the two counts as picked at the helm, where
`Depart` leaves.

**Every new order waits under "To file"** (ruled on 2026-12-31), also a single one. Runs, Spreads, both charts, the works, the page `Departure` and the
form put it there with one press on `Add to the plan`, and nothing is sent. So does a line of a quest or a talk that would file one
(`TakesNewOrder`). What the player types, in the input row or in the palette, and the macros on F5 to F8 go to the server as they are.
- **`Check` asks the game about all of them, and `File` files them, all or none.** `File` is on only after a good check. Nothing files itself. A change
  of an order, a limit or their order makes the check void, and so does a newer revision of the filed plan.
- **The new orders stay** when the window closes, when the connection is lost, and when the server refuses them. They belong to the ship: with
  another ship they are put aside, and come back with theirs. They go with `Drop`, with another sign-in, and with the client.
- **An hour is kept as a moment.** A departure at an hour is written anew at each sending, as `HH:MM` up to 23 hours ahead and as `+Nm` beyond, so that
  check and file mean the same minute. When the game has read another hour, the row says so and `File` is off.
- **An hour of arrival goes only with the next departure from this berth**, in every window (`WhyNotAddDeparture`). For a later one the server would take the
  next such hour after the filing, and the ship could burn all the fuel that it can spare for it.

**Runs from here** (`TacSimRunsView`) lists each run of the free bulletin that starts where the ship lies, by flight time, then by port and good.
Nothing is marked or opened for the player, and a run that loses money after its fuel stands there too, in red with its sign.
- **The time that the player has sets heads of groups into the list**: `Within 10 h, one way`, `Longer than 10 h, one way`, `No flight time`. No row moves or
  fades. With an hour the heads are `There by 07:10 (14:10 UTC)` and `There later`. It is the next such hour after it was typed, and stays that one.
- **A ship with a bay for rigs** has a row for each body with landing sites. Its link opens the page `Departure` with the list of places.
- **The opened run** stands at the right, with its load, its flight and what is left. Its price limits are 5% over the price here and 10% under the
  price there, and the card says so.
- **A run is off when the plan ends where no passage leads back to this port**, for the server would refuse the whole set.
- **`Plan the night`** in its foot opens the page `Tonight` with this run and with the hour that is typed. It stands on every run that can be planned,
  whatever time is picked.

**Tonight** (`TacSimNightView`) is what the ship does while the player is logged off. The player types when they are back and picks a run. The page writes the
whole set of orders, says what happens at which hour, and puts them under "To file" with one press. It checks and files nothing. The pill
`Runs from here` is lit while it is open and leads back. The palette finds the page by "night", "log off", "away" and "sleep".
- **The orders are** the purchase, a fill of fuel and one of provisions, the departure and the sale of the load (`BuildArbitrageLoopCommands`). When the plan ends
  at another port they begin with the way back. Both fills are always there, without a price limit: one that needs nothing buys nothing, and a limit under the price of
  that hour would keep the ship at the berth all night.
- **The load and the limits follow the run** and the bulletin until the player types in that field. Then the field is the player's, until another run is picked.
- **The hour is a moment** from when it was typed, also when it comes from the page Runs, and over midnight. `When I am back` puts that moment on the
  departure. It is there only for the next departure from this berth.
- **Two flights are known:** with what is aboard now, and with a full hold. Nothing that is bought makes the first shorter, so an arrival before it is off. Between the two
  it is on, and a line says that the ship then goes as fast as it can and may take all the fuel that it can spare. Both hold only when nothing stands before these orders.
- **Every hour of docking is "about".** When the ship docks ten minutes or more before or after the player is back, a line compares the two. To come back before
  the ship docks is no fault, and no flight is marked or off for its length.
- **No hour stands there** when other orders run first, when the plan waits for `Resume`, or when the player is ashore: the ship leaves only with its
  captain aboard. The purchases are made and paid all the same when nothing before them waits for the player (`BuysComeFirst`).
- **A load that cannot be had** (`Gets`) for the limit, the hold, the stock or the money has a red line. With `Hold the plan` the sentence under the orders then says that the ship
  stays at the berth, and with `Take the part` how much of it comes along. The money for the flight is taken off only for the soonest arrival. For another one nobody knows it here.
- **The rows read as they will on `Filed plan`.** They come from a draft of the page's own, so the orders under "To file" are not touched.
- **After the press the run is gone from the page**, so that the same night is not added twice. The hour stays.

**Departure** (`TacSimDepartureView`) has the place, the arrivals with what each takes, the route, the fuel and the provisions at the left, and the
card of the place at the right. Its foot says whether the ship can leave and has the two ways to go: `Clear and undock`, which asks first, and
`Add to the plan`.
- **`Soonest` is in force** because the server takes it without `arrive=`. The rows stay while another one is asked for. After another route or throttle
  their figures are empty until the answer is here.
- **The need on each bar is the server's** (`tank_needed_t`, `stores_needed_crew_days`), and never a sum of the client.
- **An hour of arrival** is typed in the player's own time. The line to the server ends with ` go` then, and from 12 hours on the question says
  how far that is. What is typed and is no hour turns both ways to go off.
- **The arrival, the route and the throttle hold for the place that they were picked for**, also when a chart opens it again or the departure is added.
- **A landing site** has one bar with the way out, what is held back for the way home, and the tank. Where less thrust makes it fit, a button takes it.
- **Under way** the page has the time left, the drive with the bar of the flight (`TacSimKitFlightBar`), the legs, and the orders for the port ahead. It does
  not say that the fuel is spent.

**Filed plan** (`TacSimPlanView`) has one list: the filed orders, the head "To file" with the new ones behind them, and the passages of the player's other
ships. The form at the right makes a purchase, a sale, a wait for the rigs or a departure.
- **The client writes a new order in the server's form** (`TacSimOrderWords`). After the check the server's own sentence stands there, and a refused order
  keeps that of the client, with the reason whole under it.
- **`Fuel and provisions for the departure`** puts what is missing in front of the first new departure that has none. **`Load for the way back`** lists every
  good that gains on the way home, by name. A pick adds its orders.
- **The form opens empty**, keeps its kind while the client runs, and is empty again after each order. An hour of arrival is offered only
  where its day is certain.
- **Skip, Strike and a move of a held order say that the plan runs again.** The pills and the limits have columns of their own, so that no button
  moves when a state changes.
- **What a second press does stands under its order.** Where the list has no room for that line, the foot says it in the place of its own words, since
  a scroll would move the button.

## The helm

`TacSimHelmState` says from `space.cockpit` and `port.trade` which helm stands while the player sits at the controls, and every part asks it, so that there is
never more than one. **The quiet helm** stands at a berth, on a pad, on a passage and for a ship that has stopped. In an encounter, a belt, free flight and while the ship
docks by hand the older one stands, with its radar, its frames and its rows of buttons. When the two feeds contradict each other, the board before stays for
three seconds at most, and then the cockpit counts. While `port.trade` still has the ship on its way after that, the berth has no trip, and it says that the port
has not said yet where the ship lies. A frame of an older server has no `mode`: in flight the older helm stands then, and at a berth or on a pad the quiet one.

**Around the panel:**
- **The header** says over the name of the ship where it is (`docked at Ceres Freeport`, `under way for Stickney Yards · leg 1 of 2`), and under it when it arrives.
- **The card of the ship** (`TacSimShipCard`) has the seat, the hull, the heat, the emissions and the decoys, and a line for what is damaged. A figure is there only when the
  last frame had it.
- **The bar** (`TacSimHelmBar`) has the acts of the board on 1 to 9. When the board changes them, the numbers rest for a second, and so they do when an encounter begins
  or ends. The mouse and the letters work at once.
- **`Ops`** (`TacSimOpsMenu`) at its end has the emissions (K), the seats, the view of the holotank and, on a passage, `Decouple`. The first U opens the list with it
  waiting, and the second one sends. If the ship could stop at no port, the server's warning takes the place of the sentence, and one more press goes. Esc closes the list first.
  In the clean view there is no list, and the question stands over the scene.
- **The card of the quest** shows its steps and leaves the next act to the panel. One act is amber over panel, bar and card.

**The panel** (`TacSimHelmDesk`) stands on the bar and grows upward. It has one page for each board:

| Board | What it says | Its acts |
|---|---|---|
| On the pad | Each rig with its work or its place, charge and hopper | The next step of the quest, `Recover rig` for the first one that stands idle outside, `Depart` |
| At a berth | The next trip, its bars for fuel and provisions, what the filed plan has due | What helps when something is short, `Sail to` for the quest, `Depart` |
| Arrived | What is aboard, until the player steps ashore, picks a trip, or the filed plan has a departure from here | `Sail to` for the quest, `Cargo and bids` |
| Cleared, held | When the ship is there, or why the server holds it, in its words | None |
| Under way | The time that is left, the hour of arrival, what the drive does, the speed, the legs and the flight with the ship on it. While the clock of the game stands, the game days that are left, and no other time | `Tow` and `Let go` for a wreck that hangs on the ship |
| Stopped, a wreck | Why, in the server's words, and the legs that are passed | As under way |

- **The trip is one that the player picked, or the next departure of the filed plan.** The client picks none. `Sail to` and `Fly home` pick it and send nothing.
- **`Depart` is a clearance (`+ship/undock`) and no order of the plan.** It takes two presses, and it has the reasons, the sentence and the command of the page `Departure`.
  A departure that stands on the filed plan alone does not go from here, and the panel leads to the plan.
- **The time that is left stands still in an encounter**, in the header and on the panel.
- **The bars of rigs at work** stand over the panel, and on a pad within it.

## The ground

While a rig of the player is on the site, the client shows the ground with one screen of its own, `hud.Ground` (`TacSimGround`). Each of its twelve places has one part
(`TacSimGroundPlace`), and every act is formed once, in `TacSimGround.Acts`, so a key, a slot and a button on a card send the same line once and all read `Sent`.
`TacSimSiteView` reads `site.map`, `TacSimGroundState` says what stands, and `TacSimGroundWords` has the words. What the server did not say is `unknown`, and never 0.

| Where | Part | What it has |
|---|---|---|
| Left | `TacSimGroundHeader`, `TacSimRigCard` | Which rig, where it is, its charge, its hopper, its posture and the room in the hold |
| | `TacSimGroundMapCard` | The ground around the rig or the whole site, `Camera` and `Back to the ship`. A press on it drives there |
| Right | `TacSimQuestLine` | The next step of the quest, and its act as a button when nothing else on the screen does it |
| | `TacSimRigChips` | From two rigs on: what each does, its charge, and a sign when it needs somebody |
| | `TacSimRigStateCard` | What goes on, the ores of the pocket, when the rig comes home by itself, `Stop the run`, `Plan`, `Dump the hopper` and the menu `More` |
| | `TacSimReadingsView`, `TacSimHopperCard` | What was read of one ore, nearest first, each with `Drive`, and what the hopper has |
| | `TacSimRigPlanForm` | The form of a plan, in place of readings and hopper |
| Foot | `TacSimRigSlotsView` | The six slots |
| | `TacSimGoesOnView` | What the rigs do, how long it takes, and why slots are off, once |
| | `TacSimDrillCard` | The question of the drill, with what the last core brought |

**The keys:** 1 `Scan`, 2 `Sound` (with `quietly` beside it), 3 `Mine`, `Core` or `Go deeper`, 4 `Claims`, 5 `Unload`, 6 `Bring the rig in`, or `Launch` in the bay. W, A, S, D and the
arrows drive, Tab goes to the next ore, and G opens the ground survey.

- **The view stays open while any rig of the player is out**, also when the picked one is in the bay. A map that the server refuses does not close it. `Back to the ship` sends nothing. The
  panel of the helm on the pad and the vehicle bay have `Show the rig`.
- **Nothing is picked or marked as better.** Readings stand by their way from the rig. On the map and on the ground each has the mark of its kind in one ink, and its grade is a word. Amber is
  the step of the quest alone, and while the drill asks there is no amber button.
- **Two maps of one feed.** The view `drive` is around the rig, and everything goes by it. The view `site` is measured from the pad, and it is only for the picture of the whole site and the place of the
  ship (`TacSimGroundMapData`). `TacSimSiteAsks` paces the questions, so no part asks for a map itself.
- **What the server would refuse does not go out:** each act asks the rules of the rig board, a press on the map or on the ground asks them too, and nothing leaves the bay of a ship that is cleared.
  A refusal of the server stands whole on the line over the slots, on the card of the drill or in the form of the plan, until the next press.
- **A second press** is asked for `Dump the hopper`, `Scrap` and `Load into the bay`. `Go deeper` has its risk on the button and takes one.
- **A rig waits for the answer to the drill** until the hour that the card names (`home_ic` of the server), also after a scan or a sounding. Where somebody else has drilled since, there is nothing to
  answer, and the card has the ordinary way home. While a field is open no card says that the rig comes home, since the server sends none.
- **An order is of one rig.** It reads `Sent` until that rig reports, the server refuses it or five seconds are over, and it holds no act of another rig, whichever is picked.
- **The names in the view** are left out where a card, a window or another name covers them (`SurfaceMiningController.Names`). The mark stays, and the map and the readings have the name. The step of the
  quest comes first, then the picked rig, then the nearest. A line of news stands under the bar of the panels, over the names.

## The fight

While the player sits in a machine, in a pod of the simulator, in the bay of a ship or in an open field of the world, one screen stands, `hud.Fight` (`TacSimFight`). It is laid out as [the
ground](#the-ground) is. Each of its thirteen places has one part (`TacSimFightPlace`), and every act is formed once, in `TacSimFight.Acts`: a key, a slot, a button, a press in the view, the
palette, the directory and the window of signals send the same line and ask the same question. `TacSimFightFrame` reads `arena.cockpit` without a default, so what the server did not say is
unknown and never 0. `TacSimFightState` says what stands, `TacSimFightWords` has the words, and `TacSimFightClock` counts on between two frames.

| Where | Part | What it has |
|---|---|---|
| Left | `TacSimFightHeader`, `TacSimUnitCard` | Where it is fought and what, the machine with its side, power, speed, heading and heat, and its worst two parts |
| | `TacSimFightMapCard` | The ground as the server told it, in three sizes, the zone to hold, the goal and every contact. A press drives there or locks |
| Right | `TacSimMatchCard` | What is played, the time that is left, the score, a drill with its time, and the way of the ship |
| | `TacSimFightTargetCard` | The lock with what was read of it, the chance of each gun, and `Fire`, `Volley`, `Scan`, `Next` |
| | `TacSimOrderToMe`, `TacSimSquadCard` | The order of the leader with both answers, and the squads or the detachment that the player may order |
| | `TacSimContactList`, `TacSimBodyCard` | The lock first, then by side and distance, and the own machine part by part. Without room that is one line |
| | `TacSimRulesDrawer` | The rules, the mind, its profile and the posture, in place of contacts, squad and machine |
| Foot | `TacSimFightSlotsView`, `TacSimDriveStrip` | The guns with their rounds and one word each, the switch for the fire, camera, optics and `Exit`. Over them the order of the drive, the places and `More` |
| | `TacSimAlertLine` | The worst alert with its act, and how many others there are |
| View | `TacSimFightNames` | A name and a distance over each contact, and a name at each place. A press on a place drives there |

**The keys:**

| Key | What it does |
|---|---|
| W, S and the arrows | Faster, slower |
| A, D and the arrows | Turn |
| X | `Stop` |
| 1 to 3 | Fire the gun of that slot. They rest for a second when a fight begins |
| Space, G | The main gun, all guns |
| N, Tab, Shift Tab | `Scan`, the next target, the one before |
| F | `Hold fire` or `Free fire` |
| L, Shift F | The rule that locks, the rule that fires |
| M, Z | The jammer, `Startup` |
| V, Q | Camera, optics |
| Y, Shift N | `Wilco`, `Negative` |
| Esc | Closes a list, then the drawer. It never leaves a fight |

- **Nothing is picked or marked as better.** There is no best gun, no closest threat and no advice. The chance of each gun is the server's own, and it stands in the card of the target and nowhere else. There is no amber.
- **The main gun is the cannon, or else the first gun that is left.** That is the rule of the server for a bare `FIRE`. A gun that was shot off keeps its slot and reads `lost`, and the word `Space` moves on.
- **A neutral is asked about once** for all that fires. The sentence stands over the row of the target for 8 seconds, and any control that fires is the answer. The lock is found by its id, here and on the cards.
- **A second press** is asked for `Exit`, `Concede`, `Abort the match`, and for a lock on a friend or a neutral that a typed rule would fire at. `Exit` says what follows by the place. A first press holds no shot back. What
  the player types goes out at once. The menu says the same for the whole game: aboard a ship
  the match ends or goes on without the player, in the center the mind takes the machine until `BOARD`, and in a field until the player is back. No mind flies a wreck. A first press ends with the match and the seat.
- **Why an act is off** that a macro, another window or a press in the view has given stands on the line of alerts for 3 seconds at most, and only while it is true (`Fight.WhyOff`). Power and heat stay over it. It is no refusal:
  what the server refuses stands first, until the next press.
- **A contact has one distance** on the whole screen (`TacSimFightParts.DistanceTo`), the finer one for the lock. Its age is the one of the newest frame and is not counted on.
- **The card of a squad stands only for who may order somebody** (`command` of the feed), so never aboard a ship. `Concede` stands in the center for who leads (`leads`), and aboard for every pilot.
- **An open field is no match:** no time, no `Concede`, and `Exit` is off, since the server refuses it there.
- **A large ground comes in windows.** When the machine nears an edge of what is loaded, the next one is asked for without a word. What is not loaded has stripes.
- **The column shares its height** (`TacSimSideColumn`): the contacts give first, then the own machine folds to one line, then the match card gets low. After that the column scrolls. A card that is opened comes into sight.
- **Beside a side panel** the column and the foot are covered, and the panel has the keys. The line of alerts stays for power, heat and an own loss.
- **With the HUD hidden** the machine still drives, and V and Q work. Nothing else goes out, a macro neither, since nothing could ask for a second press.
- **A replay and the view of staff are no fight.** They keep the older map, list and brackets.

## The solar chart

`TacSimSolarSystemMap` opens on M, from the bar, the palette, the holotank of the bridge and the trade terminal. It holds the window
(`TacSimChart`), the chart of `sky.chart`, what is picked (`TacSimChartPick`) and three parts, each with its own class: the sky at the left,
and at the right the side `Ports and sites` or the side `Belts`. It is the one way out: each part hands it the lines to send. A chart that is
over an hour old is asked for again while it is open, and so is one that was read at another weight of the ship.

**Nothing is picked by the client.** The chart opens with the card of the place where the player is. Only on a landing pad its home port is
picked, since a pad clears for no other. A pick is not yet a trip. `Open the departure` makes it one. A pick ends when the ship leaves and when
it arrives. A port that is asked for from outside, such as from the holotank, is picked once more in the next chart, since the one at hand can be
from before a trip. A press in the chart is not.

**The sky** (`TacSimChartSky`) is as it is now, seen from above, with the Sun in the middle. Distances are on a log scale beyond 0.3 AU, and a
line under the picture says so.
- **A white dot is a body with a port**, a small gray one a body without. The cyan ring with a dot is where the player is. When the player
  stands in another port than the ship it reads `The ship lies here`. The quest's place has a diamond.
- **Bodies closer than 12 units share one dot.** Its name has a chevron, and a press opens a list with a row for each. The same goes for a body
  with several ports, such as Mars. A press on any other name or dot picks: "here", its one port or site, or the body.
- **Under a name stands what is there**: `You are here`, the picked place (`Stickney Yards · 2 more`), the name of its one port, or `3 ports`,
  `1 site`. A name keeps off the route to what is picked, and off the way of the ship, where it has another side.
- **`Routes` is on at the start**, `Lag rings` and `3D tilt` are off. A drag turns the sky, and tilts it only while `3D tilt` is on. The wheel
  zooms about the mouse, from 0.7 to 3. The pills keep what is picked in its place, or "here". `Reset` leaves `Routes` and `Lag rings`.
- **The rings** show how far a signal gets in 8, 15, 30 and 60 s of the player's time (3, 6, 12 and 24 min of the game).
- **Aboard a ship under way the server sends the chart of Ceres Freeport**, whatever port it left. Only a chart that was read before the departure is of
  the old port. The ship has an arrow on a straight way from its last port to the next, whole
  as far as it has flown. The share is of the time and not of the way. The routes of the chart are not drawn then. In free flight there is no
  mark, since no feed says where the ship is.

**Ports and sites** (`TacSimChartPlaces`) has a table and a card under it. The table has every port, also those that no flight goes to from
here, and every landing site. Ports stand by flight time at the first load shown, then those that cannot be planned at that load, then those
without a route by name. Sites stand in a group for each body, by name. The head of the column names the order, and nothing is marked as the
best.
- **With the player's ship at the port of the chart there are two loads**, `Load now` and `Full hold`. Without it, and under way, there is the
  full hold alone.
- **`Trade there` goes by the hold.** Empty: how many goods gain there, with a link to Spreads, and no good is named. With cargo: what the
  player gets for what the port takes, after the Co-op's share. The gain over cost stands there only when all of it was bought at a known price.
- **The card** has fuel, provisions and hold, the cargo, the launch window, the trade, the quest, what the place is, and for a site the ground.
  A part that nobody has said is not there. What a place is comes from [the server](08-panel-feeds.md#what-a-place-is) alone. At a site the fuel
  has a bar with the way out, what is held back for the way home, and the tank.
- **The reasons in the foot are the lines of the server**, each whole. Only the picked place is asked of `port.passage`, and only when the ship
  can clear for it, for the server answers few of these questions.
- **`Add to the plan` puts the departure under ["To file"](#the-sailing-plan)** with one press, closes the chart and opens that page. It is off, with the
  reason over it, when `port.fleet` says that no order is taken, when nobody has said whether one is, and when the sailing plan is full. While the plan
  was not read it is on.
- **The line of the quest is that of the trade terminal**, in the card of its place. The player need not be there, so what is done where the player
  stands begins with that port: `At Ceres Freeport: buy 5 t ...`.
- **One act at most brings what lacks**: `Top up` with its price, `Step ashore to restock` aboard at a berth, or `Open the Exchange` when it is
  not for sale here. None when nothing lacks, on a pad, or when tank and locker take no more.
- **On a pad** there is one row, the home port. While a rig is out `Recover rig 1` stands first. A departure can be filed all the same and waits for
  the rig. Only a quest that wants its rig home turns it off (`Recover rig first`).

**Belts** (`TacSimChartBelts`) lists the belts whose rocks are mined from space, by the distance of the body near them and then by name.
`All`, `Core` and `Frontier` filter the table and pick nothing. A picked belt keeps its card while the filter hides its row.
- **`Highest price`** is the highest bid of the bulletin for one tonne, with the ore and the port. Before a bulletin was read it says
  `no prices yet`, and without a bid `no bid now`.
- **The card asks `port.passage` for the picked belt alone**, by its whole id: a shorter word can be a port for the server.
- **`Your free hold would bring`** is what the player gets: the free mass and volume, at most what the buyer takes, less the share of the Co-op,
  in whole credits. An unknown hold is `unknown`, and a hull that takes no ore brings `nothing`.
- **`Undock for <belt>`** sends `+ship/undock <id>` at a berth on the second press. Without a berth, in free flight or stopped at no port,
  `Autopilot to <belt>` stands there with `+helm/autopilot <id>`, and no passage is asked for. When the ship cannot leave, the button is off and the lines of the server stand over it.
- **`Show the port near it`** picks the port on the body near the belt, where a flight goes to one, and sends nothing.
- **`Buy license` or `Extend license`** has its price, once the license was read.

## Content Studio

Staff edit game content here or in [the web client](../design/34-content-studio.md). Both stay: the
owner ruled that the Unity client keeps a full studio beside the web one (Q-53-26).

- **Open it** with Shift+F8 or from the palette. The server checks for staff on every request, so the
  window alone gives nobody any rights.
- **It has eight tabs:** stations, NPCs, quests, units, looks, components, the corridor and the
  workspace.
- **It uses the web's service.** Catalog, read, check, publish and assist are the same
  `content_studio` operations. The server signs every pack. Its answer to a publish says which of
  [four outcomes](../design/34-content-studio.md) it had.
- **To get the files out**, press Apply on the Workspace tab. The window copies the whole set to the
  clipboard, for the program that [opens the pull request](../ops.md#content-pull-requests). Copy its
  answer, and Read Answer shows it beside the files. There is no download button.
- **Both lists on the left scroll** and hold every row. The box above a list keeps the rows that contain
  what you type.
- **`New Wizard` opens a small form** for the wizard of the open tab. Give a name. The slug, which names
  the file and the ids, is made from the name if you leave it blank. A slug that is taken is refused. The
  Corridor tab can also make a region, and Components an arena or a mind: `Kind` changes between them.
  The other values are fixed, and you change them in the draft. The Workspace tab has no wizard.
- **`Check & Sign` on a pack without edits** checks it and stages nothing. The exception is a pack that
  was published live and never merged. Its live text differs from the repository's, so it is staged.
- **`Check & Sign All`** on the Workspace tab signs every staged file. It repeats until the packs that
  require each other are all signed, or one is refused.
- **`Preflight`** on the Workspace tab compares the staged files with the base branch, with the token of
  the form. It says which files changed there since your edits began, and changes nothing. Its answer
  goes when a staged file changes, also when a check signs it.
- **To take one file out**, select it on the Workspace tab. `Revert File` puts the baseline text back,
  and Undo brings the edits back until you open another file. `Unstage File` drops the file for good.
  Both ask for a second press. A file that is back at its baseline leaves the workspace by itself. The
  files that a check staged only because they require this one leave with it. One that you also edited
  stays, and must be signed again.
- **`Tools`** opens a panel over the editor with everything that has no button of its own. The list is that of
  the open tab, file and entry. Pick a tool, fill its boxes and press `Run`. `Next` beside a box goes through
  what it can take.
  - The result is shown below, and `Copy Result` copies all of it.
  - A repair, and a tool that changes many files, lists its changes first. The second press applies them, and one
    Undo takes them back. The tools for the whole workspace, such as `Heal All`, `Sync References`, `Prepare
    Pull Request` and `Find and Replace`, are on the Workspace tab.
  - `Search`, `Who Uses It`, `Open Unit`, `Open This Port` and the like are on every tab. `Clone Pack` is on
    every tab but the Workspace.
  - The first tool for the people or the shops of a station reads the cast and the trade lane. Press `Run` again
    when they are read. Undo takes these changes back too. To change a person or a shop, fill only the boxes that
    you want to change. `Spread the Cast` first lists who would move.
  - `New Shop with Clerk` adds to three files at once. It refuses a slug that is taken, as `New Wizard` does.
    Undo does not take it back.
- **A design of the world's registry** starts on the Units tab with `New Design from This Unit`. `Publish Live`
  sends it with its look, and the game fields it after the next restart. This client has no picture module, so it
  does not check the look against its units, as the web does. The server checks the look by itself first.
- **`3D`** shows a preview at the lower left on the Stations and Units tabs. It goes off when you open
  another tab, close the studio or lose the session.
- **`Form View`** (`Form` on the Corridor tab) hides the graph or the map, and `Graph View` or
  `Map View` brings it back.
- **The Looks tab** has buttons to paint, fill and pick a glyph, and a swatch for each glyph of the
  legend. `Erase` clears cells.
- **A picket's doctrine pins** are compared with the staged scripts, and `Heal` puts the right digest in.
  A pin whose script is not staged reads "digest not checked".

**Every public method of the studio is reached from the window.** `TacSimStudioReachTests` follows the calls in the
compiled client and fails for a method that only tests call. Give such a method a control, or delete it.

**What it lacks beside the web:**
- the ground of an arena. The Components tab edits the arena's own file; drafts of the ground are made on the web;
- a repair for guns, ship fits, space mounts and a unit's loadout. The web's put a stock name in place of one that
  the server does not know, or move a part whose section they do not know. They come here when that is mended;
- the check of a look against its units by the game's picture module.

The corridor and encounter wizards are off on both clients, because the server refuses what they make.

An edit keeps each field of a file that the editor does not know. `TacSimStudioToolsTests` puts such a field into
every shipped file and runs every tool over it.

Most `*Model.cs` files are hand-written copies of a module in `web/src/lib/content`, named in the file's
header. A change to one needs the same change in the other.

## Building it

**In the editor:**
1. Open `unity/` in Unity Hub.
2. Optional: `TacSim -> 1. Import Vertical Slice Assets` reads the commercial models from the folder in
   `TACSIM_3D_ASSETS`. These models are never committed. Without them the client draws plain shapes.
3. `TacSim -> 2. Build Vertical Slice Scene` makes the scene. The scene is not in git.
4. Press Play and log in to a server.

**A player to hand out:** `scripts/release-unity-client.ps1` runs the tests, builds, and zips the result
with a manifest. The targets are Windows, Linux and macOS, and Windows is the default. The menu's
`TacSim -> 3. Build Standalone Player` builds the Windows one only. Both stop if the commercial models
are missing; `-AllowGraybox` lets the script build without them. The build needs the Unity editor, so it
is made on a developer's machine and never in CI. `scripts/redeploy.sh` builds and uploads it together
with a deploy of the servers.

**Where players get it.** The server lists the archives in `[web].client_downloads_dir` at
`GET /api/client-downloads`. The web login page links to them, and the client uses the same list to
offer an update: `Update · 84 MB · built Dec 29`, left of the ship's figures. The second press loads it
down, checks it, leaves the game with a goodbye and restarts. A failure keeps its reason, and Try again
asks the server first. Where the client cannot replace itself, the download opens in the browser. On the
sign-in one press is enough. **Orders that are not filed** are lost with the restart, so the press names them, and Try again too. When more of them are
there once the download ends, the game does not restart by itself: the chip reads `Ready · Restart`, and it stays a press of the player, also once those
orders are filed. Who leaves the game before that press finds the button on the sign-in, and a game that was closed offers the update anew.

## Tests

```sh
dotnet test unity/CI~/TacSim.CI.csproj --configuration Release
```

This needs the .NET 8 SDK and not Unity. It compiles the runtime, editor and test scripts as three
assemblies, as Unity does. Each one sees only what its own `.asmdef` names. The engine is a set of
hand-written stand-ins under `unity/CI~/Stubs`. Then it runs about 4,980 tests.

What ties the client to the server:
- **Recorded frames.** Rust tests write some of the server's frames to fixture files, and fail when the
  shape changes. The client's tests read the same files.
- **Commands.** `client_verbs.rs` in `mush-contract-tests` checks that each command written in the
  runtime scripts is one the server has. It checks the verb and its switches, not the arguments.

What ties it to the web client: `crates/tacsim/tests/support/studio_twin_parity.json` and
`web/src/lib/fixtures/trade_twin_parity.json` hold both clients to the same numbers. A Rust test works each section
of the two out by the server's rules. `spreads.json`, in the same folder as the second, holds the sums of the runs in Spreads. No
rule of the server is behind those, so there both clients can be wrong together. `studio_advice_parity.json` there holds the
advice of the studio, for which the same is true.

The trade windows take the server's own figures from `web/src/lib/tacsim/reference.json`, which the web reads
too: goods, recipes, hulls, the ports' posted prices, routes and constants. `TacSimReference.cs` reads it, in the
editor from the repository and in a player from the copy that the builder puts among the fallback packs. After a
change to a pack or a constant that is in it, the test `client_reference` in `crates/tacsim` fails until the file
is written again:

```sh
TACSIM_BLESS=1 cargo test -p tacsim --lib client_reference
```

`trade_twin_parity.json` is held to the server's rules by the same test module.

The studio's gun tools read their figures from a copy of the shipped gun, ammunition, space mount and
unit packs, in `TacSimShippedGunPacks.cs`. After a change to those packs, run
`node scripts/unity-gun-packs.mjs`. `TacSimGunCatalogTests` fails until then. Over that copy the studio
lays the server's gun, ammunition and mount packs, which it reads after each catalog, and then the staged
packs. While one of the server's packs is unread, no reference is called dangling, and the healers leave
all of them alone. If a read fails, the banner says so, and Refresh reads the packs again.

## What is not checked

No automatic check covers any of these. Look at them by hand in the editor before you rely on them.

- **The screen.** Nothing draws a frame, so layout, materials, cameras and the studio's 3D preview are
  unproven.
- **Keys and the mouse** in a running client.
- **The editor's own compile.** The stand-in build skips every block under `UNITY_5_3_OR_NEWER`,
  `UNITY_EDITOR` or `DEVELOPMENT_BUILD`, so only the editor finds an error in one.
- **A standalone build**, and its speed.
- **The studio's output.** Rust loads sample files written by the web studio, and none written by this
  one.
- **Play against a live server.** No test connects this client to one.
