//! **The filed sailing plan on the Sailing tab** of the port drawer (doc 53 unit CL.33): what it says and
//! what it does next. Its steps are a list of the Exchange desk, which `o` opens.

use super::super::exchange_desk::ExchangeTab;
use super::super::port_feeds::{Gate, SectionView, section_lines};
use super::super::render::wrap_spans;
use super::super::sailing_plan::SailingPlan;
use super::super::voyage_legs::{self, LegLine};
use super::*;

/// What the feed says of the plan, as it was before the last paint: the keys act on what was drawn.
#[derive(Clone, Debug, Default)]
pub(super) struct FiledPlan {
    plan: SailingPlan,
    /// It may lack what was filed since.
    old: bool,
    /// Why there is none to show, or that this one may be out of date.
    pub(super) notes: Vec<Line<'static>>,
    /// The passages of the player's ships, leg by leg.
    legs: Vec<LegLine>,
    /// The last end of a leg that has passed and was asked about.
    legs_asked: Option<i64>,
}

impl FiledPlan {
    pub(super) fn observe(&mut self, view: &SectionView, now: i64) {
        self.plan = SailingPlan::read(view);
        self.old = matches!(view, SectionView::Data(section) if section.old);
        self.legs = voyage_legs::lines(view, now);
        self.notes = section_lines(view, "o, then r", |_| Vec::new());
    }

    pub(super) fn departs(&self) -> bool {
        self.plan.departs
    }

    /// [`SailingPlan::leaves_at_once`], of a plan that is not old.
    pub(super) fn leaves_at_once(&self) -> Option<bool> {
        self.plan.leaves_at_once().filter(|_| !self.old)
    }

    /// The first lines of the plan.
    pub(super) fn lines(&self, width: usize) -> Vec<Line<'static>> {
        let words = [&self.plan.title, &self.plan.next_due];
        let words = words.into_iter().filter(|line| !line.is_empty());
        let style = Style::default().fg(Color::Yellow);
        words
            .map(|line| Line::styled(truncate_str(line, width), style))
            .collect()
    }

    /// The passages, leg by leg.
    pub(super) fn leg_lines(&self, width: usize) -> Vec<Line<'static>> {
        let lines = self.legs.iter().flat_map(|(line, warns)| {
            let color = if *warns { Color::LightRed } else { Color::Gray };
            let line = Span::styled(line.clone(), Style::default().fg(color));
            wrap_spans(&[line], width)
        });
        lines.map(Line::from).collect()
    }
}

impl PortWalkState {
    /// Whether to ask for the ships again, once when the time of a leg has passed, and whether the legs on
    /// the Sailing tab read anew.
    pub fn legs_tick(&mut self, view: &SectionView, now: i64) -> (bool, bool) {
        if self.drawer != Some(PortDrawerKind::Sailing) {
            return (false, false);
        }
        let over = voyage_legs::ran_out(view, now);
        let ask = over > self.filed.legs_asked;
        if ask {
            self.filed.legs_asked = over;
        }
        (ask, voyage_legs::lines(view, now) != self.filed.legs)
    }

    /// Pause, Resume or Clear, when the server lets the player: the drawer says why not.
    pub(super) fn act_on_plan(&mut self, label: &str, out: &mut WalkKeyOutcome) {
        let act = self.filed.plan.acts.iter().find(|act| act.label == label);
        let not = "The filed sailing plan has nothing to do that with now.".to_owned();
        match act.map(|act| (act.open(), &act.gate)) {
            Some((Some(command), _)) => {
                let command = command.to_owned();
                out.refresh_trade = true;
                self.push_drawer_log(format!("> {command}"));
                out.commands.push(command);
            }
            Some((None, Gate::Shut(why))) => {
                let line = format!("[Sailing] {label}: {why}");
                self.push_drawer_log(line);
            }
            _ => self.push_drawer_log(format!("[Sailing] {label}: {not}")),
        }
    }

    /// `P` sets the plan going again on its second press, since a departure on it leaves by itself then. When it cannot,
    /// the drawer says why on the first.
    pub(super) fn resume_plan(&mut self, now: Instant, out: &mut WalkKeyOutcome) {
        let mut acts = self.filed.plan.acts.iter();
        let command = acts
            .find(|act| act.label == "Resume")
            .and_then(|act| act.open())
            .map(str::to_owned);
        let arm_key = "sailing:resume";
        let Some(command) = command else {
            self.let_go_of_the_first();
            self.act_on_plan("Resume", out);
            return;
        };
        if self.is_held_down(arm_key, now) {
            return;
        }
        if self.is_second(arm_key, now) {
            self.act_on_plan("Resume", out);
        } else {
            self.ask_again(arm_key.to_owned(), "", "P", &command, now);
        }
    }

    /// Whether `count` more steps can be filed. The drawer says why not.
    pub(super) fn has_room_in_plan(&mut self, count: u64) -> bool {
        let why = self.filed.plan.why_not_filed(count);
        if let Some(why) = &why {
            self.push_drawer_log(format!("[Sailing] Not filed. {why}"));
        }
        why.is_none()
    }

    #[cfg(test)]
    pub fn read_a_plan(&mut self) {
        self.filed.plan = super::super::sailing_plan::tests::a_plan_that_runs();
    }

    pub(super) fn open_plan(out: &mut WalkKeyOutcome) {
        out.open_list = Some((ExchangeTab::Plan, None));
    }
}
