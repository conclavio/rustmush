using System.Linq;
using NUnit.Framework;
using TacSim.UI;

namespace TacSim.Tests
{
    public sealed partial class TacSimPlaceAboutTests
    {
        [TestCase(true, false)]
        [TestCase(false, true)]
        public void TheOrdersTheFootAndTheFormLieBesideEachOther(bool told, bool quest)
        {
            OpenDeskWithAllPorts(told, quest);
            _hud.Sailing.Show(TacSimSailingPage.Plan);
            (float Left, float Top, float Right, float Under) Of(string name)
            {
                var it = Named(name);
                float x = name == "PlanForm" ? it.anchoredPosition.x : it.offsetMin.x, y = name == "PlanForm" ? -it.anchoredPosition.y : -it.offsetMax.y;
                return (x, y, x + it.sizeDelta.x, y + it.sizeDelta.y);
            }
            var (orders, form) = (Of("PlanOrders"), Of("PlanForm"));
            Assert.AreEqual((0f, _hud.Sailing.Size.x - 354f, _hud.Sailing.Size.x - 330f, _hud.Sailing.Size.x), (orders.Left, orders.Right, form.Left, form.Right));
            Assert.LessOrEqual(orders.Under, _hud.Sailing.Size.y);
            Assert.Greater(orders.Under - orders.Top, 300f);
            Assert.AreEqual(_hud.Sailing.Size.y, form.Under);
        }
    }
}
