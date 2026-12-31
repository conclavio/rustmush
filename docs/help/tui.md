# The Full-Screen TUI (`@tui`)

Most players use rustmush as a classic scrolling line client: you type a
command, the world answers, the text rolls up the screen. That line mode is
the **default** and is not going anywhere.

`@tui` is an optional full-screen alternative for terminal clients, rendered
server-side over your SSH connection. It is built from **numbered screens**
of titled panes: a scene screen with your scrollback, the room and who is
about; a sheet screen; mail; channels; rolls; intel; actions; two
tactical screens — a damage report and a unit view, whose **grid** pane is
the map of the window your scene stands on when one is open (`help map`) —
that show your unit whenever you hold a station on one (they are always in
the strip); on digit **0**, a **cockpit** for a pilot in a simulator
match, which appears the first time a match sends you a frame; and three
**lettered screens**, reached with Alt and the letter where the server
publishes them: **c**, the sky chart, **q**, the quarry, for a pilot
working rigs on a mining site, and **m**, the mind market.
Everything you type still runs the same commands and reaches the same world;
the TUI is only a different way to *see* it.

## Launching and leaving

  @tui        Switch this connection into the full-screen TUI. Your terminal
              flips to its alternate screen and the dashboard paints.
  @notui      Leave the TUI and return to ordinary line mode. Your terminal's
              normal screen (and scrollback) comes back untouched.
  Ctrl-]      A hotkey that also detaches — the same as `@notui`, from any
              mode. `/notui` typed in the box does the same.

Line mode is unaffected by any of this: a connection that never types `@tui`
behaves exactly as it always has, byte for byte. If your connection drops
while the TUI is open, the alternate screen is restored for you, so you are
never left stuck on a blank full-screen buffer.

You need a real interactive terminal (a PTY) for `@tui`; it does nothing over
a non-interactive pipe.

The TUI is laid out for a terminal of at least 120 columns, and 160 to 180
columns is the width it is happiest at. Narrower than that no screen is
drawn: a short message names the floor and your terminal's own width, the
input box stays, and the moment the window is wide enough again the screen
you were on comes back as you left it. Line mode has no hard floor, though
its maps and tables are drawn for 120 columns: a map prints at most 118
columns by 32 rows.

## Two modes: nav and input

The TUI is **modal**. It starts in **nav** mode, where single keys act:
digits switch screens, letters run the screen's own commands, `n` walks
north. Press **Enter** to open the input box; in **input** mode the box is
an ordinary MUSH command line — type, edit, press Enter to send — and it
stays open, so a conversation costs one Enter per line. Enter on an empty
box, or Esc, takes you back to nav mode. The input frame always shows which
mode you are in (`‹nav› Enter to type` when the box is closed).

Every nav hotkey is still reachable while the box is open as **Alt+key**:
Alt+3 switches to the mail screen where a bare `3` did, Alt+n walks north.
(On a terminal whose Alt key is not "Meta", Esc then the key does the same
in two strokes: Esc closes the box and keeps what you typed as a draft, and
the key acts.) F1–F9 also switch screens from either mode; the cockpit is on
`0` and `Alt+0`, which no function key doubles.

## Keys

Nav mode (the box is closed):

  0-9          Switch to that screen (the tab strip along the top). The
               strip reads `1 … 9 0`, which is the order of the digits on
               a keyboard.
  Enter        Open the input box. If the focused pane has a highlighted row
               — a mail message, an action, a channel — the box opens with
               that row's command ready (`@mail id:9`, `+act brace`, `pub `).
  " : ; \      Open the box with that speech trigger already typed.
  + /          Open the box with `+` or `/` already typed, ready for a
               plus command (`+roll`) or a slash command (`/clear`).
               (Ctrl-K is the palette.)
  Tab / Shift-Tab   Move focus between panes.
  Up / Down    Scroll the focused pane, or move its highlight.
  PgUp / PgDn  Scroll a page. Over a picture they scroll the comms beside
               it, and the heading there says `scrolled` until PgDn has
               brought back the newest line.
  g / G        Jump to the top / bottom of the focused pane. On the
               scrollback, `g` (or PgUp already at the top) also asks the
               server for the scene history above it.
  ?            The help overlay for the current screen (Esc closes).
  n e s w u d o   On the scene screen, walk the room's one-letter exits.
               The status line prints each exit with its key (`n·north`).
  <letter>     The screen's own commands, printed on the legend line at the
               bottom (`l look`, `r refresh`, `s send`, …).
  Shift+1–8    The action bar: what you can do where you stand. A slot opens
               a window or the box with a line ready.
  Ctrl-B       The Squad desk (see "The desks" below); again to close it.
  Ctrl-F       Your avatar's look, and what people read when they look at you
               ("help appearance"); again to close it. d puts your own
               description in the box.
  Ctrl-Y       Put the first offer shown above the box, such as a quest you
               can accept, in the box, and say what it does and costs.
               Nothing is sent until you press Enter. Up brings back a line
               you had typed there. It works only where the offers are
               shown. A click on an offer sends it, and one that costs money
               asks for a second click. An offer goes when it is taken or
               over. Alt-Shift-X clears the offers that are shown, and the
               next ones come up.

Input mode (the box is open):

  Enter        Send the line and stay in the box; an empty box returns to nav.
  Esc          Back to nav mode, keeping the line as a draft for next time.
  Left/Right, Home/End, Ctrl-A/E, Backspace, Delete, Ctrl-W (kill word),
  Ctrl-U (kill to start), Up/Down (history), Tab (complete a command name).
  Alt+key      The key's nav action (Alt+0 … Alt+9, Alt+? help, Alt+letter).

From either mode:

  F1–F9        Switch to that screen.
  Ctrl-K       Open or close the command palette.
  Ctrl-P       Cycle the sticky mode: none → say → pose → emit → ooc. With a
               sticky mode set (shown in the input frame as `‹say›`), a line
               without an explicit prefix is sent as that kind of speech. A
               line starting with `"`, `:`, `;` or `\`, or with a channel
               alias, is always sent as typed. A line that a key, a window or
               the palette puts in the box turns the mode off, so a command
               is not said aloud. A draft that you left keeps it.
  Ctrl-R       Open the box with `+roll ` ready (Tab completes sheet traits).
  Ctrl-L       Open a question of the game that waits, the one with the nearest
               deadline first. While one is open, go to the next.
  Ctrl-N       On the channel screen, highlight the next channel of the
               focused list (wrapping); Ctrl-O swaps between the IC and OOC
               lists. Elsewhere both do nothing.
  Ctrl-G       On the chart screen, draw the sky as a picture, on a replay
               the match, on the damage screen your tank's armor as a page,
               and on the scene screen the station around you, or the view
               from the canopy when you have the helm, on a terminal that can
               show one; again to close. It does nothing on the cockpit
               screen, which is a picture on its own (below).
  Ctrl-T       On the scene screen, open or close the drawer for the port
               service where you stand: the market, a locker, a sailing plan.
               `e` on its Trade tab opens the Exchange desk (see "The desks"
               below), and `o` on its Sailing tab opens it on the steps of your
               sailing plan. `H` on its Sim tab lists the last matches and their
               replays (`help simulator`).
  F10          The mind workshop. For the mind that is open, `R` asks the
               Registry to rate a saved revision, `F` files a rated one and
               `U` files a newer one of a filed mind. `C` claims that hulls
               you saw run your mind. A filing costs a fee, so it and a
               claim take a second Enter.
  F11          Your quests.
  F12          The World Affairs desk (see "The desks" below); again to close
               it. While a desk or your avatar's look is open, every key but
               Ctrl-] is that window's own.
  Ctrl-]       Detach to line mode.

A single key in nav mode never sends anything that changes the world: it
looks, switches, scrolls, or opens the box with a line ready for you to
confirm with Enter. The exceptions:

- walking an exit on the scene screen;
- the slot of the action bar that leaves the helm;
- the port drawer (Ctrl-T). Its keys act as soon as you press them: they sell,
  move goods to and from a locker, enroll you in the co-op, order a refit, leave the
  ship, file, pause or resume a sailing plan, and start a simulator drill or match.
  Every key that spends asks for a second press, and so does the refit. A buy from the board first shows
  how much of what it buys and the total, and the client accepts the quote for you if
  the price has not gone up. A buy from the arbitrage list shows the most that it may
  cost. `u` on the Trade tab and `w` on the Sailing tab fill the tank and the stores
  at the port's price. None of them buys again until the game has answered. Undocking,
  putting a departure on the plan, and resuming or clearing a plan ask for a second press
  too, and a departure says first what it takes. The Sailing tab lists the ports
  that your ship can clear for. For the one that you are on it says whether she can leave
  now, what the voyage takes of her fuel and provisions, and why she cannot;
- the station picture (Ctrl-G on the scene screen): walking moves you from room to
  room, `e` uses what is in front of you (it can take the helm or leave the ship),
  and `f` does the quest action shown at the bottom;
- the windows that F10 to F12, Ctrl-B and Ctrl-F open, which print their own keys;
- the cockpit screen's picture below and the ship's pictures (`help space`),
  whose keys are a pilot's controls.

**The cockpit screen as a picture.** In a tank's seat, on a terminal that can
show pictures, screen `0` is a first-person picture of the arena with your
armor, weapons, contacts and the comms as text under it, and its own keys:
`a`/`d` and the arrows turn (held down, on a terminal that reports when a key
is let go; press and press again elsewhere), `w`/`s` change speed a step, `x` all stop,
`q`/`e` look, `c` center, space steady, `v` the overhead, `f` weapons
free/hold, `g` a volley, `t`/`T` the lock cycle, `F1`–`F6` an `ORDER` ready in
the chat line, Enter the chat line. Each sends the line you would have typed
(`HEADING`, `SPEED`, `FIRE`, `LOCK`). `p` swaps it for the text cockpit and
back; the digits switch screens as everywhere and `0` brings the picture back
as you left it (`help cockpit`, "The picture").

## The desks

F12 opens the World Affairs desk, Ctrl-B the Squad desk, and `e` on the Trade
tab of the port drawer the Exchange desk. The rows of the drawer's Jobs tab
open the Jobs desk. Each has tabs. A tab lists first what
the game has for you on its subject, then rows that send a command or put one
in the box. Below the list are the details of the row under the cursor, and
below those the game's last answers. A desk needs 120 columns and 16 rows: in a
smaller window none opens, and one that is open closes.

  1–8, Tab, Left/Right   Another tab.
  Up/Down, k/j           Another row. The list goes around at its ends.
  Enter                  What the row does, as below.
  r                      Ask the game again.
  PgUp/PgDn              Scroll the details, or the answers when the cursor is
                         on a row with a command.
  Esc                    Close the desk.

On the World Affairs desk:

- **Factions**: every faction you know of, with your standing. Enter on one
  shows its members, and why you stand with it as you do. A member reads who
  speaks for it too, and an officer its pools (`help faction`). The end of a
  long charter and the faction's accounts are in `+faction <name>`, which
  **Read Charter & Accounts** puts in the box.
- **Clocks & Map**: the operation for the Isidis Concession, with its times, what
  is at stake, who holds the Concession now, and the operations before it. While
  it goes on, the hauls, the escorts and the bid that count for it are below, and
  Enter takes one (`help ports`). Then who holds which territory, since when, and
  who contests it.
- **Compliance**: what you owe, fines too, and the tickets that you opened or
  that are assigned to you. Between them stands whether the Registry lists you
  as a Class III end user, and Enter there registers you for the fee it names.
  Enter on a debt pays it. Enter on a ticket shows
  every comment, yours and theirs, in the order in which they were written.
  `+job/comment <number>=<text>` answers it until it is closed. Staff find the
  rest of the queues they work under **Read Queues** (`+jobs`), and open one of
  those with `+job <number>`.
- **Scene & Intel**: the scene you are in, whose turn it is and how its votes
  stand (`help timestop`), and what your informants told you. A scene that is
  over stays until another begins, so that you can read who agreed to its end.
  Staff see the scene of the room they stand in. If they come after its end,
  they read it with `+scene`.
- **Site Studio**: your proposals for sites (`help build`). Enter on one shows its
  plan, what the check found, why it failed or needs work, and what the building
  agent asks. The rows below it answer a question, send feedback, build the site
  or withdraw the proposal. Then the neighborhoods that take sites, where Enter
  puts `+build/place` in the box, and how many requests you have left. What a
  reviewer wrote is in the ticket that a request names, on the tab
  **Compliance**.

On the Squad desk:

- **Party**: the invitations you hold and the parties you are in, with who is in
  them and whom they invited. The rows below each do what you may do there:
  accept or decline, take somebody out, leave, disband. **Invite somebody**,
  **Set a role** and **Form a party** put the command in the box.
- **Log & Law**: the receipts of your private sales of restricted goods, and
  your character notes. Enter on a receipt reports the other side (`help law`).
  The first Enter shows what that costs you. Enter on a note puts it in the
  box, where you change and send it. The row below it deletes the note.
- **Quarters & Relay**: the relays you know of and what a message costs
  (`help relay`), your homes with who lives there and who may come in, the
  places that let you in as a guest, and the stations you have a seat at.
  **Admit a guest** puts the command in the box. Enter on a guest sends them
  away, wherever they are. **Move out** says when it ends the home for everybody.
  From a station's rows you take control of it, ask for a handoff, or give your
  control up.
- **Travel & Cmd**: your journey, with the time to the next checkpoint and to
  the end, and what turning back does. Below it the checkpoint you watch and
  those you could watch from here, the vehicle that stands where you are, whom
  you wait for and what you hold (`help travel`). Enter ends or begins each. A
  hold by `+intercept` shows when it ends. Then the seats of operations that are
  offered to you, each with its unit, the NPC you would direct and the task.
  Enter accepts one, activates one you took, or gives up the one you drive. A
  seat you give up does not come back. Last the orders and reports you sent or
  got. Enter on one that waits for you acknowledges it.
- **Foundry & Muster**: the operations whose plan you may read. Enter on one
  shows who is at each station of your units there, and which stations are
  vacant. If you declared it, you commit your ship to it here and lock its
  roster. Nothing says when somebody sits down, so press `r` to look again. Below
  is the relay foundry on Luna (`help relay`): your own relay pairs and each half
  of them that is yours, which Enter collects, loads or unloads, and the halves
  that stand installed where you are, which it discovers. An official who stands
  at the foundry reads its counts. Last is the program of the relief cruiser, with
  how far it is and what you may do for it.
- **Field & Rigs**: the fields that hold a party of yours. Its leader sees the
  others and what each is marked, and Enter on one puts `+field/mark` in the box
  (`help field`). Below are all open fields, your rigs with their leases, and
  what Occator leases. When a void is on offer the desk opens here, with the
  void on top. No tab uses that offer up.

The Exchange desk has the lists that go with the board of the port drawer. It
asks for each by itself, and again when something of yours has changed or has
run out. `r` asks for what the works take now, and for the register:

- **Prices**: what the port's houses ask and bid for each good now, and
  a line of small bars for the last 24 IC weeks. "none" means that no house has
  that side on the board. Below are the prices week by week. The rows of the
  drawer's Works tab open it on their own good, or it says that no house here
  has a price for that one.
- **Public Depth**: the order book of the port where you stand: the last trade,
  what is offered, what is sold only whole, and what the buyers can pay for.
- **My Listings**: what you have for sale or want to buy at any port, and what
  the organizations you act for have listed, whoever posted it. Enter withdraws a
  listing, which forfeits its fee. `m` on the drawer's Works tab opens it.
- **My Orders**: what you buy. An order stays here from its price to the arrival
  of the goods. Enter on an open one takes its price.
- **Debts & Credit**: what you can spend, and the debts of the Compliance tab.
  Enter on a debt pays it.
- **Ship Bay**: the state of your ship, her parts, and what her work costs where
  she stands (`help bay`). The last row of the drawer's Works tab opens it. Enter
  on a job orders it, and on another row fits, strips, berths, stows or scraps.
  With more than one hull in the bays they are listed first, and Enter on one
  shows hers.
  `+bay/order` takes several jobs at once.
- **Works**: the works and the yard of the port, your open orders with what each
  still lacks, and what is made here (`help works`). Enter on what an order
  lacks buys it, from the seller and for the price in the row. On the other rows
  it delivers, collects or cancels. Enter on a recipe shows what an order of it
  takes and how long. The rows below it add runs, book it, or put the order in
  the box for you to name an organization. The first row of the drawer's Works
  tab opens it.
- **Cores**: the fitting shop's counter: what a core costs, what the shop pays
  for yours, what a fitting costs, and the private offers to and from you. The
  last rows put an offer of your own in the box. The register of Class III end
  users stands on top. The second row of the drawer's Works tab opens it.
- **Plan**: the sailing plan that you filed for your ship: what it does next, and
  for each step the port where it runs, why it waits and what a buy or a sale
  would do as things stand. Enter on a step shows the rows that move, skip or
  strike it. Below the steps are the rows that pause, resume or clear the plan. A
  row that is not open to you says why. `o` on the drawer's Sailing tab opens it.

`+market/history`, `+market/depth`, `+market/mine`, `+market/orders`, `+debts`
and `+credit` print the same in the scrollback (`help exchange`), and
`+ship/orders` prints the plan with its log (`help orders`).

The Jobs desk has the work of the port and the people who do it. It asks for each
tab by itself. `r` asks for the board and for the people for hire again:

- **Job Board**: the open jobs here, those you can take first. Enter takes one,
  for the pay and the bond in the row. An escort has a row for each ship and rig
  of yours that can guard her. Enter on a traveler asks what they pay, and on a
  player who offers to work it puts a page to them in the box. The last rows
  show one kind of job alone. `+market/jobs market=<port>` prints the board of
  another port (`help exchange`).
- **Your Work**: the jobs you posted or took, how far each is, and how long is
  left. Enter delivers a haul at its port, takes back a job that nobody has
  taken, or gives up a survey.
- **Crew**: who is for hire in the room, for what wage, and whom you have hired,
  with where they are and what you owe them (`help detachments`).
- **Passengers**: the passages you agreed on and whether each fare is held
  (`help passengers`).
- **Salvage**: the claims on salvaged hulls that you have a part in, and the
  restored hulls for sale (`help field`).

Paying, withdrawing, taking a price, acknowledging, reporting, deleting and all
that a row of the Squad desk, of the Jobs desk or of the last three tabs of the
Exchange desk sends take a second Enter: the first one says what the second will
do. Let go of the key between them: on a row of a list, a second one within a
second of the first is taken for the same key, still held down. It goes out once:
the row waits until the game has told the list again. Where you cannot do it, the reason stands in its place. What
other people wrote in an order, a ticket or a note is only shown, whatever it
looks like. "unknown" means that the game did not say, not that there is none.

## The keys of every window

A letter does the same with Shift, unless a row says otherwise. The keys of the
cockpit picture are in `help cockpit`, and those of a ship's bridge in `help space`.

### The port drawer

  Ctrl-T, Esc            Close the drawer.
  Tab, Shift-Tab         The next tab, or the one before.
  Up, Down, k, j         Another row.
  PgUp, PgDn             Scroll the answers.

### The port drawer: Trade

  Left, Right, h, l      The asks or the bids. With goods of your own, the
                         hold or the locker.
  i, a                   Your own goods, or the arbitrage list; again to go
                         back.
  v, c                   Another kind of goods on the board. On your own
                         goods, c does that and v sells the lots that have
                         a bid here: the first press lists them, the total
                         and what stays aboard, the second sells. Goods that
                         a quest sells at another port or needs for the
                         works, parts, kits, munitions and finds stay aboard,
                         and each sells by its own row. When the hold
                         is ready for the refit of your quest, c on the board
                         opens the Co-op tab.
  [ ]                    Less or more.
  m                      As much as fits.
  b, s, Enter            Buy, sell, or what the row does.
  u                      Fill the tank and the stores.
  o                      On the board, this shop or the whole port. On your
                         own goods, open a locker. The whole port has one row
                         for minerals and finds that you do not carry: Enter
                         or o there opens their shop.
  p, >                   The next page of the board.
  e                      The Exchange desk.
  r                      Ask again.
  g, d, f                Go to what your quest needs, to the port where it
                         goes on, or turn in a quest that is ready.

### The port drawer: Jobs and Works

  Enter                  What the row does.
  o                      On Jobs: open a locker.
  s                      On Jobs: the survey commissions, once the guided tour
                         is done.
  m, h                   On Works: your listings, or the price of what your
                         quest needs.
  p                      On Works: order the refit of your quest.
  f                      Turn in a quest that is ready. On Jobs, when none is
                         ready: the surveys or the haulage of your quest.

### The port drawer: Sailing

  Enter                  Plot the way to the port, or put it on the plan
                         with a second press.
  r                      Whether Enter plots or puts it on the plan.
  u                      Undock for the port, with a second press.
  a                      The next arrival: the soonest, or a later one that
                         burns less, as she coasts on the way.
  h                      Write the hour when she is to be there, as HH:MM in UTC.
                         Enter takes it, and Esc stops.
  p, P                   Pause the plan, or resume it with a second press.
  x                      Clear the plan.
  w                      Fill the tank and the stores.
  o                      The steps of the plan.
  d                      Dock.
  b, l, c                The Trade tab, leave the ship, or the ground chart.
  g, v, f                For your quest: its port, bring the rig back in, or
                         turn it in.

### The port drawer: Co-op

  Enter                  Sign on with the name in the box.
  r, n, e                Another name, or one of your own.
  Backspace, Esc         While you write the name: take a letter back, or stop.
  t, s                   The terms, or the Treasury desk.
  p, f                   Order the refit, or turn a quest in.

### The port drawer: Sim

  Enter                  What the row does.
  Up, Down, k, j         Another row.
  Left, Right, [ ] h l f   Another board of leaders.
  v                      Other runs on it.
  r, n, c                Fly the last drill again, the next one, or the one
                         that suits you.
  s                      Put the last result in the box.
  u, m, a, d, p          The unit, the mode, how many the game flies, their
                         core class, and their mind.
  H, e                   The last matches. There, Enter or e opens the replay
                         of one, r asks again, and H or Esc closes them.

### The port drawer: a person

  Enter, t               Ask about the row, or put a line to them in the box.
  n                      The next person here.
  p, q                   What they offer, or their quest.
  a, f, c                Accept their quest, or do its step.

### The station picture

  w, a, s, d, arrows     Walk and turn.
  q, x                   Step to the left and to the right.
  Tab, e                 The next thing in front of you, and use it.
  v                      The view.
  , . + = - _            Turn the view, and its zoom.
  m, j, i, k, o          The drawer on Trade, Jobs, Works, Sailing or Co-op.
  f                      What your quest asks for here.
  Enter                  The chat line.
  Esc                    Close the picture.

### The picture of a replay

  Space                  Play and pause.
  f, >, <                Faster and slower.
  Left, Right, [, ]      Back and forward by five seconds, and by ten.
  , .                    The keyframe before, and the next one.
  Home, 0, r             Back to the start; r plays from there.
  End                    To the end.
  n, N, w, W             The next hit or wreck, the last one, and wrecks alone.
  u, x, Tab, g           Another tank, or the one with the best score.
  a, d, c                Look to the side, and ahead again.
  v                      The view.
  +, =, -, _             The zoom.
  C                      Copy the report.
  Esc, q                 Close the picture.

### Your quests

  Tab, Shift-Tab, Left, Right   Another tab.
  Up, Down, k, j         Another quest.
  a, Enter               Accept an offer.
  c, f, Enter            Check or turn in the quest you have.
  t                      Follow it.
  p                      Put its next step in the box.
  x, d                   Abandon a quest, or decline an offer. Both ask for a
                         second press.
  Esc, q                 Close.

### The desks

  1–9, Tab, Shift-Tab, Left, Right, h, l   Another tab.
  Up, Down, k, j         Another row.
  Enter                  What the row does.
  r                      Ask again.
  PgUp, PgDn             Scroll.
  Esc, q                 Close.

### The questions of the game

  y, n                   Yes or no.
  0-9, Up, Down          Pick an option. With no more than nine, its number
                         answers at once. With more, type the number.
  Enter                  Take the option you picked, or type an answer in the
                         box.
  Esc                    Later. The question waits, and Ctrl-L opens it again.
  X                      Do not answer; only with Shift. The game decides for
                         you. Not where the answer is written, since that can
                         begin with an X.
  Ctrl-X                 The same, for every question.

### Your avatar's look

  Up, Down, k, j         Another part.
  Left, Right, h, l, Space   Another choice for it.
  r, x                   A random look, or none of your own.
  d                      Put your description in the box.
  Enter, s               Save.
  Esc, q                 Close.

### The mind workshop

A capital letter is another key here. What changes a mind opens a line that
Enter sends and Esc drops.

  F10, Esc               Close.
  Tab, Shift-Tab         Another page.
  Up, Down, PgUp, PgDn, Home   Move and scroll.
  Left, Right            Another profile.
  Enter                  Open the row.
  r, Ctrl-R              Ask again.
  c, s, o                Check the working copy, save it, or read a saved one.
  n, +, -                A new mind. On a card: name, copy or delete a profile.
  p, P, D                Apply, save or delete a preset.
  N, X, v, V, g          Rename or remove the mind, rename or forget a version,
                         or clear out revisions that nothing uses.
  x                      Cancel a job that waits.
  R, F, U, C             The Registry: rate, file, file a newer one, claim.
  t, f                   Trace a hull, or follow it.
  Home, End, Ctrl-A, Ctrl-E, Ctrl-U, Ctrl-W, Backspace, Delete   Edit the line.

### The mind market

  Up, Down, Tab, Shift-Tab   In a form, another line.
  Left, Right, Space     Another choice.
  Enter, Esc             Send the form, or drop it.
  Home, End, Ctrl-A, Ctrl-E, Ctrl-U, Ctrl-W, Backspace, Delete   Edit the line.

### The letters of the screens

These stand on the bottom line of each screen too.

  scene                  l i p r a A
  sheet, intel           r
  mail                   r s d
  chan                   r b
  rolls                  r
  actions                r a A
  damage                 r d u
  unit                   r c d
  cockpit                k f h m p s v c t w r b n
  replay                 , . u x p
  chart                  r w m v
  quarry                 s d x m t z l r
  market                 b k t a l x f o h r ] [

## The palette

Ctrl-K opens the command palette above the input box: every
command you may use, your channel aliases and the room's exits, filtered as
you type after the slash. Enter (or Tab) puts the highlighted entry in the
box — a game command's usage line, ready to edit — and Esc closes the
palette keeping your text. An entry that stands for several orders, such as
Silent Running, puts all of them in the box with ` ; ` between them, and Enter
there sends each one. On Enter, the entries that open a desk or a window act
at once instead; Tab never opens them. A few commands are the TUI's own and keep their
slash: `/clear` hides what is on screen, `/help` opens the key help,
`/history` loads older scene history, `/notui` detaches, `/quests` opens your
quests and `/minds` the mind workshop. `/mouse` (or `/mouse on`, `/mouse off`)
lets you click and scroll with the mouse; over a picture that can zoom, the
wheel zooms it, and over any other it scrolls the text beside it. In a fight, a
click on a contact in the picture locks it, and a click on empty ground or empty
space does nothing. While the mouse is on, your terminal's own way of selecting
text may need Shift.

## Scene history

Entering the TUI fills the scrollback with the last of the scene you were
in, so a reconnect drops you into the conversation rather than a blank
frame. `/history` — or `g`, or PgUp once you are already at the top — asks
for the page above what you are reading; older lines appear above your
place without moving it, and a dim line at the very top says when there is
nothing more (`no older history`, or `older history has rolled off the
server's buffer` when the server has dropped it).

`/clear` draws a floor under what you have read rather than throwing it
away: the screen empties and new lines appear below the floor, but nothing
older is loaded into that view again — `@notui` then `@tui` gives you a
fresh one, primed from the newest as usual. It has to work that way: the
client cannot tell a line it has already shown from the same line coming
back inside a page, so a cleared view that went on asking would paint your
last few minutes twice.

In line mode the same history is `@history` (or `+history`): `@history`
prints the last 20 lines oldest first, `@history 50` asks for that many (up
to 100), and `@history more` continues from where the last page stopped.
Like `@tui`, it is answered by your connection rather than the world, so it
never counts as activity — reading history back leaves you idle in WHO.
That is also why it is read wherever you type it, including inside a prompt
the game is waiting on: `@history` at a `Mail>` prompt or a chargen question
reads the scene back, and is not taken as the line you were composing.

## The screens

  1 scene    Your scrollback with a speaker gutter (who said it, or the time),
             the WHO rail, the current scene, and the actions offered to you.
             The status line under the tab strip shows the room, its zone,
             the weather, the in-character clock and the exits.
  2 sheet    Your character sheet, walked from the ruleset's schema.
  3 mail     Your inbox: number, unread marker, sender, subject. Enter on a
             row opens the box with `@mail id:<id>` ready; `s` starts a send,
             `d` a delete of the highlighted message.
  4 chan     Your channels on the left, in-character ones (green frame) above
             the out-of-character ones (yellow frame): alias, name, unread
             count. The highlighted channel's recent lines fill the right, in
             a pane named for that channel; `b` asks for more backlog. Enter
             opens the box with the highlighted channel's alias ready — and
             on a server with no in-character channels, where the focus lands
             on the empty IC list, with the alias of the channel the right
             pane is showing. Ctrl-N walks the focused list, Ctrl-O swaps
             lists.
  5 rolls    Your vitals as widgets on the left — tracks as boxes in threes
             with the level named, pools as gauges, readouts with a condition
             mark — and the dice you have rolled on the right. Ctrl-R opens
             the box with `+roll ` ready; Tab then completes a rating from
             your sheet (`+roll gun` → `+roll gunnery`, `+roll pil` →
             `+roll piloting`).
  6 intel    Your own informant intel, newest first.
  7 actions  The actions currently offered to you. `a` opens a small form for
             the highlighted action, one field for each input it takes, and
             Enter in the form submits it; `A` (or Enter on the row) opens the
             box with `+act <verb>` ready instead. An action aimed at someone
             else is done with `+act`. After you submit, the status line says
             what the server answered; an action whose result is not settled
             yet stays locked until the list is refreshed. The same `a` and
             `A` work on the scene screen's actions pane.
  8 damage   The after-action report for the unit you hold a station on:
             its sections with a condition mark and a gauge for every part
             the ruleset tracks, the newest damage report's before/after
             table beside it, and the journal those tables come from — one
             line per thing that changed, newest report first. `r` asks
             for a fresh reading; `d` opens the box with `@unit/damage ` and
             `u` with `@unit/show ` ready (neither sends until you press
             Enter, and both are staff commands).
  9 unit     The same unit at a glance: its sections one line each, its
             components grouped by where they are installed with the
             capabilities each one gives, and its unit-wide readings with
             the current mobility mode. `r` refreshes, `c` runs `+contacts`,
             `d` opens `@unit/damage `.
  0 cockpit  Your simulator cockpit, the whole of what the panel tells you,
             updating by itself as the arena sends it. The arena's ground
             fills the middle, drawn around your own tank (`@`) with your
             contacts on it — `x` hostile, `+` friendly, `?` not told apart
             yet — and the line under it says which glyph is which. On the
             left: your callsign, your power, speed and heading, your heat,
             your scope, your lock, how many of your shots have hit and what
             they destroyed (`5/9 shots hit (55%), 2 kills`), and what is left
             of your tank section by section. On the right: your weapons with their cycle, rounds
             and chance, your contacts — bearing, band, range, how old the
             plot is, and the sections of any you have had a close look
             at — and the notices: what the arena tells you, and the answer
             to anything you type while you are in the tank. At the
             120-column floor every pane fits side by side, no status,
             weapon or contact row wraps, and the damage pane shows a
             tank's five sections whole from 30 rows; a row longer than its
             pane (a contact's scan) wraps onto the next line, and on a
             shorter terminal the damage pane is the first to go.
             `c` `t` `w` `r` `b` `n` run CONTACTS, STATUS, WEAPONSTATUS,
             RANGE, BEARING and SCAN, and their answers land on the notices
             pane; `k` `f` `h` `m` open the
             box with `lock `, `fire `, `heading ` and `speed ` ready, and
             none of those is sent until you press Enter. `p` pulls the
             panel again, and the map too if it has gone dark. On the contacts
             pane, Enter opens the box with `lock <contact>` ready and `s`
             with `scan <contact>`; neither goes in until you press Enter
             on it. The tab appears the first time a match sends you a
             frame, and the screen opens itself then; the tab goes when you
             leave the tank, and if you were on it you are put back on the
             scene screen.
             After a match, `SIM REPLAY <match>` opens the replay on this
             screen, and the tab with it: the ground with both sides drawn
             on it (`o` red, `*` blue, `%` a wreck), one keyframe at a time.
             The left says which match and how it ended, which keyframe,
             whose tank the map is centered on and that tank's score, and that
             both sides are shown; the damage pane lists the tanks wrecked so
             far, the weapons pane the score of each side and the best tank's,
             then the shots fired since the keyframe before, and the
             contacts pane every tank of both sides where it stood. `,` and
             `.` step back and on, `u` moves the map to the next tank (Enter
             on a row of the contacts pane moves it to that one), `x`
             closes, and `p` pulls the replay again. Positions are the
             arena's own, every 5 s, and the TUI draws nothing between them.
             Sitting in a tank closes the replay; a replay never opens over
             a cockpit you are flying.
             On a terminal that shows pictures, Ctrl-G on a replay draws
             the match: the whole ground, both sides in their team's color
             with their headings and trails, each shot as a line for a
             moment after it is fired (yellow a hit, gray dashed a miss),
             the wrecks in gray, the tank in focus ringed, and under it a
             timeline of the whole match with every shot and wreck marked
             on it. Space plays it at the arena's own speed (`f` or `>`
             faster: four times, sixteen times; `<` slower), `,` and `.`
             step a keyframe, Left and Right move five seconds and `[` and
             `]` ten, Home or `0` goes to the start, End to the end, and `r`
             starts it again. `n` and `N` jump to the next or last hit or
             wreck, `w` and `W` to wrecks only. `u` and `x` work as above,
             and Tab moves the focus too; `g` puts it on the tank with the
             best score, three for a wreck and one for a hit; a wreck counts
             for the one tank that made it, and neither counts against your
             own side. `v` changes the view, `+` and `-` zoom on the tank in
             focus, `C` copies a report of the match with its score,
             and Esc or `q` goes back to the panes. Between keyframes the picture moves each
             tank in a straight line and says under the timeline that it
             drew them; the panes under it stay on the keyframe before. There
             the shots come first and the scores under them, as far as there
             is room.
             Staff who `@arena/watch` a running match see it live on the
             same screen (`Watching 12 - 1:30 (live)`), every tank with its
             object number, at most once an arena second; only `u` and `p`
             work there, and it closes when the watch ends.
  c chart    (Alt+c) The sky as a flat map: the Sun, every orbit, the bodies
             by letter and the listed routes, you at `@`; beside it the
             passages now and each destination's window. `r` asks again,
             `w` opens the box with `+chart ` ready, `m` prints the flat map.
             On a terminal that shows pictures, Ctrl-G here draws the sky as
             one: the orbits, the bodies by name, your port ringed, the
             passages as dashed legs, and rings at 3, 6, 12 and 24
             light-minutes about you; the passages are text under it, the
             chart is fetched again every minute (`r` at once), Esc closes.
  q quarry   (Alt+q) Your rigs on a mining site: their status on the left,
             the map in the middle — the drive view around a rig, then
             (`z`) the whole site and the body's ground chart — your own
             readings, the other rigs and the log on the right. `s` `d` `x`
             `m` open the box with `+tv/<n> scan`, `drive `, `sound` or
             `mine` for the rig you picked (`t` picks the next); nothing
             goes until you add `go` (and, for a drive, the target first)
             and press Enter. `l` shows another kind of ore, `r` asks
             again; the map follows your rigs while they move.
  m market   (Alt+m) The mind market: the listings at the counter you stand
             at on the left — code, name, form, class and price, and on a
             wide terminal the term and Grace in IC days and the flags — with
             your own open quotes and waiting purchases under the heading (a
             purchase whose listing is not on the page stays there, and `b`
             on it still completes or refunds it); your licenses on the
             right, one section at a time (`h` swaps
             your filed minds and the licenses you paid for). `b` buys the
             highlighted listing (quote, pay, complete or refund, the step
             set from where your purchase stands), `k` renews the highlighted
             license (request, pay or decline; the price stands in the form
             once the renewal service has made an offer) or, on a filed
             mind, its owner's license, which is free. `f` makes a working
             copy of an open license's mind in your library, `o` takes the
             number of an organization you buy or renew for, whose treasury
             then pays, `t` offers it to a player for
             a price (a filed mind's charter, or a license you paid for), `a`
             accepts an offer someone made you (leave the price empty to see
             their offers first), `l` lists a filed mind for sale and `x`
             withdraws one. `]` shows the next page of the focused pane and
             `[` the first, and `r` asks for both again. Each of those keys
             only opens a form or moves a page; nothing is sent until you
             press Enter inside the form, and Esc closes it. Once a request
             is sent, Esc only closes the window: the request still stands,
             and the other forms wait until its answer arrives. The status
             line shows the server's answer. You pay a quote or a renewal
             only while its price is on the screen. A renewal is handed to
             the renewal service. Its answer comes in the scene screen's
             scrollback, and `r` then brings the price.

The two tactical screens are always in the tab strip, and they are honest
when there is nothing to show: with no station and no unit of your own they
read `No tactical unit: take a station, or @unit/show #n if you control
one.` A damage report that reaches you about a unit you hold no station on
— staff damaging someone else's — still fills the journal and the
before/after table, with each line naming the unit it is about. Screen 9's
contacts pane is the table `+contacts` prints, when the server publishes it
(Enter on a row prefills `+contact <id>`); it also carries panes for things
no server publishes yet — a grid, weapons, comms — each saying what it is
waiting for. Those are the first panes to go when the window is too short
for them all, so a real pane never loses its place to an empty one. Color and condition marks
on both screens come from the ruleset's own judgment, never from the
client's reading of a word.

Above the input box, when your ruleset publishes vitals, a strip of gauges
shows your health track, pools and readouts; without one the prompt shows
as in line mode. Your own character's gauges come first, ahead of any unit
or vehicle you are also reading, and the strip is one row: when there are
more gauges than fit, the ones that did not fit are counted at the right
(`+4 more`) rather than dropped in silence — screen 5 shows them all. The
chrome drops out below 12 rows, so a short window always keeps the
scrollback and the box.

Password and hidden prompts (login, chargen) open the box on their own and
mask or hide your typing, just as in line mode. A line you were part-way
through typing is put aside rather than carried into the password field: it
comes back the next time you open the box on an empty line.

When the game asks you something — a confirmation, a pick from a few
options, a short line — an overlay opens over the screen. Pick an option, or
type the answer in the box for a free-text ask. Esc never answers: it sets the
question aside, also out of the box, where what you wrote of the answer is kept.
The question goes on waiting until its time is over, the status line says how
many wait, and Ctrl-L opens the one with the nearest deadline. Shift-X means "Do
not answer", and then the game takes its default. Where the answer is written, that
is Ctrl-X. A question that opens by itself takes no answer in its first half
second, so a key that you meant for the screen does not answer it. An answer that
is too long for the game stays in the box. While you write a line, or have
one unfinished, a new question opens nothing and takes no key: it prints a line
into the scrollback and waits for Ctrl-L. A notice (new mail, a page, an alert) prints
into the scrollback as `[category] text`, with the reply command in
parentheses; while the scene tail is off-screen the status line counts what
arrived (`! 3 new`, or a bell where the terminal draws one), and the count
clears once you scroll back to the tail.

## See also

  help getting-started, help mail, help channels, help intel, WHO
