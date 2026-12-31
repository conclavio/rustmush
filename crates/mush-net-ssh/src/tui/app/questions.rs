//! **The questions of the game** (interface plan I10): a yes or no, a choice, a target or a text. Esc never answers. It
//! sets the question aside, which then waits with its deadline until the player opens it again, and one key says that the
//! player does not answer. A question takes no key from a player who is writing.

use super::*;
use std::time::Duration;

/// The most rows of options that stand in the window at once.
const OPTION_ROWS: usize = 12;

/// How long a question that opened by itself takes no answer. The keys that are on their way are for the screen behind: `n`
/// walks there, and a digit opens another screen.
const UNREAD: Duration = Duration::from_millis(500);

/// What says that an answer is longer than the engine takes, which would drop it without a word.
const TOO_LONG: &str = "That is too long for the game. Shorten it.";

/// The question on the screen.
#[derive(Clone, Copy, Debug, PartialEq)]
pub(super) struct ShownQuestion {
    id: u64,
    /// The option that Enter takes. None until the player goes to one, for they may have pressed Enter for the box.
    pick: Option<usize>,
    /// The number that is being typed, where the options have more than one digit.
    typed: usize,
    /// When it opened by itself. None for one that the player opened.
    came_at: Option<Instant>,
}

impl ShownQuestion {
    fn new(id: u64) -> Self {
        Self {
            id,
            pick: None,
            typed: 0,
            came_at: None,
        }
    }

    fn by_itself(id: u64) -> Self {
        Self {
            came_at: Some(Instant::now()),
            ..Self::new(id)
        }
    }

    fn is_unread(&self) -> bool {
        self.came_at.is_some_and(|came| came.elapsed() < UNREAD)
    }

    /// The next digit of the number of an option. A number that no option has begins anew with its last digit.
    fn type_digit(&mut self, digit: usize, options: usize) {
        let longer = self.typed.saturating_mul(10).saturating_add(digit);
        let number = [longer, digit]
            .into_iter()
            .find(|n| (1..=options).contains(n));
        self.typed = number.unwrap_or(0);
        self.pick = number.map(|n| n - 1).or(self.pick);
    }

    fn step(&mut self, down: bool, options: usize) {
        self.typed = 0;
        self.pick = match self.pick {
            _ if options == 0 => None,
            None if down => Some(0),
            None => Some(options - 1),
            Some(at) if down => Some((at + 1).min(options - 1)),
            Some(at) => Some(at.saturating_sub(1)),
        };
    }
}

impl TuiApp {
    /// The question that has the keys: not while the box holds an answer, or the game asks for a password.
    fn shown_question(&self) -> Option<&TuiRequest> {
        let is_free = self.answering.is_none() && self.input_mode == InputMode::Normal;
        let shown = self.shown_question.filter(|_| is_free)?;
        self.requests
            .iter()
            .find(|question| question.id == shown.id)
    }

    pub(super) fn question_shown(&self) -> bool {
        self.shown_question().is_some()
    }

    /// Whether the player is writing, or has left a line unfinished. Then a new question only says that it is there.
    fn is_writing(&self) -> bool {
        self.mode == Mode::Input
            || self.draft.is_some()
            || self.input_mode != InputMode::Normal
            || self.answering.is_some()
            || self.palette.is_some()
            || self.workshop.open
            || self.market.form_open()
            || self.avatar_modal.open
            || self.port_walk.is_writing()
    }

    /// A question of the game. One that was sent before is changed where it stands, and never takes the place of the one
    /// on the screen.
    pub(super) fn receive_question(&mut self, question: TuiRequest) {
        let id = question.id;
        if let Some(held) = self.requests.iter_mut().find(|held| held.id == id) {
            if held.options != question.options
                && let Some(shown) = self.shown_question.as_mut().filter(|it| it.id == id)
            {
                *shown = ShownQuestion::by_itself(id);
            }
            let kept = std::mem::take(&mut held.kept);
            *held = TuiRequest { kept, ..question };
            return;
        }
        // The engine opens no more than these for one player.
        if self.requests.len() >= MAX_OPEN_REQUESTS_PER_SUBJECT {
            return;
        }
        // The world counts its questions from one again when it restarts.
        if self.shown_question.is_some_and(|shown| shown.id == id) {
            self.shown_question = None;
        }
        let asks = question.prompt.to_plain_text();
        self.requests.push_back(question);
        if self.question_shown() {
            return;
        }
        if self.is_writing() {
            self.push_local_line(&format!("A question waits (Ctrl-L): {asks}"));
        } else {
            self.shown_question = Some(ShownQuestion::by_itself(id));
        }
    }

    /// The player has looked at the question that opened by itself.
    #[cfg(test)]
    pub(super) fn read_the_question(&mut self) {
        if let Some(shown) = &mut self.shown_question {
            shown.came_at = None;
        }
    }

    /// Drops the questions whose time is over. True when one of them was on the screen.
    ///
    /// The engine drops them too and says nothing, so the clock is all that a client has.
    pub(super) fn evict_expired_requests(&mut self, now_s: i64) -> bool {
        let now_ms = u64::try_from(now_s.saturating_mul(1000)).unwrap_or(0);
        let was_shown = self.question_shown();
        let before = self.requests.len();
        let is_over = |deadline: u64| deadline <= now_ms;
        self.requests
            .retain(|it| !it.deadline_ms.is_some_and(is_over));
        if self.requests.len() < before {
            self.push_local_line("The time for a question of the game is over.");
        }
        was_shown && !self.question_shown()
    }

    /// Opens a question that waits, by the player's own key: the one with the nearest deadline, or the one after the
    /// question on the screen.
    pub(super) fn open_question(&mut self) {
        self.evict_expired_requests(self.now());
        let shown = self.shown_question().map(|question| question.id);
        let mut waiting: Vec<(u64, u64)> = self
            .requests
            .iter()
            .map(|it| (it.deadline_ms.unwrap_or(u64::MAX), it.id))
            .collect();
        // Those of one deadline stand in the order in which they came.
        waiting.sort_by_key(|(deadline, _)| *deadline);
        let at = waiting.iter().position(|(_, id)| Some(*id) == shown);
        let next = at.map_or(0, |at| (at + 1) % waiting.len());
        self.shown_question = waiting.get(next).map(|(_, id)| ShownQuestion::new(*id));
    }

    /// The question goes on waiting, and has the keys no more.
    fn set_question_aside(&mut self) {
        self.shown_question = None;
        self.push_local_line("The question waits. Ctrl-L opens it again.");
    }

    /// The line for the status row while a question waits that is not on the screen.
    pub(super) fn question_notice(&self) -> Option<String> {
        let answered = self.answering.as_ref().map(|(id, _)| *id);
        let waiting = self.requests.iter().filter(|it| Some(it.id) != answered);
        match waiting.count() {
            _ if self.question_shown() => None,
            0 => None,
            1 => Some("1 question waits (Ctrl-L)".to_owned()),
            count => Some(format!("{count} questions wait (Ctrl-L)")),
        }
    }

    pub(super) fn question_notice_span(&self) -> Option<Span<'static>> {
        let bold = Style::default().add_modifier(Modifier::BOLD);
        let words = self.question_notice()?;
        Some(Span::styled(words, bold.add_modifier(Modifier::REVERSED)))
    }

    /// A key while a question is on the screen: `y` and `n`, a number or an arrow and Enter for a choice, Enter for the
    /// box of an answer. Esc sets it aside, and `X` or Ctrl-X tells the game that there is no answer: Ctrl-X alone where the
    /// answer is written, for that can begin with an X.
    pub(super) fn request_key(&mut self, key: Key, r: &mut InputResult) {
        let Some((question, mut shown)) = self.shown_question().zip(self.shown_question) else {
            return;
        };
        let (id, epoch, kind) = (question.id, question.epoch.clone(), question.kind);
        let options = question.options.len();
        let is_written = matches!(kind, RequestKind::Target | RequestKind::Text);
        let mut chosen = None;
        match (kind, key) {
            (_, Key::Esc) => return self.set_question_aside(),
            _ if shown.is_unread() => {
                r.redraw = false;
                return;
            }
            (_, Key::Ctrl('x')) => chosen = Some(RespondChoice::Cancel),
            (_, Key::Char('X')) if !is_written => chosen = Some(RespondChoice::Cancel),
            (RequestKind::Confirm, Key::Char('y' | 'Y')) => {
                chosen = Some(RespondChoice::Confirm(true));
            }
            (RequestKind::Confirm, Key::Char('n' | 'N')) => {
                chosen = Some(RespondChoice::Confirm(false));
            }
            (RequestKind::Choice, Key::Up | Key::Down) => shown.step(key == Key::Down, options),
            (RequestKind::Choice, Key::Char(c)) if c.is_ascii_digit() => {
                shown.type_digit(usize::from(c as u8 - b'0'), options);
                // A digit is the whole number where there are no more than nine.
                let pick = shown.pick.filter(|_| options <= 9 && shown.typed > 0);
                chosen = pick.map(|at| RespondChoice::Choose(question.options[at].id.clone()));
            }
            (RequestKind::Choice, Key::Enter) if shown.pick.is_some() => {
                let picked = shown.pick.and_then(|at| question.options.get(at));
                chosen = picked.map(|option| RespondChoice::Choose(option.id.clone()));
            }
            (RequestKind::Target | RequestKind::Text, Key::Enter) => {
                let kept = question.kept.clone();
                return self.open_answer_box(id, epoch, &kept);
            }
            _ => {
                r.redraw = false;
                return;
            }
        }
        match chosen {
            Some(choice) => {
                if r.push_respond((id, epoch, choice)) {
                    self.drop_question(id);
                }
            }
            None => self.shown_question = Some(shown),
        }
    }

    /// The question is answered. Another one waits for its own key, or a key that is pressed twice would answer it too.
    fn drop_question(&mut self, id: u64) {
        self.requests.retain(|question| question.id != id);
        self.shown_question = None;
    }

    /// The box takes the answer. A line that was in it comes back later.
    fn open_answer_box(&mut self, id: u64, epoch: String, kept: &str) {
        if self.mode == Mode::Input && !self.line.is_empty() {
            self.draft = Some(self.line.text());
        }
        self.answering = Some((id, epoch));
        self.palette = None;
        self.line.set(kept);
        self.mode = Mode::Input;
    }

    /// The box holds an answer no more, and nothing is sent: the question waits, with what was written of its answer.
    /// True when there was one.
    ///
    /// Every way out of that box but the answer itself goes through here. `answering` gates the keys and the window of
    /// the questions, so one that is left behind would take the next line of the player for an answer.
    pub(super) fn set_answer_aside(&mut self) -> bool {
        let Some((id, _)) = self.answering.take() else {
            return false;
        };
        let written = self.line.text();
        self.line.clear();
        if let Some(question) = self.requests.iter_mut().find(|it| it.id == id) {
            question.kept = written;
            self.set_question_aside();
        }
        true
    }

    /// The line in the box is the answer to the question that it was opened for. An empty one is none.
    pub(super) fn send_answer(&mut self, line: String, r: &mut InputResult) {
        if line.trim().is_empty() {
            self.set_answer_aside();
        } else if line.len() > mush_proto::MAX_REQUEST_TEXT_BYTES {
            // The words stay in the box, and the question waits.
            self.line.set(&line);
            self.push_local_line(TOO_LONG);
        } else if let Some((id, epoch)) = self.answering.take() {
            r.push_respond((id, epoch, RespondChoice::Text(line)));
            self.drop_question(id);
        }
    }

    pub(super) fn draw_question(&self, frame: &mut Frame<'_>, area: Rect) {
        let Some((question, shown)) = self.shown_question().zip(self.shown_question) else {
            return;
        };
        let w = area.width.min(64);
        if area.height < 3 || w < 10 {
            return;
        }
        let width = usize::from(w - 2);
        let bold = Style::default().add_modifier(Modifier::BOLD);
        let prompt = Span::styled(sanitize(&question.prompt.to_plain_text()), bold);
        let mut lines: Vec<Line<'static>> = wrap_spans(&[prompt], width)
            .into_iter()
            .map(Line::from)
            .collect();
        lines.push(Line::from(""));
        let mut keys = Vec::new();
        match question.kind {
            RequestKind::Confirm => lines.push(Line::from("y  yes      n  no")),
            RequestKind::Choice => {
                let count = question.options.len();
                let digits = count.to_string().len();
                // The frame, the lines above and the four below them.
                let room = usize::from(area.height).saturating_sub(lines.len() + 6);
                let rows = OPTION_ROWS.min(room.max(1));
                let first = shown.pick.map_or(0, |at| (at + 1).saturating_sub(rows));
                let options = question.options.iter().enumerate();
                for (at, option) in options.skip(first).take(rows) {
                    let is_picked = shown.pick == Some(at);
                    let mark = if is_picked { "> " } else { "  " };
                    let row = format!("{mark}{:>digits$}  {}", at + 1, sanitize(&option.label));
                    let style = if is_picked { bold } else { Style::default() };
                    lines.push(Line::styled(row, style));
                }
                if count > rows {
                    let last = (first + rows).min(count);
                    keys.push(format!("{} to {last} of {count}", first + 1));
                }
                keys.push(if count > 9 {
                    "Type the number, or use Up and Down, then Enter".to_owned()
                } else {
                    "A number answers, or Up and Down, then Enter".to_owned()
                });
            }
            RequestKind::Target | RequestKind::Text => {
                keys.push("Enter  type your answer".to_owned());
            }
        }
        keys.push("Esc    later: the question waits, and Ctrl-L opens it again".to_owned());
        let no_answer = match question.kind {
            RequestKind::Target | RequestKind::Text => "Ctrl-X",
            RequestKind::Confirm | RequestKind::Choice => "X     ",
        };
        keys.push(format!(
            "{no_answer} Do not answer (the game decides for you)"
        ));
        if self.requests.len() > 1 {
            keys.push("Ctrl-L the next question".to_owned());
        }
        lines.extend(keys.iter().map(|key| Line::from(dim_span_owned(key))));
        let h = u16::try_from(lines.len() + 2)
            .unwrap_or(u16::MAX)
            .min(area.height);
        let rect = Rect {
            x: area.x + (area.width - w) / 2,
            y: area.y + (area.height - h) / 2,
            width: w,
            height: h,
        };
        frame.render_widget(Clear, rect);
        let title = match self.requests.len() {
            0 | 1 => "the game asks".to_owned(),
            count => format!("the game asks (1 of {count})"),
        };
        let block = Block::default().borders(Borders::ALL).title(title);
        frame.render_widget(Paragraph::new(Text::from(lines)).block(block), rect);
    }
}
