//! **What each place of the lane is, and why a pilot goes there**: the texts of
//! `content/places.json`, by location id. `port.passage`, `body.ground` and `sky.chart` send them,
//! `+ship/plan` and `+chart/ground` print them, and `help travel-places` has them all.
//!
//! The file is compiled in, so a world that runs gets a new text with the server and nobody applies
//! a pack. A place that a builder adds has no text here, and is shown as it was without one.

use std::collections::BTreeMap;
use std::sync::LazyLock;

use mush_core::{CanonicalId, World};
use serde::{Deserialize, Serialize};

const PLACES_JSON: &str = include_str!("../../content/places.json");

/// What a pilot is told of one place. It is the same for everybody.
#[derive(Debug, Deserialize, Serialize)]
#[serde(deny_unknown_fields)]
pub(crate) struct PlaceText {
    /// What it is in a few words, for a row of a list. No full stop.
    pub(crate) kind: String,
    /// What it is.
    pub(crate) about: String,
    /// Why one goes there.
    pub(crate) why: String,
}

static PLACES: LazyLock<BTreeMap<String, PlaceText>> = LazyLock::new(|| {
    serde_json::from_str(PLACES_JSON).unwrap_or_else(|error| {
        tracing::error!(%error, "tacsim: content/places.json does not read");
        BTreeMap::new()
    })
});

/// The text of the place whose location id is `location`, or `None` when it has none.
pub(crate) fn text_of(location: &CanonicalId) -> Option<&'static PlaceText> {
    PLACES.get(location.as_str())
}

/// [`text_of`] the port or mining site whose venue word is `venue`.
pub(crate) fn text_of_venue(w: &World, venue: &str) -> Option<&'static PlaceText> {
    crate::port::market::ports(w)
        .into_iter()
        .find(|(_, def, _)| def.venue.as_str() == venue)
        .and_then(|(_, def, _)| text_of(&def.location))
}

#[cfg(test)]
mod tests {
    use std::collections::BTreeSet;

    use super::*;
    use crate::pack::{PackEntry, RulesPack};
    use crate::port::def::{PortDef, Tenure};

    type TestResult = Result<(), Box<dyn std::error::Error>>;

    fn lane() -> Result<RulesPack, Box<dyn std::error::Error>> {
        Ok(crate::pack::load_pack(
            crate::definitions::content::LANE_JSON,
        )?)
    }

    fn port_at<'a>(lane: &'a RulesPack, place: &str) -> Result<&'a PortDef, String> {
        let mut ports = lane.entries().values().filter_map(|entry| match entry {
            PackEntry::Port(def) => Some(def),
            _ => None,
        });
        ports
            .find(|def| def.location.as_str() == place)
            .ok_or_else(|| format!("no port at {place}"))
    }

    fn text(place: &str) -> Result<&'static PlaceText, String> {
        PLACES.get(place).ok_or_else(|| format!("no text: {place}"))
    }

    /// Every location of the lane has a text and every text a location. A row of a list has room for
    /// `kind`, and no text has a word that the game does not use.
    #[test]
    fn every_place_of_the_lane_has_a_text_that_fits() -> TestResult {
        let lane = lane()?;
        let places: BTreeSet<&str> = lane
            .entries()
            .iter()
            .filter(|(_, entry)| matches!(entry, PackEntry::Location(_)))
            .map(|(id, _)| id.as_str())
            .collect();
        let told: BTreeSet<&str> = PLACES.keys().map(String::as_str).collect();
        check_eq!(told, places);
        check_eq!(told.len(), 14);
        for (place, text) in PLACES.iter() {
            let PlaceText { kind, about, why } = text;
            check!((1..=40).contains(&kind.chars().count()), "{place}: {kind}");
            check!(!kind.ends_with('.'), "{place}: {kind}");
            for (words, most) in [(about, 240), (why, 160)] {
                check!(
                    (1..=most).contains(&words.chars().count()),
                    "{place}: {words}"
                );
                check!(words.ends_with('.'), "{place}: {words}");
            }
            for words in [kind, about, why] {
                check!(!words.to_lowercase().contains("weapon"), "{place}: {words}");
                check!(!words.contains('\n'), "{place}: {words}");
            }
        }
        Ok(())
    }

    /// Whom a phrase of a `why` says deals in a good.
    #[derive(Clone, Copy)]
    enum Deals {
        /// Somebody there sells it.
        Sells,
        /// Somebody there buys it.
        Buys,
        /// Somebody there buys it, for more than anybody at another port.
        BuysDearest,
    }

    /// Every good that a `why` names is dealt in there as the sentence says.
    #[test]
    fn a_text_names_only_goods_that_the_port_deals_in() -> TestResult {
        use Deals::{Buys, BuysDearest, Sells};
        // The words for a good in the texts.
        let words = [
            ("ice", "volatiles"),
            ("metal", "metals"),
            ("alloy", "structural_alloys"),
            ("fittings", "industrial_parts"),
            ("instrument boards", "instrument_boards"),
            ("billet", "carbon_feedstock"),
            ("reaction mass", "propellant"),
        ];
        let said = [
            (
                "ceres_freeport",
                "Buy water ice and metal concentrate",
                Sells,
                &["volatiles", "metals"][..],
            ),
            (
                "ceres_freeport",
                "sell what you mine",
                Buys,
                &["metal_ore", "ice_ore", "carbon_ore", "strategic_ore"],
            ),
            (
                "stickney_yards",
                "buys water ice and metal concentrate",
                Buys,
                &["volatiles", "metals"],
            ),
            (
                "stickney_yards",
                "sells structural alloy",
                Sells,
                &["structural_alloys"],
            ),
            (
                "stickney_yards",
                "The yard sells fittings",
                Sells,
                &["industrial_parts"],
            ),
            (
                "aitken_highport",
                "buys the Belt's ice and metal",
                Buys,
                &["volatiles", "metals"],
            ),
            (
                "aitken_highport",
                "sells alloy and instrument boards",
                Sells,
                &["structural_alloys", "instrument_boards"],
            ),
            (
                "voltaire_anchorage",
                "buy alloy and instrument boards",
                Buys,
                &["structural_alloys", "instrument_boards"],
            ),
            (
                "ligeia_terminal",
                "best prices for alloy and instrument boards",
                BuysDearest,
                &["structural_alloys", "instrument_boards"],
            ),
            (
                "ligeia_terminal",
                "Carbon billet goes the other way",
                Sells,
                &["carbon_feedstock"],
            ),
            (
                "isidis_concession",
                "buys reaction mass",
                Buys,
                &["propellant"],
            ),
        ];
        let lane = lane()?;
        let best_bid = |def: &PortDef, good: &str| {
            let bids = def.vendors.iter().flat_map(|vendor| &vendor.bids);
            bids.filter(|bid| bid.good.as_str() == good)
                .map(|bid| bid.price_major)
                .max()
        };
        for (place, phrase, deals, goods) in said {
            check!(text(place)?.why.contains(phrase), "{place}: {phrase}");
            let def = port_at(&lane, place)?;
            for good in goods {
                let bid = best_bid(def, good);
                let true_there = match deals {
                    Sells => {
                        let mut asks = def.vendors.iter().flat_map(|vendor| &vendor.asks);
                        asks.any(|ask| ask.good.as_str() == *good)
                    }
                    Buys => bid.is_some(),
                    BuysDearest => lane.entries().values().all(|entry| match entry {
                        PackEntry::Port(other) if other.location != def.location => {
                            best_bid(other, good) < bid
                        }
                        _ => true,
                    }),
                };
                check!(true_there, "{place}: {phrase}: {good}");
            }
        }
        // And no `why` of a port names a good that the table above does not hold to the lane.
        for (place, text) in PLACES.iter() {
            if port_at(&lane, place).is_ok_and(|def| def.vendors.is_empty()) {
                continue;
            }
            let why = text
                .why
                .to_lowercase()
                .replace(|c: char| !c.is_alphabetic(), " ");
            let why = format!(" {why} ");
            for (word, good) in words {
                let held = said
                    .iter()
                    .any(|(at, _, _, goods)| at == place && goods.contains(&good));
                let named = why.contains(&format!(" {word} "));
                check!(!named || held, "{place}: {word}");
            }
        }
        Ok(())
    }

    /// Every sentence about the way is true of the lane's routes.
    #[test]
    fn a_text_says_the_way_as_the_routes_have_it() -> TestResult {
        let lane = lane()?;
        let clears = |from: &str| -> Result<Vec<&str>, String> {
            let routes = &port_at(&lane, from)?.routes;
            Ok(routes.keys().map(CanonicalId::as_str).collect())
        };
        // Aitken: none back to Ceres, and the way home by Deimos and Stickney.
        let aitken = &text("aitken_highport")?.why;
        check!(
            aitken.contains("no direct way back to Ceres: the way home is by Deimos and Stickney")
        );
        check_eq!(clears("aitken_highport")?, ["deimos", "titan"]);
        check_eq!(clears("voltaire_anchorage")?, ["stickney"]);
        check!(clears("stickney_yards")?.contains(&"ceres"));
        check!(
            text("voltaire_anchorage")?
                .why
                .contains("Phobos is a short hop")
        );
        // Kirkwood: a route from Ceres to Stickney calls there.
        check_eq!(
            text("kirkwood_depot")?.why,
            "A stop on the way between Ceres and Mars."
        );
        for (from, to) in [("ceres_freeport", "stickney"), ("stickney_yards", "ceres")] {
            let routes = &port_at(&lane, from)?.routes;
            let calls = routes.iter().filter(|(venue, _)| venue.as_str() == to);
            let calls = calls.flat_map(|(_, routes)| routes);
            let mut places =
                calls.flat_map(|route| crate::port::passage::waypoints_of(&lane, route));
            check!(places.any(|place| place.as_str() == "kirkwood_depot"));
        }
        Ok(())
    }

    /// Who holds Isidis can change while a world runs, and the duty with it. The text says what
    /// each holder takes, as the lane's terms have it.
    #[test]
    fn the_text_of_isidis_is_true_under_either_holder() -> TestResult {
        let why = &text("isidis_concession")?.why;
        check!(why.contains(
            "The Freeport takes no duty on Belt cargo sold here; if the Republic holds the place, it does."
        ));
        let lane = lane()?;
        let mut rows = lane.entries().values().flat_map(|entry| match entry {
            PackEntry::Regions(def) => def.rows.as_slice(),
            _ => &[],
        });
        let isidis = rows.find(|row| {
            let mut places = row.places.iter();
            places.any(|place| place.as_str() == "isidis_concession")
        });
        let terms = &isidis.ok_or("no region of Isidis")?.terms;
        let duty = |tag: &str| -> Result<_, Box<dyn std::error::Error>> {
            let row = terms.get(&CanonicalId::new(tag)?);
            Ok(row.map_or(0, |row| row.import_duty_permille))
        };
        check_eq!(duty("freeport")?, 0);
        check!(duty("republic")? > 0);
        Ok(())
    }

    /// What a text says of a mining site holds under every key of the geology, and of its tenure.
    #[test]
    fn a_text_says_of_the_ground_what_the_lane_has() -> TestResult {
        let lane = lane()?;
        let site = |place: &str| -> Result<_, String> {
            let def = port_at(&lane, place)?;
            def.site.as_ref().ok_or_else(|| format!("no site: {place}"))
        };
        let tenures = |place: &str| -> Result<Vec<Tenure>, String> {
            let site = site(place)?;
            Ok(('A'..='P')
                .map(|letter| site.block(letter).tenure)
                .collect())
        };
        for (place, phrase, tenure) in [
            (
                "freeport_commons",
                "open to all and never claimed",
                Tenure::Commons,
            ),
            ("rheasilvia_commons", "open to all", Tenure::Commons),
            ("kerwan_floor", "Stony, open ground", Tenure::Open),
            ("ahuna_flank", "Open ground", Tenure::Open),
            ("juling_shadow", "open ground", Tenure::Open),
        ] {
            check!(text(place)?.why.contains(phrase), "{place}");
            check!(tenures(place)?.iter().all(|t| *t == tenure), "{place}");
        }
        // Much of the ore of the Commons is gone.
        let commons = site("freeport_commons")?;
        check!(('A'..='P').all(|letter| commons.block(letter).worked_permille >= 400));
        // Occator holds the four blocks in the middle of the Rim. The rest is open, in the same
        // province as the Commons on the crater floor, and one word better than it.
        let rim = site("occator_rim")?;
        for letter in 'A'..='P' {
            let block = rim.block(letter);
            if "FGJK".contains(letter) {
                check_eq!(block.holder.map(CanonicalId::as_str), Some("occator"));
            } else {
                check_eq!(block.tenure, Tenure::Open, "{letter}");
                check!(block.prospectivity > commons.block(letter).prospectivity);
            }
        }
        let geologies = crate::surface::lane_geologies(&lane);
        let geologies: Vec<_> = geologies.into_iter().collect::<Result<_, _>>()?;
        let ceres = geologies
            .iter()
            .find(|geology| geology.body.as_str() == "ceres")
            .ok_or("no geology of Ceres")?;
        let province = |place: &str| -> Result<(u32, u32), Box<dyn std::error::Error>> {
            match lane.entry(&CanonicalId::new(place)?) {
                Some(PackEntry::Location(at)) => Ok(crate::port::site::site_province(at, ceres)?),
                _ => Err(format!("no location: {place}").into()),
            }
        };
        check_eq!(province("occator_rim")?, province("freeport_commons")?);
        // Vesta's metal is never below fair, under any key.
        check!(
            text("rheasilvia_commons")?
                .why
                .contains("never surveyed below fair")
        );
        let vesta = serde_json::to_value(lane.entry(&CanonicalId::new("vesta")?))?;
        let metals = vesta.pointer("/def/geology/province/metals");
        let metals = metals
            .and_then(serde_json::Value::as_object)
            .ok_or("no metals")?;
        check_eq!(metals.keys().collect::<Vec<_>>(), ["fair", "rich"]);
        // The Reach is the one site of double width.
        check!(
            text("urvara_reach")?
                .about
                .contains("twice the width of any other")
        );
        for (path, _) in crate::definitions::content::WIDE_SITE_SOURCES {
            check!(path.contains("urvara_reach"), "{path}");
        }
        Ok(())
    }

    /// A place that the file does not have, as one that a builder adds, has no text.
    #[test]
    fn an_unknown_place_has_no_text() -> TestResult {
        check!(text_of(&CanonicalId::new("a_new_port")?).is_none());
        check_eq!(
            serde_json::json!(text_of(&CanonicalId::new("a_new_port")?)),
            serde_json::Value::Null
        );
        Ok(())
    }

    /// `help travel-places` has every text, and the pages about travel, ships and mining name it.
    #[test]
    fn the_help_has_every_place() -> TestResult {
        let flat = |page: &str| page.split_whitespace().collect::<Vec<_>>().join(" ");
        let page = flat(include_str!("../../../../docs/help/travel-places.md"));
        for (id, PlaceText { kind, about, why }) in PLACES.iter() {
            let words = format!("{kind}. {about} {why}");
            check!(page.contains(&words), "{id}: {words}");
        }
        for page in [
            include_str!("../../../../docs/help/travel.md"),
            include_str!("../../../../docs/help/ships.md"),
            include_str!("../../../../docs/help/mining.md"),
        ] {
            check!(page.contains("`help travel-places`"));
        }
        Ok(())
    }
}
