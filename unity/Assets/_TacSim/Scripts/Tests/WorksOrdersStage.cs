using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>A client at Ceres with the tab of the works, for its orders, the strip, the band of the quest and the Co-op yard. The sections of other files that have no page are stand-ins.</summary>
    internal sealed class WorksOrdersStage : IDisposable
    {
        internal static readonly JsonNode NoQuest = JsonNode.Parse(@"{""schema"":1,""available"":[],""completed"":[],""active"":[]}");

        internal readonly ScreenStage Stage;
        internal TacSimHudController Hud => Stage.Hud;
        internal TacSimWorksTab Works => Hud.Works;
        internal RecordedPortServer Server => Stage.Server;
        internal TacSimWorksOrdersView List => (TacSimWorksOrdersView)Works.Host.PageOf(nameof(TacSimWorksSection.Orders));
        internal TacSimCoopYardView Yard => (TacSimCoopYardView)Works.Host.PageOf(nameof(TacSimWorksSection.CoopYard));

        internal WorksOrdersStage(Action<RecordedPortServer> before = null, string room = "exchange")
        {
            Stage = new ScreenStage(new ScreenPicture
            {
                Id = "works-orders-test", Room = room, Before = stage =>
                {
                    WorksFrames.AtCeres(stage.Server);
                    stage.Server.Frames["tacsim.quests"] = NoQuest;
                    before?.Invoke(stage.Server);
                },
            });
            Hud.BindWsClient(Server.Client);
            Stage.Pass(ScreenStage.SettleMs);
            DeskStandIn.Fill(Hud);
        }

        public void Dispose() => Stage.Dispose();

        internal WorksOrdersStage Open(TacSimWorksSection section = TacSimWorksSection.Orders)
        {
            Hud.OpenWorks(section);
            Settle();
            return this;
        }

        internal void Settle(double ms = ScreenStage.SettleMs) => Stage.Pass(ms);

        /// <summary>The orders are others now, and the server says that they changed.</summary>
        internal void Now(params JsonNode[] orders)
        {
            WorksFrames.WorksHas(Server, orders);
            Changed();
        }

        internal void Changed()
        {
            Server.Change("port.industry/orders");
            Settle();
        }

        internal void Quest(JsonNode quest)
        {
            Hud.QuestJournal.ApplyQuestsPanel(Net.MushProtocol.ParseQuestsPanel(quest));
            Works.Draw();
        }

        /// <summary>The lines to the works, the yard and the Co-op that went out.</summary>
        internal string[] Sent
        {
            get
            {
                Server.Pass(1);
                return Server.Commands.Where(line => line.StartsWith("+works") || line.StartsWith("+yard") || line.StartsWith("+coop")).ToArray();
            }
        }

        /// <summary>The row of an order as it reads, or of a good of it.</summary>
        internal string Row(int order, string good = null) => Shown(good == null ? TacSimWorksOrdersView.RowName + order : $"{TacSimWorksOrdersView.GoodName}{order}_{good}");
        internal string Shown(string key)
        {
            int at = List.List.Table.Standing.ToList().FindIndex(row => row.Key == key);
            return at < 0 ? null : List.List.Table.Shown[at];
        }

        /// <summary>The kit buttons on the screen for this act, wherever they stand.</summary>
        internal List<TacSimKitButton> ButtonsOf(string id) => KitButtons.Where(button => button.Id == id).ToList();
        internal IEnumerable<TacSimKitButton> KitButtons => Hud.Terminal.Root.GetComponentsInChildren<TacSimKitTouch>().Select(touch => touch.On).Where(button => button?.Id != null);

        /// <summary>The clock of the client goes on, and no frame is drawn. A picture counts its time in frames.</summary>
        internal static void Wait(float seconds) => typeof(UnityEngine.Time).GetProperty(nameof(UnityEngine.Time.frameCount)).GetSetMethod(true).Invoke(null, new object[] { UnityEngine.Time.frameCount + (int)Math.Ceiling(seconds / TacSim.Time.PictureFrame) });

        /// <summary>Presses the first button of an act after the moment that a player needs.</summary>
        internal void Press(string id)
        {
            Wait(0.6f);
            ButtonsOf(id).First().Button.onClick.Invoke();
        }

        /// <summary>No word of the client on a page breaks the rules for them. The server's own sentences are left out.</summary>
        internal static void KeepsTheRules(string words, params string[] ofTheServer)
        {
            foreach (string sentence in ofTheServer) words = words.Replace(sentence, string.Empty);
            Assert.IsFalse(Regex.IsMatch(words, @"\b(he|she|her|his|hers|IC|best|weapon)\b|_|\[", RegexOptions.None), words);
        }
    }
}
