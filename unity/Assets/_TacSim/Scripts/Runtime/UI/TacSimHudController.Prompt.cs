using System;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>What the keys E and F do with the thing before the player.</summary>
    public sealed partial class TacSimHudController
    {
        // [E] Interaction prompt
        private GameObject _interactBanner;
        private Text _interactTitleText;
        private Text _interactSubText;

        private void BuildPrompt()
        {
            // 2. Center-Bottom [E] Contextual Interaction Banner (strictly clear of CommsDrawer `x=14..436` and Right Quest Tracker `x=-232..-16`)
            _interactBanner = CreatePanel(_hudRoot.transform, "InteractBanner", new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(452f, 100f), new Vector2(-244f, 168f), new Color(0.05f, 0.12f, 0.18f, 0.94f));
            _interactTitleText = CreateText(_interactBanner.transform, "[E] Inspect", 18, FontStyle.Bold, TextAnchor.UpperCenter, new Color(0.35f, 0.95f, 0.72f));
            SetRect(_interactTitleText.rectTransform, new Vector2(0f, 0.45f), new Vector2(1f, 1f), new Vector2(12f, -6f), new Vector2(-12f, 0f));
            _interactSubText = CreateText(_interactBanner.transform, "", 14, FontStyle.Normal, TextAnchor.LowerCenter, new Color(0.78f, 0.88f, 0.95f));
            SetRect(_interactSubText.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 0.5f), new Vector2(12f, 6f), new Vector2(-12f, 0f));
            _interactBanner.SetActive(false);
        }

        partial void ResetPeople()
        {
            if (_interactBanner != null) _interactBanner.SetActive(false);
        }

        public string InteractBannerTitleText => _interactTitleText != null ? (_interactTitleText.text ?? string.Empty) : string.Empty;
        public Color InteractBannerTitleColor => _interactTitleText != null ? _interactTitleText.color : Color.clear;

        /// <param name="talk">Whom [F] talks to while [E] does something else.</param>
        public void SetFocusedInteractable(WorldInteractable wi, WorldInteractable talk = null)
        {
            if (_interactBanner == null) return;
            if (wi == null || _lastQuickActionSeated == true)
            {
                _interactBanner.SetActive(false);
                return;
            }
            _interactBanner.SetActive(true);
            string title = wi.promptTitle ?? string.Empty;
            _interactTitleText.text = TacSimDeskTalk.Prompt(wi, talk);
            _interactSubText.text = wi.promptSubtitle ?? string.Empty;

            var bg = _interactBanner.GetComponent<Image>();
            if (title.IndexOf("Recover Rig", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                if (bg != null) bg.color = new Color(0.24f, 0.06f, 0.07f, 0.94f);
                _interactTitleText.color = new Color(1.0f, 0.48f, 0.42f);
                _interactSubText.color = new Color(1.0f, 0.80f, 0.76f);
            }
            else if (title.StartsWith("[?]", StringComparison.Ordinal) &&
                     title.IndexOf("Turn In", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                if (bg != null) bg.color = new Color(0.05f, 0.16f, 0.12f, 0.94f);
                _interactTitleText.color = new Color(0.35f, 0.95f, 0.72f);
                _interactSubText.color = new Color(0.80f, 0.96f, 0.88f);
            }
            else if (title.StartsWith("[!]", StringComparison.Ordinal))
            {
                if (bg != null) bg.color = new Color(0.16f, 0.12f, 0.04f, 0.94f);
                _interactTitleText.color = new Color(1.0f, 0.84f, 0.24f);
                _interactSubText.color = new Color(0.96f, 0.90f, 0.72f);
            }
            else if (title.StartsWith("[$]", StringComparison.Ordinal))
            {
                if (bg != null) bg.color = new Color(0.04f, 0.17f, 0.11f, 0.94f);
                _interactTitleText.color = new Color(0.32f, 0.96f, 0.58f);
                _interactSubText.color = new Color(0.80f, 0.96f, 0.86f);
            }
            else if (title.StartsWith("[#]", StringComparison.Ordinal))
            {
                if (bg != null) bg.color = new Color(0.05f, 0.14f, 0.20f, 0.94f);
                _interactTitleText.color = new Color(0.36f, 0.88f, 1.0f);
                _interactSubText.color = new Color(0.80f, 0.92f, 0.98f);
            }
            else
            {
                if (bg != null) bg.color = new Color(0.05f, 0.12f, 0.18f, 0.92f);
                _interactTitleText.color = new Color(0.35f, 0.95f, 0.72f);
                _interactSubText.color = new Color(0.78f, 0.88f, 0.95f);
            }
        }
    }
}
