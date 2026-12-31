# What a mind can call, and what it may spend

For authors: `help mindcraft` is how you write and save a mind, and this page is
what the source may use.

## What each class gives

A mind thinks on the clock of the class it flies at, which is the lower of its
own class and its core's. Each think has a budget of operations.

| Class | A think every | Operations | Contacts | With odds | Memory keys | `line_to` | Armed rules | Profiles |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| No core (the ROM) | 1 s | 400 | 8 | 0 | 16 | 1 | 1 | 1 |
| Class I | 1 s | 1,500 | 12 | 2 | 32 | 2 | 2 | 2 |
| Class II | 0.5 s | 3,000 | 16 | 4 | 64 | 4 | 4 | 3 |
| Class III | 0.25 s | 4,500 | 24 | 8 | 128 | 6 | 6 | 4 |

This is the table as shipped; a server may set its own. `@mind/check` and `MIND
TRACE` print what your mind really spent.

Every think pays 20 before its first line. Plain fields and station calls cost
nothing extra, and most reads cost 1 to 4. The dear calls are `best_hostile` (4,
and 3 for each contact), `line_to` (20) and the route finders, such as
`stand_off_cell` and `patrol_step` (30 each). `terrain_at` costs 4 and may be
called 16 times in a think.

## The calls

A mind does only what a pilot at its hull's stations can do. Its calls are:

  helm(mdeg), speed(cm a second), goto([x, y]) or goto("spot"),
  hold(), goto_off(), startup()
  lock(contact), emcon(true)
  fire(id, slot), arm(id, target, odds, faces, keep, min_m, max_m),
  disarm(id) or disarm(())
  trace("text")       a note you read with MIND TRACE

It cannot give an order, board, or leave the hull. Every number is a whole
number, and odds are per mille. A think keeps 8 trace lines of 120 characters.

A think may make 16 of these calls, traces aside. One more is a fault, and so is
an ID the hull or the view does not hold, or a value of the wrong kind. A think
that faults does nothing, and its memory stays as it was. 3 faults in a row drop
the hull to the ROM (`help minds`). On a hull with no guns the fire calls are
refused, and that is not a fault.

`stock::think` flies Standard Doctrine whole. Its parts are there for a mind of
your own: `stock::rules`, `stock::fire_discipline`, `stock::best_hostile`,
`stock::hold_band`, `stock::steer_to` and `stock::hunt`. What they cost comes out
of your think. `stock::think` and `stock::hunt` take your memory and hand it
back, as in `this = stock::think(view, card, this);`.

`card.get("name")` reads a field of your card, and answers `()` for a name the
card does not have. The short form, such as `card.min_odds_permille`, works only
on a card that still has all 24 of Standard's fields.

Aboard a ship, `helm()` takes a direction up or down as well as a bearing.
`course(bearing, elevation)`, in thousandths of a degree, gives the number to
pass it, and `course_of(dx, dy, dz)` gives the number for a direction in the
encounter's frame. A plain bearing is a level burn.

## Memory

What your mind puts in `this` is kept for its next think, until the sortie ends.
A key is 1 to 24 plain characters. A value is a whole number, true or false, a
word of at most 32 characters, or a list of at most 32 whole numbers.

## Rules that need a thinking mind

`@mind/rule` takes the conditions in `help cockpit`, except a contact by its
name, and three more:

  hit within 5s       your hull was hit in the last 5 seconds; 300 at most
  hostiles >= 2       your view holds this many live hostiles; 24 at most
  order = advance     the order it is under: hold, advance, engage,
                      withdraw, screen, support or none

A profile holds as many rules as the class it flies at allows, and a rule for
ALL takes one of those for each gun the hull carries. A rule with one of these
three conditions works only while the mind samples it, so a mind of your own
must call `stock::rules()` or `stock::think` in every think.

See also: `help mindcraft`, `help minds`, `help proving`.
