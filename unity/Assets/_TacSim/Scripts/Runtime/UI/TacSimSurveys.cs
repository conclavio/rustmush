using System;
using System.Collections.Generic;
using TacSim.Core;
using TacSim.Net;
using UnityEngine;

namespace TacSim.UI
{
    /// <summary>What the Registry says of the ground of one body, for the cards of the solar chart.</summary>
    internal sealed class TacSimSurvey
    {
        internal static readonly TacSimSurvey Loading = new TacSimSurvey(PortSectionState.Loading);

        internal readonly PortSectionState State;
        /// <summary>Why there is none: the line of the server, whole, or that it did not answer. Null in every other state.</summary>
        internal readonly string Trouble;
        /// <summary>The landing sites. Empty in every state but Data.</summary>
        internal readonly IReadOnlyList<GroundChartSite> Sites;

        internal TacSimSurvey(PortSectionState state, string trouble = null, IReadOnlyList<GroundChartSite> sites = null) =>
            (State, Trouble, Sites) = (state, trouble, sites ?? Array.Empty<GroundChartSite>());

        /// <summary>The site with this venue word, or null.</summary>
        internal GroundChartSite SiteOf(string venue)
        {
            foreach (var site in Sites)
                if (!string.IsNullOrEmpty(venue) && string.Equals(site.Venue, venue, StringComparison.OrdinalIgnoreCase)) return site;
            return null;
        }
    }

    /// <summary>
    /// The answers of `body.ground` by their body, for the cards of the solar chart. The ground chart reads the same feed, and an answer says its
    /// body but not whose question it answers. A refusal does not even say that. So this also keeps which questions are out, those of the ground
    /// chart too, in the order in which they went.
    /// </summary>
    internal sealed class TacSimSurveys
    {
        /// <summary>After so many seconds an answer is read again when a card wants it.</summary>
        internal const float OldAfter = 60f;
        /// <summary>How long an answer can take before the card says that none came.</summary>
        internal const float NoAnswerAfter = 5f;
        /// <summary>How long one that comes late still belongs to its question.</summary>
        private const float ForgetAfter = 30f;
        internal const string NoAnswer = "The server did not answer.";

        private sealed class Question
        {
            /// <summary>Null: the ground where the ship lies, which only the ground chart asks for.</summary>
            public string Body;
            public bool IsOfTheChart;
            public float At;
        }

        private readonly Dictionary<string, (TacSimSurvey Survey, float At)> _read = new Dictionary<string, (TacSimSurvey Survey, float At)>();
        private readonly List<Question> _out = new List<Question>();
        private string _next;

        /// <summary>Sends the question for this body, and says whether it could.</summary>
        internal Func<string, bool> Ask;

        /// <summary>There is another survey than before, or none came.</summary>
        internal event Action OnChanged;

        private static string Key(string body) => (body ?? string.Empty).Trim().ToLowerInvariant();

        internal TacSimSurvey SurveyOf(string body) => _read.TryGetValue(Key(body), out var read) ? read.Survey : TacSimSurvey.Loading;

        /// <summary>
        /// A card shows this body. It asks for the survey when that was never read or is old, one at a time. It may be called at each draw.
        /// </summary>
        internal void Want(string body)
        {
            string key = Key(body);
            if (key.Length == 0 || _read.TryGetValue(key, out var read) && Time.unscaledTime - read.At < OldAfter) return;
            var waits = Waiting;
            if (waits == null) Send(key);
            else if (waits.Body != key) _next = key;
        }

        /// <summary>What was read counts as old from now on, so that the next <see cref="Want"/> asks again. It stays in view until then.</summary>
        internal void AskAgain()
        {
            foreach (string body in new List<string>(_read.Keys)) _read[body] = (_read[body].Survey, float.MinValue);
        }

        private Question Waiting => _out.Find(one => !one.IsOfTheChart && Time.unscaledTime - one.At < NoAnswerAfter);

        private void Send(string body)
        {
            _next = null;
            if (Ask?.Invoke(body) == true) _out.Add(new Question { Body = body, At = Time.unscaledTime });
            else Fail(body);
        }

        private void Fail(string body)
        {
            // An older one stays: it says more than that nobody answered.
            var kept = SurveyOf(body);
            _read[body] = (kept.State == PortSectionState.Data ? kept : new TacSimSurvey(PortSectionState.NoAnswer, NoAnswer), Time.unscaledTime);
        }

        /// <summary>The ground chart asks for this body, or for the one where the ship lies.</summary>
        internal void ChartAsks(string body) => _out.Add(new Question { Body = string.IsNullOrEmpty(body) ? null : Key(body), IsOfTheChart = true, At = Time.unscaledTime });

        /// <summary>In each frame while a card can be seen: says when no answer came, and sends the question that waited.</summary>
        internal void Tick()
        {
            float now = Time.unscaledTime;
            var late = _out.Find(one => !one.IsOfTheChart && now - one.At >= NoAnswerAfter && (!_read.TryGetValue(one.Body, out var read) || read.At < one.At));
            if (late != null) Fail(late.Body);
            _out.RemoveAll(one => now - one.At >= ForgetAfter);
            if (_next != null && Waiting == null) Send(_next);
            if (late != null) OnChanged?.Invoke();
        }

        /// <summary>Takes an answer of `body.ground`.</summary>
        /// <param name="shown">The body that the ground chart shows, or null.</param>
        /// <returns>Whether the ground chart takes it too: it answers a question of that chart, or it is of the body that the chart shows.</returns>
        internal bool Take(JsonNode data, string shown)
        {
            var frame = GroundChartFrame.FromJson(data);
            string body = frame == null ? null : Key(frame.Body);
            // They are answered in the order in which they went, so what was asked before the one that is answered now got lost.
            int at = _out.FindIndex(one => body == null || one.Body == null || one.Body == body);
            var question = at < 0 ? null : _out[at];
            if (at >= 0) _out.RemoveRange(0, at + 1);
            body ??= question?.Body;
            if (!string.IsNullOrEmpty(body))
                _read[body] = (frame != null ? new TacSimSurvey(PortSectionState.Data, null, frame.Sites) : new TacSimSurvey(PortSectionState.Refused, data?.Str("title", string.Empty)), Time.unscaledTime);
            if (_next != null && Waiting == null) Send(_next);
            OnChanged?.Invoke();
            return question == null || question.IsOfTheChart || frame != null && body == Key(shown);
        }

        /// <summary>Another character plays.</summary>
        internal void Forget()
        {
            _read.Clear();
            _out.Clear();
            _next = null;
        }
    }
}
