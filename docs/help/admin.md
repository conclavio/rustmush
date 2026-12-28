# Admin

Staff tooling. Everything here is role- or power-gated; mortals get
"Permission denied." (or, for @stats, the short form).

People:

  @boot <player>[=<message>]
                    Disconnect all of a player's connections at once.
                    They see "You have been booted by <you>" plus your
                    message before the line drops. Needs the BOOT power
                    (Wizards implicitly). You cannot boot up-rank.
  @wall <message>   Broadcast "Announcement from <you>: <message>" to
                    every connected player. Wizard.
  @siteban <ip>[=<duration> <reason>]
                    Ban an IP from connecting; persisted across
                    restarts. Durations like 30m, 12h, 7d, or seconds;
                    no duration means permanent. @siteban/clear <ip>
                    lifts a persisted siteban; @siteban/lift <ip> pardons
                    prior password failures (IPv6 /64 by default), leaving
                    sitebans intact. Bare @siteban lists sitebans. Wizard.

Introspection:

  @ps               Scheduler inspection: pending @wait entries (who,
                    seconds remaining, command preview), module ticks
                    with cadence and next fire, totals. Wizard.
  @stats            Full server report for Wizards: uptime, object
                    counts by kind, connected players, world-loop lag
                    (last/max), store health (read-only mode, age of the
                    last write), db size. Mortals see the classic
                    "The universe contains N objects."
  WHO               Staff additionally see player locations.
  examine <object>  Controllers (and EXAMINE_ALL holders) see
                    everything: attributes, locks, flags, powers.

The economy's two censuses (staff):

  @econ/census [<days>]
                    The money census, in minor units. One row per IC
                    day: each System account that minted (a source)
                    or took money in (a sink, such as a levy or a
                    fee), and the holdings at the day's close by
                    category: lane institutions, Houses, other
                    organizations, players and everything else. Shows
                    the last <days> rows (1 to 28, default 7), the day
                    still open, and the window's totals: each faucet's
                    net mint. A row closes at the first economy sweep
                    of the next IC day; its drift is 0 unless the scan
                    hit its bound. SIM_ADMIN or Royalty.
  @industry/census [<good>]
                    The matter census, in kilograms, on one line: what
                    the deposits and the stock clerk made, what pools,
                    lots and bales hold, and what work, mills, builds,
                    repairs, burns (burned), rearms (loaded) and
                    consumers (consumed) used up. It counts the chain's
                    goods, and also volatiles, ice ore, propellant,
                    provisions and munitions. Its balance stays the same
                    over any window in which nothing else makes or
                    destroys matter. With a good, it also lists where
                    each lot of that good is.

The game's clock (SIM_ADMIN or Royalty):

  @tacsim/time skip=<span> [go]
                    Let the clock run ahead, one IC hour a second, and
                    then go on at its usual rate. The span is waiting
                    time to save (90m, 6h, 2d) or game time (12 ic
                    hours, 6 ic days), at most 30 IC days. Without "go"
                    it only tells you what would happen: how long it
                    takes, who is on, what comes due, and what runs out
                    for players. Everybody who is on hears it begin and
                    end. Players who are away lose that time too, so
                    keep it for tests. It does not begin while a player
                    is in a field, an encounter in space or a match, or
                    while an escort is under way, and it ends when one
                    of these begins.
  @tacsim/time skip=stop
                    End the skip where the clock is.
  @tacsim/time show The clock's rate, and a skip or a freeze under way.
                    help @tacsim has the rest.

Server lifecycle:

  @dump             Trigger a background database snapshot (BGSAVE),
                    ordered behind pending writes; confirmation is
                    ack-gated on the store. Wizard.
  @shutdown         Graceful stop: announce, stop the world, drain all
                    pending writes, snapshot, exit. Wizard.

Hot restart (split deployment): on a server that runs the forked
gateway/server split, a deploy restarts the GAME server WITHOUT dropping
your connection. You will see "GAME: The server is restarting; hold on"
then "GAME: Reconnected" and a fresh look at your current room — you are
not disconnected and do not log in again. During the brief gap commands
are refused with that notice rather than lost. What DOESN'T survive the
restart (re-do it afterward): an unsubmitted +chargen wizard or mail
compose you were mid-typing, any pending @wait timers, an LLM action
(@gen / NPC reply) that was still generating, and any ACTIVE SCENE plus its
live per-scene ruleset state (e.g. combat heat) — re-open the scene after
reconnect. Everything you had already saved — rooms, your sheet, sent mail,
jobs — is intact. Operators: see docs/ops.md "Hot-restart (split) deployment".

The simulator's black box (SIM_ADMIN or Royalty):

  @arena/report [match] [chunk]
                    Read a match's tape itself: sixteen chunks a request
                    from the chunk named (0 by default), one line an event
                    in arena time, with object numbers, contact ids and
                    the draws; the position summaries are left out. The
                    header carries the outcome, the seed, the tape's
                    digest and chunk count, and every unit with its pilot.
                    Bare, the newest match the center remembers; a running
                    match, a crashed one and one older than the last
                    twenty are read too. A page shows at most 200 lines
                    ("... and N more of this page." past them), and its
                    "Next: @arena/report 12 16" pages on from the chunk
                    the page was cut short in, so following it skips
                    nothing. A pilot's own debrief is SIM REPORT (help
                    simulator), which never carries any of this.
  @arena/tempo <match>=<period_ms>|off
                    Floor the wake interval of a running match, in steps
                    of 500 ms up to 10 s: the arena wakes once per period
                    of wall time and moves at most max_catch_up_steps
                    periods of its own tempo per wake, which is slow
                    motion when the floor is longer than that. Pilots'
                    orders wait for the next wake. Never a pause, not
                    hashed, recorded on the tape (tempo_floor). "=off"
                    lifts it; "@arena/tempo 12" reads it, and
                    @arena/status shows "tempo floor: 5000 ms" while one
                    stands. Nobody but you is told.
  @arena/place <unit>=<x>,<y>
                    Put a unit of a running match on an arena cell, as
                    the unit's own seat. The world refuses at once, and
                    never on the tape, a match that is not running
                    ("Match 12 is stopping.") and a cell off the window
                    or on impassable ground. The arena, at its next
                    pulse, refuses an occupied cell or a round in flight
                    to or from the unit, and every place it receives is
                    on the tape: placed, or place_refused with the
                    reason (stopped when an abort or another stop ended
                    the match in that pulse). Only a place in the very
                    pulse a kill or the time limit ends the match leaves
                    no line. A wreck and a linkdead pilot's tank are
                    placed like any other. Its pilot is told nothing,
                    and every other pilot's sensors simply find it where
                    it now is.
  @arena/watch <match>|off
                    Watch a running match: its whole field reaches your
                    panel on arena.observer at most once an arena second
                    - every tank by callsign, cell, heading and object
                    number, whether it is powered, held, a wreck or the
                    machine's, and how many rounds are in flight - and
                    screen 0 of the TUI and the web draws it live; the
                    line client prints none of it. For a staffer with no
                    center slot and no seat ("You are flying, or about
                    to; EXIT and leave your slot before you watch." -
                    any character of a flying account, and a pilot who
                    has EXITed and kept the slot, too); at most eight a
                    match. "off" stops it, and so do a disconnect, the
                    end of the match and losing the power; bare says
                    what you watch. While you watch, SIM REPLAY answers
                    "You are watching match 12; @arena/watch off first."
                    No pilot is ever sent any of it.
  @mind/live <unit>[=<preset> | =<slider> <value>]
                    The stock card of a unit flown by a mind: a match's
                    unseated tanks are, and so is a seat its pilot dropped
                    past the grace (the mind sealed on the hull at check-out
                    takes it). Bare, it reads the card
                    back: "Mind card on #305 (Tank): Sniper (on the tape at
                    65000 ms)" - or "Line (as checked out)" before any
                    change, "(sent at 64000 ms, not yet on the
                    tape)" just after a change, or "not read since the
                    resume" after a restart, when the tape's last
                    mind_card line names it and a preset resets it - then
                    five lines: posture, fire discipline, targeting,
                    survival and search. On an armed hull a sixth line,
                    under the fire discipline, gives the min_odds a mount
                    under half its magazine fires at, and says the reserve
                    only answers fire and covers a withdrawal. A slider the
                    stock mind does not read yet is marked [M2]; on a tank
                    with nothing to fire, the fire discipline line says it
                    has no station for it. "=Sniper" gives it one of the
                    six presets: Line (today's machine), Sentry, Sniper,
                    Skirmisher, Hunter and Rearguard. "=min_odds 60" sets
                    one slider in its own units (band_pct 85,
                    fight_home_pct 17.5, prefer exposed); a value out of range or off its step is
                    refused with the range named and never clamped
                    ("@mind/live: band_pct is 30 to 100 in steps of 5 (it
                    is 72)."), and min_odds is never under the match's own
                    Compact floor - the floor the match started with, not
                    a reloaded config. The arena takes a change at its next
                    pulse and records the whole card on the tape
                    (mind_card, or mind_card_refused); the read-back
                    follows the tape, a chunk behind. Refused for a tank a
                    pilot flies ("@mind/live: #305 is not flown by a
                    mind."). No pilot is told while the match runs; the
                    tank's own pilot reads the card's name in the "Your
                    mind" block of their SIM REPORT (help minds).

Powers: BOOT, EXAMINE_ALL, TEL_ANYWHERE, TEL_ANYTHING, CHOWN_ANY,
COMSYS_ADMIN, BUILDER_LLM, SEE_HIDDEN, FACTION_ADMIN, SIM_ADMIN. Wizards
hold every power implicitly. (There is no in-game command to grant a power
to a non-staff object yet.)

Privileges are the opposite of powers in one way: NO rank implies one — not
Wizards, not God. A privilege exists only as an explicit grant, and the
grant, the revocation, every permitted use and every refused attempt are
recorded in a durable audit that never records what was seen.

  @privilege/grant <player>=<privilege>=<reason>
                    Grant a privilege (Wizards). The reason is required.
  @privilege/revoke <player>=<privilege>=<reason>
  @privilege/list [<player>]
                    Every holder, or one player's privileges.
  @privilege/audit [<player>]
                    The recent audit, newest first; with a player, only the
                    entries where they acted or were the subject.
  @privilege/archive [<page>]
                    Older audit history, a page at a time (0 = newest).

Privileges: DISCORD_IDENTITY — read a player's linked Discord identity with
@discord/show (see "help discord").

If the store goes down the game enters read-only mode automatically:
mutating commands pause with an alert to Wizards, and lift on recovery.
