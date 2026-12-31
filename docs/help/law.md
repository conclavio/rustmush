# The law: ports, customs and the Registry

A port's law is the law of the polity that holds it. `+territory` shows who holds
what, `+record` shows what stands against you and what lifts it, and `+debts`
lists what you owe.

## Restricted goods

The polity that holds a region de facto sets its duties, its restricted goods and
its fines. At Ceres the Freeport restricts strategic ore. The boards there trade
it only with a person who holds a prospecting license, in force or in its grace
(`+license`), and a live claim on a strategic rock in an orbital cluster
(`+mine/stake`, `help space`). An organization holds no license, so it cannot
trade it on the board.

Having it in your docked hold there without those papers is an offense too. The
port may look through a docked hold, and the fine is 500 cr a tonne, at least
1,000 cr. The ore stays yours. The customs picket at Kirkwood asks for the same
papers (`help space`).

## Private sales

A private offer of a restricted good goes through, but a party without the papers
commits an offense if it comes to light. Each party gets a receipt (`+law`). For
one IC day after the sale either of them may go to that port and report the other,
if the other lacked the papers: `+law/report <sale> go`. A buyer who reports hands
over the goods. When the fine is collected the one who reported is paid 20% of it,
and a buyer gets the price back as well, never more than the fine in all. The
other party is not told who reported.

## Who answers, and where

An offense counts once it is proven: by the port's own look through a hold, by the
customs picket, by a party to a private sale, or at the Registry on a witness's
record. It binds only at ports held by the polity that proved it, so a pilot
wanted at Ceres is clean at Stickney.

The ship's pilot answers for it, on charter too. For a ship an organization owns,
the organization answers, but not for strategic ore at the Kirkwood picket: there
the pilot flying her does. The picket reads that pilot's papers and takes the fine
from their own account, and a run costs them the standing. If that account cannot
cover the fine, the picket takes all of the unlicensed ore instead (`help space`).
The transit duty is still the organization's. Passengers and hired crew never
answer. Any other fine your account cannot cover is a debt with 28 IC days of grace.
Past that, your ship may not leave that polity's ports until you pay it with
`+debts/pay <id>`. She can always lift from a mining site's pad.

## What it costs besides money

Some offenses cost standing with that polity as well: 5 points for a private sale
that is reported, 5 for a hold fine you do not pay on the spot, and 10 for running
the picket. Standing does not come back with time or when you pay; lawful work
earns it. At -10 or lower, or while a fine stands unpaid, that polity's boards
refuse your trade in restricted goods, and under the Freeport no character on your
account can buy or renew a prospecting license.

An organization's unpaid fine counts against everybody who may take its ships out as
if it were their own, until the organization pays it.

## Duties, and goods that were taken

While the Republic holds the Kirkwood approach, its customs office takes a transit
duty from every laden ship that passes the depot: 2% of the cargo's catalog value,
at least 50 cr. Reaction mass, provisions and an empty hold pay nothing, and the
direct lane does not pass the depot. The terms are fixed when you file the
passage; `+ship/plan` and the haul rows on the job board show the duty before you
do. Lawful cargo is never taken for it: what your account cannot cover is a debt
with 28 IC days of grace. Past that it counts as an unpaid fine: the ship is held at
the Republic's ports, Stickney for one, until it is paid. No other holder charges
this duty.

The Freeport takes no import duty at Isidis. If the Republic comes to hold it, a
sale there of ore, water ice or reaction mass pays 5% of the goods' catalog value
out of the seller's money, and the sale line names it.

Goods taken by customs, or handed over with a report, go on sale on the board of
the authority that took them, at 75% of their catalog price.

## The Registry and your core

The law asks for a governed, certified core. The Registry may inspect a hull. If
the inspection finds an ungoverned core, the Registry may fine whoever held the
hull's title at that moment, up to 1,000 cr. Selling the hull afterward does not
move the fine, and a holder who cannot pay owes it.

The Registry may also seize a core that breaks this law, on the hull's latest
inspection and within 3 IC days of it. A seized core stays in the hull, but no
mind can fly on it. After 3 more IC days the Registry may take its title for good.

For the same finding it may bar the holder from mind licenses for 90 IC days.
Until then they can buy, fly, sell and resell none. The terms they hold keep
running.

See also: `help ports`, `help space`, `help hardware`, `help coop`, `help faction`.
