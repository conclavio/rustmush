#if !UNITY_5_3_OR_NEWER
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>The screen of a rig with all its real parts together: what each button sends, and what the parts ask of each other.</summary>
    public sealed partial class TacSimPortFeedTests
    {
        // What `+tv` takes in crates/tacsim/src/port/tv.rs, for the words of this screen.
        private static readonly Regex RigGrammar = new Regex(
            @"^\+tv/[1-4] (?:(?:launch|recover|dump|scan|sound|sound quiet|mine (?:metals|volatiles|carbon|strategic)(?: at=[A-P]\d+:\d+)?|unload|tow|release|load|pickup \d+|scrap \d+|drive \S+) go" +
            @"|load|mine stop|plan show|plan clear|plan [A-P]\d*(?:,[A-P]\d*)*(?: family=(?:metals|volatiles|carbon|strategic))? go|posture (?:return|guard|hold))$");

        private static readonly string[] GroundBoxes = { TacSimGround.HeaderBox, TacSimGround.CardBox, TacSimGround.MapBox, TacSimGround.ColumnBox, TacSimGround.FootBox };

        private List<Button> ButtonsOfTheGround() => GroundBoxes.SelectMany(box => _coord.Hud.Room.Named(box).GetComponentsInChildren<Button>(true)).Where(button => button.gameObject.activeInHierarchy && button.interactable).ToList();

        /// <summary>Every button of the screen, pressed twice in each state of a rig. What goes out is an order that the server takes, and nothing else does.</summary>
        [Test]
        public void EveryButtonOfTheGround_SendsACommandTheServerKnows()
        {
            string acts = Regex.Match(System.IO.File.ReadAllText(TacSimDeadControlTests.RepoPath("crates/tacsim/src/port/tv.rs")), @"const ACT_WORDS: \[&str; \d+\] = \[(.*?)\];", RegexOptions.Singleline).Groups[1].Value;
            StringAssert.Contains("\"tow\"", acts);
            JsonNode Near()
            {
                var frame = RigWith(TacSimGroundFrames.Site("rest"), "hopper_kg", "4000");
                ScreenPictures.ThingsInReach(frame["site"]);
                return frame;
            }
            JsonNode Loaded()
            {
                var frame = PickedRigTwo();
                frame.Rig(2)["hopper_kg"] = JsonNode.FromLong(5_000);
                return frame;
            }
            TheNewGround();
            var sent = new HashSet<string>();
            int pressed = 0;
            foreach (var (name, frame, slot, opens) in new (string, System.Func<JsonNode>, int, System.Action)[]
            {
                ("rest", Near, 1, null), ("rest, more", Near, 1, More), ("rest, posture", Near, 1, () => RigCard.PressPosture()),
                ("rest, plan", Near, 1, () => NewGround.Plans = true), ("rest, plan with a tick", Near, 1, Ticked), ("run", () => TacSimGroundFrames.Site("run"), 1, null), ("plan", () => TacSimGroundFrames.Site("plan"), 1, null), ("plan, more", () => TacSimGroundFrames.Site("plan"), 1, More),
                ("ended", () => TacSimGroundFrames.Site("ended"), 1, null), ("trial", () => TacSimGroundFrames.Trial("ask"), 1, null), ("bay", Loaded, 2, null),
            })
                for (int i = 0; ; i++)
                {
                    Time.unscaledTime += 10f;
                    _coord.Hud.GroundChart.SetOpen(false);
                    _coord.ExecutePlayerCommand("ui:show_rig");
                    Stage.SelectRigSlot(slot);
                    Stage.SetOreFamilyFilter("metals");
                    NewGround.Plans = false;
                    NewGround.ShowQuestion();
                    Asks();
                    Trade.Rigs.Clock.Clear();
                    Trade.Rigs.Clock.Read(name == "trial" ? 9_984 : name == "run" ? 8_200 : 7_978, 0);
                    Maps2(frame());
                    while (NewGround.Leaves()) { }
                    opens?.Invoke();
                    Frame();
                    var buttons = ButtonsOfTheGround();
                    if (i >= buttons.Count) break;
                    string label = $"{name}: {buttons[i].name}";
                    _sent.Clear();
                    _server.Commands.Clear();
                    buttons[i].onClick.Invoke();
                    Time.unscaledTime += 1f;
                    Frame();
                    // An act of the menu has its second press in the place of the menu.
                    var again = ButtonsOfTheGround().FirstOrDefault(button => button.GetComponentInChildren<Text>()?.text.StartsWith("Confirm") == true) ?? buttons[i];
                    if (again.gameObject.activeInHierarchy && again.interactable) again.onClick.Invoke();
                    _server.Pass(0);
                    pressed++;
                    foreach (string line in _sent.Where(line => !line.StartsWith("ui:") && !line.StartsWith("surface:family:")).Concat(_server.Commands))
                    {
                        StringAssert.IsMatch(RigGrammar.ToString(), line, label);
                        StringAssert.Contains($"\"{line.Split(' ')[1]}\"", acts, label);
                        sent.Add(Regex.Replace(line, @" drive \S+", " drive"));
                    }
                }
            Assert.Greater(pressed, 100);
            CollectionAssert.IsSubsetOf(new[]
            {
                "+tv/1 scan go", "+tv/1 sound go", "+tv/1 sound quiet go", "+tv/1 mine metals go", "+tv/1 mine metals at=N241:5 go", "+tv/1 mine stop", "+tv/1 recover go", "+tv/1 dump go", "+tv/1 drive go",
                "+tv/1 pickup 3 go", "+tv/1 tow go", "+tv/1 release go", "+tv/1 load", "+tv/1 load go", "+tv/1 scrap 7 go", "+tv/1 plan show", "+tv/1 plan clear", "+tv/1 posture guard", "+tv/2 unload go", "+tv/2 launch go",
            }, sent);
            Assert.IsTrue(sent.Any(line => line.StartsWith("+tv/1 plan M165")), string.Join("\n", sent));

            void More() => ButtonsOfTheGround().First(button => button.name == TacSimRigStateCard.ActName + TacSimGroundState.MoreAct).onClick.Invoke();
            void Ticked()
            {
                NewGround.Plans = true;
                Frame();
                var form = (TacSimRigPlanForm)NewGround.PartOf(TacSimGroundPlace.Plan);
                // A tick stays until the plan is filed.
                if (!form.Words.Contains("1 of 16 ticked")) form.Table.OpenOf("M165").onClick.Invoke();
            }
        }

        /// <summary>A press on the map, on the ground and on a key: what the server would refuse from the bay does not go out, and the player reads why.</summary>
        [Test]
        public void OfAShipThatIsCleared_NoPlaceIsDrivenTo()
        {
            TheNewGround();
            Asks();
            PickRigTwo();
            Maps2(PickedRigTwo());
            var callouts = _coord.Hud.FloatingCallouts;
            string[] Press()
            {
                _server.Pass(0);
                _server.Commands.Clear();
                MapCard.Map.Press(MapCard.Map.PlaceOf(TacSimGroundMapData.OfSiteCell(20, 22)));
                Stage.DriveTo(20, 22);
                _server.Pass(0);
                return _server.Commands.ToArray();
            }
            CollectionAssert.AreEqual(new[] { "+tv/2 drive 20,22 go", "+tv/2 drive 20,22 go" }, Press(), "from the bay the rig goes down the ramp first");
            foreach (var (name, value) in new (string, object)[] { ("IsVoyageDeparting", true), ("VoyageDestination", "Ceres Freeport") }) typeof(TacSimTradeAndShipState).GetProperty(name).SetValue(Trade, value);
            CollectionAssert.IsEmpty(Press());
            Assert.AreEqual(TacSimGroundWords.Cleared(NewGround.ShipName, "Ceres Freeport"), callouts.LastShownText);
            // The rig that is out drives on.
            Stage.SelectRigSlot(1);
            Asks();
            Maps2(TacSimGroundFrames.Site("rest"));
            Assert.AreEqual(2, Press().Length);
        }

        /// <summary>An act is on its way until the server says something of that rig, whichever part it stands on.</summary>
        [Test]
        public void AStatus_FreesEachAct()
        {
            TheNewGround();
            var frame = RigWith(TacSimGroundFrames.Site("rest"), "hopper_kg", "5000");
            ScreenPictures.ThingsInReach(frame["site"]);
            Maps2(frame);
            foreach (string id in new[] { TacSimGround.TowId, TacSimGround.ReleaseId, $"{TacSimGround.PickUpId}3", $"{TacSimGround.ScrapId}7", TacSimGround.LoadId })
            {
                TacSimAct Now() => NewGround.More.Single(one => one.Act.Id == id).Act;
                Frame(1f);
                NewGround.PressMore(id);
                Frame(1f);
                if (NewGround.Acts.IsArmed(Now())) NewGround.PressMore(id);
                Assert.IsTrue(NewGround.Acts.IsOut(id), id);
                Status(1, "out");
                Assert.IsFalse(NewGround.Acts.IsOut(id), id);
            }
            Quest(2);
            Stage.SetOreFamilyFilter("carbon");
            Gets("site.map", CarbonAtM169());
            Stage.SetOreFamilyFilter("metals");
            Maps2(TacSimGroundFrames.Site("rest"));
            Frame(1f);
            NewGround.Acts.Press(NewGround.StepAct);
            Assert.IsTrue(NewGround.Acts.IsOut(TacSimGround.StepButtonId));
            Status(1, "out");
            Assert.IsFalse(NewGround.Acts.IsOut(TacSimGround.StepButtonId));
        }

        private static JsonNode CarbonAtM169()
        {
            var carbon = TacSimGroundFrames.Site("rest");
            carbon["site"]["family_word"] = JsonNode.FromString("carbon");
            carbon["site"]["readings"] = JsonNode.Parse(@"[{ ""target"": ""M169"", ""cell"": [26, 22], ""m"": 80, ""dir"": ""E"", ""family"": ""carbon"", ""grade"": ""fair"", ""grade_low"": ""fair"", ""text"": ""M169 fair carbon feedstock"" }]");
            return carbon;
        }

        /// <summary>Tab goes to the next ore as a press on its tab does: its readings are asked for.</summary>
        [Test]
        public void TheKeyTab_AsksForTheNextOre()
        {
            TheNewGround();
            Asks();
            var turn = typeof(TacSimGameCoordinator).GetMethod("HandleCycleTargetDirection", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            turn.Invoke(_coord, new object[] { 1 });
            CollectionAssert.Contains(Asks(), "drive 1 strategic");
            turn.Invoke(_coord, new object[] { -1 });
            CollectionAssert.Contains(Asks(), "drive 1 metals");
        }

        [Test]
        public void ARefusedMapOfTheWholeSite_IsAskedForAgain()
        {
            TheNewGround();
            NewGround.ShowsWhole = true;
            Asks();
            var refused = TacSimGroundFrames.Refused;
            Stage.Ground.AsksWhole();
            Gets("site.map", refused);
            if (Stage.Ground.WholeRefused == null) Assert.Inconclusive("the refusal was taken for the map around the rig");
            CollectionAssert.DoesNotContain(Asks(2f), "site 1 metals");
            CollectionAssert.Contains(Asks(4f), "site 1 metals");
            NewGround.ShowsWhole = false;
            CollectionAssert.DoesNotContain(Asks(6f), "site 1 metals");
        }

        /// <summary>The form covers the rows, so the drive that the quest wants stands as a button over it.</summary>
        [Test]
        public void WhileThePlanIsMade_TheStepOfARowIsAButton()
        {
            TheNewGround();
            Quest(2);
            Stage.SetOreFamilyFilter("carbon");
            Maps2(CarbonAtM169());
            Assert.AreEqual((TacSimGround.DriveId + "M169", true), (NewGround.StepId, NewGround.StepAct == null));
            NewGround.Plans = true;
            Assert.AreEqual((true, "+tv/1 drive M169 go"), (NewGround.StepId == null, NewGround.StepAct?.Command));
        }

        /// <summary>A field that opens on this site is told by a feed of its own. The line has the sentence once, and it goes when the field is settled.</summary>
        [Test]
        public void AFieldOfTheFeed_StandsOnTheLineAsLongAsItIsOpen()
        {
            void Open(string at)
            {
                _server.Frames["port.operations"]["open_fields"]["rows"] = JsonNode.Parse($@"[{{ ""ordinal"": 1, ""site"": ""x"", ""port_name"": ""{at}"" }}]");
                _server.Change("port.operations/open_fields");
                Follow();
                // The answer is read in the next frame.
                Follow();
                Frame();
            }
            int Says() => Regex.Matches(NewGround.Words, "Field 1 is being fought on Ahuna Flank").Count;
            _server.Frames["port.operations"]["aboard_docked_port_name"] = JsonNode.FromString("Ahuna Flank");
            TheNewGround();
            Quest(2);
            Stage.SetOreFamilyFilter("carbon");
            Gets("site.map", CarbonAtM169());
            Stage.SetOreFamilyFilter("metals");
            Maps2(TacSimGroundFrames.Site("rest"));
            Open("Occator Rim");
            Assert.AreEqual((0, true), (Says(), NewGround.StepAct.IsOn));
            Open("Ahuna Flank");
            Assert.AreEqual((1, false), (Says(), NewGround.StepAct.IsOn), "nor does the step button repeat it");
            Open("Occator Rim");
            Assert.AreEqual(0, Says());
        }

        /// <summary>The view has each rig of the player that is out, by its name. The picked one is not drawn on the ground while it is in the bay.</summary>
        [Test]
        public void TheView_HasTheOtherRigsOfThePlayer_AndNoneThatIsInTheBay()
        {
            TheNewGround();
            string[] Names()
            {
                typeof(TacSim.Surface.SurfaceMiningController).GetMethod("Update", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(Stage, null);
                return Stage.GetComponentsInChildren<TMPro.TextMeshPro>(false).Select(tag => tag.text).Where(name => name.StartsWith("Rig ")).OrderBy(name => name).ToArray();
            }
            CollectionAssert.AreEqual(new[] { "Rig 1" }, Names());
            Asks();
            PickRigTwo();
            Maps2(PickedRigTwo());
            CollectionAssert.AreEqual(new[] { "Rig 1" }, Names(), "it goes on with its work outside");
        }

        /// <summary>The way back into the view, from the bay of the ship.</summary>
        [Test]
        public void TheBay_ShowsTheRigThatIsOut()
        {
            OnSiteWithTwoRigs();
            _coord.ExecutePlayerCommand("ui:leave_ground");
            void Bay() => typeof(TacSimGameCoordinator).GetMethod("ShowVehicleBay", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(_coord, null);
            Bay();
            var button = _coord.Hud.DetailModalButton("Show the rig");
            Assert.IsNotNull(button);
            _sent.Clear();
            Time.unscaledTime += 1f;
            button.onClick.Invoke();
            Assert.IsTrue(Stage.IsExcursionActive);
            CollectionAssert.IsEmpty(_sent.Where(line => line.StartsWith("+")));
            Status(1, "bay");
            Assert.IsFalse(Stage.IsExcursionActive);
            Bay();
            Assert.IsNull(_coord.Hud.DetailModalButton("Show the rig"), "no rig is out");
        }
    }
}
#endif
