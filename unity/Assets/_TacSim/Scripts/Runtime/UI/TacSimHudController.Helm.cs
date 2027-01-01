using TacSim.World;
using UnityEngine;

namespace TacSim.UI
{
    /// <summary>The seat at the controls: which helm stands, and the trip that it is about.</summary>
    public sealed partial class TacSimHudController
    {
        /// <summary>So long 1 to 9 do nothing after the acts on them have changed by themselves.</summary>
        internal const float HelmKeysRest = 1f;

        /// <summary>What the feeds say. <see cref="HelmState"/> is what stands on the screen.</summary>
        private TacSimHelmState _helmTold;
        private string _helmMode = string.Empty;

        /// <summary>Which helm stands, and its board. Every part of the helm asks this, so that the older one and the quiet one never stand together.</summary>
        internal TacSimHelmState HelmState { get; private set; }

        /// <summary>The trip of the panel at the helm, or null. Reading it asks the server for its figures.</summary>
        internal TacSimHelmTrip HelmTrip => TacSimHelmTrip.Of(this);

        /// <summary>Until then 1 to 9 do nothing, since an encounter began or ended, or the board of the helm changed and its acts with it.</summary>
        internal float HelmKeysRestUntil { get; private set; } = float.MinValue;

        /// <summary>The panel of the quiet helm.</summary>
        internal TacSimHelmDesk Helm { get; private set; }

        /// <summary>The width of that panel: beside the log up to the tracker, or up to a side panel. It grows on a wider screen.</summary>
        internal float HelmWidth => TacSimFrameLayout.RoomBeside(Mathf.Max(QuickBarScreen, 1600f), SideWidth);

        // Each part of the quiet helm puts itself in, from a file of its own, with the pages for its boards (`Helm.Put`).
        partial void PutHelmFrame();
        partial void PutHelmBerth();
        partial void PutHelmVoyage();

        private void BuildHelm()
        {
            Helm = new TacSimHelmDesk(this, _hudRoot.transform, _uiFont);
            PutHelmFrame();
            PutHelmBerth();
            PutHelmVoyage();
        }

        /// <summary>A board without a page shows the older helm.</summary>
        private bool HasHelmPage(TacSimHelmBoard board) => Helm?.PageOf(board) != null;

        /// <summary>
        /// Puts the older helm or the quiet one on the screen, and never both: every place that seats the player, or draws a part of the helm, ends
        /// here. The quiet one goes with the clean view, as the bar under it.
        /// </summary>
        internal void ShowHelm()
        {
            bool isOld = _lastQuickActionSeated == true && !HelmState.IsQuiet;
            if (_helmFlightBar != null && _helmFlightBar.activeSelf != isOld) _helmFlightBar.SetActive(isOld);
            if (!isOld && _bridgeHoloCtrlStrip != null) _bridgeHoloCtrlStrip.SetActive(false);
            Overlays?.SetHelmQuiet(HelmState.IsQuiet);
            if (Ops != null && HelmState.IsQuiet) DrawHelmBar();
            else if (Ops != null) LeaveHelmBar();
            if (!HelmState.IsQuiet) RigProgress?.StandOver(null);
            StepOldPartsBack();
            ShowQuickBar();
            StandPlace();
            DrawShipCard();
            // The panel stands on the bar, so the bar comes first.
            Helm?.Show(HelmState.IsQuiet && !_isCinematicHudActive ? HelmState.Board : TacSimHelmBoard.None);
        }

        /// <summary>The ship, the plan or a quest has changed.</summary>
        private void TouchHelm()
        {
            Helm?.Touch();
            Ops?.Touch();
            DrawShipCard();
        }

        /// <summary>In each frame.</summary>
        internal void FollowHelm()
        {
            FollowHelmState();
            Helm?.Follow();
            FollowHelmFrame();
        }

        /// <summary>Reads the feeds anew. It may run several times in a frame.</summary>
        internal void FollowHelmState()
        {
            var was = _helmTold;
            bool hasTrip = _boundTradeState != null && _boundTradeState.RecentArrivalPort.Length > 0 && TacSimHelmTrip.VenueOf(this) != null;
            _helmTold = TacSimHelmState.Of(Stage, _boundSpaceStage, _boundTradeState, hasTrip, was, Time.unscaledTime);
            if (was.IsQuiet && _helmTold.Board == TacSimHelmBoard.Old || was.Board == TacSimHelmBoard.Old && _helmTold.IsQuiet) HelmKeysRestUntil = Time.unscaledTime + HelmKeysRest;
            var stood = HelmState;
            HelmState = _helmTold.IsQuiet && !HasHelmPage(_helmTold.Board) ? _helmTold.AsOld() : _helmTold;
            if (stood.Board != HelmState.Board) ShowHelm();

            string mode = _boundSpaceStage == null ? string.Empty : _boundSpaceStage.FlightMode;
            if (mode == _helmMode) return;
            // No hint tells of a leg that begins, and none of a clearance that somebody else gave.
            if (_helmMode.Length > 0 && HelmState.IsQuiet) _hullsFeed.Refresh();
            _helmMode = mode;
        }

        private void ResetHelm()
        {
            (_helmTold, HelmState) = (default, default);
            (_helmMode, HelmKeysRestUntil) = (string.Empty, float.MinValue);
            Helm?.Reset();
            Ops?.Reset();
            ShowHelm();
        }
    }
}
