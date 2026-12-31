// The designs of the world's own registry: how the window starts one, and how it publishes one.
using System;
using System.Collections.Generic;
using TacSim.Core;
using TacSim.Net;
using UnityEngine;

namespace TacSim.UI
{
    public sealed partial class TacSimContentStudioModal
    {
        // The registry takes no design that the server ships: once merged, a design is a unit like any other.
        private StudioUnitDesign OpenDesign()
        {
            bool shipped = Catalog.Packs.Exists(p => !p.LiveOnly && string.Equals(p.Id, SelectedDocumentId, StringComparison.Ordinal));
            return shipped ? null : TacSimUnitDesignModel.DesignOf(ActiveDocument);
        }

        /// <summary>
        /// Go on with the look that draws a unit: the author's staged text, else the server's, which is read
        /// first. It is null when no look does.
        /// </summary>
        private void WithLookOf(string unitId, string purpose, Action<string, JsonNode> then)
        {
            foreach (var file in Workspace.GetAllFiles())
            {
                if (!TacSimUnitDesignModel.DrawsUnit(file.CurrentDoc, unitId)) continue;
                then(file.Id, file.CurrentDoc);
                return;
            }
            var row = Catalog.Looks.Find(l => l.Units.Contains(unitId) && Workspace.Get(l.Id) == null);
            if (row == null)
            {
                then(string.Empty, null);
                return;
            }
            LoadPacks(purpose, new List<string> { row.Id }, null, packs => then(row.Id, packs[row.Id].Doc));
        }

        /// <summary>Start a design from the open unit and the look that draws it.</summary>
        private void StartDesign(string name)
        {
            var source = ActiveDocument;
            string packId = SelectedDocumentId;
            string unitId = _unitDesignerView.CurrentModel.UnitId;
            WithLookOf(unitId, "The design", (_, look) =>
            {
                // The look can come late. The author may have opened another unit since.
                if (!string.Equals(SelectedDocumentId, packId, StringComparison.Ordinal))
                {
                    StatusMessage = "The design was not started, because another file was opened first.";
                    return;
                }
                ApplyWizardResult(TacSimUnitDesignModel.NewDesignFrom(source, look, name));
            });
        }

        /// <summary>
        /// Publish the open design to the world's registry (doc 31 D-31-9). The registry checks the rules, and
        /// keeps the look for good as it is sent, so the server checks the look first.
        /// </summary>
        private ulong PublishDesign(StudioUnitDesign design)
        {
            string packId = SelectedDocumentId;
            long revision = Workspace.RevisionOf(packId);
            var rules = design.Rules.Clone();
            ulong sent = 0;
            ErrorMessage = string.Empty;
            StatusMessage = $"Publishing {design.Id}@{design.Version} to the world's registry...";
            WithLookOf(design.Id, "The design's look", (lookId, look) =>
            {
                if (look == null)
                {
                    TellOfDesign(packId, $"No look draws {design.Id}. Bind the unit to a look in Looks & Dolls first.", null);
                    return;
                }
                var sentLook = look.Clone();
                sent = SendForDesign(packId, _ws != null && _ws.CanEnqueueOutbound
                    ? _ws.SendContentStudioInvoke(MushProtocol.BuildContentStudioCheckRequest(lookId, sentLook, liveCheck: false))
                    : 0, _ =>
                {
                    SendForDesign(packId, _ws.SendUnitDesignInvoke(MushProtocol.BuildUnitDesignPublishRequest(design.Id, (uint)design.Version, rules, sentLook)), __ =>
                    {
                        string later = Workspace.RevisionOf(packId) == revision ? string.Empty : " Your later edits are kept and are not published yet.";
                        TellOfDesign(packId, string.Empty, null, $"Published {design.Id}@{design.Version}: the game fields it after the next restart.{later} This client did not check the look against its units.");
                    });
                });
            });
            RefreshBanner();
            return sent;
        }

        // Wait for an answer about a design, and go on when it refuses nothing.
        private ulong SendForDesign(string packId, ulong requestId, Action<JsonNode> then)
        {
            if (requestId == 0)
            {
                TellOfDesign(packId, "Not connected to the server, or the design is too large.", null);
                return 0;
            }
            _pending[requestId] = new PendingStudioRequest
            {
                Op = PendingOp.Publish,
                TargetId = packId,
                SentAtRealtime = Time.realtimeSinceStartup,
                Answered = answer =>
                {
                    var refusals = new List<string>();
                    if (answer != null && answer.IsObject) ContentStudioCatalog.ReadStringList(answer["refusals"], refusals);
                    if (answer == null || !answer.IsObject) TellOfDesign(packId, "The server did not answer about the design.", null);
                    else if (answer.Str("status", string.Empty) == "error") TellOfDesign(packId, answer.Str("message", "The server refused the design."), null);
                    else if (refusals.Count > 0) TellOfDesign(packId, string.Empty, refusals);
                    else then(answer);
                },
            };
            return requestId;
        }

        // Say what became of a design, unless another file is open by now.
        private void TellOfDesign(string packId, string error, List<string> refusals, string status = "")
        {
            if (!string.Equals(SelectedDocumentId, packId, StringComparison.Ordinal)) return;
            _refusals.Clear();
            if (refusals != null) _refusals.AddRange(refusals);
            ErrorMessage = refusals != null && refusals.Count > 0 ? $"Publish refused: {refusals[0]}" : error;
            StatusMessage = status;
            RefreshAllViews(keepTypedText: true);
        }
    }
}
