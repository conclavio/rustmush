using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Net;

namespace TacSim.UI
{
    /// <summary>What an act is for. One that spends is a normal one with a price.</summary>
    internal enum TacSimKitKind
    {
        Normal, Destructive,
        /// <summary>The next step of the quest: filled in amber.</summary>
        Quest,
        /// <summary>It is all done and only has to be handed in: filled in green.</summary>
        Ready,
        /// <summary>A way to the quest or to its next step: a line and words in amber.</summary>
        Way,
        /// <summary>What helps where the act beside it is off, or what a page is for: a thick bright line.</summary>
        Leads,
        /// <summary>Filled and bright at rest, without a bar: the one thing to do where all others wait for it, as `Startup` in a cold machine.</summary>
        Bright
    }

    /// <summary>A button of a row, with the command that it sends.</summary>
    internal sealed class TacSimAct
    {
        public string Label;
        /// <summary>False when the act is not for this player: then there is no button.</summary>
        public bool Offered = true;
        /// <summary>Why the button is off, or null. Plain text.</summary>
        public string Reason;
        /// <summary>Null while the button is off.</summary>
        public string Command;
        /// <summary>
        /// What an act does that ends or spends something. It takes a second press and goes out once. Null for another.
        /// </summary>
        public string Names;
        /// <summary>For a button of the window alone, which sends nothing.</summary>
        public Action Local;

        // ---- For the buttons of the kit (TacSimKitButton) ----

        /// <summary>What the first press belongs to beside the command and what it names, such as the number of an offer.</summary>
        public string Id;
        /// <summary>What it costs, in a part of the button of its own, or null.</summary>
        public string Price;
        /// <summary>What goes out in all, where that is more than the price. It stands there while the button waits for the second press.</summary>
        public string Total;
        public TacSimKitKind Kind;
        /// <summary>The key that does the same, such as `U`. It stands before the name, and is dim while the button is off.</summary>
        public string Cap;
        /// <summary>The key does nothing now, such as while a window holds the keys. The button itself still works.</summary>
        public bool IsKeyOff;
        /// <summary>It is the next step of the quest and looks as any other act: an amber diamond stands before the name. On a button that is filled for the quest the diamond is dark.</summary>
        public bool IsOfQuest;
        /// <summary>The button is a square with this shape and no words. <see cref="Label"/> still says what it is, for the tests and for the line under it.</summary>
        public TacSimPanelShape? Shape;
        /// <summary>The label while the button waits for the second press, and the one while the act is on its way.</summary>
        public string Asks = "Confirm", OutWords = "Sent";
        /// <summary>
        /// The button says that the act is on its way also after one press. One with <see cref="Names"/> that sends a line always
        /// does. One that can be sent again and again, such as a look at a person, never does.
        /// </summary>
        public bool GoesOnce;
        /// <summary>It is on its way, and its owner is the one who knows when that ends. Then it reads <see cref="OutWords"/>, however long it takes.</summary>
        public bool IsOut;
        /// <summary>
        /// It waits for a second press that its owner counts and not the desk, since any of several acts is the answer. The share of the time that is
        /// left, from 1 down to 0, or null. It looks as an act that the desk has armed, without its key.
        /// </summary>
        public float? Waits;
        /// <summary>The server did not say whether the player can. That is neither yes nor no.</summary>
        public bool IsUnknown;
        /// <summary>The player gets the price. It is green then, and has a plus before it.</summary>
        public bool IsIncome;
        /// <summary>
        /// The section that says when it is done, for a desk whose acts wait for several. Null for that of the desk.
        /// </summary>
        public Func<PortSectionView> Reads;
        /// <summary>Called right after the act, to ask the server again for what it changes.</summary>
        public Action After;

        public bool IsOn => Command != null || Local != null;

        /// <summary>Whether a button reads the same with this act. What it calls (<see cref="Local"/>, <see cref="Reads"/>, <see cref="After"/>) is made anew at each draw, and does not count.</summary>
        internal bool ReadsAs(TacSimAct other) =>
            other != null && Label == other.Label && Offered == other.Offered && Reason == other.Reason && Command == other.Command && Names == other.Names &&
            (Local == null) == (other.Local == null) && Id == other.Id && Price == other.Price && Total == other.Total && Kind == other.Kind && Shape == other.Shape && Asks == other.Asks &&
            OutWords == other.OutWords && GoesOnce == other.GoesOnce && IsOut == other.IsOut && IsUnknown == other.IsUnknown && IsIncome == other.IsIncome &&
            (Waits == null) == (other.Waits == null) && Cap == other.Cap && IsKeyOff == other.IsKeyOff && IsOfQuest == other.IsOfQuest;

        /// <summary>
        /// Off while the last try to read its section failed. The page says once that what stands there may be out of date, and offers to ask again. Until then
        /// nobody spends on figures of before. What the window does by itself goes on.
        /// </summary>
        internal void WaitForNews(PortSectionView section)
        {
            if (section.Trouble != null) Command = null;
        }

        /// <summary>As it is now. Its owner can change the act and draw it again.</summary>
        internal TacSimAct Copy() => (TacSimAct)MemberwiseClone();

        public static TacSimAct From(string label, PortGateButton gate, string command, string names = null)
        {
            string reason = gate.Reason;
            if (gate.Interactable && string.IsNullOrEmpty(command)) reason = "The server did not say which one it is.";
            bool on = gate.Interactable && !string.IsNullOrEmpty(command);
            return new TacSimAct { Label = label, Offered = gate.Offered, Reason = reason, Command = on ? command : null, Names = names, IsUnknown = gate.IsUnknown };
        }

        /// <summary>One that has no gate: the server answers it.</summary>
        public static TacSimAct Free(string label, string command) => string.IsNullOrEmpty(command)
            ? Off(label, "The server did not say which one it is.")
            : new TacSimAct { Label = label, Command = command };

        public static TacSimAct Off(string label, string reason) => new TacSimAct { Label = label, Reason = reason };

        /// <summary>An act of a desk.</summary>
        public static TacSimAct Of(TacSimBayAct act) => From(act.Label.ToUpperInvariant(), act.Gate, act.Command, act.Twice ? act.Names : null);
    }

    /// <summary>A row of a list: its words, which are rich text, and its buttons.</summary>
    internal sealed class TacSimActCard
    {
        public string Text;
        public readonly List<TacSimAct> Acts = new List<TacSimAct>();
        /// <summary>Buttons of the window that belong to it and stand somewhere else. Their reasons stand here too.</summary>
        public readonly List<TacSimAct> Elsewhere = new List<TacSimAct>();

        public TacSimActCard(string text, params TacSimAct[] acts)
        {
            Text = text;
            Acts.AddRange(acts.Where(act => act.Offered));
        }

        /// <summary>Why buttons are off, each reason once, after the names of its buttons. Plain text.</summary>
        public List<string> WhyOff() => Acts.Concat(Elsewhere)
            .Where(act => act.Offered && !act.IsOn && !string.IsNullOrEmpty(act.Reason))
            .GroupBy(act => act.Reason)
            .Select(same => $"{string.Join(", ", same.Select(act => act.Label).Distinct())}: {same.Key}")
            .ToList();
    }
}
