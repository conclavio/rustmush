using System.Collections.Generic;
using System.Linq;
using System.Text;
using TacSim.Net;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// Draws the rows of the Journal into the body of its panel (board Journal): the words over a place, and a row for each quest, plan and
    /// charter there. Each goes from edge to edge, and the whole row is the button.
    /// </summary>
    internal sealed class TacSimJournalPage
    {
        private const float Side = TacSimPanelColumn.Side, Whole = TacSimPanelColumn.Whole;
        private const float Air = 14f, Gap = 5f, WayGap = 14f, WaySize = 18f, MarkGap = 12f, CheckSize = 18f, ChipSide = 6f, ChipHeight = 17f;

        private sealed class Head
        {
            public RectTransform Root;
            public TacSimPanelText Words, Count;
            public Image Rule;
        }

        private sealed class View
        {
            public string Key;
            public TacSimJournalRow Row;
            public RectTransform Root, Mark, Chip;
            public Button Button;
            public TacSimPanelText Title, DoneTitle, Kicker, ChipWords, Line, Reward, Figure;
            public Image Check, Way, Rule;
            public readonly List<Image> Parts = new List<Image>();
            public TacSimKitButton Act;
        }

        private readonly Transform _into;
        private readonly Font _font;
        private readonly TacSimKitDesk _desk;
        private readonly List<Head> _heads = new List<Head>();
        private readonly List<View> _views = new List<View>();
        private string _stood;

        /// <param name="into">The panel. The parts go into its column when they are drawn.</param>
        internal TacSimJournalPage(Transform into, Font font, TacSimKitDesk desk)
        {
            _into = into;
            _font = font;
            _desk = desk;
        }

        /// <summary>
        /// Draws the rows in their order, with a head over each group. When a row comes, goes or lies at another height, no row takes a
        /// press for a moment, since another one can lie under the mouse now.
        /// </summary>
        /// <param name="under">Writes what stands under the head of this group and over its rows, or null.</param>
        /// <param name="groups">The groups that have a head also without a row.</param>
        internal void Draw(TacSimPanelColumn column, IReadOnlyList<TacSimJournalRow> rows, TacSimLinesOf linesOf, System.Action<string> under = null, params string[] groups)
        {
            var stands = new StringBuilder();
            // Whoever holds the mouse over a row still does when another row comes before it.
            var free = new List<View>(_views);
            var kept = rows.Select(row =>
            {
                var view = free.Find(one => one.Key == row.Key);
                free.Remove(view);
                return view;
            }).ToList();
            int heads = 0;
            foreach (string group in rows.Select(row => row.Group).Concat(groups).Distinct().ToList())
            {
                if (group != null)
                {
                    column.Put(DrawHead(heads++, group, rows.Count(row => row.Group == group), linesOf, out float high), high, toEdges: true);
                    stands.Append(group).Append(' ').Append(high).Append('\n');
                    under?.Invoke(group);
                }
                for (int i = 0; i < rows.Count; i++)
                {
                    if (rows[i].Group != group) continue;
                    var view = kept[i];
                    if (view == null)
                    {
                        view = free.Count > 0 ? free[0] : Make();
                        free.Remove(view);
                    }
                    view.Key = rows[i].Key;
                    view.Row = rows[i];
                    float height = Lay(view, linesOf);
                    column.Put(view.Root, height, toEdges: true);
                    stands.Append(rows[i].Key).Append(' ').Append(height).Append('\n');
                }
            }
            foreach (var view in free)
            {
                view.Key = null;
                view.Row = null;
                view.Act.Show(null);
            }
            string now = stands.ToString();
            if (_stood != null && _stood != now) _desk.RowsMoved();
            _stood = now;
        }

        // ---- The words over a group ---------------------------------------------------------------------------

        private RectTransform DrawHead(int at, string group, int count, TacSimLinesOf linesOf, out float high)
        {
            if (at == _heads.Count)
            {
                var root = Box("JournalGroup");
                var fill = root.gameObject.AddComponent<Image>();
                fill.color = TacSimPalette.Raised(0.07f);
                fill.raycastTarget = false;
                _heads.Add(new Head
                {
                    Root = root,
                    Words = new TacSimPanelText(root, _font, 11, 15f, TacSimFace.Label, TacSimPalette.TextSecondary),
                    Count = new TacSimPanelText(root, _font, 11, 15f, TacSimFace.Number, TacSimPalette.TextSecondary),
                    Rule = TacSimPanelColumn.Hairline(root),
                });
            }
            var head = _heads[at];
            head.Words.Say(group.ToUpperInvariant(), TacSimPalette.TextSecondary);
            head.Count.Say(count > 0 ? count.ToString(System.Globalization.CultureInfo.InvariantCulture) : string.Empty, TacSimPalette.TextSecondary);
            float figure = head.Count.Width, wide = Whole - 2f * Side - figure - Gap;
            head.Count.LayOutLine(Whole - Side - figure, 10f, atRight: true);
            high = 10f + head.Words.LayOut(Side, 10f, wide, linesOf) + 7f + 1f;
            TacSimPanelColumn.Stand(head.Rule.rectTransform, 0f, high - 1f, Whole, 1f);
            return head.Root;
        }

        private RectTransform Box(string name)
        {
            var box = TacSimBarParts.Box(_into, name);
            box.anchorMin = box.anchorMax = box.pivot = Vector2.up;
            return box;
        }

        // ---- A row --------------------------------------------------------------------------------------------

        private View Make()
        {
            var view = new View { Root = Box("JournalRow") };
            var fill = view.Root.gameObject.AddComponent<Image>();
            view.Button = view.Root.gameObject.AddComponent<Button>();
            view.Button.targetGraphic = fill;
            var clear = TacSimBarParts.Clear;
            view.Button.colors = new ColorBlock
            {
                normalColor = clear, selectedColor = clear, disabledColor = clear, highlightedColor = TacSimPalette.Raised(0.07f), pressedColor = TacSimPalette.Raised(0.14f),
                colorMultiplier = 1f, fadeDuration = 0.06f,
            };
            view.Button.onClick.AddListener(() => _desk.Press(view.Row?.Open));
            // The title is the first text, so that what looks for a button by its label finds the row by that.
            view.Title = new TacSimPanelText(view.Root, _font, 20, 24f, TacSimFace.Title, TacSimPalette.Text);
            view.DoneTitle = new TacSimPanelText(view.Root, _font, 18, 22f, TacSimFace.Title, TacSimPalette.Text);
            view.Kicker = new TacSimPanelText(view.Root, _font, 11, 15f, TacSimFace.Label, TacSimPalette.TextMuted);
            view.Chip = TacSimLogPanel.Framed(view.Root, "OnHud", 3f, TacSimPalette.OnPanel(TacSimPalette.Amber, 0.16f), clear);
            view.Chip.GetComponent<Image>().raycastTarget = false;
            view.ChipWords = new TacSimPanelText(view.Chip, _font, 11, 15f, TacSimFace.Label, TacSimPalette.Amber);
            view.Line = new TacSimPanelText(view.Root, _font, 13, 19f, TacSimFace.Body, TacSimPalette.TextSecondary, isMarkup: true);
            view.Reward = new TacSimPanelText(view.Root, _font, 13, 19f, TacSimFace.Body, TacSimPalette.TextMuted);
            view.Figure = new TacSimPanelText(view.Root, _font, 12, 16f, TacSimFace.Number, TacSimPalette.TextMuted);
            view.Mark = TacSimMarkBox.Make(view.Root, _font);
            view.Check = TacSimPanelShapes.Put(view.Root, TacSimPanelShape.Disc, CheckSize, TacSimPalette.Green);
            TacSimPanelShapes.Put(view.Check.transform, TacSimPanelShape.Check, CheckSize, TacSimPalette.OnGreen);
            view.Way = TacSimPanelShapes.Put(view.Root, TacSimPanelShape.ChevronRight, WaySize, TacSimPalette.TextMuted);
            view.Rule = TacSimPanelColumn.Hairline(view.Root);
            view.Act = new TacSimKitButton(view.Root, "JournalAct", _font, _desk, TacSimKitButton.Wide, ownLine: false);
            _views.Add(view);
            return view;
        }

        /// <returns>The height of the row with the line under it.</returns>
        private float Lay(View view, TacSimLinesOf linesOf)
        {
            var row = view.Row;
            bool opens = row.Open != null, acts = row.Act != null && row.Act.Offered, marked = row.Mark != TacSimMark.None;
            view.Button.interactable = opens;
            view.Button.targetGraphic.raycastTarget = opens;

            float left = Side + (row.IsDone ? CheckSize + MarkGap : marked ? TacSimMarkBox.Size + MarkGap : 0f), right = Whole - Side, act = 0f;
            view.Act.Show(acts ? row.Act : null);
            if (acts)
            {
                act = Mathf.Min(view.Act.WidthFor(row.Act), Mathf.Floor((right - left) / 2f));
                view.Act.Show(row.Act);
                view.Act.LayOut(act);
                right -= act + WayGap;
            }
            else if (opens) right -= WaySize + WayGap;
            float room = right - left, y = Air;

            float chip = 0f;
            On(view.Chip, row.IsOnHud);
            if (row.IsOnHud)
            {
                view.ChipWords.Say("ON HUD", TacSimPalette.Amber);
                chip = view.ChipWords.Width + 2f * ChipSide;
            }
            view.Kicker.Say((row.Kicker ?? string.Empty).ToUpperInvariant(), InkOf(row));
            float forKicker = room - (chip > 0f ? chip + 8f : 0f), kicker = view.Kicker.Width;
            float high = kicker <= forKicker ? view.Kicker.LayOutLine(left, y) : view.Kicker.LayOut(left, y, forKicker, linesOf);
            if (chip > 0f)
            {
                TacSimPanelColumn.Stand(view.Chip, left + Mathf.Min(kicker, forKicker) + 8f, y - 1f, chip, ChipHeight);
                view.ChipWords.LayOutLine(ChipSide, 1f);
            }
            float gap = row.IsDone ? 4f : Gap;
            y += high + gap;

            On(view.Title.Text, !row.IsDone);
            On(view.DoneTitle.Text, row.IsDone);
            var title = row.IsDone ? view.DoneTitle : view.Title;
            // The other one is not on the screen, but the name of the button is the first text of all, also one that is off.
            view.Title.Say(row.Title, TacSimPalette.Text);
            if (row.IsDone) title.Say(row.Title, TacSimPalette.Text);
            y += title.LayOut(left, y, room, linesOf);

            string line = MushProtocol.EscapeUnityRichText(row.Line ?? string.Empty), where = MushProtocol.EscapeUnityRichText(row.Where ?? string.Empty);
            if (where.Length > 0) line += $"<color={Muted}>{(line.Length > 0 ? " · " : string.Empty)}{where}</color>";
            On(view.Line.Text, line.Length > 0);
            if (line.Length > 0)
            {
                view.Line.Say(line, TacSimPalette.TextSecondary);
                y += gap + view.Line.LayOut(left, y + gap, room, linesOf);
            }
            bool rewarded = !string.IsNullOrEmpty(row.Reward);
            On(view.Reward.Text, rewarded);
            if (rewarded)
            {
                view.Reward.Say(row.Reward, TacSimPalette.TextMuted);
                y += gap + view.Reward.LayOut(left, y + gap, room, linesOf);
            }
            if (LayBar(view, left, y + Gap + 2f, room)) y += Gap + 2f + 16f;
            y += Air;

            view.Check.gameObject.SetActive(row.IsDone);
            if (row.IsDone) TacSimPanelColumn.Stand(view.Check.rectTransform, Side, Air + 2f, CheckSize, CheckSize);
            TacSimMarkBox.Show(view.Mark, row.IsDone ? TacSimMark.None : row.Mark, InkOf(row));
            if (marked) view.Mark.anchoredPosition = new Vector2(Side, -Mathf.Floor((y - TacSimMarkBox.Size) / 2f));
            On(view.Way, opens && !acts);
            if (opens && !acts) TacSimPanelColumn.Stand(view.Way.rectTransform, Whole - Side - WaySize, Mathf.Floor((y - WaySize) / 2f), WaySize, WaySize);
            if (acts) view.Act.Root.anchoredPosition = new Vector2(Whole - Side - act, -Mathf.Floor((y - TacSimKitButton.Wide) / 2f));
            TacSimPanelColumn.Stand(view.Rule.rectTransform, 0f, y, Whole, 1f);
            return y + 1f;
        }

        /// <summary>A part for each step, and beside them how many are done.</summary>
        private bool LayBar(View view, float left, float y, float room)
        {
            var parts = view.Row.Parts;
            bool said = !string.IsNullOrEmpty(view.Row.Figure);
            int count = parts?.Count ?? 0;
            On(view.Figure.Text, said);
            if (said)
            {
                view.Figure.Say(view.Row.Figure, TacSimPalette.TextMuted);
                float figure = view.Figure.Width;
                view.Figure.LayOutLine(left + room - figure, y, atRight: true);
                room -= figure + 10f;
            }
            while (view.Parts.Count < count)
            {
                var part = TacSimBarParts.Box(view.Root, "Part").gameObject.AddComponent<Image>();
                TacSimUiTheme.ApplyBarFillChrome(part, TacSimPalette.Track);
                view.Parts.Add(part);
            }
            var done = view.Row.IsTime ? TacSimPalette.TextSecondary : TacSimPalette.Green;
            var clear = new Color(0f, 0f, 0f, 0f);
            for (int i = 0; i < view.Parts.Count; i++)
            {
                On(view.Parts[i], i < count);
                if (i >= count) continue;
                float wide = (room - (count - 1) * 3f) / count;
                TacSimPanelColumn.Stand(view.Parts[i].rectTransform, left + i * (wide + 3f), y + 6f, wide, 4f);
                var fill = parts[i] ? done : TacSimPalette.Track;
                view.Parts[i].GetComponent<TacSimChrome>()?.Wear(new TacSimSkin(fill, clear));
            }
            return said || count > 0;
        }

        private static Color InkOf(TacSimJournalRow row) => row.Tone switch
        {
            TacSimJournalTone.Quest => TacSimPalette.Amber,
            TacSimJournalTone.Ready => TacSimPalette.Green,
            TacSimJournalTone.Trouble => TacSimPalette.Red,
            _ => TacSimPalette.TextMuted,
        };

        private static readonly string Muted = Hex(TacSimPalette.TextMuted);

        private static string Hex(Color32 color) => $"#{color.r:X2}{color.g:X2}{color.b:X2}";

        private static void On(Component part, bool isOn)
        {
            if (part.gameObject.activeSelf != isOn) part.gameObject.SetActive(isOn);
        }
    }
}
