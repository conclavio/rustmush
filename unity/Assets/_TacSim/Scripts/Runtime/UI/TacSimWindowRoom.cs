using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// Keeps the windows and the parts around them out of each other's way, at every size of the screen. A window stands in
    /// the right area of <see cref="TacSimFrameLayout"/>, so that the log at the left can be read and written in beside it, and
    /// is made smaller when the area is too low for it. A part that a window would cover steps back whole, and so does one that
    /// lies behind a card of a fight. The map goes to the left column instead. Only the bug report and the studio still cover
    /// the log, and the answers of the game then have a strip at the bottom. What stands in the middle at the top of a fight
    /// keeps to the room between the cards.
    /// </summary>
    internal sealed class TacSimWindowRoom
    {
        /// <summary>How far down the strip at the top reaches, with a gap.</summary>
        internal const float BelowTopStrip = 66f;
        private const float Edge = 8f;
        private const string Chat = "CommsDrawer";
        internal const string Wayfinder = "WayfinderCompassBanner";
        /// <summary>The right end of the frames in a seat, with a gap.</summary>
        private const float BesideFrames = 572f;
        /// <summary>How far down the lines in the middle at the top of a fight reach, and half a line more.</summary>
        private const float BelowMiddle = 226f;
        /// <summary>The same for two rows, such as the scene under the way.</summary>
        private const float BelowScene = 208f;
        /// <summary>How high the log is when the player has not made it higher.</summary>
        internal const float ChatHeight = TacSimFrameLayout.LogCollapsed;

        /// <summary>The windows of the right area.</summary>
        private static readonly string[] WindowNames =
        {
            TacSimChart.LayerName, "PlanetaryGroundChartModal", "OocArenaLobbyModal", "CharacterShipSheetModal", TacSimCargoWindow.Name,
            "OpsDirectoryModal", "QuestAndOpsJournalModal", "NpcQuestDialogModal", "SceneAndSignalIntelModal", "SocialMailCommsModal",
            "KeybindsAndMacrosModal", "CommandPaletteModal", "ModalInspector", TacSimTerminal.Name,
            TacSimHudController.QuestionPanelName, TacSimHudController.CoopPanelName,
        };

        /// <summary>The two charts are a card on a layer of their own, which is as large as the screen and has nothing to see.</summary>
        internal static readonly Dictionary<string, string> CardOf = new Dictionary<string, string>
        {
            [TacSimChart.LayerName] = TacSimChart.CardName, ["PlanetaryGroundChartModal"] = "GroundChartCard",
        };

        /// <summary>
        /// Those that fill the right area and are dark behind: the trade terminal, the cargo window and the solar chart. They are larger than every other
        /// window, and would look out behind it. So they go whole when one lies over them.
        /// </summary>
        private static bool IsLarge(RectTransform window) => window.name == TacSimTerminal.Name || window.name == TacSimCargoWindow.Name || window.name == TacSimChart.LayerName;

        /// <summary>
        /// Takes the mouse behind an open window, so that a press beside it moves nothing in the world. The keys are held back
        /// in the same way (<see cref="TacSimHudController.IsModalOpen"/>). It lies under all parts of the HUD.
        /// </summary>
        internal const string Shield = "BehindWindow";

        private const string Map = "TacticalMinimap";
        /// <summary>It names a key that does nothing while a window is open.</summary>
        private const string KeyPrompt = "InteractBanner";

        /// <summary>The seat and the state of the ship at the quiet helm, in the left column.</summary>
        internal const string ShipCard = "ShipCard";

        internal const string AnswerStrip = "WindowAnswer";
        /// <summary>How far up the strip with the answer reaches.</summary>
        internal const float AnswerTop = 64f;

        /// <summary>What steps back when a window would cover a piece of it.</summary>
        internal static readonly string[] PartNames =
        {
            "QuickActionStrip", "HelmFlightDeckBar", KeyPrompt, "StatusStrip",
            TacSimScenePill.Name, Wayfinder, TacSimTrackerPanel.ObjectName, Map, "PlayerUnitFrame", "TargetUnitFrame",
            "TacticalOverviewDrawer", "TopStrip", Chat, TacSimRigProgress.PanelName, "BridgeHoloControlsStrip", "OrbitalMiningAndTacBar",
            "PlaceHeader", "DeckMap", TacSimHelmDesk.PanelName, ShipCard, "TargetFrame", "QuickActionBar", "UpdateChip", "MailNotice",
            "ArenaTargetInspectCard", "ArenaSquadOrderBar", "ArenaMobilityBar", "ArenaMindStrip",
            TacSimGround.HeaderBox, TacSimGround.CardBox, TacSimGround.MapBox, TacSimGround.ColumnBox, TacSimGround.FootBox,
            TacSimFight.HeaderBox, TacSimFight.UnitBox, TacSimFight.MapBox, TacSimFight.ColumnBox, TacSimFight.FootBox, TacSimFight.AlertBox,
        };

        /// <summary>
        /// What lies behind the cards of a fight, of a dig and of a docking. The cards say the same or more, but for the card of the
        /// target, which steps back only on a screen that has no room for it (<see cref="FitTarget"/>).
        /// </summary>
        private static readonly string[] BehindCards =
        {
            "StatusStrip", TacSimScenePill.Name, "ArenaArmorSchematic", "ArenaTargetInspectCard",
            "ArenaCombatFeedPanel", "ArenaCompassTape", "DockStatusLine", "DockDampButton", "DockAssistButton", "DockAbortButton", "DockBrakeButton",
            "UpdateChip",
        };

        private static readonly string[] CardNames =
        {
            "OwnPlatformCard", "ArenaSquadOrderBar", "ArenaContactsPanel", "ReplayTopBanner", "ReplayRosterAndFeed", "SpaceFireControlCard",
            "DockingHud", "OrbitalMiningAndTacBar", "HelmFlightDeckBar", TacSimHelmDesk.PanelName, Chat, "ArenaCriticalAlertBar", "OnboardShipSimDrillBanner",
            TacSimGround.CardBox, TacSimGround.MapBox, TacSimGround.ColumnBox, TacSimGround.FootBox,
            TacSimFight.UnitBox, TacSimFight.MapBox, TacSimFight.ColumnBox, TacSimFight.FootBox, TacSimFight.AlertBox,
        };

        /// <summary>The cards at the right that leave the room for what stands in the middle at the top.</summary>
        internal static readonly string[] RightCards = { "ArenaContactsPanel", "ReplayRosterAndFeed", "SpaceFireControlCard", "DockingHud" };

        internal static readonly string[] MiddleNames =
        {
            "RedVsBlueScoreboard", "ArenaCompassTape", "ArenaCriticalAlertBar", "OnboardShipSimDrillBanner", "ArenaCriticalStatusBanner",
            "ArenaBannerLine", "ReplayTopBanner",
        };

        /// <summary>The parts on the canvas of the panel bar, which no window covers.</summary>
        private static readonly string[] BarNames = { TacSimPanelBar.BarName, TacSimEscMenu.MenuName, TacSimUpdateChip.NoteName };

        /// <summary>The height of the contacts with a few of their rows.</summary>
        private const float FewestContacts = 200f;
        /// <summary>Their height without a row: the header, and the places to drive to.</summary>
        internal const float NoContactsHeight = 68f;

        private readonly RectTransform _hud;
        private readonly TacSimFloatingCallouts _callouts;
        private readonly TacSimTacticalMinimap _map;
        private readonly GameObject _shield;
        /// <summary>The windows that are open now, with the strip of the answer.</summary>
        private readonly List<Rect> _open = new List<Rect>();
        private readonly List<(RectTransform Window, Rect Place)> _windows = new List<(RectTransform, Rect)>();
        private readonly List<Rect> _covered = new List<Rect>();
        /// <summary>Where the card of the options stands while it is open.</summary>
        private Rect? _cardPlace;
        private readonly Dictionary<string, RectTransform> _named = new Dictionary<string, RectTransform>();
        private readonly Dictionary<RectTransform, Rect> _made = new Dictionary<RectTransform, Rect>();
        private bool _writes;

        /// <summary>Whether the game answered while the window is open that is open now.</summary>
        public bool Answered { get; set; }

        /// <summary>How far down from the upper edge the lowest banner in the middle reaches, or the line with the figures of the ship.</summary>
        internal float MiddleFoot { get; private set; } = UnderFigures;
        private const float UnderFigures = 114f;

        /// <summary>Whether the contacts of a fight have no row to show.</summary>
        public bool NoContacts { get; set; }

        /// <summary>The side panel that is open, or null.</summary>
        internal RectTransform SidePanel { get; set; }
        /// <summary>The side panel is the only window, and the player walks: the mouse and the keys are for the world beside it.</summary>
        internal bool PanelIsFree { get; set; }
        /// <summary>The width of what stands at the right edge.</summary>
        internal float SideWidth { get; set; } = TacSimFrameLayout.TrackerWidth;
        /// <summary>The player has a machine before them on the ground, a rig or one in a fight, with names over what is there.</summary>
        internal bool IsOnGround { get; set; }
        /// <summary>How far down the middle of a line over the ground is: under the bar of the panels, and over the names.</summary>
        internal const float BelowBar = 94f;
        /// <summary>The window of the minds has a canvas of its own. Whether that lies under those of the HUD now.</summary>
        internal bool MindsAreBehind { get; set; }

        public TacSimWindowRoom(Transform hud, TacSimFloatingCallouts callouts, TacSimTacticalMinimap map = null)
        {
            _hud = (RectTransform)hud;
            _callouts = callouts;
            _map = map;
            _shield = new GameObject(Shield, typeof(RectTransform), typeof(Image));
            _shield.transform.SetParent(hud, false);
            _shield.transform.SetAsFirstSibling();
            var whole = (RectTransform)_shield.transform;
            whole.anchorMin = Vector2.zero;
            whole.anchorMax = Vector2.one;
            whole.offsetMin = whole.offsetMax = Vector2.zero;
            _shield.GetComponent<Image>().color = Color.clear;
            _shield.SetActive(false);
            var wanted = new HashSet<string>(WindowNames.Concat(CardOf.Values).Concat(PartNames).Concat(BehindCards).Concat(CardNames).Concat(MiddleNames).Concat(BarNames).Append(AnswerStrip));
            foreach (var one in hud.GetComponentsInChildren<RectTransform>(true))
                if (wanted.Contains(one.name) && !_named.ContainsKey(one.name)) _named.Add(one.name, one);
            foreach (string name in WindowNames) Named(name)?.SetAsLastSibling();
        }

        internal IEnumerable<RectTransform> Windows => WindowNames.Select(Named).Where(one => one != null);

        internal RectTransform Named(string name) => _named.TryGetValue(name, out var found) && found != null ? found : null;

        private bool Shown(string name) => Named(name) is { } one && one.gameObject.activeInHierarchy;

        /// <summary>
        /// Whether the player writes in the log. A press on Enter beside the line takes the focus from the line, and the button must stay there
        /// until the mouse is let go.
        /// </summary>
        public bool Writes(bool focused, bool pressed) => _writes = focused || _writes && pressed;

        /// <summary>
        /// Puts all of it in its place, in each frame. <paramref name="writes"/> is whether the player writes in the chat,
        /// <paramref name="minds"/> is the window of the minds, which has a canvas of its own and stands with the others, and
        /// <paramref name="others"/> are the bug report and the studio, which keep the middle or the whole of the screen.
        /// </summary>
        public void Arrange(bool writes, RectTransform minds, params RectTransform[] others) => Arrange(_hud.rect.size, writes, minds, others);

        internal void Arrange(Vector2 screen, bool writes, RectTransform minds = null, params RectTransform[] others)
        {
            if (screen.x < 1f || screen.y < 1f) return;
            var open = _open;
            open.Clear();
            var windows = _windows;
            windows.Clear();
            foreach (var window in Windows.Append(minds))
            {
                if (window == null || !window.gameObject.activeInHierarchy) continue;
                var card = CardOf.TryGetValue(window.name, out string name) ? Named(name) : window;
                windows.Add((window, card.anchorMin == card.anchorMax ? Dock(card, screen) : Place(card, screen)));
            }
            // A side panel and a terminal do not fit beside each other on every screen. The one that lies lower goes whole, or its edge
            // would look out from behind the other. It is still open, and Esc brings it back.
            Rect? panel = null;
            int at = windows.FindIndex(one => one.Window == SidePanel);
            if (at >= 0)
            {
                bool isAway = IsUnder(windows[at]);
                if (!isAway) panel = windows[at].Place;
                foreach (var one in windows)
                    StepBack(one.Window.gameObject, one.Window == SidePanel ? isAway
                        : !isAway && !Lies(one.Window, SidePanel) && one.Place.Overlaps(windows[at].Place) || IsLarge(one.Window) && IsUnder(one));
            }
            else foreach (var one in windows) StepBack(one.Window.gameObject, IsLarge(one.Window) && IsUnder(one));

            bool Lies(RectTransform window, RectTransform other) => window == minds ? !MindsAreBehind : other == minds ? MindsAreBehind : window.GetSiblingIndex() > other.GetSiblingIndex();
            bool IsUnder((RectTransform Window, Rect Place) one) => windows.Exists(other => other.Window != one.Window && Lies(other.Window, one.Window) && other.Place.Overlaps(one.Place));
            open.AddRange(windows.Where(one => !IsAway(one.Window)).Select(one => one.Place));
            foreach (var window in others)
            {
                if (window == null || !window.gameObject.activeInHierarchy) continue;
                open.Add(window.anchorMin == window.anchorMax ? Stand(window, screen, BelowTopStrip, AnswerTop + Edge) : new Rect(Vector2.zero, screen));
            }
            bool isOpen = open.Count > 0;
            if (_shield.activeSelf != (isOpen && !PanelIsFree)) _shield.SetActive(isOpen && !PanelIsFree);
            // Behind the large ones the world is dark. The other windows get that with their own cuts.
            var behind = windows.Exists(one => IsLarge(one.Window) && !IsAway(one.Window)) ? TacSimPalette.WorldDim : Color.clear;
            var shield = _shield.GetComponent<Image>();
            if (!shield.color.Equals(behind)) shield.color = behind;
            // The way that is shown and the scene have a row each, under the figures of the ship or the frame of the target. Both are for the
            // walk, and stand between the column and the tracker, or a side panel.
            MiddleFoot = UnderFigures;
            float top = -UnderFigures;
            if (Named(TacSimTargetFrame.ObjectName) is { } target && Shown(target.name))
            {
                MiddleFoot = -target.offsetMin.y;
                top = target.offsetMin.y - 10f;
            }
            if (Named(Wayfinder) is { } way && Shown(Wayfinder))
            {
                float right = screen.x - TacSimFrameLayout.SideMargin - SideWidth - TacSimFrameLayout.Gap;
                var (from, to) = Between(Made(way).width, TacSimFrameLayout.RightAreaLeft, right, TacSimFrameLayout.RightAreaLeft + right);
                way.offsetMin = new Vector2(from - screen.x * 0.5f, top - 34f);
                way.offsetMax = new Vector2(to - screen.x * 0.5f, top);
                MiddleFoot = 34f - top;
                top -= 38f;
            }
            if (Named(TacSimScenePill.Name) is { } scene)
            {
                float wide = scene.sizeDelta.x;
                TacSimPanelColumn.Stand(scene, Mathf.Floor(TacSimFrameLayout.MiddleOf(screen.x, SideWidth) - wide / 2f), -top, wide, TacSimScenePill.Height);
                if (Shown(scene.name)) MiddleFoot = TacSimScenePill.Height - top;
            }

            // The pill of a letter stands there too, for as long as it is shown. It takes its place from the lowest banner, so it is no part of that.
            float belowPill = Shown(TacSimMailNotice.Name) ? 20f - Named(TacSimMailNotice.Name).offsetMin.y : 0f;
            FitMiddle(screen, MiddleFoot + 20f, belowPill, panel);
            _callouts?.StepBack(isOpen && !PanelIsFree);
            FitTarget(screen);

            bool chatCovered = Shown(Chat) && open.Any(window => window.Overlaps(Place(Named(Chat), screen)));
            if (_map != null)
            {
                var column = _map.ColumnPlace(screen);
                bool hasRoom = !open.Any(window => window.Overlaps(column)) && !(Shown(Chat) && column.Overlaps(Place(Named(Chat), screen)));
                _map.SetBesideWindow(hasRoom && open.Any(window => window.Overlaps(_map.CornerPlace(screen))));
            }
            if (!isOpen) Answered = false;
            if (Named(AnswerStrip) is { } answer)
            {
                bool shown = Answered && chatCovered && !writes;
                if (answer.gameObject.activeSelf != shown) answer.gameObject.SetActive(shown);
                if (shown)
                {
                    // A window puts itself above all others when it opens.
                    if (answer.GetSiblingIndex() != answer.parent.childCount - 1) answer.SetAsLastSibling();
                    open.Add(Place(answer, screen));
                }
            }

            var cards = CardNames.Where(Shown).Select(name => (name, place: Place(Named(name), screen))).ToList();
            foreach (string name in PartNames.Union(BehindCards))
            {
                if (!Shown(name)) continue;
                var place = Place(Named(name), screen);
                bool covered = name == KeyPrompt && isOpen && !PanelIsFree ||
                               PartNames.Contains(name) && !(name == Chat && writes) && open.Any(window => window.Overlaps(place)) ||
                               BehindCards.Contains(name) && cards.Any(card => card.name != name && card.place.Overlaps(place));
                StepBack(Named(name).gameObject, covered);
            }
            // The cards of a fight and of a dig are a little wider than the panel, and would look out beside it.
            foreach (string name in RightCards.Append("OwnPlatformCard"))
                if (Shown(name)) StepBack(Named(name).gameObject, panel is { } side && side.Overlaps(Place(Named(name), screen)));
        }

        private static bool IsAway(RectTransform one) => one.GetComponent<CanvasGroup>() is { } group && group != null && group.alpha <= 0f;

        /// <summary>
        /// On a low screen the contacts of a fight leave the room for the card of the target, down to a few rows of their own.
        /// Below that the card of the target steps back.
        /// </summary>
        private void FitTarget(Vector2 screen)
        {
            if (!Shown("OwnPlatformCard") || Named("ArenaContactsPanel") is not { } contacts) return;
            float low = 360f - screen.y;
            if (Named("ArenaTargetInspectCard") is { } target)
            {
                var made = Made(target);
                float foot = Mathf.Max(made.yMin, low);
                bool fits = Made(contacts).yMax - (foot + made.height + 8f) >= FewestContacts;
                if (!fits) foot = made.yMin;
                target.offsetMin = new Vector2(target.offsetMin.x, foot);
                target.offsetMax = new Vector2(target.offsetMax.x, foot + made.height);
                if (fits && Shown(target.name)) low = foot + made.height + 8f;
            }
            float bottom = NoContacts ? Made(contacts).yMax - NoContactsHeight : Mathf.Max(Made(contacts).yMin, low);
            contacts.offsetMin = new Vector2(contacts.offsetMin.x, bottom);
        }

        /// <summary>How far up the low log may reach, so that the log of the fight has its place above it.</summary>
        public float ChatTop(float screenHeight)
        {
            const float top = TacSimFrameLayout.BottomMargin + ChatHeight;
            if (screenHeight < 1f || !Shown("ArenaCombatFeedPanel")) return top;
            return Mathf.Min(top, screenHeight + Made(Named("ArenaCombatFeedPanel")).yMin - 4f);
        }

        /// <summary>Takes a part off the screen, or puts it back, without a change to whether it is on.</summary>
        internal static void StepBack(GameObject part, bool away)
        {
            var group = part.GetComponent<CanvasGroup>();
            if (group == null)
            {
                if (!away) return;
                group = part.AddComponent<CanvasGroup>();
            }
            if (group.alpha == (away ? 0f : 1f)) return;
            group.alpha = away ? 0f : 1f;
            group.blocksRaycasts = !away;
        }

        /// <summary>The offsets that a part was made with.</summary>
        private Rect Made(RectTransform one)
        {
            if (_made.TryGetValue(one, out var made)) return made;
            made = Rect.MinMaxRect(one.offsetMin.x, one.offsetMin.y, one.offsetMax.x, one.offsetMax.y);
            _made.Add(one, made);
            return made;
        }

        internal Vector2 MadeSize(RectTransform window) => Made(window).size;

        private Rect Dock(RectTransform window, Vector2 screen) => PutAt(window, screen, Docked(Made(window).size, screen, out float scale), scale);

        private Rect Stand(RectTransform window, Vector2 screen, float above, float below) => PutAt(window, screen, Fit(Made(window), screen, above, below, out float scale), scale);

        private static Rect PutAt(RectTransform window, Vector2 screen, Rect place, float scale)
        {
            window.localScale = new Vector3(scale, scale, 1f);
            window.anchoredPosition = place.center - screen * 0.5f;
            return place;
        }

        /// <summary>
        /// Where a window of this size stands: in the corner of the right area next to the column and the panel bar. The title is
        /// then in the same place in each of them, and on a wide screen the room that is left over is in one piece.
        /// </summary>
        internal static Rect Docked(Vector2 size, Vector2 screen, out float scale)
        {
            var area = RightArea(screen);
            scale = Mathf.Min(1f, Mathf.Min(area.width / size.x, area.height / size.y));
            size *= scale;
            return new Rect(area.xMin, area.yMax - size.y, size.x, size.y);
        }

        internal static Rect RightArea(Vector2 screen) => Rect.MinMaxRect(
            TacSimFrameLayout.RightAreaLeft, TacSimFrameLayout.BottomMargin, screen.x - TacSimFrameLayout.SideMargin, screen.y - TacSimFrameLayout.RightAreaTop);

        /// <summary>Makes a window fit whose card stands in the middle of a dimmed screen.</summary>
        internal void FitCard(RectTransform card)
        {
            var screen = _hud.rect.size;
            _cardPlace = null;
            if (card == null || screen.x < 1f || screen.y < 1f) return;
            var place = Stand(card, screen, BelowTopStrip, Edge);
            if (card.gameObject.activeInHierarchy) _cardPlace = place;
        }

        /// <summary>
        /// The place of every part and every window that is on the screen now, from the middle of the screen. No panel is quite opaque, so
        /// the names over people keep out of all of them.
        /// </summary>
        internal IReadOnlyList<Rect> Covered(Vector2 screen)
        {
            _covered.Clear();
            void Add(Rect place) => _covered.Add(new Rect(place.x - screen.x * 0.5f, place.y - screen.y * 0.5f, place.width, place.height));
            foreach (var window in _open) Add(window);
            if (_cardPlace is { } card) Add(card);
            foreach (string name in PartNames.Concat(BarNames))
                if (Shown(name) && !(Named(name).GetComponent<CanvasGroup>() is { } group && group != null && group.alpha <= 0f)) Add(Place(Named(name), screen));
            if (_callouts != null && _callouts.Milestone is { } milestone) Add(Place(milestone, screen));
            if (IsOnGround) _callouts?.AddLines(_covered);
            return _covered;
        }

        /// <summary>
        /// Where a window stands whose offsets are from the middle of the screen: where it was made to, but whole on the screen
        /// and this far from its upper and its lower edge.
        /// </summary>
        internal static Rect Fit(Rect made, Vector2 screen, float above, float below, out float scale)
        {
            scale = Mathf.Min(1f, Mathf.Min((screen.x - 2f * Edge) / made.width, (screen.y - above - below) / made.height));
            var size = made.size * scale;
            var middle = screen * 0.5f + made.center;
            middle.x = Mathf.Clamp(middle.x, Edge + size.x * 0.5f, screen.x - Edge - size.x * 0.5f);
            middle.y = Mathf.Clamp(middle.y, below + size.y * 0.5f, screen.y - above - size.y * 0.5f);
            return new Rect(middle - size * 0.5f, size);
        }

        /// <summary>The part of a row of this width that has room between the two ends, as near to the middle as it can be.</summary>
        internal static (float left, float right) Between(float width, float left, float right, float screenWidth)
        {
            width = Mathf.Min(width, right - left);
            float middle = Mathf.Clamp(screenWidth * 0.5f, left + width * 0.5f, right - width * 0.5f);
            return (middle - width * 0.5f, middle + width * 0.5f);
        }

        /// <param name="belowBanners">How far down the lowest banner reaches, and half a line more.</param>
        /// <param name="belowPill">The same for the pill of a letter, or 0 without one.</param>
        /// <param name="panel">Where the side panel stands, which reaches further to the left than the cards of a fight that step back under it.</param>
        private void FitMiddle(Vector2 screen, float belowBanners, float belowPill, Rect? panel)
        {
            string card = RightCards.FirstOrDefault(Shown);
            if (IsOnGround)
            {
                float from = TacSimFrameLayout.SideMargin + TacSimFrameLayout.ColumnWidth + 10f;
                float to = Mathf.Min(screen.x - TacSimFrameLayout.SideMargin - TacSimGround.ColumnWidth, panel?.xMin ?? float.MaxValue) - 10f;
                _callouts?.KeepTo((from + to - screen.x) * 0.5f, to - from, screen.y * 0.5f - Mathf.Max(BelowBar, belowPill), beginsHigh: true);
                return;
            }
            if (card == null)
            {
                _callouts?.KeepTo(0f, float.MaxValue, screen.y * 0.5f - Mathf.Max(BelowScene, Mathf.Max(belowBanners, belowPill)));
                return;
            }
            float right = Mathf.Min(Place(Named(card), screen).xMin, panel?.xMin ?? float.MaxValue) - 10f;
            float left = Mathf.Min(BesideFrames, right - 200f);
            foreach (string name in MiddleNames)
            {
                if (Named(name) is not { } one) continue;
                var made = Made(one);
                var (from, to) = Between(made.width, left, right, screen.x);
                one.offsetMin = new Vector2(from - screen.x * 0.5f, made.yMin);
                one.offsetMax = new Vector2(to - screen.x * 0.5f, made.yMax);
            }
            var (first, last) = Between(TacSimFloatingCallouts.Width, left, right, screen.x);
            _callouts?.KeepTo((first + last - screen.x) * 0.5f, last - first, screen.y * 0.5f - Mathf.Max(BelowMiddle, belowPill));
        }

        /// <summary>Where a part of the HUD stands on the screen, from its anchors and those of what it is in.</summary>
        internal Rect Place(RectTransform one, Vector2 screen)
        {
            var above = one.parent == null || one == _hud || one.parent == _hud ? new Rect(Vector2.zero, screen) : Place((RectTransform)one.parent, screen);
            return Rect.MinMaxRect(
                above.xMin + above.width * one.anchorMin.x + one.offsetMin.x, above.yMin + above.height * one.anchorMin.y + one.offsetMin.y,
                above.xMin + above.width * one.anchorMax.x + one.offsetMax.x, above.yMin + above.height * one.anchorMax.y + one.offsetMax.y);
        }
    }
}
