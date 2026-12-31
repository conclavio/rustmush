# Factions

Factions are first-class organizations: governments, cooperatives, trading
houses, guilds, crews, corps and merc units. The engine's registry is the **truth** about
them — who belongs, at what rank, who they answer to, what they hold — and
that truth drives authorization (intel clearance, channel eligibility). But
**what you see is a projection**: every membership, structural tie, and
territorial hold carries a visibility policy, and the game shows you only
what your character could plausibly know. A covert member looks like a
non-member. A hidden faction looks like no faction at all.

## Player commands

  +factions           The factions you know of, with their publicly known
                      member counts (and your own membership, if any).
  +faction <name>     What you know about one faction: its charter, known
                      structure ("Chapter of the Cooperative"), known members
                      and their titles, known holdings, and your own standing.
                      Officers of a faction also see member levels and the
                      faction's resource pools.
  +territory [name]   The territory map as you know it: each region and who
                      is known to hold it. A region can carry several kinds
                      of hold at once — a **de jure** claim (the Republic
                      still claims the yard) alongside a **de facto** hold
                      (a house actually runs it), with contests marked.
                      Each hold shows the IC date it began. A region has
                      one de facto holder at most; claims can be several.
                      Covert holds show only to the holder's officers.
  +operation          The Isidis operation: who declared it against whom,
                      what each side's win changes in the terms at Isidis,
                      the notice and the window in IC and real time, the
                      Concession Review and Hold the Concession, the tank
                      farm's level against its target, the work open for
                      it, who holds Isidis now, and past operations with
                      their result. Every player with a hull on the lane
                      gets an official notice when one is declared and
                      when it is decided.
  +intel              Includes your factions' shared intel pools when your
                      rank clears you to read them — see `help intel`.

### Ships in an operation

While the window of an operation is open, ships that fly for opposite sides are
hostile to each other wherever they meet in space, and players may fire on each
other. A ship flies for the side of the organization that holds her title, so a
Co-op Dray on charter flies for the Freeport. So does any ship carrying a haul, or
flying an escort, that the job board marks as work for the operation. A ship you
hold the title to yourself flies for nobody unless she carries such a job. To break
off, keep more than 25 km from every foe for 60 real seconds: she is let go on her
passage.

### Rank

Membership, level, and title are set by staff. Levels are an authorization
scalar: reaching the faction's **officer** level lets you see more (levels,
resources, officer-known facts); reaching its **intel** level lets you read
the faction's shared intel pool.

## Public standing

`+standing` lists your public reputation with known public factions;
`+standing <faction>` includes the recent reasons. Scores range from -100 to 100:
hostile (-50 or lower), unfriendly (-49 to -10), neutral (-9 to 9), friendly
(10 to 49), and trusted (50 or higher). Each change has a permanent cause receipt;
replaying a job or restarting the server does not award it twice.

Standing is separate from membership and rank. Authored work can improve its
sponsor's opinion and, when its accepted terms explicitly say so, reduce another
faction's opinion. A structural faction link does not imply rivalry or transfer
reputation. The organization policy predicate `faction:standing_at_least` accepts
`{"faction": <id>, "minimum": <score>}`; existing member, officer and intel
predicates keep their original meaning.

Attacks affect public standing only after an attributed incident is published.
A private report or an unidentified attacker changes nobody's score. Ordinary
miner and ship combat is not yet connected; this cut supports staff-adjudicated
reports and an owner API for future witnessed combat:

  @faction/incident <cause>=<faction>/<victim #id>/<attacker #id|unknown>/<reason>
  @faction/incident <cause>
  @faction/publish-incident <cause>

The first command records a private finding, the second inspects it, and the
third deliberately makes it public in canon. Publishing applies -20 to the
identified attacker's standing with the victim's faction once. Staff must
establish the victim's affiliation and attribution before filing a report;
player accusations, NPC memories, arena logs, and staff damage commands cannot
produce penalties by themselves.

## Visibility (what "known member" means)

Every membership has one of four visibilities, set by staff:

  public       Anyone can see it.
  members      Only fellow members see it.
  officers     Only the faction's officers see it.
  covert       Only you and staff know. Deep cover: even your faction's
               officers cannot see the record.

The same ladder applies to structural ties between factions and to
territorial holds. Secrets are real: the engine knows the Setite is not
really Toreador, and nothing on any display surface will tell you otherwise.
Discovery happens in play.

## Staff commands (Royalty+ or the FACTION_ADMIN power)

  @faction                    List all factions (truth).
  @faction/create <name>      Create; /destroy removes it and cascades
                              (memberships, inbound ties, control records).
  @faction/desc <f>=<text>    Set the charter.
  @faction/set <f>=<field>:<value>
                              hidden (yes/no), officer (level), intel
                              (level), aliases (a,b), ext (raw JSON for the
                              game's own faction extension).
  @faction/add <f>=<player>[/level:<n>][/vis:<v>][/title:<t>]
  @faction/mod <f>=<player>[/level:<n>][/vis:<v>][/title:<t>]
  @faction/remove <f>=<player>
  @faction/edge <from>=<kind>/<to>[/vis:<v>][/note:<text>]
                              Structural ties: chapter, subordinate,
                              contracted, front. Front edges default covert
                              (the public face is real; the tie is the
                              secret). Ties are acyclic per kind and never
                              confer membership or permissions by themselves.
  @faction/unedge <from>=<kind>/<to>
  @faction/principal <f>=<npc>   Toggle an NPC voice of the faction.
  @faction/resource <f>=<kind>/<delta>[/<reason>]
                              Typed resource pools (influence.port,
                              favors, standing — whatever the game defines),
                              every change cause-stamped.
  @faction/channel <f>        Show the current binding.
  @faction/channel <f>=<channel>
                              Bind a comsys channel: PUBLIC members are
                              auto-joined; quieter visibilities never are — a
                              channel roster is readable by anyone passing
                              its see lock (@channel/who), so it must not
                              carry what the registry hides. Lock the
                              channel's see/join (@channel/perm) or its
                              roster and traffic are world-open; the bind
                              warns you if they are. `<f>=` (explicit '=')
                              unbinds. The module never removes a channel
                              membership it did not create.
  @faction/show <f>           The full truth dump.

  @region/create <name>       Territory regions. A region may cover zone
  @region/zone <r>=<zmo>      master objects — or nothing at all: "Media
  @region/note <r>=<text>     influence in Chicago" is a perfectly good
  @region                     region with no rooms behind it.
  @region/atlas <r>=<place>   Stand a region on an atlas neighborhood, locality
                              or region; +territory then shows its footprint.
                              An empty right-hand side clears it.
  @faction/control <region>=<f>/<kind>[/strength:<n>][/vis:<v>]
                              Kinds: dejure, defacto, covert, economic.
                              A de facto hold moves the prior de facto holder
                              out; a new hold is dated today, IC.
  @faction/uncontrol <region>=<f>/<kind>
  @faction/contest <region>=<holder>/<kind>/<challenger>   (toggle)

Control records are staff-set, and the faction **simulation** (fronts and
clocks) can flip them: a clock that fills on scene outcomes seizes a region for
its faction. See `help clocks`.

## NPCs reporting to factions

An NPC informant's principal can be a faction instead of a person:

  @agent/set <npc>/principal=faction:<name>

What it perceives then lands in the faction's shared intel pool, readable via
`+intel` by members whose level passes the faction's intel gate. The faction
thereby *knows* things — and can be wrong, misled, or slow, because its
knowledge is whatever was reported, never the server's omniscient truth.
See `help intel`.

## See also

  +factions, +faction, +territory, +operation, +intel, help intel, help npc
