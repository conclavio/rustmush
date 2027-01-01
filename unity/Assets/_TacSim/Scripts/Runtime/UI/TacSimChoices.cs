using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Core;
using TacSim.Net;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    internal sealed class TacSimChoice
    {
        /// <summary>The word that the command takes.</summary>
        public string Value = string.Empty;
        /// <summary>What the player reads. Plain text.</summary>
        public string Label;
        /// <summary>
        /// The organization that sells it, as `as=` takes it. Empty for the player's own. Null for what is not for sale.
        /// </summary>
        public string Seller;
    }

    /// <summary>What a list to choose from holds.</summary>
    internal sealed class TacSimChoices
    {
        /// <summary>What stands there before the player chooses, or why there is nothing to choose.</summary>
        public string Hint = "Not read yet";
        public List<TacSimChoice> Rows = new List<TacSimChoice>();
        /// <summary>What stands under the rows: that there are more. Or null.</summary>
        public string More;

        internal static TacSimChoices ChoicesOf(PortSectionView[] views, IEnumerable<TacSimChoice> rows, string prompt, string none)
        {
            var found = rows.ToList();
            var more = views.Where(view => view.Data != null)
                .SelectMany(view => new[] { view.Data.Bool("record_unreadable") ? "A record cannot be read, so there can be more." : null, TacSimFeedWords.CutLine(view.Data) })
                .Where(line => line != null).Distinct().ToList();
            bool unread = views.Any(view => view.State != PortSectionState.NotHere && view.Data?["rows"].AsArray() == null);
            return new TacSimChoices
            {
                Rows = found,
                More = more.Count > 0 ? string.Join(" ", more) : null,
                Hint = found.Count > 0 ? prompt
                    : views.Any(view => view.State == PortSectionState.Loading) ? "Not read yet"
                    : unread || more.Count > 0 ? "It could not be read"
                    : none
            };
        }
    }

    /// <summary>
    /// A list to choose from, in place of a field for the number of a vault or a lot (doc 53 unit CL.54a): a button that shows
    /// what is chosen, and opens the rows. The twin is `ChoiceBox.svelte`.
    /// </summary>
    internal sealed class TacSimChoiceList
    {
        private readonly Button _button;
        private readonly GameObject _list;
        private readonly TacSimActRows _rows;
        private readonly Action _chosen;
        private TacSimChoices _choices = new TacSimChoices();
        private string _wanted = string.Empty;

        public TacSimChoiceList(Button button, GameObject list, TacSimActRows rows, Action chosen)
        {
            _button = button;
            _list = list;
            _rows = rows;
            _chosen = chosen;
            Close();
            Draw(_choices);
        }

        /// <summary>What is chosen. One without a value before a choice, and when what was chosen is gone from the list.</summary>
        public TacSimChoice Chosen => _choices.Rows.Find(row => row.Value == _wanted) ?? new TacSimChoice();
        /// <summary>The word that the command takes, or empty.</summary>
        public string Value => Chosen.Value;
        public bool IsOpen => _list.activeSelf;
        /// <summary>What stands on the button.</summary>
        public string Shown => _button.GetComponentInChildren<Text>().text;
        internal List<Button> Buttons => _rows.Buttons("CHOOSE");

        public void Toggle()
        {
            _list.SetActive(!_list.activeSelf);
            _list.transform.SetAsLastSibling();
        }

        public void Close() => _list.SetActive(false);

        public void Choose(string value)
        {
            _wanted = value ?? string.Empty;
            Close();
            Draw(_choices);
            _chosen();
        }

        public void Draw(TacSimChoices choices)
        {
            _choices = choices;
            _button.GetComponentInChildren<Text>().text = Chosen.Label ?? choices.Hint;
            var cards = new List<TacSimActCard> { new TacSimActCard(MushProtocol.EscapeUnityRichText(choices.Hint), new TacSimAct { Label = "BACK", Local = Close }) };
            cards.AddRange(choices.Rows.Select(row => new TacSimActCard(MushProtocol.EscapeUnityRichText(row.Label), new TacSimAct { Label = "CHOOSE", Local = () => Choose(row.Value) })));
            _rows.Draw(cards, choices.More);
        }
    }
}
