#if UNITY_EDITOR || TACSIM_CATALOG_RUNNER
using System;
using System.Linq;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using TacSim.World;

namespace TacSim.Tests
{
    /// <summary>
    /// Every picture of the Unity client. <see cref="ScreenTests"/> holds their ids to `docs/interface/screens.json`.
    /// The player presses the buttons of the client where there are some, and a key's own call stands in for the key.
    /// </summary>
    internal static partial class ScreenPictures
    {
        private static Action<ScreenStage>[] Ways(params Action<ScreenStage>[] ways) => ways;
        private static Action<ScreenStage> Press(string label) => stage => stage.Press(label);
        /// <summary>A word of the panel bar or a row of the menu, by its name in the scene.</summary>
        private static Action<ScreenStage> Named(string button) => stage => stage.PressNamed(button);

        // ---- The parts around the windows -------------------------------------------------------------------

        private static readonly ScreenPicture[] Around =
        {
            new ScreenPicture { Id = "login", Room = null, At = "login", Words = "LOGIN TO MUSHD" },
            new ScreenPicture
            {
                // What the server says to a wrong password. The client asks over the network, which a picture never does.
                Id = "login-refused", Room = null, At = "login", Words = "invalid account or password",
                Go = Ways(stage => stage.Hud.SetLoginStatus("<color=#FF8877>invalid account or password</color>")),
            },
            new ScreenPicture
            {
                Id = "login-register", Room = null, At = "login", Words = "Please enter a Character Name",
                Go = Ways(stage => { stage.Type("Account Name", "ann"); stage.Type("Password", "example"); stage.Press("REGISTER ACCOUNT"); }),
            },
            new ScreenPicture
            {
                Id = "characters", Room = null, At = "login", Words = "ENTER WORLD AS  CORVA",
                Go = Ways(stage => stage.Hud.ShowCharacterPicker(new MushAuthSession
                {
                    Account = "ann",
                    Characters = { new MushCharacterSlot { Key = "7", Name = "Ann" }, new MushCharacterSlot { Key = "8", Name = "Bix" }, new MushCharacterSlot { Key = "9", Name = "Corva" } },
                })),
            },
            new ScreenPicture { Id = "main-log", At = "StationWalk", Words = "The quote board flickers." },
            new ScreenPicture { Id = "main-bridge", Room = "bridge", At = "ShipInteriorWalk", Words = "The helm is on the left" },
            new ScreenPicture { Id = "main-under-way", Room = "underWay", Before = OnTheFirstLeg, At = "ShipInteriorWalk", Words = "The helm is on the left" },
            new ScreenPicture
            {
                Id = "rig-progress", Room = "bridge", At = "ShipInteriorWalk", Words = "Rig 1: Mining carbon ore, cycle 2 of 4",
                // With a map of the site the client shows the ground, and the picture is of the deck.
                Before = stage => stage.Server.Frames.Remove("site.map"), Go = Ways(TwoRigsAtWork),
            },
            new ScreenPicture { Id = "main-simulator", Room = "simulator", At = "StationWalk", Words = "Eight pods stand in two rows" },
            new ScreenPicture
            {
                Id = "main-input", At = "StationWalk", Words = "say The berth is paid until Friday.",
                Go = Ways(stage => stage.Hud.ChatInputForTests.text = "say The berth is paid until Friday. Load the ore first, and then the crates."),
            },
            new ScreenPicture { Id = "main-palette", At = "palette", Words = "QUICK COMMAND & FAST-TRAVEL PALETTE", Go = Ways(Named("LogPalette")) },
            new ScreenPicture
            {
                Id = "main-palette-search", At = "palette", Words = "Send as typed: market",
                Go = Ways(Named("LogPalette"), stage => stage.Type("Type room, port", "market")),
            },
            new ScreenPicture { Id = "main-key-help", At = "keys", Words = "CONTROLS, KEYBINDS & CUSTOM MACROS", Go = Ways(Named("Nav_Help")) },
            new ScreenPicture
            {
                Id = "main-toasts", At = "StationWalk", Words = "Mail: 3 unread", Settle = 10,
                Go = Ways(stage => stage.Tell("mail_notice", JsonNode.Parse(@"{""unread"":3}"))),
            },
            new ScreenPicture { Id = "main-ask-confirm", At = "question", Words = "12 min left · Without an answer the game decides.", Go = Ways(stage => stage.Ask("confirm", Sealed), PressAnswer) },
            new ScreenPicture { Id = "main-ask-text", At = "question", Words = "Write an answer first.", Go = Ways(stage => stage.Ask("text", "Name this scene."), PressAnswer) },
            new ScreenPicture
            {
                Id = "main-disconnected", At = "login", Words = "Somebody signed in with this character elsewhere.",
                Go = Ways(stage => stage.Tell("disconnect", JsonNode.Parse(@"{""reason"":[{""text"":""Somebody signed in with this character elsewhere.""}]}"))),
            },
            new ScreenPicture { Id = "main-3d-station", At = "StationWalk", Words = "Restore HUD", Go = Ways(stage => stage.Hud.DisplayOptions.ToggleCinematicHudMode()) },
            new ScreenPicture { Id = "esc-menu", At = "menu", Words = "The menu pauses nothing.", Go = Ways(Named("Nav_Menu")) },
            new ScreenPicture
            {
                Id = "esc-menu-fight", Room = "simulator", At = "menu", Words = "Your unit goes to its mind; BOARD takes it back.",
                Go = Ways(Seat, Named("Nav_Menu"), Named("Menu_Quit")),
            },
            new ScreenPicture { Id = "bug-report", At = "report", Words = "WHAT HAPPENED?", Go = Ways(Named("Nav_Bug")) },
            new ScreenPicture { Id = "options-display", At = "options Display", Words = "WINDOW / SCREEN RESOLUTION", Go = Ways(Named("Nav_Menu"), Named("Menu_Options")) },
            new ScreenPicture { Id = "options-audio", At = "options Audio", Words = "MASTER VOLUME", Go = Ways(Named("Nav_Menu"), Named("Menu_Options"), Press("AUDIO MIXER")) },
            new ScreenPicture { Id = "options-camera", At = "options CameraAndHud", Words = "CAMERA ORBIT SENSITIVITY", Go = Ways(Named("Nav_Menu"), Named("Menu_Options"), Press("CAMERA & HUD")) },
            new ScreenPicture { Id = "directory-decks", At = "directory DeckDirectory", Words = "Dockmaster's Office", Go = Ways(Named("Nav_Nav")) },
            new ScreenPicture { Id = "directory-people", At = "directory RoomPresence", Words = "LIVE ROOM PRESENCE", Go = Ways(Named("Nav_Nav"), Press("ROOM CAST")) },
            new ScreenPicture { Id = "directory-operations", At = "directory ActiveOps", Words = "ACTIVE WAYFINDER TRAIL", Go = Ways(Named("Nav_Nav"), Press("ACTIVE OPS")) },
            new ScreenPicture { Id = "quests-log", At = "quests", Words = "QUESTS, PLANS AND CHARTERS", Go = Ways(Named("Nav_Journal")) },
            new ScreenPicture { Id = "quests-tracker-works", At = "StationWalk", Words = "Have 5 runs of metal ore milled", Before = OrderAtTheWorks, Go = Ways(Named(TacSimTrackerPanel.NextButton)) },
        };

        /// <summary>The last step of the tour is done, and the player goes on with an order that waits for its ore.</summary>
        private static void OrderAtTheWorks(ScreenStage stage) => stage.Server.Frames["tacsim.quests"] = JsonNode.Parse(@"{""schema"":1,""available"":[],""completed"":[],""active"":[
            {""key"":""tacsim.quests.guided_onboarding/quest.guide_04_return_haul"",""title"":""A Return Load for Ceres"",""category"":""guided"",""turn_in_name"":""Ilse Oduya-Brandt"",""ready_to_finish"":true,
             ""next_step"":""Turn in to Ilse Oduya-Brandt"",""next_room_entry"":""room.c05_registry"",""next_room_name"":""Registry & Co-op Desk"",""checkpoints"":[{""id"":""haul"",""title"":""Haul 20 tonnes of yard fittings"",""checked"":true}]},
            {""key"":""tacsim.quests.guided_onboarding/quest.dov_milling"",""title"":""Make your ore worth more"",""category"":""optional"",""turn_in_name"":""Dov Akintola"",""next_step"":""Have 5 runs of metal ore milled"",
             ""next_room_entry"":""room.c08_chandlery"",""next_room_name"":""Co-op Chandlery"",""checkpoints"":[
             {""id"":""mill"",""title"":""Have 5 runs of metal ore milled at the Freeport Works"",""room_entry"":""room.c08_chandlery"",""checked"":false,""live_ready"":false,""also_rooms"":[],
              ""progress"":{""have"":0,""need"":5,""pending"":5,""stage"":""supply""},""objective"":{""kind"":""works_order"",""market"":""ceres"",""recipe"":""metals"",""runs"":5}},
             {""id"":""sell"",""title"":""Sell 16 t of structural alloy at Ceres"",""room_entry"":""room.c07_exchange"",""checked"":false,""live_ready"":false,""also_rooms"":[],
              ""progress"":{""have"":0,""need"":16,""pending"":0,""stage"":null},""objective"":{""kind"":""market_sale"",""market"":""ceres"",""commodity"":""structural_alloys"",""quantity"":16}}]}]}");

        /// <summary>The player stands in the bay of their ship on a landing pad. One rig drills, and the other unloads.</summary>
        internal static void TwoRigsAtWork(ScreenStage stage)
        {
            var bay = stage.Parts["rooms"]["bridge"].Clone();
            bay["name"] = JsonNode.FromString("Salt Moth — Vehicle Bay");
            bay["ambient"]["ic_time"] = JsonNode.Parse(@"{""unix"":10600,""hour"":14,""minute"":20,""season"":""spring"",""time_of_day"":""day""}");
            bay["ambient"]["tacsim"].MergeObjectDelta(JsonNode.Parse(
                @"{""unit"":""tacsim.unit.dray_p"",""room"":""bay"",""class"":""Dray-P"",""port"":""ahuna_port"",""settled_pad"":true,""rigs"":[{""slot"":1,""state"":""out""},{""slot"":2,""state"":""bay""}]}"));
            stage.Tell("room", bay);
            stage.Push("tv.status", RecordedPortServer.RigProgressStatus(1, "out", RecordedPortServer.RigProgressCycle, hull: 200));
            stage.Push("tv.status", RecordedPortServer.RigProgressStatus(2, "bay", @"{""kind"":""unload"",""started_ic"":10300,""due_ic"":10900}", hull: 200));
        }

        /// <summary>The ship of the player is on her way, as `voyage_strip.json` has it.</summary>
        private static void OnTheFirstLeg(ScreenStage stage)
        {
            var ship = ScreenStage.Fixture("voyage_strip.json")["cases"].AsArray().Find(one => one.Str("name") == "on the first leg")["ship"].Clone();
            ship["hull_id"] = JsonNode.FromString("#200");
            ship["hull_name"] = JsonNode.FromString("Salt Moth");
            stage.Server.Frames["port.trade"]["ship"].MergeObjectDelta(ship);
        }

        // ---- The sheet, the mail, the charts and the minds --------------------------------------------------

        private static ScreenPicture Sheet(string id, string tab, string at, string words) =>
            new ScreenPicture { Id = id, At = $"sheet {at}", Words = words, Go = tab == null ? Ways(Named("Nav_Sheet")) : Ways(Named("Nav_Sheet"), Press(tab)) };

        private static readonly ScreenPicture[] Screens =
        {
            Sheet("sheet-pilot", null, "Pilot", "PILOT: Ann"),
            Sheet("sheet-ship", "SHIP & CARGO", "ShipCargo", "ACTIVE SAILING PLAN & BERTH REGISTRY"),
            Sheet("sheet-space-fit", "SPACE TACTICAL FIT", "SpaceFit", "HELD LOCK / TARGET"),
            Sheet("sheet-ground", "GROUND & ARENA RIGS", "GroundArena", "OOC SIMULATOR COMBAT RIG"),
            Sheet("unit-sections", "SHEET & CHASSIS", "RulesetAndUnit", "SECTIONS & FACETS"),
            new ScreenPicture { Id = "avatar-hair", At = "sheet Pilot", Words = "HAIRSTYLE", Go = Ways(Named("Nav_Sheet")) },
            new ScreenPicture { Id = "mail-inbox", At = "squad Mail", Words = "FOLDER: INBOX (3)", Go = Ways(Named("Nav_Social"), Press("MAIL")) },
            new ScreenPicture { Id = "mail-sent", At = "squad Mail", Words = "FOLDER: SENT", Go = Ways(Named("Nav_Social"), Press("MAIL"), Press("SENT")) },
            new ScreenPicture
            {
                Id = "mail-compose", At = "squad Mail", Words = "The berth is paid until Friday.",
                Go = Ways(Named("Nav_Social"), Press("MAIL"), stage => { stage.Type("Recipient pilot", "Bob"); stage.Type("Subject", "Your berth"); stage.Type("Message body", "The berth is paid until Friday."); }),
            },
            new ScreenPicture
            {
                Id = "mail-on-its-way", At = "squad Mail", Words = TacSimSocialAndMailModal.LetterOnItsWay,
                Go = Ways(Named("Nav_Social"), Press("MAIL"), stage => { stage.Type("Recipient pilot", "Bob"); stage.Type("Subject", "Your berth"); stage.Type("Message body", "The berth is paid until Friday."); }, Press("SEND IC MAIL")),
            },
            new ScreenPicture
            {
                Id = "mail-not-sent", At = "squad Mail", Words = "Enter a valid recipient name",
                Go = Ways(Named("Nav_Social"), Press("MAIL"), stage => stage.Type("Message body", "The berth is paid until Friday."), Press("SEND IC MAIL")),
            },
            new ScreenPicture { Id = "channels-list", At = "squad Channels", Words = "Mind the patrol at Kirkwood.", Go = Ways(Named("Nav_Social"), Press("CHANNELS")) },
            new ScreenPicture { Id = "who-list", At = "squad OnlineWho", Words = "Away until the evening", Go = Ways(Named("Nav_Social")) },
            new ScreenPicture { Id = "chart-sky", At = "chart", Words = "CORRIDOR DESTINATIONS", Go = Ways(Named("Nav_Map")) },
            new ScreenPicture { Id = "quarry-ground", At = "ground", Words = "PROSPECTING SITES", Go = Ways(Named("Nav_Map"), Press("GROUND [G]")) },
            new ScreenPicture
            {
                Id = "quarry-claims", At = "ground", Words = "The Registry at Ahuna Flank",
                Before = stage =>
                {
                    // The Registry of one site has that site alone.
                    var one = RecordedPortServer.Sample("port_operations.json");
                    foreach (string list in new[] { "rows", "sites" })
                    {
                        var ofSite = JsonNode.NewArray();
                        foreach (var row in one["claims"][list].AsArray().Where(row => row.Str("venue") == "ahuna")) ofSite.Add(row);
                        one["claims"][list] = ofSite;
                    }
                    stage.Server.Frames["port.operations site"] = one;
                },
                Go = Ways(Named("Nav_Map"), Press("GROUND [G]"), stage => stage.Hud.GroundChart.SelectSite("ahuna", string.Empty), Press("CLAIMS")),
            },
            new ScreenPicture { Id = "quarry-site", Room = "underWay", At = "PlanetarySurface", Words = "HOPPER:", Go = Ways(OnTheGround) },
            new ScreenPicture { Id = "mind-market", At = "minds Market", Words = "Drift Kestrel", Go = Ways(Named("Nav_Menu"), Named("Menu_Minds")) },
            new ScreenPicture { Id = "mind-buy", At = "minds Market", Words = "CONFIRM PAY", Go = Ways(Named("Nav_Menu"), Named("Menu_Minds"), Press("Pay Quote")) },
            new ScreenPicture
            {
                Id = "mind-market-closed", At = "minds Market", Words = "The mind market is not open here.",
                Before = stage =>
                {
                    stage.Server.Frames["mind.market"] = ScreenStage.Fixture("market/closed_market.json");
                    stage.Server.Frames["mind.holdings"] = ScreenStage.Fixture("market/closed_holdings.json");
                },
                Go = Ways(Named("Nav_Menu"), Named("Menu_Minds")),
            },
            new ScreenPicture { Id = "mind-workshop", At = "minds Workshop", Words = "ore runner", Go = Ways(Named("Nav_Menu"), Named("Menu_Minds"), Press("RHAI WORKSHOP")) },
            new ScreenPicture { Id = "mind-workshop-draft", At = "minds Workshop", Words = "Holds the line and falls back", Go = Ways(Named("Nav_Menu"), Named("Menu_Minds"), Press("RHAI WORKSHOP"), Press("night watch")) },
            new ScreenPicture { Id = "mind-trace", At = "minds LiveTrace", Words = "Enter a unit or ship #", Go = Ways(Named("Nav_Menu"), Named("Menu_Minds"), Press("LIVE MIND TRACE")) },
        };

        private static void OnTheGround(ScreenStage stage) => stage.Push("site.map", ScreenStage.Fixture("site/site_map.json"));

        // ---- The trade window -------------------------------------------------------------------------------

        private const string Board = "Trade board";

        private static ScreenPicture Trade(string id, string at, string words, string top, Action<ScreenStage> before, params string[] presses) => new ScreenPicture
        {
            Id = id, At = $"trade {at}", Words = words, Top = top, Before = before,
            // A tab goes by its name, since the quick bar has an act with the same words. So does a part of the row under the tabs.
            Go = new[] { Board }.Concat(presses).Select(one => one.StartsWith("TradeTab_") || one.StartsWith("Exchange") || one == TacSimTerminal.HelpName ? Named(one) : Press(one)).ToArray(),
        };

        private static ScreenPicture Works(string id, string words, string top, Action<ScreenStage> before, params string[] presses) =>
            Trade(id, "Industry", words, top, before, new[] { "TradeTab_Industry" }.Concat(presses).ToArray());

        private static ScreenPicture Jobs(string id, string words, Action<ScreenStage> before = null) => Trade(id, "Jobs", words, words, before, "TradeTab_Jobs");

        private static Action<ScreenStage> Take(string feed, string file, params string[] sections) => stage => stage.Take(feed, file, sections);

        /// <summary>A chartered hold is full of ore, and the quest wants metals.</summary>
        private static void FullHold(ScreenStage stage)
        {
            FullHoldFeed.Fill(stage.Server);
            stage.Server.Frames["tacsim.quests"] = FullHoldFeed.Quest();
        }

        private static readonly ScreenPicture[] TradeWindow =
        {
            Trade("trade-exchange", "Exchange", "for the quest: 5 t to buy", null, null),
            Trade("trade-exchange-whole-port", "Exchange", "Commodity Exchange", null, null, "ExchangeShopBtn", "ExchangeShopBtn_port"),
            Trade("trade-exchange-loading", "Exchange", "Loading...", null, stage => stage.Server.Silent = true),
            new ScreenPicture
            {
                Id = "trade-exchange-no-answer", At = "trade Exchange", Words = "No answer from the game.", Before = stage => stage.Server.Silent = true,
                Go = Ways(Press(Board), stage => stage.Pass(12_000)),
            },
            Trade("trade-exchange-empty", "Exchange", "Nothing is for sale.", null, stage =>
            {
                foreach (string key in new[] { "listings", "open_quotes", "market_bulletins" }) stage.Server.Frames["port.trade"][key] = JsonNode.NewArray();
                stage.Server.Frames["port.trade"]["ship"] = JsonNode.Null;
                // Nobody has more to read of nothing.
                stage.Server.Frames["port.trade"]["next_after"] = JsonNode.Null;
                foreach (string key in new[] { "my_listings", "my_orders" }) stage.Server.Frames["port.finance"][key] = NoRows();
            }),
            Trade("trade-exchange-full-hold", "Exchange", "Show what is aboard", null, FullHold),
            Trade("trade-listings", "History", "Choose what to sell", "[MY ASK #88]", null, "TradeTab_History", "Post Ask"),
            Trade("trade-listings-confirm", "History", "CONFIRM WITHDRAW", "[MY ASK #88]", null, "TradeTab_History", "WITHDRAW"),
            new ScreenPicture
            {
                Id = "trade-listings-refused", At = "trade History", Words = "Too many requests.",
                Go = Ways(Press(Board), stage => { stage.Server.Refusal = "Too many requests. Wait a moment."; stage.PressNamed("TradeTab_History"); }),
            },
            Trade("trade-history", "History", "24-WEEK HOUSE SERIES", null, null, "TradeTab_History"),
            Trade("trade-depth", "History", "[PUBLIC DEPTH", "[PUBLIC DEPTH", null, "TradeTab_History"),
            Trade("trade-debts", "History", "Debt #52", "Debt #52", null, "TradeTab_History"),
            Trade("trade-help", "Exchange", "The trade run in one paragraph", null, null, TacSimTerminal.HelpName),
            Trade("trade-jobs", "Jobs", "Haul 19", null, null, "TradeTab_Jobs"),
            Jobs("trade-jobs-work", "Haul 18"),
            Jobs("trade-jobs-crew", "Rook Adeyemi", Take("port.jobs", "port_jobs_crew.json", "crew_for_hire", "crew")),
            Jobs("trade-jobs-passengers", "Leila Mensah"),
            Jobs("trade-jobs-salvage", "[SALVAGE CLAIMS", stage =>
            {
                stage.Take("port.operations", "port_operations_salvage.json", "salvage");
                stage.Take("port.operations", "port_operations_used_hulls.json", "used_hulls");
            }),
            Works("trade-bay", "[SHIP BAY & ORDNANCE]", "[SHIP BAY & ORDNANCE]", Take("port.industry", "port_industry_bay.json", "bay", "orders")),
            Works("trade-bay-workshop", "[SHIP BAY & ORDNANCE]", "[SHIP BAY & ORDNANCE]", stage =>
            {
                stage.Server.Frames["port.industry hull_id"] = RecordedPortServer.Sample("port_industry_workshop.json");
                stage.Take("port.industry", "port_industry_workshop.json", "bay");
            }),
            Works("trade-works", "[WORKS & YARD]", "[WORKS & YARD]", null),
            Works("trade-works-quote", "What an order takes", "What an order takes", stage => stage.Server.Frames["port.industry recipe"] = RecordedPortServer.Sample("port_industry_recipe.json"), "QUOTE"),
            Works("trade-cores", "[GOVERNED CORE SHOP]", "[GOVERNED CORE SHOP]", stage =>
            {
                stage.Take("port.industry", "port_industry_core_shop.json", "core_shop");
                stage.Take("port.operations", "port_operations_end_user.json", "end_user");
            }, "Core Shop"),
            Works("trade-mind-berth", "[MIND ABOARD]", "[MIND ABOARD]", Take("port.fleet", "port_fleet_held.json", "hulls"), "Ship Mind"),
            Works("trade-refit", "[CO-OP YARD]", "[CO-OP YARD]", null, "Co-op Yard"),
            Works("trade-posture", "a mind flies her on RETURN.", "[POSTURE & CAPTIVES]", null, "Posture"),
            Works("trade-captives", "Yara has no way off this ground", "Cedar (#894)", Take("port.fleet", "port_fleet_captives.json", "captives"), "Posture"),
            Works("trade-atlas", "Cycle Route", null, null, "Atlas/Clock"),
            Works("trade-bench", "Win rate 19 of 30", "[PROVE #9]", null, "Mind Bench", "REPORT"),
            new ScreenPicture { Id = "trade-contacts", At = "world SignalContacts", Words = "SIGNAL PROPAGATION CONTACTS: 2", Go = Ways(Named(TacSimScenePill.Name), Press("CONTACTS")) },
            Works("trade-operations", "hold the refinery", null, null, "Operations"),
            Works("trade-advisors", "[PORT ATLAS", null, null, "Smelt/Routes"),
            Sailing("sailing-route", null, "CORRIDOR PORT:", null),
            Sailing("sailing-plan", Take("port.fleet", "port_fleet_plan.json", "hulls"), "Sailing plan of the", "Sailing plan of the"),
            Sailing("sailing-plan-held", Take("port.fleet", "port_fleet_held.json", "hulls"), "Sailing plan of the", "Sailing plan of the"),
            new ScreenPicture
            {
                Id = "sailing-under-way", Room = "underWay", At = "trade Sailing", Words = "Next due: nothing; the plan is done.", Go = Ways(Press("Sailing plan")),
                Before = stage => stage.AtSea("port_fleet_under_way.json", "The Salt Moth is under way; a passage is planned at a berth."),
            },
            Sailing("sailing-stopped", stage => stage.AtSea("port_fleet_stopped.json", "The Salt Moth is not at a berth."), "She can clear for no port from here.", null),
            Sailing("trade-journeys", stage =>
            {
                stage.Take("port.fleet", "port_fleet_under_way.json", "hulls");
                var hulls = stage.Server.Frames["port.fleet"]["hulls"];
                hulls["rows"].Add(RecordedPortServer.Sample("port_fleet_stopped.json")["hulls"]["rows"][0]);
                hulls["total"] = JsonNode.FromLong(hulls["rows"].Count);
            }, "Her passage stopped:", "The passage of the Passenger Moth"),
            Draft("sailing-draft", "port_plan.json", "Trade run"),
            Draft("sailing-draft-refused", "port_plan_refused.json", "Trade run"),
            new ScreenPicture { Id = "cargo-hold", At = "hold", Words = "CARGO HOLD & INVENTORY MANIFEST", Go = Ways(Named("Nav_Cargo")) },
            new ScreenPicture { Id = "cargo-locker", At = "hold", Words = "PORT LOCKER NOT OPEN", Go = Ways(Named("Nav_Cargo"), Press("PORT LOCKER")) },
            new ScreenPicture { Id = "cargo-hold-full", At = "hold", Words = "Sells here: 70.00cr/t", Before = FullHold, Go = Ways(Named("Nav_Cargo")) },
            new ScreenPicture { Id = "cargo-charter", At = "hold", Words = FullHoldFeed.StaysAboard, Before = FullHold, Go = Ways(Named("Nav_Cargo"), Press("PORT LOCKER")) },
            new ScreenPicture { Id = "coop-charter", At = "sheet ShipCargo", Words = "BUY HER OUT", Go = Ways(Named("Nav_Sheet"), Press("SHIP & CARGO")) },
            Trade("coop-treasury", "History", "MONEY SET ASIDE", null, null, "TradeTab_History", "Treasury"),
            Trade("coop-vaults", "History", "VAULTS", null, Take("port.finance", "port_finance_lost_ship.json", "vaults", "lots"), "TradeTab_History", "Assets", "Vaults"),
            Trade("coop-assets", "History", "sextant (#835)", null, Take("port.finance", "port_finance_assets.json", "assets"), "TradeTab_History", "Assets"),
            Trade("coop-loans", "History", "UNIT GRANTS", "UNIT GRANTS", Take("port.fleet", "port_fleet_grants.json", "unit_grants"), "TradeTab_History", "Assets"),
        };

        private static JsonNode NoRows() => JsonNode.Parse(@"{""rows"":[],""total"":0,""truncated"":false}");

        private static ScreenPicture Sailing(string id, Action<ScreenStage> before, string words, string top) => Trade(id, "Sailing", words, top, before, "TradeTab_Sailing");

        /// <summary>A run of orders that the player is about to file, and the server's check of it.</summary>
        private static ScreenPicture Draft(string id, string file, string words) => new ScreenPicture
        {
            Id = id, At = "trade Sailing", Words = words, Top = words,
            Go = Ways(Press(Board), Named("TradeTab_Sailing"), stage =>
            {
                var frame = RecordedPortServer.Sample(file);
                stage.Hud.PlanDraft.Start("Trade run", frame["orders"].AsArray().Select(row => $"+ship/order {row.Str("typed_text")}").ToList());
                frame["act"] = JsonNode.FromString("check");
                frame["filed"] = JsonNode.FromBool(false);
                stage.Push("port.plan", frame);
            }),
        };

        // ---- The other windows ------------------------------------------------------------------------------

        private static ScreenPicture World(string id, string tab, SceneIntelTab at, string words, Action<ScreenStage> before = null, params string[] presses) => new ScreenPicture
        {
            Id = id, At = $"world {at}", Words = words, Before = before,
            Go = new[] { tab }.Concat(presses).Select(label => Press(label)).Prepend(Named(TacSimScenePill.Name)).ToArray(),
        };

        private static ScreenPicture Squad(string id, string tab, SocialModalTab at, string words, string top = null, Action<ScreenStage> before = null, params string[] presses) => new ScreenPicture
        {
            Id = id, At = $"squad {at}", Words = words, Top = top, Before = before,
            Go = new[] { tab }.Concat(presses).Select(label => Press(label)).Prepend(Named("Nav_Social")).ToArray(),
        };

        private static readonly ScreenPicture[] Desks =
        {
            World("world-factions", "FACTIONS", SceneIntelTab.FactionsClocks, "Belt Carriers' Cooperative"),
            World("world-factions-dossier", "FACTIONS", SceneIntelTab.FactionsClocks, "DOCK GUILD — DOSSIER", null, "Dock Guild"),
            World("world-territory", "CHRONICLE", SceneIntelTab.TerritoryChronicle, "CORRIDOR TERRITORY HOLDINGS"),
            World("world-isidis", "CHRONICLE", SceneIntelTab.TerritoryChronicle, "ISIDIS CONCESSION OPERATION", Take("port.network", "port_network_isidis.json", "isidis_operation")),
            World("world-compliance", "RECORD", SceneIntelTab.RecordTickets, "It costs 2500.00cr, once.", Take("port.operations", "port_operations_end_user.json", "end_user")),
            World("world-ticket", "RECORD", SceneIntelTab.RecordTickets, "The mast lamp is out.", null, "#1 [REQ]"),
            new ScreenPicture { Id = "world-scene", At = "world RpScene", Words = "TURN ORDER PARTICIPANTS", Go = Ways(Named(TacSimScenePill.Name)) },
            World("world-intel", "INTEL & NPC", SceneIntelTab.NpcIntel, "INFORMANT INTEL LOG"),
            World("world-site-builder", "BUILD", SceneIntelTab.SiteBuilder, "SITE BUILDER PROPOSALS"),
            World("world-site-proposal", "BUILD", SceneIntelTab.SiteBuilder, "A pond", null, "READ IT"),
            Squad("squad-party", "PARTY", SocialModalTab.PartySquad, "Wrecking Crew"),
            Squad("squad-party-confirm", "PARTY", SocialModalTab.PartySquad, "CONFIRM", null, null, "DISBAND"),
            Squad("squad-party-empty", "PARTY", SocialModalTab.PartySquad, "You are not in a party.", null, stage =>
            {
                foreach (string key in new[] { "parties", "invitations" }) stage.Server.Frames["party"][key] = NoRows();
            }),
            Squad("squad-quarters", "QUARTERS", SocialModalTab.QuartersRelay, "QUARTERS & GUEST ACCESS"),
            Squad("squad-relay", "QUARTERS", SocialModalTab.QuartersRelay, "CORRIDOR RELAY BOARD", "CORRIDOR RELAY BOARD", Take("port.network", "port_network_foundry.json", "relay_foundry", "relay_fleet")),
            Squad("squad-travel", "TRAVEL", SocialModalTab.TravelWatch, "CHECKPOINT WATCH & INTERCEPTION"),
            Squad("squad-seats", "ORDERS", SocialModalTab.SeatsOrders, "PROXY SEATS & CREW CALL"),
            Squad("squad-law", "LOG/LAW", SocialModalTab.LogAndLaw, "CUSTOMS & RESTRICTED-GOODS RECEIPTS", null, Take("port.network", "port_network_law.json", "law_receipts")),
            World("squad-field", "FIELD & RIGS", SceneIntelTab.FieldRigs, "TACTICAL GROUND FIELD & ROE", Take("port.operations", "port_operations_field.json", "rigs", "active_fields", "claims")),
            new ScreenPicture { Id = "simulator-lobby", Room = "simulator", At = "simulator", Words = "OPEN PODS (SIM START)", Go = Ways(stage => stage.Hud.Overlays.ShowArenaLobbyModal(true)) },
            new ScreenPicture { Id = "simulator-matches", Room = "simulator", At = "simulator", Words = "LAST MATCHES", Go = Ways(stage => stage.Hud.Overlays.ShowArenaLobbyModal(true), Press("HISTORY")) },
            new ScreenPicture { Id = "cockpit-seat", Room = "simulator", At = "SimulatorArena", Words = "LIVE MATCH", Go = Ways(Seat) },
            new ScreenPicture
            {
                // It plays by itself, so the line on the keyframes is another one in the next moment.
                Id = "replay-match", Room = "simulator", At = "replay", Words = "vs BLUE",
                Go = Ways(stage =>
                {
                    stage.Server.Frames["arena.replay"] = ScreenStage.Fixture("replay/replay.json");
                    stage.Push("arena.replay", ScreenStage.Fixture("replay/replay_window.json"));
                    stage.Push("arena.map", ScreenStage.Fixture("cockpit/arena_map.json"));
                }),
            },
            new ScreenPicture { Id = "space-bridge", Room = "underWay", Before = InSpace, At = "ShipHelmSeated", Words = "TAC STATUS", Go = Ways(Press("Take helm")) },
            Approach("space-approach-site", "Ahuna Flank"),
            Approach("space-approach-port", "Stickney Yards"),
            new ScreenPicture
            {
                Id = "space-docking", Room = "underWay", Before = InSpace, At = "docking", Words = "6-DOF BOW COLLAR ALIGNMENT",
                Go = Ways(Press("Take helm"), stage => stage.Push("space.docking", ScreenStage.Fixture("space/space_docking.json"))),
            },
        };

        /// <summary>The view from outside the ship, at the end of her passage from Ceres.</summary>
        private static ScreenPicture Approach(string id, string port) => new ScreenPicture
        {
            Id = id, Room = "underWay", At = "ShipHelmSeated", Words = $"FINAL APPROACH (95%)  ·  {port}", Go = Ways(Press("Take helm")),
            Before = stage =>
            {
                OnTheFirstLeg(stage);
                var voyage = stage.Server.Frames["port.trade"]["ship"]["voyage"];
                voyage["destination"] = JsonNode.FromString(port);
                voyage["leg"] = voyage["legs"] = JsonNode.FromLong(1);
                voyage["progress_permille"] = JsonNode.FromLong(950);
                // So long that she comes no nearer while the picture is taken.
                voyage["eta_real_seconds"] = JsonNode.FromLong(3600);
            },
        };

        private static void InSpace(ScreenStage stage)
        {
            foreach (string name in new[] { "cockpit", "holotank" }) stage.Server.Frames[$"space.{name}"] = ScreenStage.Fixture($"space/space_{name}.json");
        }

        /// <summary>The player sits in a tank of the simulator.</summary>
        private static void Seat(ScreenStage stage)
        {
            stage.Push("arena.map", ScreenStage.Fixture("cockpit/arena_map.json"));
            stage.Push("arena.cockpit", ScreenStage.Fixture("cockpit/cockpit_frame.json"));
        }

        // ---- The Content Studio -----------------------------------------------------------------------------

        private static void OpenStudio(ScreenStage stage) => stage.Studio.SetStudioOpen(true);

        private static ScreenPicture Studio(string id, ContentStudioTab tab, string label, string words) => new ScreenPicture
        {
            Id = id, At = $"studio {tab}", Words = words,
            // The studio opens with its people, and by a key alone.
            Go = tab == ContentStudioTab.Npcs ? Ways(OpenStudio) : Ways(OpenStudio, Press(label)),
        };

        private static readonly ScreenPicture[] StudioWindow =
        {
            Studio("studio-stations", ContentStudioTab.Stations, "Stations", "[Hub Station]"),
            Studio("studio-npcs", ContentStudioTab.Npcs, "NPCs & Cast", "Dov Akintola"),
            Studio("studio-quests", ContentStudioTab.Quests, "Quests", "Quest Prerequisite"),
            Studio("studio-units", ContentStudioTab.Units, "Ships & Units", "Dray-class bulk hauler"),
            Studio("studio-looks", ContentStudioTab.Looks, "Looks & Dolls", "Top Template"),
            Studio("studio-components", ContentStudioTab.Components, "Components", "DRAY & DRAY-P HOLD UTILIZATION"),
            Studio("studio-corridor", ContentStudioTab.Corridor, "Corridor", "Solar Corridor Ports & Routes"),
            Studio("studio-workspace", ContentStudioTab.Workspace, "Workspace", "Source Tree Workspace & Audit"),
        };

        public static readonly ScreenPicture[] All = Around.Concat(Screens).Concat(TradeWindow).Concat(Desks).Concat(StudioWindow)
            .Concat(LogPictures()).Concat(PlacePictures()).Concat(OfferPictures()).Concat(PeoplePictures()).Concat(ActPictures()).Concat(KitPictures())
            .Concat(PanelPictures()).Concat(TalkPictures()).Concat(AskPictures()).Concat(QuestPictures()).Concat(JournalPictures()).Concat(TrackerPictures())
            .Concat(SalePictures()).Concat(HoldPictures()).Concat(SpreadsPictures()).Concat(CallPictures()).Concat(TabsPictures()).ToArray();
    }
}
#endif
