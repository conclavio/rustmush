# Governed cores and fitting

A configured hardware works sells certified cores and fits them to the governed
line tank, the prospector rig and the Dray. Ask for the site's supplier and fitting shop. These offers appear
only at an explicitly enabled works with real stock, accounts and permissions.
Use `+actions` to see the offers available to your character.

| Core | Finished price | Supplier die | Integration | Integration time | Fitting time |
| --- | ---: | ---: | ---: | ---: | ---: |
| Class I | 3,000 cr | 2,700 cr | 300 cr | 24 IC hours | 1 IC hour |
| Class II | 8,000 cr | 7,200 cr | 800 cr | 48 IC hours | 2 IC hours |
| Class III | 25,000 cr | 22,500 cr | 2,500 cr | 96 IC hours | 4 IC hours |

Fitting costs another 100 cr for every class. Class III also requires the buyer's
end-user registration with the Registry (below); having the money or being staff
does not supply it.
The named importer may issue at most 64 Class I, 16 Class II and 4 Class III dies
per IC civil month, shared by its two configured stock agents.

## What a core does

A core sets how often a mind thinks, how much it can do in one think, how many
contacts it sees, and how many armed rules and profiles the hull holds. `help
mindcraft-reference` has the figures for each class. A mind thinks at the lower
of its own class and the core's, so a bigger core does nothing for a mind of a
lower class; Standard Doctrine is Class I on any core. The armed rules are the
hull's, and yours to use while you fly. No core gives orders to another unit.

What the law asks of a core, and what the Registry may do about one, is in
`help law`.

## The Class III end-user registration

No works builds a Class III core for, or hands one to, a character the Registry
does not list as a Class III end user. Where the mind launch is open, you register
yourself, from anywhere:

```text
+enduser
+enduser/apply
+enduser/apply go
```

`+enduser` (or `+enduser/show`) reads where you stand. `+enduser/apply` says what a
registration costs and writes nothing; `+enduser/apply go` pays the Registry
2500.00cr from your own credit account and lists you, in one step. You register
once: it does not lapse, and it cannot be sold or handed to another character. The
Registry may suspend a registration; `+enduser` then says so, and staff can tell you
why.

## The fitting shop's counter: +core

```text
+core
+core/buy <I|II|III> [go]
+core/fit <core>=<hull> [go]
+core/sell <core>[=go]
+core/offer #<core or ship>=<player> price=<n>
+core/offer #<core or ship>=withdraw
+core/offers
+core/accept #<core or ship>
```

The counter does the shop's half of every step below for you, and submits your own steps
when you have said go to the price. `+core/buy II` says what a Class II core costs and how
long the shop works on it; `+core/buy II go` orders it. The shop draws a certified die, your
payment goes in, the hours run, and the core is delivered into your hands, titled to you.
The price is paid from your free credit: money held on your account does not count. You may
order from anywhere. Class III needs your end-user registration (above).

`+core/fit <core>=<hull>` fits a governed core you hold, new or one a fitting displaced
earlier, to a hull titled to you: a Dray or a prospector rig. Sign it where the shop stands,
with the hull there: on the berth gallery the shop stands at, with your ship docked there.
The fee is paid at the counter, the fitting's hours run, and the core goes in. A core it
displaces comes back to your hands. A Co-op charter is the Co-op's hull: `+coop/buyout`
makes her yours first. A ship with a mind sealed aboard is held as she is; `+ship/mind off`
first. `+core` reads where the shop stands, the cores in your hands and what the counter is
doing for you. The Co-op's yard does not re-dress a cored Dray as a Dray-P.

`+core/sell <core>` quotes what the shop pays for a governed core in your hands, one a
fitting displaced or one never fitted: a share of its catalog price. `+core/sell <core>=go`
sells it. The shop pays your own credit account and takes the core and its title. Say it
where the shop stands, as you sign a fitting. A fitted core, a destroyed core and a core you
do not hold are not bought, and the shop buys only while its till can pay.

`+core/offer #<core>=<player> price=<n>` offers a governed core in your hands to one
player, by its object number, for 28 IC days. Name your ship instead (`#<ship>`) to offer
her with the core fitted in her: both titles and her hold pass together. This is the
only way a cored hull is sold; `+market/post` will not list her. The price is in
centicredits; the venue takes 3% and the Registry 1%. `+core/offer #<core>=withdraw`
withdraws your offer, and `+core/offers` lists the offers to and from you. The buyer
reads an offer made to them with `+core/accept #<core>`. That prints the command which buys
it on those terms, paying from their own credit account as the core and its title pass to
them. If you offer it again on other terms before they send that command, nothing is paid.
A core in your hands passes only where you and the buyer stand together, in one room or
in rooms of one venue; a cored ship's titles pass where she lies.

The steps the counter takes are the offers below, which `+act` also reaches.

## Buying a core

The supplier selects a real certified die and names its buyer. A supplier offer
uses this form; replace the example buyer and lot with the actual choices:

```text
+act offer-core-work with {"requester":42,"class":"i","supplier_lot":"lot#0000000000000001"}
```

The named buyer selects that offer and their own account:

```text
+act accept-core-work with {"offer":"00000000000000000000000000000001","payer":"12"}
```

Use the actual offer identifier and account from the current choices. Acceptance
holds the price in your account. Work advances on the world's durable hourly
schedule. Reserve the output, then complete the order when its work is ready:

```text
+act reserve-core-output with {"order":"wo#0000000000000001"}
+act complete-core-work with {"order":"wo#0000000000000001"}
+act deliver-core-output with {"order":"wo#0000000000000001"}
```

The order identifier is the one returned for your accepted work. Completion
captures the hold and pays the published split. Collection moves the completed,
personally titled core into your custody. Before completion, the offered
cancel-core-work action releases the price hold and the reserved input. The work
reservation lasts 28 IC days; missed deadlines require cleanup, not backdated
production. Restarting the server does not erase accepted work or earn extra hours.

A supplier can instead offer integration of a buyer-supplied certified die by
omitting supplier_lot. The buyer then supplies input_lot at acceptance. That route
charges only the integration price and still requires the actual Origin history.
An ordinary inventory item with the same grade is not a certified die.

## Fitting

Bring the personally owned, delivered core and the supported hull to the actual
fitting shop. The fitter names the hull, incoming core, buyer and original
manufacturing acceptance:

```text
+act offer-core-refit with {"requester":42,"hull":43,"incoming":44,"manufacture":"00000000000000000000000000000002","class":"i"}
+act accept-core-refit with {"offer":"00000000000000000000000000000003","payer":"12"}
```

Acceptance holds the fitting fee and reserves the real hull and incoming core.
Once the scheduled work is ready, the buyer uses install-core-component with the
actual order selector. The installation, title updates and fee payment commit
together. Existing non-core hull state, including damage and heat, is retained.
The offered cancel-core-refit action releases unfinished work and its fee hold.

Wait for acknowledged results before treating work, payment or delivery as done.
If a result is uncertain, check the same action's status and current offers before
starting another purchase. No response is not proof that an action failed.
