using System;
using TacSim.Core;
using TacSim.Net;
using UnityEngine;

namespace TacSim.UI
{
    /// <summary>The prospecting license of the player, by the word of the server for how it stands and never by the time alone.</summary>
    internal sealed class TacSimLicenseCard
    {
        private const string Title = "Prospecting license";
        private const float RowHigh = 24f, TagGap = 6f;

        private readonly TacSimKitBlock _block;
        private readonly TacSimKitTag _tag;
        private readonly TacSimKitSign _sign;
        private readonly CanvasGroup _fade;
        private readonly Func<PortSectionView> _view;
        private readonly Func<PortSectionView, double> _passed;
        private readonly Func<string, string> _refusalOf;
        private readonly Action _ask;
        private float _askAt = float.MinValue;

        /// <param name="ask">Asks the server again for the license.</param>
        internal TacSimLicenseCard(RectTransform into, Font font, TacSimDossier window, Action ask)
        {
            (_view, _passed, _refusalOf, _ask) = (() => window.State.License, window.State.Passed, window.Refusals.Of, ask);
            _block = new TacSimKitBlock(into, "LicenseCard", font, window.Acts);
            _block.Foot.SaysWhyNot = false;
            _tag = new TacSimKitTag(_block.Root, font);
            _sign = new TacSimKitSign(_block.Root, font);
            _fade = _block.Root.gameObject.AddComponent<CanvasGroup>();
        }

        internal TacSimKitBlock Block => _block;

        private static bool Runs(string status) => status == "in_force" || status == "grace";

        /// <summary>How it stands, in a word or two. One that the client does not know stands as it came.</summary>
        internal static (string Words, TacSimKitTone Tone) TagOf(JsonNode row)
        {
            if (TacSimBayDesk.Is(row, "record_unreadable", true)) return ("cannot be read", TacSimKitTone.Open);
            string status = row.Str("status");
            return status switch
            {
                "in_force" => ("in force", TacSimKitTone.Good),
                "grace" => ("in its grace", TacSimKitTone.Bad),
                "unlicensed" => ("none", TacSimKitTone.Plain),
                "lapsed" => ("lapsed", TacSimKitTone.Plain),
                "suspended" => ("suspended", TacSimKitTone.Bad),
                "other_character" => ("of another character of yours", TacSimKitTone.Plain),
                _ => (string.IsNullOrEmpty(status) ? TacSimFeedWords.Unknown : status.Replace('_', ' '), TacSimKitTone.Open),
            };
        }

        internal static TacSimAct ActOf(PortSectionView view)
        {
            var act = TacSimPortActs.License(view, Runs(view.Data?.Str("status")) ? "Extend license" : "Buy license");
            // Nobody pays what they were not told.
            if (act.Command != null && act.Price == null) (act.Command, act.Names, act.Reason) = (null, null, "The server did not say all of its terms.");
            act.WaitForNews(view);
            return act;
        }

        /// <summary>`6 d 23 h` and `(167 game days)`, for so many seconds of the game.</summary>
        internal static (string Real, string Game) SpanOf(long gameSeconds)
        {
            string both = TacSimPortActs.Left(gameSeconds);
            int at = both.IndexOf(" left (", StringComparison.Ordinal);
            return (both.Substring(0, at), both.Substring(at + 6));
        }

        /// <summary>The seconds of the game that are left, counted on since the answer came, or null while nobody knows.</summary>
        internal static long? LeftOf(JsonNode row, double passed) =>
            row["remaining_ic_secs"].IsNumber ? Math.Max(0L, row.Long("remaining_ic_secs") - (TacSimIcRate.IsStopped ? 0L : (long)(passed * TacSimIcRate.Now))) : (long?)null;

        /// <returns>Its height.</returns>
        internal float Draw(float y, float width)
        {
            var view = _view();
            var row = view.Data;
            _block.Begin(width);
            _block.Label(Title);
            _fade.alpha = view.Trouble != null && row != null ? TacSimKitRows.OldAlpha : 1f;
            var (word, tone) = row == null ? (null, TacSimKitTone.Plain) : TagOf(row);
            float tag = _tag.Show(word, tone), at = width - TacSimKitBlock.Pad - tag, top = TacSimKitBlock.Pad - (TacSimKitTag.Height - 14f) / 2f;
            if (at < TacSimKitBlock.Pad + _block.Pen.WidthOf(Title.ToUpperInvariant(), 11, TacSimFace.Label) + TagGap)
            {
                // A long one has no room beside the label, and stands under it.
                (at, top) = (TacSimKitBlock.Pad, _block.Y);
                _block.Y += TacSimKitTag.Height + 8f;
            }
            _tag.Stand(at, top);
            string status = row == null || TacSimBayDesk.Is(row, "record_unreadable", true) ? null : row.Str("status");
            _sign.Show(status == "grace", at - TagGap - TacSimKitSign.Size, TacSimKitBlock.Pad - 1f);
            if (view.Notice is { } notice) _block.Y += _block.Pen.Line(notice, TacSimKitLine.Tone.Reason, TacSimKitBlock.Pad, _block.Y, _block.Room) + 6f;
            if (Runs(status)) DrawTimes(row, status, _passed(view));
            if (row != null)
            {
                var act = ActOf(view);
                (act.Reads, act.After) = (_view, _ask);
                _block.Foot.Button(act, height: TacSimKitButton.Wide, least: _block.Room);
                if (row["term_ic_days"].IsNumber && status != null)
                    _block.Foot.Why($"for {TacSimPortActs.OwnDays(row.Long("term_ic_days"))}{(Runs(status) ? " more" : string.Empty)} {SpanOf(row.Long("term_ic_days") * 86_400L).Game}", TacSimKitLine.Tone.Quiet);
                _block.Foot.Why(_refusalOf(TacSimPortActs.LicenseId), TacSimKitLine.Tone.Refused);
            }
            float high = _block.High();
            if (_block.Foot.ButtonOf(TacSimPortActs.LicenseId) is { } button) button.OnRaised = true;
            _block.Place(0f, y, high);
            return high;
        }

        private void DrawTimes(JsonNode row, string status, double passed)
        {
            var left = LeftOf(row, passed);
            Row(status == "grace" ? "Grace runs out in" : "Runs out in", left is { } secs ? SpanOf(secs) : (TacSimFeedWords.Unknown, null));
            if (status == "in_force") Row("Grace after it", row["grace_ic_days"].IsNumber ? SpanOf(row.Long("grace_ic_days") * 86_400L) : (TacSimFeedWords.Unknown, null));
            // No hint tells that a term has ended. The clock of the client can be a little ahead, so it asks again after a while.
            if (left != 0L || Time.unscaledTime < _askAt) return;
            _askAt = Time.unscaledTime + TacSimKitDesk.SentSeconds;
            _ask();
        }

        private void Row(string label, (string Real, string Game) span)
        {
            var pen = _block.Pen;
            float right = TacSimKitBlock.Pad + _block.Room;
            pen.Text(label, TacSimKitBlock.Pad, _block.Y, _block.Room, ink: TacSimPalette.TextMuted);
            if (span.Game != null) right -= pen.Text(span.Game, 0f, _block.Y, 0f, ink: TacSimPalette.TextMuted, rightEnd: right, says: false) + 5f;
            pen.Text(span.Real, 0f, _block.Y, 0f, face: span.Game != null ? TacSimFace.Number : TacSimFace.Body, rightEnd: right);
            _block.Y += RowHigh;
        }
    }
}
