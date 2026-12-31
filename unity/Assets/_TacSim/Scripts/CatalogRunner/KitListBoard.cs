#if UNITY_EDITOR || TACSIM_CATALOG_RUNNER
using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>The list of the kit in all its states on one screen, to lay beside the board Kit-lists.</summary>
    internal static class KitListBoard
    {
        internal const string Title = "Lists and notices";
        private const float Left = 32f, Wide = 369f, Across = 389f, High = 320f, Upper = 153f, Lower = 552f;

        internal static void Lists(ScreenStage stage)
        {
            var board = KitBoard.Screen(stage, Title);
            var font = TacSimFonts.Base;
            var desk = new TacSimKitDesk(_ => { }, () => null);

            TacSimKitList List(int column, float y, string head, string title, float high = High)
            {
                float x = Left + column * Across;
                if (head != null)
                {
                    var caption = TacSimBarParts.Word(board, font, head, 11, FontStyle.Bold, TextAnchor.UpperLeft, TacSimPalette.TextSecondary);
                    TacSimKitWords.Stand(caption.rectTransform, x, y - 60f, Wide, 18f);
                }
                var box = TacSimBarParts.Box(board, "KitList");
                TacSimKitWords.Stand(box, x, y, Wide, high);
                var fill = box.gameObject.AddComponent<Image>();
                TacSimUiTheme.ApplyPanelChrome(fill, TacSimPalette.PanelSolid);
                fill.GetComponent<TacSimChrome>().Wear(new TacSimSkin(TacSimPalette.PanelSolid, TacSimPalette.Hairline));
                return new TacSimKitList(box, font, desk, () => { }) { Title = title };
            }
            TacSimKitRow Row(string name, string shop, string figure, string act = "Buy", string reason = null) => new TacSimKitRow
            {
                Key = name, Name = name, Second = shop, Figure = figure, Act = new TacSimAct { Label = act, Command = reason == null ? "example" : null, Reason = reason },
            };
            const string occator = "Occator Water & Propellant", margit = "Margit Søndergaard-Achebe";
            // The hour is the same on every computer.
            long read = new DateTimeOffset(new DateTime(2027, 1, 5, 7, 44, 0, DateTimeKind.Local)).ToUnixTimeSeconds();
            PortSectionView Data(string trouble = null, int total = 0) => new PortSectionView(PortSectionState.Data,
                total == 0 ? JsonNode.Parse("[]") : JsonNode.Parse($@"{{""rows"":[{{}},{{}},{{}},{{}}],""total"":{total},""truncated"":true}}"),
                JsonNode.Parse($@"{{""now_utc"":{read}}}"), old: trouble != null, trouble: trouble);
            const string noAnswer = "No answer from the game.", tooMany = "Too many requests. Wait a moment.";

            // The server did not say what is in the list.
            IReadOnlyList<TacSimKitRow> none = null;
            List(0, Upper, "LOADING", "Ice and fuel").Draw(PortSectionView.Loading, none, string.Empty);
            List(1, Upper, "NO ANSWER", "Ice and fuel").Draw(new PortSectionView(PortSectionState.NoAnswer, trouble: noAnswer), none, string.Empty);
            List(2, Upper, "REFUSED", "Sailing orders", 100f).Draw(new PortSectionView(PortSectionState.Refused, trouble: tooMany), none, string.Empty);
            List(2, Upper + 110f, null, "Sailing orders", 210f).Draw(new PortSectionView(PortSectionState.Refused, trouble:
                "No good goes by that name; the goods are metals, volatiles, structural_alloys, industrial_parts, propellant, provisions, instrument_boards, carbon_feedstock, metal_ore, ice_ore, carbon_ore, strategic_ore, torpedo, pd_box, decoy_canister, relay_blank."),
                none, string.Empty);
            List(3, Upper, "NOT FOR YOU · EMPTY", "Co-op treasury", 100f).Draw(PortSectionView.NotHere, none, string.Empty);
            List(3, Upper + 110f, null, "Asks", 100f).Draw(Data(), Array.Empty<TacSimKitRow>(), "Nothing is for sale.");
            List(3, Upper + 220f, null, "Asks", 100f).Draw(Data(), none, "Nothing is for sale.");

            List(0, Lower, "OUT OF DATE", "Ice and fuel").Draw(Data(noAnswer),
                new[] { Row("water ice", occator, "97 cr/t"), Row("reaction mass", occator, "40 cr/t"), Row("metal concentrate", margit, "200 cr/t") }, string.Empty);
            List(1, Lower, "CUT SHORT · A ROW WHOSE ACT IS OFF", "Whole port").Draw(Data(total: 16), new[]
            {
                Row("water ice", occator, "97 cr/t"), Row("surface rig, lease", occator, "1,400 cr", "Lease", "Occator leases its rigs into a bay docked at Ceres Freeport."),
                Row("anti-armor missiles, canistered, second series", "Belt Carriers' Cooperative", "1,240 cr"), Row("instrument boards", margit, "310 cr/t"),
            }, string.Empty);
            var two = new[] { Row("reaction mass", occator, "40 cr/t"), Row("metal concentrate", margit, "200 cr/t") };
            List(2, Lower, "A PAGE LOADING AT THE END", "Listings").Draw(Data(), two, string.Empty, page: new TacSimKitPage { Label = "Load more listings", IsOut = true });
            var many = Enumerable.Range(1, 8).SelectMany(_ => two).ToList();
            for (int i = 0; i < many.Count; i++) many[i] = Row(many[i].Name, many[i].Second, many[i].Figure);
            List(3, Lower, "A PAGE THAT FAILED AT THE END", "Listings", 200f).Draw(Data(), two, string.Empty, page: new TacSimKitPage { Label = "Load more listings", Failed = tooMany, Ask = () => { } });
            List(3, Lower + 210f, null, "A long list scrolls", 110f).Draw(Data(), many, string.Empty);
        }
    }
}
#endif
