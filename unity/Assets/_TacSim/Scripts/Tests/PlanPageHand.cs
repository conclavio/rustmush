using System;
using System.Linq;
using NUnit.Framework;
using TacSim.UI;

namespace TacSim.Tests
{
    /// <summary>The hand of a player on the page "Filed plan", for the tests.</summary>
    internal static class PlanPageHand
    {
        /// <summary>The button of an act, such as `3:strike` or `plan:check`.</summary>
        internal static TacSimKitButton Act(this TacSimHudController hud, string id)
        {
            var button = hud.PlanPage.ButtonOf(id);
            Assert.IsNotNull(button, $"{id} is not on the page:\n{hud.PlanPage.Words}");
            return button;
        }

        internal static bool IsOn(this TacSimHudController hud, string id) => hud.Act(id).Button.interactable;

        /// <summary>Presses it, a moment after the rows have moved.</summary>
        internal static void PressPlan(this TacSimHudController hud, string id)
        {
            Time.unscaledTime += TacSimKitDesk.HoldSeconds + 0.1f;
            var button = hud.Act(id);
            Assert.IsTrue(button.Button.interactable, $"{id} is off: {button.Line}");
            button.Button.onClick.Invoke();
        }

        internal static void Show(this TacSimHudController hud, TacSimOrderForm kind)
        {
            hud.PlanPage.Form.Show(kind);
            hud.Sailing.Draw();
        }

        internal static void TypeInto(this TacSimHudController hud, string field, string words)
        {
            var at = hud.PlanPage.Form.Part<TacSimKitField>(field);
            Assert.IsNotNull(at, $"the form has no field {field}");
            at.Input.text = words;
        }

        internal static void PickInForm(this TacSimHudController hud, Action<TacSimPlanForm> pick)
        {
            pick(hud.PlanPage.Form);
            hud.Sailing.Draw();
        }

        internal static void Trade(this TacSimHudController hud, bool isBuy, string good, string amount, string limit = "")
        {
            hud.Show(isBuy ? TacSimOrderForm.Buy : TacSimOrderForm.Sell);
            hud.PickInForm(form => form.PickGood(good));
            hud.TypeInto("amount", amount);
            hud.TypeInto("limit", limit);
        }

        /// <summary>The order in the form, as a single command would file it, and why it cannot be added.</summary>
        internal static (string Line, string Why) InForm(this TacSimHudController hud)
        {
            var (order, why) = hud.PlanPage.Form.Made();
            return (order == null ? null : "+ship/order " + order.Typed, why);
        }

        /// <summary>All words on the page in one line, whatever wraps.</summary>
        internal static string PlanWords(this TacSimHudController hud) => string.Join(" ", hud.PlanPage.Words.Split('\n').Select(line => line.Trim()));

        /// <summary>The row of the list with this key, as it reads.</summary>
        internal static string RowOf(this TacSimHudController hud, string key)
        {
            int at = hud.PlanPage.List.Table.Standing.ToList().FindIndex(row => row.Key == key);
            return at < 0 ? null : hud.PlanPage.List.Table.Shown[at];
        }
    }
}
