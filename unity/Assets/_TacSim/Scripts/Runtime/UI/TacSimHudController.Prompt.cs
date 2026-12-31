using System;
using System.Collections.Generic;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>What the HUD asks the game of the people and the things around the player.</summary>
    internal sealed class TacSimAround
    {
        public Func<WorldInteractable, TacSimNearby> Of;
        /// <summary>Whether the page that it would open stands in a side panel now.</summary>
        public Func<WorldInteractable, bool> IsOpen;
        public Func<Vector3> Feet;
        public Func<Camera> Camera;
        /// <summary>What the keys E and F do.</summary>
        public Action Use, Talk;
        /// <summary>The player takes the target away.</summary>
        public Action ClearTarget;
    }

    /// <summary>Who and what is there while the player walks: the frame of the target, the names over people, and what the keys E and F do.</summary>
    public sealed partial class TacSimHudController
    {
        private const float PromptOverQuickBar = 12f;

        // [E] Interaction prompt. `tools/tacsim-shot` reads these three by their names.
        private GameObject _interactBanner;
        private Text _interactTitleText;
        private Text _interactSubText;
        private TacSimTalkPrompt _prompt;
        private WorldInteractable _promptUse;
        private WorldInteractable _promptTalk;
        /// <summary>The side panel and its page that the prompt was drawn beside.</summary>
        private string _promptBeside = string.Empty;

        internal TacSimAround Around { get; set; }
        internal TacSimTalkPrompt Prompt => _prompt;
        internal TacSimTargetFrame TargetFrame { get; private set; }
        internal TacSimPeopleMarks PeopleMarks { get; private set; }

        partial void BuildBehind(Transform hud) => PeopleMarks = new TacSimPeopleMarks(hud, _uiFont);

        partial void BuildTargetFrame(Transform hud)
        {
            TargetFrame = new TacSimTargetFrame(hud, _uiFont, line => OnCommandSubmitted?.Invoke(line), () => WhyNothingGoes);
            TargetFrame.OnClear += () => Around?.ClearTarget?.Invoke();
        }

        private void BuildPrompt()
        {
            _prompt = new TacSimTalkPrompt(_hudRoot.transform, _uiFont, () => Around?.Use?.Invoke(), () => Around?.Talk?.Invoke());
            _prompt.StandOn(QuickBarTop + PromptOverQuickBar);
            _interactBanner = _prompt.Root;
            _interactTitleText = _prompt.Title;
            _interactSubText = _prompt.Line;
        }

        partial void ResetPeople()
        {
            _promptUse = _promptTalk = null;
            _prompt?.Hide();
            TargetFrame?.Hide();
            PeopleMarks?.Clear();
        }

        partial void HidePeople(bool h)
        {
            TargetFrame?.SetHidden(h);
            if (h) PeopleMarks?.Hide();
            RefreshPrompt();
        }

        partial void FollowPeople()
        {
            // The stage can change between two looks of the game at who is here.
            if (!OnFoot) TargetFrame.Hide();
            _prompt.StandOn(QuickBarTop + PromptOverQuickBar);
            if (!ShowsPrompt) _prompt.Hide();
            var size = ((RectTransform)_hudRoot.transform).rect.size;
            if (size.x <= 1f || size.y <= 1f) size = new Vector2(1600f, 900f);
            // What E would open can stand there now, or be gone again.
            string beside = Panels.Shown is { } panel ? $"{panel.Root.name} {panel.Page?.PersonId} {panel.Page?.Key}" : string.Empty;
            if (beside != _promptBeside)
            {
                _promptBeside = beside;
                RefreshPrompt();
            }
            _prompt.StandBeside(SideWidth, size.x);
            TargetFrame.StandBeside(SideWidth);
            // The lines keep their place while no prompt is there, so that they do not jump when one comes.
            FloatingCallouts.StandOverPrompt(OnFoot ? QuickBarTop + PromptOverQuickBar + TacSimTalkPrompt.Height + TacSimFloatingCallouts.OverPrompt - size.y * 0.5f : (float?)null,
                SideWidth, TacSimFrameLayout.RoomBeside(size.x, SideWidth));
            if (OnFoot && !_isCinematicHudActive && Around != null) PeopleMarks.Draw(Around.Camera(), Around.Feet(), size, Room?.Covered(size));
            else PeopleMarks.Hide();
        }

        /// <param name="talk">Whom [F] talks to while [E] does something else.</param>
        public void SetFocusedInteractable(WorldInteractable wi, WorldInteractable talk = null)
        {
            _promptUse = wi;
            _promptTalk = talk;
            RefreshPrompt();
        }

        private bool ShowsPrompt => OnFoot && _lastQuickActionSeated != true && !_isCinematicHudActive;

        /// <summary>Says again what the keys do. How far it is to a person, and what they want, change while the keys stay the same.</summary>
        internal void RefreshPrompt()
        {
            if (_prompt == null) return;
            var blocks = !ShowsPrompt ? null : _promptUse != null ? TacSimDeskTalk.Prompt(_promptUse, _promptTalk, About) : ArrivalPrompt();
            // A key that would open what is open already does nothing, so it is not named.
            if (blocks != null && _promptUse != null)
            {
                bool two = blocks.Count > 1;
                if (two && IsOpenAlready(_promptTalk)) blocks.RemoveAt(1);
                if (IsOpenAlready(_promptUse)) blocks.RemoveAt(0);
                if (blocks.Count == 0) blocks = null;
            }
            if (blocks == null) _prompt.Hide();
            else _prompt.Show(blocks[0], blocks.Count > 1 ? blocks[1] : (TacSimPromptBlock?)null);
        }

        private bool IsOpenAlready(WorldInteractable one) => one != null && Around?.IsOpen != null && Around.IsOpen(one);

        /// <summary>What is known of one who is here. Without a game it is what the thing itself says.</summary>
        internal TacSimNearby About(WorldInteractable one) => Around?.Of != null ? Around.Of(one) : TacSimNearby.Of(one);

        /// <summary>The ship has just come in, and the player stands aboard with nothing at hand.</summary>
        private List<TacSimPromptBlock> ArrivalPrompt()
        {
            string port = _boundTradeState?.RecentArrivalPort;
            if (Stage != Core.TacSimActiveStage.ShipInteriorWalk || string.IsNullOrEmpty(port)) return null;
            string line = _boundTradeState.TryEstimateDestinationCargoPayout(port, out var payout)
                ? $"Sell {payout.ItemSummary} ashore, about {TacSimKitWords.Credits(payout.EstimatedGrossMinor / 100 * 100)}"
                : "Step ashore to trade or turn in";
            return new List<TacSimPromptBlock> { new TacSimPromptBlock(null, $"Arrived at {port}", line) };
        }
    }
}
