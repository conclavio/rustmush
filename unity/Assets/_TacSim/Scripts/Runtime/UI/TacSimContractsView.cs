using System.Collections.Generic;
using System.Linq;
using System.Text;
using TacSim.Core;
using TacSim.Net;
using UnityEngine;
using UnityEngine.UI;
using static TacSim.UI.TacSimMoneyState;

namespace TacSim.UI
{
    /// <summary>
    /// The contracts (board 10a-2): the list at the left, and beside it the open one with its parties, its terms, its conditions and, at the lower edge, its
    /// acts. None is open until the player picks one. What the rows say is in <see cref="TacSimContractRows"/>.
    /// </summary>
    internal sealed class TacSimContractsView : TacSimMoneyPage
    {
        internal const string PageName = "MoneyContracts", ListName = "ContractList", PartsName = "ContractParts", FootName = "ContractFoot_";
        internal const float ListWide = 320f, DetailAt = ListWide + BetweenColumns;
        private const float UnderOrder = 6f, SmallLine = 16f, TitleLine = 26f, TitleGap = 10f, UnderHead = 8f, OverFoot = 11f;
        /// <summary>What a condition has beside it: its number, whether it is met, and its act.</summary>
        private const float BesideWords = 30f + 72f + 16f, ActWide = 74f;

        private readonly RectTransform _partsBox;
        private readonly TacSimKitList _list, _parts;
        private readonly TacSimArmedRow _armed = new TacSimArmedRow();
        private readonly TacSimPagePen _pen;
        private readonly TacSimKitFoot _foot;
        private readonly Text _title;
        private readonly TacSimKitTag _state;
        private readonly HashSet<string> _whole = new HashSet<string>();
        private string _open;
        private bool _showsOpen;

        internal TacSimContractsView(TacSimHudController hud, TacSimDeskTab tab, TacSimMoneyState state, Font font) : base(hud, tab, state, font, PageName)
        {
            _pen = new TacSimPagePen(Root, font);
            _list = ListOf(ListName, TacSimContractRows.Columns);
            _list.Table.MoreColumns = new[] { TacSimContractRows.TickColumns };
            _partsBox = TacSimBarParts.Box(Root, PartsName);
            // The list beside it says what both have to say of the connection and of an old answer.
            _parts = new TacSimKitList(_partsBox, font, tab.Acts, state.AskAgain, TacSimContractRows.TermColumns, TacSimKitTable.Low) { SaysNotices = false };
            _parts.Table.MoreColumns = new[] { TacSimContractRows.ConditionColumns };
            _foot = new TacSimKitFoot(Root, FootName, font, tab.Acts, _pen) { SaysWhyNot = false };
            _title = TacSimBarParts.Word(Root, font, string.Empty, 20, FontStyle.Bold, TextAnchor.UpperLeft, TacSimPalette.Text);
            TacSimFonts.Wear(_title, TacSimFace.Title);
            TacSimKitWords.OpenLines(_title);
            _state = new TacSimKitTag(Root, font);
        }

        internal TacSimKitList List => _list;
        internal TacSimKitList Parts => _parts;
        internal TacSimKitFoot Foot => _foot;
        /// <summary>The number of the open one, or null.</summary>
        internal string Open => _open;
        public override string Title => "Contracts";

        /// <summary>A press on its row opens a contract, and another one closes it.</summary>
        private void Press(string id)
        {
            Turn(id == _open ? null : id);
            Redraw();
        }

        /// <summary>Opens a contract by its number, or none. The next draw shows it.</summary>
        internal void Turn(string id)
        {
            _open = id;
            _showsOpen = id != null;
            _whole.Clear();
            _parts.ToTop();
            Tab.Acts.Disarm();
            Tab.Acts.RowsMoved();
        }

        private void ToggleFinished()
        {
            State.ShowsFinished = !State.ShowsFinished;
            Tab.Acts.RowsMoved();
            State.Follow();
            Redraw();
        }

        private void ToggleWords(string condition)
        {
            if (!_whole.Remove(condition)) _whole.Add(condition);
            Tab.Acts.RowsMoved();
            Redraw();
        }

        public override void Reset()
        {
            base.Reset();
            _open = null;
            _whole.Clear();
            foreach (var list in new[] { _list, _parts }) list.ToTop();
        }

        protected override void DrawPage(TacSimMoneyLook look, Vector2 size)
        {
            var view = look.View(Contracts);
            bool has = view.Data?["rows"].AsArray() != null;
            var row = has ? TacSimContractRows.Of(look, _open) : null;
            _pen.Begin();
            float top = has ? _pen.Text(State.ShowsFinished ? TacSimContractRows.OrderWithFinished : TacSimContractRows.Order, 0f, 0f, ListWide, 12, ink: TacSimPalette.TextMuted, line: SmallLine) + UnderOrder : 0f;
            _list.Place(0f, top, has ? ListWide : size.x, size.y - top);
            _list.Draw(Alone(view), has ? TacSimContractRows.List(look, _open, Press, State.ShowsFinished, ToggleFinished) : null, string.Empty);
            if (_showsOpen && row != null)
            {
                _list.Show($"contract:{_open}");
                _showsOpen = false;
            }
            if (has) _pen.Box(ListWide + BetweenColumns / 2f, 0f, 1f, size.y, TacSimPalette.Hairline);
            TacSimKitWords.Switch(_title, row != null);
            TacSimKitWords.Switch(_partsBox, row != null);
            _foot.Begin();
            if (row != null) DrawOpen(row, look, size, view);
            else
            {
                _state.Show(null, TacSimKitTone.Plain);
                _foot.High(0f);
                // One that is over can have gone from the list since.
                if (has) _pen.Text(TacSimContractRows.PickOne, DetailAt, 4f, size.x - DetailAt, ink: TacSimPalette.TextSecondary);
            }
            _pen.End();
        }

        private void DrawOpen(JsonNode row, TacSimMoneyLook look, Vector2 size, PortSectionView view)
        {
            float width = size.x - DetailAt, top = DrawHead(row, width) + UnderHead, down = size.y;
            var acts = TacSimContractRows.ActsOf(row, look);
            foreach (var act in acts)
            {
                _foot.Button(act);
                _foot.Why(look.RefusalOf(act.Id), TacSimKitLine.Tone.Refused);
                if (look.LateOf(act.Id) != null) _foot.Why(WaitsForSignatures);
            }
            float foot = _foot.High(width);
            if (acts.Count > 0)
            {
                // The sentence of a second press has its room before it comes, so neither the terms nor the buttons move at the press.
                float room = foot + _foot.RoomForDeed();
                _foot.Lay(DetailAt, size.y - foot);
                down -= room + OverFoot;
                _pen.Hairline(DetailAt, down, width);
                down -= Gap;
            }
            var parts = TacSimContractRows.Parts(row, look, (words, hasAct) => Fit(words, width - BesideWords - (hasAct ? ActWide : 0f) - 2f * TacSimKitTable.Side), _whole.Contains, ToggleWords);
            float high = Mathf.Max(0f, down - top);
            _parts.Place(DetailAt, top, width, high);
            _parts.Draw(Alone(view), parts, string.Empty);
            _armed.Look(_parts, high);
        }

        /// <returns>Where the head ends.</returns>
        private float DrawHead(JsonNode row, float width)
        {
            var (word, tone) = TacSimContractRows.ChipOf(row);
            float chip = _state.Show(word, tone);
            int lines = TacSimKitWords.Lines(_title, TacSimTreasury.Plain(row, "name", "a contract without a name"), width - chip - TitleGap);
            float wide = Mathf.Min(width - chip - TitleGap, Mathf.Ceil(_title.preferredWidth)), y = lines * TitleLine;
            TacSimPanelColumn.Stand(_title.rectTransform, DetailAt, 0f, width - chip - TitleGap, y);
            _state.Stand(DetailAt + (lines == 1 ? wide : width - chip - TitleGap) + TitleGap, 4f);
            return y + _pen.Text(TacSimMoneyRows.Joined($"Contract #{TacSimTreasury.Plain(row, "id")}", TacSimMoneyWords.OfOrganization(row)), DetailAt, y, width, 12, ink: TacSimPalette.TextMuted, line: SmallLine);
        }

        /// <summary>Some conditions are words of the server with over a hundred letters and no space. They break wherever the line ends then.</summary>
        private (string Cut, string Whole)? Fit(string words, float room)
        {
            float WidthOf(string part) => _pen.WidthOf(part, 12);
            if (_pen.WidthOf(words) <= room) return null;
            return (TacSimKitWords.Cut(words, room, WidthOf), Broken(words, room, WidthOf));
        }

        internal static string Broken(string words, float room, System.Func<string, float> widthOf)
        {
            var (all, line) = (new StringBuilder(), string.Empty);
            void End()
            {
                if (all.Length > 0) all.Append('\n');
                all.Append(line);
                line = string.Empty;
            }
            foreach (string word in words.Split(' '))
            {
                string longer = line.Length == 0 ? word : $"{line} {word}";
                if (widthOf(longer) <= room)
                {
                    line = longer;
                    continue;
                }
                if (line.Length > 0) End();
                string rest = word;
                while (rest.Length > 1 && widthOf(rest) > room)
                {
                    int fits = Enumerable.Range(1, rest.Length - 1).Reverse().FirstOrDefault(many => widthOf(rest.Substring(0, many)) <= room);
                    line = rest.Substring(0, Mathf.Max(1, fits));
                    rest = rest.Substring(line.Length);
                    End();
                }
                line = rest;
            }
            End();
            return all.ToString();
        }
    }
}
