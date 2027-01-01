using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using TacSim.Net;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>The rows that the desks of the trade window were drawn with before the kit. The Jobs tab still is.</summary>
    public sealed partial class TacSimEconomyPanels
    {
        /// <summary>What an act of a desk waits for: the section that shows what became of it, and how to ask for that again.</summary>
        private sealed class ActDesk
        {
            public Func<PortSectionView> View;
            public Action Refresh;
            /// <summary>An act that went out, until the section has been read again. No other goes out meanwhile.</summary>
            public TacSimSentWords Sent;
            /// <summary>Where it is drawn, null for the Industry tab.</summary>
            public DeskSheet On;
        }

        /// <summary>The cards of a tab, with the lines and the buttons that the desks drew there.</summary>
        private sealed class DeskSheet
        {
            public Func<Transform> Root;
            public Action Redraw;
            public List<Text> Texts = new List<Text>();
            public Dictionary<string, Button> Acts = new Dictionary<string, Button>(StringComparer.Ordinal);
        }

        private void DrawBayLine(TacSimBayLine line, ActDesk of)
        {
            float buttons = (line.Act != null ? 100f : 0f) + (line.Pick != null ? 60f : 0f);
            var row = BayRow(line.Text, new Color(0.06f, 0.14f, 0.22f, 0.92f), buttons, warn: line.Warn, on: of.On);
            if (line.Act != null) DrawBayAct(row, line.Text, line.Act, -94f, -6f, of);
            if (line.Pick == null) return;
            bool picks = _bayPicks.Contains(line.Pick);
            var pick = CreateButton(row.transform, picks ? "PICKED" : "PICK", picks ? new Color(0.14f, 0.50f, 0.38f) : new Color(0.20f, 0.32f, 0.44f), () =>
            {
                if (!_bayPicks.Remove(line.Pick)) _bayPicks.Add(line.Pick);
                RebuildIndustryOrderCards();
            });
            PlaceBayButton(pick, -154f, -98f);
            _bayPickBtns[line.Pick] = pick;
        }

        /// <summary>
        /// The button of an act. One that spends or ends something goes out on the second press, and the first shows what it does
        /// and what it costs. Its row says why it is off.
        /// </summary>
        private void DrawBayAct(GameObject row, string words, TacSimBayAct act, float left, float right, ActDesk of)
        {
            bool waits = of.Sent.IsOut(of.View());
            string rest = act.Label.ToUpperInvariant();
            string text = MushProtocol.EscapeUnityRichText(words);
            if (act.Gate.Reason != null) text += $"\n<color=#FFCC66>{MushProtocol.EscapeUnityRichText(act.Gate.Reason)}</color>";
            var label = row.GetComponentInChildren<Text>();
            Button button = null;
            void Show(bool armed)
            {
                if (button == null) return;
                button.GetComponentInChildren<Text>().text = armed ? "CONFIRM" : waits ? "SENT" : rest;
                TacSimKitLook.Dress(button, armed, !armed && waits, () => _twice.TimeLeft);
                SizeBayRow(row, label, armed ? $"{text}\n<color=#FFDF9E>Confirm: {MushProtocol.EscapeUnityRichText(act.Names)}</color>" : text);
            }
            button = CreateButton(row.transform, rest, act.Twice ? new Color(0.46f, 0.30f, 0.14f) : new Color(0.14f, 0.50f, 0.38f), () =>
            {
                if (!act.Gate.Interactable || of.Sent.IsOut(of.View())) return;
                bool isPageTo = TacSimJobsDesk.IsPageTo(act.Command);
                if (!isPageTo && WaitsForRun()) return;
                if (act.Twice && !_twice.Press(act.Command, act.Names, Show)) return;
                if (isPageTo)
                {
                    FillInputLine?.Invoke(act.Command);
                    return;
                }
                _emitCommand?.Invoke(act.Command);
                of.Refresh();
                of.Sent.Send(act.Command, of.View(), () => { });
                _bayPicks.Clear();
                (of.On ?? IndustrySheet).Redraw();
            });
            button.interactable = act.Gate.Interactable && !waits;
            PlaceBayButton(button, left, right);
            Show(false);
            if (act.Twice) _twice.Redrawn(act.Command, act.Names, Show);
            (of.On ?? IndustrySheet).Acts[act.Command] = button;
        }

        private GameObject BayRow(string words, Color bg, float buttons = 0f, FontStyle style = FontStyle.Normal, bool warn = false, DeskSheet on = null)
        {
            on ??= IndustrySheet;
            var row = CreateCardRow(on.Root(), "BayRow", bg, 24f);
            var label = CreateText(row.transform, string.Empty, 10, style, TextAnchor.MiddleLeft, warn ? new Color(1f, 0.86f, 0.62f) : Color.white);
            label.supportRichText = true;
            SetRect(label.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-10f - buttons, -2f));
            SizeBayRow(row, label, MushProtocol.EscapeUnityRichText(words));
            on.Texts.Add(label);
            return row;
        }

        /// <summary>A row is as high as its lines, at about so many characters each.</summary>
        private static void SizeBayRow(GameObject row, Text label, string text)
        {
            label.text = text;
            int lines = Regex.Replace(text, "<[^>]*>", string.Empty).Split('\n').Sum(line => 1 + line.Length / 110);
            var size = row.GetComponent<LayoutElement>();
            size.minHeight = size.preferredHeight = 10f + 14f * lines;
        }

        private static void PlaceBayButton(Button button, float left, float right) =>
            SetRect(button.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(left, 2f), new Vector2(right, -2f));

        private GameObject DeskHead(string title, Action refresh, DeskSheet on = null)
        {
            var head = BayRow(title, new Color(0.10f, 0.22f, 0.34f, 0.96f), 92f, FontStyle.Bold, on: on);
            PlaceBayButton(CreateButton(head.transform, "REFRESH", new Color(0.16f, 0.36f, 0.48f), refresh), -86f, -6f);
            return head;
        }

        private void DrawGroup(TacSimBayGroup group, ActDesk of)
        {
            BayRow(group.Title, new Color(0.10f, 0.20f, 0.30f, 0.95f), style: FontStyle.Bold, on: of.On);
            foreach (var line in group.Lines) DrawBayLine(line, of);
        }
    }
}
