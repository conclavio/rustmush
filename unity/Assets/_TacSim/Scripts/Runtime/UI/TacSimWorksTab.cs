using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Net;
using UnityEngine;

namespace TacSim.UI
{
    /// <summary>
    /// The tab Works &amp; yard: its sidebar with twelve sections and the link to the minds, what the works says, and the one desk that every act of the tab
    /// goes through. So one act has one state wherever it stands: in the band, in the strip and in the list.
    /// </summary>
    internal sealed class TacSimWorksTab
    {
        /// <summary>The row of the sidebar that opens the window of the minds.</summary>
        internal const string Minds = "Minds";
        internal const string BodyName = "WorksTabBody";
        private const TacSimWorksSection First = TacSimWorksSection.Refining;
        private static readonly TacSimWorksSection[] Sections = (TacSimWorksSection[])Enum.GetValues(typeof(TacSimWorksSection));

        private readonly TacSimHudController _hud;

        internal TacSimWorksTab(TacSimHudController hud, RectTransform body, Font font)
        {
            _hud = hud;
            Body = body;
            Acts = new TacSimKitDesk(Send, () => hud.WhyNothingGoes, () => IsSeen, () => State.Orders);
            State = new TacSimWorksState(() => hud.Trade, () => hud.QuestJournal?.TrackedWorksStep, id => Acts.IsOut(id), Draw);
            Host = new TacSimDeskHost(hud, body, font, Acts) { Sides = Sides, OnLink = _ => hud.OpenMinds() };
            Host.OnTurned += () => OpenSection = Host.Section;
            Host.Turn(IdOf(First));
            // The line of an act came or went, and a row of another part can read the same act.
            Acts.OnChanged += Draw;
        }

        internal RectTransform Body { get; }
        /// <summary>The desk of every act in the tab. An act of another section than the orders says itself what it waits for (<see cref="TacSimAct.Reads"/>).</summary>
        internal TacSimKitDesk Acts { get; }
        internal TacSimWorksState State { get; }
        internal TacSimDeskHost Host { get; }
        /// <summary>The store of the connection, for a page that reads a section of its own. Null without one.</summary>
        internal PortFeedStore Feeds { get; private set; }

        /// <summary>The id of the open section, such as `Refining`. `tools/tacsim-shot` reads it by this name.</summary>
        public string OpenSection { get; private set; } = string.Empty;
        internal TacSimWorksSection Section => (TacSimWorksSection)Enum.Parse(typeof(TacSimWorksSection), OpenSection);

        /// <summary>
        /// Whether each section has its page. Until then the older tab stands in its place, whole, so that no old row ever stands beside the sidebar.
        /// </summary>
        internal bool Stands => Sections.All(section => Host.PageOf(IdOf(section)) != null);
        /// <summary>It is the open tab of an open window, and the help does not stand in its place. A first press does not live on elsewhere.</summary>
        private bool IsSeen => Stands && _hud.Terminal.IsSeen && _hud.ActiveTradeTab == TradeTerminalTab.Industry && Body.gameObject.activeSelf;

        internal static string IdOf(TacSimWorksSection section) => section.ToString();
        internal static string NameOf(TacSimWorksSection section)
        {
            switch (section)
            {
                case TacSimWorksSection.Orders: return "Your orders";
                case TacSimWorksSection.LightYard: return "Light yard";
                case TacSimWorksSection.HeavyYard: return "Heavy yard";
                case TacSimWorksSection.CoopYard: return "Co-op yard";
                case TacSimWorksSection.ShipBay: return "Ship bay";
                case TacSimWorksSection.CoreShop: return "Core shop";
                case TacSimWorksSection.Posture: return "Posture and captives";
                default: return section.ToString();
            }
        }

        internal void Put(TacSimWorksSection section, ITacSimDeskPage page) => Host.Put(IdOf(section), page);

        // ---- The sidebar ------------------------------------------------------------------------------------------------

        private IReadOnlyList<TacSimKitSideGroup> Sides()
        {
            var quest = SectionOfTheQuest;
            TacSimKitSideGroup Group(string label, params TacSimWorksSection[] sections) =>
                new TacSimKitSideGroup(label, sections.Select(one => new TacSimKitSideRow(IdOf(one), NameOf(one), State.CountOf(one), one == quest)).ToArray());
            var other = Group("Other", TacSimWorksSection.Operations);
            return new[]
            {
                Group("Orders", TacSimWorksSection.Orders), Group("Works", TacSimWorksSection.Refining, TacSimWorksSection.Munitions, TacSimWorksSection.Parts, TacSimWorksSection.Modules),
                Group("Shipyard", TacSimWorksSection.LightYard, TacSimWorksSection.HeavyYard, TacSimWorksSection.CoopYard), Group("Your ship", TacSimWorksSection.ShipBay, TacSimWorksSection.CoreShop, TacSimWorksSection.Posture),
                new TacSimKitSideGroup(other.Label, other.Rows.Append(new TacSimKitSideRow(Minds, "Minds", isLink: true)).ToArray()),
            };
        }

        /// <summary>The section of the recipe that the tracked quest waits for, or null.</summary>
        internal TacSimWorksSection? SectionOfTheQuest => _hud.QuestJournal?.TrackedWorksStep is { } step ? State.SectionOf(step.Objective.Recipe) : null;

        /// <summary>Opens a section, without a draw.</summary>
        /// <param name="section">Null: that of the recipe, or of the quest that waits for the works, and else the one that was open last.</param>
        /// <param name="recipe">Opens its quote too. It sends nothing.</param>
        internal void Turn(TacSimWorksSection? section, string recipe = null)
        {
            if ((section ?? State.SectionOf(recipe) ?? SectionOfTheQuest) is { } to) Host.Turn(IdOf(to));
            if (recipe != null) State.Ask(recipe);
        }

        // ---- What it sends and hears ------------------------------------------------------------------------------------

        /// <summary>The way out of the desk. Each act has its refusal under its own row, so the act is noted before anything goes.</summary>
        private void Send(string lines)
        {
            State.Pressed(Acts.Pressing, lines);
            foreach (string line in lines.Split('\n')) _hud.SendCommand(line);
            if (lines.StartsWith("+works/", StringComparison.Ordinal) || lines.StartsWith("+yard/", StringComparison.Ordinal)) State.Went();
        }

        /// <summary>A line of the client went to the server, from wherever.</summary>
        internal void Sent(string line) => State.Refusals.Sent(line);
        internal void Hear(in TacSimLogLine line) => State.Hear(line);

        // ---- The frame --------------------------------------------------------------------------------------------------

        /// <summary>In every frame. It asks for nothing while it does not stand, or is not the open tab.</summary>
        internal void FollowFeeds(bool isOpen, PortFeedStore feeds)
        {
            Feeds = feeds;
            bool on = isOpen && Stands;
            Host.SetSeen(on);
            State.Follow(on, feeds);
        }

        /// <summary>Takes in what the feeds brought. The window draws the open tab right after.</summary>
        internal void Read() => State.Read();

        internal void Draw()
        {
            if (Stands) Host.Draw();
        }

        /// <summary>In each frame while the tab is open.</summary>
        internal void Follow()
        {
            if (Stands) Host.Follow();
        }

        /// <summary>Asks again for all that the open section shows: `Refresh`, and after something changed the hold or the place of the player.</summary>
        internal void AskAgain()
        {
            if (!Stands) return;
            State.AskAgain();
            Host.Ask();
        }

        internal bool Leaves() => Stands && Host.Leaves();

        /// <summary>Another character plays.</summary>
        internal void Reset()
        {
            State.Forget();
            Acts.Forget();
            Host.Reset(IdOf(First));
        }
    }
}
