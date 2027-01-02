using System.Collections.Generic;
using System.Linq;
using TacSim.Core;
using TacSim.Net;
using UnityEngine;

namespace TacSim.UI
{
    /// <summary>
    /// What the player has listed, bid for, ordered and sold (board 10b-2), at every port, in one table. What its rows say and do is in
    /// <see cref="TacSimListingRows"/>.
    /// </summary>
    internal sealed class TacSimYoursView : ITacSimDeskPage
    {
        internal const string PageName = "YoursPage", ListName = "YoursList";

        private readonly TacSimDeskTab _tab;
        private readonly TacSimPricesState _state;
        private readonly RectTransform _root;
        private readonly TacSimKitList _list;
        private readonly TacSimArmedRow _armed = new TacSimArmedRow();
        private bool _isShown;
        private float _looksAt;

        internal TacSimYoursView(TacSimDeskTab tab, TacSimPricesState state, Font font)
        {
            (_tab, _state) = (tab, state);
            _root = TacSimKitChoices.Root(tab.Host.Into, PageName);
            _list = new TacSimKitList(TacSimBarParts.Box(_root, ListName), font, tab.Acts, state.ActWent, TacSimListingRows.Columns, TacSimKitTable.Low);
            TacSimKitWords.Switch(_root, false);
        }

        internal TacSimKitList List => _list;

        public string Title => TacSimMoneySections.NameOf(TacSimPricesSection.Yours);
        public string Line => Count is { } count ? $"{(count == 1 ? "1 that is open" : $"{count} that are open")}, at every port" : "at every port";
        public string Words => TacSimPlanView.WordsOn(_root);

        private int? Count => TacSimListingRows.CountOf(_state.Data(TacSimListingRows.Listings), _state.Data(TacSimListingRows.Orders), _state.Data(TacSimListingRows.Sales));

        public void SetShown(bool on)
        {
            _isShown = on;
            TacSimKitWords.Switch(_root, on);
        }

        public void Follow()
        {
            if (Time.unscaledTime < _looksAt) return;
            _looksAt = Time.unscaledTime + 1f;
            // The times run.
            if (_isShown && _list.Table.Shown.Count > 0) _tab.Draw();
        }

        public bool Leaves() => false;
        /// <summary>The state of the tab asks for all that it shows.</summary>
        public void Ask() { }
        public void Reset() => _list.ToTop();

        public void Draw(Vector2 size)
        {
            TacSimKitChoices.Place(_root, 0f, 0f, size.x, size.y);
            var views = new[] { _state.View(TacSimListingRows.Listings), _state.View(TacSimListingRows.Orders), _state.View(TacSimListingRows.Sales) };
            _list.Place(0f, 0f, size.x, size.y);
            // All three come with one question, so the first of them that is missing speaks for the page.
            var missing = views.FirstOrDefault(view => view.State != PortSectionState.Data);
            if (missing != null) _list.Draw(missing, (List<TacSimKitTableRow>)null, string.Empty);
            else
            {
                var old = views.FirstOrDefault(view => view.Trouble != null) ?? views[0];
                _list.Draw(new PortSectionView(PortSectionState.Data, JsonNode.NewObject(), old.Frame, old.Old, old.Trouble, old.FailedAsk), TacSimListingRows.All(views[0].Data, views[1].Data, views[2].Data, _state.ListingAsks), string.Empty);
            }
            _armed.Look(_list, size.y);
        }
    }
}
