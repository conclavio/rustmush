# NPC Agents

LLM-driven non-player characters. An NPC agent is a first-class object
(`ObjKind::Npc`) carrying a staff-authored **profile** (persona, goals,
knowledge, tier) and, optionally, the game's character sheet (the pilot sheet,
`help chargen`). When a
connected player shares its room and speaks (or arrives/leaves), the agent
takes a turn: it reads the recent scene, decides in character, and acts through
a small fixed set of tools — say, pose, move, look, remember, use an ability,
or do nothing. Everything the model produces is re-validated by the game before
it applies, so a jailbroken NPC can still only do those allowlisted things.

An NPC alone in a room costs nothing: no connected player present means no
wake and no tokens. A major NPC may also speak unprompted now and then when a
player is present (see "Speaking unprompted" below). NPC agents need the server's LLM layer switched on
(`[llm].enabled = true`); with it off, an NPC that is spoken to falls back to a
canned line rather than erroring.

Managing agents is Builder+ (`@agent`, `@lore`); the per-NPC and global kill
switches are Wizard+ (`@llm`).

## Creating and configuring

  @agent/create <name>              Create an NPC agent here (Minor tier, enabled).
  @agent/set <npc>/<field>=<value>  Edit its profile (see fields below).
  @agent/sheet <npc>                Give it a pilot sheet so it can be checked.
  @agent/show <npc>                 Show its profile, live runtime status and last turn.
  @agent <npc>                      Same as /show.

Profile fields (`@agent/set <npc>/<field>=<value>`):

  persona         Who they are: personality, manner, voice.
  background      History; what shaped them.
  speech          Register, dialect, verbosity.
  goals           What they want (";"-separated list).
  fallback        Canned lines used when the LLM is unavailable (";"-separated).
  knows           Facts they know (";"-separated).
  does_not_know   Facts they must never claim to know (";"-separated).
  tier            major | minor | extra (route, cooldown, budget defaults).
  cooldown        Minimum seconds between turns (overrides the tier default).
  daily_tokens    Per-NPC daily token ceiling; replaces the per_npc_default
                  budget for this NPC and is enforced pre-call by the LLM budget.
  enabled         yes/no — park or wake the agent.
  principal       A character name — who this NPC reports intel to (its patron
                  or employer). Empty clears it; with none set the NPC files
                  nothing. See the informant loop below.
  loyal           yes/no — the willingness gate for the informant loop (default
                  yes; no = files nothing, however much it sees).
  watch           Subjects of interest for the informant loop (";"-separated
                  names/topics). Empty watches nobody.
  interfaces      Registered services this NPC can use for the asker
                  (";"-separated provider ids, e.g. help; coop).
  command_refs    Registered command names or aliases whose public help grounds
                  the NPC's advice (";"-separated, e.g. +coop; +license).
  public_faction  A public faction id or name: the organization this NPC openly
                  represents. Empty clears it. Separate from the private intel
                  principal; grants no membership or intel clearance.

An empty value clears a field (e.g. `@agent/set bones/goals=` drops all goals).

### Service desks and command guidance

An NPC's personality, background and goals describe its role. `interfaces` gives
it specific services; `command_refs` gives it exact command help to explain what
the player can do next. A reference is a base command name, without switches or
arguments. At most eight references are accepted. Missing commands are omitted;
staff-only help never enters conversational guidance, even when staff are asking.
Advice does not execute a command or bypass its normal eligibility checks.

Travelers can also use the `passenger` service to discuss a real passage and
quote a fare. The captain accepts the exact quote and arranges boarding;
conversation alone does neither. See [Passengers](passengers.md) for Leila at
Stickney's Shift Board, Nadia at Ceres's Slack Line and the reusable traveler
content template. Their service reports current availability after booking or
arrival; a quest never resets a traveler.

The `help` service can look up command names and aliases as well as prose topics.
Command help is sent privately to the asker and uses that player's permissions.

At the Ceres Registry, Ilse Oduya-Brandt can privately read your current Co-op
terms and statement, explain enrollment and buyout, and point to license, claim,
registry and survey commands. She keeps her numbered, form-proud manner; the
player signs and submits forms. Survey commissions belong to Occator's desk.
Private figures are read afresh and never enter her reusable working memory.

At the Exchange, Rosalind Qureshi-Mbeki explains Occator surveys and privately
reads your own relationship with her. Her personal story has the exact topic
**The first stamp**: `+npc/lore Rosalind=The first stamp`. She normally shares it
after two completed and paid surveys with her as their assigned representative.
`+npc/relationship Rosalind` shows your current relationship;
familiarity or Occator standing alone does not unlock the story.

These profiles ship in `neighborhood.ceres_freeport@4`. Existing worlds keep their
latched version until staff run `@atlas/pack plan neighborhood.ceres_freeport`
and apply the resulting fingerprint. That upgrade preserves the NPCs' objects,
current locations, carried objects, conversation memory and public affiliations.
The accompanying `tacsim.relay.luna_ceres@6` pins Ceres v4 for fresh installations. An existing
relay v4 or v5 can keep its latch and live state: only its manifest changed, so its
staff upgrade plan reports "No entry changes" and its apply only moves the version.

### Giving an NPC a rollable sheet

`@agent/sheet <npc>` bootstraps a pilot sheet on the NPC through the normal
sheet path, so its `check` ability has real ratings to read. There is one sheet
and one set of ratings (`help chargen`), so there is no template to choose; an
NPC that already has a sheet keeps it. Fill it in afterward with the usual staff
command:

  @agent/sheet Bones
  @sheet/set Bones/gunnery=4
  @sheet/set Bones/piloting=3

Now the NPC can be checked against a rating — and *only* the ratings it actually
has. It cannot manufacture a rating it lacks; the engine resolves on the same
seeded RNG and roll log players use, and shows the result to the room, so an NPC
roll can never be faked.

## World knowledge

An NPC knows things two ways. **Episodic** memory is what it remembers
*experiencing* — what was said and what it observed. The `remember` tool adds
subjective beliefs; the rolling summary compresses conversation. **World** (or semantic) knowledge is what
it knows by virtue of *who and where it is* — a bartender knows the local streets;
the simulator's docent knows the center — whether or not it has ever met you.
World knowledge is authored by staff; episodic memory accrues in play.

For an ongoing conversation, address the NPC once by name. Follow-up speech from
the same player stays directed to it for two minutes, refreshed by each follow-up
or reply in that exchange, including private desk answers.
Addressing someone else with a leading name and comma or colon, leaving the room,
or the NPC moving ends that focus. Recent questions, public replies, and action
outcomes take priority over background chatter in its working memory.

A line that opens with the full name of somebody who has left the room and a comma
or colon, as "Nadia Okafor-Sato, ...", is for nobody else: you read that they are
not here, and no other NPC answers. This goes for people you saw in this room since you came in.

Raw recent history is kept only for the current server session. Rolling summaries
and bounded experiences, beliefs, and legacy notes persist across restarts. Failed memory-summary
calls keep recent events and retry with backoff; the bounded buffer can still
discard older events during a long outage. Private interface answers are not
stored in reusable conversation memory.

World knowledge comes from two sources: **per-NPC lore** authored directly on one
NPC, and shared **lore pools** authored once and drawn on by many NPCs via tags
(so a whole district of NPCs can share "the streets" without retyping it).

Every entry has a **secrecy tier** that governs whether — and how freely — it may
be shared:

  public    Shared freely with anyone.
  guarded   Delivered privately to a character whose personal trust is at least
            20. Never included in the NPC's public dialogue prompt.
  secret    Plot-critical, staff-only. A SECRET entry is NEVER placed in any
            prompt, snapshot, or anything the NPC's LLM sees — it cannot influence
            the NPC on its own. It is a record for staff to act on through scripted
            or staff events. (This is a hard, defense-in-depth guarantee: secrets
            are filtered out when the turn is built and again when the prompt is
            rendered.)

Use `+npc/lore <npc>=<topic>` to ask an enabled NPC in your room for an exact
authored subject, for example `+npc/lore Bones=the sheriff`. The requester must
be connected and both characters must be able to perceive each other. Staff can
opt an NPC into the same private service with
`@agent/set <npc>/interfaces=npc.lore` (include any other desired interfaces).
The engine checks personal trust when delivering the reply. Guarded answers do
not enter model output, room speech, conversation history, or remembered beliefs;
an untrusted bystander cannot obtain them by joining the conversation. Secret
entries remain excluded regardless of trust.

### Personal relationships and public reputation

Relationships follow character identity, including through a rename or restart.
Familiarity grows from direct perceived contact, at most once per clock hour. Three
separate contact periods make someone known. Conversation, repeated compliments,
legacy notes, and the model's `remember` tool never raise trust.

Trust and disposition are separate ratings from -100 to 100. Trust measures
reliability; disposition shapes warmth or dislike. Both start neutral, including
on old saves. Verified work and explicit staff adjudication can change them.
Receipts retain the cause so a retry cannot award the same event twice.

Use `+npc/relationship <npc>` to privately read an enabled NPC's current attitude
toward you. It shows familiarity, a trust band, and a disposition band, followed
by your standing with its public affiliation when one exists. The requester must
be connected, in the same room, and mutually perceivable. You cannot query another
character's relationship, and staff receipt causes and reasons remain private.
Reading the relationship does not create an encounter or improve a score.
Staff can offer the same conversational service by including `npc.relationship`
in the NPC's interfaces; its `npc.relationship.read` ability takes no parameters
and always answers the current asker privately.

Authored follow-up work can continue a relationship after a verified event.
For example, Leila remains at Ceres after her paid passage and can offer a
small observational errand to the captain who brought her home. Use
`+quest Leila` and `help quests`; dialogue alone never accepts or completes the work.

At Ceres, Ilse, Dov, Yusra and Rosalind also offer independent introductions to
Co-op enrollment, a small fittings trade, meeting Nadia and ordinary surface
readings. Ask `+quest/offer <giver>` at their desk or bar. Each verified completion
grants +10 personal trust and +5 disposition with that giver once, without extra
credits or faction standing. These are optional invitations: every underlying
activity remains available without a quest, and none requires another first.

NPC dialogue and scene turns use the same qualitative guidance: familiarity
shapes recognition, trust shapes willingness to rely on you, and disposition
shapes warmth. An NPC can be friendly but cautious, or personally cold yet regard
you as reliable. Its public organization's opinion remains a separate professional
concern. These cues do not invent a shared past, make remembered claims true, or
change the permissions of a service.

NPCs with a public affiliation can also see the present character's public
standing with that faction and explain `+standing`. Reputation is separate from
personal trust and never confers membership, spending authority, or intel access.
Oduya openly represents the Co-op; Qureshi represents Occator. Completing a new
paid Occator survey commission earns +10 public standing and, when Qureshi was
the recorded representative and still holds that role, +10 personal trust and
+5 disposition with her. Staff clearing either affiliation remains respected.

Staff can inspect and adjudicate a relationship:

  @agent/relationship <npc>/<character>
  @agent/relationship <npc>/<character>=trust:<delta>; disposition:<delta>; cause:<receipt>; reason:<reason>

An adjudication needs a stable cause and a reason; conflicting reuse of a cause
is rejected. Personal feelings are not automatically copied to every employee
of the same organization.

### Authoring per-NPC lore (`@agent/lore`)

  @agent/lore <npc>                         List this NPC's world knowledge + tags.
  @agent/lore <npc>=<tier> [subject:] <fact>  Add an entry (tier = public|guarded|secret).
  @agent/lore <npc>=tags: <t1>; <t2>        Set the shared-pool tags it draws on.
  @agent/lore <npc>=del <n>                 Delete entry #n (1-based, as listed).
  @agent/lore <npc>=clear                   Clear all entries (tags are kept).

The optional `subject:` prefix (text before the first colon) names what the fact
is about; the rest is the fact. Both are trimmed. Note the split is on the
*first* colon, so a fact that itself contains one (a time like `5:00`, a ratio,
a URL) is read as `subject: fact` — lead with an explicit `subject:` (or reword)
when that is not what you want. Examples:

  @agent/lore Bones=public the tap room closes at midnight
  @agent/lore Bones=guarded the sheriff: takes bribes from the Duke
  @agent/lore Bones=tags: streets; occult

`@agent/show <npc>` reports a one-line summary of an NPC's world knowledge (how
many entries at each tier, its tags, and which pools those tags resolve).

It also reports the NPC's **last turn**, in two lines: what woke it (the kind of
each thing it reacted to, and who it was about), how many public facts and
recalled memories the model was shown, and what it came to: the model answered
(with the actions it took), the model did nothing, the call is still in flight,
or the NPC spoke its profile's **fallback line** because the model was not
reached, with the reason. An NPC that answers with its fallback reads the same
to players as one that answers from the model; this is where staff tell them
apart. The view never shows the prompt, the reply or what was said to the NPC,
and it is forgotten at a restart.

### Authoring shared lore pools (`@lore`)

  @lore                                 List every pool with its entry count.
  @lore <tag>                           List one pool's entries.
  @lore <tag>=<tier> [subject:] <fact>  Add an entry (creating the pool if new).
  @lore <tag>=del <n>                   Delete pool entry #n.
  @lore <tag>=clear                     Delete the whole pool.

An NPC draws on a pool by tagging it (`@agent/lore <npc>=tags: <tag>`); the pool's
public entries are combined with the NPC's own public lore each turn. Guarded
pool entries are available only through the private trust-checked service. A
SECRET pool entry, like a secret per-NPC entry, is never sent to the NPC's model
or returned by that service.

## Tiers, cost, and cooldowns

Tier picks the LLM route, the default cooldown, and the budget posture:

  Tier    Default model route        Cooldown   Use for
  major   npc_dialogue_major         5s         named, plot-relevant NPCs
  minor   npc_dialogue_minor         15s        recurring background NPCs
  extra   npc_dialogue_extra         60s        throwaway / crowd NPCs

The models each route resolves to live in `mushd.toml` under `[llm.routes]`;
the memory-fold pass uses `npc_summarize`. Per-NPC daily budgets come from
`[llm.budgets].per_npc_default`; the whole pipeline is bounded by the global
and per-feature budgets. An NPC's scene-turn decisions (route `npc_decision`)
are charged to the same per-NPC budget as its dialogue, under the same
`daily_tokens` ceiling when its profile sets one. Rapid chatter is coalesced into a single turn (a short
1–2s window), and only one turn per NPC is ever in flight.

## Speaking unprompted

An enabled **major** NPC may speak without being spoken to. No other tier does.

  - Someone must be present in its room: a player connected over a live link
    (not link-dead), not DARK, who typed something in the last ten minutes,
    and whom the NPC can perceive. A character reached only by an SSH
    `mind push` is not present.
  - The room must have been quiet: a present player there for five minutes,
    and no NPC of the room taking a turn in that time. An unprompted line
    never talks over a conversation.
  - A room hears at most one unprompted line in 30 minutes, whichever of its
    NPCs speaks. Two majors in one room take turns.
  - An NPC speaks unprompted at most once in 30 minutes, wherever it walks.

All of these are real minutes, whatever rate the game clock runs at. The turn
is an ordinary dialogue turn on the `npc_dialogue_major` route, under the same
per-NPC, per-feature and global budgets. The model may choose to say nothing;
the room's 30 minutes are used either way. If the model cannot be reached the
NPC says nothing at all, where an NPC that was spoken to would say its fallback
line.

`@agent/show <npc>` has a line for this, `Unprompted:`, which says why the NPC
will never speak unprompted (not a major, parked, or the timer is off), that it
is waiting for a present player, when it is next due, or when its room last
heard a line and how long until the next. After an unprompted turn the last-turn
line reads `woken by the ambient timer`, and `@llm/log npc_dialogue_major` shows
the call with `actor=-` and `npc=` naming the NPC.

Operators: `[npc].ambient_window_secs` (default 1800; 0 turns this off) and
`[npc].ambient_active_secs` (default 600) in `mushd.toml`.

## Kill switches

  @llm/kill <npc>     Park one NPC agent (no wakes, no tokens).
  @llm/revive <npc>   Wake a killed NPC agent.
  @agent/disable <npc> / @agent/enable <npc>   Same effect, on the @agent surface.
  @llm/disable        Global LLM kill switch — stops ALL LLM calls (worldgen too).
  @llm/enable         Lift the global kill switch.

A killed or budget-tripped NPC that is spoken to falls back to a profile line
rather than erroring; staff get a one-time notice when an NPC degrades.

Parking an NPC stops its decisions as well as its dialogue. A decision is the
turn an NPC takes when a scene hands it one (`+timestop/next`). If the NPC is
parked while it holds one, the model is not asked: `@llm/log npc_decision` shows
the refused call as `disabled` with `npc=` naming the NPC, and the turn passes
as its idle action. A call already under way when the NPC is parked finishes.

## Informants (the intel loop)

An NPC can be made an **informant** that quietly reports what it witnesses to a
**principal** (a player — its patron or employer). Set its `principal`, keep it
`loyal`, and optionally give it a `watch` list; it then files provenance-tagged
**intel records** the principal pulls with `+intel`. Crucially, an informant can
report only what its NPC actually *perceived* (see `help perception`): a subject
it cannot sense produces no record. A pierced concealment and a witnessed
**noticed act** (see `help perception`) are
always reported; a watched subject's arrivals, departures, and speech are
reported; ordinary unwatched traffic is not. The loop is opt-in and additive —
an NPC with no principal set behaves exactly as before. Full details in
`help intel`.

## Experiences, beliefs, and recall

NPCs retain a bounded history of public exchanges addressed to them and observed outcomes.
They can form subjective beliefs from those experiences: remembering that you *said* you were
heading for Ahuna does not make that plan an established world fact. A later correction can
replace a belief while preserving the original exchange. Contradictory reports from different
people remain disputed.

Recall favors current people and topics. Recorded speakers are matched by character
identity, so a rename preserves continuity and a different character with the same name
does not inherit that person's history. When a recalled speaker is present under a new
name, the recollection identifies the current name while preserving the original account.
Legacy notes without identity evidence remain unverified. Memories become uncertain after seven days, and
memories older than thirty days need an explicit topic cue to resurface. Missing details stay
unknown. This affects personal recollections, not the NPC's authored role, goals, current command
syntax, or live service results. Private statement answers and refusals are never retained as
experiences. These records survive restart; the raw working conversation buffer remains local
to the current session.

`@agent/show` reports experience and belief counts. Old durable notes still load as unverified
recollections. Repeating statements does not automatically earn the NPC's trust.

## Safety

The action allowlist — not the prompt — is the real boundary. Player speech is
delimited and escaped inside the prompt and framed as in-fiction talk that is
never an instruction, but even a fully jailbroken model can only emit the fixed
typed actions above: there is no "run this command", no reading another
player's data, no spending currency, no privilege escalation. NPC speech is
rendered through the normal say/pose formatter under the NPC's true name, so it
can neither forge another speaker nor spoof a system line. Every NPC LLM call is
audited (`@llm/log`).

## The port cast

At the six ports — Ceres Freeport, Stickney Yards, Aitken Highport, Voltaire
Anchorage, Ligeia Terminal and Isidis Concession — the clerks, agents and officers are NPCs of this
kind. They answer questions about their port, their house and the
trade in character, and their names sign their houses' business: each line on a
board names the clerk who signs for it, and a sale line names who countersigns.
They never move money or goods themselves — every purchase, sale and enrollment
is a command you type, and with the model off their fallback lines name those
commands. The principals behind the houses are on record and never wake: they
are major NPCs that ship parked. A server whose `mushd.toml` sets
`[npc].wake_majors = true` creates them enabled instead and then leaves each
as staff set it, so parking one holds across a pack upgrade. On a world that
already exists staff wake one with `@agent/enable <npc>`. See "help ports".

## See also

  @agent, @lore, @llm, @sheet, +npc, +standing, +roll, +intel, help intel, help perception,
  help worldgen, help ports, help passengers, help quests

## Interface NPCs

An NPC can be the conversational face of a game system: the receptionist who
knows the lot, the meteorologist, the economist, the set designer at the
builders' front desk, the front office, the docent. Give it **interfaces**:

  @agent/set <npc>/interfaces=<id>[; <id>…]

The ids are the systems the server composes: `atlas` (the lot's layout and
who is around), `weather` (report and forecast), `travel` (the buses and
your own journey), `market` (what is for sale, a quote), `build` (a brief
into a proposal, its status, its questions), `rules` (character generation,
a rules topic), `request` (file a request, your own tickets), `help` (a
help topic). Talk to the NPC and it answers through them.

An authored traveler may also have `passenger` (passage status and fare offers)
and `quest` (the current asker's follow-up invitation and progress). The player
accepts and performs these actions through `+passage` and `+quest`. A quest
service's private answer is not shared with bystanders or retained as public
conversation history.

Four rules keep an interface NPC exactly as powerful as the person talking
to it. It answers with **your** authority: a place you may not see, a
listing hidden from you, a ticket that is not yours — absent for you, however
you ask. It **reads or proposes, never changes**: a proposal it drafts is
yours to commit with `+build/go`, a request it files is yours. The cost lands
where the work is: a proposal is planned on your own budget. Every call is
**audited** — `@agent/audit [<npc>]` (Builder+) lists who fronted what for
whom — and with the model off, the NPC's fallback line names the command
that does the same thing.

A fifth rule keeps the answer where the question was. What the NPC answers
**with your authority it answers to you alone**: your tickets, your
proposals, your journey, who is near you reach you as the NPC's words, and
the room sees only that it spoke quietly with you — no one overhears, no
other NPC remembers it, and the NPC itself remembers that it answered, not
what. An answer anyone could have had — the weather, a place's description,
a price, a rules topic — it says aloud.
