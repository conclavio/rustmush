# Personal mind licenses

`help mind-licenses` says how long a license runs, what a rating tests, and what a fork
and a royalty come to.

## Filing a mind

- `@mind/rate <name>@<rev>` asks the Registry to rate a saved revision. Rating
  takes a while; the Registry tells you when it is finished.
- `@mind/file <name>@<rev>[=<charter name>]` files a rated revision. The first time,
  it reserves the charter; type it again once that is confirmed. Filing costs the
  filing fee and gives you the charter and a free owner's license. The charter name
  defaults to the mind's name.
- `@mind/update <filed> <name>@<rev>` files a newer rated revision on the line of
  a filed mind you own.
- `@mind/withdraw <filed>` stops new sales of a filed revision, for good. Licenses
  already sold work to the end of their Grace and cannot be renewed.
- `@mind/attest <filed>` renews your owner's license once its term has ended. Add
  `org=<org>` to renew a House's license for an organization you act for.
- `@mind/claim #<hull> [#<hull>...] <text>` files a claim with the Registry: you hold a mind's
  charter and believe the hulls you name, which your own sensors saw in the field, run your mind.
  The Registry may inspect them; your claim confirms nothing, and the reply is only that it is filed.
- `@mind/fork <license>=<name>` makes a working copy of a mind you hold an Open license
  for. `@mind/localcopy` still copies your own drafts.

## Listing and buying

- `@mind/publish <filed> form=sealed|open|open-resale [royalty=<per mille>] [transfer=no]`
  lists a filed mind you own at the counter where you stand. Sealed buyers never see
  the source; open buyers may fork it; open-resale buyers may also list their forks.
  `royalty` is what forks of it pay you; `transfer=no` makes the licenses it sells
  non-transferable. The market sets the price, seats and term.
- `+minds` lists the minds for sale at this counter; `+minds <code>` shows one listing's
  full terms, and `+minds/next <code>` the listings after it.
- `+minds/buy <code>` asks for a quote. `+minds/buy/pay <code>` pays it into escrow, and
  `+minds/buy/complete <code>` takes the license. If the purchase cannot complete,
  `+minds/buy/refund <code>` returns the money.
- `@mind/source filed:<license> 1-200` reads the source of a mind you hold an Open or
  Open-resale license to, 200 lines at most at a time.
- `+minds/holdings` lists your filed minds and licenses, their terms and Grace, and any
  purchase waiting to complete.

Acting for an organization: a character granted `roll.holder.org` by an organization
(`@org/grant <char>=<org> roll.holder.org`) may add `org=<org>` to `+minds/buy` and its
`/pay`, `/complete` and `/refund` steps, to `+minds/renew` and its steps, and to
`+minds/holdings`. The organization then holds the license, its treasury pays, and
`+minds/holdings org=<org>` lists what it holds. A House's curator granted on the House's
scope (`scope=<scope>`) may add `org=<org>` to `@mind/attest` to renew the House's filed
mind. Without the grant every such form answers that you do not act for that organization.
A purchase between an organization and a character of the same account as the seller is
refused like any sale between one account's characters.

Purchases, resales and transfers between two characters of one account are refused.
Money held for a purchase stays in escrow until it completes or is refunded; a request
whose result you have not seen is not a refusal, so check `+minds/holdings` before
trying again.

## Renewing and trading

- `+minds/renew <license>` shows a paid license's renewal, or asks for a renewal offer once
  its term has ended. Pay the offer with `+minds/renew/pay <license>` or turn it down with
  `+minds/renew/decline <license>`; a paid renewal completes on its own. House Pins renew
  the same way.
- `+minds/resell <license>=<player> price=<credits>` offers a paid license to one player.
  They see the offer with `+minds/resell/accept <license>` and accept it by repeating the
  price: `+minds/resell/accept <license> price=<credits>`. A license sold from a
  `transfer=no` listing cannot be resold.
- `+minds/charter <filed>=<player> price=<credits>` offers a filed mind's charter, and with
  it the owner's license and the proceeds of future sales, to one player. They accept with
  `+minds/charter/accept <filed> price=<credits>`; the transfer settles once no sortie under
  the charter is out.

Registry operators can recall a filed revision or revoke a license term. A recalled
revision flies no new sortie, and a revoked term ends early; sorties already out finish.

The raw actions stay available: `+actions` lists what you can do, and
`+act <action> with <JSON object>` sends one.

On the named launch, `@mind/launch` prints the player market's current prices, terms and offer
windows; they are the deployment's and may change between worlds. Registry recall and revocation
(`roll-registry-recall`, `roll-registry-revocation`) are offered only to the Registry operators the
deployment names, once staff grant them those capabilities.
