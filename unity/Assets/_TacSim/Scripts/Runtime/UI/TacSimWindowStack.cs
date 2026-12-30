using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace TacSim.UI
{
    /// <summary>
    /// The one place that knows which window lies on top: the one that was opened last. All windows stand in the same corner, so
    /// one that opened under another would not be seen at all. Most of them are parts of the HUD, and there the order of the parts
    /// is the order on the screen. The minds have a canvas of their own, which goes below the HUD while another window lies over
    /// them. The options and the bug report lie over the whole HUD. The studio and the menu have fixed places above all of these.
    /// </summary>
    internal sealed class TacSimWindowStack
    {
        internal const string Minds = "MindTerminalWindow", Options = "DisplayOptions", BugReport = "BugReport";

        private sealed class Entry
        {
            public string Name;
            public Func<RectTransform> Window;
            public Action Close;
            /// <summary>Whether it lies over the whole HUD instead of among its windows.</summary>
            public bool OverHud;
            /// <summary>What to do when another window comes to lie over it (true), and when it is on top again. Null when the order of the parts is enough.</summary>
            public Action<bool> Cover;
            public bool IsCovered;

            public bool IsOpen => Window() is { } window && window != null && window.gameObject.activeSelf;
        }

        private readonly TacSimHudController _hud;
        private readonly List<Entry> _all = new List<Entry>();
        /// <summary>The open ones, the lowest first.</summary>
        private readonly List<Entry> _open = new List<Entry>();
        /// <summary>An empty part above the windows of the HUD, and one above the options. A window above its mark was opened or raised since the last look.</summary>
        private readonly Transform[] _marks;

        internal TacSimWindowStack(TacSimHudController hud, TacSimWindowRoom room)
        {
            _hud = hud;
            void Add(string name, Action close) => _all.Add(new Entry { Name = name, Window = () => room.Named(name), Close = close });
            Add("SolarSystemMapOverlay", () => hud.SolarMap.SetOpen(false));
            Add("PlanetaryGroundChartModal", () => hud.GroundChart.SetOpen(false));
            Add("OocArenaLobbyModal", () => hud.Overlays.ShowArenaLobbyModal(false));
            Add("CharacterShipSheetModal", () => hud.CharacterSheet.SetOpen(false));
            Add("InventoryManifestModal", () => hud.InventoryModal.SetOpen(false));
            Add("OpsDirectoryModal", () => hud.OpsDirectory.SetOpen(false));
            Add("QuestAndOpsJournalModal", () => hud.QuestJournal.SetOpen(false));
            Add("NpcQuestDialogModal", () => hud.QuestJournal.CloseQuestDialog());
            Add("SceneAndSignalIntelModal", () => hud.SceneIntelModal.SetOpen(false));
            Add("SocialMailCommsModal", () => hud.SocialModal.SetOpen(false));
            Add("KeybindsAndMacrosModal", () => hud.KeybindHelp.SetOpen(false));
            Add("CommandPaletteModal", () => hud.CommandPalette.SetOpen(false));
            Add("ModalInspector", () => hud.CloseDetailModal(cancelServerRequest: true));
            Add("TradeAndSailingTerminal", hud.CloseTradeTerminal);
            Add(TacSimHudController.QuestionPanelName, () => hud.QuestionPanel.Close());
            Add(TacSimHudController.CoopPanelName, () => hud.CoopPanel.Close());
            _all.Add(new Entry
            {
                Name = Options, Window = () => hud.DisplayOptions.Overlay, Close = () => hud.DisplayOptions.SetOpen(false), OverHud = true,
                // They dim the whole screen and hold nothing that could be lost.
                Cover = covered => { if (covered) hud.DisplayOptions.SetOpen(false); },
            });
            _all.Add(new Entry
            {
                Name = BugReport, Window = () => hud.BugReportModal.Window, Close = () => hud.BugReportModal.SetOpen(false), OverHud = true,
                // The player's words are in it, so it stays, behind the HUD.
                Cover = covered =>
                {
                    if (covered) hud.BugReportModal.Window.SetAsFirstSibling();
                    else hud.BugReportModal.Window.SetAsLastSibling();
                },
            });
            _all.Add(new Entry
            {
                Name = Minds, Window = () => hud.ResolveActiveMindTerminal()?.Window, Close = () => hud.ResolveActiveMindTerminal().SetTerminalOpen(false),
                Cover = covered => hud.ResolveActiveMindTerminal().SetBehind(covered),
            });
            _marks = new[] { room.Named("ModalInspector").parent, hud.DisplayOptions.Overlay.parent }.Select(parent =>
            {
                var mark = new GameObject("TopOfWindows", typeof(RectTransform)).transform;
                mark.SetParent(parent, false);
                return mark;
            }).ToArray();
        }

        internal IEnumerable<string> Names => _all.Select(one => one.Name);
        internal string TopName => Top()?.Name ?? string.Empty;

        /// <summary>The window on top, or null when none is open.</summary>
        internal RectTransform TopWindow => Top()?.Window();

        private Entry Top()
        {
            Follow();
            return _open.LastOrDefault();
        }

        /// <summary>
        /// A key, or a word on the panel bar. It opens the window, and closes it when it lies on top. One that lies under
        /// another window comes to the front, because to close it there would look as if nothing happened.
        /// </summary>
        /// <param name="press">What the press does when the window is closed or on top.</param>
        public void Press(string name, Action press)
        {
            var top = Top();
            var one = _all.Find(entry => entry.Name == name);
            if (one.IsOpen && one != top)
            {
                ToFront(one);
                Settle();
                return;
            }
            press();
            Follow();
        }

        /// <summary>Closes the window on top. False when none is open.</summary>
        public bool CloseTop()
        {
            if (!(Top() is { } top)) return false;
            top.Close();
            Follow();
            return true;
        }

        /// <summary>Brings what was opened since the last look to the front, whoever opened it. It runs in each frame.</summary>
        public void Follow()
        {
            bool changed = false;
            foreach (var one in _all)
            {
                if (one.IsOpen || !_open.Remove(one)) continue;
                one.IsCovered = false;
                changed = true;
            }
            // Of two in one frame the higher one came last.
            var risen = _all.Where(one => one.IsOpen && (!_open.Contains(one) || HasRisen(one)))
                .OrderBy(one => one.Name == Minds ? 2 : one.OverHud ? 1 : 0).ThenBy(one => one.Window().GetSiblingIndex()).ToList();
            foreach (var one in risen) ToFront(one);
            if (changed || risen.Count > 0) Settle();
        }

        private bool HasRisen(Entry one)
        {
            if (one.Name == Minds) return one.IsCovered && !_hud.ResolveActiveMindTerminal().IsBehind;
            return one.Window().GetSiblingIndex() > _marks[one.OverHud ? 1 : 0].GetSiblingIndex();
        }

        private void ToFront(Entry one)
        {
            _open.Remove(one);
            _open.Add(one);
            one.IsCovered = false;
            if (one.Name != Minds) one.Window().SetAsLastSibling();
            one.Cover?.Invoke(false);
        }

        private void Settle()
        {
            for (int at = 0; at < _open.Count; at++)
            {
                var one = _open[at];
                // The options and the report lie on one another without help.
                bool covered = _open.Skip(at + 1).Any(above => !(one.OverHud && above.OverHud));
                if (one.Cover == null || one.IsCovered == covered) continue;
                one.IsCovered = covered;
                one.Cover(covered);
            }
            _open.RemoveAll(one => !one.IsOpen);
            foreach (var mark in _marks) mark.SetAsLastSibling();
        }
    }
}
