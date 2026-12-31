# Repairs, parts and scrap: +bay

```text
+bay <hull>
+bay/order <hull>=<work>
+bay/cancel <hull>
+bay/fit <hull>=<slot> <part>
+bay/strip <hull>=<part>
+bay/scrap <hull>
+bay/return <hull>
+bay/berth <hull>
+bay/stow <hull>[=<carrier>]
```

`+bay <hull>` shows a hull's damage, what each piece of work costs and where it
can be done. `+bay/order` orders it: `all`, a kind of work (`armor`, `rebuild`,
`mend`, `unjam`, `replace`, `rearm`), a section or part, or one job by both
(`unjam:cannon`), and several with commas between them. The fee goes into escrow and
the hull is held until the work is done; `+bay/cancel` calls it off and gives the
fee back. At a port, `+bay/berth` takes a hull out of your docked carrier's bay onto
the workshop floor, and `+bay/stow` puts it back.

## Where, and who may

A port's workshop does everything. A carrier's vehicle bay patches armor, mends,
unjams and rearms, and takes 2 times as long. A destroyed section, or a missing
part from the stores, needs a workshop.

Docked at a port with a workshop, you pay its labor, and the catalog price of any
part from its stores. The stores supply only that part, and a ship's space munitions
(her rounds and decoy canisters) that her hold lacks. The stores at Stickney
Yards have those munitions, and the ones at Ceres Freeport have none. The rounds,
structural alloys and crated fittings the work uses come from your carrier's hold at a
port too, so buy them first. Anywhere else the bay works for no fee, and waits while a
field is open on her site. In a workshop, or away from port, `+bay/fit` fits a part
you carry in the hold.

The title holder may order anything. Somebody with a `maintain_refit` grant (`help
unit-grants`) may order all but a scrap, and a lessee may only repair and rearm.

## Taking a hull apart

`+bay/strip <hull>=<part>` takes a part off a hull berthed in a workshop and puts it
in her carrier's hold, which must have room for it. You may then fit it to another
hull or sell it (`help exchange`, *Used parts*).

`+bay/scrap <hull>` breaks a berthed hull up, for good, and only for her title
holder. It pays far less than she is worth: for the structure, at most a fifth of her
price less her parts; for each part, 75% of its reference price if sound and 40% if
damaged or jammed, less the labor of taking it off. Metal is paid by the whole
tonne, so a small hull may pay for her parts alone; what is under a tonne stays with
the workshop.

A repair opens a bale of alloys and fittings from the hold. `+bay/return <hull>`
sells back what is unused at full reference price, also by the whole tonne.

A hull up for sale is neither stripped, fitted nor scrapped. A ship with a mind sealed
aboard gets no work at all until it is unsealed (`help ships`).

See also: `help works`, `help exchange`, `help field`, `help space`.
