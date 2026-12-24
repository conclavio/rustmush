//! The one internal view every projection reads (E7 cut 9; §4 rule 4, lens A).
//!
//! T6's rule: **"declared" means every party entitled to defend receives sufficient
//! notice and knows the window — not that the attacker's plan or identity is
//! published.** `EconomicVisibility::Audience { members, announce_issuer }` with
//! `announce_issuer` defaulting to `false` is already exactly that class, so cut 9
//! carries the economy's own type rather than inventing a second visibility model.
//!
//! ## Existence-hiding, byte for byte
//!
//! The existence-hiding renderer treats an operation id **like an account id**
//! (E3b2's D-E3-6 rule): a viewer who may not see an operation gets
//! [`NO_SUCH_OPERATION`], and so does a viewer asking about an id that never
//! existed — the same bytes, **at every verbosity**. There is one refusal constant
//! and one lens function, so the two answers cannot drift apart.

use mush_core::{ObjId, Role, World};
use mush_economy::{EconomicVisibility, EconomyStore};
use mush_org::PrincipalId;

use crate::commands::{objective_word, visibility_word};
use crate::record::{Bond, Consequence, OperationDoc, OperationState, OperationTerms};
use crate::store::CampaignStore;

/// The one refusal. A viewer who may not see an operation and a viewer naming an id
/// that never existed receive **these exact bytes**, at every verbosity.
pub const NO_SUCH_OPERATION: &str = "No such operation.";

/// The one refusal for a formation.
pub const NO_SUCH_FORMATION: &str = "No such formation.";

/// How much of an operation a viewer may see. Computed **once**, by
/// [`lens_for`], and handed to every renderer — there is no second place that
/// decides who sees what.
#[derive(Copy, Clone, Debug, PartialEq, Eq)]
pub enum Lens {
    /// Nothing at all: the operation is indistinguishable from one that does not
    /// exist.
    Hidden,
    /// T6's "notice of the window, not the plan": the window and the notice, the
    /// issuer only when `announce_issuer` is set.
    Notice,
    /// Everything: staff, a side's principal, or a committed unit's controller.
    Plan,
}

/// How verbose a render is. The refusal bytes are identical across all three,
/// which is the point of enumerating them.
#[derive(Copy, Clone, Debug, PartialEq, Eq)]
pub enum Verbosity {
    /// One line.
    Brief,
    /// The default listing.
    Normal,
    /// Everything the lens admits.
    Full,
}

impl Verbosity {
    /// Every arm, so a leak test can enumerate them by name.
    pub const ALL: [Verbosity; 3] = [Verbosity::Brief, Verbosity::Normal, Verbosity::Full];
}

/// Staff: `SIM_ADMIN` or `Royalty` — deliberately the same predicate
/// `mush-economy` and `mush-housing` use, so "staff" means one thing.
#[must_use]
pub fn is_staff(w: &World, who: ObjId) -> bool {
    mush_core::perm::has_power(w, who, mush_core::Powers::SIM_ADMIN)
        || mush_core::perm::has_role(w, who, Role::Royalty)
}

/// Whether `who` acts for `principal` — the object itself, an object it controls,
/// or staff. Deliberately narrower than the economy's `acts_for`: this decides
/// disclosure, not money.
#[must_use]
pub(crate) fn acts_for(w: &World, who: ObjId, principal: &PrincipalId) -> bool {
    if is_staff(w, who) {
        return true;
    }
    match principal {
        PrincipalId::Object(o) => *o == who || mush_core::perm::controls(w, who, *o),
        // An organization's disclosure rights are its officers', and asking that
        // question needs `mush_org::authorize` with a capability nobody has yet
        // declared for *reading an operation*. Fail closed rather than invent one.
        PrincipalId::Organization(_) | PrincipalId::System(_) => false,
    }
}

/// **Whether `who` is an active member of the organization `principal` names** (doc 50 cut
/// OP.0, Q-50-57 item 2). A defender organization's members are told of an operation and may
/// read its notice; this is that question and no other. It is never authority to *act* for the
/// organization (`acts_for` still fails closed for one), and an object principal is nobody's
/// member.
#[must_use]
pub fn member_of(w: &World, who: ObjId, principal: &PrincipalId) -> bool {
    let PrincipalId::Organization(org) = principal else {
        return false;
    };
    w.module_state::<mush_org::OrgStore>().is_some_and(|store| {
        store
            .state()
            .membership(*org, who)
            .is_some_and(|m| m.status == mush_org::MembershipStatus::Active)
    })
}

/// **The one lens function.** Every projection — `@op/show`, `@op/consumers`, the
/// listing, `@op/join`'s conflict refusal, and any future feed — asks this and
/// nothing else.
///
/// **It is not the command authority, and after the E7 cut 9 independent verify fold
/// (C1) nothing treats it as one.** As shipped, five mutating verbs used
/// `lens != Lens::Plan` as their entire gate, so this function's deliberately wide
/// membership — any named side, any committed unit's controller — was write access
/// to somebody else's operation and somebody else's money. `commands.rs` asks its own
/// `may_amend` / `may_activate` / `may_roster` / `may_commit_unit` / `may_resolve`
/// beside it now; this predicate is unchanged, and `acts_for`'s doc comment below
/// is true of the code again.
#[must_use]
pub fn lens_for(w: &World, doc: &OperationDoc, who: ObjId) -> Lens {
    match lens_by_terms(w, doc, who) {
        // The notice is given at the activation. A draft has none, and one that was dropped never had.
        Lens::Notice if !doc.runtime.is_announced() => Lens::Hidden,
        lens => lens,
    }
}

/// [`lens_for`] by the terms alone, whether or not the notice was given yet. A seat asks it: whoever
/// is offered one learns of the operation by that offer, and a crew is found before the activation.
#[must_use]
pub(crate) fn lens_by_terms(w: &World, doc: &OperationDoc, who: ObjId) -> Lens {
    if is_staff(w, who) {
        return Lens::Plan;
    }
    if acts_for(w, who, &doc.terms.attacker) {
        return Lens::Plan;
    }
    if doc
        .terms
        .sides
        .iter()
        .any(|side| acts_for(w, who, &side.principal))
    {
        return Lens::Plan;
    }
    // A committed unit's controller is inside the operation and sees the plan. So is whoever
    // becomes a committed ship's captain, who can then take her out (Q-53-36).
    if doc
        .runtime
        .participants
        .iter()
        .any(|p| p.unit.0 == who || crate::captain::commands(w, who, p.unit))
    {
        return Lens::Plan;
    }
    match (&doc.terms.visibility, is_in_audience(w, doc, who)) {
        // Public is a notice to everyone. It is deliberately NOT the plan.
        (EconomicVisibility::Public, _) => Lens::Notice,
        (EconomicVisibility::Audience { .. } | EconomicVisibility::Parties, true) => Lens::Notice,
        // Staff-only visibility is T6's "covert existence": nobody outside the
        // operation learns it exists.
        _ => Lens::Hidden,
    }
}

/// Whether the terms name `who` as somebody who may defend or read the notice.
#[must_use]
pub(crate) fn is_in_audience(w: &World, doc: &OperationDoc, who: ObjId) -> bool {
    doc.terms
        .visibility
        .members()
        .iter()
        .chain(doc.terms.eligible_defenders.members.iter())
        // Doc 50 OP.0: a member of a defender (or audience) organization is in the audience.
        .any(|p| acts_for(w, who, p) || member_of(w, who, p))
}

/// Whether the audience's notice may name the issuer (E4b2 verify fold A7): the
/// default is `false`, and who is running an operation is exactly the thing a
/// defender learning about it must not get for free.
#[must_use]
pub(crate) fn announces_issuer(visibility: &EconomicVisibility) -> bool {
    match visibility {
        EconomicVisibility::Audience {
            announce_issuer, ..
        } => *announce_issuer,
        // A public operation names its issuer; the other classes do not disclose
        // to anyone who is not already inside.
        EconomicVisibility::Public => true,
        _ => false,
    }
}

/// Render one operation under a lens. **[`Lens::Hidden`] renders the refusal
/// bytes, at every verbosity**, so a covert operation and an id that never existed
/// are one answer.
#[must_use]
pub fn render(doc: &OperationDoc, lens: Lens, verbosity: Verbosity) -> Vec<String> {
    render_with(doc, lens, verbosity, None)
}

/// [`render`], and at [`Verbosity::Full`] every term too when `terms_from` has a world to read the
/// bond's instrument in: for whoever may set them.
pub(crate) fn render_with(
    doc: &OperationDoc,
    lens: Lens,
    verbosity: Verbosity,
    terms_from: Option<&World>,
) -> Vec<String> {
    if lens == Lens::Hidden {
        return vec![NO_SUCH_OPERATION.to_owned()];
    }
    let id = doc.id();
    let mut out = Vec::new();
    let issuer = if announces_issuer(&doc.terms.visibility) || lens == Lens::Plan {
        format!(" declared by {}", principal_label(&doc.terms.attacker))
    } else {
        String::new()
    };
    out.push(format!(
        "Operation {id}{issuer}: window {}-{}, notice {}.",
        doc.terms.window.0.at, doc.terms.window.1.at, doc.terms.notice.at
    ));
    if verbosity == Verbosity::Brief {
        return out;
    }
    if lens == Lens::Notice {
        // The window and the notice, never the plan: no objective, no legal
        // targets, no stakes, no roster, no bond, no state machine.
        out.push(
            "You are entitled to defend within that window. No further detail is disclosed."
                .to_owned(),
        );
        return out;
    }
    out.push(format!(
        "State: {}{}.",
        doc.runtime.state.label(),
        doc.runtime
            .paused
            .as_ref()
            .map(|p| format!(" (paused: {})", p.label()))
            .unwrap_or_default()
    ));
    out.push(format!("Objective: {}.", doc.terms.objective.summary));
    out.push(format!(
        "Participants: {} of {}.",
        doc.runtime.participants.len(),
        crate::record::MAX_OPERATION_PARTICIPANTS
    ));
    if verbosity == Verbosity::Normal {
        return out;
    }
    out.push(format!(
        "Legal targets: {}.",
        if doc.terms.legal_targets.is_empty() {
            "none declared".to_owned()
        } else {
            doc.terms
                .legal_targets
                .iter()
                .map(smol_str::SmolStr::as_str)
                .collect::<Vec<_>>()
                .join(", ")
        }
    ));
    out.push(format!("Stakes: {}.", doc.terms.stakes.len()));
    match &doc.terms.bond {
        Some(bond) => out.push(format!(
            "Bond: reserved on account #{}{}{}.",
            bond.account.0,
            bond.hold
                .map(|h| format!(" as hold #{}", h.0))
                .unwrap_or_else(|| " (not yet placed)".to_owned()),
            terms_from
                .map(|w| format!(", {}", bond_words(w, bond)))
                .unwrap_or_default()
        )),
        None => out.push("Bond: none.".to_owned()),
    }
    if let OperationState::Resolving { pending } = &doc.runtime.state {
        out.push(format!(
            "Resolving: {} consumer(s) outstanding.",
            pending.len()
        ));
    }
    if terms_from.is_some() {
        out.push(format!("Terms: {}.", terms_words(&doc.terms).join(", ")));
    }
    out
}

/// **What a bond is and who gets it**, for whoever may set it.
#[must_use]
pub(crate) fn bond_words(w: &World, bond: &Bond) -> String {
    let amount = bond_amount_text(w, bond);
    match &bond.forfeit_to {
        Some((who, account)) => format!(
            "{amount}, which goes to {} (account #{}) if the operation fails",
            principal_label(who),
            account.0
        ),
        None => format!("{amount}, which comes back when the operation ends"),
    }
}

/// The bond's amount in the money of its account.
#[must_use]
pub(crate) fn bond_amount_text(w: &World, bond: &Bond) -> String {
    w.module_state::<EconomyStore>().map_or_else(
        || bond.amount.to_decimal_string(0),
        |store| {
            mush_economy::render_amount_on(store.snapshot(), bond.account, bond.amount, true, None)
        },
    )
}

/// The terms that no other line has, each as `@op/terms` takes it. Only the last has no word there:
/// who may read the notice, and is no defender any more.
fn terms_words(terms: &OperationTerms) -> Vec<String> {
    let (notice, window) = terms.hours();
    let mut words = vec![
        format!("objective.kind={}", objective_word(&terms.objective.kind)),
        format!("notice={notice}"),
        format!("window={window}"),
        format!("visibility={}", visibility_word(&terms.visibility)),
    ];
    let defenders = terms.eligible_defenders.members.iter();
    words.extend(defenders.map(|who| format!("defender={}", principal_label(who))));
    words.extend(
        terms
            .sides
            .iter()
            .map(|side| format!("side={}:{}", side.name, principal_label(&side.principal))),
    );
    words.extend(terms.stakes.iter().map(|stake| match stake {
        Consequence::Front { region, control } => format!("stake.front={region}:{control}"),
        Consequence::Outcome { contract, row } => format!("stake.outcome={contract}:{row}"),
    }));
    let others = terms.other_readers();
    words.extend(others.map(|who| format!("{} may read the notice", principal_label(who))));
    words
}

/// A staff-safe principal label. Never an account id.
#[must_use]
pub fn principal_label(p: &PrincipalId) -> String {
    match p {
        PrincipalId::Object(o) => format!("#{}", o.0),
        PrincipalId::Organization(org) => format!("org:{}", org.0),
        PrincipalId::System(s) => format!("system:{}", s.as_str()),
    }
}

/// Look one operation up **through the lens**: `None` is the caller's cue to print
/// [`NO_SUCH_OPERATION`], and it is returned identically for "hidden" and "absent".
#[must_use]
pub fn visible_operation(
    w: &World,
    id: crate::ids::OperationId,
    who: ObjId,
) -> Option<(OperationDoc, Lens)> {
    let doc = w.module_state::<CampaignStore>()?.operation(id)?.clone();
    match lens_for(w, &doc, who) {
        Lens::Hidden => None,
        lens => Some((doc, lens)),
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::ids::OperationId;
    use crate::record::OperationRuntime;
    use crate::terms::operation_consent_hash;
    use crate::testfix::terms_fixture;

    fn covert(id: OperationId) -> OperationDoc {
        let mut terms = terms_fixture(id);
        terms.visibility = EconomicVisibility::Staff;
        terms.consent_hash = operation_consent_hash(&terms);
        OperationDoc {
            terms,
            runtime: OperationRuntime::declared(id),
        }
    }

    #[test]
    fn e7c9_b8_a_hidden_lens_renders_the_refusal_bytes_at_every_verbosity() {
        let doc = covert(OperationId(1));
        for verbosity in Verbosity::ALL {
            assert_eq!(
                render(&doc, Lens::Hidden, verbosity),
                vec![NO_SUCH_OPERATION.to_owned()],
                "{verbosity:?}"
            );
        }
    }

    #[test]
    fn e7c9_b8_a_notice_lens_carries_the_window_and_never_the_plan() {
        let mut doc = covert(OperationId(1));
        doc.terms.visibility = EconomicVisibility::Audience {
            members: vec![PrincipalId::Object(ObjId(200))],
            announce_issuer: false,
        };
        doc.terms.consent_hash = operation_consent_hash(&doc.terms);
        for verbosity in Verbosity::ALL {
            let lines = render(&doc, Lens::Notice, verbosity).join("\n");
            assert!(lines.contains("window"), "{verbosity:?}: no window");
            // The plan: the objective, the targets, the stakes, the roster, the
            // issuer, the bond — none of it, at any verbosity.
            for leak in [
                doc.terms.objective.summary.as_str(),
                "structure",
                "Bond",
                "Participants",
                "declared by",
                "State:",
            ] {
                assert!(
                    !lines.contains(leak),
                    "{verbosity:?}: the notice leaked {leak:?}"
                );
            }
        }
        // …and with `announce_issuer` set, the issuer — and only the issuer —
        // joins it.
        doc.terms.visibility = EconomicVisibility::Audience {
            members: vec![PrincipalId::Object(ObjId(200))],
            announce_issuer: true,
        };
        let lines = render(&doc, Lens::Notice, Verbosity::Full).join("\n");
        assert!(lines.contains("declared by #100"));
        assert!(!lines.contains("Bond"));
    }
}
