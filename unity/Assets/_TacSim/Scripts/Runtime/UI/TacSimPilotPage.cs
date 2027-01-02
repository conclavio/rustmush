using System;
using TacSim.Core;
using TacSim.Net;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// The page `Pilot and look` of the dossier. At the left the player as the picked look has them, in the middle what can be picked, and at the right what
    /// others read, the condition and the license. The right column has the rest of the width, and it alone scrolls.
    /// </summary>
    internal sealed class TacSimPilotPage : ITacSimDeskPage
    {
        private const float ChoicesAt = TacSimLookView.Wide + 24f, TextsAt = ChoicesAt + TacSimLookChoices.Wide + 24f, Between = 12f, ForBar = 12f;
        internal const string ColumnName = "PilotColumn";

        private readonly TacSimHudController _hud;
        private readonly TacSimDossier _window;
        private readonly RectTransform _root, _view, _content;
        private readonly ScrollRect _scroll;
        private readonly TacSimPagePen _pen;
        private bool _isShown;
        private string _brought;
        private bool? _hadBlock;

        internal TacSimPilotPage(TacSimHudController hud, TacSimDossier window, Font font, Func<TacSimAssetCatalog> catalog)
        {
            (_hud, _window) = (hud, window);
            _root = TacSimKitChoices.Root(window.Into, "PilotPage");
            View = new TacSimLookView(_root, font, window, hud.Look, catalog);
            Choices = new TacSimLookChoices(_root, font, hud.Look, window.Draw);
            _view = TacSimKitChoices.Root(_root, ColumnName);
            _view.gameObject.AddComponent<Image>().color = TacSimBarParts.Clear;
            _view.gameObject.AddComponent<RectMask2D>();
            _content = TacSimKitChoices.Root(_view, "Content");
            _scroll = TacSimKitScroll.Make(_view, _content);
            _pen = new TacSimPagePen(_content, font);
            Read = new TacSimReadCard(_content, font, window, hud.Look);
            Condition = new TacSimConditionCard(_content, font, window, () => window.Feeds?.Refresh(TacSimJobsDesk.FleetFeed, TacSimDossierState.Status), () => hud.OpenMoney(TacSimMoneySection.Debts));
            License = new TacSimLicenseCard(_content, font, window, () => hud.Trade?.Charter.AskLicense());
            Read.Words.OnEdit += Redraw;
            hud.Look.OnChanged += LookChanged;
            hud.Look.OnWords += Told;
            hud.Look.OnForgotten += Read.Words.Empty;
            SetShown(false);
        }

        internal TacSimLookView View { get; }
        internal TacSimLookChoices Choices { get; }
        internal TacSimReadCard Read { get; }
        internal TacSimConditionCard Condition { get; }
        internal TacSimLicenseCard License { get; }
        /// <summary>How high the right column is with all that stands in it, and how far down it is scrolled.</summary>
        internal float ColumnHigh => _content.sizeDelta.y;
        internal float Down => _content.anchoredPosition.y;

        public string Title => TacSimDossier.NameOf(TacSimDossierPage.Pilot);
        public string Line => null;
        public string Words => TacSimPlanView.WordsOn(_root);

        // ---- What the look and the server say ---------------------------------------------------------------------------------------

        private void Redraw()
        {
            if (_isShown) _window.Draw();
        }

        private void LookChanged()
        {
            View.Changed();
            if (!_hud.Look.IsSent)
            {
                // It is saved, refused, or nobody said anything: both acts can be pressed again.
                _window.Acts.WasRead(TacSimDossier.SaveLookId);
                _window.Acts.WasRead(TacSimDossier.RemoveLookId);
            }
            Redraw();
        }

        private void Told()
        {
            if (_hud.Look.IsOwnTold)
            {
                Read.Words.Tell(_hud.Look.Own);
                if (!Read.Words.IsChanged) _window.Acts.WasRead(TacSimReadCard.SaveId);
            }
            Redraw();
        }

        // ---- As a page --------------------------------------------------------------------------------------------------------------

        public void SetShown(bool on)
        {
            _isShown = on;
            TacSimKitWords.Switch(_root, on);
            if (on) return;
            View.Follow(false);
            Choices.Forget();
            _hadBlock = null;
        }

        public void Follow()
        {
            View.Follow(_isShown && _window.IsSeen);
            Read.Words.Follow();
        }

        public bool Leaves()
        {
            Read.Words.Leave();
            return false;
        }

        public void Ask() { }

        public void Reset()
        {
            View.Reset();
            Choices.Forget();
            Read.Words.Empty();
            _content.anchoredPosition = Vector2.zero;
            (_brought, _hadBlock) = (null, null);
        }

        public void Draw(Vector2 size)
        {
            TacSimKitChoices.Place(_root, 0f, 0f, size.x, size.y);
            View.Draw(size.y);
            Choices.Draw(ChoicesAt, size.y);
            DrawColumn(Mathf.Max(0f, size.x - TextsAt), size.y);
        }

        private void DrawColumn(float width, float height)
        {
            TacSimKitChoices.Place(_view, TextsAt, 0f, width + ForBar, height);
            _pen.Begin();
            var crew = _window.State.Crew;
            var rows = crew.Data == null ? null : TacSimConditionRows.Of(crew.Data, crew.Frame, _window.State.Passed(crew));
            bool hasBlock = rows is { IsQuiet: false };
            float block = 0f, quiet = 0f;
            // The box for the own words has what the others leave, so they are drawn first and put in their places behind it.
            if (hasBlock) block = Condition.Draw(rows, 0f, width) + Between;
            else Condition.Block.Hide();
            float license = License.Draw(0f, width);
            if (!hasBlock) quiet = Between + 2f + TacSimPagePen.Body;
            float top = Read.Draw(0f, width, height - Between - block - license - quiet) + Between;
            if (hasBlock) TacSimPanelColumn.Stand(Condition.Block.Root, 0f, top, width, block - Between);
            float licenseAt = top + block, y = licenseAt + license;
            TacSimPanelColumn.Stand(License.Block.Root, 0f, licenseAt, width, license);
            if (!hasBlock) DrawQuiet(rows, crew, y + Between, width);
            _pen.End();
            TacSimKitScroll.Fit(_scroll, width + ForBar, y + quiet, height);

            // Another button can lie under the mouse when the block comes or goes.
            if (_hadBlock == !hasBlock) _window.Acts.RowsMoved();
            _hadBlock = hasBlock;
            ShowArmed((Condition.Block, TacSimConditionRows.ExtractId, top, block - Between, hasBlock), (License.Block, TacSimPortActs.LicenseId, licenseAt, license, true));
        }

        /// <summary>Somebody who is fit has one line, and so has an answer that is not there.</summary>
        private void DrawQuiet(TacSimConditionRows rows, PortSectionView crew, float y, float width)
        {
            const float pad = TacSimKitBlock.Pad;
            _pen.Label("Condition", pad, y + 2f);
            float at = pad + _pen.WidthOf("CONDITION", 11, TacSimFace.Label) + 10f;
            string says = rows != null ? crew.Trouble == null ? rows.Lines[0].Words : $"{rows.Lines[0].Words} {crew.Notice}" : crew.Notice;
            _pen.Text(says, at, y, width - at - pad, ink: rows != null && crew.Trouble == null ? TacSimPalette.Text : TacSimPalette.TextMuted);
        }

        /// <summary>Nobody confirms what they could not read: the card of a first press comes whole into the column, once for each first press.</summary>
        private void ShowArmed(params (TacSimKitBlock Block, string Id, float Top, float High, bool IsThere)[] cards)
        {
            string armed = null;
            foreach (var card in cards)
            {
                if (!card.IsThere || card.Block.ButtonOf(card.Id)?.State != TacSimKitState.Armed) continue;
                armed = card.Id;
                if (armed == _brought) continue;
                float room = _view.sizeDelta.y, to = Mathf.Clamp(Down, card.Top + card.High - room, Mathf.Max(card.Top, card.Top + card.High - room));
                TacSimKitScroll.ScrollTo(_scroll, to, ColumnHigh, room);
            }
            _brought = armed;
        }
    }
}
