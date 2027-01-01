using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.World;
using UnityEngine;

namespace TacSim.UI
{
    /// <summary>
    /// The card at the right of the page Departure: what the picked place is, and in its foot whether the ship can leave. Without a place it is one
    /// sentence, with one act where that helps.
    /// </summary>
    internal sealed class TacSimDepartureCard
    {
        internal const string CardName = "DepartureCard", NoteName = "DepartureNote", DeskId = "sail:desk";
        private const float Pad = 16f, Gap = 12f;

        private readonly TacSimKitCard _card;
        private readonly RectTransform _note;
        private readonly TacSimPagePen _pen;
        private readonly TacSimKitButton _act;
        private bool _isUsed;

        internal TacSimDepartureCard(RectTransform into, Font font, TacSimKitDesk desk)
        {
            _card = new TacSimKitCard(into, CardName, font, desk, TacSimKitCardLook.Page);
            _note = TacSimLogPanel.Framed(into, NoteName, 5f, TacSimPalette.Raised(0.07f), TacSimPalette.Hairline);
            _pen = new TacSimPagePen(_note, font);
            _act = new TacSimKitButton(_note, DeskId, font, desk, TacSimKitButton.Normal, ownLine: false) { OnRaised = true };
            Hide();
        }

        internal TacSimKitCard Card => _card;
        internal TacSimKitButton NoteAct => _act;
        internal bool IsNote => _note.gameObject.activeSelf;
        internal string Shown => _card.Root.gameObject.activeSelf ? _card.Shown : !IsNote ? string.Empty : string.Join("\n", _pen.Says.Append(_act.Says).Where(line => line.Length > 0));

        /// <summary>At the end of a draw: what it did not use goes off the screen. What stays is never switched off for it, since a pane that comes back shows its bar for a frame.</summary>
        internal void End()
        {
            if (!_isUsed) Hide();
            _isUsed = false;
        }

        internal void Hide()
        {
            TacSimKitWords.Switch(_card.Root, false);
            TacSimKitWords.Switch(_note, false);
        }

        /// <param name="about">What the place is, or null.</param>
        /// <param name="kind">In the words of the server, or null.</param>
        internal void Draw(Rect at, string venue, string name, string kind, TacSimPlaceAbout about, bool isOfQuest, TacSimDepartureActs acts)
        {
            Begin(venue, name, kind, about, isOfQuest);
            _card.FootOfPage(acts.Verdict, acts.Main, acts.Why, acts.Left, acts.Right, acts.Then, acts.Under, acts.Link);
            _card.End(at.x, at.y, at.width, at.height);
        }

        /// <summary>The ship is cleared, or its clearance is held. Nothing can be pressed then.</summary>
        internal void DrawCleared(Rect at, string venue, string name, string kind, TacSimPlaceAbout about, bool isOfQuest, string says, bool isHeld)
        {
            Begin(venue, name, kind, about, isOfQuest);
            _card.FootOfPage(null, new TacSimAct { Id = TacSimDepartureActs.UndockId, Label = TacSimDepartureActs.Undock },
                new[] { (says, isHeld ? TacSimKitLine.Tone.Refused : TacSimKitLine.Tone.Reason) }, null, null);
            _card.End(at.x, at.y, at.width, at.height);
        }

        private void Begin(string venue, string name, string kind, TacSimPlaceAbout about, bool isOfQuest)
        {
            _isUsed = true;
            TacSimKitWords.Switch(_note, false);
            _act.Show(null);
            TacSimKitWords.Switch(_card.Root, true);
            _card.Begin(venue);
            _card.Head(kind, TacSimKitInk.Plain, name, null, isOfQuest, isOfQuest ? TacSimChartPlaceCard.QuestPlace : null);
            _card.Words(about?.About);
            _card.Words(about?.Why);
        }

        /// <summary>One sentence in place of a card, as high as it needs.</summary>
        /// <param name="title">Over it in larger letters, or null.</param>
        internal void Say(float x, float y, float width, string title, string words, TacSimAct act = null)
        {
            _isUsed = true;
            TacSimKitWords.Switch(_card.Root, false);
            TacSimKitWords.Switch(_note, true);
            _pen.Begin();
            float at = Pad, room = width - 2f * Pad;
            if (title != null) at += _pen.Text(title, Pad, at, room, 16, TacSimFace.Strong, line: 22f) + 6f;
            at += _pen.Text(words, Pad, at, room, ink: TacSimPalette.LogBody);
            _pen.End();
            _act.Show(act);
            if (act != null)
            {
                _act.Root.anchoredPosition = new Vector2(Pad, -at - Gap);
                at += Gap + TacSimKitButton.Normal;
            }
            TacSimKitChoices.Place(_note, x, y, width, at + Pad);
        }
    }
}
