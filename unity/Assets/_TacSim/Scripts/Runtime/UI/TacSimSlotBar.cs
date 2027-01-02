using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>One slot of the foot: an act with its key, and under its name one short thing to know, such as `25 s`.</summary>
    internal sealed class TacSimSlot
    {
        internal TacSimAct Act;
        /// <summary>Under the name, or nothing.</summary>
        internal string Second = string.Empty;
        /// <summary>A small act in the same slot, behind <see cref="Second"/>, such as the quiet way to do it. It has no key.</summary>
        internal TacSimAct Beside;
        /// <summary>Its part of the width. The longest words that it ever has go by it, so that no state moves another slot.</summary>
        internal float Share = 1f;
    }

    /// <summary>
    /// The foot of a seat: the acts of the hand, each on its number. It stands in the middle between the left column and the right one. No slot is ever
    /// filled because it is picked: a filled one waits for its second press.
    /// </summary>
    internal sealed class TacSimSlotBar
    {
        internal const float Width = 720f, Height = 56f, Gap = 6f, TightGap = 5f, SideColumn = 380f;
        internal const string Name = "SlotBar", SlotName = "Slot_", BesideName = "SlotBeside_", PlateName = "SlotPlate";
        private const float Inset = 9f, SecondTop = 31f, BesideHeight = 20f, BesideGap = 8f;

        private sealed class View
        {
            internal TacSimKitButton Button, Beside;
            /// <summary>Under the button, which has no ground of its own at rest: the world behind it can be as bright as ice.</summary>
            internal RectTransform Plate;
            internal TacSimSlot Slot;
        }

        private readonly Font _font;
        private readonly TacSimKitDesk _desk;
        private readonly List<View> _views = new List<View>();

        /// <param name="isTight">For eight slots in the width of six: smaller letters, and less air in and between them.</param>
        internal TacSimSlotBar(Transform parent, Font font, TacSimKitDesk desk, bool isTight = false)
        {
            (_font, _desk, IsTight) = (font, desk, isTight);
            Root = TacSimKitChoices.Root(parent, Name);
            Root.sizeDelta = new Vector2(Width, Height);
            _desk.OnChanged += Redraw;
        }

        /// <summary>The pointer is on the slot of the act with this id, or null when it has left. Of a tight bar alone: that has no line of its own for a reason.</summary>
        internal event Action<string> OnPointed;
        internal RectTransform Root { get; }
        internal bool IsTight { get; }
        private float Between => IsTight ? TightGap : Gap;
        internal IReadOnlyList<TacSimSlot> Slots => _views.Where(view => view.Slot != null).Select(view => view.Slot).ToList();

        /// <summary>The left edge of a foot of this width on a screen of this one.</summary>
        internal static float LeftOn(float screenWidth) => Mathf.Round(TacSimFrameLayout.MiddleOf(screenWidth, SideColumn) - Width / 2f);

        /// <summary>Draws all of them at once. The first has key 1.</summary>
        internal void Show(IReadOnlyList<TacSimSlot> slots)
        {
            float whole = slots.Sum(slot => slot.Share), room = Width - Between * (slots.Count - 1), done = 0f;
            for (int i = 0; i < Mathf.Max(slots.Count, _views.Count); i++)
            {
                if (i == _views.Count)
                {
                    var plate = TacSimLogPanel.Framed(Root, PlateName, 4f, TacSimPalette.PanelFill, TacSimBarParts.Clear);
                    var made = new View { Plate = plate, Button = new TacSimKitButton(Root, $"{SlotName}{i + 1}", _font, _desk, Height, ownLine: false, listens: false, isSlot: true, isTight: IsTight) };
                    if (IsTight) made.Button.Button.gameObject.AddComponent<TacSimLogTouch>().On = (over, _) => OnPointed?.Invoke(over ? made.Slot?.Act.Id : null);
                    _views.Add(made);
                }
                var view = _views[i];
                view.Slot = i < slots.Count ? slots[i] : null;
                TacSimKitWords.Switch(view.Plate, view.Slot != null);
                if (view.Slot == null)
                {
                    view.Button.Show(null);
                    view.Beside?.Show(null);
                    continue;
                }
                float from = Mathf.Round(room * done / whole), to = Mathf.Round(room * (done += view.Slot.Share) / whole);
                view.Slot.Act.Cap ??= (i + 1).ToString();
                view.Button.Second = view.Slot.Second;
                view.Button.Show(view.Slot.Act, to - from);
                TacSimKitWords.Stand(view.Plate, from + i * Between, 0f, to - from, Height);
                TacSimKitWords.Stand(view.Button.Root, from + i * Between, 0f, to - from, Height);
                ShowBeside(view, from + i * Between, to - from, i);
            }
        }

        private void ShowBeside(View view, float left, float width, int at)
        {
            if (view.Slot.Beside == null)
            {
                view.Beside?.Show(null);
                return;
            }
            view.Beside ??= new TacSimKitButton(Root, $"{BesideName}{at + 1}", _font, _desk, BesideHeight, ownLine: false, listens: false);
            float x = Inset + (view.Slot.Second.Length == 0 ? 0f : view.Button.SecondWidth + BesideGap), most = width - Inset - x;
            view.Beside.Show(view.Slot.Beside, Mathf.Min(most, view.Beside.WidthFor(view.Slot.Beside)));
            TacSimKitWords.Stand(view.Beside.Root, left + x, SecondTop - 1f, view.Beside.Root.sizeDelta.x, BesideHeight);
        }

        private void Redraw()
        {
            if (Root == null) _desk.OnChanged -= Redraw;
            else if (_views.Count > 0) Show(Slots);
        }

        /// <summary>The key with this number, from 1. It does what the button does. False without such a slot, and while its act is off.</summary>
        internal bool Press(int number)
        {
            var slots = Slots;
            if (number < 1 || number > slots.Count || slots[number - 1].Act.IsKeyOff || !_desk.CanGo(slots[number - 1].Act)) return false;
            _desk.Press(slots[number - 1].Act);
            return true;
        }

        /// <summary>The act of this slot has just been done, such as a gun that fired: its line is bright for a moment.</summary>
        internal void Flash(string id) => ButtonOf(id)?.Flash();

        internal void PointForTests(string id) => OnPointed?.Invoke(id);
        internal TacSimKitButton ButtonOf(string id) => _views.Where(view => view.Slot != null).SelectMany(view => new[] { view.Button, view.Beside }).FirstOrDefault(button => button?.Id == id);

        /// <summary>Why this one is off, for the line over the slots. Nothing else says it.</summary>
        internal string Words => string.Join("\n", _views.Where(view => view.Slot != null).Select(view =>
            $"{view.Slot.Act.Cap} {view.Button.Says}{(view.Slot.Second.Length > 0 ? $" | {view.Slot.Second}" : string.Empty)}{(view.Slot.Beside != null ? $" [{view.Beside.Says}]" : string.Empty)}{(view.Button.State == TacSimKitState.Off ? " (off)" : string.Empty)}"));
    }
}
