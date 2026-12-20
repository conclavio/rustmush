using System.Collections.Generic;
using NUnit.Framework;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    public sealed class TacSimWaveOGFacilityAndWorkOrderTests
    {
        [Test]
        public void Parsers_FormatFacilityAndWorkOrderCommands_AndParseServerReplies()
        {
            Assert.AreEqual("wo#00000000000000ab", TacSimEconomyParsers.NormalizeWorkOrderId("00000000000000ab"));
            Assert.AreEqual("wo#deadbeef01234567", TacSimEconomyParsers.NormalizeWorkOrderId("WO#DEADBEEF01234567"));
            Assert.AreEqual(string.Empty, TacSimEconomyParsers.NormalizeWorkOrderId("invalid"));

            Assert.AreEqual("@facility/list", TacSimEconomyParsers.FormatFacilityListCommand());
            Assert.AreEqual("@facility/list =40", TacSimEconomyParsers.FormatFacilityListCommand("#40"));
            Assert.AreEqual("@facility/show 40", TacSimEconomyParsers.FormatFacilityShowCommand("#40"));
            Assert.AreEqual("@facility/terms 40=public margin=150", TacSimEconomyParsers.FormatFacilityTermsCommand("#40", "public", 150));
            Assert.AreEqual("@facility/terms 40=owner", TacSimEconomyParsers.FormatFacilityTermsCommand("40", "owner"));

            Assert.AreEqual("@wo/list", TacSimEconomyParsers.FormatWorkOrderListCommand());
            Assert.AreEqual("@wo/list =wo#0000000000000009", TacSimEconomyParsers.FormatWorkOrderListCommand("wo#0000000000000009"));
            Assert.AreEqual("@wo/show wo#0000000000000009", TacSimEconomyParsers.FormatWorkOrderShowCommand("0000000000000009"));
            Assert.AreEqual("@wo/quote wo#0000000000000009", TacSimEconomyParsers.FormatWorkOrderQuoteCommand("wo#0000000000000009"));
            Assert.AreEqual(
                "@wo/draft tacsim.industry/refine_metals/2=40 5 12 7 8 org:3",
                TacSimEconomyParsers.FormatWorkOrderDraftCommand("tacsim.industry", "refine_metals", 2, "#40", 5, "#12", "#7", "#8", "org:3"));
            Assert.AreEqual("@wo/submit wo#0000000000000009", TacSimEconomyParsers.FormatWorkOrderSubmitCommand("0000000000000009"));
            Assert.AreEqual("@wo/deliver wo#0000000000000009", TacSimEconomyParsers.FormatWorkOrderDeliverCommand("wo#0000000000000009"));
            Assert.AreEqual("@wo/cancel wo#0000000000000009", TacSimEconomyParsers.FormatWorkOrderCancelCommand("wo#0000000000000009"));
            Assert.AreEqual("@wo/restamp wo#0000000000000009=emergency-restart", TacSimEconomyParsers.FormatWorkOrderRestampCommand("wo#0000000000000009", "emergency-restart"));
            Assert.AreEqual("@wo/reclaim 40", TacSimEconomyParsers.FormatWorkOrderReclaimCommand("#40"));

            var desk = TacSimEconomyParsers.ParseFacilityWorkOrderLines(new[]
            {
                "Facility #40: 4 slots (2 available)",
                "Facility #40: 4 slots (2 available), owner org:3, capabilities [refine, fabricate]",
                "Facility #40: customers public, margin 150 per mille; policy revision 7.",
                "(more: @facility/list =40)",
                "wo#0000000000000009: Draft",
                "wo#0000000000000009: Draft at facility #40, quantity 5.",
                "wo#0000000000000009: fee 320 cr, duration 18 work units.",
                "wo#000000000000000a: Completed",
                "wo#000000000000000b: Interrupted { reason: \"drift\" }",
                "(more: @wo/list =wo#000000000000000b)"
            });

            Assert.IsTrue(desk.HasData);
            Assert.AreEqual(1, desk.Facilities.Count);
            Assert.AreEqual("org:3", desk.Facilities[0].Owner);
            Assert.AreEqual(2, desk.Facilities[0].Capabilities.Count);
            Assert.AreEqual(150, desk.Facilities[0].MarginPermille);
            Assert.AreEqual("40", desk.FacilitiesNextAfter);

            Assert.AreEqual(3, desk.WorkOrders.Count);
            Assert.IsTrue(desk.WorkOrders[0].IsDraft);
            Assert.AreEqual("40", desk.WorkOrders[0].FacilityId);
            Assert.AreEqual(5, desk.WorkOrders[0].Quantity);
            Assert.AreEqual("fee 320 cr, duration 18 work units", desk.WorkOrders[0].QuoteSummary);
            Assert.IsTrue(desk.WorkOrders[1].IsReadyOrCompleted);
            Assert.IsTrue(desk.WorkOrders[2].IsInterrupted);
            Assert.AreEqual("wo#000000000000000b", desk.WorkOrdersNextAfter);
        }

        [Test]
        public void Sanitizer_ClassifiesFacilityAndWoReadOnlyVsMutatingCommands()
        {
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@facility/list"));
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@facility/show 40"));
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@wo/list"));
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@wo/show wo#0000000000000009"));
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@wo/quote wo#0000000000000009"));

            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@facility/terms 40=public margin=150"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@wo/draft tacsim.industry/refine_metals/1=40 5 12 0 8"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@wo/submit wo#0000000000000009"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@wo/deliver wo#0000000000000009"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@wo/cancel wo#0000000000000009"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@wo/reclaim 40"));
        }

        [Test]
        public void EconomyPanels_DispatchesWaveOGFacilityTermsAndWorkOrderLifecycle()
        {
            var root = new GameObject("WaveOGFacilityWoHudTestRoot");
            try
            {
                var hud = root.AddComponent<TacSimHudController>();
                var sent = new List<string>();
                hud.OnCommandSubmitted += cmd => sent.Add(cmd);
                hud.BuildHud();

                var panels = hud.EconomyPanels;
                panels.SetFacilityWorkOrderOpen(true);
                Assert.IsTrue(panels.IsFacilityWorkOrderOpen);

                // 2-click armed @facility/terms
                panels.SetFacilityTermsInputsForTests("40", ownerOnly: false, marginPermille: "150");
                int beforeTerms = sent.Count;
                Assert.IsTrue(panels.TriggerFacilityTermsSubmitForTests());
                Assert.AreEqual(beforeTerms, sent.Count);
                Assert.IsTrue(panels.TriggerFacilityTermsSubmitForTests());
                Assert.AreEqual("@facility/terms 40=public margin=150", sent[sent.Count - 1]);

                // 1-click @wo/draft
                panels.SetWorkOrderDraftInputsForTests("tacsim.industry", "refine_metals", "40", "5", "12", "7", "8", "org:3", "policy-v2");
                Assert.IsTrue(panels.TriggerWorkOrderDraftForTests());
                Assert.AreEqual("@wo/draft tacsim.industry/refine_metals/1=40 5 12 7 8 org:3", sent[sent.Count - 1]);

                // Feed authoritative facility & work-order replies into Industry tab
                panels.IngestTabEchoLines(TradeTerminalTab.Industry, new[]
                {
                    "Facility #40: 4 slots (2 available), owner org:3, capabilities [refine]",
                    "wo#0000000000000009: Draft",
                    "wo#000000000000000a: Completed",
                    "wo#000000000000000b: Interrupted { reason: \"drift\" }"
                });

                Assert.AreEqual(1, panels.ParsedFacilityCount);
                Assert.AreEqual(3, panels.ParsedWorkOrderCount);

                // 2-click armed submit on Draft, 1-click deliver on Completed, 2-click restamp on Interrupted, 2-click reclaim on Facility #40
                int beforeSub = sent.Count;
                Assert.IsTrue(panels.ClickFacilityOrWoCardButtonForTests("submit", "wo#0000000000000009"));
                Assert.AreEqual(beforeSub, sent.Count);
                Assert.IsTrue(panels.ClickFacilityOrWoCardButtonForTests("submit", "wo#0000000000000009"));
                Assert.AreEqual("@wo/submit wo#0000000000000009", sent[sent.Count - 1]);

                Assert.IsTrue(panels.ClickFacilityOrWoCardButtonForTests("deliver", "wo#000000000000000a"));
                Assert.AreEqual("@wo/deliver wo#000000000000000a", sent[sent.Count - 1]);

                int beforeRst = sent.Count;
                Assert.IsTrue(panels.ClickFacilityOrWoCardButtonForTests("restamp", "wo#000000000000000b"));
                Assert.AreEqual(beforeRst, sent.Count);
                Assert.IsTrue(panels.ClickFacilityOrWoCardButtonForTests("restamp", "wo#000000000000000b"));
                Assert.AreEqual("@wo/restamp wo#000000000000000b=policy-v2", sent[sent.Count - 1]);

                int beforeRec = sent.Count;
                Assert.IsTrue(panels.ClickFacilityOrWoCardButtonForTests("reclaim", "40"));
                Assert.AreEqual(beforeRec, sent.Count);
                Assert.IsTrue(panels.ClickFacilityOrWoCardButtonForTests("reclaim", "40"));
                Assert.AreEqual("@wo/reclaim 40", sent[sent.Count - 1]);

                panels.ResetSessionState();
                Assert.IsFalse(panels.IsFacilityWorkOrderOpen);
                Assert.AreEqual(0, panels.ParsedFacilityCount);
                Assert.AreEqual(0, panels.ParsedWorkOrderCount);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
