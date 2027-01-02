using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Character;
using TacSim.Space;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>The frame of the quiet helm: the card of the ship, the bar with the acts and `Ops`, and the older parts that step back for it.</summary>
    public sealed partial class TacSimHudController
    {
        internal TacSimShipCard ShipCard { get; private set; }
        internal TacSimOpsMenu Ops { get; private set; }

        /// <summary>Whether the next step of the quest is ashore. Then `Step ashore` in the bar has the diamond. The panel at the berth sets it, which says what for.</summary>
        internal Func<bool> HelmAshore = () => false;

        /// <summary>What the holotank shows, and whether the player looks at it from the seat. The coordinator tells both.</summary>
        internal BridgeHoloMode HoloTable { get; set; }
        internal bool IsBridgeViewed { get; set; }

        internal SpaceFlightController SpaceStage => _boundSpaceStage;

        /// <summary>The entries that stand there, their words with their marks, and the board they were made for. Null while the bar is not that of the helm.</summary>
        private IReadOnlyList<TacSimHelmEntry> _helmEntries;
        private (TacSimHelmEntry Entry, string Word, bool IsQuest, string WhyOff)[] _helmBarSays;
        private TacSimHelmBoard _helmBarBoard;
        private Button _opsButton;

        /// <summary>The older strip stands, and its buttons are not those of the bar.</summary>
        private bool IsOnHelmStrip => _lastQuickActionSeated == true && !HelmState.IsQuiet;

        partial void PutHelmFrame()
        {
            ShipCard = new TacSimShipCard(_hudRoot.transform, _uiFont);
            Ops = new TacSimOpsMenu(this, _quickBar, _uiFont);
        }

        /// <summary>
        /// What a quiet helm does not have: nobody is out there to look for, and the panel, the header and the tracker say the rest. Nor has the ground,
        /// whose map, readings and line of what goes on say all of it, nor a fight.
        /// </summary>
        private void StepOldPartsBack()
        {
            bool isQuiet = HelmState.IsQuiet || HasMachine;
            if (Minimap != null) Minimap.StepsBack = isQuiet;
            if (TacticalOverview != null) TacticalOverview.StepsBack = isQuiet;
            if (TacticalBrackets != null) TacticalBrackets.StepsBack = isQuiet;
            if (isQuiet) UnitFrames?.ClearTarget();
            // On a pad the panel has a row for each rig that works.
            if (RigProgress != null) RigProgress.StepsBack = HelmState.Board == TacSimHelmBoard.Pad || IsOnGround;
            QuestJournal?.StandAtHelm(HelmState.Board, HelmHasFlight, port => TacSimHelmTrip.VenueOf(this) is { } trip && trip.Venue == port);
        }

        /// <summary>
        /// Whether the panel leads to this port, which the next step of the quest is a flight to: by its own amber step while nobody has picked a trip, by
        /// that trip, or by the step ashore that comes before the flight. Else the tracker keeps its button, so that it is in one of the two places and
        /// never in both.
        /// </summary>
        private bool HelmHasFlight(string port) => HelmState.Board is TacSimHelmBoard.Berth or TacSimHelmBoard.Arrived &&
            (QuestAshore != null || (TacSimHelmTrip.VenueOf(this) is { } trip ? trip.Venue == port : ShipStop == null));

        /// <summary>
        /// Puts the acts of the board into the bar, when they are other ones than those that stand there. When the board has changed them, 1 to 9 rest for a
        /// second: the hand may have been on its way to a key that means another thing now.
        /// </summary>
        private void DrawHelmBar()
        {
            var board = HelmState.Board;
            var entries = TacSimHelmBar.Of(board, ShipHasBay());
            var facts = new TacSimHelmBarFacts(ShipHasBay(), _helmShowingOrbitalCam, _boundSpaceStage != null && _boundSpaceStage.IsHullWrecked, HelmAshore());
            var slots = entries.Select(entry => TacSimHelmBar.SlotOf(entry, facts, () => OnStandFromHelmRequested?.Invoke(),
                () => OnCameraModeRequested?.Invoke(_helmShowingOrbitalCam ? CameraRigMode.ShipBridgeHolo : CameraRigMode.OrbitalExterior))).ToList();
            var says = entries.Zip(slots, (entry, slot) => (entry, slot.Word, slot.IsQuest, slot.WhyOff)).ToArray();
            bool isOtherBoard = _helmBarBoard != board;
            if (_helmEntries != null && isOtherBoard)
            {
                Ops.Leave();
                if (!entries.SequenceEqual(_helmEntries)) HelmKeysRestUntil = Time.unscaledTime + HelmKeysRest;
            }
            _helmBarBoard = board;
            _quickBar.HoldKeys(HelmKeysRestUntil);
            if (_helmBarSays != null && says.SequenceEqual(_helmBarSays)) return;

            ClearQuickSlots();
            (_helmEntries, _helmBarSays) = (entries, says);
            _quickActionsContainer = _quickBar.Root;
            _quickBar.Mode = TacSimQuickBar.Place.Left;
            SetQuestDeskRoom(string.Empty);
            if (_interactBanner != null) _interactBanner.SetActive(false);
            foreach (var slot in slots) AddQuickBtn(slot);
            _opsButton = _quickBar.AddLast(TacSimHelmBar.LastWord, Ops.Toggle);
            _quickBar.ShowLastOpen(Ops.IsOpen);
            SwitchQuickSlots();
            _quickBar.Follow(QuickBarScreen, SideWidth);
        }

        /// <summary>The bar goes back to the walk, or gives way to the older strip, whose buttons have to be made again.</summary>
        private void LeaveHelmBar()
        {
            if (_helmEntries == null) return;
            Ops.Leave();
            ClearQuickSlots();
            _quickSlotsAreGone = true;
            _quickBar.Mode = TacSimQuickBar.Place.Middle;
            if (HelmState.Board == TacSimHelmBoard.Old && _lastQuickActionSeated == true && _lastQuickActionKey != null) RefreshContextualQuickActions(_lastQuickActionKey, true);
        }

        /// <summary>The port of the trip that the tracker was drawn for.</summary>
        private string _trackerTrip;

        private void FollowHelmFrame()
        {
            if (!HelmState.IsQuiet) return;
            // A pick tells nobody, and neither does a plan that somebody filed. The tracker gives its button up for a trip, or takes it back.
            string trip = HelmState.Board is TacSimHelmBoard.Berth or TacSimHelmBoard.Pad ? TacSimHelmTrip.VenueOf(this)?.Venue : null;
            if (trip != _trackerTrip)
            {
                _trackerTrip = trip;
                QuestJournal?.RedrawAtHelm();
                Helm.Touch();
            }
            RigProgress?.StandOver(Helm.IsShown ? Helm.Top : (float?)null);
            Ops.Follow();
        }

        private void DrawShipCard()
        {
            if (HelmState.IsQuiet) ShipCard?.Draw(_boundSpaceStage, HelmState.Board);
        }

        private void HearOffer(string line, IReadOnlyList<string> commands) => Ops?.Hear(line, commands);
    }
}
