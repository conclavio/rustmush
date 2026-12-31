//! **The acts that spend or end something** (doc 53, ruling Q-53-7 and unit CL.11). The server marks
//! them here, and each client asks for a second press in its own way before one of them goes out from
//! a button, a chip, a card or the palette. A line that the player typed is no press.
//!
//! The terminal reads this table. The web and Unity read the same rows from
//! `web/src/lib/tacsim/reference.json`, which `crates/tacsim/src/client_reference.rs` writes. All three
//! are held to the lines of `web/src/lib/fixtures/act_lines.json`.
//!
//! A departure is here by the owner's ruling of 2026-12-26: nobody can call her back.
//!
//! Not here, because the line alone does not tell: an act that spends or ends something only at times,
//! such as `+seat/activate` while another seat is held, or a sailing plan filed whole that buys or departs.
//! The desk that shows it knows, and asks. Not here either: what a pilot does in a fight or at the helm,
//! which acts at once. Only `+helm/autopilot` is, because it begins a passage, and `+helm/decouple`, because
//! it ends one: off a passage the server refuses it, so nobody is asked in free flight or in a fight.

use serde::Serialize;

/// What such an act does.
#[derive(Clone, Copy, Debug, PartialEq, Eq, Serialize)]
#[serde(rename_all = "lowercase")]
pub enum ActKind {
    /// It costs money, reserves it, or binds the player to a debt.
    Spending,
    /// It cannot be undone, or it gives something up.
    Ending,
}

/// One row of the table.
#[derive(Clone, Copy, Debug, PartialEq, Eq, Serialize)]
pub struct Act {
    /// The verb with its switches. A slot in the line (`+tv/2`) does not count.
    pub command: &'static str,
    /// The words that come first after it, or nothing when any will do.
    pub words: &'static str,
    /// What the line ends with when it does the act. Without that it only states the terms. Nothing
    /// when the line always does it. After `go` a purchase can still say `max=<minor>` and `to=<vault>`.
    pub ends: &'static str,
    pub kind: ActKind,
    /// What the act does, for a first press that knows no more of it.
    pub says: &'static str,
}

const fn spends(command: &'static str, says: &'static str) -> Act {
    Act {
        command,
        words: "",
        ends: "",
        kind: ActKind::Spending,
        says,
    }
}

const fn gives_up(command: &'static str, says: &'static str) -> Act {
    Act {
        kind: ActKind::Ending,
        ..spends(command, says)
    }
}

impl Act {
    /// Only a line that ends in `go` does it.
    const fn go(self) -> Act {
        Act { ends: "go", ..self }
    }

    /// Only a line that ends in `ends` does it.
    const fn until(self, ends: &'static str) -> Act {
        Act { ends, ..self }
    }

    const fn with(self, words: &'static str) -> Act {
        Act { words, ..self }
    }

    fn is_done_by(&self, line: &str) -> bool {
        let mut words = line.split_whitespace();
        let Some(verb) = words.next() else {
            return false;
        };
        let is_slot = |part: &str| !part.is_empty() && part.bytes().all(|b| b.is_ascii_digit());
        let mut parts = verb.split('/').filter(|part| !is_slot(part));
        let mut wants = self.command.split('/');
        let same_verb = loop {
            match (parts.next(), wants.next()) {
                (None, None) => break true,
                (Some(has), Some(want)) if has.eq_ignore_ascii_case(want) => {}
                _ => break false,
            }
        };
        same_verb
            && self.words.split_whitespace().all(|want| {
                words
                    .next()
                    .is_some_and(|has| has.eq_ignore_ascii_case(want))
            })
            && self.ended_by(line.trim_end())
    }

    fn ended_by(&self, line: &str) -> bool {
        if self.ends != "go" {
            return line.ends_with(self.ends);
        }
        let mut words: Vec<&str> = line.split([' ', '\t', '=']).collect();
        words.retain(|word| !word.is_empty());
        loop {
            match words.as_slice() {
                [.., last] if last.eq_ignore_ascii_case("go") => return true,
                [.., flag, _]
                    if ["max", "to"]
                        .iter()
                        .any(|name| flag.eq_ignore_ascii_case(name)) =>
                {
                    words.truncate(words.len() - 2);
                }
                _ => return false,
            }
        }
    }
}

/// Every act of a player that spends or ends something, by its command.
pub const ACTS: &[Act] = &[
    gives_up("+bay/cancel", "cancels the order of the workshop"),
    spends("+bay/fit", "pays the workshop to fit the part"),
    spends("+bay/order", "pays the workshop for the work"),
    gives_up("+bay/return", "sells what is left of the hull for good"),
    gives_up("+bay/scrap", "breaks the hull up for good"),
    spends(
        "+build/go",
        "builds the proposal, which nobody can withdraw then",
    ),
    gives_up("+build/withdraw", "drops the proposal and its request"),
    spends("+claim/contest", "pays the fee and contests the claim").go(),
    gives_up("+claim/release", "gives the claim up").go(),
    spends("+claim/renew", "pays the fee for one more term").go(),
    spends("+claim/stake", "pays the fee and stakes the block").go(),
    spends("+coop/buyout", "pays the buyout and takes the ship's title"),
    spends(
        "+coop/enroll",
        "signs on with the Co-op, which takes its share of the trading margin",
    ),
    spends("+coop/refit", "has the yard take the ship for the refit"),
    gives_up(
        "+coop/release",
        "gives the ship back to the Co-op, with the stores aboard",
    ),
    spends("+core/accept", "pays for the core").go(),
    spends("+core/buy", "pays for the core").go(),
    spends("+core/fit", "pays for the fitting").go(),
    gives_up("+core/sell", "sells the core to the shop").go(),
    spends("+debts/pay", "pays the debt"),
    spends("+enduser/apply", "pays the fee of the register").go(),
    spends("+escort/accept", "takes the job, and leaves its bond").go(),
    spends("+escort/post", "posts the job and sets its fee aside").go(),
    gives_up("+escort/withdraw", "withdraws the job").go(),
    spends("+haul/accept", "takes the job, and leaves its bond").go(),
    spends("+haul/post", "posts the job and sets its fee aside").go(),
    gives_up("+haul/withdraw", "withdraws the job").go(),
    gives_up(
        "+helm/autopilot",
        "sets out on the passage, and takes its fuel and stores now",
    ),
    gives_up(
        "+helm/decouple",
        "takes her off her passage, and the course must be set again",
    ),
    gives_up("+helm/run", "runs from the picket, which is an offense"),
    gives_up("+helm/tow", "lets the tow go").with("release"),
    gives_up("+home/leave", "moves you out for good"),
    gives_up("+intel/clear", "clears your own intelligence log"),
    gives_up("+law/report", "files the report, which stands for good").go(),
    spends("+license/buy", "pays for the prospecting license").go(),
    spends("+market/accept", "pays the price of the quote"),
    spends(
        "+market/bid",
        "holds the money for the bid and pays the listing fee",
    ),
    spends("+market/buy", "pays for the goods").go(),
    spends(
        "+market/post",
        "puts it up for sale and pays the listing fee",
    ),
    gives_up(
        "+market/withdraw",
        "takes the listing down, and its fee is not paid back",
    ),
    gives_up("+mine/contest", "contests the claim on the rock"),
    gives_up("+muster/lock", "locks the muster for good"),
    gives_up("+note", "erases the note").until("="),
    gives_up("+party/disband", "ends the party for everybody in it"),
    gives_up("+party/kick", "removes them from the party"),
    gives_up("+party/leave", "leaves the party"),
    gives_up(
        "+passage/cancel",
        "cancels the passage, and the fare goes back",
    ),
    gives_up("+quest/abandon", "gives the quest up for good"),
    gives_up("+quest/decline", "declines the offer for good"),
    gives_up(
        "+relayfleet/consent",
        "records the Postmaster's consent for good",
    )
    .with("yes"),
    spends(
        "+relayfleet/fund",
        "pledges the payments of the Fleet treasury",
    ),
    gives_up(
        "+relayfleet/remove",
        "takes the relay pair out of the cruiser",
    ),
    gives_up(
        "+relaypair/discover",
        "puts the pair in the public chronicle for good",
    ),
    gives_up(
        "+relaypair/stock",
        "takes the starting blanks, which the foundry issues once",
    ),
    spends("+salvage/accept", "takes the job").go(),
    gives_up("+salvage/authorize", "lets them salvage it").go(),
    spends("+salvage/buy", "pays for the hull").go(),
    gives_up("+salvage/claim", "files the salvage claim").go(),
    gives_up("+salvage/contest", "contests the salvage claim").go(),
    gives_up("+salvage/refuse", "refuses the salvage").go(),
    spends("+salvage/retrieve", "posts the job and sets its fee aside").go(),
    gives_up(
        "+seat/leave",
        "gives up your seat, which cannot be accepted again",
    ),
    gives_up(
        "+ship/lift",
        "takes her out now, and nobody can call her back",
    ),
    gives_up(
        "+ship/mind",
        "changes who holds the ship while nobody is linked",
    )
    .go(),
    spends("+ship/order", "buys for the ship at the port's price").with("buy"),
    gives_up("+ship/order", "strikes the whole sailing plan").with("clear"),
    gives_up(
        "+ship/order",
        "puts a departure on the sailing plan, and she leaves by herself when it is due",
    )
    .with("depart"),
    gives_up(
        "+ship/order",
        "sets the sailing plan going again, and a departure on it leaves by itself",
    )
    .with("resume"),
    gives_up(
        "+ship/order",
        "passes over the step for good, and the one after it runs",
    )
    .with("skip"),
    gives_up("+ship/release", "lets the captive go"),
    gives_up(
        "+ship/undock",
        "takes her out now, and nobody can call her back",
    ),
    gives_up(
        "+sortie/discharge",
        "ends the hire and settles the last wage",
    ),
    spends("+sortie/extract", "asks a recovery service to fetch you"),
    spends("+sortie/hire", "hires them at their wage"),
    gives_up("+survey/accept", "takes the survey").go(),
    gives_up("+survey/cancel", "gives the survey up").go(),
    gives_up("+timestop/end", "ends the scene for everybody in it"),
    gives_up("+timestop/leave", "leaves the scene"),
    gives_up("+tv", "drops the load on the ground")
        .with("dump")
        .go(),
    gives_up("+tv", "hands the leased rig back")
        .with("lease return")
        .go(),
    gives_up("+tv", "breaks the rig up for good")
        .with("scrap")
        .go(),
    gives_up("+tv/forget", "strikes your readings").go(),
    spends(
        "+tv/lease",
        "signs the lease, and pays its price and its deposit",
    )
    .go(),
    spends("+works/buy", "pays for the goods of the order"),
    gives_up("+works/cancel", "cancels the order"),
    spends("+works/order", "pays the works for the order"),
    spends("+yard/buy", "pays for the goods of the order"),
    gives_up("+yard/cancel", "cancels the order"),
    spends("+yard/fund", "pays the yard from the treasury"),
    spends("+yard/order", "pays the yard for the order"),
    gives_up(
        "@asset/unassign",
        "takes the thing back from whoever has it",
    ),
    spends(
        "@contract/accept",
        "accepts the contract and puts in your part",
    ),
    gives_up("@contract/agree", "agrees how the contract ends"),
    gives_up(
        "@contract/attest",
        "says for good that the condition is true",
    ),
    gives_up("@contract/cancel", "cancels the contract"),
    gives_up(
        "@contract/dispute",
        "freezes the contract until everybody in it agrees",
    ),
    spends("@econ/approve", "signs for the money"),
    gives_up("@econ/deny", "denies the request"),
    spends("@econ/pay", "pays the money"),
    spends("@hold/capture", "pays out the money that was held"),
    gives_up("@hold/release", "gives the money back that was held"),
    gives_up("@inv/dissolve", "turns the lot into a mere quantity"),
    gives_up("@mail/purge", "empties the trash for good"),
    gives_up("@mind/cancel", "cancels the run"),
    gives_up("@mind/forget", "deletes the run for good"),
    gives_up("@obligation/advance", "makes one payment fall due"),
    gives_up("@obligation/cancel", "forgives the debt"),
    gives_up(
        "@obligation/reinstate",
        "takes payments again, without those that were missed",
    ),
    spends(
        "@op/activate",
        "activates the operation and sets its bond aside",
    ),
    gives_up("@op/resolve", "ends the operation"),
    gives_up("@station/release", "gives up control of the unit"),
    gives_up("@unitgrant/issue", "lends the unit"),
    gives_up("@unitgrant/revoke", "takes the loan back"),
    gives_up("@vault/close", "closes the vault"),
    gives_up("sim", "calls the match off for everybody in it").with("abort"),
    gives_up("sim", "gives the match to the other side").with("concede"),
];

/// The act that `line` does, or `None` when one press sends it.
#[must_use]
pub fn act_of(line: &str) -> Option<&'static Act> {
    ACTS.iter().find(|act| act.is_done_by(line))
}

#[cfg(test)]
mod tests {
    use super::*;

    #[derive(serde::Deserialize)]
    struct Line {
        line: String,
        says: Option<String>,
    }

    #[test]
    fn each_line_is_the_act_that_the_file_says() {
        let lines: Vec<Line> =
            serde_json::from_str(include_str!("../../../web/src/lib/fixtures/act_lines.json"))
                .expect("the lines");
        for Line { line, says } in lines {
            assert_eq!(act_of(&line).map(|act| act.says), says.as_deref(), "{line}");
        }
    }

    #[test]
    fn every_row_is_found_by_its_own_line() {
        for act in ACTS {
            let line = format!("{} {} 7 {}", act.command, act.words, act.ends);
            assert_eq!(act_of(&line), Some(act), "{line}");
        }
    }
}
