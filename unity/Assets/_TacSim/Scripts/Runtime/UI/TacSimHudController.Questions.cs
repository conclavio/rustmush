using System;
using System.Linq;
using TacSim.Net;
using UnityEngine;

namespace TacSim.UI
{
    /// <summary>
    /// The questions that the game asks (`request`). Each waits as a card in the log, over what is offered, in every mode of the client. It
    /// never opens by itself. Its button opens the page in the side panel, and whatever closes that page puts the question back on its card.
    /// </summary>
    public sealed partial class TacSimHudController
    {
        /// <summary>The question that the player looks at: the one on the page, else the first that waits. Two tools read it by this name.</summary>
        private MushServerRequest _activeServerRequest;
        private TacSimQuestionCard _questionCard;
        private TacSimQuestionPage _questionPage;
        private (bool isOpen, float room, bool isAway) _questionsDrawnFor;
        private float _nextQuestionLook;

        internal TacSimQuestions Questions { get; private set; }
        internal TacSimQuestionCard QuestionCard => _questionCard;
        internal TacSimQuestionPage QuestionPage => _questionPage;
        internal MushServerRequest AskedNow => _activeServerRequest;

        /// <summary>Sends an answer, and says whether it went out. The game sets it.</summary>
        internal Func<MushServerRequest, MushAnswer, bool> SendsAnswer { get; set; } = (_, _) => false;

        private void BuildQuestions(RectTransform slot)
        {
            double? Now() => _boundWs?.ServerNow;
            Questions = new TacSimQuestions((asked, answer) => SendsAnswer(asked, answer), Now);
            Questions.OnChanged += () =>
            {
                DrawQuestions();
                QuestionPanel?.Redraw();
            };
            _questionCard = new TacSimQuestionCard(slot, _uiFont, OpenQuestion, Now);
        }

        private void BuildQuestionPage()
        {
            _questionPage = new TacSimQuestionPage(QuestionPanel, _uiFont, Questions, () => _boundWs?.ServerNow);
            QuestionPanel.OnClosed = () =>
            {
                _questionPage.Closed();
                DrawQuestions();
            };
        }

        /// <param name="sentMs">When the server sent it, by its own clock, or 0.</param>
        internal void HearQuestion(MushServerRequest asked, long sentMs)
        {
            Questions.Hear(asked, sentMs);
            // One that comes again after a long time without a connection can be over already.
            TakeOverQuestions();
        }

        internal void OpenQuestion(TacSimQuestion one)
        {
            _questionPage.Open(one);
            DrawQuestions();
        }

        /// <summary>The player sees the page of a question. Under another window its card stands there too.</summary>
        private bool IsQuestionInSight => _questionPage?.On != null && !QuestionPanel.IsAway;

        private void DrawQuestions()
        {
            if (_questionCard == null) return;
            var onPage = IsQuestionInSight ? _questionPage.On : null;
            var waiting = Questions.Waiting.Where(one => one != onPage).ToList();
            _activeServerRequest = (_questionPage?.On ?? Questions.Waiting.FirstOrDefault())?.Asked;
            float room = _log.Room;
            _questionsDrawnFor = (IsLogOpen, room, QuestionPanel?.IsAway ?? false);
            // The offers keep the room of their one line.
            SetQuestionHeight(_questionCard.Draw(waiting.FirstOrDefault(), waiting.Count - 1, IsLogOpen, room - TacSimOfferPanel.LineHeight));
        }

        internal void TakeOverQuestions()
        {
            var seen = IsQuestionInSight && !_isCinematicHudActive ? _questionPage.On : null;
            // The server says nothing when it goes on. The page says it, and the log says it of one that waited.
            foreach (var one in Questions.TakeOver().Where(one => one != seen))
                AppendLogLine(TacSimLogLine.Note("Question", MushProtocol.EscapeUnityRichText($"{TacSimQuestionPage.TimeIsUp} It was: {one.Asked.PlainPrompt}")));
        }

        /// <summary>In each frame, before the offers, which get the room that is left.</summary>
        partial void FollowQuestions()
        {
            if (_questionCard == null) return;
            if (Time.unscaledTime >= _nextQuestionLook)
            {
                _nextQuestionLook = Time.unscaledTime + 1f;
                TakeOverQuestions();
                if (_questionCard.HasTimeMoved()) DrawQuestions();
                if (_questionPage.HasTimeMoved()) QuestionPanel.Redraw();
            }
            var (isOpen, room, isAway) = _questionsDrawnFor;
            if (isOpen != IsLogOpen || Mathf.Abs(room - _log.Room) > 0.5f || isAway != QuestionPanel.IsAway) DrawQuestions();
        }

        partial void ResetQuestions()
        {
            Questions?.Forget();
            _activeServerRequest = null;
        }
    }
}
