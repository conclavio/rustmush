#if UNITY_EDITOR || TACSIM_CATALOG_RUNNER
using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Net;
using TacSim.Core;
using TacSim.UI;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>
    /// The table of the kit with everything that a row can have, in both heights and in a narrow window, and the pills, the segments and the
    /// chooser over it. The boards Exchange, Exchange-hold and Spreads have the same parts.
    /// </summary>
    internal static class KitTableBoard
    {
        internal const string Title = "Tables and choices", LongTitle = "A table of 300 rows";
        internal const string Shops = "KitShops";
        private const float Left = 32f, Wide = 1066f;

        /// <summary>The amount before the acts, as a view of the Exchange makes it. Here it is only drawn.</summary>
        private sealed class Amount : ITacSimKitPart
        {
            private readonly Text _number;

            internal Amount(Transform into)
            {
                Root = TacSimLogPanel.Framed(into, "KitAmount", 4f, TacSimPalette.PanelSolid, TacSimPalette.ControlBorder);
                Root.anchorMin = Root.anchorMax = Root.pivot = Vector2.up;
                Root.sizeDelta = new Vector2(Width, 30f);
                Text Word(string says, float x, float wide, TextAnchor on)
                {
                    var text = TacSimBarParts.Word(Root, TacSimFonts.Base, says, 13, FontStyle.Normal, on, TacSimPalette.Text);
                    TacSimFonts.Wear(text, TacSimFace.Number);
                    TacSimKitWords.Stand(text.rectTransform, x, 0f, wide, 30f);
                    return text;
                }
                Word("−", 0f, 28f, TextAnchor.MiddleCenter);
                Word("+", 64f, 28f, TextAnchor.MiddleCenter);
                _number = Word(string.Empty, 28f, 36f, TextAnchor.MiddleCenter);
            }

            public RectTransform Root { get; }
            public float Width => 92f;
            public void Show(object what)
            {
                _number.text = what?.ToString() ?? string.Empty;
                Root.gameObject.SetActive(what != null);
            }
        }

        private static TacSimKitColumn Column(string head, float least, bool isRight = false, bool grows = false) => new TacSimKitColumn { Head = head, Least = least, IsRight = isRight, Grows = grows };
        private static TacSimKitCell Name(string words) => new TacSimKitCell { Words = words, IsStrong = true };
        private static TacSimKitCell Figure(string words, string unit = null, TacSimKitInk ink = TacSimKitInk.Plain, string second = null) => new TacSimKitCell { Words = words, Unit = unit, IsFigure = true, Ink = ink, Second = second };
        private static PortSectionView Data => new PortSectionView(PortSectionState.Data, JsonNode.Parse("[]"), JsonNode.Parse("{}"));
        private static readonly Action Nowhere = () => { };

        private static void Caption(Transform on, string words, float x, float y)
        {
            var text = TacSimBarParts.Word(on, TacSimFonts.Base, words, 11, FontStyle.Bold, TextAnchor.UpperLeft, TacSimPalette.TextOff);
            TacSimKitWords.Stand(text.rectTransform, x, y, 600f, 18f);
        }

        internal static void Tables(ScreenStage stage)
        {
            var board = KitBoard.Screen(stage, Title);
            var font = TacSimFonts.Base;
            var desk = new TacSimKitDesk(_ => { }, () => null);
            TacSimKitList List(IReadOnlyList<TacSimKitColumn> columns, float rowHeight, float x, float y, float width, float height)
            {
                var list = new TacSimKitList(TacSimBarParts.Box(board, "KitTable"), font, desk, Nowhere, columns, rowHeight);
                list.Place(x, y, width, height);
                return list;
            }

            var pills = new TacSimKitPills(board, "KitViews", font, _ => { });
            pills.Show(new[] { new TacSimKitChoice("ForSale", "For sale"), new TacSimKitChoice("Wanted", "Wanted"), new TacSimKitChoice("InHold", "In hold", "4 lots"), new TacSimKitChoice("Spreads", "Spreads"), new TacSimKitChoice("Finds", "Finds", whyOff: "not read yet") }, "ForSale");
            pills.LayOut(Left, 84f);
            var lots = new TacSimKitSegments(board, "KitLots", font, _ => { });
            lots.Show(new[] { "1", "5", "10", "25", "Max" }.Select(one => new TacSimKitChoice(one, one)).ToList(), "25");
            float left = lots.LayOut(Left + Wide, 80f);
            var shops = new TacSimKitChooser(board, Shops, font, _ => { });
            shops.Show(new[]
            {
                new TacSimKitChoice("all", "Whole port"), new TacSimKitChoice("ice", "Ice and fuel", "Rosalind Qureshi-Mbeki · Exchange Hall"), new TacSimKitChoice("ore", "Metals and ore", "Margit Søndergaard-Achebe · Exchange Hall"),
                new TacSimKitChoice("arms", "Arms and parts", "Ines Zabala-Quinn · Dockmaster's Office", "closed"),
            }, "all");
            shops.LayOut(left - 6f, 84f);

            // For sale: two lines in each row, an amount before the act, and every state of the act.
            Caption(board, "ROWS OF 44, WITH AN AMOUNT BEFORE THE ACT", Left, 132f);
            var sale = List(new[] { Column("For sale, by shop", 370f, grows: true), Column("Price", 201f, true), Column("On offer", 171f, true), Column("Lot of 25", 324f) }, TacSimKitTable.Tall, Left, 152f, Wide, 398f);
            sale.Table.MakePart = into => new Amount(into);
            TacSimAct Buy(string id, string label, string price, string names = null) => new TacSimAct { Id = $"{id}:buy", Label = label, Price = price, Command = names == null ? null : "example", Names = names };
            TacSimKitTableRow Offer(string key, string name, string price, string unit, string offer, string second, TacSimAct act, object part) => new TacSimKitTableRow
            {
                Key = key, Cells = new[] { Name(name), Figure(price, unit), Figure(offer, ink: TacSimKitInk.Second) }, Second = second, SecondSpan = 3, Part = part, Acts = act == null ? null : new[] { act },
                Widest = new[] { Buy(key, "Buy 2,500", "100,000 cr", "x") },
            };
            var ofQuest = Offer("mass", "reaction mass", "40", "cr a tonne", "5,000 t", "for the quest: 5 t to buy · Occator Water & Propellant · #65",
                Buy("mass", "Buy 25", "1,000 cr", "buys 25 t of reaction mass from Occator Water & Propellant for 1,000 cr"), 25);
            ofQuest.IsOfQuest = true;
            ofQuest.Then = "Then 1,500 cr stay; fuel and stores for Stickney Yards cost 2,140 cr as the ship is loaded now.";
            var refused = Offer("ore", "strategic ore", "800", "cr a tonne", "200 t", "Margit Søndergaard-Achebe · you hold 20 t · #12", Buy("ore", "Short 4,200 cr", "20,000 cr"), 25);
            (refused.Under, refused.IsRefused) = ("Offer #12 is no longer on the board.", true);
            var unknown = Offer("rounds", "anti-armor missiles, canistered, of the second series, for the long launcher", "1,240", "cr a canister", "12 canisters", "Belt Carriers' Cooperative · #71", new TacSimAct { Id = "rounds:buy", Label = "Unknown", IsUnknown = true }, null);
            sale.Draw(Data, new[]
            {
                new TacSimKitTableRow { Key = "group:ice", Group = "Ice and fuel", Aside = "Rosalind Qureshi-Mbeki · Exchange Hall" },
                ofQuest,
                Offer("ice", "water ice", "97", "cr a tonne", "9,824 t", "Occator Water & Propellant · Stickney 200, takes 3,000 · Aitken 195, takes 4,100 · Voltaire 190, takes 900 · Ligeia 188, takes 12,000 · #66", Buy("ice", "Room for 12 t", "2,425 cr"), 25),
                new TacSimKitTableRow { Key = "group:ore", Group = "Metals and ore", Aside = "Margit Søndergaard-Achebe · Exchange Hall" },
                refused, unknown,
                new TacSimKitTableRow { Key = "group:finds", Group = "Minerals and finds", Aside = "22 bids at the Registry & Co-op Desk", Acts = new[] { new TacSimAct { Id = "finds", Label = "Open shop", Local = Nowhere } } },
            }, string.Empty);

            // Spreads: one line in each row, links, a dot, and a sentence in place of figures.
            Caption(board, "ROWS OF 30, WITH LINKS, A DOT, AND A SENTENCE IN PLACE OF FIGURES", Left, 566f);
            var spreads = List(new[]
            {
                Column("Good · run, by flight time", 212f, grows: true), Column("Buy at", 55f, true), Column("Sell at", 59f, true), Column("Difference", 100f, true), Column("Takes", 71f, true), Column("Load", 99f, true),
                Column("Flight", 103f, true), Column("Fuel, stores", 94f, true), Column("Is left", 94f, true), Column("An hour", 91f, true), Column(string.Empty, 88f),
            }, TacSimKitTable.Low, Left, 586f, Wide, 290f);
            TacSimKitTableRow Run(string key, bool here, string from, string to, string buy, string sell, string more, string takes, params TacSimKitCell[] rest) => new TacSimKitTableRow
            {
                Key = key, Dot = here,
                Cells = new[] { new TacSimKitCell { IsStrong = true, Parts = new[] { (from, here ? null : Nowhere), (" → ", null), (to, Nowhere) } }, Figure(buy), Figure(sell), Figure(more), Figure(takes) }.Concat(rest).ToArray(),
                Acts = here && rest.Length > 1 ? new[] { new TacSimAct { Id = key, Label = "Add to the plan", Local = Nowhere } } : null,
            };
            var stickney = Run("metals", true, "Ceres", "Stickney", "200", "280", "+80 · 40%", "2,142 t", Figure("79 t", "· cash"), Figure("3 h 16 min"), Figure("1,480 cr", ink: TacSimKitInk.Second), Figure("+4,840 cr", ink: TacSimKitInk.Gain), Figure("+1,482 cr", ink: TacSimKitInk.Gain));
            stickney.Under = "Refined first, Stickney pays +79 cr a tonne more, before the works fee. It takes 10 t.";
            TacSimKitCell Sentence(string words) => new TacSimKitCell { Words = words, Ink = TacSimKitInk.Quiet, Span = 5 };
            spreads.Draw(Data, new[]
            {
                new TacSimKitTableRow { Key = "group:metals", Group = "metal concentrate", Cells = new[] { new TacSimKitCell { IsStrong = true, Parts = new[] { ("metal concentrate", Nowhere) } } }, Aside = "for sale here" },
                stickney,
                Run("voltaire", true, "Ceres", "Voltaire", "100", "190", "+90 · 90%", "900 t", Sentence("No route from Ceres Freeport, so no flight and nothing to work out.")),
                new TacSimKitTableRow { Key = "group:ore", Group = "metal ore, run-of-mine" },
                Run("ore", true, "Ceres", "Stickney", "60", "72", "+12 · 20%", "240 t", Figure("86 t"), Figure("13 h 16 min"), Figure("1,480 cr", ink: TacSimKitInk.Second), Figure("−448 cr", ink: TacSimKitInk.Loss), Figure("−34 cr", ink: TacSimKitInk.Loss)),
                Run("alloys", false, "Aitken", "Ligeia", "400", "760", "+360 · 90%", "720 t", Sentence("Flight not known from here. Times are known only from this port.")),
            }, string.Empty);

            // A narrow one, whose rows get higher in place of being cut: two acts, and links on lines of their own.
            const float narrowAt = Left + Wide + 28f;
            Caption(board, "A NARROW TABLE: TWO ACTS, STACKED LINKS", narrowAt, 132f);
            var hold = List(new[] { Column("In hold", 100f), Column("Gain", 90f, true), Column("Where else it sells", 130f, grows: true), Column(string.Empty, 128f) }, TacSimKitTable.Tall, narrowAt, 152f, 442f, 398f);
            TacSimKitTableRow Lot(string key, string name, string second, TacSimKitCell gain, TacSimKitCell elsewhere, params TacSimAct[] acts)
            {
                var cell = Name(name);
                cell.Second = second;
                return new TacSimKitTableRow { Key = key, Cells = new[] { cell, gain, elsewhere }, Acts = acts };
            }
            TacSimAct Sell(string id, string label) => new TacSimAct { Id = id, Label = label, Command = "example", GoesOnce = true };
            var buyers = new TacSimKitCell { IsStacked = true, Ink = TacSimKitInk.Quiet, Parts = new[] { ("Stickney 280 cr, takes 2,142", Nowhere), ("Aitken 270 cr, takes 800", (Action)null) } };
            var noBuyer = new TacSimKitCell { Words = "no other buyer in the bulletin", Ink = TacSimKitInk.Quiet };
            var sealed_ = Lot("crate", "sealed crate", "a sealed lot", Figure("not known", ink: TacSimKitInk.Quiet), noBuyer, TacSimAct.Off("Sell 1", "The crate is sealed by the Registry, and only its owner can sell it."));
            hold.Draw(Data, new[]
            {
                Lot("fittings", "yard fittings, crated", null, Figure("+1,200 cr", ink: TacSimKitInk.Gain, second: "you get 11,600 cr"), buyers, Sell("fittings:1", "Sell 1"), Sell("fittings:all", "Sell all")),
                Lot("ice", "water ice", "5 t going out", Figure("−30 cr", ink: TacSimKitInk.Loss, second: "you get 970 cr"), noBuyer, Sell("ice:1", "Sell 1"), Sell("ice:all", "Sell all")),
                sealed_,
            }, string.Empty);

            Caption(board, "WHAT IS OLD STANDS UNDER THE HEAD, AND DOES NOT SCROLL", narrowAt, 566f);
            var old = List(new[] { Column("Good", 200f, grows: true), Column("Price", 90f, true), Column(string.Empty, 80f) }, TacSimKitTable.Low, narrowAt, 586f, 442f, 150f);
            old.Draw(new PortSectionView(PortSectionState.Data, JsonNode.Parse("[]"), JsonNode.Parse("{}"), old: true, trouble: "No answer from the game."),
                Enumerable.Range(1, 9).Select(i => new TacSimKitTableRow { Key = $"old{i}", Cells = new[] { Name($"good {i}"), Figure($"{i * 40} cr") }, Acts = new[] { Sell($"old{i}", "Sell 1") } }).ToList(), string.Empty);
            var none = List(new[] { Column("Good", 200f, grows: true), Column("Price", 90f, true), Column(string.Empty, 80f) }, TacSimKitTable.Low, narrowAt, 756f, 442f, 110f);
            none.Draw(Data, Array.Empty<TacSimKitTableRow>(), "No listings match the current search.", new TacSimAct { Label = "Show all", Local = Nowhere });
        }

        /// <summary>More rows than any port has, to see how long a frame takes.</summary>
        internal static void Long(ScreenStage stage)
        {
            var board = KitBoard.Screen(stage, LongTitle);
            var desk = new TacSimKitDesk(_ => { }, () => null);
            var list = new TacSimKitList(TacSimBarParts.Box(board, "KitTable"), TacSimFonts.Base, desk, Nowhere,
                new[] { Column("For sale, by shop", 370f, grows: true), Column("Price", 201f, true), Column("On offer", 171f, true), Column("Lot of 25", 324f) }, TacSimKitTable.Tall);
            list.Table.MakePart = into => new Amount(into);
            list.Place(Left, 84f, 1536f, 790f);
            var rows = new List<TacSimKitTableRow>();
            for (int group = 1; group <= 20; group++)
            {
                rows.Add(new TacSimKitTableRow { Key = $"shop{group}", Group = $"Shop {group}", Aside = "Rosalind Qureshi-Mbeki · Exchange Hall" });
                for (int i = 1; i <= 15; i++)
                {
                    int price = group * 10 + i;
                    rows.Add(new TacSimKitTableRow
                    {
                        Key = $"{group}.{i}", Cells = new[] { Name($"good {group}.{i}"), Figure($"{price}", "cr a tonne"), Figure($"{price * 100:N0} t", ink: TacSimKitInk.Second) }, Second = "Occator Water & Propellant · Stickney 200, takes 3,000 · Aitken 195, takes 4,100",
                        SecondSpan = 3, Part = 25, Acts = new[] { new TacSimAct { Id = $"{group}.{i}", Label = "Buy 25", Price = TacSimKitWords.Credits(price * 2500L), Command = "example", Names = "buys it" } },
                    });
                }
            }
            list.Draw(Data, rows, string.Empty);
        }
    }
}
#endif
