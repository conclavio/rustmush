using System;
using System.Linq;
using TacSim.Core;
using TacSim.Net;
using UnityEngine;

namespace TacSim.UI
{
    /// <summary>
    /// The posture of the ship and the people held aboard as a section of the works, until the dossier is the window of the player: the two cards of its page
    /// `Ship`, with the desk of the works.
    /// </summary>
    internal sealed class TacSimPostureView : ITacSimDeskPage
    {
        private const string Hulls = TacSimMindBerth.Section, Held = TacSimDossierState.Captives;
        private const float Gap = 12f;

        private readonly RectTransform _root;
        private readonly Func<PortFeedStore> _feeds;
        private readonly TacSimPostureCard _posture;
        private readonly TacSimHeldCard _held;
        private readonly PortFeedPane _pane = new PortFeedPane(TacSimJobsDesk.FleetFeed, Hulls, Held);
        private JsonNode _hullsFrame, _heldFrame;
        private float _heldAt;
        private bool _isShown;

        internal TacSimPostureView(RectTransform into, Font font, TacSimKitDesk desk, Func<PortFeedStore> feeds, Func<string, string> refusalOf)
        {
            _feeds = feeds;
            _root = TacSimKitChoices.Root(into, "PosturePage");
            _posture = new TacSimPostureCard(_root, font, desk, () => ShipView, refusalOf, _pane.Refresh);
            _held = new TacSimHeldCard(_root, font, desk, () => HeldView, refusalOf, _pane.Refresh, saysOffline: true);
            SetShown(false);
        }

        internal TacSimKitList List => _held.List;
        private PortSectionView ShipView => _pane.View(Hulls);
        private PortSectionView HeldView => _pane.View(Held);

        public string Title => "Posture and captives";
        public string Line => null;
        public string Words => string.Join("\n", new[] { _posture.Words, _held.Words }.Where(words => !string.IsNullOrEmpty(words)));

        public void SetShown(bool on)
        {
            _isShown = on;
            TacSimKitWords.Switch(_root, on);
            if (on) _pane.Follow(true, _feeds());
            else _pane.Close();
        }

        public void Follow()
        {
            _pane.Follow(_isShown, _feeds());
            var hulls = ShipView.Frame;
            if (!_pane.IsShown || hulls == null) return;
            // Where a captive is set down goes by where the ship lies. The hint for that is one of `hulls`. One answer can have both.
            if (_hullsFrame != null && !ReferenceEquals(hulls, _hullsFrame) && !ReferenceEquals(hulls, HeldView.Frame)) _feeds()?.Refresh(TacSimJobsDesk.FleetFeed, Held);
            _hullsFrame = hulls;
        }

        public bool Leaves() => false;
        /// <summary>Whether the ship takes an order goes by where the player stands, and no hint tells of a walk.</summary>
        public void Ask() => _pane.Refresh();
        public void Reset() => (_hullsFrame, _heldFrame) = (null, null);

        public void Draw(Vector2 size)
        {
            TacSimKitChoices.Place(_root, 0f, 0f, size.x, size.y);
            string none = null;
            var row = ShipView.Data == null ? null : TacSimMindBerth.Commanded(ShipView.Data, ShipView.Frame, out none);
            string label = row == null ? "Posture" : $"Posture of the {TacSimBayDesk.Said(row, "hull_name")}";
            float y = _posture.Draw(row, row != null, none, true, label, 0f, 0f, size.x) + Gap;
            if (!ReferenceEquals(HeldView.Frame, _heldFrame)) (_heldFrame, _heldAt) = (HeldView.Frame, Time.unscaledTime);
            _held.Draw(null, Time.unscaledTime - _heldAt, 0f, y, size.x, Mathf.Max(0f, size.y - y));
        }
    }
}
