using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using TacSim.Net;
using UnityEngine;

namespace TacSim.UI
{
    /// <summary>
    /// The page of a question of the game in the side panel (board Detail-questions): its words whole, its time, and an answer for each
    /// press. Closing it sends nothing. After an answer the next question that waits stands there.
    /// </summary>
    internal sealed class TacSimQuestionPage
    {
        internal const string EmptyLine = "Write an answer first.", TooLong = "That is too long for the game. Shorten it.", NotSent = "Your answer was not sent. Try again.";
        internal const string TimeIsUp = "The time is up. The game went on without your answer.";
        internal const string IsForgotten = "The game was started anew, and does not wait for this answer any more.";
        internal const string NoneLabel = "Do not answer", SendLabel = "Send";
        private const string EscNote = "Esc puts the question back on its card. Nothing is sent.", Decides = "Without an answer the game decides.";
        /// <summary>So many options stand in the foot. More of them would leave the question no room, and scroll under it.</summary>
        private const int MostInFoot = 4;
        private const float TimeGap = 5f, PromptLine = 24f, TimeLine = 17f;
        /// <summary>The air at both ends of a button over the whole width.</summary>
        private const float ButtonPads = 28f;
        /// <summary>The commands of the desk of this page. None of them is a line for the game.</summary>
        private const string Words = "words", None = "none";

        private readonly TacSimQuestions _all;
        private readonly Func<double?> _now;
        private readonly Action _turned;
        private readonly RectTransform _promptBox, _timeBox;
        private readonly TacSimPanelText _prompt, _time, _measure;
        private readonly TacSimTimeBar _bar;
        private readonly Dictionary<string, MushAnswer> _answers = new Dictionary<string, MushAnswer>();
        private bool _wasNotSent;

        /// <param name="panel">Where its parts are made. The panel takes them into its body.</param>
        /// <param name="now">The time of the server, or null.</param>
        /// <param name="turned">Another question stands on the page now, so the card of those that wait shows another one too.</param>
        internal TacSimQuestionPage(TacSimSidePanel panel, Font font, TacSimQuestions all, Func<double?> now, Action turned)
        {
            _turned = turned;
            Panel = panel;
            _all = all;
            _now = now;
            _promptBox = TacSimBarParts.Box(panel.Root, "QuestionPrompt");
            _prompt = new TacSimPanelText(_promptBox, font, 17, PromptLine, TacSimFace.Body, TacSimPalette.Text);
            _timeBox = TacSimBarParts.Box(panel.Root, "QuestionTime");
            _bar = new TacSimTimeBar(_timeBox);
            _time = new TacSimPanelText(_timeBox, font, 12, TimeLine, TacSimFace.Number, TacSimPalette.TextMuted);
            _measure = new TacSimPanelText(panel.Root, font, 14, TimeLine, TacSimFace.Strong, TacSimPalette.Text);
            foreach (var part in new[] { _promptBox, _timeBox, _measure.Text.rectTransform }) part.gameObject.SetActive(false);
        }

        internal TacSimSidePanel Panel { get; }
        /// <summary>The question on the page, or null while it is closed.</summary>
        internal TacSimQuestion On { get; private set; }

        internal void Open(TacSimQuestion one)
        {
            if (one == null) return;
            On = one;
            _wasNotSent = false;
            Panel.Show(Page);
        }

        /// <summary>The panel was closed. The question, and what was written to it, waits on.</summary>
        internal void Closed() => On = null;

        /// <summary>What an act of the page sends.</summary>
        internal void Send(string command)
        {
            if (On == null || !_answers.TryGetValue(command, out var answer)) return;
            if (command == Words) answer = MushAnswer.Words(On.Draft.Trim());
            if (!_all.Answer(On, answer))
            {
                _wasNotSent = true;
                Panel.Redraw();
                return;
            }
            On = _all.Waiting.FirstOrDefault();
            _wasNotSent = false;
            if (On == null)
            {
                Panel.Close();
                return;
            }
            _turned();
            Panel.Redraw();
        }

        private TacSimPanelPage Page()
        {
            var one = On;
            if (one == null) return null;
            bool waits = one.Ended == TacSimQuestion.End.None;
            var all = _all.Waiting;
            int at = Enumerable.Range(0, all.Count).FirstOrDefault(i => all[i] == one);
            _answers.Clear();
            string why = WhyNot(one.Draft);
            return new TacSimPanelPage
            {
                Key = one.Key,
                Head = new TacSimPanelHead
                {
                    Accent = TacSimPanelAccent.Cyan, Kicker = "Question from the game", Title = "A question for you",
                    Line = waits && all.Count > 1 ? $"{at + 1} of {all.Count}" : null,
                },
                Body = column => Body(column, one, waits),
                Foot = column => Foot(column, one, waits),
                Field = !one.WantsWords ? null : new TacSimKitFieldLook
                {
                    Hint = one.Asked.Kind == MushServerRequest.Target ? "a name or #id" : "your answer", Height = 38f,
                    Words = one.Draft,
                    OnEdit = words =>
                    {
                        one.Draft = words;
                        _wasNotSent = false;
                        Panel.Redraw();
                    },
                    OnEnter = words =>
                    {
                        if (!waits) return;
                        if (WhyNot(words) == null) Send(Words);
                        // The words stay, and the player goes on with them.
                        else Panel.Field.Focus();
                    },
                    Beside = Of(one, Words, SendLabel, MushAnswer.Words(null), waits, why),
                },
            };
        }

        private static string WhyNot(string words)
        {
            words = (words ?? string.Empty).Trim();
            return words.Length == 0 ? EmptyLine : Encoding.UTF8.GetByteCount(words) > MushAnswer.MostTextBytes ? TooLong : null;
        }

        /// <summary>One press answers. It is off while the words do not fit, and without a reason once nobody waits for it.</summary>
        private TacSimAct Of(TacSimQuestion one, string command, string label, MushAnswer answer, bool waits, string why = null)
        {
            _answers[command] = answer;
            return new TacSimAct { Id = $"{one.Key}:{command}", Label = label, Command = waits && why == null ? command : null, Reason = waits ? why : null };
        }

        private List<TacSimAct> Answers(TacSimQuestion one, bool waits)
        {
            if (one.Asked.Kind == MushServerRequest.Confirm)
                return new List<TacSimAct> { Of(one, "yes", "Yes", MushAnswer.Yes, waits), Of(one, "no", "No", MushAnswer.No, waits) };
            if (one.Asked.Kind != MushServerRequest.Choice) return new List<TacSimAct>();
            return one.Asked.Options.Select((option, i) => Of(one, $"option {i}", option.Label, MushAnswer.Choose(option.Key), waits)).ToList();
        }

        private void Body(TacSimPanelColumn column, TacSimQuestion one, bool waits)
        {
            if (!waits) column.Band(TacSimPanelTone.Note, one.Ended == TacSimQuestion.End.TimeIsUp ? TimeIsUp : IsForgotten);
            _prompt.Say(one.Asked.PlainPrompt, TacSimPalette.Text);
            column.Put(_promptBox, _prompt.LayOut(0f, 0f, column.Width, Panel.LinesOf));
            if (waits && one.SecondsLeft(_now()) != null)
            {
                _bar.Stand(0f, 0f, column.Width, one.PartLeft(_now()));
                _time.Say($"{one.TimeLeft(_now())} · {Decides}", TacSimPalette.TextMuted);
                column.Put(_timeBox, TacSimTimeBar.Height + TimeGap + _time.LayOut(0f, TacSimTimeBar.Height + TimeGap, column.Width, Panel.LinesOf));
            }
            var answers = Answers(one, waits);
            if (answers.Count <= MostInFoot) return;
            foreach (var answer in answers) Option(column, answer);
        }

        private void Foot(TacSimPanelColumn column, TacSimQuestion one, bool waits)
        {
            var answers = Answers(one, waits);
            if (answers.Count > 0 && answers.Count <= MostInFoot)
            {
                if (answers.Exists(IsCut)) foreach (var answer in answers) Option(column, answer);
                else column.Acts(TacSimActRow.Even, TacSimKitButton.Wide, answers.ToArray());
            }
            column.Acts(TacSimActRow.Even, TacSimKitButton.Wide, Of(one, None, NoneLabel, MushAnswer.None, waits));
            if (_wasNotSent) column.Line(NotSent, TacSimKitLine.Tone.Refused);
            if (waits) column.Words(EscNote, TacSimPanelInk.Small);
        }

        private bool IsCut(TacSimAct answer)
        {
            _measure.Say(answer.Label, TacSimPalette.Text);
            return _measure.Width + ButtonPads > TacSimSidePanel.Inner;
        }

        /// <summary>One over the whole width. Words that its button would cut stand over it.</summary>
        private void Option(TacSimPanelColumn column, TacSimAct answer)
        {
            if (IsCut(answer)) column.Words(answer.Label, TacSimPanelInk.Plain);
            column.Acts(TacSimActRow.Even, TacSimKitButton.Wide, answer);
        }

        /// <summary>Whether its time reads otherwise by now. The bar is drawn here.</summary>
        internal bool HasTimeMoved()
        {
            if (On == null || On.Ended != TacSimQuestion.End.None) return false;
            _bar.Show(On.PartLeft(_now()), TacSimSidePanel.Inner);
            string left = On.TimeLeft(_now());
            return left.Length > 0 && !_time.Plain.StartsWith(left, StringComparison.Ordinal);
        }
    }
}
