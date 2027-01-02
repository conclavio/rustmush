using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>The page `Pilot and look` of the dossier in a whole client: what stands there, what can be pressed, and what goes out.</summary>
    [TestFixture]
    internal sealed class TacSimPilotPageTests
    {
        private static readonly List<string> Sent = new List<string>();
        private const string Saved = ScreenPictures.SavedLook, Save = TacSimDossier.SaveLookId, Remove = TacSimDossier.RemoveLookId, Undo = TacSimLookWords.UndoId;

        private static void With(Action<ScreenStage, TacSimPilotPage> check, Action<ScreenStage> before = null)
        {
            using var stage = new ScreenStage(new ScreenPicture
            {
                Id = "pilot", At = string.Empty, Words = string.Empty,
                Before = one =>
                {
                    ScreenPictures.ALook(one, Saved, ScreenPictures.LineOfTheGame, "A scar.");
                    before?.Invoke(one);
                },
            });
            stage.Hud.BindWsClient(stage.Server.Client);
            stage.Pass(ScreenStage.SettleMs);
            stage.Hud.OpenDossier(TacSimDossierPage.Pilot);
            Settle(stage);
            Sent.Clear();
            stage.Game.OnCommandDispatched += Sent.Add;
            check(stage, (TacSimPilotPage)stage.Hud.Dossier.PageOf(TacSimDossierPage.Pilot));
        }

        private static void Settle(ScreenStage stage)
        {
            stage.Pass(ScreenStage.SettleMs);
            ((RectTransform)stage.Hud.Dossier.Frame.Root.transform.parent).sizeDelta = new Vector2(1600f, 900f);
            // What lies under what is known after the first frame.
            for (int i = 0; i < 2; i++) typeof(TacSimHudController).GetMethod("LateUpdate", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(stage.Hud, null);
            stage.Hud.Dossier.Draw();
        }

        private static void Press(ScreenStage stage, string id)
        {
            ScreenStage.AMoment();
            stage.PressAct(id);
        }

        private static void Told(ScreenStage stage, string json) => stage.Game.ApplyServerAvatarPanel(JsonNode.Parse(json));
        private static void Holds(ScreenStage stage, string look) => Told(stage, $@"{{""self_id"":""#7"",""self_avatar"":{(look == null ? "null" : $@"""{look}""")}}}");

        private static TacSimKitState StateOf(ScreenStage stage, string id) => stage.Hud.Dossier.ButtonOf(id)?.State ?? throw new AssertionException($"no button for {id}");

        /// <summary>What can be pressed: save, undo and remove.</summary>
        private static string On(ScreenStage stage) => string.Concat(new[] { Save, Undo, Remove }.Select(id => StateOf(stage, id) switch { TacSimKitState.Rest => "1", TacSimKitState.Sent => "s", TacSimKitState.Armed => "a", _ => "0" }));

        /// <summary>A row that steps reads so. In CI every letter is 8 wide, and the end of a long row is cut.</summary>
        private static void Reads(TacSimKitCycle row, string words)
        {
            string says = row.Says;
            StringAssert.StartsWith(says.EndsWith("…", StringComparison.Ordinal) ? says.Substring(0, says.Length - 1) : says, words);
        }

        /// <summary>A button is put by its corner, and everything else by its edges.</summary>
        private static Rect Box(TacSimKitButton one) => new Rect(one.Root.anchoredPosition.x, one.Root.anchoredPosition.y - one.Height, one.Root.sizeDelta.x, one.Height);
        private static Rect Box(RectTransform one) => Rect.MinMaxRect(one.offsetMin.x, one.offsetMin.y, one.offsetMax.x, one.offsetMax.y);

        private static void Has(TacSimPilotPage page, params string[] words)
        {
            foreach (string one in words) StringAssert.Contains(one, page.Words);
        }

        private static void HasNot(TacSimPilotPage page, params string[] words)
        {
            foreach (string one in words) StringAssert.DoesNotContain(one, page.Words);
        }

        // ---- The six states of the look ------------------------------------------------------------------------------------------------

        [Test]
        public void TheLookIsSavedOnlyWhenTheServerHoldsIt() => With((stage, page) =>
        {
            var look = stage.Hud.Look;
            Has(page, "Saved. This is the look others see.", "Nothing is changed.");
            Assert.AreEqual("001", On(stage));
            look.TurnHair(1);
            look.PickHairColor(11);
            Has(page, "Not saved yet. Closing the window drops it.", "Two choices differ from the saved look: the hairstyle and the hair color.", "The look on the screen is changed and not saved.");
            Assert.AreEqual("111", On(stage));
            Press(stage, Save);
            CollectionAssert.AreEqual(new[] { "+avatar/set v1:a=trooper_f;f=0;h=1;b=0;hc=11;ht=0;e=1;o=0;g=4;p=365a82;x=33ddff" }, Sent);
            HasNot(page, "Saved. This is");
            Assert.AreEqual("s00", On(stage));
            Assert.AreEqual("Sent", stage.Hud.Dossier.ButtonOf(Save).Says);
            Press2Fails(stage, Save);
            Holds(stage, "v1:a=trooper_f;f=0;h=1;b=0;hc=11;ht=0;e=1;o=0;g=4;p=365a82;x=33ddff");
            Has(page, "Saved. This is the look others see.");
            Assert.AreEqual("001", On(stage));
        });

        private static void Press2Fails(ScreenStage stage, string id)
        {
            int sent = Sent.Count;
            ScreenStage.AMoment();
            stage.Hud.Dossier.ButtonOf(id).Button.onClick.Invoke();
            Assert.AreEqual(sent, Sent.Count);
        }

        [Test]
        public void WithoutASavedLookItCanBeSavedAsItIs() => With((stage, page) =>
        {
            Has(page, "You have no saved look.", "None, as you have no saved look.", "There is nothing to undo.");
            HasNot(page, "Nothing is changed.\nThere", "differ from");
            Assert.AreEqual("100", On(stage));
            stage.Hud.Look.TurnEyes(1);
            Assert.AreEqual("110", On(stage));
            HasNot(page, "differ from");
            Press(stage, Undo);
            Assert.AreEqual("100", On(stage));
            CollectionAssert.IsEmpty(Sent);
            Press(stage, Save);
            StringAssert.StartsWith("+avatar/set v1:a=", Sent.Single());
            Assert.AreEqual("s00", On(stage));
        }, stage => ScreenPictures.ALook(stage, null, null, null));

        [Test]
        public void BeforeTheServerToldNothingCanBePressed_AndNothingIsCalledNone() => With((stage, page) =>
        {
            stage.Hud.Look.Forget();
            stage.Hud.Dossier.Draw();
            Has(page, TacSimLookWords.NotTold, "Loading...", TacSimReadCard.NotTold);
            HasNot(page, "no saved look", "You have written none.", "Nothing is changed.");
            Assert.AreEqual(1, Regex.Matches(page.Words, Regex.Escape(TacSimLookWords.NotTold)).Count, "the line about the look is the reason");
            Assert.AreEqual("000", On(stage));
        });

        [Test]
        public void TheRemovalTakesTwoPresses_AndNoPickedLookGoesOutAfterIt() => With((stage, page) =>
        {
            Press(stage, Remove);
            CollectionAssert.IsEmpty(Sent);
            Has(page, "Press again to send: removes your saved look and the game's line about it. Your own words stay.", "Confirm remove");
            HasNot(page, "Nothing is changed.\nPress");
            Press(stage, Remove);
            CollectionAssert.AreEqual(new[] { "+avatar/reset" }, Sent);
            Assert.AreEqual("00s", On(stage));
            Holds(stage, null);
            Has(page, "You have no saved look.");
            Assert.AreEqual("100", On(stage));
            Settle(stage);
            CollectionAssert.AreEqual(new[] { "+avatar/reset" }, Sent, "the look does not go out again by itself");
        });

        [TestCase(Save)]
        [TestCase(Remove)]
        public void ARefusalStandsUnderTheButtons_AndTheLookIsAsItWas(string id) => With((stage, page) =>
        {
            if (id == Save) stage.Hud.Look.TurnHair(1);
            string before = stage.Hud.Look.Draft.ToWireSpec(), could = On(stage);
            Press(stage, id);
            if (id == Remove) Press(stage, id);
            stage.Tell("sys", JsonNode.Parse(@"[{""text"":""Not now."",""tag"":""error""}]"));
            stage.Pass(100);
            Assert.AreEqual(TacSimLookStand.Refused, stage.Hud.Look.Stand);
            Has(page, "Not now.");
            Assert.AreEqual(before, stage.Hud.Look.Draft.ToWireSpec());
            Assert.AreEqual(could, On(stage));
            stage.Hud.Look.TurnEyes(1);
            Press(stage, Undo);
            HasNot(page, "Not now.");
        });

        [Test]
        public void WhatIsNotSavedGoesWithTheWindow_ButTheTypedWordsStay() => With((stage, page) =>
        {
            stage.Hud.Look.TurnHair(1);
            page.Read.Words.Input.Paste(" And more.");
            stage.Hud.CloseDossier();
            stage.Hud.OpenDossier();
            Assert.AreEqual(Saved, stage.Hud.Look.Draft.ToWireSpec());
            Assert.AreEqual("A scar. And more.", page.Read.Words.Input.text);
            CollectionAssert.IsEmpty(Sent);
        });

        [Test]
        public void WithoutAConnectionNothingIsSaved_AndThePlayerCanGoOnPicking() => With((stage, page) =>
        {
            stage.Hud.Look.TurnHair(1);
            stage.SetConnection(MushWsConnectionState.Disconnected, 0);
            stage.Hud.Dossier.Draw();
            Assert.AreEqual("010", On(stage));
            Assert.AreEqual(TacSimKitState.Off, StateOf(stage, TacSimReadCard.SaveId));
            string why = stage.Hud.WhyNothingGoes;
            Assert.IsNotEmpty(why);
            Assert.AreEqual(1, Regex.Matches(stage.Hud.Dossier.Words, Regex.Escape(why)).Count, "once over the page, and under no button again");
            stage.Hud.Look.Random();
            Assert.AreEqual("010", On(stage));
        });

        // ---- The choices ---------------------------------------------------------------------------------------------------------------

        private static readonly AvatarGearFlags[] Gear = ((AvatarGearFlags[])Enum.GetValues(typeof(AvatarGearFlags))).Where(one => one != AvatarGearFlags.None).ToArray();

        [Test]
        public void EachBodyHasItsOwnCounts_AndNoRowThatItCannotUse() => With((stage, page) =>
        {
            foreach (JsonNode body in RecordedPortServer.InRepository("web/src/lib/fixtures/looks.json")["bodies"].AsArray())
            {
                string id = body.Str("id");
                TacSimAvatarProfile.TryParseArchetype(id, out var archetype);
                stage.PressNamed("LookGroups_hair");
                stage.PressNamed($"{TacSimLookChoices.BodyName}_{(int)archetype}");
                Assert.AreEqual(archetype, stage.Hud.Look.Draft.Archetype, id);
                var look = stage.Hud.Look.Draft;
                Reads(page.Choices.Face, $"{TacSimAvatarProfile.GetFaceLabel(archetype, look.Face)}· {look.Face + 1} of {body.Int("max_face") + 1}");
                Reads(page.Choices.Hair, $"{TacSimAvatarProfile.GetHairLabel(archetype, look.Hair)}· {look.Hair + 1} of {body.Int("max_hair") + 1}");
                Assert.AreEqual(body.Int("max_bangs") > 0, page.Choices.Bangs.Root.gameObject.activeInHierarchy, id);
                if (body.Int("max_bangs") > 0) StringAssert.EndsWith($" of {body.Int("max_bangs") + 1}", page.Choices.Bangs.Says);
                Assert.AreEqual(body.Bool("tips"), page.Words.Contains("TIPS"), id);
                for (int i = 0; i <= body.Int("max_face"); i++)
                {
                    HasNot(page, "Jose", "Minho", "Fringe", "Ida Faber");
                    page.Choices.Face.On.onClick.Invoke();
                }
                stage.PressNamed("LookGroups_gear");
                foreach (var piece in Gear) Assert.AreEqual(TacSimAvatarProfile.GetGearLabel(archetype, piece) != null, page.Choices.IsTicked(piece) != null, $"{id} {piece}");
            }
            stage.PressNamed($"{TacSimLookChoices.BodyName}_{(int)PlayerAvatarPreset.StellarGirlCeleste}");
            Assert.AreEqual(AvatarGearFlags.OuterLayer, Gear.Single(piece => page.Choices.IsTicked(piece) != null));
            bool had = page.Choices.IsTicked(AvatarGearFlags.OuterLayer).Value;
            stage.PressNamed(TacSimLookChoices.GearName + AvatarGearFlags.OuterLayer);
            Assert.AreEqual(!had, page.Choices.IsTicked(AvatarGearFlags.OuterLayer));
            CollectionAssert.IsEmpty(Sent, "a choice sends nothing");
        });

        [Test]
        public void TheFacesOfTrooperMHaveNoNameOfAPerson()
        {
            var faces = Enumerable.Range(0, 6).Select(i => TacSimAvatarProfile.GetFaceLabel(PlayerAvatarPreset.StellarTrooperMale, i)).ToList();
            Assert.AreEqual(("Face 1, fair skin", "Face 2, deep skin"), (faces[0], faces[5]));
            CollectionAssert.AllItemsAreUnique(faces);
            Assert.AreEqual("Bangs 2", TacSimAvatarProfile.GetBangsLabel(PlayerAvatarPreset.CyberpunkStreetFighterMale, 2));
            foreach (PlayerAvatarPreset body in Enum.GetValues(typeof(PlayerAvatarPreset)))
                for (int i = 0; i < 6; i++)
                    StringAssert.IsMatch("^(?!.*(Jose|Minho|Fringe|Faber)).+$", TacSimAvatarProfile.GetFaceLabel(body, i) + TacSimAvatarProfile.GetBangsLabel(body, i) + TacSimAvatarProfile.GetHairLabel(body, i));
        }

        [Test]
        public void BangsThatCannotBeSeenSayWhen() => With((stage, page) =>
        {
            page.Choices.Bangs.On.onClick.Invoke();
            Reads(page.Choices.Bangs, "On· 2 of 2 · shows with style 3");
            StringAssert.Contains(" · shows", page.Choices.Bangs.Says);
            page.Choices.Hair.Back.onClick.Invoke();
            Assert.AreEqual(2, stage.Hud.Look.Draft.Hair);
            StringAssert.EndsWith("On· 2 of 2", page.Choices.Bangs.Says);
        });

        /// <summary>The page says `as the outfit` of both colors, and so does the figure beside it that stands where the bought models are missing.</summary>
        [Test]
        public void TheVisorOfThePlainFigureIsOfTheOutfit_AsThePageSays()
        {
            var figure = new GameObject("Figure");
            try
            {
                var spawner = figure.AddComponent<TacSim.Character.CharacterVisualSpawner>();
                Color Visor(int outfit, string hex)
                {
                    var look = TacSimAvatarProfile.CreateDefault();
                    (look.Outfit, look.AccentHex) = (outfit, hex);
                    spawner.BuildAvatarVisual(null, look);
                    return figure.GetComponentsInChildren<MeshRenderer>(true).Last(one => one.name == "Visor").sharedMaterial.GetColor("_BaseColor");
                }
                Assert.AreEqual(Visor(1, "33ddff"), Visor(1, "ffbb38"), "the saved color is not worn");
                Assert.AreNotEqual(Visor(TacSimAvatarProfile.MaxOutfitIndex, "33ddff"), Visor(TacSimAvatarProfile.MaxOutfitIndex, "ffbb38"));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(figure);
            }
        }

        [Test]
        public void AColorTurnsTheOutfit_AndSaysSo() => With((stage, page) =>
        {
            stage.PressNamed("LookGroups_colors");
            HasNot(page, "Custom Trim");
            Assert.AreEqual(2, Regex.Matches(page.Words, "as the outfit").Count, "its own colors are kept, and not worn");
            stage.PressNamed("Suit_7");
            Has(page, "Rust Amber", "· 8 of 8", TacSimLookWords.TurnedToOwnColors);
            Assert.AreEqual(TacSimAvatarProfile.MaxOutfitIndex, stage.Hud.Look.Draft.Outfit);
            stage.PressNamed("LookGroups_gear");
            stage.PressNamed("Outfit_5");
            Has(page, TacSimLookWords.OwnColors);
            stage.PressNamed("Outfit_2");
            HasNot(page, TacSimLookWords.OwnColors, TacSimLookWords.TurnedToOwnColors);
            stage.PressNamed("LookGroups_hair");
            stage.PressNamed("Tips_9");
            Assert.AreEqual(10, stage.Hud.Look.Draft.HairTip);
            Has(page, "· 10 of 12");
            stage.PressNamed("Tips_First");
            Has(page, "as the roots");
        });

        [Test]
        public void FromFourOnTheChoicesAreOnlyCounted()
        {
            string Of(int count) => TacSimLookWords.Differs(((TacSimLookPart[])Enum.GetValues(typeof(TacSimLookPart))).Skip(1).Take(count).ToList());
            Assert.IsNull(Of(0));
            Assert.AreEqual("One choice differs from the saved look: the face.", Of(1));
            Assert.AreEqual("Three choices differ from the saved look: the face, the hairstyle and the bangs.", Of(3));
            Assert.AreEqual("Five choices differ from the saved look.", Of(5));
            Assert.AreEqual("Eleven choices differ from the saved look.", TacSimLookWords.Differs((TacSimLookPart[])Enum.GetValues(typeof(TacSimLookPart))));
        }

        // ---- The picture of the player ---------------------------------------------------------------------------------------------------

        [Test]
        public void TheCameraRunsOnlyWhileThePageIsSeen_AndShowsThePickedLook() => With((stage, page) =>
        {
            Assert.IsTrue(page.View.IsRunning);
            Assert.AreEqual(Saved, page.View.Studio.ActiveAvatarSpec);
            stage.Hud.Look.PickHairColor(7);
            Settle(stage);
            StringAssert.Contains("hc=7", page.View.Studio.ActiveAvatarSpec);
            stage.PressNamed("Look_Face");
            Has(page, "Whole body");
            stage.PressNamed("Look_Face");
            HasNot(page, "Whole body");
            stage.PressNamed("Look_Right");
            Assert.AreEqual(35f, page.View.Studio.CurrentYawDeg);
            stage.Hud.OpenMoney();
            Settle(stage);
            Assert.IsTrue(stage.Hud.Dossier.IsOpen && !stage.Hud.Dossier.IsSeen);
            Assert.IsFalse(page.View.IsRunning, "under another window");
            stage.Hud.TryCloseTopmostModal();
            Settle(stage);
            Assert.IsTrue(page.View.IsRunning);
            StringAssert.Contains("hc=7", stage.Hud.Look.Draft.ToWireSpec(), "another window over it drops nothing");
            stage.PressNamed(TacSimWindowFrame.TabName + TacSimDossierPage.Ship);
            Assert.IsFalse(page.View.IsRunning, "on another page");
            stage.PressNamed(TacSimWindowFrame.TabName + TacSimDossierPage.Pilot);
            Settle(stage);
            stage.Hud.CloseDossier();
            Assert.IsFalse(page.View.IsRunning, "closed");
        });

        // ---- What others read --------------------------------------------------------------------------------------------------------------

        [Test]
        public void TheOwnWordsGoOutAsTheyStandThere_AndAreSavedWhenTheServerSaysSo() => With((stage, page) =>
        {
            Assert.AreEqual(TacSimKitState.Off, StateOf(stage, TacSimReadCard.SaveId));
            page.Read.Words.Input.Paste(" Two\nmore.");
            Press(stage, TacSimReadCard.SaveId);
            CollectionAssert.AreEqual(new[] { "@desc me=A scar. Two more." }, Sent);
            Assert.AreEqual(TacSimKitState.Sent, StateOf(stage, TacSimReadCard.SaveId));
            Told(stage, @"{""self_id"":""#7"",""self_line"":""Another line."",""self_description"":""A scar.""}");
            Has(page, "Another line.");
            Assert.AreEqual(TacSimKitState.Sent, StateOf(stage, TacSimReadCard.SaveId), "the older text is no answer");
            Told(stage, @"{""self_id"":""#7"",""self_description"":""A scar. Two more.""}");
            Assert.AreEqual(TacSimKitState.Off, StateOf(stage, TacSimReadCard.SaveId));
            page.Read.Words.Input.text = string.Empty;
            Press(stage, TacSimReadCard.SaveId);
            Assert.AreEqual("@desc me=", Sent.Last());
        });

        [Test]
        public void AFullBoxSaysSo() => With((stage, page) =>
        {
            HasNot(page, "The box takes no more letters.");
            page.Read.Words.Input.Paste(new string('x', 9_000));
            Has(page, "The box takes no more letters.", "8,000 of 8,000");
        });

        [Test]
        public void NothingOfTheLastCharacterStays() => With((stage, page) =>
        {
            page.Read.Words.Input.Paste(" Half a sent");
            stage.PressNamed("Look_Face");
            Told(stage, @"{""self_id"":""#8"",""self_avatar"":null,""self_line"":null,""self_description"":""Tall.""}");
            Assert.AreEqual("Tall.", page.Read.Words.Input.text);
            stage.Hud.Dossier.Reset();
            Assert.IsFalse(page.View.Studio.IsPortraitZoom);
            Assert.AreEqual(string.Empty, page.Read.Words.Input.text);
        });

        // ---- The license -------------------------------------------------------------------------------------------------------------------

        private static PortSectionView License(string json)
        {
            var frame = RecordedPortServer.Sample("port_operations.json");
            foreach (var field in JsonNode.Parse(json).AsObject()) frame["license"][field.Key] = field.Value;
            return new PortSectionView(PortSectionState.Data, frame["license"], frame);
        }

        [TestCase("in_force", "in force", "Extend license")]
        [TestCase("grace", "in its grace", "Extend license")]
        [TestCase("unlicensed", "none", "Buy license")]
        [TestCase("lapsed", "lapsed", "Buy license")]
        [TestCase("suspended", "suspended", "Buy license")]
        [TestCase("other_character", "of another character of yours", "Buy license")]
        [TestCase("on_hold", "on hold", "Buy license")]
        public void TheLicenseGoesByTheWordOfTheServer(string status, string tag, string label)
        {
            bool isOff = status == "suspended" || status == "other_character";
            var view = License($@"{{""status"":""{status}""{(isOff ? @",""can_buy"":false,""buy_blocked_text"":""Ask staff.""" : string.Empty)}}}");
            Assert.AreEqual(tag, TacSimLicenseCard.TagOf(view.Data).Words);
            var act = TacSimLicenseCard.ActOf(view);
            Assert.AreEqual((label, "2,500 cr", isOff ? null : "+license/buy go", isOff ? "Ask staff." : null), (act.Label, act.Price, act.Command, act.Reason));
            if (!isOff) Assert.AreEqual("pays 2,500 cr for 7 days (168 game days) of the prospecting license.", act.Names);
        }

        [Test]
        public void ALicenseThatCannotBeReadOrHasNoPriceIsNotBought()
        {
            var dark = License(@"{""record_unreadable"":true,""status"":null,""can_buy"":false,""buy_blocked_text"":""The Registry's books cannot be read.""}");
            Assert.AreEqual(("cannot be read", TacSimKitTone.Open), TacSimLicenseCard.TagOf(dark.Data));
            Assert.AreEqual("The Registry's books cannot be read.", TacSimLicenseCard.ActOf(dark).Reason);
            foreach (string missing in new[] { @"{""fee_minor"":null}", @"{""fee_text"":null}", @"{""term_ic_days"":null}" })
            {
                var act = TacSimLicenseCard.ActOf(License(missing));
                Assert.AreEqual(((string)null, "The server did not say all of its terms."), (act.Command, act.Reason), missing);
            }
            Assert.AreEqual(("unknown", TacSimKitTone.Open), TacSimLicenseCard.TagOf(License(@"{""status"":null}").Data));
            var old = License("{}").AsOld(1, "Too many requests.");
            Assert.IsNull(TacSimLicenseCard.ActOf(old).Command, "nobody pays by an old answer");
        }

        [Test]
        public void TheTimesOfTheLicenseComeFromTheServer_AndGoOn()
        {
            Assert.AreEqual(("6 d 23 h", "(167 game days)"), TacSimPortActs.SpanOf(14_510_462L));
            Assert.AreEqual(("1 d 4 h", "(28 game days)"), TacSimPortActs.SpanOf(28L * 86_400L));
            Assert.AreEqual(("under 1 min", "(0 game hours)"), TacSimPortActs.SpanOf(600L));
            Assert.AreEqual("1 d 4 h left (28 game days)", TacSimPortActs.Left(28L * 86_400L));
            var row = JsonNode.Parse(@"{""remaining_ic_secs"":86400}");
            Assert.AreEqual(43_200L, TacSimLicenseCard.LeftOf(row, 1_800d));
            Assert.AreEqual(0L, TacSimLicenseCard.LeftOf(row, 9_999d));
            Assert.IsNull(TacSimLicenseCard.LeftOf(JsonNode.Parse(@"{""remaining_ic_secs"":null}"), 0d));
        }

        [Test]
        public void InForceItHasBothTimes_AndInTheGraceOne() => With((stage, page) =>
        {
            Has(page, "IN FORCE", "Runs out in", "Grace after it", "(28 game days)", "for 7 days more (168 game days)");
            Press(stage, TacSimPortActs.LicenseId);
            Has(page, "Press again to send: pays 2,500 cr for 7 days (168 game days) of the prospecting license.");
            CollectionAssert.IsEmpty(Sent);
            Press(stage, TacSimPortActs.LicenseId);
            CollectionAssert.AreEqual(new[] { "+license/buy go" }, Sent);
        });

        [Test]
        public void InTheGraceItCountsToItsEnd_WithASign() => With((stage, page) =>
        {
            Has(page, "IN ITS GRACE", "Grace runs out in", "Extend license");
            StringAssert.IsMatch(@"1[78] h \d\d min", page.Words);
            StringAssert.IsMatch(@"\(1[78] game days\)", page.Words);
            HasNot(page, "Grace after it");
            Assert.AreEqual(1, page.License.Block.Root.GetComponentsInChildren<Text>().Count(one => one.text == "!"));
        }, stage => ScreenPictures.Licensed(stage, "grace", 18L * 86_400L));

        [Test]
        public void ALongTagStandsUnderTheLabelAndNotOverIt_AndTheReasonOfTheServerUnderTheButton() => With((stage, page) =>
        {
            Has(page, "OF ANOTHER CHARACTER OF YOURS", "Ask staff.");
            HasNot(page, "Runs out in", "more (168");
            Assert.AreEqual(TacSimKitState.Off, StateOf(stage, TacSimPortActs.LicenseId));
            var tag = (RectTransform)page.License.Block.Root.Find("Tag");
            var label = page.License.Block.Root.GetComponentsInChildren<Text>().Single(one => one.text == "PROSPECTING LICENSE").rectTransform;
            Assert.LessOrEqual(Box(tag).yMax, Box(label).yMin);
            Assert.GreaterOrEqual(Box(tag).xMin, 16f);
        }, stage => ScreenPictures.Licensed(stage, "other_character", null, "Ask staff."));

        // ---- The condition -----------------------------------------------------------------------------------------------------------------

        [Test]
        public void BeforeTheAnswerNobodyIsCalledFit()
        {
            using var stage = new ScreenStage(new ScreenPicture { Id = "pilot", At = string.Empty, Words = string.Empty });
            stage.Hud.BindWsClient(stage.Server.Client);
            stage.Pass(ScreenStage.SettleMs);
            stage.Server.Silent = true;
            stage.Hud.OpenDossier(TacSimDossierPage.Pilot);
            Settle(stage);
            var page = (TacSimPilotPage)stage.Hud.Dossier.PageOf(TacSimDossierPage.Pilot);
            HasNot(page, TacSimConditionRows.Fit);
            Assert.IsFalse(page.Condition.Block.Root.gameObject.activeSelf);
            Has(page, "CONDITION");
        }

        [Test]
        public void SomebodyFitReadsOneLineUnderTheLicense() => With((stage, page) =>
        {
            Has(page, "You are fit.");
            Assert.IsFalse(page.Condition.Block.Root.gameObject.activeSelf);
        });

        [Test]
        public void TheBlockOfSomebodyHeldStandsOverTheLicense_AndHasTheReasonOfTheServer() => With((stage, page) =>
        {
            Has(page, "You are injured.", "You are held aboard the Red Moth, in the custody of Bob.", "Not yet.");
            HasNot(page, TacSimConditionRows.Fit, "(#411)");
            Assert.IsTrue(page.Condition.IsTrouble);
            Assert.AreEqual(TacSimKitState.Off, StateOf(stage, TacSimConditionRows.ExtractId));
            Assert.Greater(Box(page.Condition.Block.Root).yMin, Box(page.License.Block.Root).yMax);
            Assert.Greater(Box(page.Read.Block.Root).yMin, Box(page.Condition.Block.Root).yMax);
        }, stage => ScreenPictures.Condition(stage, "injured", ScreenPictures.HeldBy, "Not yet."));

        [Test]
        public void TheExtractionTakesTwoPresses_AndItsCardComesWholeIntoTheColumn() => With((stage, page) =>
        {
            Press(stage, TacSimConditionRows.ExtractId);
            CollectionAssert.IsEmpty(Sent);
            Has(page, "Press again to send: asks a recovery service to negotiate your release.");
            var card = Box(page.Condition.Block.Root);
            Assert.GreaterOrEqual(-card.yMax + 0.01f, page.Down);
            Assert.LessOrEqual(-card.yMin, page.Down + stage.Hud.Dossier.Size.y + 0.01f);
            stage.Server.Frames["port.fleet"]["crew_status"]["can_extract"] = JsonNode.FromBool(false);
            stage.Server.Frames["port.fleet"]["crew_status"]["extraction"] = JsonNode.Parse($@"{{""port_name"":""Ceres Freeport"",""due_ic"":{stage.Server.Frames["port.fleet"].Long("now_ic") + 86_400L},""forced"":false}}");
            stage.Server.Asked.Clear();
            Press(stage, TacSimConditionRows.ExtractId);
            CollectionAssert.AreEqual(new[] { "+sortie/extract" }, Sent);
            Settle(stage);
            Assert.IsTrue(stage.Server.Asked.Any(asked => asked.Contains("crew_status")), "the condition is read again");
            Has(page, "A recovery service takes you to Ceres Freeport in about 1 h (24 game hours).");
            Assert.IsNull(stage.Hud.Dossier.ButtonOf(TacSimConditionRows.ExtractId));
        }, stage => ScreenPictures.Condition(stage, "injured", ScreenPictures.HeldBy));

        // ---- Places ------------------------------------------------------------------------------------------------------------------------

        [Test]
        public void NoButtonMovesForASentence_AndTheSentenceEndsOverTheLine() => With((stage, page) =>
        {
            Rect[] Places() => new[] { page.View.Save, page.View.Undo, page.View.Remove, page.License.Block.ButtonOf(TacSimPortActs.LicenseId) }.Select(Box).ToArray();
            var before = Places();
            Assert.AreEqual(663f, stage.Hud.Dossier.Size.y, 0.01f);
            Assert.AreEqual(-631f, before[2].yMax, 0.01f);
            Press(stage, Remove);
            CollectionAssert.AreEqual(before, Places());
            var deed = page.View.Remove.Root.parent.GetComponentsInChildren<Text>().Single(one => one.text.StartsWith("Press again to send: removes", StringComparison.Ordinal)).rectTransform.parent as RectTransform;
            float top = -deed.anchoredPosition.y, end = top + deed.sizeDelta.y;
            Assert.LessOrEqual(end, 594.01f);
            Assert.GreaterOrEqual(top, 504f);
            Press(stage, TacSimPortActs.LicenseId);
            CollectionAssert.AreEqual(before, Places());
        });

        [Test]
        public void TheRightColumnGrows_AndTheOthersKeepTheirWidth() => With((stage, page) =>
        {
            page.Draw(new Vector2(1066f, 663f));
            Assert.AreEqual(342f, page.Read.Block.Root.sizeDelta.x, 0.01f);
            page.Draw(new Vector2(1500f, 900f));
            Assert.AreEqual(776f, page.Read.Block.Root.sizeDelta.x, 0.01f);
            Assert.AreEqual(388f, page.Choices.Hair.Root.sizeDelta.x, 0.01f);
            Assert.AreEqual(-868f, Box(page.View.Remove).yMax, 0.01f, "the removal stays at the lower edge");
        });

        [Test]
        public void TheGroupScrollsWhereItHasNoRoom_AndTheBodiesStay() => With((stage, page) =>
        {
            Assert.LessOrEqual(page.Choices.GroupHigh, 511f);
            page.Draw(new Vector2(1066f, 400f));
            Assert.Greater(page.Choices.GroupHigh, 400f - 152f);
            StringAssert.Contains("Trooper (M)", page.Words);
        });

        // ---- Words ---------------------------------------------------------------------------------------------------------------------------

        [Test]
        public void TheWordsOfThePageKeepTheRulesOfTheClient()
        {
            foreach (var picture in ScreenPictures.All.Where(one => one.At == "sheet Pilot"))
            {
                using var stage = new ScreenStage(picture);
                stage.Pass(ScreenStage.SettleMs);
                foreach (var way in picture.Go)
                {
                    way(stage);
                    stage.Pass(ScreenStage.SettleMs);
                }
                string words = ((TacSimPilotPage)stage.Hud.Dossier.PageOf(TacSimDossierPage.Pilot)).Words;
                foreach (string own in new[] { ScreenPictures.LongWords, ScreenPictures.OwnWords, "In about 3 IC h a recovery service" }) words = words.Replace(own, string.Empty);
                StringAssert.DoesNotMatch(@"(?i)\b(he|she|her|him|his|hers|weapon|licence|colour|IC)\b", words, picture.Id);
                var amber = stage.Hud.Dossier.Into.GetComponentsInChildren<Graphic>().Where(one => one.color.Equals(TacSimPalette.Amber) && one.color.a > 0f);
                CollectionAssert.IsEmpty(amber.Select(one => one.name), picture.Id);
            }
        }
    }
}
