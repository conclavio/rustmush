using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace TacSim.UI
{
    /// <summary>
    /// The strip over the recipes: the orders of the player at this port that lack goods or wait to be collected, that of the quest first, and two of
    /// them at most. Their acts are those of the list, on the same desk. The rest is behind the link.
    /// </summary>
    internal sealed class TacSimWorksStrip : ITacSimDeskBand
    {
        internal const int Most = 2;
        /// <summary>The name of a row in the scene, with the number of its order behind it, and that of the link.</summary>
        internal const string RowName = "StripOrder_", LinkWords = "Your orders";
        private const float HeadHigh = 20f;
        private static readonly TacSimKitColumn[] Columns = { new TacSimKitColumn { Grows = true }, new TacSimKitColumn() };

        private readonly TacSimHudController _hud;
        private readonly TacSimWorksOrders _orders;
        private readonly TacSimPagePen _pen;
        private readonly RectTransform _rows;
        private float _drawnHigh;
        private bool _countsDown;

        internal TacSimWorksStrip(TacSimHudController hud, TacSimWorksOrders orders, Font font)
        {
            (_hud, _orders) = (hud, orders);
            var into = hud.Works.Host.StripInto;
            _pen = new TacSimPagePen(into, font);
            // The table puts its head at the upper edge of what that stands in.
            var table = TacSimKitChoices.Root(into, "StripTable");
            table.anchoredPosition = new Vector2(0f, -HeadHigh);
            var head = TacSimKitChoices.Root(table, "StripHead");
            _rows = TacSimKitChoices.Root(table, "StripRows");
            Table = new TacSimKitTable(head, _rows, font, hud.Works.Acts, TacSimKitTable.Tall) { Columns = Columns };
            into.gameObject.AddComponent<TacSimWorksClock>().On = () =>
            {
                if (_countsDown) _hud.Works.Draw();
            };
        }

        internal TacSimKitTable Table { get; }
        public string Words { get; private set; } = string.Empty;

        public float Draw(string section, float width)
        {
            var need = TacSimWorksWords.IsOfRecipes(_hud.Works.Section) ? TacSimWorksOrders.NeedThePlayer(_orders.Open) : new List<TacSimWorksOrder>();
            float high = need.Count == 0 ? 0f : DrawAll(need, width);
            if (need.Count == 0)
            {
                Table.Draw(new List<TacSimKitTableRow>(), width, false);
                (Words, _countsDown) = (string.Empty, false);
            }
            // What is under it has another place now.
            if (Mathf.Abs(high - _drawnHigh) > 0.5f && !_hud.Works.Acts.MovesRows) _hud.Works.Acts.RowsMoved();
            return _drawnHigh = high;
        }

        private float DrawAll(List<TacSimWorksOrder> need, float width)
        {
            var shown = need.Take(Most).ToList();
            _countsDown = shown.Exists(order => order.CountsDown);
            _pen.Begin();
            _pen.Label($"Your orders that need you · {shown.Count} of {need.Count}", 0f, 2f);
            _pen.Link(LinkWords, width, 0f, () => _hud.OpenWorks(TacSimWorksSection.Orders));
            _pen.End();
            float rows = Table.Draw(shown.ConvertAll(RowOf), width, _hud.Works.State.Orders.Trouble != null);
            TacSimPanelColumn.Stand(_rows, 0f, Table.HeadHigh, width, rows);
            Words = string.Join("\n", _pen.Says.Concat(Table.Shown));
            return HeadHigh + Table.HeadHigh + rows;
        }

        internal static TacSimKitTableRow RowOf(TacSimWorksOrder order)
        {
            var lack = order.Lacks.FirstOrDefault();
            string more = order.Lacks.Count < 2 ? null : order.Lacks.Count == 2 ? "and 1 more good missing" : $"and {order.Lacks.Count - 1} more goods missing";
            var says = new List<string> { order.IsOfQuest ? "for the quest" : null };
            if (lack != null) says.AddRange(new[] { $"{lack.Short} {lack.Delivered}", lack.Brings, lack.Offer, lack.Held, more });
            else says.Add(order.Phase);
            // What the client adds are sentences, each on a line of its own, but for the time that belongs to the words of the server.
            bool isTime = order.State.Line != null && !order.State.Line.EndsWith(".", System.StringComparison.Ordinal);
            if (lack == null && isTime) says.Add(order.State.Line);
            string second = string.Join(" · ", says.Where(part => !string.IsNullOrEmpty(part)));
            var notes = order.Notes.Skip(lack == null && isTime ? 1 : 0).ToList();
            string refused = order.Refused ?? lack?.Refused;
            return new TacSimKitTableRow
            {
                Key = RowName + order.Id, IsOfQuest = order.IsOfQuest, Under = refused, IsRefused = refused != null,
                Cells = new[]
                {
                    new TacSimKitCell
                    {
                        Words = order.Name, IsStrong = true, Unit = string.Join(" · ", new[] { string.Empty, $"order {order.Id}", order.Runs }.Where(part => part != null)).Trim(), UnitIsWords = true, Second = second, SecondInk = TacSimKitInk.Second,
                        Third = notes.Count == 0 ? null : string.Join("\n", notes),
                    },
                },
                Acts = new[] { order.Collect, order.Deliver, lack?.Buy, order.Cancel }.Where(act => act != null).ToArray(),
            };
        }
    }
}
