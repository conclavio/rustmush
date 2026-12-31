//! 17g C2a (C2 plan §2.2, the C2a brief's words): every sentence the author
//! commands print, verbatim. `{reference}` is the resolved canonical
//! `name@rev`, `{arguments}` the command's argument text, `{filed}` and
//! `{licence}` the typed decimal number, `{charter}` and `{name}` the names
//! the command uses. A refusal names only what the actor typed or owns, so a
//! foreign number reads exactly like one that does not exist.
//!
//! The usage lines are the `@mind` `HELP` lines (`workshop::commands`).
//!
//! Doc 44 MW.5: the sentence constants are `pub`, re-exported as
//! `tacsim::minds::words`, so the external bot's sentence table
//! (`mush-bot`'s `mine::minds`, a development dependency) tests its needles
//! against them and its census fails on a sentence added here without a row.
//! The refusal machinery below stays crate-private.

use mush_core::CmdError;

pub const NOT_OPEN: &str = "The mind market is not open here.";
pub const BUSY: &str = "Your last market request is still being recorded; try again in a moment.";
pub const ACCOUNT: &str = "This needs exactly one personal credit account in your name.";
pub const NO_REVISION: &str = "You have no saved revision {reference}.";
pub const NOT_RATED: &str =
    "{reference} has no finished Registry rating. Rate it with @mind/rate {reference}.";
pub const RATING_BUSY: &str =
    "The Registry is already working on one of your revisions; wait until it says it is finished.";
pub const RESERVING: &str = "Reserving a charter for this filing first. Once that is confirmed, type @mind/file {arguments} again.";
pub const FILING: &str = "Filing {reference} as {charter}.";
pub const NO_FILED: &str = "You own no filed mind {filed}.";
pub const UPDATING: &str = "Filing {reference} on the line of filed mind {filed}.";
pub const WITHDRAWING: &str = "Withdrawing filed revision {filed}.";
pub const ATTESTING: &str = "Renewing your owner's license for filed mind {filed}.";
pub const FORKING: &str = "Forking license {licence} as {name}.";

/// The Registry service's own refusal, which `@mind/rate` shares with
/// `@registry/rate` (`registry_service::command`).
pub const RATING_UNAVAILABLE: &str = "The owned Registry computation is unavailable.";

// 17g C2c (the C2c brief's words, verbatim): the listings, a listing's
// terms, the quote step, publication and the owner half of the holdings.
// `{code}` is a listing's 8-character code; `{name}` a charter's public Roll
// name, cut to 24 characters in a listing and 20 in the holdings; a
// `{key:<n}` or `{key:>n}` fill is padded to n characters (`fill`).
pub const COUNTER: &str = "Listing and buying minds happen at a market counter.";
pub const EMPTY: &str = "No minds are for sale at this counter.";
pub const HEAD: &str = "Minds for sale here (term and Grace in IC days):";
pub const ROW: &str =
    "  {code}  {name:<24}  {form:<11}  class {class:<3}  {price:>12}  {term}+{grace} days  {flags}";
pub const FOOT: &str =
    "Use +minds <code> for the full terms and +minds/buy <code> to ask for a quote.";
pub const MORE: &str = "More: +minds/next {code}";
pub const NO_LISTING: &str = "No listing here has the code {code}.";
pub const AMBIGUOUS: &str =
    "Two listings here share the code {code}; use +actions and +act for these.";
pub const DETAIL: &str = "Listing {code}: {name}, {form}{derived}, class {class} and above.";
pub const TERMS_LINE: &str =
    "One seat for {term} IC days plus {grace} days of Grace; the license {resale}.";
pub const SPLIT: &str = "Price {price}: Registry {levy}%{venue}{parents}, charter owner the rest.";
pub const QUOTING: &str =
    "Asking for a quote on listing {code}. +minds {code} shows it once it is confirmed.";
/// 17g C2e (C2e plan §2.1 item 4c): `{flags}` is empty for a transferable
/// listing of an original line, else `; ` and `ROW`'s flag words
/// (`market::publishing_line`).
pub const PUBLISHING: &str = "Listing filed mind {filed} here as {form}{flags}.";
pub const TERMS: &str = "Listings here sell at {price} for one seat and {term} IC days; per-listing terms are not available yet.";
pub const BAD_FORM: &str = "form is sealed, open or open-resale.";
pub const BAD_ROYALTY: &str =
    "royalty is a whole number from 0 to 300 per mille, and 0 on a sealed listing.";
pub const BAD_TRANSFER: &str = "transfer is yes or no.";
pub const HOLD_HEAD: &str = "Your mind licenses:";
pub const HOLD_OWNER: &str = "  filed {filed:<8}  {kind:<9}  {name:<20}  {phase}{flags}";
pub const HOLD_MORE: &str = "More: +minds/holdings {section} {cursor}";

// 17g C2c's words for the steps that read the actor's own quote, funded
// purchase and paid licences, live since 17g C2g over 17g C2f's owner
// indexes (they waited in `words::pending` until then; the names are
// unchanged). `HOLD_EMPTY` is the bare `+minds/holdings`' answer for an
// actor with nothing in either section, never a paged section's.
pub const HOLD_EMPTY: &str = "You hold no mind licenses.";
pub const YOUR_QUOTE: &str =
    "Your quote: {price}, good for {seconds} more seconds. Pay it with +minds/buy/pay {code}.";
pub const QUOTE_EXPIRED: &str = "Your quote has expired. Ask for a new one with +minds/buy {code}.";
pub const YOUR_ESCROW: &str =
    "Your payment is held in escrow. Take the license with +minds/buy/complete {code}.";
pub const ASK: &str = "Ask for a quote with +minds/buy {code}.";
pub const NO_QUOTE: &str =
    "You have no quote on listing {code}. Ask for one with +minds/buy {code}.";
pub const PAYING: &str = "Paying your quote on listing {code} into escrow.";
pub const NO_PURCHASE: &str = "You have no paid purchase waiting on listing {code}.";
pub const COMPLETING: &str = "Taking the license from listing {code}.";
pub const REFUNDING: &str = "Asking for your payment on listing {code} back.";
pub const HOLD_PAID: &str =
    "  license {licence:<8}  {kind:<9}  {name:<20}  {form:<11}  {phase}{flags}";
pub const HOLD_WAIT_HEAD: &str = "Purchases waiting:";
pub const HOLD_WAIT: &str =
    "  listing {code}  paid into escrow: +minds/buy/complete {code} or +minds/buy/refund {code}";

// 17g C2d (the C2d brief's words, verbatim): renewals, title trades and the
// Registry operators. `{player}` is the resolved player's name; `{price}`
// the credit rendering (`launch::credits`); `{amount}` the same value as
// `price=` spells it (`trade::amount`); `{minutes}` whole minutes, rounded
// up. 17g C2h: the renewal words the renewal service prints after its step
// (`RENEW_NOT_DUE`, `RENEWING`, `RENEW_OFFER`, `RENEW_HOW`, `RENEW_FUNDED`,
// `RENEW_PAYING`, `RENEW_DECLINING`) moved, verbatim, to
// `mush_market::mind_renewal::player`; `NO_LICENCE` and `NO_RENEWAL` stay
// here, the two refusals `+minds/renew` gives itself (`renew`'s doc).
pub const NO_LICENCE: &str = "You hold no license {licence}.";
/// M8c B3: `org=<org>` names an organisation the actor does not act for
/// (`org_holder`), one it may not see, or none at all, alike.
pub const NOT_FOR_ORG: &str = "You do not act for that organization.";
pub const NO_RENEWAL: &str = "License {licence} has no renewal offer waiting for you. Ask for one with +minds/renew {licence}.";
pub const RESELLING: &str = "Offering license {licence} to {player} for {price}.";
pub const RESELL_TELL: &str =
    "Once that is confirmed, they accept with +minds/resell/accept {licence} price={amount}.";
pub const CHARTERING: &str = "Offering filed mind {filed} and its charter to {player} for {price}.";
pub const CHARTER_TELL: &str =
    "Once that is confirmed, they accept with +minds/charter/accept {filed} price={amount}.";
pub const NO_PLAYER: &str = "No player is named {name}.";
pub const BAD_PRICE: &str = "price is in credits, from 0.01 to 1000000, such as price=12.50.";
pub const RECALLING: &str = "Recalling filed revision {filed}.";
pub const REVOKING: &str = "Revoking license {licence}.";
pub const REGISTRY_OFF: &str = "Registry recall and revocation are not configured here.";
/// Doc 17h cut M8a: `@registry/inspect <hull>` staged, after the facts printed.
pub const INSPECTING: &str = "Inspecting hull #{hull}.";
/// M8a: the inspection is not composed here (no slot).
pub const INSPECTION_OFF: &str = "Registry inspection is not configured here.";
/// M8a: not a Registry operator: the driver's one sentence (the one a refused
/// `@registry/revoke` gets), naming nothing — the driver's own constant.
pub const INSPECT_REFUSED: &str = mush_core::action::SUBMISSION_REFUSED_LINE;
/// M8a: a hull the programme does not know, or one with no unit.
pub const NO_SUCH_HULL: &str = "No such hull.";
/// Doc 17h cut M8d D3: `@registry/fine <inspection> <amount>` staged.
pub const FINING: &str = "Fining the holder of hull #{hull} {amount}.";
/// M8d D3: the fine is not composed here.
pub const FINE_OFF: &str = "Registry fines are not configured here.";
/// M8d D3: an inspection the hull's ring does not hold (to an operator).
pub const NO_SUCH_INSPECTION: &str = "No such inspection.";
/// M8d D3: the named inspection read no ungoverned core.
pub const NOTHING_TO_FINE: &str = "That inspection found nothing to fine.";
/// M8d D3: an amount outside 0.01cr to the configured cap.
pub const FINE_RANGE: &str = "A fine is from 0.01cr to {amount}.";
/// M8d D3: the inspection recorded no holder the Registry can fine (fix round K1).
pub const NO_FINE_HOLDER: &str = "That hull has no holder this Registry can fine.";
/// M8d D3: that inspection was already fined.
pub const ALREADY_FINED: &str = "That inspection has already been fined.";
/// Doc 17h cut M8d D4: `@registry/revoke principal=` staged.
pub const REVOKING_PRINCIPAL: &str = "Revoking {who} for {days} IC days.";
/// M8d fix round K2: the revoked principal's one notice (the lead's wording).
pub const PRINCIPALS_BARRED: &str = "The Registry has barred your mind licenses until {until}.";
/// M8d D4: the provider's receipt, rendered from the record it wrote.
pub const PRINCIPAL_REVOKED: &str = "{who} holds no new license until {until}.";
/// M8d D4: `<who>` names no live character and no organisation the operator may see.
pub const NO_SUCH_PRINCIPAL: &str = "No such character or organization.";
/// M8d D4: `<who>` names both a character and an organisation.
pub const AMBIGUOUS_PRINCIPAL: &str =
    "That name is a character and an organization; name the character as #<n>.";
/// M8d D4: the named inspection read no ungoverned core.
pub const NOTHING_TO_REVOKE: &str = "That inspection found nothing to revoke for.";
/// Doc 17h cut M8g G3: the author's receipt for a filed quirk claim (the lead's wording; one
/// line, confirming nothing).
pub const CLAIM_FILED: &str = "Your claim is filed.";
/// M8g G3: the claim is not composed here.
pub const CLAIMS_OFF: &str = "Registry claims are not configured here.";
/// M8g G3: `@registry/claims` with nothing filed.
pub const NO_CLAIMS: &str = "No claims are filed with the Registry.";
/// M8g G3: one claim's header line for an operator.
pub const CLAIM_LINE: &str = "{author} (#{number}) claim {seq}, {at}: hulls {hulls}.";
/// M8g G3: the author's own words, framed as theirs.
pub const CLAIM_WORDS: &str = "  In their words: {text}";
/// M8g G3: claims past the read's page.
pub const MORE_CLAIMS: &str = "{count} older claims are not shown.";
/// Doc 17h cut M8d2 S4: `@registry/seize` staged.
pub const SEIZING: &str = "Seizing the core in hull #{hull}.";
/// M8d2: the seizure is not composed here.
pub const SEIZE_OFF: &str = "Registry seizure is not configured here.";
/// M8d2 S4 (the lead's wording): the newest inspection grounds no seizure, or is too old.
pub const NOTHING_TO_SEIZE: &str = "The latest inspection of that hull found nothing to seize.";
/// M8d2 S4: the newest inspection's core is already seized.
pub const ALREADY_SEIZED: &str = "That inspection's core is already seized.";
/// M8d2 S4: the provider's receipt.
pub const SEIZED: &str = "Seized the core in hull #{hull}. It stays fitted and flies nothing; it may be forfeited after {days} IC days.";
/// M8d2 S5: `@registry/forfeit` staged.
pub const FORFEITING: &str = "Forfeiting the core seized from hull #{hull}.";
/// M8d2 S5: no seizure on that hull (or on that inspection).
pub const NO_SUCH_SEIZURE: &str = "No such seizure.";
/// M8d2 S5 (the lead's wording): before the hold has run.
pub const IN_HOLD: &str = "That seizure is still within its hold.";
/// M8d2 S5: the provider's receipt.
pub const FORFEITED: &str = "The core seized from hull #{hull} is forfeit to the Registry.";
/// M8d D3: the provider's receipt, rendered from the fine it recorded.
pub const FINED: &str =
    "Fined the holder of hull #{hull} {amount}. The fine is levied when the Registry next settles.";

/// 17g C2d: the brief's words for the named buyer's accepts, which list and
/// select the live offers naming the actor (`trade::offer_lines`,
/// `trade::accept_plan`). Live since 17g C2g over 17g C2f's per-buyer offer
/// indexes (the market's `ResaleOffers` and Roll's `CharterOffers` reads).
pub mod named {
    pub const OFFER: &str = "License {licence} is offered to you for {price}; the offer is open {minutes} more minutes.";
    pub const ACCEPT_HOW: &str = "Accept it with +minds/resell/accept {licence} price={amount}.";
    pub const NO_OFFER: &str = "You have no offer for license {licence}.";
    pub const NO_OFFER_AT: &str = "None of your offers for license {licence} is at {price}.";
    pub const CHARTER_OFFER: &str = "Filed mind {filed} and its charter are offered to you for {price}; the offer is open {minutes} more minutes.";
    pub const CHARTER_ACCEPT_HOW: &str =
        "Accept it with +minds/charter/accept {filed} price={amount}.";
    pub const NO_CHARTER_OFFER: &str = "You have no offer for filed mind {filed}.";
    pub const NO_CHARTER_OFFER_AT: &str =
        "None of your offers for filed mind {filed} is at {price}.";
    pub const ACCEPTING: &str = "Accepting the offer for license {licence} at {price}.";
    pub const FUNDING_CHARTER: &str = "Paying {price} for filed mind {filed} into escrow; the transfer settles once no sortie under it is out.";
}

// 17g C3a (the C3 plan §2.1, departure 7; provisional, §7): the typed
// renewal steps' one reply. The line command never prints it.

/// The typed `Renew`, `RenewPay` and `RenewDecline` answer (`MindResponse::
/// Staged`) once `+minds/renew`'s synchronous checks pass and the step is
/// handed to the renewal service's `front` continuation (`renew::run_renew`).
/// Typed-only: `+minds/renew` on the line stays silent, as 17g C2h built it,
/// and the service's own words follow on the actor's ordinary output.
pub const RENEW_HANDED: &str = "Handing license {licence} to the renewal service.";
/// Doc 53 unit CL.23: the typed `Rate`'s answer, once the Registry has taken the
/// revision. Typed-only: the Registry's own line is all that `@mind/rate` prints,
/// and it follows on the actor's ordinary output here too.
pub const RATING_HANDED: &str = "Handing {reference} to the Registry for its rating.";
/// Doc 53 unit CL.23: the typed `Claim`'s answer, once the claim is staged.
/// Typed-only: `@mind/claim` prints nothing before its receipt.
pub const CLAIM_HANDED: &str = "Handing your claim to the Registry.";

/// 17g C3a (the C3 plan §2.1, "the `parse → run` split with typed
/// refusals"): a refusal with the word it came from. The line prints `text`
/// (`From<Refusal> for CmdError`, so its bytes are C2's); the typed surfaces
/// answer `MindResponse::Error { code: the word in lower case, message: text
/// }` (`typed::response`). `word` is the constant's own name (`NOT_OPEN`,
/// `NO_OFFER_AT`, ...), which the `word!` macro takes from the constant
/// itself; a refusal that is not a word (the `+minds` help, `@mind/publish`'s
/// usage line) is `REFUSED`.
///
/// An accept's offer listing after `NO_OFFER_AT` / `NO_CHARTER_OFFER_AT`
/// (`trade::AcceptPlan::Refuse`) is carried in `text` as its lines joined
/// with `\n`: the line command prints them as the refusal then info lines
/// (`trade::accept`), and the typed reply keeps the first line alone.
#[derive(Clone, Debug, PartialEq, Eq)]
pub(in crate::minds) struct Refusal {
    pub(super) word: &'static str,
    pub(super) text: String,
}
impl Refusal {
    pub(in crate::minds) fn of(word: &'static str, text: impl Into<String>) -> Self {
        Self {
            word,
            text: text.into(),
        }
    }
    /// `NOT_OPEN`, the refusal of every form without its composed read.
    pub(in crate::minds) fn not_open() -> Self {
        Self::of("NOT_OPEN", NOT_OPEN)
    }
    /// A refusal that is not one of the words (`REFUSED`).
    pub(in crate::minds) fn usage(text: impl Into<String>) -> Self {
        Self::of(REFUSED, text)
    }
}
/// The text, as the line prints it.
impl std::fmt::Display for Refusal {
    fn fmt(&self, formatter: &mut std::fmt::Formatter<'_>) -> std::fmt::Result {
        formatter.write_str(&self.text)
    }
}
impl std::error::Error for Refusal {}
impl From<Refusal> for CmdError {
    fn from(refusal: Refusal) -> Self {
        CmdError::msg(refusal.text)
    }
}

/// The word of a refusal that is not one of the constants here.
pub(super) const REFUSED: &str = "REFUSED";

/// 17g C3a: what a staged or answered command tells the actor. The line
/// prints it (`market_commands::print`); the typed surfaces answer
/// `MindResponse::Staged { line }` or `Shown { lines }`.
#[derive(Clone, Debug, PartialEq, Eq)]
pub(super) enum Outcome {
    /// The request line of a staged submission (or of a hand-off, the typed
    /// renewal's `RENEW_HANDED`); the outcome follows on the actor's output.
    Staged(String),
    /// Lines answered with nothing submitted (an accept without a price).
    Shown(Vec<String>),
}

/// 17g C3a: `Refusal::of` named by the constant itself, so a refusal's word
/// can never drift from its text: `word!(NO_LICENCE, &[("licence", ..)])`,
/// `word!(BUSY)`, and `word!(named::NO_OFFER, ..)` for the named buyer's
/// words.
macro_rules! word {
    (named::$word:ident, $values:expr) => {
        $crate::minds::market_commands::words::Refusal::of(
            stringify!($word),
            $crate::minds::market_commands::words::fill(
                $crate::minds::market_commands::words::named::$word,
                $values,
            ),
        )
    };
    ($word:ident) => {
        $crate::minds::market_commands::words::Refusal::of(
            stringify!($word),
            $crate::minds::market_commands::words::$word,
        )
    };
    ($word:ident, $values:expr) => {
        $crate::minds::market_commands::words::Refusal::of(
            stringify!($word),
            $crate::minds::market_commands::words::fill(
                $crate::minds::market_commands::words::$word,
                $values,
            ),
        )
    };
}
pub(in crate::minds) use word;

/// `template` with each `{key}` replaced by its value, in one pass over the
/// template, so text the player typed is never itself substituted. 17g C2c:
/// `{key:<n}` pads the value with spaces on the right to n characters and
/// `{key:>n}` on the left; a longer value is never cut here (the caller cuts
/// names first).
pub(crate) fn fill(template: &str, values: &[(&str, &str)]) -> String {
    let mut out = String::with_capacity(template.len());
    let mut rest = template;
    while let Some(open) = rest.find('{') {
        let (before, tail) = rest.split_at(open);
        out.push_str(before);
        let value = tail.find('}').and_then(|close| {
            let field = tail.get(1..close)?;
            let (key, pad) = match field.split_once(':') {
                Some((key, spec)) => (key, Some(spec)),
                None => (field, None),
            };
            let (_, value) = values.iter().find(|(name, _)| *name == key)?;
            let value = match pad {
                None => (*value).to_owned(),
                Some(spec) => padded(value, spec)?,
            };
            Some((value, close))
        });
        match value {
            Some((value, close)) => {
                out.push_str(&value);
                rest = tail.get(close + 1..).unwrap_or_default();
            }
            None => {
                out.push('{');
                rest = tail.get(1..).unwrap_or_default();
            }
        }
    }
    out.push_str(rest);
    out
}

/// `value` padded to the width `spec` names: `<n` on the right, `>n` on the
/// left, in characters. Any other spec is not a fill.
fn padded(value: &str, spec: &str) -> Option<String> {
    let (left, width) = match spec.split_at_checked(1)? {
        ("<", width) => (false, width),
        (">", width) => (true, width),
        _ => return None,
    };
    let width: usize = width.parse().ok()?;
    let gap = " ".repeat(width.saturating_sub(value.chars().count()));
    Some(if left {
        format!("{gap}{value}")
    } else {
        format!("{value}{gap}")
    })
}

/// `name` cut to `limit` characters.
pub(crate) fn cut(name: &str, limit: usize) -> String {
    name.chars().take(limit).collect()
}
