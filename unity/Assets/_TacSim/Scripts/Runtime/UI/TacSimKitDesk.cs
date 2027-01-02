using System;
using System.Collections.Generic;
using TacSim.Net;

namespace TacSim.UI
{
    /// <summary>
    /// One for each window, list or strip that has buttons of the kit: which of its acts waits for the second press, which are on
    /// their way, and why nothing can be sent now. Only one act in the whole client waits at a time (<see cref="TacSimSecondPress"/>).
    /// The buttons ask it each time that they are drawn, and hold nothing themselves.
    /// </summary>
    internal sealed class TacSimKitDesk
    {
        /// <summary>How long an act is taken to be on its way that waits for no section and whose end nobody tells.</summary>
        public const float SentSeconds = 5f;
        /// <summary>How long after its rows moved the desk takes no press for another act.</summary>
        internal const float HoldSeconds = 0.5f;

        private sealed class Out
        {
            public string Id, About;
            public string Command;
            public float Until;
            public Func<PortSectionView> View;
            /// <summary>For a desk with a section: ends when that has been read again.</summary>
            public TacSimSentWords Read;
        }

        private readonly TacSimSecondPress _twice;
        private readonly Action<string> _send;
        private readonly Func<string> _whyNot;
        private readonly Func<PortSectionView> _view;
        private readonly List<Out> _out = new List<Out>();
        private string _toldWhy;
        private string _heldId;
        private float _heldUntil = float.MinValue;

        /// <param name="send">Sends the line or the lines of an act, and asks again for what it changes. It is called in the frame of the press.</param>
        /// <param name="whyNot">Why nothing can be sent now, or null: `() => hud.WhyNothingGoes`.</param>
        /// <param name="isOpen">A wait for the second press does not outlive it.</param>
        /// <param name="view">The section that an act waits for. Without it the act is on its way until <see cref="WasRead()"/>, or for <see cref="SentSeconds"/>.</param>
        public TacSimKitDesk(Action<string> send, Func<string> whyNot, Func<bool> isOpen = null, Func<PortSectionView> view = null)
        {
            _send = send;
            _whyNot = whyNot;
            _view = view;
            _twice = new TacSimSecondPress(isOpen);
            _toldWhy = WhyNot;
        }

        /// <summary>An act waits, fell back, went out or can be pressed again, or the connection was lost or is back: draw again.</summary>
        public event Action OnChanged;

        /// <summary>
        /// For a desk whose acts are of one thing after another, such as the picked rig: what the act with this id is about now, or null. An act that is
        /// on its way for one of them does not hold the same act for another one.
        /// </summary>
        internal Func<string, string> About { get; set; }
        /// <summary>
        /// No row of this desk ever moves for another one, as in a fight: a first press holds nothing then, so that an act right after it goes out.
        /// </summary>
        internal bool RowsStand { get; set; }
        private string AboutNow(string id) => id == null ? null : About?.Invoke(id);

        /// <summary>Why no act that sends can go now, or null. A list says it once, over its rows.</summary>
        public string WhyNot => _whyNot?.Invoke();

        /// <summary>How much of the time for the second press is left, from 1 down to 0.</summary>
        public float TimeLeft => _twice.TimeLeft;

        private static string Sends(TacSimAct act) => act.Local != null ? $"ui:{act.Label}" : act.Command;
        private static string Asks(TacSimAct act) => $"{act.Names}\n{act.Total ?? act.Price}\n{act.Id}";
        private static bool GoesOnce(TacSimAct act) => act.GoesOnce || (act.Names != null && act.Local == null);

        /// <summary>Whether the act is on and can go now.</summary>
        internal bool CanGo(TacSimAct act) => act != null && act.Offered && act.IsOn && (act.Local != null || WhyNot == null);

        /// <summary>
        /// The first press of an act that names what it does waits here, and the second sends it, in the same call: the way out of
        /// the client holds for one frame alone. Another act goes at once.
        /// </summary>
        public void Press(TacSimAct act)
        {
            if (!CanGo(act) || IsOut(act)) return;
            if (IsHeld && act.Id != null && act.Id != _heldId && !IsArmed(act)) return;
            Pressing = PressingAnywhere = act.Id;
            Presses++;
            try
            {
                Go(act);
            }
            finally
            {
                Pressing = PressingAnywhere = null;
            }
        }

        /// <summary>The act that is pressed right now, by its number, or null: the mouse lies on its button, and a list keeps that where it is.</summary>
        internal string Pressing { get; private set; }

        /// <summary>How many acts were pressed in the whole client, on any desk, and the one that is pressed right now, or null.</summary>
        internal static int Presses { get; private set; }
        internal static string PressingAnywhere { get; private set; }

        private void Go(TacSimAct act)
        {
            if (act.Names != null && !_twice.Press(Sends(act), Asks(act), _ => RowsMove(act.Id))) return;
            var view = act.Reads ?? _view;
            var goes = GoesOnce(act) ? new Out { Id = act.Id, About = AboutNow(act.Id), Command = Sends(act), View = view, Until = view == null ? Time.unscaledTime + SentSeconds : float.MaxValue } : null;
            // Before it is sent: what answers at once may say already that it was read.
            if (goes != null) _out.Add(goes);
            if (act.Local != null) act.Local();
            else _send(act.Command);
            act.After?.Invoke();
            if (goes == null) return;
            if (view != null)
            {
                goes.Read = new TacSimSentWords((_, _) => new List<string>());
                goes.Read.Send(act.Command ?? goes.Command, view(), () => { });
            }
            OnChanged?.Invoke();
        }

        /// <summary>
        /// Rows have just moved: the line of an act came or went, or a row did. For a moment only the act whose line moved them can be
        /// pressed, and one that waits for its second press, since the button of another one can lie under the mouse now.
        /// </summary>
        public bool IsHeld => Time.unscaledTime < _heldUntil;

        /// <summary>The list has other rows now. A new one can lie under the mouse as well, so it waits too.</summary>
        public void RowsMoved()
        {
            if (!RowsStand) (_heldId, _heldUntil) = (null, Time.unscaledTime + HoldSeconds);
        }

        /// <summary>
        /// While <see cref="OnChanged"/> says that the line of an act came or went. The desk holds the other acts for that already, so a list
        /// that is drawn now does not call <see cref="RowsMoved"/>: that would hold the act of the line too.
        /// </summary>
        internal bool MovesRows { get; private set; }

        private void RowsMove(string id)
        {
            if (id != null && !RowsStand) (_heldId, _heldUntil) = (id, Time.unscaledTime + HoldSeconds);
            MovesRows = true;
            try
            {
                OnChanged?.Invoke();
            }
            finally
            {
                MovesRows = false;
            }
        }

        /// <summary>
        /// Whether the act waits for its second press. Another price, another thing that it names or another number is another act, so
        /// the button falls back when one of them changes.
        /// </summary>
        public bool IsArmed(TacSimAct act) => act != null && act.Names != null && _twice.IsArmed(Sends(act), Asks(act));

        /// <summary>Whether the act is on its way: by its number when it has one, else by its command. The other acts stay on.</summary>
        public bool IsOut(TacSimAct act) => act != null && (act.IsOut || _out.Exists(one =>
            (act.Id != null ? one.Id == act.Id && one.About == AboutNow(act.Id) : one.Id == null && one.Command == Sends(act)) && StillGoes(one)));

        /// <summary>The same by the number of the act alone, for what only knows that, such as the refusals of a desk.</summary>
        internal bool IsOut(string id) => IsOut(id, AboutNow(id));
        /// <param name="about">As <see cref="About"/> has it.</param>
        internal bool IsOut(string id, string about) => id != null && _out.Exists(one => one.Id == id && one.About == about && StillGoes(one));

        private bool StillGoes(Out one)
        {
            if (Time.unscaledTime > one.Until) return false;
            if (one.Read == null) return true;
            var view = one.View();
            one.Read.Settle(view);
            return one.Read.IsOut(view);
        }

        private int _tickedIn = -1;

        /// <summary>In each frame. Every button and list of the kit that is on the screen calls it for its desk, and the first one is enough.</summary>
        internal void TickInFrame()
        {
            if (_tickedIn == Time.frameCount) return;
            _tickedIn = Time.frameCount;
            Tick();
        }

        /// <summary>Looks now whether an act is over, or whether the connection was lost or is back.</summary>
        public void Tick()
        {
            bool changed = _out.RemoveAll(one => !StillGoes(one)) > 0;
            string why = WhyNot;
            if (why == _toldWhy && !changed) return;
            _toldWhy = why;
            OnChanged?.Invoke();
        }

        /// <summary>What the acts change has been read again, so all of them can be pressed.</summary>
        public void WasRead() => Free(_out.RemoveAll(_ => true));

        /// <summary>The same for the act with this number, such as an offer that is over.</summary>
        public void WasRead(string id) => WasRead(id, AboutNow(id));
        internal void WasRead(string id, string about) => Free(_out.RemoveAll(one => one.Id == id && one.About == about));
        /// <summary>The same for all that is about this, but for one that waits for something else.</summary>
        internal void WasReadOf(string about, string but) => Free(_out.RemoveAll(one => one.About == about && one.Id != but));

        private void Free(int count)
        {
            if (count > 0) OnChanged?.Invoke();
        }

        /// <summary>Drops the wait for the second press.</summary>
        public void Disarm() => _twice.Disarm();

        /// <summary>Another character plays.</summary>
        public void Forget()
        {
            Disarm();
            WasRead();
            _heldUntil = float.MinValue;
        }
    }
}
