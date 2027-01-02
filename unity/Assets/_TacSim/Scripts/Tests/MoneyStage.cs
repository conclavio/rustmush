using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>The tab Money in a whole client beside the recorded server, and its rows by themselves for made answers.</summary>
    internal static class MoneyStage
    {
        internal const string Finance = "port.finance", Fleet = "port.fleet";

        /// <summary>Opens a section of the tab, and forgets what went out until then.</summary>
        internal static void With(TacSimMoneySection section, Action<ScreenStage> check, Action<ScreenStage> before = null)
        {
            using var stage = new ScreenStage(new ScreenPicture { Id = "money", Before = before });
            stage.Hud.BindWsClient(stage.Server.Client);
            stage.Pass(ScreenStage.SettleMs);
            stage.Hud.OpenMoney(section);
            stage.Pass(ScreenStage.SettleMs);
            stage.Server.Commands.Clear();
            stage.Server.Asked.Clear();
            ScreenStage.AMoment();
            check(stage);
        }

        internal static JsonNode List(ScreenStage stage, string section, string feed = Finance) => stage.Server.Frames[feed][section];
        internal static JsonNode Row(ScreenStage stage, string section, int at = 0, string feed = Finance) => List(stage, section, feed)["rows"][at];
        internal static JsonNode ById(ScreenStage stage, string section, long id) => List(stage, section)["rows"].AsArray().First(row => row.Long("id") == id);
        /// <summary>A null is a word of the server too, and stays.</summary>
        internal static void Set(JsonNode row, string fields)
        {
            foreach (var field in JsonNode.Parse(fields).AsObject()) row[field.Key] = field.Value;
        }

        /// <summary>A row of the sample with other fields.</summary>
        internal static JsonNode Like(JsonNode row, string fields)
        {
            var made = row.Clone();
            Set(made, fields);
            return made;
        }

        internal static void Only(ScreenStage stage, string section, params JsonNode[] rows) => stage.Server.Frames[Finance][section] = BookFeed.List(rows);

        /// <summary>The server says that these changed, and the client has read them.</summary>
        internal static void Changed(ScreenStage stage, params string[] sections)
        {
            stage.Server.Change(sections.Select(section => section.Contains('/') ? section : $"{Finance}/{section}").ToArray());
            stage.Pass(ScreenStage.SettleMs);
        }

        /// <summary>So many seconds go by. The clock of a stage counts the frames of a picture.</summary>
        internal static void After(ScreenStage stage, float secs)
        {
            Time.frameCount += Mathf.RoundToInt(secs / TacSim.Time.PictureFrame);
            stage.Pass(50);
        }

        internal static void Press(ScreenStage stage, string id)
        {
            ScreenStage.AMoment();
            stage.PressAct(id);
            stage.Pass(300);
        }

        /// <summary>Two presses. The first one sends nothing, and says what the second one does.</summary>
        internal static void Twice(ScreenStage stage, string id, string names, string command)
        {
            stage.Server.Commands.Clear();
            Press(stage, id);
            CollectionAssert.IsEmpty(Sent(stage), id);
            StringAssert.Contains($"Press again to send: {names}", Page(stage), id);
            Press(stage, id);
            CollectionAssert.AreEqual(new[] { command }, Sent(stage), id);
        }

        internal static string[] Sent(ScreenStage stage) => stage.Server.Commands.Where(line => !line.StartsWith("+quest/", StringComparison.Ordinal)).ToArray();
        /// <summary>All that the open page says. Words that wrap stand on one line here.</summary>
        internal static string Page(ScreenStage stage) => stage.Hud.Money.Host.Words.Replace('\u00a0', ' ');
        internal static bool Has(ScreenStage stage, string id) => ButtonOf(stage, id) != null;
        internal static TacSimKitButton ButtonOf(ScreenStage stage, string id) => stage.Hud.Money.Body.GetComponentsInChildren<TacSimKitTouch>().Select(one => one.On).FirstOrDefault(one => one?.Id == id && one.Root.gameObject.activeInHierarchy);
        internal static bool IsOn(ScreenStage stage, string id) => ButtonOf(stage, id).Button.interactable;

        // ---- Rows by themselves -----------------------------------------------------------------------------------------

        internal static JsonNode Sample => RecordedPortServer.Sample("port_finance.json");

        /// <summary>The look on an answer that nobody asked a server for.</summary>
        internal static TacSimMoneyLook Look(JsonNode frame, double passed = 0d) => new TacSimMoneyLook
        {
            View = section => frame.ContainsKey(section) ? new PortSectionView(PortSectionState.Data, frame[section], frame) : PortSectionView.Loading, Passed = _ => passed,
        };

        /// <summary>The sample with other rows in one of its lists.</summary>
        internal static JsonNode FrameWith(string section, params JsonNode[] rows)
        {
            var frame = Sample;
            frame[section] = BookFeed.List(rows);
            return frame;
        }

        internal static JsonNode SampleRow(string section, int at = 0) => Sample[section]["rows"][at];

        /// <summary>The words of a row: its cells, what stands under it, and its acts with why one is off.</summary>
        internal static string Says(TacSimKitTableRow row)
        {
            IEnumerable<string> Of(TacSimKitCell cell) => cell == null ? Enumerable.Empty<string>() : new[] { cell.First, cell.Words, cell.Parts == null ? null : string.Concat(cell.Parts.Select(part => part.Words)), cell.Second, cell.Third, cell.Tag?.Words };
            return string.Join(" | ", new[] { row.Group, row.Aside, row.Says }.Concat((row.Cells ?? new TacSimKitCell[0]).SelectMany(Of)).Concat((row.Body ?? new TacSimKitCell[0]).SelectMany(Of))
                .Concat((row.Acts ?? new TacSimAct[0]).Select(act => act.IsOn ? act.Label : $"{act.Label}: {act.Reason}")).Concat(new[] { row.Under, row.Then }).Where(words => !string.IsNullOrEmpty(words)));
        }

        internal static string Says(IEnumerable<TacSimKitTableRow> rows) => string.Join("\n", rows.Select(Says));
    }
}
