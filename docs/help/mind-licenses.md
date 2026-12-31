# Mind licenses: terms, ratings and forks

The commands are in `help personal-minds`, and a House's own counter is in `help
house-minds`. This page is the rules behind them. Days are IC days.

## How long a license runs

A license runs for its term and then for its Grace, and works the same through
both. After the Grace it has lapsed: its mind flies no new sortie until you renew
it, and you can still renew it then. A personal license, the owner's and a sold
one alike, runs 90 days with 28 of Grace, and so does a paid House license.
`+minds/holdings` shows the days left.

A paid license can be renewed once its term has ended. It cannot be renewed if
the Registry recalled the mind, if its author withdrew it, or if you now own its
charter.

An owner's license renews for free with `@mind/attest`, once its term has ended
and not before. Renewing it closes your open listings of that mind, so list it
again. While it is lapsed nobody can buy the mind, but people who already bought
it keep theirs.

Only the character who first filed a mind can withdraw it, and only while they
still hold its charter.

## What a rating tests

A rating flies each profile and preset of your mind against Standard Doctrine in
Duel, Muster and Hold: on a line tank for Classes I and II, and on a heavy for
Class III. It starts at the class you declared. If a think goes over that class's
budget, it tries the next class up. The first class that passes is the mind's
certified class, and the mind needs a core of that class to fly. You do not have
to win to be certified. `SIM MIND /filed` lists your filed minds with their class.

## Forks and royalties

A fork stands on your license to its parent. You cannot fly it as a draft: rate
it, file it, and fly it on the license you get. That license never outlasts your
license to the parent. If yours lapses, you cannot fly, sell or renew the fork
until you hold one again, but people who bought the fork keep theirs. A character
can make 64 forks in all, removed ones included.

A royalty is 0 to 300 per mille of the price, and 0 on a sealed listing. When a
fork sells, each mind it came from is paid its royalty before you are. A fork can
stand at most 3 forks from the first mind, and those royalties together cannot
pass 30% of the price. `+minds <code>` prints the whole split.

## When a House buys

Where a server lets the Houses buy, a House looks once an IC month at the minds
listed at the counter, within a budget. It buys the one with the best share of
rated trial wins for its price, and skips a mind that won none. It holds only so
many licenses of one charter, by the number of hulls it owns.

## The three House minds

Each House sells one mind with two profiles. All three need a Class II core or
better, and all are sold sealed.

- **Meridiani Field Series** (Field, Reserve). With no order it goes to the
  match's objective, and stands and fights the nearest hostile it can reach. It
  does not chase.
- **Coprates Drill** (Drill, Guard). It fires only when it has stopped. With no
  order it marches to the objective, and halts to fire when a hostile comes inside
  its drill range. It does not fire on an ADVANCE.
- **Safe Conduct** (Escort, Transit). It does nothing without an order. Escort
  keeps near the unit a SUPPORT order names and fires on hostiles close by.
  Transit drives an ADVANCE, stops while a hostile is near, and never fires.

See also: `help personal-minds`, `help house-minds`, `help minds`, `help law`.
