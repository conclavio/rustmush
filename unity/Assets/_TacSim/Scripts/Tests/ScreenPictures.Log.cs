using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>The pictures of the log.</summary>
    internal static partial class ScreenPictures
    {
        // A method, since the order of static fields over two files is not defined.
        private static ScreenPicture[] LogPictures() => new[]
        {
            new ScreenPicture
            {
                Id = "main-log-search", At = "StationWalk", Words = "2 of ",
                Go = Ways(stage => Speak(stage, "#6", "Nadia Okafor-Sato", "Stickney, if anybody has a berth. I can pay my way."), Named("LogSearch"), stage => stage.Type("Find in the log", "berth")),
            },
            new ScreenPicture { Id = "main-log-new-below", At = "StationWalk", Words = "4 new lines below ↓", Go = Ways(MuchWasSaid, FourMoreWhileThePlayerReads) },
            new ScreenPicture
            {
                Id = "main-log-collapsed", At = "StationWalk", Words = "Rosalind Qureshi-Mbeki", Go = Ways(Named("LogSize"), stage => Speak(stage, "#5", "Rosalind Qureshi-Mbeki", NilMeansNil)),
            },
            new ScreenPicture { Id = "main-reconnecting", At = "StationWalk", Words = "Reconnecting. Next try in ", Go = Ways(stage => stage.Hud.ChatInputForTests.text = "+market/buy propellant 5", LoseTheConnection) },
            new ScreenPicture
            {
                Id = "main-input-page", At = "StationWalk", Words = "Page to Margit",
                Go = Ways(stage => { stage.Hud.PrefillChatInput("page Margit Søndergaard-Achebe="); stage.Hud.ChatInputForTests.text = "Is the lot still open?"; }),
            },
        };

        private const string NilMeansNil = "NIL means nil. The next lot is on the Occator line's schedule, not on mine, and the board will say when.";

        private static void Speak(ScreenStage stage, string id, string name, string words) => stage.Tell("narrative", RecordedPortServer.Object(
            ("kind", JsonNode.FromString("say")), ("actor", RecordedPortServer.Object(("id", JsonNode.FromString(id)), ("name", JsonNode.FromString(name)))),
            ("text", JsonNode.Parse($@"[{{""text"":{JsonNode.FromString(words).ToJson()}}}]"))));

        private static void MuchWasSaid(ScreenStage stage)
        {
            stage.Hud.AppendLogLine(TacSimLogLine.Sent("+market/buy propellant 5 go"));
            foreach (string words in new[]
            {
                "Stickney, if anybody has a berth. I can pay my way.", "The Works' bid is funded until the board says otherwise. It will say so before I do.", NilMeansNil,
                "Ten tonnes of ice at ninety-seven, and not a credit more.", "Then ask at the Works. They pay on the day.", "The lift is loud again today.",
            }) Speak(stage, "#5", "Rosalind Qureshi-Mbeki", words);
        }

        /// <summary>The player has gone up in the log, and others talk on.</summary>
        private static void FourMoreWhileThePlayerReads(ScreenStage stage)
        {
            // Without an engine nothing has laid out the pane.
            var pane = stage.Hud.CommsLog.Rows.View;
            if (pane.rect.height < 1f) pane.sizeDelta = new Vector2(TacSimFrameLayout.ColumnWidth, 420f);
            stage.Hud.CommsLog.Page(-1);
            for (int i = 1; i <= 4; i++) Speak(stage, "#3", "Bob", $"That is lot {i} of four.");
        }

        private static void LoseTheConnection(ScreenStage stage)
        {
            stage.Hud.BindWsClient(stage.Server.Client);
            // Long enough that the client tries nothing before the picture is taken: a picture never asks the network.
            TacSimLogPanelTests.SetConnection(stage, MushWsConnectionState.Reconnecting, 40.0);
            stage.Hud.SetConnectionBadge(MushWsConnectionState.Reconnecting);
            stage.Hud.LayOutChat();
        }
    }
}
