using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// Pooled WoW / EVE-style floating combat, mining, and navigation callout popups
    /// (`LOCK ACQUIRED`, `LASER SALVO`, `ORE DRILLED`, `OVERHEAT WARNING`, `ARRIVED`).
    /// Zero per-callout GameObject allocations; drifts smoothly upward and fades cleanly.
    /// </summary>
    public sealed class TacSimFloatingCallouts : MonoBehaviour
    {
        private const int PoolSize = 10;
        private const float DefaultDurationSec = 2.15f;
        private const float DriftSpeedPxPerSec = 42f;
        internal const float Width = 760f;
        /// <summary>Where a line begins, up from the middle of the screen.</summary>
        private const float Begin = 128f;
        /// <summary>How far a line rises over the prompt of the walk.</summary>
        internal const float RiseOverPrompt = 40f;
        /// <summary>From the prompt up to the middle of a line that begins there: half its height.</summary>
        internal const float OverPrompt = Half;
        /// <summary>The milestone stands this far up from the middle of the screen, or lower under what else is there.</summary>
        private const float MilestoneHeight = 205f;
        /// <summary>Half of the height of the milestone, and of a line.</summary>
        private const float Half = 18f;

        private sealed class PooledPopup
        {
            public GameObject Root;
            public RectTransform Rect;
            public Text Label;
            public float RemainingSec;
            public float TotalDurationSec;
            public Vector2 Position;
            public Color BaseColor;
            public bool Active;
            /// <summary>A later line has a higher number.</summary>
            public int Number;
        }

        private Font _font;
        private Transform _container;
        private readonly List<PooledPopup> _pool = new List<PooledPopup>(PoolSize);
        private int _nextSlot;
        private float _middle;
        private float _highest = float.MaxValue;
        /// <summary>Where a line begins while the player walks, up from the middle of the screen. Null in every other mode.</summary>
        private float? _overPrompt;
        private int _shown;

        // Priority upper-center Milestone / Kill-Streak Banner
        private GameObject _milestoneRoot;
        private Image _milestoneBg;
        private Image _milestoneAccent;
        private Text _milestoneText;
        private Color _milestoneBgBase = new Color(0.06f, 0.09f, 0.14f, 0.94f);
        private Color _milestoneAccentBase = new Color(1.0f, 0.34f, 0.22f, 0.96f);
        private float _milestoneRemainSec;
        private float _milestoneTotalSec = 2.8f;

        public bool HasThemedMilestoneBanner => _milestoneBg != null && _milestoneBg.sprite != null;

        public int ActivePopupCount
        {
            get
            {
                int n = 0;
                for (int i = 0; i < _pool.Count; i++)
                    if (_pool[i].Active) n++;
                return n;
            }
        }

        public string LastShownText { get; private set; } = string.Empty;
        public bool IsMilestoneBannerVisible => _milestoneRoot != null && _milestoneRoot.activeSelf && _milestoneRemainSec > 0f;
        public string ActiveMilestoneBannerText => _milestoneText != null ? _milestoneText.text : string.Empty;

        public static string FormatKillStreakTitle(int matchKills, string targetDesignator)
        {
            string tgt = string.IsNullOrWhiteSpace(targetDesignator) ? "TARGET" : targetDesignator.Trim().ToUpperInvariant();
            if (matchKills <= 1) return $"FIRST BLOOD — {tgt} DESTROYED!";
            if (matchKills == 2) return $"DOUBLE KILL — {tgt} DESTROYED!";
            if (matchKills == 3) return $"TRIPLE KILL — {tgt} DESTROYED!";
            if (matchKills == 4) return $"QUAD KILL — {tgt} DESTROYED!";
            return $"UNSTOPPABLE ({matchKills} KILLS) — {tgt}!";
        }

        public static string FormatQuestCompletionBanner(
            string questTitle,
            int tourDone,
            int tourTotal,
            bool tourAllDone,
            string nextStepHint = null,
            bool includeJobsHint = false,
            int guidedStep = 0)
        {
            if (tourAllDone && tourTotal > 0)
            {
                string core = $"CORRIDOR CAPTAIN — GUIDED TOUR COMPLETE ({tourDone}/{tourTotal})";
                return includeJobsHint ? $"{core} · TRY +market/jobs" : core;
            }
            string title = string.IsNullOrWhiteSpace(questTitle) ? "QUEST" : questTitle.Trim().ToUpperInvariant();
            string stepTag = TacSimQuestJournal.StepSuffix(guidedStep).ToUpperInvariant();
            if (!string.IsNullOrWhiteSpace(nextStepHint))
                return $"QUEST COMPLETED{stepTag}: {title} · {nextStepHint.Trim().ToUpperInvariant()}";
            return $"QUEST COMPLETED{stepTag}: {title}";
        }

        public static string FormatQuestMilestoneCallout(string kind, string title, int guidedStep = 0)
        {
            string label = string.IsNullOrWhiteSpace(title) ? "QUEST" : title.Trim().ToUpperInvariant();
            string stepTag = TacSimQuestJournal.StepSuffix(guidedStep).ToUpperInvariant();
            switch (kind)
            {
                case "recover_rig":
                    return $"RECOVER RIG FIRST [!]{stepTag}: {label} ({TacSimRecoverRig.Command})";
                case "ready":
                    return $"READY TO TURN IN [?]{stepTag}: {label}";
                case "checkpoint":
                    return $"OBJECTIVE COMPLETE [✓]{stepTag}: {label}";
                case "accepted":
                    return $"QUEST ACCEPTED{stepTag}: {label}";
                case "abandoned":
                    return $"QUEST ABANDONED{stepTag}: {label}";
                default:
                    return $"{label}{stepTag}";
            }
        }

        public static string FormatQuestRoomArrivalCallout(
            string roomName,
            bool isTurnIn,
            int nextGuidedStep = 0,
            string nextGuidedGiver = null,
            bool isBoarding = false,
            int guidedStep = 0,
            bool isRecoverRig = false)
        {
            string roomUpper = string.IsNullOrWhiteSpace(roomName) ? "OBJECTIVE ROOM" : roomName.Trim().ToUpperInvariant();
            if (nextGuidedStep > 0 && !string.IsNullOrWhiteSpace(nextGuidedGiver))
                return $"NEXT GUIDED ({TacSimQuestJournal.StepOf(nextGuidedStep)}) [!]: {nextGuidedGiver.Trim().ToUpperInvariant()} — {roomUpper}";
            string stepTag = TacSimQuestJournal.StepSuffix(guidedStep).ToUpperInvariant();
            if (isRecoverRig)
                return $"RECOVER RIG HERE{stepTag}: {roomUpper} ({TacSimRecoverRig.Command})";
            if (isBoarding)
                return $"BOARD SHIP FOR QUEST{stepTag}: {roomUpper} (+ship/board)";
            return isTurnIn ? $"QUEST TURN-IN{stepTag}: {roomUpper}" : $"QUEST OBJECTIVE{stepTag}: {roomUpper}";
        }

        public void BuildLayer(Transform hudRoot, Font sharedFont)
        {
            _font = sharedFont != null ? sharedFont : TacSimFonts.Base;
            _pool.Clear();
            _nextSlot = 0;
            _middle = 0f;
            _overPrompt = null;

            var layerGo = new GameObject("FloatingCombatCallouts", typeof(RectTransform));
            layerGo.transform.SetParent(hudRoot, false);
            var rt = layerGo.GetComponent<RectTransform>();
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
            _container = layerGo.transform;

            for (int i = 0; i < PoolSize; i++)
            {
                var pGo = new GameObject($"Callout_{i}", typeof(RectTransform), typeof(TacSimText));
                pGo.transform.SetParent(_container, false);
                var prt = pGo.GetComponent<RectTransform>();
                prt.anchorMin = new Vector2(0.5f, 0.5f);
                prt.anchorMax = new Vector2(0.5f, 0.5f);
                prt.pivot = new Vector2(0.5f, 0.5f);
                prt.sizeDelta = new Vector2(Width, 36f);

                var txt = pGo.GetComponent<Text>();
                txt.font = _font;
                txt.fontSize = 17;
                txt.resizeTextForBestFit = true;
                txt.resizeTextMinSize = 12;
                txt.resizeTextMaxSize = 17;
                TacSimFonts.Dress(txt, FontStyle.Bold);
                txt.alignment = TextAnchor.MiddleCenter;
                txt.supportRichText = false;
                txt.raycastTarget = false;

                pGo.SetActive(false);
                _pool.Add(new PooledPopup
                {
                    Root = pGo,
                    Rect = prt,
                    Label = txt,
                    Active = false
                });
            }

            // Priority Milestone Banner (sits cleanly above drifting callouts)
            _milestoneRoot = new GameObject("ArenaMilestoneBanner", typeof(RectTransform), typeof(Image));
            _milestoneRoot.transform.SetParent(_container, false);
            var mrt = _milestoneRoot.GetComponent<RectTransform>();
            mrt.pivot = new Vector2(0.5f, 0.5f);
            StandMilestone(0f, 460f, MilestoneHeight);
            _milestoneBg = _milestoneRoot.GetComponent<Image>();
            TacSimUiTheme.ApplyPanelChrome(_milestoneBg, new Color(0.06f, 0.09f, 0.14f, 0.94f), TacSimUiTheme.ChromeKind.Panel);
            _milestoneBgBase = _milestoneBg.color;
            _milestoneBg.raycastTarget = false;

            var accentGo = new GameObject("Accent", typeof(RectTransform), typeof(Image));
            accentGo.transform.SetParent(_milestoneRoot.transform, false);
            var art = accentGo.GetComponent<RectTransform>();
            art.anchorMin = new Vector2(0f, 1f);
            art.anchorMax = new Vector2(1f, 1f);
            art.offsetMin = new Vector2(0f, -3f);
            art.offsetMax = Vector2.zero;
            _milestoneAccent = accentGo.GetComponent<Image>();
            TacSimUiTheme.ApplyBarFillChrome(_milestoneAccent, _milestoneAccentBase);
            _milestoneAccent.raycastTarget = false;

            var mtGo = new GameObject("Text", typeof(RectTransform), typeof(TacSimText));
            mtGo.transform.SetParent(_milestoneRoot.transform, false);
            var mtrt = mtGo.GetComponent<RectTransform>();
            mtrt.anchorMin = Vector2.zero;
            mtrt.anchorMax = Vector2.one;
            mtrt.offsetMin = new Vector2(12f, 2f);
            mtrt.offsetMax = new Vector2(-12f, -3f);
            _milestoneText = mtGo.GetComponent<Text>();
            _milestoneText.font = _font;
            _milestoneText.fontSize = 16;
            TacSimFonts.Dress(_milestoneText, FontStyle.Bold);
            _milestoneText.alignment = TextAnchor.MiddleCenter;
            _milestoneText.color = Color.white;
            _milestoneText.supportRichText = false;
            _milestoneText.resizeTextForBestFit = true;
            _milestoneText.resizeTextMinSize = 10;
            _milestoneText.resizeTextMaxSize = 16;
            _milestoneText.raycastTarget = false;

            _milestoneRoot.SetActive(false);
        }

        /// <summary>From one line to the next. In the room between the cards a line can need two rows.</summary>
        private float Gap => _pool.Count > 0 && _pool[0].Rect.sizeDelta.x < Width ? 40f : 26f;

        /// <summary>A window has their place, and they would show through it.</summary>
        internal void StepBack(bool away) => TacSimWindowRoom.StepBack(_container.gameObject, away);

        /// <summary>Keeps the lines to the room between the cards of a fight: how far from the middle of the screen, how wide, and how high they rise.</summary>
        internal void KeepTo(float middle, float width, float highest)
        {
            _highest = highest;
            if (_pool.Count == 0) return;
            width = Mathf.Min(width, Mathf.Min(Width, _room));
            StandMilestone(middle, Mathf.Min(460f, width), Mathf.Min(MilestoneHeight, highest));
            if (middle == _middle && width == _pool[0].Rect.sizeDelta.x) return;
            float was = Middle;
            _middle = middle;
            foreach (var line in _pool) line.Rect.sizeDelta = new Vector2(width, line.Rect.sizeDelta.y);
            Move(new Vector2(Middle - was, 0f));
        }

        private void StandMilestone(float middle, float width, float y)
        {
            var center = new Vector2(0.5f, 0.5f);
            var half = new Vector2(width * 0.5f, Half);
            TacSimBarParts.Place((RectTransform)_milestoneRoot.transform, center, center, new Vector2(middle, y) - half, new Vector2(middle, y) + half);
        }

        /// <summary>
        /// While the player walks the lines stand like subtitles over the prompt of the keys, where they cross no name, no banner and
        /// not the frame of the target. The milestone stays at the top.
        /// </summary>
        /// <param name="begin">Where a line begins, up from the middle of the screen, or null in every other mode.</param>
        /// <param name="side">The width of what stands at the right edge.</param>
        /// <param name="room">The width that is left for the lines.</param>
        internal void StandOverPrompt(float? begin, float side = TacSimFrameLayout.TrackerWidth, float room = float.MaxValue)
        {
            _room = begin.HasValue ? room : float.MaxValue;
            if (_overPrompt == begin && _side == side) return;
            var was = new Vector2(Middle, _overPrompt ?? Begin);
            _overPrompt = begin;
            _side = side;
            Move(new Vector2(Middle, _overPrompt ?? Begin) - was);
        }

        /// <summary>The middle of the lines. The prompt stands between the column and the tracker.</summary>
        private float Middle => _overPrompt.HasValue ? TacSimFrameLayout.MiddleOf(0f, _side) : _middle;
        private float _side = TacSimFrameLayout.TrackerWidth, _room = float.MaxValue;

        private void Move(Vector2 by)
        {
            foreach (var line in _pool)
            {
                line.Position += by;
                line.Rect.anchoredPosition = line.Position;
            }
        }

        /// <summary>
        /// The first line stops where the lines of the fight begin, or below the milestone, which would lie over it. Those behind it stop
        /// below it, also when a letter or a milestone sends them all down.
        /// </summary>
        private void Drift(float by)
        {
            float free = IsMilestoneBannerVisible ? Mathf.Min(_highest, ((RectTransform)_milestoneRoot.transform).offsetMin.y - Half) : _highest;
            foreach (var line in _pool.Where(one => one.Active).OrderByDescending(one => one.Position.y).ThenBy(one => one.Number))
            {
                line.Position.y = Mathf.Min(free, line.Position.y + by);
                line.Rect.anchoredPosition = line.Position;
                free = line.Position.y - Gap;
            }
        }

        /// <summary>Over the prompt the newest line is the lowest, and each older one goes up out of its way.</summary>
        private void Rise(float by)
        {
            float highest = _overPrompt.Value + RiseOverPrompt, free = float.MinValue;
            foreach (var line in _pool.Where(one => one.Active).OrderByDescending(one => one.Number))
            {
                if (line.Position.y < highest) line.Position.y = Mathf.Min(highest, line.Position.y + by);
                line.Position.y = Mathf.Max(free, line.Position.y);
                line.Rect.anchoredPosition = line.Position;
                free = line.Position.y + Gap;
            }
        }

        /// <summary>The milestone while it can be seen, or null.</summary>
        internal RectTransform Milestone => IsMilestoneBannerVisible && !IsSteppedBack ? (RectTransform)_milestoneRoot.transform : null;
        private bool IsSteppedBack => _container.GetComponent<CanvasGroup>() is { } group && group != null && group.alpha <= 0f;

        public void ShowMilestoneBanner(string title, Color accentColor, float durationSec = 2.8f)
        {
            if (string.IsNullOrWhiteSpace(title) || _milestoneRoot == null) return;
            string trimmed = title.Trim();
            LastShownText = trimmed;
            _milestoneTotalSec = Mathf.Max(0.6f, durationSec);
            _milestoneRemainSec = _milestoneTotalSec;
            _milestoneAccentBase = accentColor;
            if (_milestoneText != null)
            {
                _milestoneText.text = trimmed;
                _milestoneText.color = Color.white;
            }
            if (_milestoneAccent != null) _milestoneAccent.color = accentColor;
            if (_milestoneBg != null) _milestoneBg.color = _milestoneBgBase;
            _milestoneRoot.SetActive(true);
        }

        public void ShowCallout(string message, Color color, float durationSec = DefaultDurationSec)
        {
            if (string.IsNullOrWhiteSpace(message) || _pool.Count == 0) return;
            string trimmed = message.Trim();
            LastShownText = trimmed;

            // Stack active popups slightly so rapid bursts never overlap on the exact same line
            float y = _overPrompt ?? Begin;
            for (int i = 0; i < _pool.Count && !_overPrompt.HasValue; i++)
            {
                if (_pool[i].Active && Mathf.Abs(_pool[i].Position.y - y) < Gap - 2f)
                    y -= Gap;
            }

            var slot = _pool[_nextSlot];
            _nextSlot = (_nextSlot + 1) % _pool.Count;

            slot.Active = true;
            slot.Number = ++_shown;
            slot.TotalDurationSec = Mathf.Max(0.4f, durationSec);
            slot.RemainingSec = slot.TotalDurationSec;
            slot.BaseColor = color;
            slot.Position = new Vector2(Middle, y);
            slot.Label.text = trimmed;
            slot.Label.color = color;
            slot.Rect.anchoredPosition = slot.Position;
            slot.Root.SetActive(true);
            if (_overPrompt.HasValue) Rise(0f);
        }

        public void ResetSessionState()
        {
            LastShownText = string.Empty;
            _milestoneRemainSec = 0f;
            if (_milestoneRoot != null) _milestoneRoot.SetActive(false);
            for (int i = 0; i < _pool.Count; i++)
            {
                _pool[i].Active = false;
                _pool[i].RemainingSec = 0f;
                if (_pool[i].Root != null) _pool[i].Root.SetActive(false);
            }
        }

        private void Update()
        {
            StepAnimation(Time.unscaledDeltaTime);
        }

        public void StepAnimation(float dt)
        {
            float safeDt = Mathf.Max(0f, dt);

            if (_milestoneRemainSec > 0f)
            {
                _milestoneRemainSec = Mathf.Max(0f, _milestoneRemainSec - safeDt);
                if (_milestoneRemainSec <= 0f)
                {
                    if (_milestoneRoot != null) _milestoneRoot.SetActive(false);
                }
                else
                {
                    float frac = Mathf.Clamp01(_milestoneRemainSec / Mathf.Max(0.01f, _milestoneTotalSec));
                    float alpha = frac < 0.25f ? (frac / 0.25f) : 1f;
                    if (_milestoneBg != null) _milestoneBg.color = new Color(_milestoneBgBase.r, _milestoneBgBase.g, _milestoneBgBase.b, _milestoneBgBase.a * alpha);
                    if (_milestoneAccent != null) _milestoneAccent.color = new Color(_milestoneAccentBase.r, _milestoneAccentBase.g, _milestoneAccentBase.b, _milestoneAccentBase.a * alpha);
                    if (_milestoneText != null) _milestoneText.color = new Color(1f, 1f, 1f, alpha);
                }
            }

            for (int i = 0; i < _pool.Count; i++)
            {
                var p = _pool[i];
                if (!p.Active) continue;

                p.RemainingSec -= safeDt;
                if (p.RemainingSec <= 0f)
                {
                    p.Active = false;
                    if (p.Root != null) p.Root.SetActive(false);
                    continue;
                }

                float lifeFrac = Mathf.Clamp01(p.RemainingSec / p.TotalDurationSec);
                float alpha = lifeFrac < 0.35f ? (lifeFrac / 0.35f) : 1f;
                p.Label.color = new Color(p.BaseColor.r, p.BaseColor.g, p.BaseColor.b, p.BaseColor.a * alpha);
            }
            if (ActivePopupCount == 0) return;
            if (_overPrompt.HasValue) Rise(DriftSpeedPxPerSec * safeDt);
            else Drift(DriftSpeedPxPerSec * safeDt);
        }
    }
}
