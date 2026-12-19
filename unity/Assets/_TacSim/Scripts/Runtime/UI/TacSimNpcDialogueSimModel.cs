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
                model.CrewTerms = new StudioCrewTerms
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
                model.CrewTerms.Duties.Clear();
                model.CrewTerms.Duties.Add("recovery");
                model.CrewTerms.Duties.Add("mining");
            }
            else if (string.Equals(preset.Role, "passenger", StringComparison.Ordinal))
            {
                model.PassengerTerms = new StudioPassengerTerms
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

            createdModel = model;
            return TacSimContentStudioModel.ApplyNpcModelToDoc(doc, model);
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
    }
}
