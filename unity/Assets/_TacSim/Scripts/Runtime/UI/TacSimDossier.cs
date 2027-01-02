using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Core;
using TacSim.Net;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>The pages of the dossier, in the order of its tabs.</summary>
    internal enum TacSimDossierPage { Pilot, Ship, SpaceFit, Rigs, Sheet }

    /// <summary>
    /// The dossier of the player's own character (boards 12-1 to 12-5): the look and the papers, the ship, what it is fitted with, the rigs, and the sheet.
    /// It is the frame around five pages, which put themselves in, each from a file of its own: the head with the ship that the player commands, the tabs,
    /// the way out of character, and one desk for every act. It says nothing of anybody else but what the rows of the server have.
    /// </summary>
    internal sealed class TacSimDossier
    {
        /// <summary>The name in the scene, by which the stack, the room and the panel bar find it.</summary>
        internal const string Name = "CharacterShipSheetModal";
        internal const string OutId = "self:ooc", InId = "self:ic", SaveLookId = "look:save", RemoveLookId = "look:remove";
        private const string OutLine = "+ooc", InLine = "+ic";
        /// <summary>The names of the two words at the right of the tabs, and of what the pages stand in.</summary>
        internal const string WayName = "Way", RefreshName = "Refresh", PageName = "DossierPage", ListsName = "DossierLists";
        /// <summary>The air under a page, as in the trade window, and under a line over it.</summary>
        private const float Foot = TacSimTerminal.Foot, UnderLine = 12f;

        internal static readonly TacSimDossierPage[] Pages = (TacSimDossierPage[])Enum.GetValues(typeof(TacSimDossierPage));

        private readonly TacSimHudController _hud;
        // These two have the names by which `ScreenStateExporter` and `tacsim-shot` read a window.
        private readonly GameObject _modalRoot;
        private readonly Text _titleText;
        private readonly TacSimPagePen _pen;
        private readonly Dictionary<TacSimDossierPage, ITacSimDeskPage> _pages = new Dictionary<TacSimDossierPage, ITacSimDeskPage>();
        private string _room;
        /// <summary>The page that the player left open, which is not the one on which a fight opened the window.</summary>
        private TacSimDossierPage _own;
        private bool _isDrawing;
        private float _drawAt;

        internal TacSimDossier(TacSimHudController hud, Transform into, Font font)
        {
            _hud = hud;
            Frame = new TacSimWindowFrame(into, Name, font, () => SetOpen(false), () => hud.OpenMoney());
            (_modalRoot, _titleText) = (Frame.Root, Frame.TitleText);
            Frame.PutTabs(Pages.Select(page => (page.ToString(), NameOf(page))), id => Turn((TacSimDossierPage)Enum.Parse(typeof(TacSimDossierPage), id)));
            Frame.PutRight(new[] { WayName, RefreshName }, Press);
            var body = TacSimKitChoices.Root((RectTransform)Frame.Root.transform, "DossierBody");
            Frame.Seat(body);
            _pen = new TacSimPagePen(body, font);
            Into = TacSimKitChoices.Root(body, PageName);
            // Last, so that a list that opens lies over everything else.
            Lists = TacSimKitChoices.Root(body, ListsName);
            State = new TacSimDossierState(hud);
            Acts = new TacSimKitDesk(Send, () => hud.WhyNothingGoes, () => IsSeen);
            Refusals = new TacSimActRefusals(Acts.IsOut, Draw);
            Acts.OnChanged += Draw;
            Frame.OnSized += Draw;
        }

        internal TacSimWindowFrame Frame { get; }
        /// <summary>The desk of every act in the window. An act says itself which section it waits for (<see cref="TacSimAct.Reads"/>).</summary>
        internal TacSimKitDesk Acts { get; }
        internal TacSimActRefusals Refusals { get; }
        internal TacSimDossierState State { get; }
        /// <summary>The store of the connection, or null without one.</summary>
        internal PortFeedStore Feeds { get; private set; }
        /// <summary>What a page stands in, from its upper left corner.</summary>
        internal RectTransform Into { get; }
        /// <summary>Over everything in the body and as large as a page, for a list that opens from a box of one.</summary>
        internal RectTransform Lists { get; }
        /// <summary>The size of the page at the last draw.</summary>
        internal Vector2 Size { get; private set; }
        internal TacSimDossierPage Page { get; private set; }
        internal ITacSimDeskPage PageOf(TacSimDossierPage page) => _pages.TryGetValue(page, out var one) ? one : null;
        private ITacSimDeskPage Here => PageOf(Page);

        /// <summary>It is open, also while another window lies over it. Then it asks for what it shows.</summary>
        internal bool IsOpen => Frame.IsOpen;
        /// <summary>It is open and not under another window.</summary>
        internal bool IsSeen => Frame.IsSeen;
        /// <summary>This page is the open one of the open window.</summary>
        internal bool Shows(TacSimDossierPage page) => IsOpen && Page == page;

        /// <summary>It went off the screen: what belongs to one look at it goes, also on a page that is not the open one.</summary>
        internal event Action OnClosed;

        internal static string NameOf(TacSimDossierPage page) => page switch
        {
            TacSimDossierPage.Pilot => "Pilot and look",
            TacSimDossierPage.SpaceFit => "Space fit",
            _ => page.ToString(),
        };

        internal void Put(TacSimDossierPage at, ITacSimDeskPage page)
        {
            _pages[at] = page;
            page.SetShown(Shows(at));
        }

        // ---- As a window ----------------------------------------------------------------------------------------------------------

        internal void ToggleOpen() => SetOpen(!IsOpen);

        /// <param name="page">Null: the page that was open last, and in a fight and on the ground the rigs.</param>
        internal void Open(TacSimDossierPage? page = null)
        {
            if (page is { } asked) Turn(asked);
            else if (!IsOpen) Turn(_hud.Stage == TacSimActiveStage.SimulatorArena || _hud.Stage == TacSimActiveStage.PlanetarySurface ? TacSimDossierPage.Rigs : _own, byPlayer: false);
            if (IsOpen)
            {
                Frame.SetOpen(true);
                Draw();
                return;
            }
            Frame.LayOut(_hud.ScreenSize);
            Frame.SetOpen(true);
            _hud.Look.SetOpen(true);
            Here?.SetShown(true);
            Came();
            Draw();
        }

        internal void SetOpen(bool open)
        {
            if (open)
            {
                Open();
                return;
            }
            if (!IsOpen) return;
            Here?.Leaves();
            Acts.Disarm();
            Frame.SetOpen(false);
            Here?.SetShown(false);
            _hud.Look.SetOpen(false);
            OnClosed?.Invoke();
        }

        /// <summary>Turns to a page. A first press of the last one does not wait behind it.</summary>
        private void Turn(TacSimDossierPage page, bool byPlayer = true)
        {
            if (byPlayer) _own = page;
            if (page == Page) return;
            Here?.Leaves();
            TacSimSecondPress.DropWaiting();
            Here?.SetShown(false);
            Page = page;
            // A press that turned can have come from a button, and another one can lie under the mouse now.
            Acts.RowsMoved();
            if (!IsOpen) return;
            Here?.SetShown(true);
            Came();
            Draw();
        }

        /// <summary>The page came onto the screen. The sections are asked for by <see cref="FollowFeeds"/>, and the sheet is none.</summary>
        private void Came()
        {
            if (Page == TacSimDossierPage.Sheet) State.AskSheet();
        }

        /// <summary>Closes the list that lies open on the page, for Esc.</summary>
        /// <returns>False when none did.</returns>
        internal bool Leaves() => Here?.Leaves() ?? false;

        /// <summary>Another character plays. Nothing of the last one stays.</summary>
        internal void Reset()
        {
            SetOpen(false);
            (Page, _own, _room) = (TacSimDossierPage.Pilot, TacSimDossierPage.Pilot, null);
            Acts.Forget();
            Refusals.Forget();
            State.Reset();
            foreach (var page in _pages.Values) page.Reset();
        }

        // ---- What it sends and hears ------------------------------------------------------------------------------------------------

        private void Send(string line)
        {
            Refusals.Went(Acts.Pressing, line);
            _hud.SendCommand(line);
        }

        /// <summary>A line of the client went to the server, from wherever.</summary>
        internal void Sent(string line) => Refusals.Sent(line);

        /// <summary>A line of the server. An act that it refuses can be pressed again at once.</summary>
        internal void Hear(in TacSimLogLine line)
        {
            if (!(Refusals.Hear(line) is { } id)) return;
            if (id == SaveLookId || id == RemoveLookId) _hud.Look.Refused();
            Acts.WasRead(id);
        }

        /// <summary>The player came to another room. What can be done goes by that, and no hint says it.</summary>
        internal void ApplyRoom(string room)
        {
            if (room == _room) return;
            _room = room;
            Acts.WasRead(OutId);
            Acts.WasRead(InId);
            if (IsOpen) Draw();
        }

        private void Press(string word)
        {
            if (word == RefreshName) Ask();
            else if (Way is { } way) Acts.Press(way.Act);
        }

        /// <summary>Asks the server again for what the open page shows: `Refresh`.</summary>
        internal void Ask()
        {
            if (_hud.WhyNothingGoes != null) return;
            _hud.AskForTrade();
            State.Ask(Page);
            Here?.Ask();
            Draw();
        }

        // ---- In each frame ----------------------------------------------------------------------------------------------------------

        /// <summary>It asks for nothing while it is closed.</summary>
        internal void FollowFeeds(PortFeedStore feeds)
        {
            Feeds = feeds;
            State.Follow(feeds, IsOpen ? Page : (TacSimDossierPage?)null);
        }

        /// <summary>The feeds brought something.</summary>
        internal void Read()
        {
            State.Read();
            Draw();
        }

        internal void Follow()
        {
            // What went out can stay without an answer after the window closed.
            _hud.Look.Tick(Time.unscaledTime);
            if (!IsOpen) return;
            Frame.LayOut(_hud.ScreenSize);
            Acts.TickInFrame();
            Here?.Follow();
            // The times that are left go on by themselves.
            if (Time.unscaledTime >= _drawAt) Draw();
        }

        // ---- The way out of character -------------------------------------------------------------------------------------------------

        /// <summary>The one way that there is now, with why it is shut, or null while nobody knows the room.</summary>
        internal (TacSimAct Act, string Reason)? Way => WayOf(_hud.RoomHere, _hud.Stage);

        /// <summary>By the room alone. The server has checks of its own, and its line is shown.</summary>
        internal static (TacSimAct Act, string Reason)? WayOf(MushRoomView room, TacSimActiveStage stage)
        {
            if (room == null) return null;
            string pack = room.Atlas?.Pack ?? string.Empty;
            bool inPod = room.TacSim?.SimInPod == true;
            if (pack == OutOfCharacter || TacSimGameCoordinator.IsLimboStartRoom(room)) return Of(InId, "Return to character", InLine, inPod ? "leave the pod first" : null);
            bool isPort = pack.Length > 0 && room.TacSim?.Mode != "interior" && !inPod && stage != TacSimActiveStage.PlanetarySurface && stage != TacSimActiveStage.SimulatorArena;
            return Of(OutId, "Step out of character", OutLine, isPort ? null : "from a port only");

            (TacSimAct, string)? Of(string id, string label, string line, string reason) => (new TacSimAct { Id = id, Label = label, Command = reason == null ? line : null, Reason = reason, GoesOnce = true }, reason);
        }

        /// <summary>The pack of the rooms that are out of character.</summary>
        private const string OutOfCharacter = "neighborhood.ooc_area";

        // ---- Drawing ------------------------------------------------------------------------------------------------------------------

        /// <summary>The ship that the player commands, with what is in it, or null for none and while nobody told. It stays the same while a page shows another one.</summary>
        private (string Name, string Line)? HeadShip()
        {
            string ship = State.CommandedId;
            if (ship.Length == 0) return null;
            var trade = _hud.Trade;
            bool isOfIt = trade != null && trade.ShipHullId == ship;
            string name = State.Commanded?.Str("hull_name", null) ?? (isOfIt && trade.ShipHullName.Length > 0 ? trade.ShipHullName : "Your ship");
            string unknown = TacSimFeedWords.Unknown;
            return (name, isOfIt ? string.Join(TacSimTerminalWords.Between, TacSimTerminalWords.PartsOf(trade).Select(part => part.Words)) : $"hold {unknown} · tank {unknown} · stores {unknown}");
        }

        internal void Draw()
        {
            if (Into == null)
            {
                // The HUD is gone, and the look is not.
                Acts.OnChanged -= Draw;
                return;
            }
            if (_isDrawing || !IsOpen) return;
            _isDrawing = true;
            try
            {
                DrawAll();
            }
            finally
            {
                _isDrawing = false;
            }
        }

        private void DrawAll()
        {
            _drawAt = Time.unscaledTime + 1f;
            string off = _hud.WhyNothingGoes, name = _hud.OwnName;
            var minor = _hud.Trade?.KnownCreditsMinor;
            Frame.Show("Dossier", string.IsNullOrEmpty(name) ? "Your character" : name, minor is { } credits ? TacSimKitWords.Credits(credits) : TacSimFeedWords.Unknown, minor != null, Page.ToString(), HeadShip());
            var way = Way;
            Frame.ShowRight(WayName, way?.Act.Label, way?.Reason, way is { } open && (off != null || Acts.IsOut(open.Act)));
            Frame.ShowRight(RefreshName, "Refresh", isOff: off != null);

            float width = Frame.BodyWidth, height = Mathf.Max(0f, Frame.BodyHeight - Foot), y = 0f;
            _pen.Begin();
            if (off != null) y += _pen.Line(off, TacSimKitLine.Tone.Reason, 0f, y, width) + UnderLine;
            if ((Refusals.Of(OutId) ?? Refusals.Of(InId)) is { } refused) y += _pen.Line(refused, TacSimKitLine.Tone.Refused, 0f, y, width) + UnderLine;
            _pen.End();
            Size = new Vector2(width, Mathf.Max(0f, height - y));
            TacSimPanelColumn.Stand(Into, 0f, y, Size.x, Size.y);
            TacSimPanelColumn.Stand(Lists, 0f, y, Size.x, Size.y);
            Here?.Draw(Size);
        }

        // ---- For the tests --------------------------------------------------------------------------------------------------------------

        /// <summary>All that the player reads in the window, a line each.</summary>
        internal string Words => IsOpen ? TacSimPlanView.WordsOn(Frame.Root.transform) : string.Empty;

        /// <summary>The button on the screen whose act has this id, or null.</summary>
        internal TacSimKitButton ButtonOf(string id) => Frame.Root.GetComponentsInChildren<TacSimKitTouch>(true).Where(one => one.gameObject.activeInHierarchy).Select(one => one.On).FirstOrDefault(one => one?.Id == id);
    }
}
