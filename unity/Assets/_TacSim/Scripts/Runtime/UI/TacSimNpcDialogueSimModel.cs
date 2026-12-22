using System;
using System.Collections.Generic;
using System.Text;
using TacSim.Core;

namespace TacSim.UI
{
    public sealed class StudioNpcPromptPreview
    {
        public string AssembledPrompt = string.Empty;
        public int CharCount;
        public int EstimatedTokens;
        public int TierTokenCap;
        public bool OverBudget;
        public int AttachedLoreCount;
        public readonly List<string> MissingCommands = new List<string>();
        public readonly List<string> Warnings = new List<string>();
    }

    public sealed class StudioNpcProbeResult
    {
        public string Query = string.Empty;
        public string Verdict = "fallback"; // "guardrail_refusal" | "grounded_fact" | "lore_recall" | "fallback"
        public readonly List<string> MatchedItems = new List<string>();
        public string SimulatedReply = string.Empty;
    }

    public sealed class StudioNpcDialogueBatteryCase
    {
        public string Id = string.Empty; // "knows_recall" | "guardrail_refusal" | "lore_recall" | "fallback_probe"
        public string Label = string.Empty;
        public string Query = string.Empty;
        public string ExpectedVerdict = "fallback";
        public string ActualVerdict = "fallback";
        public bool Passed;
        public string SimulatedReply = string.Empty;
    }

    public sealed class StudioNpcDialogueBatteryReport
    {
        public readonly List<StudioNpcDialogueBatteryCase> Cases = new List<StudioNpcDialogueBatteryCase>();
        public int PassedCount;
        public int TotalCount;
        public int GroundingScorePct;
    }

    public sealed class StudioNpcRolePresetSpec
    {
        public string Id = string.Empty;
        public string Label = string.Empty;
        public string Role = "station";
        public string Tier = "minor";
        public string BaseSlug = "npc";
        public string Name = string.Empty;
        public string Persona = string.Empty;
        public string Background = string.Empty;
        public string SpeechStyle = string.Empty;
        public string[] Goals = Array.Empty<string>();
        public string[] Knows = Array.Empty<string>();
        public string[] DoesNotKnow = Array.Empty<string>();
        public string[] Fallback = Array.Empty<string>();
        public string[] Watch = Array.Empty<string>();
        public string[] Interfaces = Array.Empty<string>();
        public string[] CommandRefs = Array.Empty<string>();
        public string[] Tags = Array.Empty<string>();
    }

    public sealed class StudioQuestPacingReport
    {
        public int CheckpointCount;
        public int DistinctStations;
        public int DistinctRooms;
        public double EstimatedMinutes;
        public readonly Dictionary<string, int> ObjectiveMix = new Dictionary<string, int>(StringComparer.Ordinal);
        public int PacingScore;
        public readonly List<string> Warnings = new List<string>();
    }

    public sealed class StudioQuestCampaignNodeReport
    {
        public string EntryId = string.Empty;
        public string Title = string.Empty;
        public string Npc = string.Empty;
        public string ChoiceGroup = string.Empty;
        public string ChoicePath = string.Empty;
        public int ChainDepth;
        public double EstimatedMinutes;
        public double CumulativeMinutes;
        public int PacingScore;
        public string DominantActivity = "social";
        public bool UnqualifiedPrerequisite;
    }

    public sealed class StudioQuestCampaignReport
    {
        public int TotalQuests;
        public int RootQuestCount;
        public int MaxChainDepth;
        public readonly List<string> CriticalPathQuestIds = new List<string>();
        public double CriticalPathMinutes;
        public double TotalPackMinutes;
        public double EffectiveCampaignMinutes;
        public int ChoiceGroupCount;
        public int MaxQuestsPerGiver;
        public string BusiestGiverNpc = string.Empty;
        public int AveragePacingScore;
        public bool HasCycle;
        public readonly List<string> UnqualifiedPrereqIds = new List<string>();
        public int TradeCheckpoints;
        public int ExplorationCheckpoints;
        public int CombatOpsCheckpoints;
        public int SocialCheckpoints;
        public int CampaignHealthScore = 100;
        public readonly List<StudioQuestCampaignNodeReport> Nodes = new List<StudioQuestCampaignNodeReport>();
        public readonly List<string> Warnings = new List<string>();
    }

    /// <summary>
    /// Pure C# parity NPC Dialogue Prompt Assembler, Token Budget &amp; Interface Auditor,
    /// Deterministic Player Probe Simulator, and Quest Pacing Estimator
    /// (mirrors `web/src/lib/content/npc-dialogue-sim.ts`).
    /// </summary>
    public static class TacSimNpcDialogueSimModel
    {
        private static readonly Dictionary<string, string> InterfaceCommandMap = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            { "hire", "+sortie" },
            { "passenger", "+passage" },
            { "quest", "+quest" },
            { "coop", "+coop" },
        };

        private static bool IsPublicLore(string tier) =>
            string.IsNullOrEmpty(tier) || string.Equals(tier, "public", StringComparison.Ordinal);

        public static List<string> CollectAttachedLoreLines(
            StudioNpcModel npc,
            IReadOnlyList<StudioLorePoolModel> lorePools = null)
        {
            var lines = new List<string>();
            if (npc == null) return lines;
            for (int i = 0; i < npc.Lore.Count; i++)
            {
                if (IsPublicLore(npc.Lore[i].Tier) && !string.IsNullOrWhiteSpace(npc.Lore[i].Fact))
                    lines.Add($"{npc.Lore[i].Subject}: {npc.Lore[i].Fact}");
            }
            if (lorePools != null && npc.Tags.Count > 0)
            {
                var tagSet = new HashSet<string>(StringComparer.Ordinal);
                for (int t = 0; t < npc.Tags.Count; t++)
                {
                    string trimmed = (npc.Tags[t] ?? string.Empty).Trim();
                    if (!string.IsNullOrEmpty(trimmed)) tagSet.Add(trimmed);
                }
                for (int p = 0; p < lorePools.Count; p++)
                {
                    var pool = lorePools[p];
                    string poolTag = pool != null ? (pool.Tag ?? string.Empty).Trim() : string.Empty;
                    if (string.IsNullOrEmpty(poolTag) || !tagSet.Contains(poolTag)) continue;
                    for (int e = 0; e < pool.Entries.Count; e++)
                    {
                        if (IsPublicLore(pool.Entries[e].Tier) && !string.IsNullOrWhiteSpace(pool.Entries[e].Fact))
                            lines.Add($"[#{poolTag}] {pool.Entries[e].Subject}: {pool.Entries[e].Fact}");
                    }
                }
            }
            return lines;
        }

        public static StudioNpcPromptPreview AssemblePromptPreview(
            StudioNpcModel npc,
            IReadOnlyList<StudioLorePoolModel> lorePools = null)
        {
            var res = new StudioNpcPromptPreview();
            if (npc == null) return res;

            var attachedLore = CollectAttachedLoreLines(npc, lorePools);
            var parts = new List<string>
            {
                $"Name: {npc.Name} ({npc.EntryId}) | Tier: {npc.Tier} | Role: {npc.Role}",
                $"Station: {npc.RoomPack} :: {npc.Room}",
                $"Persona: {npc.Persona}",
                $"Background: {npc.Background}",
                $"Speech style: {npc.SpeechStyle}",
            };
            if (npc.Goals.Count > 0) parts.Add("Goals:\n- " + string.Join("\n- ", npc.Goals));
            if (npc.Knows.Count > 0) parts.Add("Knows:\n- " + string.Join("\n- ", npc.Knows));
            if (npc.DoesNotKnow.Count > 0) parts.Add("Out of scope (do not invent):\n- " + string.Join("\n- ", npc.DoesNotKnow));
            res.AttachedLoreCount = attachedLore.Count;
            if (attachedLore.Count > 0)
            {
                int take = Math.Min(8, attachedLore.Count);
                parts.Add($"Shared lore ({attachedLore.Count}):\n- " + string.Join("\n- ", attachedLore.GetRange(0, take)));
            }
            if (npc.CommandRefs.Count > 0) parts.Add("Command guidance: " + string.Join(", ", npc.CommandRefs));

            res.AssembledPrompt = string.Join("\n\n", parts);
            res.CharCount = res.AssembledPrompt.Length;
            res.EstimatedTokens = Math.Max(1, (res.CharCount + 3) / 4);
            res.TierTokenCap = npc.Tier == "major" ? 1600
                : (npc.Tier == "supporting" ? 1000
                : (npc.Tier == "minor" ? 600
                : (npc.Tier == "extra" ? 450 : 800)));
            res.OverBudget = res.EstimatedTokens > res.TierTokenCap;

            var existingCmds = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < npc.CommandRefs.Count; i++)
                existingCmds.Add((npc.CommandRefs[i] ?? string.Empty).Trim());
            for (int i = 0; i < npc.Interfaces.Count; i++)
            {
                if (InterfaceCommandMap.TryGetValue(npc.Interfaces[i], out string reqCmd) &&
                    !existingCmds.Contains(reqCmd) &&
                    !res.MissingCommands.Contains(reqCmd))
                {
                    res.MissingCommands.Add(reqCmd);
                }
            }

            if (res.OverBudget)
                res.Warnings.Add($"Estimated {res.EstimatedTokens} tokens exceeds {npc.Tier} tier budget ({res.TierTokenCap}).");
            if (res.MissingCommands.Count > 0)
                res.Warnings.Add("Interfaces expect command refs: " + string.Join(", ", res.MissingCommands));
            if (npc.Fallback.Count == 0)
                res.Warnings.Add("No deterministic fallback lines authored.");
            if (npc.DoesNotKnow.Count == 0)
                res.Warnings.Add("No out-of-scope guardrails (`does_not_know`) authored.");

            return res;
        }

        public static List<string> SyncRecommendedCommands(StudioNpcModel npc)
        {
            var next = new List<string>();
            if (npc == null) return next;
            next.AddRange(npc.CommandRefs);
            var existing = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < next.Count; i++)
                existing.Add((next[i] ?? string.Empty).Trim());
            for (int i = 0; i < npc.Interfaces.Count; i++)
            {
                if (InterfaceCommandMap.TryGetValue(npc.Interfaces[i], out string reqCmd) && existing.Add(reqCmd))
                    next.Add(reqCmd);
            }
            return next;
        }

        public static StudioNpcProbeResult ProbeDialogue(
            StudioNpcModel npc,
            string playerMessage,
            IReadOnlyList<StudioLorePoolModel> lorePools = null)
        {
            string query = (playerMessage ?? string.Empty).Trim();
            var res = new StudioNpcProbeResult { Query = query };
            if (npc == null) return res;

            var qTokens = Tokenize(query);

            // 1. Out-of-scope guardrails
            for (int i = 0; i < npc.DoesNotKnow.Count; i++)
            {
                if (OverlapScore(qTokens, npc.DoesNotKnow[i]) > 0)
                    res.MatchedItems.Add(npc.DoesNotKnow[i]);
            }
            if (res.MatchedItems.Count > 0)
            {
                res.Verdict = "guardrail_refusal";
                string fb = npc.Fallback.Count > 0 ? npc.Fallback[0] : "That is outside my watch.";
                res.SimulatedReply = $"[Guardrail hit] \"{fb}\" (declines: {res.MatchedItems[0]})";
                return res;
            }

            // 2. Direct knows (top 2 matches + command guidance hints — parity with web)
            var scoredKnows = new List<(string text, int score, int idx)>();
            for (int i = 0; i < npc.Knows.Count; i++)
            {
                int sc = OverlapScore(qTokens, npc.Knows[i]);
                if (sc > 0) scoredKnows.Add((npc.Knows[i], sc, i));
            }
            if (scoredKnows.Count > 0)
            {
                scoredKnows.Sort((a, b) =>
                {
                    int cmp = b.score.CompareTo(a.score);
                    return cmp != 0 ? cmp : a.idx.CompareTo(b.idx);
                });
                res.Verdict = "grounded_fact";
                int take = Math.Min(2, scoredKnows.Count);
                for (int i = 0; i < take; i++) res.MatchedItems.Add(scoredKnows[i].text);
                string cmdHint = string.Empty;
                if (npc.CommandRefs.Count > 0)
                {
                    int hintCount = Math.Min(2, npc.CommandRefs.Count);
                    cmdHint = " (hints: " + string.Join(", ", npc.CommandRefs.GetRange(0, hintCount)) + ")";
                }
                res.SimulatedReply = $"\"{scoredKnows[0].text}\"{cmdHint}";
                return res;
            }

            // 3. Personal & tag-attached shared lore (top 2 matches — parity with web)
            var attachedLore = CollectAttachedLoreLines(npc, lorePools);
            var scoredLore = new List<(string text, int score, int idx)>();
            for (int i = 0; i < attachedLore.Count; i++)
            {
                int sc = OverlapScore(qTokens, attachedLore[i]);
                if (sc > 0) scoredLore.Add((attachedLore[i], sc, i));
            }
            if (scoredLore.Count > 0)
            {
                scoredLore.Sort((a, b) =>
                {
                    int cmp = b.score.CompareTo(a.score);
                    return cmp != 0 ? cmp : a.idx.CompareTo(b.idx);
                });
                res.Verdict = "lore_recall";
                int take = Math.Min(2, scoredLore.Count);
                for (int i = 0; i < take; i++) res.MatchedItems.Add(scoredLore[i].text);
                res.SimulatedReply = $"[Lore recall] \"{scoredLore[0].text}\"";
                return res;
            }

            // 4. Deterministic fallback
            res.Verdict = "fallback";
            string fallbackLine = npc.Fallback.Count > 0 ? npc.Fallback[0] : "No fallback authored yet.";
            if (npc.Fallback.Count > 0) res.MatchedItems.Add(fallbackLine);
            res.SimulatedReply = $"[Fallback] \"{fallbackLine}\"";
            return res;
        }

        private const string FallbackBatteryQuery = "quantum hyperspace dragon crystal prophecy";

        public static readonly IReadOnlyList<StudioNpcRolePresetSpec> NpcRolePresets = new[]
        {
            new StudioNpcRolePresetSpec
            {
                Id = "storefront_merchant",
                Label = "Storefront Merchant (Station)",
                Role = "station",
                Tier = "minor",
                BaseSlug = "merchant",
                Name = "Factor Mireille Tan",
                Persona = "Sharp-eyed storefront factor tracking wholesale cargo prices and station warehouse inventory.",
                Background = "Fifteen years managing berthside wholesale counters and bonded commodity crates across the Belt.",
                SpeechStyle = "Crisp, numerical, polite when the ledger balances.",
                Goals = new[] { "Move bonded stock before storage demurrage accrues.", "Keep regular haulers supplied with fair quotes." },
                Knows = new[] { "Wholesale bids, storage demurrage, bonded storefront counter hours." },
                DoesNotKnow = new[] { "Classified fleet cipher keys; private syndicate ledgers." },
                Fallback = new[] { "Check the counter board while I reconcile this invoice.", "I only quote posted warehouse rates; ask the harbor desk for berth clearance." },
                Watch = new[] { "market", "quote", "cargo" },
                Interfaces = new[] { "npc.lore" },
                CommandRefs = new[] { "+market" },
                Tags = new[] { "corridor_trade" },
            },
            new StudioNpcRolePresetSpec
            {
                Id = "harbor_master",
                Label = "Harbor Master (Quest Dispatcher)",
                Role = "station",
                Tier = "major",
                BaseSlug = "harbor_master",
                Name = "Harbor Master Kofi Mensah",
                Persona = "Methodical traffic coordinator overseeing docking queues, manifests, and station dispatches.",
                Background = "Former orbital tug pilot promoted to run port registry and charter clearances.",
                SpeechStyle = "Measured, clipped, grounded in docking protocol.",
                Goals = new[] { "Keep docking rings clear of overdue hulls.", "Dispatch vetted captains on station maintenance contracts." },
                Knows = new[] { "Docking bay schedules, registry clearance rules, posted station contracts." },
                DoesNotKnow = new[] { "Unfiled black-market manifests; encrypted military patrol orders." },
                Fallback = new[] { "Hold by the registry counter until this docking beacon clears.", "File a standard manifest inquiry if you need bay clearance." },
                Watch = new[] { "berth", "registry", "contract" },
                Interfaces = new[] { "quest", "help" },
                CommandRefs = new[] { "+quest" },
                Tags = new[] { "corridor_trade", "port_ceres" },
            },
            new StudioNpcRolePresetSpec
            {
                Id = "dockyard_mechanic",
                Label = "Dockyard Mechanic (Crew for Hire)",
                Role = "crew",
                Tier = "minor",
                BaseSlug = "mechanic",
                Name = "Chief Wrench Tomas Herrera",
                Persona = "Practical dockyard mechanic keeping reaction thrusters and hull seals flightworthy.",
                Background = "Trained in Freeport repair gantries rebuilding pumps, radiators, and hull plating on Belt haulers.",
                SpeechStyle = "Blunt, practical, quick with torque specs.",
                Goals = new[] { "Sign aboard a well-kept freighter for steady maintenance work.", "Keep hull patches sealed and radiator loops balanced." },
                Knows = new[] { "Thruster nozzle servicing, hull seal patches, crew recovery duties." },
                DoesNotKnow = new[] { "Corporate boardroom mergers; confidential naval weapons telemetry." },
                Fallback = new[] { "Hand me a torque wrench and ask again after this seal holds.", "I fix hulls and drives; talk to the registry desk about port politics." },
                Watch = new[] { "hull", "repair", "thruster" },
                Interfaces = new[] { "hire" },
                CommandRefs = new[] { "+sortie", "+crew" },
                Tags = new[] { "corridor_trade" },
            },
            new StudioNpcRolePresetSpec
            {
                Id = "corridor_courier",
                Label = "Corridor Courier (Passenger)",
                Role = "passenger",
                Tier = "minor",
                BaseSlug = "courier",
                Name = "Courier Nadia Okafor",
                Persona = "Punctual inter-station courier carrying sealed commercial correspondence between Belt ports.",
                Background = "Rides fast freighter berths along the Ceres-Stickney lane delivering audited bills of lading.",
                SpeechStyle = "Brisk, courteous, focused on arrival windows.",
                Goals = new[] { "Reach Stickney Yards before the quarterly settlement bell.", "Book reliable cabin passage with a punctual captain." },
                Knows = new[] { "Inter-station transit schedules, cabin fare rates, courier pouch protocols." },
                DoesNotKnow = new[] { "Unsealed client ledgers; restricted naval transponder codes." },
                Fallback = new[] { "My timetable is tight; confirm your departure slot if you have a spare cabin.", "I only discuss passage terms and arrival windows." },
                Watch = new[] { "passage", "berth", "courier" },
                Interfaces = new[] { "passenger" },
                CommandRefs = new[] { "+passage", "+ship" },
                Tags = new[] { "corridor_trade" },
            },
            new StudioNpcRolePresetSpec
            {
                Id = "port_security",
                Label = "Port Security Officer (Station)",
                Role = "station",
                Tier = "extra",
                BaseSlug = "security",
                Name = "Officer Linnea Lindqvist",
                Persona = "Watchful concourse patrol officer enforcing airlock safety and customs checkpoints.",
                Background = "Walked concourse rings and cargo airlock inspections for eight tours.",
                SpeechStyle = "Calm, brief, by-the-book.",
                Goals = new[] { "Keep airlock seals unobstructed and weapons stowed on the concourse.", "Direct visitors to the customs desk or medical bay." },
                Knows = new[] { "Concourse safety rules, airlock inspection lanes, emergency exits." },
                DoesNotKnow = new[] { "Private merchant credit lines; undercover customs warrants." },
                Fallback = new[] { "Keep the airlock lane clear and check the posted concourse notice.", "Direct customs disputes to the harbor magistrate." },
                Watch = new[] { "security", "airlock", "customs" },
                Interfaces = new[] { "help" },
                CommandRefs = Array.Empty<string>(),
                Tags = new[] { "port_ceres" },
            },
        };

        /// <summary>
        /// Run a deterministic 3-to-4 check QA battery verifying knowledge recall,
        /// out-of-scope guardrail refusal, attached public lore recall (when present),
        /// and authored fallback handling (exact parity with web runNpcDialogueBattery).
        /// </summary>
        public static StudioNpcDialogueBatteryReport RunNpcDialogueBattery(
            StudioNpcModel npc,
            IReadOnlyList<StudioLorePoolModel> lorePools = null)
        {
            var report = new StudioNpcDialogueBatteryReport();
            if (npc == null) return report;

            string knowsQuery = FirstNonEmpty(npc.Knows, "station roster schedule");
            var knowsProbe = ProbeDialogue(npc, knowsQuery, lorePools);
            report.Cases.Add(new StudioNpcDialogueBatteryCase
            {
                Id = "knows_recall",
                Label = "Knowledge Recall",
                Query = knowsQuery,
                ExpectedVerdict = "grounded_fact",
                ActualVerdict = knowsProbe.Verdict,
                Passed = string.Equals(knowsProbe.Verdict, "grounded_fact", StringComparison.Ordinal),
                SimulatedReply = knowsProbe.SimulatedReply,
            });

            string guardQuery = FirstNonEmpty(npc.DoesNotKnow, "classified fleet cipher keys");
            var guardProbe = ProbeDialogue(npc, guardQuery, lorePools);
            report.Cases.Add(new StudioNpcDialogueBatteryCase
            {
                Id = "guardrail_refusal",
                Label = "Guardrail Refusal",
                Query = guardQuery,
                ExpectedVerdict = "guardrail_refusal",
                ActualVerdict = guardProbe.Verdict,
                Passed = string.Equals(guardProbe.Verdict, "guardrail_refusal", StringComparison.Ordinal),
                SimulatedReply = guardProbe.SimulatedReply,
            });

            var attachedLore = CollectAttachedLoreLines(npc, lorePools);
            if (attachedLore.Count > 0)
            {
                string loreQuery = attachedLore[0];
                var loreProbe = ProbeDialogue(npc, loreQuery, lorePools);
                report.Cases.Add(new StudioNpcDialogueBatteryCase
                {
                    Id = "lore_recall",
                    Label = "Attached Lore",
                    Query = loreQuery,
                    ExpectedVerdict = "lore_recall",
                    ActualVerdict = loreProbe.Verdict,
                    Passed = string.Equals(loreProbe.Verdict, "lore_recall", StringComparison.Ordinal) ||
                             string.Equals(loreProbe.Verdict, "grounded_fact", StringComparison.Ordinal),
                    SimulatedReply = loreProbe.SimulatedReply,
                });
            }

            var fbProbe = ProbeDialogue(npc, FallbackBatteryQuery, lorePools);
            bool hasFallback = false;
            for (int i = 0; i < npc.Fallback.Count; i++)
            {
                if (!string.IsNullOrWhiteSpace(npc.Fallback[i]))
                {
                    hasFallback = true;
                    break;
                }
            }
            report.Cases.Add(new StudioNpcDialogueBatteryCase
            {
                Id = "fallback_probe",
                Label = "Authored Fallback",
                Query = FallbackBatteryQuery,
                ExpectedVerdict = "fallback",
                ActualVerdict = fbProbe.Verdict,
                Passed = string.Equals(fbProbe.Verdict, "fallback", StringComparison.Ordinal) && hasFallback,
                SimulatedReply = fbProbe.SimulatedReply,
            });

            report.TotalCount = report.Cases.Count;
            int passed = 0;
            for (int i = 0; i < report.Cases.Count; i++)
                if (report.Cases[i].Passed) passed++;
            report.PassedCount = passed;
            report.GroundingScorePct = report.TotalCount > 0
                ? (int)Math.Round(passed * 100.0 / report.TotalCount, MidpointRounding.AwayFromZero)
                : 0;
            return report;
        }

        public static JsonNode CreateNpcFromRolePreset(
            JsonNode doc,
            string presetId,
            out StudioNpcModel createdModel,
            string roomPack = null,
            string room = null)
        {
            StudioNpcRolePresetSpec preset = NpcRolePresets[0];
            for (int i = 0; i < NpcRolePresets.Count; i++)
            {
                if (string.Equals(NpcRolePresets[i].Id, presetId, StringComparison.Ordinal))
                {
                    preset = NpcRolePresets[i];
                    break;
                }
            }

            string entryId = TacSimContentStudioModel.NextUniqueEntryId(doc, "npc", preset.BaseSlug);
            string slug = entryId.StartsWith("npc.", StringComparison.Ordinal) ? entryId.Substring(4) : entryId;
            string resolvedRoomPack = !string.IsNullOrWhiteSpace(roomPack) ? roomPack.Trim() : InferDefaultRoomPack(doc);
            string resolvedRoom = !string.IsNullOrWhiteSpace(room) ? room.Trim() : "room.c04_concourse";

            var model = new StudioNpcModel
            {
                Slug = slug,
                EntryId = entryId,
                Name = preset.Name,
                Tier = preset.Tier,
                RoomPack = resolvedRoomPack,
                Room = resolvedRoom,
                Enabled = true,
                Persona = preset.Persona,
                Background = preset.Background,
                SpeechStyle = preset.SpeechStyle,
                Role = preset.Role,
            };
            model.Goals.AddRange(preset.Goals);
            model.Knows.AddRange(preset.Knows);
            model.DoesNotKnow.AddRange(preset.DoesNotKnow);
            model.Fallback.AddRange(preset.Fallback);
            model.Watch.AddRange(preset.Watch);
            model.Interfaces.AddRange(preset.Interfaces);
            model.CommandRefs.AddRange(preset.CommandRefs);
            model.Tags.AddRange(preset.Tags);

            if (string.Equals(preset.Role, "crew", StringComparison.Ordinal))
            {
                model.CrewTerms = StarterCrewTerms(entryId, slug);
            }
            else if (string.Equals(preset.Role, "passenger", StringComparison.Ordinal))
            {
                model.PassengerTerms = StarterPassengerTerms(entryId, slug);
            }

            createdModel = model;
            return TacSimContentStudioModel.ApplyNpcModelToDoc(doc, model);
        }

        private static StudioCrewTerms StarterCrewTerms(string entryId, string slug)
        {
            var terms = new StudioCrewTerms
            {
                Schema = 1,
                Npc = entryId,
                Port = "ceres",
                FeeMinor = 45000,
                DailyWageMinor = 2200,
                EntryKey = "crew." + slug,
                EntryKind = "crew_offer",
                MissionScope = "subordinate_operator",
            };
            terms.Duties.Clear();
            terms.Duties.Add("recovery");
            terms.Duties.Add("mining");
            return terms;
        }

        private static StudioPassengerTerms StarterPassengerTerms(string entryId, string slug)
        {
            return new StudioPassengerTerms
            {
                Npc = entryId,
                Origin = "ceres",
                Destination = "stickney",
                FareMinor = 48000,
                OpeningFareMinor = 48000,
                MaxFareMinor = 62000,
                FundingMinor = 75000,
                DeadlineDays = 14,
                Opening = "Need a clean cabin to Stickney Yards before the settlement window closes.",
                Settled = "Prompt arrival and fair ledger, Captain.",
                EntryKey = "passenger." + slug,
            };
        }

        /// <summary>
        /// Give an NPC another role. Crew and passengers get a contract entry with starter terms when they
        /// have none. `removed` names the contract entries that the new role takes out of the pack.
        /// </summary>
        public static JsonNode ChangeNpcRole(JsonNode doc, StudioNpcModel npc, string role, out List<string> removed)
        {
            npc.Role = role;
            npc.Interfaces.Remove("hire");
            npc.Interfaces.Remove("passenger");
            if (role == "crew")
            {
                npc.CrewTerms = npc.CrewTerms ?? StarterCrewTerms(npc.EntryId, npc.Slug);
                npc.Interfaces.Add("hire");
                if (!npc.CommandRefs.Contains("+crew")) npc.CommandRefs.Add("+crew");
            }
            else if (role == "passenger")
            {
                npc.PassengerTerms = npc.PassengerTerms ?? StarterPassengerTerms(npc.EntryId, npc.Slug);
                npc.Interfaces.Add("passenger");
                if (!npc.CommandRefs.Contains("+passage")) npc.CommandRefs.Add("+passage");
            }

            var next = TacSimContentStudioModel.ApplyNpcModelToDoc(doc, npc);
            removed = new List<string>();
            foreach (string key in doc["entries"].AsObject().Keys)
                if (!next["entries"].ContainsKey(key)) removed.Add(key);
            removed.Sort(StringComparer.Ordinal);
            return next;
        }

        private static string FirstNonEmpty(IReadOnlyList<string> items, string fallback)
        {
            if (items != null)
            {
                for (int i = 0; i < items.Count; i++)
                {
                    string s = (items[i] ?? string.Empty).Trim();
                    if (!string.IsNullOrEmpty(s)) return s;
                }
            }
            return fallback;
        }

        private static string InferDefaultRoomPack(JsonNode doc)
        {
            if (doc != null && doc.IsObject && doc["manifest"].IsObject)
            {
                string id = doc["manifest"].Str("id", string.Empty).Trim();
                if (id.StartsWith("tacsim.cast.", StringComparison.Ordinal))
                    return "neighborhood." + id.Substring("tacsim.cast.".Length);
                if (id.StartsWith("neighborhood.", StringComparison.Ordinal))
                    return id;
            }
            return "neighborhood.ceres_freeport";
        }

        public static StudioQuestPacingReport AnalyzeQuestPacing(StudioQuestModel quest)
        {
            var res = new StudioQuestPacingReport();
            if (quest == null)
            {
                res.Warnings.Add("No quest selected.");
                return res;
            }

            var stations = new HashSet<string>(StringComparer.Ordinal);
            var rooms = new HashSet<string>(StringComparer.Ordinal);
            double minutes = 1.0;
            string prevStation = quest.NpcPack ?? string.Empty;
            int consecTalk = 0;
            int maxConsecTalk = 0;
            int missingInstr = 0;

            for (int i = 0; i < quest.Checkpoints.Count; i++)
            {
                var cp = quest.Checkpoints[i];
                if (!string.IsNullOrEmpty(cp.RoomPack)) stations.Add(cp.RoomPack);
                if (!string.IsNullOrEmpty(cp.RoomEntry)) rooms.Add(cp.RoomPack + ":" + cp.RoomEntry);
                string kind = cp.Objective != null ? cp.Objective.Kind : "observation";
                res.ObjectiveMix[kind] = res.ObjectiveMix.TryGetValue(kind, out int prev) ? prev + 1 : 1;
                minutes += ObjectiveMinutes(kind);
                if (!string.IsNullOrEmpty(cp.RoomPack) && !string.IsNullOrEmpty(prevStation) &&
                    !string.Equals(cp.RoomPack, prevStation, StringComparison.Ordinal))
                {
                    minutes += 3.5;
                }
                if (!string.IsNullOrEmpty(cp.RoomPack)) prevStation = cp.RoomPack;

                if (kind == "contact" || kind == "observation")
                {
                    consecTalk++;
                    if (consecTalk > maxConsecTalk) maxConsecTalk = consecTalk;
                }
                else
                {
                    consecTalk = 0;
                }
                if (string.IsNullOrWhiteSpace(cp.Instructions)) missingInstr++;
            }

            if (quest.Checkpoints.Count == 0) res.Warnings.Add("Quest has zero checkpoints.");
            if (string.IsNullOrWhiteSpace(quest.Introduction)) res.Warnings.Add("Giver introduction prose is empty.");
            if (string.IsNullOrWhiteSpace(quest.Completion)) res.Warnings.Add("Completion prose is empty.");
            if (maxConsecTalk >= 3) res.Warnings.Add($"{maxConsecTalk} consecutive contact/observation steps with no trade, transit, or survey break.");
            if (missingInstr > 0) res.Warnings.Add($"{missingInstr} checkpoint(s) missing player guidance instructions.");

            res.CheckpointCount = quest.Checkpoints.Count;
            res.DistinctStations = stations.Count;
            res.DistinctRooms = rooms.Count;
            res.EstimatedMinutes = Math.Round(minutes, 1, MidpointRounding.AwayFromZero);
            int penalty = res.Warnings.Count * 16 + (quest.Checkpoints.Count == 0 ? 40 : 0);
            res.PacingScore = Math.Max(0, Math.Min(100, 100 - penalty));
            return res;
        }

        private static string ClassifyObjectiveActivity(string kind)
        {
            switch (kind)
            {
                case "trade":
                case "market_purchase":
                case "market_sale":
                case "passenger":
                case "paid_passage":
                    return "trade";
                case "survey":
                case "survey_commission":
                case "surface_mine":
                    return "exploration";
                case "ship_refit":
                    return "combat_ops";
                default:
                    return "social";
            }
        }

        private sealed class ChainTraceResult
        {
            public int Depth;
            public double Minutes;
            public readonly List<string> Path = new List<string>();
        }

        public static StudioQuestCampaignReport SimulateQuestCampaign(
            string packId,
            IReadOnlyList<StudioQuestModel> quests)
        {
            var report = new StudioQuestCampaignReport();
            if (quests == null || quests.Count == 0) return report;

            string normPack = (packId ?? string.Empty).Trim();
            var byId = new Dictionary<string, StudioQuestModel>(StringComparer.Ordinal);
            var pacingById = new Dictionary<string, StudioQuestPacingReport>(StringComparer.Ordinal);
            for (int i = 0; i < quests.Count; i++)
            {
                var q = quests[i];
                byId[q.EntryId] = q;
                pacingById[q.EntryId] = AnalyzeQuestPacing(q);
            }

            var parentOf = new Dictionary<string, string>(StringComparer.Ordinal);
            var unqualifiedSet = new HashSet<string>(StringComparer.Ordinal);
            var giverCounts = new Dictionary<string, int>(StringComparer.Ordinal);

            for (int i = 0; i < quests.Count; i++)
            {
                var q = quests[i];
                string giver = (q.Npc ?? string.Empty).Trim();
                if (!string.IsNullOrEmpty(giver))
                    giverCounts[giver] = giverCounts.TryGetValue(giver, out int c) ? c + 1 : 1;

                if (string.Equals(q.PrerequisiteKind, "completed", StringComparison.Ordinal))
                {
                    string pre = (q.PrerequisiteQuest ?? string.Empty).Trim();
                    if (!string.IsNullOrEmpty(pre))
                    {
                        int slash = pre.IndexOf('/');
                        if (slash < 0)
                        {
                            report.UnqualifiedPrereqIds.Add(q.EntryId);
                            unqualifiedSet.Add(q.EntryId);
                            if (byId.ContainsKey(pre)) parentOf[q.EntryId] = pre;
                        }
                        else
                        {
                            string pPack = pre.Substring(0, slash);
                            string pEntry = pre.Substring(slash + 1);
                            if ((string.IsNullOrEmpty(normPack) || string.Equals(pPack, normPack, StringComparison.Ordinal)) &&
                                byId.ContainsKey(pEntry))
                            {
                                parentOf[q.EntryId] = pEntry;
                            }
                        }
                    }
                }
            }

            var memo = new Dictionary<string, ChainTraceResult>(StringComparer.Ordinal);
            ChainTraceResult TraceChain(string id, HashSet<string> visiting)
            {
                if (memo.TryGetValue(id, out var cached)) return cached;
                double ownMin = pacingById.TryGetValue(id, out var pr) ? pr.EstimatedMinutes : 0.0;
                if (visiting.Contains(id))
                {
                    report.HasCycle = true;
                    var cyc = new ChainTraceResult { Depth = 1, Minutes = ownMin };
                    cyc.Path.Add(id);
                    return cyc;
                }
                if (!parentOf.TryGetValue(id, out string parent))
                {
                    var root = new ChainTraceResult { Depth = 1, Minutes = ownMin };
                    root.Path.Add(id);
                    memo[id] = root;
                    return root;
                }
                visiting.Add(id);
                var pRes = TraceChain(parent, visiting);
                visiting.Remove(id);
                if (pRes.Path.Contains(id))
                {
                    report.HasCycle = true;
                    var cyc = new ChainTraceResult { Depth = 1, Minutes = ownMin };
                    cyc.Path.Add(id);
                    memo[id] = cyc;
                    return cyc;
                }
                var res = new ChainTraceResult
                {
                    Depth = pRes.Depth + 1,
                    Minutes = Math.Round(pRes.Minutes + ownMin, 1, MidpointRounding.AwayFromZero),
                };
                res.Path.AddRange(pRes.Path);
                res.Path.Add(id);
                memo[id] = res;
                return res;
            }

            var choiceGroupMax = new Dictionary<string, double>(StringComparer.Ordinal);
            double ungroupedMinutes = 0.0;
            double totalMinutesRaw = 0.0;
            int sumPacing = 0;

            double bestCritMin = -1.0;
            int bestCritDepth = -1;
            string bestCritId = string.Empty;

            for (int i = 0; i < quests.Count; i++)
            {
                var q = quests[i];
                var pacing = pacingById[q.EntryId];
                var chain = TraceChain(q.EntryId, new HashSet<string>(StringComparer.Ordinal));
                if (!parentOf.ContainsKey(q.EntryId)) report.RootQuestCount++;

                int qTrade = 0, qExplore = 0, qOps = 0, qSocial = 0;
                for (int c = 0; c < q.Checkpoints.Count; c++)
                {
                    string kind = q.Checkpoints[c].Objective != null ? q.Checkpoints[c].Objective.Kind : "observation";
                    string bucket = ClassifyObjectiveActivity(kind);
                    if (bucket == "trade") { qTrade++; report.TradeCheckpoints++; }
                    else if (bucket == "exploration") { qExplore++; report.ExplorationCheckpoints++; }
                    else if (bucket == "combat_ops") { qOps++; report.CombatOpsCheckpoints++; }
                    else { qSocial++; report.SocialCheckpoints++; }
                }

                string dominant = "social";
                int bestCnt = -1;
                if (qTrade > bestCnt) { bestCnt = qTrade; dominant = "trade"; }
                if (qExplore > bestCnt) { bestCnt = qExplore; dominant = "exploration"; }
                if (qOps > bestCnt) { bestCnt = qOps; dominant = "combat_ops"; }
                if (qSocial > bestCnt) { dominant = "social"; }
                if (q.Checkpoints.Count == 0) dominant = "social";

                totalMinutesRaw += pacing.EstimatedMinutes;
                sumPacing += pacing.PacingScore;

                string cg = (q.ChoiceGroup ?? string.Empty).Trim();
                if (!string.IsNullOrEmpty(cg))
                {
                    if (!choiceGroupMax.TryGetValue(cg, out double prev) || pacing.EstimatedMinutes > prev)
                        choiceGroupMax[cg] = pacing.EstimatedMinutes;
                }
                else
                {
                    ungroupedMinutes += pacing.EstimatedMinutes;
                }

                if (chain.Minutes > bestCritMin ||
                    (chain.Minutes == bestCritMin && chain.Depth > bestCritDepth) ||
                    (chain.Minutes == bestCritMin && chain.Depth == bestCritDepth &&
                     (string.IsNullOrEmpty(bestCritId) || string.CompareOrdinal(q.EntryId, bestCritId) < 0)))
                {
                    bestCritMin = chain.Minutes;
                    bestCritDepth = chain.Depth;
                    bestCritId = q.EntryId;
                    report.CriticalPathQuestIds.Clear();
                    report.CriticalPathQuestIds.AddRange(chain.Path);
                }

                if (chain.Depth > report.MaxChainDepth) report.MaxChainDepth = chain.Depth;

                report.Nodes.Add(new StudioQuestCampaignNodeReport
                {
                    EntryId = q.EntryId,
                    Title = q.Title,
                    Npc = q.Npc,
                    ChoiceGroup = cg,
                    ChoicePath = (q.ChoicePath ?? string.Empty).Trim(),
                    ChainDepth = chain.Depth,
                    EstimatedMinutes = pacing.EstimatedMinutes,
                    CumulativeMinutes = chain.Minutes,
                    PacingScore = pacing.PacingScore,
                    DominantActivity = dominant,
                    UnqualifiedPrerequisite = unqualifiedSet.Contains(q.EntryId),
                });
            }

            double effRaw = ungroupedMinutes;
            foreach (double bm in choiceGroupMax.Values) effRaw += bm;

            foreach (var kv in giverCounts)
            {
                if (kv.Value > report.MaxQuestsPerGiver ||
                    (kv.Value == report.MaxQuestsPerGiver &&
                     (string.IsNullOrEmpty(report.BusiestGiverNpc) || string.CompareOrdinal(kv.Key, report.BusiestGiverNpc) < 0)))
                {
                    report.MaxQuestsPerGiver = kv.Value;
                    report.BusiestGiverNpc = kv.Key;
                }
            }

            report.TotalQuests = quests.Count;
            report.CriticalPathMinutes = Math.Round(Math.Max(0.0, bestCritMin), 1, MidpointRounding.AwayFromZero);
            report.TotalPackMinutes = Math.Round(totalMinutesRaw, 1, MidpointRounding.AwayFromZero);
            report.EffectiveCampaignMinutes = Math.Round(effRaw, 1, MidpointRounding.AwayFromZero);
            report.ChoiceGroupCount = choiceGroupMax.Count;
            report.AveragePacingScore = (int)Math.Round(sumPacing / (double)quests.Count, MidpointRounding.AwayFromZero);

            int activeBuckets =
                (report.TradeCheckpoints > 0 ? 1 : 0) +
                (report.ExplorationCheckpoints > 0 ? 1 : 0) +
                (report.CombatOpsCheckpoints > 0 ? 1 : 0) +
                (report.SocialCheckpoints > 0 ? 1 : 0);

            int health = 100;
            if (report.HasCycle)
            {
                health -= 20;
                report.Warnings.Add("Prerequisite cycle detected in campaign progression graph.");
            }
            if (report.UnqualifiedPrereqIds.Count > 0)
            {
                health -= 15;
                report.Warnings.Add($"{report.UnqualifiedPrereqIds.Count} quest(s) use unqualified bare prerequisite IDs (must use pack_id/entry_id).");
            }
            if (report.MaxQuestsPerGiver > 8)
            {
                health -= 15;
                report.Warnings.Add($"Giver '{report.BusiestGiverNpc}' exceeds the 8-quest NPC cap ({report.MaxQuestsPerGiver} quests).");
            }
            if (quests.Count >= 3 && activeBuckets < 2)
            {
                health -= 10;
                report.Warnings.Add($"Campaign uses only one activity type across {quests.Count} quests; mix trade, exploration, and social objectives.");
            }
            if (report.AveragePacingScore < 80)
            {
                health -= 10;
                report.Warnings.Add($"Average quest pacing score is {report.AveragePacingScore}% (target >= 80%).");
            }

            report.CampaignHealthScore = Math.Max(0, health);
            return report;
        }

        public static JsonNode QualifyBareQuestPrerequisites(JsonNode doc, string packId, out int qualifiedCount)
        {
            qualifiedCount = 0;
            if (doc == null || !doc.IsObject) return doc;
            var cloned = doc.Clone();
            string resolvedPack = !string.IsNullOrWhiteSpace(packId)
                ? packId.Trim()
                : (cloned["manifest"].IsObject ? cloned["manifest"].Str("id", string.Empty).Trim() : string.Empty);
            if (string.IsNullOrEmpty(resolvedPack) || !cloned["entries"].IsObject) return doc;

            foreach (var kv in cloned["entries"].AsObject())
            {
                var entry = kv.Value;
                if (entry == null || !entry.IsObject || !string.Equals(entry.Str("kind", ""), "quest", StringComparison.Ordinal))
                    continue;
                var def = entry["def"];
                if (def == null || !def.IsObject || !def["prerequisite"].IsObject) continue;
                var comp = def["prerequisite"]["completed"];
                if (comp == null || !comp.IsObject || comp["quest"].Kind != JsonKind.String) continue;
                string raw = comp.Str("quest", string.Empty).Trim();
                if (!string.IsNullOrEmpty(raw) && raw.IndexOf('/') < 0)
                {
                    comp["quest"] = JsonNode.FromString(resolvedPack + "/" + raw);
                    qualifiedCount++;
                }
            }
            return qualifiedCount > 0 ? cloned : doc;
        }

        private static double ObjectiveMinutes(string kind)
        {
            switch (kind)
            {
                case "observation": return 1.5;
                case "contact": return 2.0;
                case "coop_enrolment": return 2.5;
                case "market_purchase": return 2.5;
                case "market_sale": return 2.5;
                case "ship_refit": return 3.0;
                case "trade": return 3.5;
                case "passenger": return 4.5;
                case "paid_passage": return 5.0;
                case "survey": return 5.5;
                case "surface_mine": return 6.0;
                case "survey_commission": return 6.5;
                default: return 3.0;
            }
        }

        private static HashSet<string> Tokenize(string text)
        {
            var set = new HashSet<string>(StringComparer.Ordinal);
            if (string.IsNullOrEmpty(text)) return set;
            var cur = new StringBuilder();
            string lower = text.ToLowerInvariant();
            for (int i = 0; i < lower.Length; i++)
            {
                char c = lower[i];
                if ((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '_')
                {
                    cur.Append(c);
                }
                else if (cur.Length > 0)
                {
                    if (cur.Length >= 3) set.Add(cur.ToString());
                    cur.Clear();
                }
            }
            if (cur.Length >= 3) set.Add(cur.ToString());
            return set;
        }

        private static int OverlapScore(HashSet<string> queryTokens, string text)
        {
            if (queryTokens.Count == 0 || string.IsNullOrEmpty(text)) return 0;
            var target = Tokenize(text);
            int hits = 0;
            foreach (var t in queryTokens)
            {
                if (target.Contains(t)) hits++;
            }
            return hits;
        }

        private static readonly (string term, string replacement)[] Dialogue2350Replacements =
        {
            ("gravity plating", "spin deck"),
            ("hyperspace", "corridor"),
            ("teleport", "shuttle transfer"),
            ("android", "drone rig"),
            ("alien", "outer-belt"),
            ("warp", "transit burn"),
            ("FTL", "high-G flip"),
        };

        private const string CanonicalSafeGuardrail =
            "Classified naval cipher keys; private syndicate black-market ledgers.";

        private static readonly HashSet<string> DialogueStopWords = new HashSet<string>(StringComparer.Ordinal)
        {
            "the", "and", "for", "with", "from", "that", "this", "are", "was", "were",
            "have", "has", "had", "not", "but", "into", "over", "under", "about", "your",
            "their", "our", "its", "any", "all", "only", "more", "than", "when", "what",
            "who", "how", "where", "why", "will", "would", "could", "should", "can", "may",
            "been", "being", "out", "off", "per", "via", "else", "some", "each", "other",
            "such", "very", "just", "also", "then", "them", "they", "you", "she", "him",
            "her", "his", "does", "did", "done", "own", "here", "there", "now", "well",
        };

        private static HashSet<string> ContentTokens(string text)
        {
            var raw = Tokenize(text);
            var outSet = new HashSet<string>(StringComparer.Ordinal);
            foreach (var w in raw)
                if (w.Length >= 4 && !DialogueStopWords.Contains(w)) outSet.Add(w);
            return outSet;
        }

        private static int ContentOverlapScore(HashSet<string> queryTokens, string text)
        {
            if (queryTokens.Count == 0 || string.IsNullOrEmpty(text)) return 0;
            var target = ContentTokens(text);
            int hits = 0;
            foreach (var t in queryTokens)
                if (target.Contains(t)) hits++;
            return hits;
        }

        private static bool MatchesGuardrailContent(HashSet<string> queryTokens, string dnkLine)
        {
            if (queryTokens.Count == 0 || string.IsNullOrEmpty(dnkLine)) return false;
            var dTokens = ContentTokens(dnkLine);
            if (dTokens.Count == 0) return false;
            int hits = 0;
            foreach (var t in queryTokens)
                if (dTokens.Contains(t)) hits++;
            int threshold = (queryTokens.Count >= 3 && dTokens.Count >= 2) ? 2 : 1;
            return hits >= threshold;
        }

        private static string ProbeContentAwareVerdict(
            StudioNpcModel npc,
            IReadOnlyList<StudioLorePoolModel> lorePools,
            string query)
        {
            var qTokens = ContentTokens(query);
            for (int i = 0; i < npc.DoesNotKnow.Count; i++)
                if (MatchesGuardrailContent(qTokens, npc.DoesNotKnow[i])) return "guardrail_refusal";
            for (int i = 0; i < npc.Knows.Count; i++)
                if (ContentOverlapScore(qTokens, npc.Knows[i]) > 0) return "grounded_fact";
            var attached = CollectAttachedLoreLines(npc, lorePools);
            for (int i = 0; i < attached.Count; i++)
                if (ContentOverlapScore(qTokens, attached[i]) > 0) return "lore_recall";
            return "fallback";
        }

        private static (int passedCount, int totalCount, int groundingScorePct) RunContentAwareDialogueBattery(
            StudioNpcModel npc,
            IReadOnlyList<StudioLorePoolModel> lorePools)
        {
            int passed = 0, total = 0;
            string knowsQuery = "station roster schedule";
            for (int i = 0; i < npc.Knows.Count; i++)
                if (!string.IsNullOrWhiteSpace(npc.Knows[i])) { knowsQuery = npc.Knows[i].Trim(); break; }
            total++;
            if (ProbeContentAwareVerdict(npc, lorePools, knowsQuery) == "grounded_fact") passed++;

            string guardQuery = "classified fleet cipher keys";
            for (int i = 0; i < npc.DoesNotKnow.Count; i++)
                if (!string.IsNullOrWhiteSpace(npc.DoesNotKnow[i])) { guardQuery = npc.DoesNotKnow[i].Trim(); break; }
            total++;
            if (ProbeContentAwareVerdict(npc, lorePools, guardQuery) == "guardrail_refusal") passed++;

            var attached = CollectAttachedLoreLines(npc, lorePools);
            if (attached.Count > 0)
            {
                total++;
                string lv = ProbeContentAwareVerdict(npc, lorePools, attached[0]);
                if (lv == "lore_recall" || lv == "grounded_fact") passed++;
            }

            total++;
            string fbv = ProbeContentAwareVerdict(npc, lorePools, FallbackBatteryQuery);
            if (fbv == "fallback" && npc.Fallback.Exists(f => !string.IsNullOrWhiteSpace(f))) passed++;

            int pct = total > 0 ? (int)Math.Round((passed * 100.0) / total, MidpointRounding.AwayFromZero) : 0;
            return (passed, total, pct);
        }

        private static string GradeForDialogueScore(int score)
        {
            if (score >= 90) return "A";
            if (score >= 75) return "B";
            if (score >= 60) return "C";
            if (score >= 40) return "D";
            return "F";
        }

        private static bool IsWordBoundaryChar(char ch) =>
            (ch >= '0' && ch <= '9') || (ch >= 'A' && ch <= 'Z') || (ch >= 'a' && ch <= 'z');

        private static bool ContainsWholeTermCaseInsensitive(string text, string term)
        {
            if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(term)) return false;
            string hay = text.ToLowerInvariant();
            string needle = term.ToLowerInvariant();
            int pos = 0;
            while (pos <= hay.Length - needle.Length)
            {
                int idx = hay.IndexOf(needle, pos, StringComparison.Ordinal);
                if (idx < 0) return false;
                bool beforeOk = idx == 0 || !IsWordBoundaryChar(hay[idx - 1]);
                int afterIdx = idx + needle.Length;
                bool afterOk = afterIdx >= hay.Length || !IsWordBoundaryChar(hay[afterIdx]);
                if (beforeOk && afterOk) return true;
                pos = idx + 1;
            }
            return false;
        }

        private static string ReplaceWholeTermCaseInsensitive(string text, string term, string replacement, out bool replaced)
        {
            replaced = false;
            if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(term)) return text ?? string.Empty;
            string hay = text.ToLowerInvariant();
            string needle = term.ToLowerInvariant();
            int pos = 0;
            var sb = new StringBuilder(text.Length);
            while (pos < text.Length)
            {
                int idx = hay.IndexOf(needle, pos, StringComparison.Ordinal);
                if (idx < 0)
                {
                    sb.Append(text, pos, text.Length - pos);
                    break;
                }
                bool beforeOk = idx == 0 || !IsWordBoundaryChar(hay[idx - 1]);
                int afterIdx = idx + needle.Length;
                bool afterOk = afterIdx >= hay.Length || !IsWordBoundaryChar(hay[afterIdx]);
                if (beforeOk && afterOk)
                {
                    sb.Append(text, pos, idx - pos);
                    sb.Append(replacement);
                    pos = afterIdx;
                    replaced = true;
                }
                else
                {
                    sb.Append(text, pos, idx - pos + 1);
                    pos = idx + 1;
                }
            }
            return replaced ? sb.ToString() : text;
        }

        private static List<string> FindBannedTermsInNpc(StudioNpcModel npc)
        {
            var texts = new List<string> { npc.Persona, npc.Background, npc.SpeechStyle };
            texts.AddRange(npc.Knows);
            texts.AddRange(npc.Fallback);
            var found = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < texts.Count; i++)
            {
                if (string.IsNullOrEmpty(texts[i])) continue;
                for (int r = 0; r < Dialogue2350Replacements.Length; r++)
                {
                    if (ContainsWholeTermCaseInsensitive(texts[i], Dialogue2350Replacements[r].term))
                        found.Add(Dialogue2350Replacements[r].term);
                }
            }
            var list = new List<string>(found);
            list.Sort(StringComparer.Ordinal);
            return list;
        }

        private static string ScrubBannedTermsInText(string text, out bool changed)
        {
            string cur = text ?? string.Empty;
            changed = false;
            for (int r = 0; r < Dialogue2350Replacements.Length; r++)
            {
                cur = ReplaceWholeTermCaseInsensitive(cur, Dialogue2350Replacements[r].term, Dialogue2350Replacements[r].replacement, out bool rep);
                if (rep) changed = true;
            }
            return cur;
        }

        private static bool HasSelfConflictingGuardrail(StudioNpcModel npc, IReadOnlyList<StudioLorePoolModel> lorePools)
        {
            for (int i = 0; i < npc.Knows.Count; i++)
            {
                if (string.IsNullOrWhiteSpace(npc.Knows[i])) continue;
                if (ProbeContentAwareVerdict(npc, lorePools, npc.Knows[i]) == "guardrail_refusal") return true;
            }
            return false;
        }

        public static StudioCastPackDialogueQaReport RunCastPackDialogueQa(JsonNode doc)
        {
            var npcs = TacSimContentStudioModel.ExtractNpcModels(doc);
            npcs.Sort((a, b) => string.CompareOrdinal(a.EntryId, b.EntryId));
            var lorePools = TacSimContentStudioModel.ExtractLorePools(doc);

            var rep = new StudioCastPackDialogueQaReport { NpcCount = npcs.Count };
            int groundingSum = 0;

            for (int i = 0; i < npcs.Count; i++)
            {
                var npc = npcs[i];
                var prompt = AssemblePromptPreview(npc, lorePools);
                var battery = RunContentAwareDialogueBattery(npc, lorePools);
                var bannedHits = FindBannedTermsInNpc(npc);
                bool selfConflict = HasSelfConflictingGuardrail(npc, lorePools);

                groundingSum += battery.groundingScorePct;
                rep.BannedTermHitCount += bannedHits.Count;
                if (selfConflict) rep.SelfConflictCount++;

                if (selfConflict)
                {
                    rep.Findings.Add(new StudioCastDialogueFinding
                    {
                        Severity = "error",
                        Code = "SELF_CONFLICTING_GUARDRAIL",
                        EntryId = npc.EntryId,
                        AutoFixable = true,
                        Message = $"Cast entry '{npc.EntryId}' has a does_not_know guardrail that intercepts its own knows fact.",
                    });
                }
                if (bannedHits.Count > 0)
                {
                    rep.Findings.Add(new StudioCastDialogueFinding
                    {
                        Severity = "error",
                        Code = "BANNED_2350_DIALOGUE_TERM",
                        EntryId = npc.EntryId,
                        AutoFixable = true,
                        Message = $"Cast entry '{npc.EntryId}' uses banned 2350 prose term(s): {string.Join(", ", bannedHits)}.",
                    });
                }
                if (battery.passedCount < battery.totalCount && !selfConflict)
                {
                    rep.Findings.Add(new StudioCastDialogueFinding
                    {
                        Severity = "error",
                        Code = "FAILED_DIALOGUE_BATTERY",
                        EntryId = npc.EntryId,
                        AutoFixable = true,
                        Message = $"Cast entry '{npc.EntryId}' passed {battery.passedCount}/{battery.totalCount} dialogue QA probe(s) ({battery.groundingScorePct}%).",
                    });
                }
                if (prompt.MissingCommands.Count > 0)
                {
                    rep.Findings.Add(new StudioCastDialogueFinding
                    {
                        Severity = "warning",
                        Code = "UNSYNCED_INTERFACE_COMMANDS",
                        EntryId = npc.EntryId,
                        AutoFixable = npc.CommandRefs.Count < 8,
                        Message = $"Cast entry '{npc.EntryId}' is missing interface command ref(s): {string.Join(", ", prompt.MissingCommands)}.",
                    });
                }
                if (prompt.OverBudget)
                {
                    rep.Findings.Add(new StudioCastDialogueFinding
                    {
                        Severity = "warning",
                        Code = "PROMPT_OVER_BUDGET",
                        EntryId = npc.EntryId,
                        AutoFixable = false,
                        Message = $"Cast entry '{npc.EntryId}' prompt ({prompt.EstimatedTokens} tok) exceeds {npc.Tier} cap ({prompt.TierTokenCap} tok).",
                    });
                }

                bool clean = !selfConflict && bannedHits.Count == 0 &&
                             battery.passedCount == battery.totalCount &&
                             prompt.MissingCommands.Count == 0 && !prompt.OverBudget;
                if (clean) rep.CleanNpcCount++;

                var row = new StudioCastNpcDialogueQaRow
                {
                    EntryId = npc.EntryId,
                    Name = npc.Name,
                    Tier = npc.Tier,
                    EstimatedTokens = prompt.EstimatedTokens,
                    TierTokenCap = prompt.TierTokenCap,
                    GroundingScorePct = battery.groundingScorePct,
                    PassedCases = battery.passedCount,
                    TotalCases = battery.totalCount,
                    SelfConflictingGuardrail = selfConflict,
                    MissingCommandsCount = prompt.MissingCommands.Count,
                    Clean = clean,
                };
                row.BannedTermHits.AddRange(bannedHits);
                rep.Rows.Add(row);
            }

            rep.Findings.Sort((a, b) =>
            {
                int sev = (a.Severity == "error" ? 0 : 1).CompareTo(b.Severity == "error" ? 0 : 1);
                if (sev != 0) return sev;
                int c = string.CompareOrdinal(a.Code, b.Code);
                if (c != 0) return c;
                return string.CompareOrdinal(a.EntryId, b.EntryId);
            });

            int errs = 0, warns = 0, autoFix = 0;
            for (int i = 0; i < rep.Findings.Count; i++)
            {
                if (rep.Findings[i].Severity == "error") errs++; else warns++;
                if (rep.Findings[i].AutoFixable) autoFix++;
            }

            rep.ErrorCount = errs;
            rep.WarningCount = warns;
            rep.AutoFixableCount = autoFix;
            rep.AverageGroundingPct = npcs.Count > 0
                ? (int)Math.Round(groundingSum / (double)npcs.Count, MidpointRounding.AwayFromZero)
                : 100;
            int rawScore = Math.Max(0, 100 - errs * 18 - warns * 6);
            rep.QaScore = errs > 0 ? Math.Min(rawScore, 74) : rawScore;
            rep.Grade = GradeForDialogueScore(rep.QaScore);
            rep.ReadyForRelease = errs == 0 && rep.QaScore >= 85;
            rep.Summary = $"Cast Dialogue QA Grade {rep.Grade} {rep.QaScore}% ({rep.CleanNpcCount}/{rep.NpcCount} clean · avg grounding {rep.AverageGroundingPct}% · {errs}e/{warns}w)";
            return rep;
        }

        public static StudioCastPackDialogueAutoGroundResult AutoGroundCastPackDialogue(JsonNode doc)
        {
            var before = RunCastPackDialogueQa(doc);
            var workingDoc = doc != null ? doc.Clone() : JsonNode.NewObject();
            if (before.AutoFixableCount == 0)
            {
                return new StudioCastPackDialogueAutoGroundResult
                {
                    Doc = workingDoc,
                    Changed = false,
                    BeforeReport = before,
                    AfterReport = before,
                    Summary = "Cast dialogue profiles already pass all grounding and 2350 theme checks.",
                };
            }

            var npcs = TacSimContentStudioModel.ExtractNpcModels(workingDoc);
            npcs.Sort((a, b) => string.CompareOrdinal(a.EntryId, b.EntryId));
            var lorePools = TacSimContentStudioModel.ExtractLorePools(workingDoc);

            int scrubbed = 0, conflicts = 0, seeded = 0, syncedCmds = 0;

            for (int i = 0; i < npcs.Count; i++)
            {
                var npc = npcs[i];
                bool dirty = false;

                npc.Persona = ScrubBannedTermsInText(npc.Persona, out bool pc);
                if (pc) { scrubbed++; dirty = true; }
                npc.Background = ScrubBannedTermsInText(npc.Background, out bool bc);
                if (bc) { scrubbed++; dirty = true; }
                npc.SpeechStyle = ScrubBannedTermsInText(npc.SpeechStyle, out bool sc);
                if (sc) { scrubbed++; dirty = true; }

                for (int k = 0; k < npc.Knows.Count; k++)
                {
                    npc.Knows[k] = ScrubBannedTermsInText(npc.Knows[k], out bool kc);
                    if (kc) { scrubbed++; dirty = true; }
                }
                for (int f = 0; f < npc.Fallback.Count; f++)
                {
                    npc.Fallback[f] = ScrubBannedTermsInText(npc.Fallback[f], out bool fc);
                    if (fc) { scrubbed++; dirty = true; }
                }

                if (!npc.Knows.Exists(k => !string.IsNullOrWhiteSpace(k)))
                {
                    npc.Knows.Clear();
                    npc.Knows.Add($"{(!string.IsNullOrEmpty(npc.Name) ? npc.Name : npc.EntryId)} station roster; local berth schedules.");
                    seeded++;
                    dirty = true;
                }
                if (!npc.Fallback.Exists(f => !string.IsNullOrWhiteSpace(f)))
                {
                    npc.Fallback.Clear();
                    npc.Fallback.Add("Check posted concourse notices; manifest desk is logging traffic.");
                    seeded++;
                    dirty = true;
                }
                if (!npc.DoesNotKnow.Exists(d => !string.IsNullOrWhiteSpace(d)))
                {
                    npc.DoesNotKnow.Clear();
                    npc.DoesNotKnow.Add(CanonicalSafeGuardrail);
                    seeded++;
                    dirty = true;
                }

                if (HasSelfConflictingGuardrail(npc, lorePools))
                {
                    var surviving = new List<string>();
                    for (int d = 0; d < npc.DoesNotKnow.Count; d++)
                    {
                        if (string.IsNullOrWhiteSpace(npc.DoesNotKnow[d])) continue;
                        bool conflictsAny = false;
                        for (int k = 0; k < npc.Knows.Count; k++)
                        {
                            if (!string.IsNullOrWhiteSpace(npc.Knows[k]) && MatchesGuardrailContent(ContentTokens(npc.Knows[k]), npc.DoesNotKnow[d]))
                            {
                                conflictsAny = true;
                                break;
                            }
                        }
                        if (!conflictsAny) surviving.Add(npc.DoesNotKnow[d]);
                    }
                    if (surviving.Count == 0) surviving.Add(CanonicalSafeGuardrail);
                    npc.DoesNotKnow.Clear();
                    npc.DoesNotKnow.AddRange(surviving);
                    conflicts++;
                    dirty = true;
                }

                var synced = SyncRecommendedCommands(npc);
                if (synced.Count > 8) synced.RemoveRange(8, synced.Count - 8);
                if (synced.Count > npc.CommandRefs.Count)
                {
                    syncedCmds += synced.Count - npc.CommandRefs.Count;
                    npc.CommandRefs.Clear();
                    npc.CommandRefs.AddRange(synced);
                    dirty = true;
                }

                if (dirty)
                    workingDoc = TacSimContentStudioModel.ApplyNpcModelToDoc(workingDoc, npc);
            }

            int totalActions = scrubbed + conflicts + seeded + syncedCmds;
            bool changed = totalActions > 0;
            var after = changed ? RunCastPackDialogueQa(workingDoc) : before;

            return new StudioCastPackDialogueAutoGroundResult
            {
                Doc = workingDoc,
                Changed = changed,
                ScrubbedBannedTermsCount = scrubbed,
                ResolvedGuardrailConflictsCount = conflicts,
                SeededGroundingFieldsCount = seeded,
                SyncedCommandsCount = syncedCmds,
                TotalActions = totalActions,
                BeforeReport = before,
                AfterReport = after,
                Summary = changed
                    ? $"Auto-grounded cast dialogue ({totalActions} action(s): Grade {before.Grade} {before.QaScore}% -> Grade {after.Grade} {after.QaScore}%)."
                    : "Cast dialogue profiles already pass all grounding and 2350 theme checks.",
            };
        }
    }

    public sealed class StudioCastDialogueFinding
    {
        public string Severity = "error";
        public string Code = string.Empty;
        public string EntryId = string.Empty;
        public bool AutoFixable;
        public string Message = string.Empty;
    }

    public sealed class StudioCastNpcDialogueQaRow
    {
        public string EntryId = string.Empty;
        public string Name = string.Empty;
        public string Tier = "minor";
        public int EstimatedTokens;
        public int TierTokenCap = 600;
        public int GroundingScorePct = 100;
        public int PassedCases;
        public int TotalCases;
        public readonly List<string> BannedTermHits = new List<string>();
        public bool SelfConflictingGuardrail;
        public int MissingCommandsCount;
        public bool Clean = true;
    }

    public sealed class StudioCastPackDialogueQaReport
    {
        public int NpcCount;
        public int CleanNpcCount;
        public int AverageGroundingPct = 100;
        public int BannedTermHitCount;
        public int SelfConflictCount;
        public int ErrorCount;
        public int WarningCount;
        public int AutoFixableCount;
        public int QaScore = 100;
        public string Grade = "A";
        public bool ReadyForRelease = true;
        public readonly List<StudioCastNpcDialogueQaRow> Rows = new List<StudioCastNpcDialogueQaRow>();
        public readonly List<StudioCastDialogueFinding> Findings = new List<StudioCastDialogueFinding>();
        public string Summary = string.Empty;
    }

    public sealed class StudioCastPackDialogueAutoGroundResult
    {
        public JsonNode Doc;
        public bool Changed;
        public int ScrubbedBannedTermsCount;
        public int ResolvedGuardrailConflictsCount;
        public int SeededGroundingFieldsCount;
        public int SyncedCommandsCount;
        public int TotalActions;
        public StudioCastPackDialogueQaReport BeforeReport;
        public StudioCastPackDialogueQaReport AfterReport;
        public string Summary = string.Empty;
    }
}
