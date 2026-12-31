using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>A step of the tracked quest that is done in a room.</summary>
    internal readonly struct DeckStep : IEquatable<DeckStep>
    {
        /// <summary>From 1, as in the tracker and on the page of the quest.</summary>
        internal readonly int Number;
        internal readonly string Room;
        /// <summary>It is met, and only has to be recorded.</summary>
        internal readonly bool IsReady;

        internal DeckStep(int number, string room, bool isReady) => (Number, Room, IsReady) = (number, room ?? string.Empty, isReady);

        public bool Equals(DeckStep other) => Number == other.Number && IsReady == other.IsReady && Room == other.Room;
        public override bool Equals(object other) => other is DeckStep step && Equals(step);
        public override int GetHashCode() => (Number, Room, IsReady).GetHashCode();
    }

    /// <summary>
    /// The map of the deck where the player walks: the rooms of a port, or the compartments of a ship. The room of the player has a box
    /// and says "You", and the room of the quest is amber and has the diamond, or the numbers of the steps that are done there. A press on a room asks for the way there. It draws anew
    /// only when something in it has changed.
    /// </summary>
    internal sealed class TacSimDeckMap
    {
        internal const string PanelName = "DeckMap";
        internal const string RoomPrefix = "DeckRoom_";
        internal const string Docking = "Docking", Wreck = "Wreck";

        private const float Side = 14f, HeadTop = 11f, HeadHeight = 16f, PictureTop = 35f;
        private const int NameSize = 12, MarkSize = 11;
        private const float Diamond = 10f;

        private sealed class Room
        {
            internal string Id;
            internal Button Button;
            internal Text Name, You, Note, More;
            internal readonly List<TacSimStepBadge> Badges = new List<TacSimStepBadge>();
            internal Image Quest;
        }

        private Font _font;
        private RectTransform _root;
        private Text _title, _north, _elsewhere, _probe;
        private Image _elsewhereMark;
        private RectTransform _pane;
        private TacSimDeckLines _lines;
        private readonly List<Room> _rooms = new List<Room>();
        private readonly List<(Text Arrow, Image Quest)> _stairs = new List<(Text, Image)>();

        private AtlasNeighborhoodPack _pack;
        private ShipUnitTemplate _hull;
        private int? _deck;
        /// <summary>A room for the staff, which is on the map only while the player is in it.</summary>
        private string _shutRoom;
        private bool _onShip;
        private string _here = string.Empty;
        private string _quest = string.Empty;
        private readonly List<DeckStep> _steps = new List<DeckStep>();
        private string _class = string.Empty;
        private int _rigs;
        private string _trouble = string.Empty;
        private bool _pressable = true;
        private float _scale;
        private AtlasFloorPlan _plan = new AtlasFloorPlan();
        private DeckPicture _picture = new DeckPicture();

        /// <summary>The player asks for the way to a room of the port, by its entry in the pack.</summary>
        internal event Action<string> OnRoomPressed;
        /// <summary>The same for a compartment of the ship.</summary>
        internal event Action<string> OnCompartmentPressed;

        internal bool IsShown => _root != null && _root.gameObject.activeSelf;
        internal string Title => _title.text;
        /// <summary>What stands at the right of the head: where north or the bow is, or that the ship docks or is a wreck.</summary>
        internal string Head => _north.text;
        /// <summary>The room of the quest when it is on another deck.</summary>
        internal string Elsewhere => _elsewhere.gameObject.activeSelf ? _elsewhere.text : string.Empty;
        internal string Here => _here;
        internal string QuestRoom => _quest;
        internal IReadOnlyList<DeckStep> Steps => _steps;
        internal DeckPicture Picture => _picture;

        internal void Build(Transform hud, Font font)
        {
            _font = font;
            _rooms.Clear();
            _stairs.Clear();
            _root = TacSimBarParts.Box(hud, PanelName);
            TacSimKitWords.Stand(_root, TacSimFrameLayout.SideMargin, TacSimFrameLayout.MapTop, TacSimFrameLayout.ColumnWidth, TacSimFrameLayout.MapHeight);
            TacSimUiTheme.ApplyPanelChrome(_root.gameObject.AddComponent<Image>(), TacSimPalette.PanelFill);
            _title = Word(_root, MarkSize, TacSimFace.Label, TacSimPalette.TextMuted, TextAnchor.MiddleLeft);
            _north = Word(_root, MarkSize, TacSimFace.Label, TacSimPalette.TextMuted, TextAnchor.MiddleRight);
            _elsewhere = Word(_root, NameSize, TacSimFace.Place, TacSimPalette.Amber, TextAnchor.MiddleLeft);
            _elsewhereMark = Mark(_root);
            _probe = Word(_root, NameSize, TacSimFace.Title, TacSimBarParts.Clear, TextAnchor.UpperLeft);
            _pane = TacSimBarParts.Box(_root, "DeckPicture");
            TacSimKitWords.Stand(_pane, Side, PictureTop, TacSimDeckLayout.Width, TacSimDeckLayout.Height);
            _lines = TacSimDeckLines.Make(_pane);
            TacSimKitWords.Stand((RectTransform)_lines.transform, 0f, 0f, TacSimDeckLayout.Width, TacSimDeckLayout.Height);
            LayOut();
        }

        private Text Word(Transform parent, int size, TacSimFace face, Color color, TextAnchor align)
        {
            var text = TacSimBarParts.Word(parent, _font, string.Empty, size, FontStyle.Normal, align, color);
            TacSimFonts.Wear(text, face);
            return text;
        }

        private static Image Mark(Transform parent)
        {
            var mark = TacSimBarParts.Box(parent, "QuestMark").gameObject.AddComponent<Image>();
            mark.sprite = TacSimBarParts.Of(TacSimBarParts.Shape.Diamond);
            mark.color = TacSimPalette.Amber;
            mark.raycastTarget = false;
            return mark;
        }

        internal void SetShown(bool shown)
        {
            if (_root != null && _root.gameObject.activeSelf != shown) _root.gameObject.SetActive(shown);
        }

        // ---- What is on it -------------------------------------------------------------------------------------

        /// <summary>The deck of a port with this room. Without a pack, or with a room that it has not, the map is empty.</summary>
        internal void ShowStation(AtlasNeighborhoodPack pack, string room)
        {
            AtlasRoomDef at = null;
            if (pack != null && !string.IsNullOrEmpty(room)) pack.Rooms.TryGetValue(room, out at);
            string shut = at != null && at.Restricted ? at.EntryId : null;
            bool isOther = _onShip || _pack != pack || _deck != at?.FloorIndex || _shutRoom != shut;
            if (!isOther && _here == (at?.EntryId ?? string.Empty)) return;
            _onShip = false;
            _pack = pack;
            _hull = null;
            _deck = at?.FloorIndex;
            _shutRoom = shut;
            _here = at?.EntryId ?? string.Empty;
            _trouble = string.Empty;
            _rigs = 0;
            if (isOther) LayOut();
            else Draw();
        }

        /// <param name="rigs">How many are in the bay, and 0 when nobody has said.</param>
        /// <param name="trouble"><see cref="Docking"/>, <see cref="Wreck"/> or nothing.</param>
        internal void ShowShip(ShipUnitTemplate hull, string compartment, string classWord, int rigs, string trouble)
        {
            string here = compartment ?? string.Empty, kind = classWord ?? string.Empty, state = trouble ?? string.Empty;
            bool isOther = !_onShip || _hull != hull;
            if (!isOther && _here == here && _class == kind && _rigs == rigs && _trouble == state) return;
            _onShip = true;
            _pack = null;
            _hull = hull;
            _here = here;
            _class = kind;
            _rigs = rigs;
            _trouble = state;
            if (isOther) LayOut();
            else Draw();
        }

        /// <summary>The room or the compartment where the quest goes on, or nothing. A room on another deck stands in the head, and at the stair there.</summary>
        internal void SetQuest(string room)
        {
            if (_quest == (room ?? string.Empty)) return;
            _quest = room ?? string.Empty;
            Draw();
        }

        /// <summary>The steps of the tracked quest that are done in rooms. A room with one that is open has its number in place of the diamond. It may be told in each frame.</summary>
        internal void SetSteps(IReadOnlyList<DeckStep> steps)
        {
            int count = steps?.Count ?? 0;
            bool same = count == _steps.Count;
            for (int i = 0; same && i < count; i++) same = _steps[i].Equals(steps[i]);
            if (same) return;
            _steps.Clear();
            for (int i = 0; i < count; i++) _steps.Add(steps[i]);
            Draw();
        }

        /// <summary>Whether a press can go anywhere. Without a connection it cannot, and the rooms show nothing under the mouse then.</summary>
        internal void SetPressable(bool on)
        {
            if (_pressable == on) return;
            _pressable = on;
            Draw();
        }

        /// <summary>Another character plays, and where they are nobody has said yet.</summary>
        internal void Forget()
        {
            _quest = _class = string.Empty;
            _steps.Clear();
            _onShip = false;
            _pack = null;
            _hull = null;
            _deck = null;
            _shutRoom = null;
            _here = _trouble = string.Empty;
            _rigs = 0;
            LayOut();
        }

        /// <summary>In each frame: the lines and the letters are whole pixels, so another scale of the interface has a picture of its own.</summary>
        internal void Follow()
        {
            if (_root != null && ScaleNow != _scale) LayOut();
        }

        private float ScaleNow => _lines.GetComponent<Image>().canvas is { } canvas && canvas != null ? canvas.scaleFactor : 1f;

        // ---- Drawing -------------------------------------------------------------------------------------------

        private void LayOut()
        {
            if (_root == null) return;
            _scale = ScaleNow;
            _plan = AtlasFloorPlan.Of(_deck.HasValue ? _pack : null, _deck ?? 0, _shutRoom);
            _picture = _onShip ? TacSimDeckLayout.LayHull(_hull, WidthOf) : TacSimDeckLayout.Lay(_plan, WidthOf);
            Draw();
        }

        /// <summary>In the bold letters of the room of the player, which are wider, so that no name moves or breaks when the player walks in.</summary>
        private float WidthOf(string words)
        {
            _probe.text = words;
            float width = Mathf.Ceil(_probe.preferredWidth);
            _probe.text = string.Empty;
            return width;
        }

        private void Draw()
        {
            if (_root == null) return;
            string questHere = _trouble == Docking ? string.Empty : _quest;
            AtlasRoomDef away = null;
            if (!_onShip && _deck.HasValue && _pack.Rooms.TryGetValue(questHere, out var wanted) && wanted.FloorIndex != _deck) away = wanted;
            var stair = away == null ? null : AtlasFloorPlan.StairTo(_pack, _here, away.EntryId);
            DrawHead(away);
            _lines.Show(_picture, _here, questHere, _steps.Where(step => !step.IsReady).Select(step => step.Room));

            while (_rooms.Count < _picture.Cells.Count) _rooms.Add(MakeRoom());
            for (int i = 0; i < _rooms.Count; i++)
            {
                bool used = i < _picture.Cells.Count;
                _rooms[i].Button.gameObject.SetActive(used);
                if (used) Draw(_rooms[i], _picture.Cells[i], questHere);
            }

            while (_stairs.Count < _picture.Stairs.Count) _stairs.Add((Word(_pane, MarkSize, TacSimFace.Title, TacSimPalette.TextMuted, TextAnchor.MiddleLeft), Mark(_pane)));
            for (int i = 0; i < _stairs.Count; i++)
            {
                var (arrow, mark) = _stairs[i];
                bool used = i < _picture.Stairs.Count;
                arrow.gameObject.SetActive(used);
                mark.gameObject.SetActive(used && stair is { } way && _picture.Stairs[i].Room == way.Room && _picture.Stairs[i].Leads == way.Leads);
                if (!used) continue;
                var at = _picture.Stairs[i].At + new Vector2(TacSimDeckLayout.StairWidth + 3f, 0f);
                arrow.text = _picture.Stairs[i].Up ? "↑" : "↓";
                TacSimKitWords.Stand(arrow.rectTransform, at.x, at.y - 2f, 9f, 14f);
                TacSimKitWords.Stand(mark.rectTransform, at.x + 10f, at.y, Diamond, Diamond);
            }
        }

        private void DrawHead(AtlasRoomDef away)
        {
            _title.text = (_onShip ? _class.Length > 0 ? $"Hull deckplan · {_class}" : "Hull deckplan" : _plan.Title).ToUpperInvariant();
            _north.text = (_trouble.Length > 0 ? _trouble : _onShip ? "Fore ↑" : _plan.Rooms.Count > 0 ? "N ↑" : string.Empty).ToUpperInvariant();
            _north.color = _trouble == Wreck ? TacSimPalette.Red : _trouble.Length > 0 ? TacSimPalette.Text : TacSimPalette.TextMuted;
            const float whole = TacSimDeckLayout.Width;
            float title = Mathf.Ceil(_title.preferredWidth), north = Mathf.Ceil(_north.preferredWidth);
            TacSimKitWords.Stand(_title.rectTransform, Side, HeadTop, title, HeadHeight);
            TacSimKitWords.Stand(_north.rectTransform, Side + whole - north, HeadTop, north, HeadHeight);

            _elsewhere.gameObject.SetActive(away != null);
            _elsewhereMark.gameObject.SetActive(away != null);
            if (away == null) return;
            const float between = 14f;
            float end = Side + whole - north - between, room = end - Side - title - between - Diamond - TacSimDeckLayout.Gap;
            string arrow = away.FloorIndex > _deck ? " ↑" : " ↓";
            _elsewhere.text = TacSimKitWords.Cut(AtlasFloorPlan.NameOf(_pack, away), room - WidthOf(arrow), WidthOf) + arrow;
            float width = Mathf.Ceil(_elsewhere.preferredWidth);
            TacSimKitWords.Stand(_elsewhere.rectTransform, end - width, HeadTop, width, HeadHeight);
            TacSimKitWords.Stand(_elsewhereMark.rectTransform, end - width - TacSimDeckLayout.Gap - Diamond, HeadTop + 3f, Diamond, Diamond);
        }

        private Room MakeRoom()
        {
            var room = new Room();
            room.Button = TacSimBarParts.Flat(_pane, RoomPrefix, () => (_onShip ? OnCompartmentPressed : OnRoomPressed)?.Invoke(room.Id));
            var on = room.Button.transform;
            room.Name = Word(on, NameSize, TacSimFace.Place, TacSimPalette.TextMuted, TextAnchor.UpperCenter);
            room.You = Word(on, MarkSize, TacSimFace.Title, TacSimPalette.CyanLight, TextAnchor.UpperLeft);
            room.You.text = "You";
            room.Note = Word(on, MarkSize, TacSimFace.Place, TacSimPalette.TextMuted, TextAnchor.UpperCenter);
            room.Quest = Mark(on);
            room.More = Word(on, MarkSize, TacSimFace.Readout, TacSimPalette.TextMuted, TextAnchor.MiddleLeft);
            return room;
        }

        private void Draw(Room room, DeckCell cell, string questRoom)
        {
            var steps = _steps.FindAll(step => step.Room == cell.Id);
            bool isHere = cell.Id == _here, hasOpen = steps.Exists(step => !step.IsReady), isQuest = cell.Id == questRoom && !hasOpen, isAmber = isQuest || hasOpen;
            room.Id = cell.Id;
            room.Button.name = RoomPrefix + cell.Id;
            room.Button.interactable = _pressable && !isHere && _trouble != Docking;
            var box = cell.Box;
            TacSimKitWords.Stand((RectTransform)room.Button.transform, box.x, box.y, box.width, box.height);

            TacSimFonts.Wear(room.Name, isHere ? TacSimFace.Title : TacSimFace.Place);
            room.Name.text = string.Join("\n", cell.Lines);
            room.Name.color = isHere ? TacSimPalette.Text : isAmber ? TacSimPalette.Amber : TacSimPalette.TextMuted;
            string note = _onShip && cell.Id == "bay" && _rigs > 0 ? _rigs == 1 ? "1 rig" : $"{_rigs} rigs" : string.Empty;
            room.Note.text = note;
            room.You.gameObject.SetActive(isHere);
            room.Quest.gameObject.SetActive(isQuest);
            room.Note.gameObject.SetActive(note.Length > 0);

            float you = isHere ? Mathf.Ceil(room.You.preferredWidth) : 0f;
            float left = you + (isQuest ? (isHere ? TacSimDeckLayout.Gap : 0f) + Diamond : 0f), marks = left, high = TacSimDeckLayout.MarkHeight;
            var (size, count, more) = (0f, 0, false);
            if (steps.Count > 0)
            {
                float before = left > 0f ? left + TacSimDeckLayout.Gap : 0f;
                (size, count, more) = TacSimDeckLayout.BadgesIn(cell, before, steps.Count, MoreWidth);
                if (count > 0)
                {
                    left = before;
                    marks = left + TacSimDeckLayout.BadgesWidth(size, count, more ? steps.Count - count : 0, MoreWidth);
                    high = Mathf.Max(high, size);
                }
            }
            var (name, mark) = TacSimDeckLayout.WordsIn(cell, marks, note.Length > 0 ? 1 : 0, high);
            // "You" and the diamond stand in the middle beside the badges.
            float low = mark.y + (high - TacSimDeckLayout.MarkHeight) * 0.5f;
            TacSimKitWords.Stand(room.Name.rectTransform, name.x, name.y, name.width, name.height);
            TacSimKitWords.Stand(room.You.rectTransform, mark.x, low, you, TacSimDeckLayout.MarkHeight);
            TacSimKitWords.Stand(room.Quest.rectTransform, mark.x + you + (isHere ? TacSimDeckLayout.Gap : 0f), low + 2f, Diamond, Diamond);
            DrawBadges(room, steps, count, more, size, mark.x + left, mark.y + (high - size) * 0.5f);
            TacSimKitWords.Stand(room.Note.rectTransform, 0f, marks > 0f ? mark.yMax : name.yMax, box.width, TacSimDeckLayout.MarkHeight);
        }

        private void DrawBadges(Room room, List<DeckStep> steps, int count, bool more, float size, float x, float y)
        {
            // Where not all of them fit, the open ones stay, in the order of their numbers.
            var shown = steps.OrderBy(step => step.IsReady).Take(count).OrderBy(step => step.Number).ToList();
            while (room.Badges.Count < shown.Count) room.Badges.Add(new TacSimStepBadge(room.Button.transform, _font));
            for (int i = 0; i < room.Badges.Count; i++)
            {
                if (i >= shown.Count)
                {
                    room.Badges[i].Hide();
                    continue;
                }
                room.Badges[i].Show(shown[i].Number, shown[i].IsReady ? TacSimStepState.Ready : TacSimStepState.Next, x, y, size);
                x += size + TacSimDeckLayout.Gap;
            }
            room.More.gameObject.SetActive(more);
            if (!more) return;
            room.More.text = $"+{steps.Count - count}";
            TacSimKitWords.Stand(room.More.rectTransform, x, y, MoreWidth(steps.Count - count), size);
        }

        /// <summary>How wide `+2` is. The room of the player has the same letters for it.</summary>
        private float MoreWidth(int count)
        {
            TacSimFonts.Wear(_probe, TacSimFace.Readout);
            float width = WidthOf($"+{count}");
            TacSimFonts.Wear(_probe, TacSimFace.Title);
            return width;
        }
    }
}
