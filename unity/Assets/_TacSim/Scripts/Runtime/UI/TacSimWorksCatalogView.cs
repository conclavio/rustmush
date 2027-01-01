using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Core;
using TacSim.Net;
using UnityEngine;

namespace TacSim.UI
{
    /// <summary>
    /// The page of the six sections with recipes: the catalog of the open one, and beside it the quote that the player asked for. Nothing is picked,
    /// marked or sorted for them. Where this port takes no such order, the recipes of the reference stand there, without a price and without a button.
    /// </summary>
    internal sealed class TacSimWorksCatalogView : ITacSimDeskPage
    {
        internal const string Name = "WorksCatalog", AshoreId = "works:ashore";
        internal const string NoShip = "Your ship is not here. Goods come out of a hold that is docked at this port.";
        private const float Gap = 20f, UnderNote = 8f;
        private static readonly PortSectionView Known = new PortSectionView(PortSectionState.Data, JsonNode.NewObject());

        private readonly TacSimHudController _hud;
        private readonly TacSimWorksTab _works;
        private readonly RectTransform _root;
        private readonly TacSimKitLine _note;
        private readonly TacSimKitButton _ashore;
        private TacSimWorksSection? _drawn;
        private string _says = string.Empty, _asked;
        private bool _bringsPick, _wasBooking;
        private float _looksAt;

        internal TacSimWorksCatalogView(TacSimHudController hud, TacSimWorksTab works, Font font)
        {
            (_hud, _works) = (hud, works);
            _root = TacSimKitChoices.Root(works.Host.Into, Name);
            _note = new TacSimKitLine(_root, font);
            _ashore = new TacSimKitButton(_root, "WorksAshore", font, works.Acts, TacSimKitButton.InRow, ownLine: false, listens: false);
            List = new TacSimKitList(TacSimBarParts.Box(_root, "WorksRecipes"), font, works.Acts, works.AskAgain, TacSimWorksCatalog.Columns(TacSimWorksWords.WorksFront, true), TacSimKitTable.Low);
            Card = new TacSimWorksQuoteCard(hud, works, _root, font);
            TacSimKitWords.Switch(_root, false);
        }

        internal TacSimKitList List { get; }
        internal TacSimWorksQuoteCard Card { get; }

        private TacSimWorksSection Section => _works.Section;
        private TacSimWorksState State => _works.State;
        private string Front => TacSimWorksWords.FrontOf(Section);

        public string Title => TacSimWorksTab.NameOf(Section);

        /// <summary>`Yard Maintenance Spine, works: 2 of 2 places free · booking fee 847 cr an order`.</summary>
        public string Line
        {
            get
            {
                if (!State.Has(Section)) return null;
                var row = State.Front(Front);
                string kind = Front == TacSimWorksWords.WorksFront ? "works" : TacSimBayDesk.Is(row, "is_heavy_yard", true) ? "heavy yard" : "yard";
                string fee = TacSimBayDesk.Number(row, "booking_fee_minor") is { } minor ? $"booking fee {TacSimKitWords.Credits(minor)} an order" : $"booking fee {TacSimFeedWords.Unknown}";
                return $"{TacSimBayDesk.Said(row, "name")}, {kind}: {TacSimBayDesk.Said(row, "free_slots", TacSimFeedWords.Unknown)} of {TacSimBayDesk.Said(row, "max_slots")} places free · {fee}";
            }
        }

        // ---- Drawing ----------------------------------------------------------------------------------------------------

        public void Draw(Vector2 size)
        {
            TacSimPanelColumn.Stand(_root, 0f, 0f, size.x, size.y);
            bool takes = State.Has(Section), isOther = _drawn != Section;
            _drawn = Section;
            _says = NoteWords(takes, out bool canStepAshore);
            float top = DrawNote(size.x, canStepAshore), high = Mathf.Max(0f, size.y - top);

            TacSimKitWords.Switch(Card.Frame.Root, takes);
            if (!takes) Card.Drop();
            List.Table.Columns = TacSimWorksCatalog.Columns(Front, takes);
            List.Place(0f, top, takes ? Mathf.Max(0f, size.x - TacSimWorksQuoteCard.Wide - Gap) : size.x, high);
            if (isOther) List.ToTop();
            var ask = new TacSimWorksCatalog.Ask { State = State, Trade = _hud.Trade, Here = _hud.PortOfTheBoard, Quote = AskFor, Trip = TripTo };
            var view = State.Catalog;
            bool isSaid = State.Place.Where != TacSimWorksWhere.Loading && State.Place.Where != TacSimWorksWhere.NoAnswer && State.Place.Where != TacSimWorksWhere.Refused;
            if (takes) List.Draw(ListOf(view), view.Data == null || view.Data[Front]["rows"].AsArray() == null ? null : TacSimWorksCatalog.Rows(State.RecipesOf(Section), ask), $"The {Front} has no recipe of this kind now.");
            else if (!isSaid || IsSilentOnFront) List.Draw(isSaid ? Known : view, isSaid ? Array.Empty<TacSimKitTableRow>() : null, "Ask again in a moment.");
            else List.Draw(Known, TacSimWorksCatalog.Rows(TacSimWorksWords.OfReference(Section), ask), string.Empty);
            if (takes) Card.Draw(Section, TripTo, size.x - TacSimWorksQuoteCard.Wide, top, TacSimWorksQuoteCard.Wide, high);
            // A quote that was not asked for in this list comes with a way in from elsewhere, and its row comes into view.
            if (State.Asked != _asked && State.Asked != null) _bringsPick = true;
            _asked = State.Asked;
            if (!_bringsPick || view.State == PortSectionState.Loading) return;
            _bringsPick = false;
            if (KeyToBring is { } key) List.Show(key);
        }

        /// <summary>The server answered for this port, and said nothing of the front.</summary>
        private bool IsSilentOnFront => State.Place.Where == TacSimWorksWhere.Here && !State.IsKnown(Front);

        /// <summary>The list of the front alone, which says itself when the server cut it.</summary>
        private PortSectionView ListOf(PortSectionView view) => view.Data == null ? view : new PortSectionView(view.State, view.Data[Front], view.Frame, view.Old, view.Trouble, view.FailedAsk);

        /// <summary>What stands over the list, or nothing. What the server has against an order stands on the card.</summary>
        private string NoteWords(bool takes, out bool canStepAshore)
        {
            canStepAshore = false;
            string where = TacSimWorksWords.WhereIs(Section);
            var place = State.Place;
            switch (place.Where)
            {
                case TacSimWorksWhere.Aboard:
                    canStepAshore = TacSimWorksWords.PortsOf(Section).Contains(place.Name);
                    return canStepAshore ? $"You are aboard. The {Front} takes orders from the port." : $"You are aboard. {where}";
                case TacSimWorksWhere.Nowhere: return $"You are at no port. {where}";
                case TacSimWorksWhere.Here when takes: return _hud.Trade?.IsShipDockedHere == false ? NoShip : string.Empty;
                case TacSimWorksWhere.Here: return IsSilentOnFront ? $"Whether there is a {Front} here is unknown." : where;
                default: return string.Empty;
            }
        }

        /// <returns>Where the list begins.</returns>
        private float DrawNote(float width, bool canStepAshore)
        {
            float button = 0f;
            if (canStepAshore)
            {
                string why = _hud.WhyNothingGoes ?? _hud.NoWayAshore;
                var act = why != null ? TacSimAct.Off("Step ashore", why) : new TacSimAct { Label = "Step ashore", Local = _hud.StepAshoreToTrade, GoesOnce = true, Reads = () => State.Catalog };
                act.Id = AshoreId;
                button = _ashore.WidthFor(act);
                _ashore.Show(act, button);
                if (why != null) _says = $"{_says} {why}{(why.EndsWith(".", StringComparison.Ordinal) ? string.Empty : ".")}";
            }
            else _ashore.Show(null);
            float line = _note.Show(_says.Length == 0 ? null : _says, TacSimKitLine.Tone.Reason, width - (button > 0f ? button + Gap : 0f)), high = Mathf.Max(line, button > 0f ? TacSimKitButton.InRow : 0f);
            _note.Root.anchoredPosition = new Vector2(0f, -Mathf.Floor((high - line) / 2f));
            _ashore.Root.anchoredPosition = new Vector2(width - button, 0f);
            return high > 0f ? high + UnderNote : 0f;
        }

        private Action TripTo(string port) => _hud.CanSailTo(port) ? () => _hud.PlanTripTo(port) : (Action)null;

        private void AskFor(string recipe)
        {
            // The player pressed on the row, so it is in view, and the list stays where it is.
            _asked = recipe;
            State.Ask(recipe);
            _works.Draw();
        }

        /// <summary>The row that the player comes for: that of the open quote, and else that of the quest.</summary>
        private string KeyToBring
        {
            get
            {
                string recipe = State.Asked != null && State.SectionOf(State.Asked) == Section ? State.Asked : State.StepHere?.Objective.Recipe;
                return recipe == null ? null : TacSimWorksCatalog.KeyOf + recipe;
            }
        }

        // ---- The page ---------------------------------------------------------------------------------------------------

        public void SetShown(bool on)
        {
            TacSimKitWords.Switch(_root, on);
            if (!on) Card.Drop();
            _bringsPick = on;
            // Who buys a good is in the bulletin, and how far that is in the chart. Each time that the page comes it can ask again for what is old.
            _hud.MarketAsk.Begin();
        }

        public void Follow()
        {
            Card.Follow();
            bool isBooking = State.IsBooking(TacSimWorksState.BookId) || State.For is { } house && State.IsBooking(TacSimWorksState.FundId + house);
            if (isBooking != _wasBooking)
            {
                // A booking that brought neither an order nor a refusal is over, and its button comes back.
                _wasBooking = isBooking;
                _works.Draw();
            }
            if (Time.unscaledTime < _looksAt) return;
            _looksAt = Time.unscaledTime + 1f;
            if (_hud.Trade != null && _works.Acts.WhyNot == null) _hud.MarketAsk.Look(_hud.Trade);
        }

        public bool Leaves() => Card.Leaves();

        /// <summary>It reads nothing beside what the tab reads for all of its parts.</summary>
        public void Ask()
        {
        }

        public void Reset()
        {
            Card.Drop();
            (_drawn, _asked, _wasBooking) = (null, null, false);
            List.ToTop();
        }

        public string Words => string.Join("\n", new[] { _says, List.Shown, Card.Frame.Root.gameObject.activeSelf ? Card.Frame.Shown : string.Empty }.Where(words => words.Length > 0));
    }
}
