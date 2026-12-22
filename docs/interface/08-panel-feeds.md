# The port feeds: rules for a client author

Five feeds send a player's port business as JSON, so that a client does not have to read the text of
a command: `port.industry`, `port.finance`, `port.fleet`, `port.operations` and `port.network`. They
follow one set of rules, and this page is that set. The code that keeps it is
`crates/tacsim/src/port_feed_wire.rs`.

`port.trade` and the feeds that clients already read are older than this page. They agree with it
where they can, and [the last section](#older-feeds) says where they do not.

## Asking

- **A feed is asked for, never pushed.** The client sends `PanelSubscribe` with the feed's name and
  a JSON object of parameters, over a signed-in connection. The answer is one `Panel` keyframe with
  the whole answer in it. Ask again to refresh.
- **Every parameter is optional.** An empty object asks for everything a player usually wants. The
  parameters may take 256 bytes at most.
- **A mistake is refused.** An unknown parameter, a value of the wrong type or an unknown section name
  gets one fixed line, such as `Invalid port fleet query.`, and no frame.
- **`sections` asks for less.** It is a list of section names, and only those are built and sent.
  `[]` gives the header alone. Leave it out for every section.

```json
{ "sections": ["passengers"], "include_completed_passengers": true }
```

| Feed | Sections | Other parameters |
| --- | --- | --- |
| `port.industry` | `facilities`, `orders`, `bay` | `include_closed` |
| `port.finance` | `credit`, `accounts`, `coop`, `obligations`, `contracts`, `market_history`, `order_depth` | `good`, `include_terminal_contracts` |
| `port.fleet` | `hulls`, `passengers`, `crew_status` | `hull_id`, `include_completed_orders`, `include_completed_passengers` |
| `port.operations` | `license`, `rigs`, `claims`, `salvage`, `active_fields`, `jobs` | `site`, `own_claims_only`, `include_lapsed_claims`, `include_returned_leases`, `include_closed_jobs` |
| `port.network` | `relays`, `envelopes`, `factions`, `my_memberships`, `regions`, `stances` | `include_terminal_envelopes`, `faction`, `region_id`, and for staff `faction_id` |

## The header

Every frame starts with the same keys, whatever sections were asked for.

| Key | Meaning |
| --- | --- |
| `schema` | `{ "id": "port.fleet", "version": 1 }`. Refuse a version you do not know. |
| `enabled` | `false` where the game is switched off. Then nothing but `schema` follows. |
| `now_ic`, `now_utc` | The two clocks when the frame was made. |
| `port`, `venue`, `port_name` | The port the player stands in, or three nulls. |
| `aboard_docked_port_name` | The name of the port, when the player is aboard a ship that is docked there. |

A feed may add header values of its own, such as `active_hull_id` in `port.fleet`.

## Null, absent and unreadable

- **`null` means "not for you" or "does not apply".** The feed does not say which of the two.
- **An absent section was not asked for.** It is not an empty one.
- **`"record_unreadable": true` means that the server could not read the record.** Show "cannot be
  read". Never show zero or "none": the other fields of that object are null or absent, and nobody
  knows their values.

One gap is known (B-552 in `docs/design/53a-review-findings-2026-12-21.md`): some records that cannot
be read are still sent as absent or as 0, for example the materials delivered to a work order, a
passenger booking and a block's tenure.

## Ids

A field whose name is `id` or ends in `_id` holds an id, or null. The name before `_id` says of what.

- **A game object** (a person, ship, room or facility) is a string with a number sign: `"#901"`.
- **A numbered record** (a contract, account, work order, booking, ticket, lot, organization, faction
  or region) is a JSON number: `901`.
- **A code from the game's content** (a good, recipe, site, relay link or ship design) is a word:
  `"water_ice"`. Its field is named for the thing, `good` or `site`, and never ends in `_id`.
- **Where a field can hold different kinds of holder**, it is an object, and `kind` says which:
  `{ "kind": "organization", "id": 7, "name": "Dock Union" }`. The other kinds are `"object"`, whose
  id is a string as above, and `"system"`, whose id is null. A side of a stance is `"faction"` or
  `"organization"`.

A query takes every id in the form in which a frame sends it. `hull_id` also takes the bare number.

A faction's number goes to staff only. A player asks for a faction by name, with `faction`.

## Ports

A port always comes with three keys, side by side:

| Key | Example | Use |
| --- | --- | --- |
| `port` | `"ceres_port"` | The key to join on. `port.trade` sends the same one. |
| `venue` | `"ceres"` | The word that commands take, as in `+ship/undock ceres`. |
| `port_name` | the port's full name | The name for people. |

Where an object has two ports, each is an object of its own, under `from` and `to`. A destination that
is no port has a null `port`.

`site` is the `port` key of a place that can be mined. A price series carries `venue` alone, because
its market is the one in the header.

## Times

There are two clocks. IC time is the game world's, and it runs faster than UTC, which is the real one.
Never subtract one from the other. Every value says its clock in its name, and a whole number of
seconds is meant where nothing else is said.

| Ending | Meaning |
| --- | --- |
| `_ic`, `_utc` | A moment on that clock |
| `_ic_secs`, `_utc_secs` | A length of time on that clock |
| `_ic_days` | A length in IC days |
| `_field_ms` | Milliseconds of one field operation's own clock |

`crew_days` is an amount of provisions and not a time.

A deadline that can be on any clock is an object, `{ "clock": "ic", "at": 1200 }`. `clock` is one of:

- `"ic"` or `"utc"`: `at` is a moment, so count down against `now_ic` or `now_utc`.
- `"cadence"`: `at` is the number of a period. Show no countdown.
- `"manual"`: somebody decides. Show no countdown.

## Money and text

- **Money ends in `_minor`**, a whole number of the smallest unit. The field beside it that ends in
  `_text` is the same amount ready to show. Compute with the first and print the second.
- **A field that ends in `_text` is for people.** Do not read values out of it.
- **A long text is a preview** of 512 bytes at most, cut between two characters, and the field
  beside it says whether it was cut: `charter` and `charter_truncated`.

## Lists

A list that can be cut has one shape:

```json
{ "rows": [], "total": 40, "truncated": true }
```

- `rows` are what was sent. `total` is how many there are. `truncated` is true when rows are missing.
- `total` counts only the rows this player may see and asked for. It never hints at others.
- The order is by need, because a cut takes the last rows: live before finished, then the player's own
  before an organization's or a stranger's, then the newest. Lists of names go by name.
- A log has its newest line first.
- **A plain array is always whole.**

Finished rows are left out unless a parameter asks for them, and so are claims that have lapsed. A
block that is under another issuer's paper still has its row then, with a null `claim`.

## A frame that is too large

A frame takes at most 128 KiB. When it would take more, the server cuts the longest list from its
end, then the next longest, until the frame fits. Each list it cut says `"truncated": true` and keeps
its `total`. Everything else in the frame is complete.

So check `truncated` on every list, whatever its usual length. To get more rows, ask for that section
alone, or narrow the query with a parameter.

A frame that is too large even with every list empty is refused with one line, such as
`Port fleet payload too large.`

## Older feeds

`port.trade` keeps the names its clients read: `aboard_docked_port` for the port's name, `origin`,
`destination` and `eta_real_seconds` in a passage, and plain arrays for its lists. `port.fleet` sends
the same passage as `from_port_name`, `to_port_name` and `remaining_utc_secs`.
