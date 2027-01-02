#if UNITY_EDITOR || TACSIM_CATALOG_RUNNER
using System;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// The side panel with a sample of each of its blocks: three panels on one screen, and a talk in its place in the client. The words
    /// are those of the game, with some that are longer than any it has.
    /// </summary>
    internal static class KitPanelBoard
    {
        internal const string Title = "The side panel, its blocks and its field";
        private const string Rosalind = "Rosalind Qureshi-Mbeki";
        private const string Topic = "Ask about survey work";

        /// <summary>What the words of a refusal look like that names all goods.</summary>
        private const string LongRefusal = "No good goes by that name; the goods are metals, volatiles, structural_alloys, industrial_parts, propellant, provisions, instrument_boards, carbon_feedstock, metal_ore, ice_ore.";

        internal static void Panels(ScreenStage stage)
        {
            var board = KitBoard.Screen(stage, Title);
            var pages = new Func<TacSimPanelPage>[] { Quest, () => Talk(isShort: false), Desk };
            for (int i = 0; i < pages.Length; i++)
            {
                // A panel stands at the right edge of what it is in.
                var part = TacSimBarParts.Box(board, $"Part{i}");
                float right = 20f + (i + 1) * 520f;
                TacSimBarParts.Place(part, Vector2.zero, new Vector2(0f, 1f), new Vector2(right - 520f, 0f), new Vector2(right + TacSimFrameLayout.SideMargin, 0f));
                var host = new TacSimSidePanels();
                TacSimSidePanel panel = null;
                var desk = new TacSimKitDesk(_ => { }, () => null, () => panel.IsOpen);
                panel = new TacSimSidePanel(part, $"KitPanel{i}", TacSimFonts.Base, host, desk);
                panel.Show(pages[i]);
                host.Follow(onFoot: false);
            }
        }

        private static TacSimAct Act(string id, string label, TacSimKitKind kind = TacSimKitKind.Normal, string price = null, string names = null, string reason = null) => new TacSimAct
        {
            Id = id, Label = label, Kind = kind, Price = price, Names = names, Reason = reason, Command = reason == null ? "example" : null,
        };

        private static TacSimAct Opens(string id, string label, TacSimKitKind kind = TacSimKitKind.Normal) => new TacSimAct { Id = id, Label = label, Kind = kind, Local = () => { } };

        // ---- A quest in hand: the head with all its rows, closing words, amounts in a card, and an act that waits ------------------

        internal const string Abandon = "Abandon quest";

        private static TacSimPanelPage Quest() => new TacSimPanelPage
        {
            Key = "quest:return_haul",
            Head = new TacSimPanelHead
            {
                Accent = TacSimPanelAccent.Amber, Kicker = "In hand · guided tour, step 8 of 8", Mark = TacSimMark.TurnIn,
                Title = "A Return Load for Ceres: yard fittings from Stickney", Line = "From Jonas Achterberg-Nkemelu · Turn in to: Ilse Oduya-Brandt",
                Ticks = (8, 8, false), BackTo = "Journal", Back = () => { }, Next = "Quest 1 of 2", GoNext = () => { },
            },
            Body = column =>
            {
                column.Band(TacSimPanelTone.Done, "Jonas signs off on your metals delivery at Kasei Receiving. You have completed your first interplanetary freight leg, and Stickney has return cargo waiting for Ceres.");
                column.Words("Never fly home with an empty hold. Stickney Yards sells yard fittings (industrial parts, 520 cr/t, 2.3 m³/t) that Ship's stores in the Co-op Chandlery back on Ceres buys at 600 cr/t. " +
                    "Accept this first: only what you buy after that counts.");
                column.Label("Still to pay");
                column.Amounts(new (string, string, bool, Color?)[]
                {
                    ("20 t yard fittings", "10,400 cr", true, null), ("30 t reaction mass for the flight home", "1,200 cr", true, null), ("Your account", "9,350 cr", true, TacSimPalette.Red),
                }, inCard: true);
                column.Words("Guided Tour Complete (8/8) + Full Corridor Captain recognition (+10 trust, +5 disposition with Ilse Oduya-Brandt)", TacSimPanelInk.Small, lead: "Reward");
                column.Rule();
                column.Words("Optional. You can abandon and restart it at any time.", TacSimPanelInk.Muted);
            },
            Foot = column =>
            {
                column.Line("You are not at the Registry & Co-op Desk of Ceres Freeport.", TacSimKitLine.Tone.Refused);
                column.Acts(TacSimActRow.FirstWide, TacSimKitButton.Primary, Act("quest:verify", "Verify and turn in", TacSimKitKind.Ready), Opens("quest:way", "Show route", TacSimKitKind.Way));
                var abandon = Act("quest:abandon", Abandon, TacSimKitKind.Destructive, names: "abandons A Return Load for Ceres. You can take it again at any time");
                abandon.Asks = "Confirm abandon";
                column.Acts(TacSimActRow.Even, TacSimKitButton.Normal, Opens("quest:track", "Track on HUD"), abandon);
            },
        };

        // ---- A talk: the newest at the foot, live acts, and an act that is off --------------------------------------------------------

        internal static TacSimPanelPage Talk(bool isShort) => new TacSimPanelPage
        {
            Key = "talk:rosalind", PersonId = "#803", HangsFromFoot = true, EndsWithRoom = true,
            Head = new TacSimPanelHead { Accent = TacSimPanelAccent.Cyan, Kicker = "Talk", Title = Rosalind, Line = "Occator Water & Propellant's factor on the Exchange floor" },
            Body = column =>
            {
                column.Words($"Speak directly with <b>{Rosalind}</b>. Type a question below or choose a topic.", isMarkup: true);
                if (isShort) return;
                column.Words("What does a tonne of ice bring at Stickney today, and is it worth the flight with half a hold?", TacSimPanelInk.Asked);
                column.Words("says, “More than here, and less than they tell you at the bar. Work it out with the fuel for both ways, and then ask me again. Nobody in this hall will do that sum for you, captain.”", TacSimPanelInk.Said, lead: Rosalind);
                column.Words(Topic, TacSimPanelInk.Asked);
                column.Words("says, “Work first: the survey board shows Occator's commissions. Only completed, paid work earns standing with Occator, and with me.”", TacSimPanelInk.Said, lead: Rosalind);
                column.Words("Ask about volatiles & fuel", TacSimPanelInk.Asked);
                column.Words($"{Rosalind} is thinking...", TacSimPanelInk.Waiting);
            },
            Acts = column =>
            {
                column.Quest(new TacSimPanelQuest
                {
                    Id = "refit", Title = isShort ? "Refit the Dray for Surface Mining" : "Refit the Dray for Surface Mining, and bring the papers", Mark = TacSimMark.TurnIn,
                    Line = "Guided tour, step 2 of 8 · Turn in here", Ready = isShort ? null : "12 t in the hold, clear it first", IsReadyShort = true,
                    Open = Opens("refit:open", "Open quest", TacSimKitKind.Way), Next = isShort ? null : Opens("refit:next", "Clear the hold"),
                });
                column.Label("At this counter");
                column.Acts(TacSimActRow.Even, TacSimKitButton.Wide, Act("fuel:buy", "Top up 5 t reaction mass", price: "200 cr", names: "buys 5 t reaction mass at Ice and fuel for 200 cr"));
                column.Acts(TacSimActRow.Even, TacSimKitButton.Wide, Act("ice:buy", isShort ? "Buy 10 t water ice" : "Sell 30 t metal concentrate from the hold of the Drift Barge 31 at Ice and fuel",
                    price: isShort ? "970 cr" : "+8,400 cr", names: "buys 10 t water ice at Ice and fuel for 970 cr"));
                column.Label("Desk");
                column.Acts(TacSimActRow.Even, TacSimKitButton.Wide, Act("license:buy", "Buy a prospecting license, 7 days", price: "2,500 cr", names: "pays 2,500 cr for 7 days (168 game days) of the prospecting license."));
                column.Acts(TacSimActRow.Even, TacSimKitButton.Wide, Act("rig:lease", "Lease a surface rig", price: "1,400 cr + 5,000 cr deposit",
                    reason: "The Drift Barge 31 has no vehicle bay; +coop/refit prospector at the Co-op office in Ceres Freeport fits one."));
                column.Acts(TacSimActRow.Even, TacSimKitButton.Wide, Opens("shop:ice", "Open shop: Ice and fuel"), Opens("chart", "Ground chart"));
            },
            Foot = column =>
            {
                column.Label("Topics");
                column.Acts(TacSimActRow.Even, TacSimKitButton.Wide, Opens("topic:0", "Ask about volatiles & fuel"), Opens("topic:1", Topic));
            },
            Field = new TacSimKitFieldLook { Hint = "Ask Rosalind something", KeepsKeys = true },
        };

        // ---- A desk: the tabs, rows of amounts, a name that was refused, and names that have no room beside each other -------------------

        private static TacSimKitField _name;

        private static TacSimPanelPage Desk() => new TacSimPanelPage
        {
            Key = "desk:coop", EndsWithRoom = true,
            Head = new TacSimPanelHead
            {
                Accent = TacSimPanelAccent.Amber, Kicker = "First papers at the Registry", Title = "First Captain charter", Line = "Registry & Co-op Desk, Ceres Freeport", IsDone = true,
                Tabs = new[] { ("In progress", 3), ("Available here", 0), ("Completed", 12) }, Tab = 0, PickTab = _ => { },
            },
            Body = column =>
            {
                column.Band(TacSimPanelTone.Trouble, "Your charter lapsed on Tue 5 Jan, 21:30: the ship did not leave for 7 real days. The ship went back to the Co-op.");
                column.Band(TacSimPanelTone.Note, "The Co-op offers you another one.");
                column.Amounts(new (string, string, bool, Color?)[]
                {
                    ("Stake paid into your account", "25,000 cr", true, TacSimPalette.Green), ("Co-op share of your trading margin", "a quarter, until buyout", false, null), ("Charter lapses", "after 7 real days without a departure", false, null),
                    ("Where the papers of the ship are kept until the buyout is paid", "Registry of Claims, Belt Mirror, Ceres Freeport", false, null),
                });
                _name = _name != null && _name.Root != null ? _name : new TacSimKitField(null, "KitName", TacSimFonts.Base, () => null);
                float high = _name.LayOut(new TacSimKitFieldLook
                {
                    Caption = "Ship name", IsName = true, Words = "Drift Barge 31", Under = "No other ship may have it.", Refused = LongRefusal, Beside = Opens("name:roll", "Roll a name"),
                }, column.Width);
                column.Put(_name.Root, high);
            },
            Foot = column =>
            {
                column.Acts(TacSimActRow.Even, TacSimKitButton.Primary, Act("coop:sign", "Sign on as Drift Barge 31", TacSimKitKind.Quest));
                column.Acts(TacSimActRow.Even, TacSimKitButton.Wide, Act("coop:terms", "Read the full terms", reason: "The charter is on another desk now."), Opens("coop:yard", "Show the Co-op yard"));
                column.Acts(TacSimActRow.Even, TacSimKitButton.Wide, Opens("coop:walk", "Walk to your ship in the Visiting berth gallery · 3 rooms"), Opens("coop:fuel", "Fuel and cargo at the Exchange"));
            },
            Field = new TacSimKitFieldLook { Hint = "Ask the desk something", Words = "How long is the charter?" },
        };
    }
}
#endif
