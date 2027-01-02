using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Core;
using TacSim.UI;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>The client beside the recorded server with the tab Prices &amp; listings open, in the smallest window.</summary>
    /// <remarks>What the server is told at the start comes before the client signs in, and `then` comes after that and before the tab opens.</remarks>
    internal sealed class PricesStage : IDisposable
    {
        internal readonly ScreenStage Stage;

        internal PricesStage(TacSimPricesSection section, Action<ScreenStage> before = null, string room = "exchange", Action<RecordedPortServer> then = null)
        {
            Stage = new ScreenStage(new ScreenPicture { Id = "prices-stage", Room = room, Before = before ?? (stage => PricesFrames.AtCeres(stage.Server)) });
            Stage.Hud.BindWsClient(Stage.Server.Client);
            Stage.Pass(ScreenStage.SettleMs);
            Size(1600f, 900f);
            Stage.Hud.PutPricePages();
            Stage.Server.Asked.Clear();
            then?.Invoke(Stage.Server);
            Open(section);
            Stage.Server.Commands.Clear();
        }

        public void Dispose() => Stage.Dispose();

        internal TacSimHudController Hud => Stage.Hud;
        internal RecordedPortServer Server => Stage.Server;
        internal TacSimPricesView Prices => Hud.PricePage<TacSimPricesView>();
        internal TacSimYoursView Yours => Hud.PricePage<TacSimYoursView>();
        internal TacSimLotsView Lots => Hud.PricePage<TacSimLotsView>();
        internal TacSimOfferView Offer => Hud.PricePage<TacSimOfferView>();
        internal string Words => Hud.Prices.Host.Words.Replace("\u00a0", " ");

        internal void Size(float width, float height)
        {
            ((RectTransform)Hud.Terminal.Root.transform.parent).sizeDelta = new Vector2(width, height);
            Hud.Terminal.LayOut(new Vector2(width, height));
        }

        internal void Open(TacSimPricesSection section, string good = null, string lot = null)
        {
            Hud.OpenPrices(section, good, lot);
            Settle();
        }

        internal void Settle() => Stage.Pass(ScreenStage.SettleMs);

        /// <summary>The server has another answer now, and says so.</summary>
        internal void Now(Action<RecordedPortServer> change, params string[] sections)
        {
            change(Server);
            Server.Change(sections.Select(section => $"port.finance/{section}").ToArray());
            Settle();
        }

        internal List<TacSimKitButton> Buttons => Hud.Terminal.Root.GetComponentsInChildren<TacSimKitTouch>().Select(touch => touch.On).Where(button => button?.Id != null).Distinct().ToList();
        internal TacSimKitButton ButtonOf(string id) => Buttons.FirstOrDefault(button => button.Id == id);

        /// <summary>Presses the button of an act after the moment that a player needs, and gives what goes out.</summary>
        internal string[] Press(string id)
        {
            WorksOrdersStage.Wait(TacSimKitDesk.HoldSeconds + 0.1f);
            Server.Commands.Clear();
            (ButtonOf(id) ?? throw new InvalidOperationException($"no button for {id} among {string.Join(", ", Buttons.Select(button => button.Id))}")).Button.onClick.Invoke();
            Stage.Pass(300d);
            return Server.Commands.ToArray();
        }

        /// <summary>The questions for the feeds of this tab, each with the sections and the good.</summary>
        internal string[] Asked => Server.Asked.Where(ask => ask.StartsWith("port.finance") || ask.StartsWith("port.fleet")).SelectMany(ask =>
        {
            var of = JsonNode.Parse(ask.Substring(ask.IndexOf('{')));
            return of["sections"].AsArray().Select(section => $"{section.AsString()}{(of.ContainsKey("good") ? $" of {of.Str("good")}" : string.Empty)}");
        }).OrderBy(words => words, StringComparer.Ordinal).ToArray();

        internal static Rect On(Component page, Transform part) => TacSimOnPage.On((RectTransform)page.transform, part);
    }
}
