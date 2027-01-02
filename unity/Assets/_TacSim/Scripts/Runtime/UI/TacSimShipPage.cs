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
    /// <summary>
    /// The page `Ship` of the dossier (board 12-3): at the left one ship of the player with its charter, its sailing plan, its berth and the way to give it up,
    /// at the right on what a mind flies it, and who is held aboard. Both columns grow. The head of the window stays with the ship that the player commands.
    /// </summary>
    internal sealed class TacSimShipPage : ITacSimDeskPage
    {
        internal const string PageName = "ShipPage", ChooserName = "ShipChooser", FootName = "ShipFoot_", GiveUp = "Give the ship up", ViewName = "ShipLeft";
        internal const float Between = 26f;
        private const float TitleLine = 26f, BesideName = 12f, LeastBehind = 200f, MostName = 260f, UnderName = 14f, UnderLine = 10f, UnderCard = 12f, CardGap = 12f, OverFoot = 9f, FootLabel = 20f, RowAir = 9f, SmallLine = 16f, Side = 8f,
            NameWide = 120f, LinkGap = 16f, BarRoom = 10f;

        private readonly TacSimHudController _hud;
        private readonly RectTransform _root, _view, _content;
        private readonly ScrollRect _scroll;
        private readonly TacSimPagePen _pen, _rows;
        private readonly TacSimKitBox _box;
        private readonly TacSimKitMenu _menu;
        private readonly TacSimCharterCard _charter, _elsewhere;
        private readonly TacSimKitFoot _foot;
        private readonly TacSimPostureCard _posture;
        private readonly TacSimHeldCard _held;
        /// <summary>The ship that the player picked, until the window closes, or null for the one that they command.</summary>
        private string _picked;
        private Vector2 _size, _menuAt;

        internal TacSimShipPage(TacSimHudController hud, Font font)
        {
            _hud = hud;
            var dossier = hud.Dossier;
            _root = TacSimKitChoices.Root(dossier.Into, PageName);
            _pen = new TacSimPagePen(_root, font);
            _box = new TacSimKitBox(_root, ChooserName, font, TurnList);
            _menu = new TacSimKitMenu(dossier.Lists, ChooserName, font, Pick);
            _menu.OnLeft += dossier.Draw;
            _view = TacSimBarParts.Box(_root, ViewName);
            _view.gameObject.AddComponent<Image>().color = TacSimBarParts.Clear;
            _view.gameObject.AddComponent<RectMask2D>();
            _content = TacSimKitChoices.Root(_view, "ShipLeftContent");
            _scroll = TacSimKitScroll.Make(_view, _content);
            _rows = new TacSimPagePen(_content, font);
            _charter = new TacSimCharterCard(_content, font, dossier.Acts);
            _elsewhere = new TacSimCharterCard(_root, font, dossier.Acts);
            _foot = new TacSimKitFoot(_root, FootName, font, dossier.Acts, _pen) { SaysWhyNot = false };
            _posture = new TacSimPostureCard(_root, font, dossier.Acts, () => hud.HullsNow, dossier.Refusals.Of, hud.AskForHulls);
            _held = new TacSimHeldCard(_root, font, dossier.Acts, () => State.Held, dossier.Refusals.Of, AskHeld);
            // The pick goes with the window, also while another page is the open one.
            dossier.OnClosed += ForgetPick;
            TacSimKitWords.Switch(_root, false);
        }

        private TacSimDossierState State => _hud.Dossier.State;
        private void AskHeld() => _hud.Dossier.Feeds?.Refresh(TacSimJobsDesk.FleetFeed, TacSimDossierState.Captives);
        private void AskCharter()
        {
            _hud.Trade?.Charter.AskCharter();
            _hud.AskForHulls();
        }

        // ---- For the tests ----------------------------------------------------------------------------------------------

        internal TacSimHeldCard Held => _held;
        internal TacSimPostureCard Posture => _posture;
        internal TacSimCharterCard Charter => _charter;
        internal TacSimKitBox Box => _box;
        internal TacSimKitMenu Menu => _menu;
        internal string Picked => _picked;
        /// <summary>What scrolls in the left column.</summary>
        internal RectTransform View => _view;
        internal void ForgetPick() => _picked = null;

        // ---- As a page --------------------------------------------------------------------------------------------------

        public string Title => "Ship";
        public string Line => null;
        public string Words => TacSimPlanView.WordsOn(_root);

        public void SetShown(bool on)
        {
            if (!on) _menu.Leave();
            TacSimKitWords.Switch(_root, on);
        }

        public void Follow()
        {
            if (_menu.Root.gameObject.activeSelf) _menu.Follow();
        }

        public bool Leaves() => _menu.IsOpen && _menu.Leave();
        /// <summary>The window asks for all of its sections.</summary>
        public void Ask() { }

        public void Reset()
        {
            Leaves();
            ForgetPick();
            TacSimKitScroll.ScrollTo(_scroll, 0f, 0f, 0f);
        }

        // ---- Which ship -------------------------------------------------------------------------------------------------

        /// <summary>The picked ship, or the one that the player commands, or the first by name.</summary>
        private JsonNode ShipOf(List<JsonNode> ships) => ships.Find(row => TacSimShipRows.IdOf(row) == _picked) ?? ships.Find(row => TacSimShipRows.IdOf(row) == State.CommandedId) ?? ships.FirstOrDefault();

        private void TurnList()
        {
            if (Leaves()) return;
            var ships = TacSimShipRows.ByName(State.Hulls.Data);
            string commanded = State.CommandedId;
            _menu.Open(_menuAt, new Rect(Vector2.zero, _size), "Your ships, by name", ships.ConvertAll(row => new TacSimKitChoice(TacSimShipRows.IdOf(row), TacSimShipRows.NameOf(row),
                string.Join(" · ", new[] { row.Str("mark", null), TacSimShipRows.IdOf(row) == commanded ? "you command it" : null }.Where(words => !string.IsNullOrEmpty(words))))), TacSimShipRows.IdOf(ShipOf(ships)));
            _hud.Dossier.Draw();
        }

        private void Pick(string ship)
        {
            if (ship == _picked) return;
            _picked = ship;
            // A first press on what belongs to one ship does not wait behind another one.
            _hud.Dossier.Acts.Disarm();
            _hud.Dossier.Acts.RowsMoved();
            TacSimKitScroll.ScrollTo(_scroll, 0f, 0f, 0f);
            _hud.Dossier.Draw();
        }

        // ---- Drawing ----------------------------------------------------------------------------------------------------

        public void Draw(Vector2 size)
        {
            _size = size;
            TacSimKitChoices.Place(_root, 0f, 0f, size.x, size.y);
            float wide = Mathf.Floor((size.x - Between) / 2f), right = wide + Between;
            var hulls = State.Hulls;
            var ships = TacSimShipRows.ByName(hulls.Data);
            var row = ShipOf(ships);
            bool isCommanded = row != null && TacSimShipRows.IdOf(row) == State.CommandedId;

            _pen.Begin();
            DrawLeft(ships, row, wide, size.y);
            _pen.End();

            float y = 0f;
            if (row == null) _posture.Hide();
            else y = _posture.Draw(row, isCommanded, right, 0f, size.x - right) + CardGap;
            _held.Draw(State.Crew.Data, State.Passed(State.Held), right, y, size.x - right, Mathf.Max(0f, size.y - y));
        }

        private void DrawLeft(List<JsonNode> ships, JsonNode row, float wide, float height)
        {
            var hulls = State.Hulls;
            float y = DrawHead(ships, row, wide);
            if (hulls.Notice != null) y += _pen.Line(hulls.Notice, TacSimKitLine.Tone.Reason, 0f, y, wide) + UnderLine;
            else if (row == null) y += _pen.Text(hulls.Frame?.Str("no_ship_text", null) is { Length: > 0 } none ? TacSimOwnTime.Said(none, hulls.Frame.Long("now_utc", 0)) : TacSimShipRows.NoShip, 0f, y, wide) + UnderLine;

            var charter = State.Charter;
            var its = charter.Data == null ? null : TacSimShipRows.CharterOf(charter.Data);
            string about = charter.Data == null ? string.Empty : TacSimShipRows.IdOf(charter.Data);
            bool isHere = row != null && its != null && about == TacSimShipRows.IdOf(row), isKnown = ships.Exists(ship => TacSimShipRows.IdOf(ship) == about);
            var walk = its != null && its.IsOpen ? WalkOf(charter) : null;
            // One of them at most, and beside the act that it can help.
            bool walksToBuy = walk != null && !its.Buy.IsOn && its.HasEnough, walksToGiveUp = walk != null && !walksToBuy && !its.Release.IsOn;
            if (its != null) Wire(its, charter);

            float foot = height;
            // The list has no ship without a charter in force. While the charter still runs, its figures and the reasons of the server stand here all the same.
            bool isElsewhere = its != null && !isKnown && hulls.Data != null, isWhole = its != null && its.IsOpen && (isHere || isElsewhere);
            string of = isElsewhere && charter.Data.Str("hull_name", null) is { Length: > 0 } name ? name : null;
            _foot.Begin();
            if (isWhole) foot = DrawFoot(its, of == null ? GiveUp : $"Give the {of} up", walksToGiveUp ? walk : null, wide, height);
            else _foot.High(0f);
            if (isElsewhere && !isWhole) foot = DrawElsewhere(its, charter, of, wide, height);
            else _elsewhere.Hide();

            // What is between the name and the foot scrolls.
            _rows.Begin();
            float at = 0f, room = Mathf.Max(0f, foot - y);
            bool isOnItsWay = charter.Data == null && charter.State != PortSectionState.NotHere && row != null;
            if (isHere || isOnItsWay) at = _charter.Draw(isHere ? its : null, charter, null, walksToBuy ? walk : null, _hud.Dossier.Refusals.Of(TacSimShipRows.BuyId), 0f, 0f, wide) + UnderCard;
            else if (!isWhole) _charter.Hide();
            if (row != null)
            {
                at = DrawRow(TacSimShipRows.PlanOf(row, hulls.Frame?.Long("now_utc", 0) ?? 0), () => _hud.OpenSailing(TacSimSailingPage.Plan), at, wide);
                at = DrawRow(TacSimShipRows.BerthOf(row, hulls.Data, State.Owed.Data), () => _hud.OpenMoney(TacSimMoneySection.Debts), at, wide);
            }
            if (isWhole && !isHere)
            {
                // It is not about the ship at the top, so it stands under the rows of that one.
                if (row != null) at += UnderCard;
                at += _charter.Draw(its, charter, of, null, _hud.Dossier.Refusals.Of(TacSimShipRows.BuyId), 0f, at, wide) + UnderCard;
            }
            _rows.End();
            TacSimPanelColumn.Stand(_view, 0f, y, wide + BarRoom, room);
            TacSimKitScroll.Fit(_scroll, wide, at, room);
        }

        private void Wire(TacSimCharterSheet its, PortSectionView charter)
        {
            foreach (var act in new[] { its.Buy, its.Release })
            {
                if (act == null) continue;
                (act.Reads, act.After) = (() => State.Charter, AskCharter);
                act.WaitForNews(charter);
            }
        }

        /// <summary>The name, with what the ship is and where behind it. With several ships the name opens the list of them.</summary>
        private float DrawHead(List<JsonNode> ships, JsonNode row, float wide)
        {
            TacSimKitWords.Switch(_box.Root, ships.Count > 1);
            if (ships.Count <= 1) Leaves();
            if (row == null) return 0f;
            string name = TacSimShipRows.NameOf(row);
            var where = TacSimShipWhere.Of(row, State.Hulls.Frame, State.Passed(State.Hulls), _hud.SpaceStage, TacSimShipWhere.IsForSale(State.Listings, row.Str("hull_id", null)));
            string behind = TacSimShipRows.Behind(row, where);
            float its, high, line;
            if (ships.Count > 1)
            {
                its = Mathf.Min(MostName, _pen.WidthOf(name, face: TacSimFace.Strong) + 60f);
                _box.Show(new TacSimKitBoxLook { Words = name, IsOpen = _menu.IsOpen });
                _box.LayOut(0f, 0f, its);
                _menuAt = new Vector2(0f, TacSimKitBox.Height + TacSimKitBox.UnderBox);
                _menu.StandAt(_menuAt, new Rect(Vector2.zero, _size));
                _pen.Says.Add(name);
                (high, line) = (TacSimKitBox.Height, (TacSimKitBox.Height - TacSimPagePen.Body) / 2f);
            }
            else
            {
                its = _pen.WidthOf(name, 20, TacSimFace.Title);
                _pen.Text(name, 0f, 0f, wide, 20, TacSimFace.Title, line: TitleLine);
                (high, line) = (TitleLine, 6f);
            }
            float left = its + BesideName;
            if (wide - left >= LeastBehind) high = Mathf.Max(high, line + _pen.Text(behind, left, line, wide - left, ink: TacSimPalette.TextSecondary));
            else high += 4f + _pen.Text(behind, 0f, high + 4f, wide, ink: TacSimPalette.TextSecondary);
            if (where.StoppedText != null) high += UnderLine + _pen.Line(where.StoppedText, TacSimKitLine.Tone.Reason, 0f, high + UnderLine, wide);
            return high + UnderName;
        }

        /// <summary>
        /// The way to the desk where a charter is bought out and handed back. Only ashore at its port, with the ship docked there: from anywhere else no walk
        /// helps. What else is in the way the reason of the server says, and this button promises nothing.
        /// </summary>
        private TacSimAct WalkOf(PortSectionView charter)
        {
            string port = charter.Data.Str("port", null);
            var ship = State.RowOf(charter.Data.Str("hull_id", null));
            if (string.IsNullOrEmpty(port) || charter.Frame?.Str("port", null) != port || ship == null || ship.Str("berth_state") != "docked" || ship.Str("port", null) != port) return null;
            var act = _hud.WalkTo(TacSimCoopYard.OfficeEntry, TacSimCoopYard.OfficeName);
            if (act == null) return null;
            var walk = act.Local;
            act.Local = () =>
            {
                _hud.Dossier.SetOpen(false);
                walk();
            };
            return act;
        }

        // ---- The foot ---------------------------------------------------------------------------------------------------

        /// <summary>The way to hand the ship back, at the lower edge and far from all else. It keeps the room for its sentence, so its button does not move at the first press.</summary>
        /// <returns>Where it begins.</returns>
        private float DrawFoot(TacSimCharterSheet its, string label, TacSimAct walk, float wide, float height)
        {
            _foot.Button(its.Release, height: TacSimKitButton.InCard);
            _foot.Button(walk, height: TacSimKitButton.InCard);
            _foot.Why(_hud.Dossier.Refusals.Of(TacSimShipRows.ReleaseId), TacSimKitLine.Tone.Refused);
            float high = _foot.High(wide), room = _foot.RoomForDeed();
            // Beside the button where it has room, and else under it.
            var last = walk == null ? _foot.ButtonOf(TacSimShipRows.ReleaseId) : null;
            float beside = last == null ? wide : last.Root.sizeDelta.x + BesideName;
            bool fits = its.Leaves != null && last != null && wide - beside >= _pen.WidthOf(its.Leaves);
            if (its.Leaves != null && !fits)
            {
                _foot.Why(its.Leaves, TacSimKitLine.Tone.Quiet);
                (high, room) = (_foot.High(wide), _foot.RoomForDeed());
            }
            float top = height - high - FootLabel - OverFoot;
            _pen.Hairline(0f, top, wide);
            _pen.Label(label, 0f, top + OverFoot);
            _foot.Lay(0f, height - high);
            if (fits) _pen.Text(its.Leaves, beside, -last.Root.anchoredPosition.y + (TacSimKitButton.InCard - TacSimPagePen.Body) / 2f, wide - beside, ink: TacSimPalette.TextSecondary);
            return top - room - OverFoot;
        }

        /// <summary>A charter that is over or cannot be read, and whose ship is in no list of the player.</summary>
        /// <param name="of">The name of its ship, or null when the server did not say it. What became of that ship nobody knows then.</param>
        private float DrawElsewhere(TacSimCharterSheet its, PortSectionView charter, string of, float wide, float height)
        {
            float high = _elsewhere.Draw(its, charter, of, null, null, 0f, 0f, wide);
            _elsewhere.Draw(its, charter, of, null, null, 0f, height - high, wide);
            return height - high - OverFoot;
        }

        // ---- The two rows -----------------------------------------------------------------------------------------------

        /// <returns>Where the next one begins.</returns>
        private float DrawRow(TacSimShipRow its, Action open, float y, float wide)
        {
            float top = y + RowAir, right = wide - Side;
            if (its.Link != null) right -= _rows.Link(its.Link, right, top, open) + LinkGap;
            if (its.Right != null) right -= _rows.Text(its.Right, 0f, top, 0f, ink: its.IsBad ? TacSimPalette.Red : TacSimPalette.Text, rightEnd: right, joins: its.Name) + LinkGap;
            float left = Side + NameWide, room = Mathf.Max(0f, right - left);
            _rows.Text(its.Name, Side, top, NameWide, ink: TacSimPalette.TextMuted, says: false);
            float high = _rows.Text(its.Words, left, top, room, ink: its.IsBad && its.Right == null ? TacSimPalette.Red : TacSimPalette.Text, joins: its.Right == null ? its.Name : null);
            if (its.Second != null) high += _rows.Text(its.Second, left, top + high, room, 12, ink: TacSimPalette.TextMuted, line: SmallLine);
            if (its.Why != null) high += 4f + _rows.Line(its.Why, TacSimKitLine.Tone.Reason, left, top + high + 4f, wide - Side - left);
            _rows.Hairline(0f, top + high + RowAir, wide);
            return top + high + RowAir + 1f;
        }
    }
}
