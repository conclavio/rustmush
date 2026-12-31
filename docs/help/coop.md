# The Co-op's First Captain program

The Belt Carriers' Cooperative stakes new captains. Sign with it and you fly a
Co-op Dray on a working charter, with working cash to fill the first hold; the
Co-op takes a share of your trading margin until you buy the hull out. `+coop`
reads the terms and how many Drays are free, from anywhere.

## The terms

`+coop` shows them as they stand on this world:

  the stake       the working cash the Co-op puts in your account
  the share       the part of your trading margin over the Co-op's reference
                  prices that goes to the Co-op on every sale: a quarter, or
                  more while a holder of the Kirkwood approach sets it so;
                  fixed on your papers when you sign
  the buyout      the price at which the hull becomes yours, fixed on your
                  papers when you sign
  one at a time   one charter per account at a time: no other character on
                  your account can enroll while it stands
  one stake       the stake is paid only once per account: a second
                  charter comes with no second stake

## Signing

`+coop/enroll <name>` at the Registry & Co-op desk in Ceres Freeport (`registry`
from Arrivals). In one act Ceres Clearing opens a credit account in your name,
the Co-op charters you its next free Dray under the name you give it (its
registry mark stays), stakes you, and opens the ship's hold in your name. A name
is 1 to 32 letters, digits, spaces, hyphens, apostrophes or full stops, starting
with a letter, and no two Drays share one.

`+coop/enrol`, the British spelling, still works as an alias of `+coop/enroll`.

While the program is still being set up on a world, the desk answers that the
Co-op is not enrolling yet; try again later.

## The charter

The ship stays the Co-op's while you hold the charter. You fly it, load it, sell
from it and file its sailing plan; nobody else can board it on your charter.
`+coop/statement` shows your charter's terms, its sales so far, the Co-op's
share of them, and your cash against the buyout.

A charter ends in one of four ways: you buy the hull out, you hand it back, you
go a real week without a departure and the Co-op takes it back, or staff revoke
it. If you handed her back or the Co-op took her back, you can charter again (see
"Chartering again" below). A buyout or a staff revocation is final: the Co-op
does not charter you again.

## Buying the hull out

`+coop/buyout` at the Registry & Co-op desk, with your Dray docked at Ceres
Freeport. The price is the buyout on your papers, fixed when you signed; you need
that much available in your account. Nothing may be in motion: no clearance
filed, no step of your sailing plan at the counter, and no goods still moving in
or out of the hold. The Registry holds the price against the transfer and closes
the Co-op's charter; the title passes to you at the next settlement, a few moments
later, and the Registry tells you when it does. Until then a step of your sailing
plan that comes due waits, and runs once the title is yours.

From then on the Dray is yours. You fly her on your own title, and the Co-op's
share stops: your sales pay the Co-op nothing. `+coop` and `+ship` say so. You can
still refit her at the yard and lease Occator's rigs on your title, with the same
license, fee and deposit requirements. Return any rigs before the buyout, then
lease again once title has passed.

## The yard's refit

`+coop/refit prospector` at the Registry & Co-op desk, with your Dray docked at
Ceres Freeport, on your charter or your own title, her hold empty but for her
tank and stores, and nothing filed or at the counter: the Co-op's yard refits
her as a Dray-P. She keeps her name, her mark, her ownership and any charter;
she gains a two-rig vehicle bay aft of the hold, and her hold drops to 86 t and
103.2 m³, which takes bulk and ore. Reaction mass in her tank and provisions in
her stores locker stay aboard through the refit. `+coop/refit standard` seals
the bay and gives her back her 100 t and 120 m³, once the bay is empty.
`help ships` says what the bay is for.

## Handing the hull back

`+coop/release` at the desk, with your Dray docked at Ceres Freeport and her cargo
hold empty, and nothing filed or at the counter. You hand her papers back and the
charter ends. The stake stays yours. The reaction mass and stores aboard stay with
her, and anyone aboard is seen ashore to the berth gallery. A Dray-P goes back
with an empty bay: return any rig to Occator first. The buyout waits for an empty
bay too. If the Co-op takes a Dray-P back (a week without a departure, or staff),
Occator takes its rigs back first. A rig within its paid term returns your deposit,
less the repair of any damage and the cost of fetching a rig left on a site. For a
wreck, or a rig past repair or past its term, Occator keeps it all. What the deposit
does not cover is a debt (`+debts`).

## A week without a departure

A charter is for working the lane. If your Dray goes a week of real time (seven
real days: 168 IC days at the live clock's 24 IC hours to the real hour) without a
departure, the Co-op takes her back: when she is docked at Ceres Freeport with an
empty cargo hold, her charter ends, anyone aboard is seen ashore, and her
reaction mass and stores stay with her. If she is anywhere else, or still carries
cargo, the Co-op stops her sailing plan instead, and it stays stopped until you
restart it with `+ship/order resume`; she is taken back once she lies docked at
Ceres with an empty cargo hold while the week is still unbroken. Any departure,
by hand or from your plan, resets the week. The stake stays yours, and you are
told the next time you are on watch, with the way to charter again.

## Chartering again

Once the Co-op has your Dray back, whether you handed her back or a week without
a departure ended her charter, `+coop/enroll <name>` at the Registry & Co-op desk
charters you its next free Dray, as the first time did, on the terms as they
stand that day. There is no second stake: the Co-op stakes a captain only once,
and your credit account is the one you already have. While your last Dray is
still on her way back (not yet docked at Ceres with an empty cargo hold), the
desk asks you to wait until she is back in the pool. `+coop` says when you can
charter again.

## The Registry's prospecting license

To work ore at the Freeport Registry's mining sites you need its prospecting
license. `+license` (or `+license/show`) reads yours, from anywhere: in force
until when, or in its grace, or lapsed.

`+license/buy` says what a license would cost and how long it would run, and
buys nothing; `+license/buy go` buys exactly that, from anywhere: 2500.00cr for
168 IC days, then 28 IC days' grace, paid to the Registry as a public contract. The
license holds through its grace; bought while it still stands, in force or in
grace, the new term runs on from the day the old one ends, and bought after it
has lapsed, it runs from today. One license an account: no other character on
your account can hold one beside it. Occator leases its rigs only to a licensed
prospector (`help ships`).

## What the share is, and is not

The share is taken from **margin**, not from profit: for each sale, the price
you got over the Co-op's reference price for that good, times the tonnes. Sell
at or under the reference price and the Co-op takes nothing. Your fuel, your
stores and your buying costs are yours alone; the share does not come off them.
The share is taken inside the sale: the sale line names it, and you receive the
rest when the goods are in. Ore you mine is cargo like any other once it is in the
hold, and pays its share when it sells. The reference is fixed for metal ore
(35.00cr) and ice ore (17.50cr), which no port sells. For carbon ore and strategic
ore it is Freeport Works' asking price at Ceres, so the share on them is small or
nothing (`help trade`).

See also: `help trade`, `help ships`, `help ports`, `help mining`.
