using System;
using System.Collections.Generic;
using TacSim.Character;
using TacSim.Net;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Core
{
    /// <summary>
    /// Who and what is around the player while they walk: the target that they picked, with its acts, and what the names over people
    /// and the prompt of the keys say.
    /// </summary>
    public sealed partial class TacSimGameCoordinator
    {
        private readonly List<WorldInteractable> _peopleHere = new List<WorldInteractable>();
        private readonly List<TacSimPersonLabel> _peopleLabels = new List<TacSimPersonLabel>();

        private bool Walks => ActiveStage == TacSimActiveStage.StationWalk || ActiveStage == TacSimActiveStage.ShipInteriorWalk;

        private void BindPeople()
        {
            Hud.Around = new TacSimAround
            {
                Of = AboutOne,
                IsOpen = IsOpenAlready,
                Feet = () => Player != null ? Player.transform.position : Vector3.zero,
                Camera = () => CameraRig != null && CameraRig.ControlledCamera != null ? CameraRig.ControlledCamera : Camera.main,
                Use = () => Player?.PressUse(),
                Talk = () => Player?.PressTalk(),
                ClearTarget = () =>
                {
                    if (_footWalkToRoom != null) StopFootWalk();
                    Player?.ClearSelectedTarget();
                },
            };
        }

        /// <summary>While the player walks, every 0.15 s. The figures of the distance run with them.</summary>
        partial void FollowTarget()
        {
            // The old card is for docking, space, the arena and the replay.
            Hud.UnitFrames.ClearTarget();
            ShowTarget(Player != null ? Player.SelectedTarget : null);
            Hud.RefreshPrompt();

            _peopleHere.Clear();
            if (_isAboardShip) ShipInterior?.AddPeople(_peopleHere);
            else StationWorld?.AddPeople(_peopleHere);
            _peopleLabels.Clear();
            foreach (var who in _peopleHere)
            {
                var it = AboutOne(who);
                _peopleLabels.Add(new TacSimPersonLabel(who, it.Name, it.Role, it.Mark, Player != null && Player.SelectedTarget == who));
            }
            Hud.PeopleMarks?.Take(_peopleLabels);
        }

        /// <summary>
        /// The player picked another target, or what is known of it is news. The ring on the ground is also around what is only in
        /// focus, but the frame is for the one that was picked: the prompt has the words for the other.
        /// </summary>
        private void SyncTarget()
        {
            var picked = Player != null ? Player.SelectedTarget : null;
            if (_footWalkToRoom != null && _footWalkTo != picked) StopFootWalk();
            var ringed = Player != null ? Player.EffectiveTarget : null;
            if (Walks && ringed != null && ringed.isActiveAndEnabled) TargetRing?.SetTarget(ringed);
            else TargetRing?.ClearTarget();
            ShowTarget(Walks ? picked : null);
        }

        private void SyncTargetFrameForInteractable(WorldInteractable wi)
        {
            if (Walks && wi != null && wi.isActiveAndEnabled) TargetRing?.SetTarget(wi);
            ShowTarget(Walks ? wi : null);
        }

        private void ShowTarget(WorldInteractable wi)
        {
            if (Hud?.TargetFrame == null) return;
            if (wi == null || !wi.isActiveAndEnabled) Hud.TargetFrame.Hide();
            else Hud.TargetFrame.Show(CardOf(wi));
        }

        // ---- What is known of one -----------------------------------------------------------------------------

        private TacSimNearby AboutOne(WorldInteractable wi)
        {
            var it = TacSimNearby.Of(wi);
            if (Player != null)
            {
                it.Metres = TacSimDeskTalk.Metres(wi, Player.transform.position);
                it.InReach = IsInReach(wi);
            }
            if (!it.IsPerson)
            {
                it.WhyShut = WhyShut(wi);
                if (it.WhyShut != null) it.Mark = TacSimMark.Blocked;
                it.IsQuestPlace = !_isAboardShip && StationWorld != null && StationWorld.IsQuestDesk(wi);
                return it;
            }
            if (it.IsPilot) return it;

            if (Hud?.QuestJournal != null && Hud.QuestJournal.TryGetNpcRoomQuestMarker(wi.actorId, it.Name, out var news, out int more))
            {
                it.News = news;
                it.More = more;
                it.Mark = news.IsPassenger ? TacSimMark.Passenger
                    : !news.IsQuestMarker ? TacSimMark.Crew
                    : IsMark(news, "turn_in") ? TacSimMark.TurnIn
                    : IsMark(news, "available") ? TacSimMark.Offer
                    : TacSimMark.InHand;
                if (it.Mark == TacSimMark.TurnIn && IsStep6RigRecoveryRequired() &&
                    (string.IsNullOrEmpty(news.QuestKey) || news.QuestKey.IndexOf("surface_mining", StringComparison.OrdinalIgnoreCase) >= 0))
                {
                    it.Mark = TacSimMark.Blocked;
                    it.RigFirst = OreAboard();
                }
            }
            it.Role = it.Mark == TacSimMark.Passenger ? "Passenger" : it.Mark == TacSimMark.Crew ? "For hire" : ShopOf(wi, it.Name) ?? (it.About.Length > 0 && it.About.Length <= LongestRole ? it.About : null);
            return it;
        }

        /// <summary>Whether the player can use this from where they stand.</summary>
        private bool IsInReach(WorldInteractable wi)
        {
            Vector3 feet = Player.transform.position;
            return Vector3.Distance(feet, wi.transform.position) <= wi.maxInteractDistance || TacSimDeskTalk.IsInReach(wi, ThirdPersonPlayerController.EyeAt(feet));
        }

        /// <summary>How many letters of what the cast says of a person fit over their head.</summary>
        private const int LongestRole = 40;

        private static bool IsMark(MushNpcQuestMarker news, string kind) => string.Equals(news.Marker, kind, StringComparison.OrdinalIgnoreCase);

        /// <summary>The shop that this person keeps, or null. Before the port has answered, the reference data says it.</summary>
        private string ShopOf(WorldInteractable who, string name)
        {
            var shops = Hud.ShopsOfKeeper(who.actorId);
            if (shops.Count > 0) return shops[0].Name;
            if (_isAboardShip || StationWorld == null || TradeState == null || TradeState.Shops.Count > 0) return null;
            string room = StationWorld.ActiveRoomEntryId;
            string id = TacSimShops.CounterOf(room, name);
            return id == null ? null : TacSimShops.CountersIn(room).Find(shop => shop.Id == id).Name;
        }

        /// <summary>`Carbon ore: 0 of 1 t aboard`.</summary>
        private string OreAboard()
        {
            if (Hud?.QuestJournal == null || !Hud.QuestJournal.TryGetActiveSurfaceMiningStatus(out var mining)) return string.Empty;
            string ore = (mining.TargetOreSlug ?? string.Empty).Replace('_', ' ');
            ore = ore.Length > 0 ? char.ToUpperInvariant(ore[0]) + ore.Substring(1) : "Ore";
            return $"{ore}: {TradeState.GetHoldCommodityQuantity(mining.TargetOreSlug)} of 1 t aboard";
        }

        /// <summary>Why this cannot be used now, as a sentence, or null.</summary>
        private string WhyShut(WorldInteractable wi)
        {
            string reason = ResolveWorldInteractableBlockReason(wi);
            return reason.Length == 0 ? null : reason == TacSimPadRule.LockReason ? "The ship is on a pad. The outer lock stays sealed." : reason;
        }

        private string ResolveWorldInteractableBlockReason(WorldInteractable wi)
        {
            if (wi == null) return string.Empty;
            bool hullWrecked = SpaceStage != null && SpaceStage.IsHullWrecked;
            bool dockingActive = SpaceStage != null && SpaceStage.IsDockingActive;
            bool voyageActive = TradeState != null && TradeState.HasActiveVoyage;
            if (wi.kind == InteractableKind.AirlockDisembark)
            {
                if (hullWrecked) return "The hull is wrecked. The airlock is locked.";
                if (dockingActive) return "The ship is docking. The airlock is locked.";
                if (voyageActive) return "The ship is under way. The airlock is sealed.";
                if (TradeState != null && TradeState.IsOnPad) return TacSimPadRule.LockReason;
            }
            if (ActiveStage == TacSimActiveStage.ShipInteriorWalk &&
                (wi.kind == InteractableKind.SimulatorPodBoard ||
                 string.Equals(wi.commandOrKey, "ui:open_sim", StringComparison.OrdinalIgnoreCase)))
            {
                if (hullWrecked) return "The hull is wrecked. The simulator bay is off.";
                if (dockingActive) return "The ship is docking. The simulator bay is locked.";
            }
            return string.Empty;
        }

        // ---- The card of the target -----------------------------------------------------------------------------

        /// <summary>`2.3 m`, `11.0 m · walk closer` or `1.8 m · blocked`.</summary>
        internal static string DistanceText(float? metres, bool inReach, bool blocked) =>
            TacSimNearby.Joined(TacSimNearby.Far(metres), blocked ? "blocked" : inReach ? null : "walk closer");

        private TacSimTargetCard CardOf(WorldInteractable wi)
        {
            var it = AboutOne(wi);
            var card = new TacSimTargetCard
            {
                Of = wi, Name = it.Name, Mark = it.Mark, IsQuestPlace = it.IsQuestPlace, IsShut = it.WhyShut != null, IsBlocked = it.WhyShut != null || it.RigFirst != null,
                Reason = it.WhyShut, Distance = DistanceText(it.Metres, it.InReach, it.WhyShut != null), About = it.News?.QuestKey ?? string.Empty,
            };
            if (!it.InReach) card.Acts.Add(WalkCloser(wi));
            if (!it.IsPerson) ActsOfThing(card, wi, it);
            else if (it.IsPilot) ActsOfPilot(card, it);
            else ActsOfPerson(card, wi, it);
            return card;
        }

        private TacSimAct WalkCloser(WorldInteractable wi)
        {
            // Without the server nobody leaves the room, and a walk ends at once.
            string why = Hud.WhyNothingGoes;
            return why != null ? TacSimAct.Off("Walk closer", why) : new TacSimAct { Label = "Walk closer", Local = () => WalkToTarget(wi) };
        }

        private static TacSimAct Opens(string label, Action does) => new TacSimAct { Label = label, Local = does };

        /// <summary>An act that one has to stand near for. The line of the distance says why it is off.</summary>
        private static TacSimAct Near(TacSimNearby it, TacSimAct act) => it.InReach ? act : TacSimAct.Off(act.Label, null);

        private TacSimAct OpensDesk(string label, string desk) => Opens(label, () => ExecutePlayerCommand(desk));

        private static TacSimAct LookAt(string name) => TacSimAct.Free("Look", SafeName(name) is { Length: > 0 } safe ? $"look {safe}" : "look");

        private static string SafeName(string name) => MushProtocol.TryValidateSafeKeywordOrName(name, out string safe) ? safe : string.Empty;

        private void ActsOfPilot(TacSimTargetCard card, TacSimNearby it)
        {
            string safe = SafeName(it.Name);
            card.Line = it.Role;
            card.Acts.Add(Opens("Page", () => Hud.PrefillChatInput(safe.Length > 0 ? $"page {safe}=" : "page ")));
            card.Acts.Add(LookAt(it.Name));
            card.Acts.Add(Opens("Mail", () => Hud.SocialModal?.OpenComposeMailTo(safe)));
        }

        private void ActsOfThing(TacSimTargetCard card, WorldInteractable wi, TacSimNearby it)
        {
            card.Line = it.About;
            // What goes to the server is off while there is none. What opens a window is not.
            string sends = wi.kind == InteractableKind.AirlockBoard ? "+ship/board"
                : wi.kind == InteractableKind.AirlockDisembark ? "+ship/leave"
                : wi.kind == InteractableKind.SimulatorPodBoard ? "board"
                : wi.kind == InteractableKind.GenericCommand && !IsOfTheClient(wi.commandOrKey) ? wi.commandOrKey : null;
            card.Acts.Add(it.WhyShut != null ? TacSimAct.Off("Use", it.WhyShut)
                : Near(it, sends != null ? new TacSimAct { Label = "Use", Command = sends } : Opens("Use", () => HandleWorldInteractable(wi))));
            card.Acts.Add(TacSimAct.Free("Look", "look"));
        }

        /// <summary>Such as `ui:open_sim`: the client does it alone.</summary>
        private static bool IsOfTheClient(string order) => string.IsNullOrEmpty(order) || order.IndexOf(':') > 0;

        private void ActsOfPerson(TacSimTargetCard card, WorldInteractable wi, TacSimNearby it)
        {
            var talk = Near(it, Opens("Talk", () => PressTalkTo(wi)));
            var look = LookAt(it.Name);
            if (it.News == null)
            {
                card.Line = it.About.Length > 0 ? it.About : it.Role ?? string.Empty;
                string safe = SafeName(it.Name);
                card.Acts.Add(talk);
                card.Acts.Add(look);
                card.Acts.Add(Opens("Say", () =>
                {
                    if (safe.Length > 0) Hud.PrefillAddressToNpc(safe);
                    else Hud.PrefillChatInput("say ");
                }));
                return;
            }
            if (!it.News.IsQuestMarker)
            {
                // A passenger or a person for hire: the server's line, and no quest.
                card.Line = it.News.QuestTitle ?? string.Empty;
                card.Acts.Add(talk);
                card.Acts.Add(Near(it, TacSimAct.Free(it.News.IsPassenger ? "Ask fare" : "Crew terms", it.News.Command)));
                card.Acts.Add(look);
                return;
            }

            string title = !string.IsNullOrEmpty(it.News.QuestTitle) ? it.News.QuestTitle : "A quest";
            int step = TacSimQuestJournal.GuidedStepNumber(it.News.QuestKey);
            string rest = TacSimNearby.Joined(title, step > 0 ? $"step {step} of {TacSimQuestJournal.TourSteps}" : null, it.More > 0 ? $"{it.More} more" : null);
            string giver = !string.IsNullOrEmpty(it.News.NpcId) ? it.News.NpcId : wi.actorId;
            TacSimAct Quest(string label, Action otherwise) => Near(it, Opens(label, () =>
            {
                if (Hud?.QuestJournal == null || !Hud.QuestJournal.OpenNpcQuestDialog(giver, it.News.QuestKey)) otherwise();
            }));

            if (it.RigFirst != null)
            {
                card.Line = $"Recover the rig before you turn in: {rest}";
                card.Reason = it.RigFirst;
                card.Acts.Add(new TacSimAct { Label = "Recover rig", Command = TacSimRecoverRig.Command, GoesOnce = true });
                card.Acts.Add(talk);
                card.Acts.Add(look);
                return;
            }
            if (it.Mark != TacSimMark.InHand)
            {
                bool isReady = it.Mark == TacSimMark.TurnIn;
                card.Line = $"{(isReady ? "Ready to turn in" : "Offers a quest")}: {rest}";
                card.Acts.Add(Quest(isReady ? "Turn in" : "Quest", () => HandleWorldInteractable(wi)));
                card.Acts.Add(talk);
                card.Acts.Add(look);
                return;
            }
            var (need, act, _) = NextStepWith(Hud.QuestJournal.FindActiveQuestForNpc(giver, it.Name));
            card.Line = $"In hand: {rest}{(need != null ? $". {need}" : string.Empty)}";
            card.Acts.Add(talk);
            if (act != null) card.Acts.Add(act);
            card.Acts.Add(Quest("Quest", () => Hud?.QuestJournal?.ToggleOpen()));
            if (act == null) card.Acts.Add(look);
        }

        /// <summary>
        /// What the quest in hand waits for, and the act that opens the desk for it. A desk of the port opens from every room of it.
        /// Null when it waits for nothing that a desk here has.
        /// </summary>
        /// <returns>What it waits for, the act with the word of the target frame, and what the act does, for a button with more room.</returns>
        internal (string Need, TacSimAct Act, string Does) NextStepWith(MushActiveQuest quest)
        {
            var journal = Hud.QuestJournal;
            if (quest == null || quest.CanFinishNow || quest.ReadyToFinish) return default;
            if (journal.TryGetQuestPreflightReadinessSummary(quest, out _, out bool isStocked) && !isStocked && journal.TryGetOriginPortRestockNeed(quest, out var restock))
            {
                string buys = $"Buy {restock.CommoditySlug.Replace('_', ' ')}{(restock.RoomName.Length > 0 ? $" at {restock.RoomName}" : string.Empty)}";
                return ($"{buys}.", OpensDesk("Restock", "ui:open_exchange"), buys);
            }
            if (journal.TryGetSuggestedCommand(quest, out _, out string next) && next.StartsWith("+coop/refit", StringComparison.OrdinalIgnoreCase) &&
                journal.TryGetQuestHoldReadinessSummary(quest, out _, out bool isClear))
                return isClear ? ("The hold is clear for the refit.", OpensDesk("Refit", "ui:open_yard"), "Show the Co-op yard")
                    : ("Clear the hold first: sell the cargo and the stores.", OpensDesk("Exchange", TacSimShops.OpenHold), "Clear the hold at the Exchange");
            if (!journal.TryGetNpcQuestQuickAction(quest, out var kind, out string port, out string portName)) return default;
            switch (kind)
            {
                case TacSimQuestJournal.NpcQuestQuickActionKind.CoopEnroll:
                    return ("Enroll a ship at the Co-op desk.", OpensDesk("Enroll", "ui:open_coop_enrol"), EnrollStep);
                case TacSimQuestJournal.NpcQuestQuickActionKind.ExchangeBuy:
                    return ("Buy the cargo at the Exchange.", OpensDesk("Buy", "ui:open_exchange"), "Buy the cargo at the Exchange");
                case TacSimQuestJournal.NpcQuestQuickActionKind.DestSell:
                    return ("Sell the cargo at the Exchange.", OpensDesk("Sell", TacSimShops.OpenHold), "Sell the cargo at the Exchange");
                case TacSimQuestJournal.NpcQuestQuickActionKind.SailPlan:
                    return ($"Sail to {portName}.", Opens("Sail", () =>
                    {
                        if (TradeState != null) TradeState.SelectedDestinationPort = port;
                        ExecutePlayerCommand("ui:open_sailing");
                    }), $"Sailing plan to {portName}");
                default:
                    return default;
            }
        }

        /// <summary>The list of who is here has the button TARGET. It picks the figure, so that the frame, the ring and Tab agree.</summary>
        private void PickPresent(string id, string name)
        {
            _peopleHere.Clear();
            if (_isAboardShip) ShipInterior?.AddPeople(_peopleHere);
            else StationWorld?.AddPeople(_peopleHere);
            var who = _peopleHere.Find(one => !string.IsNullOrEmpty(id) && one.actorId == id);
            if (Walks && who != null) Player?.SelectTarget(who);
            else Hud?.AppendLogLine(TacSimLogLine.OnTheWay($"You cannot see <b>{MushProtocol.EscapeUnityRichText(name)}</b> from where you are."));
        }
    }
}
