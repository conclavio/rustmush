using System;
using System.Collections.Generic;
using TacSim.Net;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// A newer client on the server, as a chip to the left of the ship's figures (boards Frame-place and Frame-states-1). The first
    /// press turns it into the button of the kit, and a panel under it says what the second press does, since that ends in a restart
    /// of the game. Then it shows how far the download is, and what came of it: a failure has its whole reason and a way to try again.
    /// Orders that are not filed are named with the second press. When more of them are there once the download ends, the game does not restart by
    /// itself: the chip reads `Ready`, and the restart is a press of the player.
    /// </summary>
    internal sealed class TacSimUpdateChip
    {
        /// <summary>`TacSimWindowRoom` knows it by this name.</summary>
        internal const string Name = "UpdateChip";
        internal const string NoteName = "UpdateNote";
        internal const string Restarts = "Restart now to update", TryAgain = "Try again", Ready = "Ready · Restart";
        internal const string HeldBack = "The new client is ready. The game did not restart, since orders were added that are not filed.";
        /// <summary>From the chip to the line of the figures.</summary>
        internal const float Gap = 8f;
        internal const float NoteWidth = 320f;
        /// <summary>How long the word stays that a browser has the download.</summary>
        private const float ToldSeconds = 8f;
        private const float Height = TacSimPanelBar.StripHeight, Pad = 12f, NotePad = 10f, NoteGap = 6f;
        private const float TrackWidth = 70f, TrackHeight = 4f, CrossSize = 11f;

        private enum Phase { None, Offered, Works, Failed, Ready }

        private readonly Font _font;
        private readonly Func<string> _fate;
        private readonly Func<TacSimNotFiled> _orders;
        private readonly Action _install;
        private readonly TacSimKitDesk _desk;
        private readonly RectTransform _root;
        private readonly Image _panel;
        private readonly Button _face;
        private readonly Text _words;
        private readonly Text _arrow;
        private readonly RectTransform _cross;
        private readonly RectTransform _track;
        private readonly RectTransform _fill;
        private readonly Text _percent;
        private readonly TacSimKitButton _restart;
        private RectTransform _note;
        private TacSimKitLine _reason, _deed;
        private TacSimKitButton _again;

        private Phase _phase;
        private ClientReleaseEntry _entry;
        private TacSimAct _act;
        private ClientUpdateStep _step;
        private float _done;
        private string _says = string.Empty;
        private string _told = string.Empty;
        private float _toldUntil;
        private bool _noteOpen;
        private bool _shown;
        private bool _active = true;
        private string _fateSaid;
        private TacSimNotFiled _ordersSaid;
        /// <summary>How many orders the first press has named, while it waits.</summary>
        private int? _asked;
        private float _right = -TacSimFrameLayout.SideMargin;

        /// <param name="fate">What becomes of the player's unit or ship when they go now.</param>
        /// <param name="orders">Those that are not filed, of all ships.</param>
        /// <param name="canSwap">Whether this client can take its own place. Elsewhere the download opens in a browser.</param>
        /// <param name="install">Starts it. After a failure the server is asked first.</param>
        internal TacSimUpdateChip(Transform hudRoot, Font font, Func<string> fate, Func<TacSimNotFiled> orders, Func<bool> canSwap, Action install)
        {
            _font = font;
            (_fate, _orders) = (fate, orders);
            CanSwap = canSwap;
            _install = install;
            // It loads the file down from the web, so it needs no connection to the game.
            _desk = new TacSimKitDesk(_ => { }, () => null, () => _shown);
            _root = TacSimBarParts.Box(hudRoot, Name);

            _panel = _root.gameObject.AddComponent<Image>();
            TacSimUiTheme.ApplyPanelChrome(_panel, TacSimBarParts.Panel);

            _face = TacSimBarParts.Flat(_root, "UpdateFace", Press);
            _words = Word(string.Empty, TacSimPalette.TextSecondary);
            _arrow = Word("↓", TacSimPalette.Cyan);
            TacSimFonts.Dress(_arrow, FontStyle.Bold);
            _cross = Shape("FailedMark", TacSimBarParts.Of(TacSimBarParts.Shape.Cross), TacSimPalette.Red);
            _track = Shape("Track", null, TacSimPalette.Track);
            _fill = TacSimBarParts.Box(_track, "Fill");
            Paint(_fill, null, TacSimPalette.Cyan);
            _percent = Word(string.Empty, TacSimPalette.TextSecondary);
            TacSimFonts.Wear(_percent, TacSimFace.Number);

            _restart = new TacSimKitButton(_root, "UpdateNow", font, _desk, ownLine: false);
            _desk.OnChanged += Draw;
            Draw();
        }

        /// <summary>The panel under the chip lies over the banners and the target, so it is on the canvas of the panel bar.</summary>
        internal void BuildNote(Transform layer)
        {
            _note = TacSimBarParts.Box(layer, NoteName);
            var fill = _note.gameObject.AddComponent<Image>();
            TacSimUiTheme.ApplySlotChrome(fill, TacSimPalette.PanelSolid);
            fill.GetComponent<TacSimChrome>().Wear(new TacSimSkin(TacSimPalette.PanelSolid, TacSimPalette.ControlBorder));
            _reason = new TacSimKitLine(_note, _font);
            _again = new TacSimKitButton(_note, "UpdateAgain", _font, _desk, TacSimKitButton.InCard, ownLine: false);
            _deed = new TacSimKitLine(_note, _font);
            Draw();
        }

        /// <summary>Whether this client can take its own place. A picture says that it can.</summary>
        internal Func<bool> CanSwap { get; set; }
        internal RectTransform Root => _root;
        internal RectTransform Note => _note;
        /// <summary>There is something to say about an update.</summary>
        internal bool IsOn => _phase != Phase.None;
        internal bool IsArmed => _act != null && _desk.IsArmed(_act);
        /// <summary>All that the player reads in the chip and under it, a line each.</summary>
        internal string Words
        {
            get
            {
                var lines = new List<string>();
                if (_root.gameObject.activeSelf)
                    lines.Add(_restart.Root.gameObject.activeSelf ? _restart.Button.GetComponentInChildren<Text>().text
                        : _percent.gameObject.activeSelf ? $"{_words.text} {_percent.text}" : _words.text);
                if (_note != null && _note.gameObject.activeSelf)
                    foreach (var one in _note.GetComponentsInChildren<Text>()) lines.Add(one.text);
                return string.Join("\n", lines);
            }
        }

        // ---- What it is told -----------------------------------------------------------------------------------

        internal void ShowAvailable(ClientReleaseEntry entry)
        {
            // The reason of a failure stays until the player tries again, or until another client is there.
            if (_phase == Phase.Failed && _entry != null && _entry.Commit == entry.Commit) return;
            _entry = entry;
            // A second try asks the server first, and loads down what it has now.
            if (_phase != Phase.Works) Turn(Phase.Offered);
        }

        /// <summary>The server has none. The caller does not ask while one is loaded down.</summary>
        internal void Hide() => Turn(Phase.None);

        internal void ShowStep(ClientUpdateStep step, float done, string words)
        {
            _step = step;
            _done = Mathf.Clamp01(done);
            _says = words ?? string.Empty;
            if (_phase == Phase.Works) Draw();
            else Turn(Phase.Works);
        }

        internal void ShowEnd(ClientUpdateEnd end, string words)
        {
            if (end == ClientUpdateEnd.Restarts)
            {
                ShowStep(ClientUpdateStep.Restarting, 1f, words);
                return;
            }
            _told = words ?? string.Empty;
            _toldUntil = Time.unscaledTime + ToldSeconds;
            _noteOpen = true;
            Turn(end == ClientUpdateEnd.Failed ? Phase.Failed : Phase.Offered);
        }

        /// <summary>It is loaded down and checked, and only the player restarts the game now.</summary>
        internal void ShowReady()
        {
            _told = HeldBack;
            _toldUntil = Time.unscaledTime + ToldSeconds;
            _noteOpen = true;
            Turn(Phase.Ready);
        }

        private void Turn(Phase phase)
        {
            _desk.Disarm();
            _phase = phase;
            Draw();
        }

        /// <summary>
        /// In each frame. It stands beside the figures of the ship, and goes with them: a first press ends then, and so does the panel
        /// with the reason, which a press on the chip brings back.
        /// </summary>
        /// <param name="shown">False with a window open, in the clean view, and behind a card of a fight.</param>
        /// <param name="active">False where it leaves the screen as a whole. Behind a card `TacSimWindowRoom` only makes it clear.</param>
        /// <param name="right">Its right end, from the right edge of the screen, so it is less than 0.</param>
        internal void Refresh(bool shown, bool active, float right)
        {
            bool old = _noteOpen && (_phase == Phase.Offered || _phase == Phase.Ready) && Time.unscaledTime > _toldUntil;
            // The match began, or the ship left: the first press was for something else.
            if (!old && _shown == shown && _active == active && _right == right && _fate() == _fateSaid && _orders().Line == _ordersSaid.Line) return;
            if (old) _noteOpen = false;
            _shown = shown;
            _right = right;
            _active = active;
            if (!shown)
            {
                _desk.Disarm();
                _noteOpen = false;
            }
            Draw();
        }

        /// <summary>Another character plays. A download goes on.</summary>
        internal void Forget()
        {
            _desk.Forget();
            _noteOpen = false;
            Draw();
        }

        // ---- What the player presses ---------------------------------------------------------------------------

        private void Press()
        {
            if (_phase == Phase.Offered || _phase == Phase.Ready) _desk.Press(_act);
            else if (_phase == Phase.Failed)
            {
                _noteOpen = !_noteOpen;
                Draw();
            }
        }

        /// <summary>
        /// What the second press does, after "Press again:". The orders that are not filed stand behind it (<see cref="WithOrders"/>): with fewer of
        /// them it is the same press.
        /// </summary>
        private string Deed
        {
            get
            {
                if (_phase == Phase.Ready) return TacSimTripActs.Joined("closes and restarts the game.", _fateSaid);
                if (!CanSwap()) return "opens the download in your browser.";
                string size = _entry?.SizeWords ?? string.Empty;
                return $"downloads {(size.Length > 0 ? size : "the new client")}, then closes and restarts the game.{(string.IsNullOrEmpty(_fateSaid) ? string.Empty : $" {_fateSaid}")}";
            }
        }

        /// <summary>A browser takes the download while the game stays open, so no order is lost then.</summary>
        private string WithOrders(string deed) => CanSwap() ? TacSimTripActs.Joined(deed, _ordersSaid.Fate) : deed;

        private void Install()
        {
            _noteOpen = false;
            _told = string.Empty;
            _install();
        }

        // ---- How it looks ----------------------------------------------------------------------------------------

        private void Draw()
        {
            bool failed = _phase == Phase.Failed, works = _phase == Phase.Works;
            _fateSaid = _fate();
            _ordersSaid = _orders();
            _act = works || _phase == Phase.None ? null : new TacSimAct
            {
                Label = failed ? TryAgain : _phase == Phase.Ready ? "Restart" : "Update", Asks = CanSwap() ? Restarts : "Open the download", Names = Deed, Id = _entry?.Commit, Local = Install,
            };
            if (!IsArmed) _asked = null;
            else if (_asked == null) _asked = _ordersSaid.Count;
            else if (_ordersSaid.Count > _asked)
            {
                // The first press has not named all of them. This draws it at rest.
                _desk.Disarm();
                return;
            }
            _root.gameObject.SetActive(_active && IsOn);
            bool armed = !failed && IsArmed;
            _restart.Show(armed ? _act : null);
            _panel.enabled = !armed;
            _face.gameObject.SetActive(!armed);
            // It says how far it is, and there is nothing to press.
            _face.interactable = !works;
            LayOutFace(failed, works);

            float width = armed ? _restart.Root.sizeDelta.x : ((RectTransform)_face.transform).sizeDelta.x;
            float height = armed ? TacSimKitButton.Normal : Height;
            Place(_root, TacSimPanelBar.StripTop, width, height);
            _restart.Root.anchoredPosition = Vector2.zero;
            LayOutNote(armed, failed, TacSimPanelBar.StripTop + height + NoteGap);
        }

        private void LayOutFace(bool failed, bool works)
        {
            bool loads = works && _step == ClientUpdateStep.Downloading;
            string about = _entry?.About ?? string.Empty;
            _words.text = failed ? "Update failed" : _phase == Phase.Ready ? Ready : loads ? "Updating" : works ? _says : about.Length > 0 ? $"Update · {about}" : "Update";
            bool isDownload = !failed && _phase != Phase.Ready;
            _arrow.gameObject.SetActive(isDownload);
            _cross.gameObject.SetActive(failed);
            _track.gameObject.SetActive(loads);
            _percent.gameObject.SetActive(loads);

            float x = Pad;
            if (failed)
            {
                TacSimKitWords.Stand(_cross, x, (Height - CrossSize) / 2f, CrossSize, CrossSize);
                x += CrossSize;
            }
            else if (isDownload) x = Stand(_arrow, x, Mathf.Ceil(_arrow.preferredWidth));
            x = Stand(_words, x + (failed || isDownload ? 8f : 0f), Mathf.Ceil(_words.preferredWidth));
            if (loads)
            {
                x += 8f;
                TacSimKitWords.Stand(_track, x, (Height - TrackHeight) / 2f, TrackWidth, TrackHeight);
                TacSimKitWords.Stand(_fill, 0f, 0f, Mathf.Round(TrackWidth * _done), TrackHeight);
                // As wide as the widest number, so that the chip stands still while it counts.
                _percent.text = "100%";
                float widest = Mathf.Ceil(_percent.preferredWidth);
                _percent.text = $"{Mathf.FloorToInt(_done * 100f + 0.001f)}%";
                x = Stand(_percent, x + TrackWidth + 8f, widest);
            }
            TacSimKitWords.Stand((RectTransform)_face.transform, 0f, 0f, x + Pad, Height);
        }

        private void LayOutNote(bool armed, bool failed, float top)
        {
            if (_note == null) return;
            bool open = _shown && _active && IsOn && (armed || _noteOpen && _told.Length > 0);
            _note.gameObject.SetActive(open);
            _again.Show(open && failed ? _act : null);
            if (!open) return;
            const float width = NoteWidth - 2f * NotePad;
            float y = NotePad;
            y += _reason.Show(armed ? WithOrders(_restart.Line) : _told, armed ? TacSimKitLine.Tone.Deed : failed ? TacSimKitLine.Tone.Refused : TacSimKitLine.Tone.Reason, width);
            _reason.Root.anchoredPosition = new Vector2(NotePad, -NotePad);
            if (failed)
            {
                y += NotePad;
                _again.Root.anchoredPosition = new Vector2(NotePad, -y);
                y += TacSimKitButton.InCard;
            }
            float deed = _deed.Show(failed && _again.State == TacSimKitState.Armed ? WithOrders(_again.Line) : null, TacSimKitLine.Tone.Deed, width);
            if (deed > 0f)
            {
                _deed.Root.anchoredPosition = new Vector2(NotePad, -y - NoteGap);
                y += NoteGap + deed;
            }
            Place(_note, top, NoteWidth, y + NotePad);
        }

        private void Place(RectTransform one, float top, float width, float height)
        {
            TacSimBarParts.Place(one, Vector2.one, Vector2.one, new Vector2(_right - width, -top - height), new Vector2(_right, -top));
            one.sizeDelta = new Vector2(width, height);
        }

        private static float Stand(Text one, float x, float width)
        {
            TacSimKitWords.Stand(one.rectTransform, x, 0f, width, Height);
            return x + width;
        }

        private Text Word(string says, Color color) =>
            TacSimBarParts.Word(_face.transform, _font, says, 13, FontStyle.Normal, TextAnchor.MiddleLeft, color);

        private RectTransform Shape(string name, Sprite sprite, Color color)
        {
            var box = TacSimBarParts.Box(_face.transform, name);
            Paint(box, sprite, color);
            return box;
        }

        private static void Paint(RectTransform box, Sprite sprite, Color color)
        {
            var image = box.gameObject.AddComponent<Image>();
            image.sprite = sprite;
            image.color = color;
            image.raycastTarget = false;
        }
    }
}
