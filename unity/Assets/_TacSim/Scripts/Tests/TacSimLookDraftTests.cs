using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>The look of the player apart from any window: what is picked, what the server holds, and what is on its way.</summary>
    public sealed class TacSimLookDraftTests
    {
        private static TacSimAvatarProfile Astra(int color = 1)
        {
            var look = TacSimAvatarProfile.CreateDefault(PlayerAvatarPreset.StellarGirlAstra);
            look.HairColor = color;
            return look;
        }

        private static TacSimLookDraft Held(TacSimAvatarProfile look)
        {
            var draft = new TacSimLookDraft();
            draft.Adopt(look);
            draft.SetOpen(true);
            return draft;
        }

        [Test]
        public void NotToldIsNotNone_AndNoneIsNoChange()
        {
            var look = new TacSimLookDraft();
            Assert.AreEqual(TacSimLookStand.NotTold, look.Stand);
            look.Begin(Astra(), isPickedHere: true);
            Assert.AreEqual(TacSimLookStand.NotTold, look.Stand);
            look.ToldNone();
            Assert.IsNull(look.Saved);
            Assert.AreEqual(TacSimLookStand.None, look.Stand, "a picked look of the login is no change");
            CollectionAssert.IsEmpty(look.Differs);
            look.SetOpen(true);
            look.TurnEyes(1);
            Assert.AreEqual(TacSimLookStand.Changed, look.Stand);
            CollectionAssert.IsEmpty(look.Differs, "from nothing nothing differs");
            look.Undo();
            Assert.AreEqual(Astra().ToWireSpec(), look.Draft.ToWireSpec());
            Assert.AreEqual(TacSimLookStand.None, look.Stand);
        }

        [Test]
        public void ItIsSavedOnlyWhenTheServerHoldsIt()
        {
            var look = Held(Astra());
            var shown = new List<string>();
            look.OnPreview += one => shown.Add(one.ToWireSpec());
            Assert.AreEqual(TacSimLookStand.Saved, look.Stand);
            look.PickHairColor(4);
            Assert.AreEqual(TacSimLookStand.Changed, look.Stand);
            string went = null;
            look.OnWent += one => went = one.ToWireSpec();
            look.Went();
            Assert.AreEqual(Astra(4).ToWireSpec(), went);
            Assert.AreEqual(TacSimLookStand.Sent, look.Stand);
            Assert.AreEqual(Astra().ToWireSpec(), look.Saved.ToWireSpec());
            look.SetOpen(false);
            Assert.AreEqual(Astra(4).ToWireSpec(), look.Draft.ToWireSpec(), "what is on its way does not go with the window");
            look.Adopt(Astra(4));
            Assert.AreEqual(TacSimLookStand.Saved, look.Stand);
            CollectionAssert.AreEqual(new[] { Astra(4).ToWireSpec() }, shown);
        }

        [Test]
        public void WhatIsNotSavedGoesWithTheWindow_AndThePlayerShowsTheOldLookAgain()
        {
            var look = Held(Astra());
            string shown = null;
            look.OnPreview += one => shown = one.ToWireSpec();
            look.PickSuit("FF5522");
            Assert.AreEqual(TacSimAvatarProfile.MaxOutfitIndex, look.Draft.Outfit);
            StringAssert.Contains("p=ff5522", shown);
            look.SetOpen(false);
            Assert.AreEqual(Astra().ToWireSpec(), shown);
            Assert.AreEqual(TacSimLookStand.Saved, look.Stand);
        }

        [Test]
        public void AnAnswerDuringAnEditKeepsTheEdit()
        {
            var look = Held(Astra());
            look.PickHairColor(4);
            string edit = look.Draft.ToWireSpec();
            Assert.IsFalse(look.Adopt(Astra(7)));
            Assert.AreEqual(edit, look.Draft.ToWireSpec());
            Assert.AreEqual(TacSimLookStand.Changed, look.Stand);
            CollectionAssert.AreEqual(new[] { TacSimLookPart.HairColor }, look.Differs);
            look.Undo();
            Assert.AreEqual(Astra(7).ToWireSpec(), look.Draft.ToWireSpec(), "it goes back to what is saved now");
            Assert.IsTrue(look.Adopt(Astra()));
        }

        [Test]
        public void AnotherDeviceSavedWhileOursWasOnItsWay()
        {
            var look = Held(Astra());
            look.PickHairColor(4);
            look.Went();
            Assert.IsFalse(look.Adopt(Astra(7)));
            Assert.AreEqual(Astra(4).ToWireSpec(), look.Draft.ToWireSpec(), "the picked look stays");
            Assert.AreEqual(TacSimLookStand.Changed, look.Stand);
            look.Adopt(Astra(4));
            Assert.AreEqual(Astra(4).ToWireSpec(), look.Draft.ToWireSpec());
            Assert.AreEqual(TacSimLookStand.Saved, look.Stand);
        }

        [Test]
        public void ARefusedLookStaysPicked_AndClosingGoesBackToTheSavedOne()
        {
            var look = Held(Astra());
            look.PickHairColor(4);
            look.Went();
            look.Refused();
            Assert.AreEqual(TacSimLookStand.Refused, look.Stand);
            Assert.AreEqual(Astra(4).ToWireSpec(), look.Draft.ToWireSpec());
            look.TurnHair(1);
            Assert.AreEqual(TacSimLookStand.Changed, look.Stand, "the refusal was about another look");
            look.SetOpen(false);
            Assert.AreEqual(Astra().ToWireSpec(), look.Draft.ToWireSpec());
            look.Refused();
            Assert.AreEqual(TacSimLookStand.Saved, look.Stand, "nothing was on its way");
        }

        [Test]
        public void WithoutAnAnswerItCanGoOutAgain()
        {
            var look = Held(Astra());
            look.PickHairColor(4);
            look.Went();
            look.NoAnswer();
            Assert.AreEqual(TacSimLookStand.Changed, look.Stand);
            look.Went();
            look.Adopt(Astra(4));
            Assert.AreEqual(TacSimLookStand.Saved, look.Stand);
        }

        /// <summary>After a lost connection the frame of the login tells of the old look, and that before the time for an answer is over.</summary>
        [Test]
        public void ALookThatDidNotArriveIsNotLostWithoutAWord()
        {
            var look = Held(Astra());
            int missed = 0;
            look.OnMissed += () => missed++;
            look.PickHairColor(4);
            look.Went();
            Assert.IsFalse(look.Adopt(Astra()));
            Assert.AreEqual((Astra(4).ToWireSpec(), Astra().ToWireSpec(), TacSimLookStand.Changed), (look.Draft.ToWireSpec(), look.Kept.ToWireSpec(), look.Stand));
            Assert.AreEqual(0, missed, "the window says it");
            look.Went();
            look.SetOpen(false);
            Assert.IsTrue(look.Adopt(Astra()));
            Assert.AreEqual((Astra().ToWireSpec(), TacSimLookStand.Saved, 1), (look.Draft.ToWireSpec(), look.Stand, missed));
            // What the login sent by itself was pressed by nobody.
            look.WentByItself();
            look.Adopt(Astra(7));
            Assert.AreEqual(1, missed);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void WhatIsNotSavedAfterTheWindowClosedIsNotWorn(bool isRefused)
        {
            var look = Held(Astra());
            var shown = new List<string>();
            int missed = 0;
            look.OnPreview += one => shown.Add(one.ToWireSpec());
            look.OnMissed += () => missed++;
            look.PickHairColor(4);
            look.Went();
            look.SetOpen(false);
            if (isRefused) look.Refused();
            else
            {
                look.Tick(10f);
                look.Tick(10f + TacSimKitDesk.SentSeconds + 1f);
            }
            Assert.AreEqual((Astra().ToWireSpec(), TacSimLookStand.Saved), (look.Draft.ToWireSpec(), look.Stand));
            CollectionAssert.AreEqual(new[] { Astra(4).ToWireSpec(), Astra().ToWireSpec() }, shown);
            Assert.AreEqual(isRefused ? 0 : 1, missed, "a refusal has the line of the server");
        }

        [Test]
        public void ARemovalIsOverWhenTheServerSaysSo_AndARefusedOneBringsTheLookBack()
        {
            var look = Held(Astra(4));
            bool removed = false;
            look.OnRemoved += () => removed = true;
            look.Removed();
            Assert.IsTrue(removed);
            Assert.AreEqual(TacSimLookStand.Sent, look.Stand);
            Assert.AreEqual(Astra().ToWireSpec(), look.Draft.ToWireSpec());
            look.Refused();
            Assert.AreEqual(Astra(4).ToWireSpec(), look.Draft.ToWireSpec());
            Assert.AreEqual(TacSimLookStand.Refused, look.Stand);
            look.Removed();
            look.ToldNone();
            Assert.AreEqual(TacSimLookStand.None, look.Stand);
            Assert.IsNull(look.Saved);
        }

        [Test]
        public void AKeyframeWithoutALookDoesNotEndASaveThatIsOnItsWay()
        {
            var look = new TacSimLookDraft();
            look.ToldNone();
            look.SetOpen(true);
            look.PickHairColor(4);
            look.Went();
            look.ToldNone();
            Assert.AreEqual(TacSimLookStand.Sent, look.Stand);
        }

        [Test]
        public void ARefusalChangesNothingOfWhatTheServerHolds()
        {
            var look = Held(Astra());
            look.PickHairColor(4);
            look.Went();
            Assert.IsFalse(look.IsRemovalOut);
            look.Refused();
            Assert.AreEqual((TacSimLookStand.Refused, TacSimLookStand.Changed), (look.Stand, look.Rests));
            look.Undo();
            look.Removed();
            Assert.IsTrue(look.IsRemovalOut);
            look.Refused();
            Assert.AreEqual((TacSimLookStand.Refused, TacSimLookStand.Saved), (look.Stand, look.Rests));
            Assert.IsFalse(look.IsRemovalOut);
        }

        [Test]
        public void EachPartThatDiffersIsNamed()
        {
            var look = Held(TacSimAvatarProfile.CreateDefault(PlayerAvatarPreset.CyberpunkStreetFighterMale));
            look.TurnFace(-1);
            look.TurnHair(1);
            look.TurnBangs(1);
            look.TurnEyes(1);
            look.PickHairColor(5);
            look.PickTips(3);
            look.TurnGear(AvatarGearFlags.Headgear);
            look.PickSuit("9c2b34");
            look.PickTrim("ffbb38");
            CollectionAssert.AreEqual(new[]
            {
                TacSimLookPart.Face, TacSimLookPart.Hair, TacSimLookPart.Bangs, TacSimLookPart.Eyes, TacSimLookPart.HairColor, TacSimLookPart.Tips, TacSimLookPart.Outfit, TacSimLookPart.Gear,
                TacSimLookPart.Suit, TacSimLookPart.Trim,
            }, look.Differs);
            look.PickBody(PlayerAvatarPreset.StellarTrooperMale);
            Assert.AreEqual(TacSimLookPart.Body, look.Differs[0]);
            look.TurnBangs(1);
            Assert.AreEqual(0, look.Draft.Bangs, "this body has none");
            look.Random();
            Assert.AreEqual(PlayerAvatarPreset.StellarTrooperMale, look.Draft.Archetype);
        }

        [Test]
        public void TheWordsAreToldOneByOne_AndGoWithTheCharacter()
        {
            var look = Held(Astra());
            Assert.IsFalse(look.IsLineTold || look.IsOwnTold);
            look.TellOwn(null);
            Assert.IsTrue(look.IsOwnTold && look.Own == null && !look.IsLineTold);
            look.TellLine("A line.");
            Assert.AreEqual("A line.", look.Line);
            bool forgotten = false;
            look.OnForgotten += () => forgotten = true;
            look.Forget();
            Assert.IsTrue(forgotten && look.Line == null && !look.IsLineTold && !look.IsOwnTold && look.Saved == null);
            Assert.AreEqual(TacSimLookStand.NotTold, look.Stand);
        }

        // ---- In the client ---------------------------------------------------------------------------------------------------

        private GameObject _root;
        private TacSimGameCoordinator _coord;
        private List<string> _sent;

        [TearDown]
        public void Close()
        {
            if (_root != null) Object.DestroyImmediate(_root);
            _root = null;
        }

        private TacSimLookDraft Client()
        {
            _root = new GameObject("LookDraftRoot");
            _coord = _root.AddComponent<TacSimGameCoordinator>();
            _coord.EnsureSubsystems();
            _sent = new List<string>();
            _coord.OnCommandDispatched += _sent.Add;
            return _coord.Hud.Look;
        }

        private void Tell(string values) => _coord.ApplyServerAvatarPanel(JsonNode.Parse($@"{{""self_id"":""#7"",{values}}}"));
        private string Shown => _coord.ActiveAvatarProfileForTests.ToWireSpec();

        [Test]
        public void AKeyframeWithoutALookAfterASavedOne_GoesBackToThePlainLook_AndSendsNothing()
        {
            var look = Client();
            TacSimPortFeedTests.SayNothingChanged(MushWsClient.LatestInstance);
            Tell($@"""self_avatar"":""{Astra(4).ToWireSpec()}""");
            Assert.AreEqual(TacSimLookStand.Saved, look.Stand);
            Assert.AreEqual(Astra(4).ToWireSpec(), Shown);
            Tell(@"""self_avatar"":null");
            Assert.AreEqual(TacSimLookStand.None, look.Stand);
            Assert.AreEqual(PlayerAvatarPreset.StellarTrooperFemale, _coord.ActiveAvatarProfileForTests.Archetype);
            CollectionAssert.IsEmpty(_sent);
        }

        [Test]
        public void AFrameWithoutTheFieldSaysNothingOfTheLook()
        {
            var look = Client();
            Tell(@"""avatars"":{}");
            Assert.AreEqual(TacSimLookStand.NotTold, look.Stand);
            Tell($@"""self_avatar"":""{Astra().ToWireSpec()}""");
            Tell(@"""self_line"":""Another line.""");
            Assert.AreEqual(TacSimLookStand.Saved, look.Stand);
            Assert.AreEqual("Another line.", look.Line);
        }

        [Test]
        public void ALookThatThisClientCannotReadIsNotCalledNone()
        {
            var look = Client();
            Tell(@"""self_avatar"":""v9:who=knows""");
            Assert.IsFalse(look.IsTold);
        }

        [Test]
        public void AResetOnAnotherDevice_IsToldByAChange()
        {
            var look = Client();
            Tell($@"""self_avatar"":""{Astra(4).ToWireSpec()}""");
            Tell(@"""updates"":{""#7"":null}");
            Assert.AreEqual(TacSimLookStand.None, look.Stand);
            CollectionAssert.IsEmpty(_sent);
        }

        [Test]
        public void TheLookOfTheLoginWaitsForAVoidOffer_AndReadsSentOnlyWhenItWent()
        {
            var look = Client();
            look.Begin(Astra(), isPickedHere: true);
            Tell(@"""self_avatar"":null");
            Assert.AreEqual(TacSimLookStand.None, look.Stand, "nobody knows yet whether there is an offer");
            CollectionAssert.IsEmpty(_sent);
            TacSimPortFeedTests.SayNothingChanged(MushWsClient.LatestInstance);
            Tell(@"""self_avatar"":null");
            CollectionAssert.AreEqual(new[] { "+avatar/set " + Astra().ToWireSpec() }, _sent);
            Assert.AreEqual(TacSimLookStand.Sent, look.Stand);
        }

        [Test]
        public void AfterARemovalThePickedLookDoesNotGoOutAgain()
        {
            var look = Client();
            TacSimPortFeedTests.SayNothingChanged(MushWsClient.LatestInstance);
            Tell($@"""self_avatar"":""{Astra(4).ToWireSpec()}""");
            look.SetOpen(true);
            look.Removed();
            Tell(@"""self_avatar"":null");
            Tell(@"""self_avatar"":null");
            CollectionAssert.IsEmpty(_sent);
            Assert.AreEqual(TacSimLookStand.None, look.Stand);
        }

        [Test]
        public void WithTheWindowClosed_TheLogSaysThatTheLookWasNotKept()
        {
            var look = Client();
            Tell($@"""self_avatar"":""{Astra().ToWireSpec()}""");
            look.SetOpen(true);
            look.PickHairColor(4);
            look.Went();
            look.SetOpen(false);
            Assert.AreEqual(Astra(4).ToWireSpec(), Shown);
            Tell($@"""self_avatar"":""{Astra().ToWireSpec()}""");
            Assert.AreEqual(Astra().ToWireSpec(), Shown);
            StringAssert.Contains("The game did not confirm your new look, so it was not kept.", _coord.Hud.ChatLogSnapshot);
        }

        [Test]
        public void TheFigureOfThePlayerFollowsThePickedLook()
        {
            var look = Client();
            Tell($@"""self_avatar"":""{Astra().ToWireSpec()}""");
            look.SetOpen(true);
            look.PickHairColor(4);
            Assert.AreEqual(Astra(4).ToWireSpec(), Shown);
            look.SetOpen(false);
            Assert.AreEqual(Astra().ToWireSpec(), Shown);
        }
    }
}
