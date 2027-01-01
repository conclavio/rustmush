using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.World;

namespace TacSim.UI
{
    /// <summary>The acts of a rig that have no card of their own yet: what lies beside it, what it tows, and the whole plan. They stand in the menu `More`.</summary>
    internal sealed partial class TacSimGround
    {
        internal const string PickUpId = "rig:pickup:", ScrapId = "rig:scrap:", TowId = "rig:tow", ReleaseId = "rig:release", LoadId = "rig:load", ShowPlanId = "plan:show";
        /// <summary>A rig takes hold of a thing on its own square or on the one beside it.</summary>
        private const int ReachMetres = 10;

        /// <summary>An act of the menu, its name on a button, and the short words at the right end of its row.</summary>
        internal readonly struct MoreAct
        {
            internal readonly TacSimAct Act;
            internal readonly string Name, Aside;
            internal MoreAct(string name, TacSimAct act, string aside = null) => (Name, Act, Aside) = (name, act, aside);
        }

        private static string PlaceOf(TacSimSiteView.Thing thing) => thing.M == 0 ? "here" : $"{thing.M} m {thing.Dir}".TrimEnd();

        /// <summary>
        /// Those that the picked rig has now. A crate and remains have a number, and it always goes out with the order: without it the server takes the first
        /// in its record, which need not be the nearest. What the rig only remembers has no act.
        /// </summary>
        internal IReadOnlyList<MoreAct> More
        {
            get
            {
                var (acts, rig) = (new List<MoreAct>(), RigNow(Slot));
                if (Site == null || rig.IsAway) return acts;
                if (rig.IsOut)
                {
                    var near = Site.OnGround.Where(thing => !thing.IsRemembered && thing.M <= ReachMetres).ToList();
                    foreach (var crate in near.Where(thing => thing.What == "cargo" && thing.Number != null))
                        acts.Add(new MoreAct("Pick up", Act($"{PickUpId}{crate.Number}", $"Pick up the crate · {PlaceOf(crate)}", $"pickup {crate.Number} go")));
                    if (near.Find(thing => thing.What is "casualty" or "wreck") is { } hull) acts.Add(new MoreAct("Tow", Act(TowId, $"Tow the {hull.What} · {PlaceOf(hull)}", "tow go"), "takes the nearest"));
                    acts.Add(new MoreAct("Release", Act(ReleaseId, "Release the tow", "release go")));
                    acts.Add(new MoreAct("Load", Act(LoadId, "Load into the bay", "load go", names: "loads the tow into the bay. The log has what the server says of it.")));
                    foreach (var remains in near.Where(thing => thing.What == "remains" && thing.Number != null))
                        acts.Add(new MoreAct("Scrap", Act($"{ScrapId}{remains.Number}", $"Scrap the remains · {PlaceOf(remains)}", $"scrap {remains.Number} go",
                            names: $"breaks up the remains {PlaceOf(remains)}{(remains.M == 0 ? string.Empty : " where they lie")}. It cannot be taken back.", kind: TacSimKitKind.Destructive, asks: "Confirm scrap")));
                }
                if (rig.Plan != null) acts.Add(new MoreAct("Show", new TacSimAct { Id = ShowPlanId, Label = "Show the plan in the log", Command = Tv("plan show") }));
                return acts;
            }
        }

        /// <summary>
        /// A press on an act of the menu. The first one for a load also asks the server to look at it: its answer alone says whose hull that is, and it
        /// stands in the log.
        /// </summary>
        internal void PressMore(string id)
        {
            var act = More.FirstOrDefault(one => one.Act.Id == id).Act;
            if (act == null || !Acts.CanGo(act)) return;
            bool isLook = id == LoadId && !Acts.IsArmed(act);
            Acts.Press(act);
            if (isLook && Acts.IsArmed(act)) _hud.SendCommand(Tv("load"));
        }

        /// <summary>Why this act is off, in the few words that a row of the menu has room for, or null.</summary>
        internal string ShortlyOff(TacSimAct act) => Acts.CanGo(act) ? null
            : act.IsOn ? "no connection" : Board?.Refuses(OrderOf(act.Id))?.OnButton ?? Board?.FieldRefuses(OrderOf(act.Id))?.OnButton ?? "not now";

        private string OrderOf(string id)
        {
            string word = id.StartsWith(PickUpId, StringComparison.Ordinal) ? "pickup" : id.StartsWith(ScrapId, StringComparison.Ordinal) ? "scrap" : id.Substring(id.IndexOf(':') + 1);
            return Tv($"{word} go");
        }

        // ---- A plan ------------------------------------------------------------------------------------------

        /// <summary>It files what is ticked, with one press: the form is the first step. The server answers for claims, distances and hours.</summary>
        internal TacSimAct FilePlan(TacSimRigPlan plan)
        {
            string why = First(PlanForm.Reason, RigNow(Slot).IsAway ? $"Rig {Slot} is not on this site." : null, IsOfAnotherPick ? "The map is being read." : null, plan.Ticks.Count == 0 ? TacSimRigPlan.TickFirst : null);
            return new TacSimAct { Id = TacSimRigPlan.FileId, Label = "File the plan", Command = why == null ? plan.Line(Slot, Tab) : null, Reason = why, GoesOnce = true, Kind = TacSimKitKind.Leads, After = plan.Filed };
        }

        /// <summary>
        /// The ticks go by what is known now. The form closes when the rig works a plan: the one that was filed here, whose ticks are done with, or one that
        /// came from somewhere else. It closes too for a rig that is not here.
        /// </summary>
        internal void Keep(TacSimRigPlan plan)
        {
            plan.See(Slot, Site, IsOfAnotherPick);
            if (Refusals.Of(TacSimRigPlan.FileId) != null)
            {
                plan.Refused();
                Acts.WasRead(TacSimRigPlan.FileId);
            }
            var rig = RigNow(Slot);
            if (!rig.WorksPlan && !rig.IsAway) return;
            if (rig.WorksPlan && plan.IsFiled)
            {
                plan.Forget();
                Acts.WasRead(TacSimRigPlan.FileId);
            }
            Plans = false;
        }

        /// <summary>The line of what goes on says this already: what the rig does, an open field, no connection, or a ramp that is up.</summary>
        internal bool IsSaidOnTheLine(string why) => why == TacSimGroundWords.Holds(RigNow(Slot)) || why == Board?.Field?.Line || why == Acts.WhyNot || why == WhyTheRampIsUp || why == WhyBlind;

        /// <summary>The whole screen, seen from a part of the right column, for a list that opens there.</summary>
        internal UnityEngine.Rect ScreenFrom(float y)
        {
            float left = _placed.Screen.x - Side - ColumnWidth, top = ColumnTop + y - _content.anchoredPosition.y;
            return new UnityEngine.Rect(Between - left, Between - top, _placed.Screen.x - 2f * Between, _placed.Screen.y - 2f * Between);
        }
    }
}
