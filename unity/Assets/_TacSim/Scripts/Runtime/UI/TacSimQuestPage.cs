using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Net;
using TacSim.World;

namespace TacSim.UI
{
    /// <summary>What the page of a quest says and which acts it has, made anew at each draw.</summary>
    public sealed partial class TacSimQuestJournal
    {
        /// <summary>All that it asks is met, and nothing of it is still in the rig: it only has to be handed in.</summary>
        private bool IsReadyToTurnIn(MushActiveQuest quest) =>
            !QuestNeedsRigRecovery(quest) && (quest.CanFinishNow || quest.ReadyToFinish || quest.CanCheckNow && quest.Checkpoints.All(step => step.Checked || step.LiveReady));

        /// <summary>What stands in the panel now. Null closes it.</summary>
        private TacSimPanelPage QuestPage()
        {
            if (LatestPanel == null) return null;
            _pageCountsDown = false;
            _drawnIn = _shownRoomEntry;
            _drawnWay = TrackerWay;
            var active = FindActiveByKey(DialogQuestKey);
            if (active != null) return PageOf(active);
            var offer = FindAvailableByKey(DialogQuestKey);
            if (offer != null)
            {
                _offeredIn = LatestPanel.RoomId;
                return PageOf(offer);
            }
            var done = LatestPanel.Completed.Find(quest => quest.Key == DialogQuestKey);
            if (done != null) return PageOf(done);
            // The feed has the offers of this room alone, so an offer does not end when the player walks out. Its page does.
            return _offeredIn != null && _offeredIn != LatestPanel.RoomId ? null : GonePage();
        }

        private TacSimPanelPage Page(string kind, TacSimPanelHead head, Action<TacSimPanelColumn> body, Action<TacSimPanelColumn> foot)
        {
            _pageTitle = head.Title;
            if (_fromJournal) (head.BackTo, head.Back) = ("Journal", BackToJournal);
            var others = CollectNpcDialogKeys(DialogNpcId);
            int at = others.IndexOf(DialogQuestKey);
            if (at >= 0 && others.Count > 1) (head.Next, head.GoNext) = ($"Quest {at + 1} of {others.Count}", CycleNpcDialogQuest);
            // A quest that is over is none of them, and the person can still have others.
            else if (at < 0 && others.Count > 0) (head.Next, head.GoNext) = (others.Count == 1 ? "1 more quest" : $"{others.Count} more quests", CycleNpcDialogQuest);
            return new TacSimPanelPage
            {
                Key = $"{kind}:{DialogQuestKey}", PersonId = string.IsNullOrEmpty(DialogNpcId) ? null : DialogNpcId, Head = head, Body = body, Foot = foot,
                Hear = HearOnPage, Sent = SentFromPage,
            };
        }

        // ---- The head -----------------------------------------------------------------------------------------

        private static string Join(params string[] parts) => string.Join(" · ", parts.Where(part => !string.IsNullOrEmpty(part)));

        private static string TourWords(int step) => step > 0 ? $"guided tour, step {step} of {TourSteps}" : null;
        private static (int At, int Of, bool IsOver)? TicksOf(int step, bool isOver = false) => step > 0 ? (step, TourSteps, isOver) : ((int, int, bool)?)null;

        private static string Known(string name) => string.IsNullOrEmpty(name) ? "somebody" : name;

        /// <summary>Who takes the quest in, and nobody is he or she: no feed says it.</summary>
        private static string TakerWords(bool isHere, string giverId, string giver, string takerId, string taker) =>
            isHere ? "Turn in here"
            : string.IsNullOrEmpty(taker) ? null
            : !string.IsNullOrEmpty(giver) && giverId == takerId && giver == taker ? "Turn in to the same person"
            : $"Turn in to: {taker}";

        // ---- An offer -----------------------------------------------------------------------------------------

        private TacSimPanelPage PageOf(MushAvailableQuest offer)
        {
            int step = GuidedStepNumber(offer.Key);
            bool sameTaker = offer.TurnInId == offer.GiverId;
            var page = Page("offer", new TacSimPanelHead
            {
                Accent = TacSimPanelAccent.Amber, Mark = TacSimMark.Offer, Title = offer.Title, Ticks = TicksOf(step),
                Kicker = Join("Quest offered", TourWords(step)),
                Line = Join(string.IsNullOrEmpty(offer.GiverName) ? null : $"Offered by {offer.GiverName}", TakerWords(sameTaker, null, null, offer.TurnInId, offer.TurnInName)),
            }, column =>
            {
                WriteClosingWords(column, offer.GiverId);
                column.Words(offer.Introduction);
                WriteSteps(column, RowsOf(offer));
                WriteEnd(column, offer.RewardSummary, offer.AllowRestart);
            }, column =>
            {
                WriteOutcome(column);
                column.Acts(TacSimActRow.FirstWide, TacSimKitButton.Primary, PrimaryAct(null, offer),
                    new TacSimAct { Id = $"offer:{offer.Key}:later", Label = "Not now", Local = CloseQuestDialog }, EndAct(null, offer));
                WriteShops(column, inFoot: true);
            });
            page.EndsWithRoom = true;
            return page;
        }

        // ---- A quest in hand ----------------------------------------------------------------------------------

        private TacSimPanelPage PageOf(MushActiveQuest quest)
        {
            int step = GuidedStepNumber(quest.Key), recorded = RecordedOf(quest);
            bool rigFirst = QuestNeedsRigRecovery(quest), isReady = IsReadyToTurnIn(quest);
            var page = Page("quest", new TacSimPanelHead
            {
                Accent = rigFirst ? TacSimPanelAccent.Red : isReady ? TacSimPanelAccent.Green : TacSimPanelAccent.Amber,
                Mark = rigFirst || isReady ? TacSimMark.TurnIn : TacSimMark.InHand,
                Title = quest.Title, Ticks = TicksOf(step),
                Kicker = rigFirst ? Join("Recover rig first", TourWords(step)) : isReady ? Join("Ready to turn in", TourWords(step))
                    : Join("In hand", TourWords(step), quest.Checkpoints.Count > 1 ? $"{recorded} of {quest.Checkpoints.Count} recorded" : null),
                Line = Join(string.IsNullOrEmpty(quest.GiverName) ? null : $"From {quest.GiverName}", TakerWords(quest.TurnInHere, quest.GiverId, quest.GiverName, quest.TurnInId, quest.TurnInName)),
            }, column => WriteQuest(column, quest, rigFirst, isReady), column =>
            {
                WriteOutcome(column);
                var primary = PrimaryAct(quest, null);
                // Whom it asks and for which step takes the whole width.
                if (primary != null)
                {
                    // One step can be recorded, and the quest goes on elsewhere.
                    bool goesOn = !primary.IsOut && !rigFirst && !isReady;
                    column.Acts(TacSimActRow.FirstWide, TacSimKitButton.Primary, primary, goesOn ? WayOn(quest) : null, primary.IsOut ? null : EndAct(quest, null));
                }
                else
                {
                    TacSimAct track = TrackAct(quest), route = WayOn(quest);
                    // To give the quest up is never the one act of the page.
                    var close = track.Offered || route != null ? null : new TacSimAct { Id = $"quest:{quest.Key}:close", Label = "Close", Local = CloseQuestDialog };
                    column.Acts(TacSimActRow.FirstWide, TacSimKitButton.Primary, track, route, close, EndAct(quest, null));
                }
                WriteShops(column, inFoot: true);
            });
            page.Feeds = (quest.Checkpoints.Exists(one => !one.Checked && one.Objective?.Kind == LicenseStep) ? TacSimPanelFeeds.License : TacSimPanelFeeds.None) |
                (quest.Checkpoints.Exists(one => !one.Checked && one.Objective?.Kind == RigStep) ? TacSimPanelFeeds.Rigs : TacSimPanelFeeds.None) |
                (quest.Checkpoints.Exists(one => !one.Checked && one.Objective?.Kind == "market_purchase") ? TacSimPanelFeeds.Board : TacSimPanelFeeds.None);
            return page;
        }

        private void WriteQuest(TacSimPanelColumn column, MushActiveQuest quest, bool rigFirst, bool isReady)
        {
            WriteClosingWords(column, DialogNpcId);
            if (!string.IsNullOrEmpty(quest.Introduction))
            {
                string about = $"{quest.Key}/about";
                bool isOpen = IsUnfolded(about, false);
                _about.Draw("What this is about", isOpen, column.Width);
                column.Put(_about.Root, TacSimQuestFold.Height);
                if (isOpen) column.Words(quest.Introduction);
            }
            var rows = RowsOf(quest);
            WriteSteps(column, rows);

            // Where the server sends the player on, in its own words, when that is neither a step nor the person here.
            if (quest.ReadyToFinish && !quest.CanFinishNow && !rigFirst)
                column.Words($"Every step is recorded. {Known(quest.TurnInName)} takes this quest in{(string.IsNullOrEmpty(quest.NextRoomName) ? string.Empty : $": {WhereIs(quest.NextRoomEntry, quest.NextRoomName)}")}.", TacSimPanelInk.Small);
            else if (!quest.CanCheckNow && !quest.CanFinishNow && !rigFirst && (quest.NextObjectiveReady || quest.Checkpoints.Count > 0 && quest.Checkpoints.All(step => step.Checked)))
                column.Words(string.IsNullOrEmpty(quest.NextInstructions) ? quest.NextStep : quest.NextInstructions, TacSimPanelInk.Small);
            else if (!quest.CanCheckNow && HasNoneToSell(NextStepOf(quest)))
                column.Words($"No {GoodLabel(NextStepOf(quest).Objective.Commodity)} is aboard to sell. The step says where it comes from.{(_boundTradeState.IsOnPad ? " On a pad the rigs take their orders in the vehicle bay." : string.Empty)}", TacSimPanelInk.Small);
            else if (!isReady && !quest.CanCheckNow && !rigFirst && IsDoneHere(NextStepOf(quest)) && rows.Find(row => row.Id == NextStepOf(quest).Id)?.Act == null)
                column.Words("The next step is done here, in this room. Its instructions say how.", TacSimPanelInk.Small);
            else if (!isReady && !quest.CanCheckNow && !rigFirst && IsPersonHere && rows.TrueForAll(row => row.Act == null || row.Act.Label == "Show route"))
                column.Words($"Nothing to do here yet. {Known(quest.TurnInName)} takes this quest in.", TacSimPanelInk.Small);

            // With every step met, the rig can still be at work on the pad, and no row says it.
            if (!rigFirst && NextStepOf(quest) == null && TryGetSiteAct(quest, out var pad) && pad.Command.Length == 0 && pad.Line.Length > 0)
            {
                _pageCountsDown = true;
                column.Words(pad.Line, TacSimPanelInk.Small);
            }

            // What the ship lacks. Goods that a step counts stand there already, and a quest that only has to be handed in asks for the flight alone.
            if (!isReady && !rigFirst && rows.TrueForAll(row => string.IsNullOrEmpty(row.Count)) && TryGetHold(quest, out _, out var goods)) WriteShip(column, goods);
            if (!(isReady && quest.TurnInHere) && !rigFirst && TryGetFlight(quest, out _, out var flight)) WriteShip(column, flight);
            // How long she still flies stands there too when the quest asks nothing of the flight.
            else if (IsAboardShipContext && IsAboardUnderWay) WriteShip(column, new TacSimQuestReadiness(_boundTradeState.VoyageLine, true));

            if (StillToPay(quest) is { } costs)
            {
                column.Label("Still to pay");
                column.Amounts(costs, inCard: true);
            }
            WriteEnd(column, quest.RewardSummary, quest.AllowRestart);
        }

        private static void WriteShip(TacSimPanelColumn column, TacSimQuestReadiness ship)
        {
            if (ship.Words.Length > 0) column.Words(ship.Words, TacSimPanelInk.Small, ship.IsShort ? "Short:" : "Your ship:");
        }

        private static string GoodLabel(string good) => TacSimReference.HasGood(good) ? TacSimReference.Text("goods", good, "label").ToLowerInvariant() : GoodWords(good);

        private string WhereIs(string entry, string name)
        {
            var way = WayTo(entry);
            return way.OtherPort.Length > 0 && !name.Contains(way.OtherPort) ? $"{name}, {way.OtherPort}" : name;
        }

        // ---- The end, and a quest that is gone ----------------------------------------------------------------

        private TacSimPanelPage PageOf(MushCompletedQuest done)
        {
            int step = GuidedStepNumber(done.Key);
            bool isOver = step > 0 && TryGetGuidedTourProgress(out _, out _, out _, out bool all) && all;
            // The next step of the tour, when nobody offers it in this room.
            bool goesOn = TryGetUpcomingTourStep(out var next) && step > 0 && next.Step == step + 1;
            _saidClosing |= _closing?.Quest.Key == done.Key;
            var page = Page("done", new TacSimPanelHead
            {
                Accent = TacSimPanelAccent.Green, IsDone = true, Title = done.Title, Ticks = TicksOf(isOver ? step : Math.Min(step + 1, step > 0 ? TourSteps : 0), isOver),
                Kicker = Join("Quest complete", isOver ? $"guided tour, {TourSteps} of {TourSteps}" : TourWords(step)),
                Line = string.IsNullOrEmpty(done.TurnInName) ? null : $"Taken in by {done.TurnInName}",
            }, column =>
            {
                column.Words(done.Completion, TacSimPanelInk.Plain);
                WriteEnd(column, done.RewardSummary, allowRestart: false);
                if (goesOn) column.Words($"{next.GiverLabel} has step {next.Step} of {TourSteps}: {WhereIs(next.GiverRoomEntry, next.GiverRoomName)}.", TacSimPanelInk.Small, "Next");
            }, column =>
            {
                column.Acts(TacSimActRow.Even, TacSimKitButton.Primary,
                    goesOn && LeadsTo(next.GiverRoomEntry) ? new TacSimAct { Id = $"done:{done.Key}:route", Label = "Show route", Kind = TacSimKitKind.Way, Local = () => ShowRouteTo(done.Key, next.GiverRoomEntry, isNext: false) } : null,
                    JobsBoard($"done:{done.Key}:jobs"));
                WriteShops(column, inFoot: true);
            });
            page.EndsWithRoom = IsPersonHere;
            return page;
        }

        private TacSimPanelPage GonePage() => Page("gone", new TacSimPanelHead
        {
            Accent = TacSimPanelAccent.Plain, Kicker = "Quest", Title = _pageTitle.Length > 0 ? _pageTitle : "Quest",
        }, column => column.Words("This quest is no longer open."), column =>
        {
            column.Acts(TacSimActRow.Even, TacSimKitButton.Primary, new TacSimAct { Id = "gone:close", Label = "Close this page", Local = CloseQuestDialog });
            WriteShops(column, inFoot: true);
        });

        // ---- The parts of the body ----------------------------------------------------------------------------

        /// <summary>What this person said when the quest before was turned in: whole, since it can ask for something.</summary>
        private void WriteClosingWords(TacSimPanelColumn column, string npcId)
        {
            if (_closing == null || _closing.Value.TakerId != npcId || string.IsNullOrEmpty(_closing.Value.Quest.Completion)) return;
            _saidClosing = true;
            column.Band(TacSimPanelTone.Done, _closing.Value.Quest.Completion);
        }

        private void WriteSteps(TacSimPanelColumn column, List<TacSimQuestRow> rows)
        {
            if (rows.Count > 0) column.Put(_stepRows.Root, _stepRows.Draw(rows, column.Width, QuestPanel.LinesOf));
        }

        private void WriteEnd(TacSimPanelColumn column, string reward, bool allowRestart)
        {
            if (!string.IsNullOrEmpty(reward)) column.Words(reward, TacSimPanelInk.Small, "Reward");
            if (allowRestart) column.Words("Optional. You can abandon and restart it at any time.", TacSimPanelInk.Small);
            WriteShops(column, inFoot: false);
        }

        /// <summary>A keeper with a quest still has their shop. Two of its counters have room in the foot, and any other stands at the end of the page.</summary>
        private void WriteShops(TacSimPanelColumn column, bool inFoot)
        {
            const int most = 2;
            var shops = IsPersonHere ? ShopsOfKeeper?.Invoke(DialogNpcId) : null;
            if (shops == null) return;
            var acts = (inFoot ? shops.Take(most) : shops.Skip(most)).Select(shop => new TacSimAct
            {
                Id = $"counter:{shop.Id ?? shop.DeskCommand}", Label = shop.OpenLabel, Local = () =>
                {
                    CloseQuestDialog();
                    OnOpenShopRequested?.Invoke(shop);
                },
            }).ToArray();
            if (acts.Length > 0) column.Acts(TacSimActRow.Even, TacSimKitButton.Wide, acts);
        }

        /// <summary>
        /// How the last press ended, over the button of it, when the quest itself does not say it. A refusal of the act of a step stands in
        /// its row. One that can be the answer to another command belongs to no row, and stands here.
        /// </summary>
        private void WriteOutcome(TacSimPanelColumn column)
        {
            if (_check.Is != TacSimQuestCheck.What.Step || _check.Ended == TacSimQuestCheck.End.Unclear) column.Line(_check.Says, _check.Ended == TacSimQuestCheck.End.Refused ? TacSimKitLine.Tone.Refused : TacSimKitLine.Tone.Reason);
        }

        // ---- The acts of the foot -----------------------------------------------------------------------------

        /// <summary>
        /// The act that brings the whole quest on: to take it, to fetch the rig home, to have its steps recorded, or to hand it in. Null when
        /// there is none of these now.
        /// </summary>
        internal TacSimAct PrimaryAct(MushActiveQuest quest, MushAvailableQuest offer)
        {
            TacSimAct Of(string what, TacSimQuestCheck.What press, string label, string command, TacSimKitKind kind, string outWords = "Sent")
            {
                string key = quest?.Key ?? offer.Key;
                var act = TacSimAct.Free(_check.Is == press && _check.Ended == TacSimQuestCheck.End.NoAnswer ? "Try again" : label, command);
                (act.Id, act.Kind, act.OutWords, act.IsOut) = ($"quest:{key}:{what}", kind, outWords, _check.RunsAs(press, key));
                return act;
            }

            if (quest == null)
                return offer == null ? null : Of("accept", TacSimQuestCheck.What.Accept, "Accept quest", offer.AcceptCmd, TacSimKitKind.Quest);
            if (QuestNeedsRigRecovery(quest))
            {
                var act = Of("recover", TacSimQuestCheck.What.Recover, "Recover rig", TacSimRecoverRig.Command, TacSimKitKind.Quest);
                var rigs = GetComponent<TacSimRigProgress>();
                string why = rigs != null ? rigs.WhyNot(act.Command) : null;
                if (why == null) return act;
                // The rig is on its way: that is the answer.
                if (_check.Is == TacSimQuestCheck.What.Recover) _check.Stop();
                _pageCountsDown = true;
                (act.Command, act.Reason, act.IsOut) = (null, why, false);
                return act;
            }
            if (quest.CanFinishNow) return Of("finish", TacSimQuestCheck.What.Finish, "Complete quest", quest.FinishCmd, TacSimKitKind.Ready, "Turning in...");
            // The turn-in is out, or the steps are being recorded, and a frame that says less has come between.
            if (quest.CanCheckNow || _check.RunsAs(TacSimQuestCheck.What.Verify, quest.Key))
                return Of("verify", TacSimQuestCheck.What.Verify, quest.TurnInHere ? "Verify and turn in" : "Verify objective", quest.CheckCmd,
                    IsReadyToTurnIn(quest) ? TacSimKitKind.Ready : TacSimKitKind.Normal, CheckingWords(quest));
            return null;
        }

        /// <summary>`Checking with Rosalind Qureshi-Mbeki, step 3 of 4...`. Away from the person nobody is asked.</summary>
        private static string CheckingWords(MushActiveQuest quest)
        {
            string who = quest.TurnInHere && !string.IsNullOrEmpty(quest.TurnInName) ? $" with {quest.TurnInName}" : string.Empty;
            string step = quest.Checkpoints.Count > 1 ? $", step {Math.Min(RecordedOf(quest) + 1, quest.Checkpoints.Count)} of {quest.Checkpoints.Count}" : string.Empty;
            return $"Checking{who}{step}...";
        }

        private TacSimAct TrackAct(MushActiveQuest quest) => new TacSimAct
        {
            Id = $"quest:{quest.Key}:track", Label = "Track on HUD", Offered = !IsOnHud(quest.Key), Local = () =>
            {
                TrackQuest(quest.Key);
                CloseQuestDialog();
            },
        };

        /// <summary>Gives the quest up, or turns the offer down. Its deed says whether it can be had again.</summary>
        private TacSimAct EndAct(MushActiveQuest quest, MushAvailableQuest offer)
        {
            bool isOffer = quest == null, again = isOffer ? offer.AllowRestart : quest.AllowRestart;
            string command = isOffer ? offer.DeclineCmd : quest.AbandonCmd, title = isOffer ? offer.Title : quest.Title;
            if (string.IsNullOrEmpty(command) || isOffer && again) return null;
            string key = isOffer ? offer.Key : quest.Key;
            return new TacSimAct
            {
                Id = $"quest:{key}:end", Label = isOffer ? "Decline" : "Abandon quest", Asks = isOffer ? "Confirm decline" : "Confirm abandon", Kind = TacSimKitKind.Destructive, Command = command,
                Names = $"{(isOffer ? "declines" : "abandons")} {title}. {(again ? "You can take it again at any time." : "This is for good.")}",
                IsOut = _check.RunsAs(isOffer ? TacSimQuestCheck.What.Decline : TacSimQuestCheck.What.Abandon, key),
            };
        }
    }
}
