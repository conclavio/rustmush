using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>A picture of the pages `Ship` and `Space fit` as a whole client that can be played on, beside the recorded server.</summary>
    internal sealed class DossierShipRig : IDisposable
    {
        internal static readonly string[] Ships = { "coop-charter", "charter-desk", "charter-enough", "charter-walk", "charter-ended", "charter-not-in-force", "sheet-ship", "trade-posture", "trade-captives", "ship-none", "ship-stopped", "ship-berth-owed" };
        internal static readonly string[] Fits = { "sheet-space-fit", "space-fit-port", "space-fit-work", "space-fit-untold" };

        /// <summary>Those whose last way is a press on the page.</summary>
        private static readonly string[] Pressed = { "coop-charter", "charter-desk", "charter-enough", "sheet-ship", "trade-captives" };

        internal readonly List<string> Sent = new List<string>();

        /// <param name="plays">With the last press of the picture, such as the first one of an act.</param>
        internal DossierShipRig(string id, Action<ScreenStage> more = null, bool plays = false)
        {
            var picture = ScreenPictures.All.Single(one => one.Id == id);
            Stage = new ScreenStage(new ScreenPicture { Id = id, Room = picture.Room, At = picture.At, Words = picture.Words, Before = stage => { picture.Before(stage); more?.Invoke(stage); } });
            Stage.Hud.BindWsClient(Stage.Server.Client);
            Stage.Pass(ScreenStage.SettleMs);
            foreach (var go in picture.Go.Take(picture.Go.Length - (!plays && Pressed.Contains(id) ? 1 : 0)))
            {
                go(Stage);
                Settle();
            }
            Stage.Game.OnCommandDispatched += Sent.Add;
        }

        internal ScreenStage Stage { get; }
        internal TacSimHudController Hud => Stage.Hud;
        internal TacSimDossier Window => Hud.Dossier;
        internal TacSimShipPage Page => Hud.ShipPage;
        internal string Words => Window.Page == TacSimDossierPage.Ship ? Page.Words : Hud.SpaceFitPage.Words;
        internal JsonNode Fleet => Stage.Server.Frames["port.fleet"];
        internal JsonNode Coop => Stage.Server.Frames["port.finance"]["coop"];
        internal JsonNode Row => Fleet["hulls"]["rows"][0];

        internal static void Set(JsonNode on, string more) => ScreenPictures.Puts(on, more);

        internal void Settle()
        {
            Stage.Pass(ScreenStage.SettleMs);
            ((RectTransform)Window.Frame.Root.transform.parent).sizeDelta = new Vector2(1600f, 900f);
            typeof(TacSimHudController).GetMethod("LateUpdate", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(Hud, null);
        }

        /// <summary>The server tells of a change, and the client asks and draws.</summary>
        internal void Changes(params string[] sections)
        {
            Stage.Server.Change(sections);
            Settle();
        }

        internal TacSimKitButton ButtonOf(string id) => Window.ButtonOf(id);

        internal (string Says, bool IsOn) Reads(string id) => ButtonOf(id) is { } button ? (button.Says, button.Button.interactable) : (null, false);

        /// <returns>What went out at this press.</returns>
        internal string[] Press(string id)
        {
            ScreenStage.AMoment();
            Sent.Clear();
            var button = ButtonOf(id);
            Assert.IsNotNull(button, $"no button for {id}");
            if (button.Button.interactable) button.Button.onClick.Invoke();
            return Sent.ToArray();
        }

        /// <summary>The first press of an act sends nothing and says this, and the second one sends this line once.</summary>
        internal void GoesAtTheSecondPress(string id, string deed, string line, string asks)
        {
            CollectionAssert.IsEmpty(Press(id), "the first press sends nothing");
            StringAssert.Contains($"Press again to send: {deed}", Words);
            StringAssert.StartsWith(asks, ButtonOf(id).Says);
            CollectionAssert.AreEqual(new[] { line }, Press(id));
            Assert.AreEqual(TacSimKitState.Sent, ButtonOf(id).State);
            CollectionAssert.IsEmpty(Press(id), "once");
        }

        public void Dispose() => Stage.Dispose();
    }
}
