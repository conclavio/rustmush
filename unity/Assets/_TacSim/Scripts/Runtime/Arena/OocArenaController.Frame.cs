using System;
using System.Collections.Generic;
using TacSim.Core;
using TacSim.Net;
using TacSim.World;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;

namespace TacSim.Arena
{
    /// <summary>What the frame of the cockpit says, read into <see cref="ArenaCockpitState"/>.</summary>
    public sealed partial class OocArenaController
    {
        public IReadOnlyList<string> TryGetContactScanSections(ArenaContactState contact)
        {
            if (contact == null || State == null || contact.ConditionTable < 0 || contact.ConditionTable >= State.ScanTables.Count)
                return null;
            return State.ScanTables[contact.ConditionTable];
        }

        private bool _hasPrevArmorSnapshot;
        private ulong _prevArmorMatchId;
        private int _prevArmorFront = 100;
        private int _prevArmorLeft = 100;
        private int _prevArmorRight = 100;
        private int _prevArmorRear = 100;
        private int _prevInternals = 100;
        private string _lastNotifiedDetachmentOrderKey = string.Empty;
        private long _lastFrameAnchorMs;
        private long? _placeTMs;
        private const float LeadMarginM = 20f;
        private float _lateLeadM;
        private long? _toldSecondsLeft;

        /// <summary>The ground as the server told it, or null. What the view draws until then is not in it.</summary>
        internal TacSimFightMapData GroundTold { get; private set; }
        private readonly TacSimFightMapAsks _mapAsks = new TacSimFightMapAsks();
        /// <summary>The number of the open field where the machine stands, out in the world, or null in a simulator. And the name of its site.</summary>
        internal int? OpenField { get; private set; }
        internal string OpenFieldSite { get; private set; } = string.Empty;
        /// <summary>The whole frame of the cockpit, for the screen of a fight.</summary>
        internal event Action<JsonNode> OnFightFrame;
        internal event Action OnGroundTold;

        /// <summary>With each frame and in each picture: the ground is asked for until it is there, and again when the machine nears the edge of a window.</summary>
        private void AskForGround()
        {
            if (!IsArenaActive || State.MatchId == 0) return;
            var cell = TerrainGrid == null ? ((int, int)?)null : (Mathf.FloorToInt(State.Xm / TacSimFightMapData.MetersOfCell), Mathf.FloorToInt(State.Zm / TacSimFightMapData.MetersOfCell));
            if (!_mapAsks.IsDue((long)State.MatchId, cell, GroundTold, Time.unscaledTime)) return;
            CachedMapMatchId = State.MatchId;
            OnRequestArenaMapSubscribe?.Invoke();
        }

        public void ApplyLiveArenaMap(JsonNode mapData)
        {
            if (mapData == null || !mapData.IsObject) return;
            bool allowSpectatorMap = IsReplayModeActive || IsLiveObserverActive;
            if (!mapData.Bool("seated", true) && !allowSpectatorMap) return;
            var decoded = TacSimTerrainDecoder.DecodeArenaMapFrame(mapData);
            if (decoded == null) return;
            bool isNews = GroundTold?.Match != mapData.Long("match");
            CachedMapMatchId = (ulong)Math.Max(0L, mapData.Long("match", 0));
            GroundTold = TacSimFightMapData.Read(mapData);
            BuildArenaTerrain(Catalog, decoded);
            if (IsArenaActive)
            {
                EnsurePlayerRigSpawned(State.UnitType, State.Callsign, State.Party);
            }
            else if (IsSpectatorTheaterActive && ActiveReplayDoc != null)
            {
                SyncReplay3DRigs(immediate: true);
            }
            OnGroundTold?.Invoke();
            // Each window of a large ground is another answer. The player is told of the first one.
            if (!isNews) return;
            string safeDisplay = MushProtocol.EscapeUnityRichText(decoded.DisplayName);
            OnArenaCombatLog?.Invoke($"The ground of <b>{safeDisplay}</b> is loaded: {decoded.Width} by {decoded.Height}, {decoded.KeySpots.Count} key spots.");
        }

        public void ApplyLiveCockpitFrame(JsonNode d)
        {
            if (d == null || !d.IsObject) return;
            if (!IsLiveCockpitFrameSeated(d))
            {
                if (IsArenaActive)
                    ExitArena();
                return;
            }

            if (IsReplayModeActive || IsLiveObserverActive)
            {
                IsReplayModeActive = false;
                IsLiveObserverActive = false;
                ReplayPlaying = false;
                ActiveReplayDoc = null;
                ActiveObserverPicture = null;
                LatestReplayFrame = null;
                ClearReplayRigs();
                OnReplayStateChanged?.Invoke();
            }

            IsArenaActive = true;

            ulong prevMatchId = State.MatchId;
            ulong matchId = (ulong)Math.Max(0L, d.Long("match", 0));
            if (matchId != 0 && prevMatchId != 0 && matchId != prevMatchId)
            {
                State.ArenaClockMs = 0L;
                State.RecentNotices.Clear();
            }
            State.MatchId = matchId;
            State.ScoreText = d["score"].IsObject ? TacSim.Net.MushProtocol.EscapeUnityRichText(d["score"].Str("text", string.Empty)) : string.Empty;
            State.ScoreKills = d["score"].IsObject ? Math.Max(0, d["score"].Int("kills", 0)) : 0;
            if (TerrainGrid == null)
            {
                BuildArenaTerrain(Catalog, TacSimTerrainDecoder.LoadStaticArena("proving_ground"));
            }
            AskForGround();
            OpenField = d["campaign"].IsObject ? Math.Max(0, d["campaign"].Int("field", 0)) : (int?)null;
            OpenFieldSite = OpenField == null ? string.Empty : MushProtocol.EscapeUnityRichText(d["campaign"].Str("site", string.Empty));

            string prevUnitType = State.UnitType;
            string prevParty = State.Party;

            State.Callsign = d.Str("callsign", State.Callsign);
            State.Party = d.Str("party", State.Party);
            State.UnitType = d.Str("unit_type", State.UnitType);
            State.Mode = d.Str("mode", State.Mode);
            State.Power = d.Str("power", "online");
            State.IsWreck = d.Bool("wreck", false);
            State.Immobile = d.Bool("immobile", false);
            // Review B-11: The server never sends a top-level `armed` boolean; unarmed hulls have
            // their `weapons` array omitted (`crates/tacsim/src/match_/cockpit/frames.rs:712-714`).
            State.Armed = d["weapons"].Kind == JsonKind.Array;
            State.MovementBlocked = d.Bool("blocked", false);
            if (d["odds_floor_permille"].Kind == JsonKind.Int || d["odds_floor_permille"].Kind == JsonKind.Float)
                State.OddsFloorPercent = Mathf.Clamp((d.Int("odds_floor_permille", 0) + 9) / 10, 0, 100);
            if (d["sight_m"].Kind == JsonKind.Int || d["sight_m"].Kind == JsonKind.Float)
                State.SightMeters = Mathf.Clamp(d.Float("sight_m", 120f), 20f, 1200f);
            if (d["sensor_height_cm"].Kind == JsonKind.Int || d["sensor_height_cm"].Kind == JsonKind.Float)
                State.SensorHeightM = Mathf.Clamp(d.Float("sensor_height_cm", 250f) * 0.01f, 1.2f, 8.0f);
            string rawScope = d.Str("scope", string.Empty);
            if (!string.IsNullOrEmpty(rawScope)) State.Scope = rawScope;
            string rawTempo = d.Str("tempo", string.Empty);
            if (!string.IsNullOrEmpty(rawTempo)) State.Tempo = rawTempo;
            string rawPosture = d.Str("posture", string.Empty);
            if (!string.IsNullOrEmpty(rawPosture)) State.Posture = rawPosture;

            var rcvrNode = d["receiver"];
            if (rcvrNode != null && rcvrNode.IsObject)
            {
                State.HasReceiver = true;
                State.ReceiverBudget = rcvrNode.Int("budget", 0);
                State.ReceiverBudgetMax = Mathf.Max(0, rcvrNode.Int("budget_max", 0));
                State.ReceiverReachPercent = Mathf.Clamp(rcvrNode.Int("reach_percent", 100), 0, 100);
            }
            else
            {
                State.HasReceiver = false;
                State.ReceiverReachPercent = 100;
            }

            var mindNode = d["mind"];
            if (mindNode != null && mindNode.IsObject)
            {
                var ms = new ArenaMindState
                {
                    Name = mindNode["name"].IsNull ? string.Empty : mindNode.Str("name", string.Empty),
                    ActiveIndex = Mathf.Max(0, mindNode.Int("active", 0)),
                    ClassWord = mindNode.Str("class", string.Empty),
                    CoreWord = mindNode.Str("core", string.Empty),
                    NextSwitchMs = (mindNode["next_switch_ms"].Kind == JsonKind.Int || mindNode["next_switch_ms"].Kind == JsonKind.Float)
                        ? mindNode.Long("next_switch_ms", 0)
                        : (long?)null,
                    IsOff = mindNode.Bool("off", false)
                };
                var cardObj = mindNode["card"];
                if (cardObj != null && cardObj.IsObject)
                    ms.CardSchema = cardObj.Str("schema", string.Empty);
                var srArr = mindNode["sealed_rules"].AsArray();
                if (srArr != null)
                {
                    int srCap = Math.Min(srArr.Count, 12);
                    for (int sIdx = 0; sIdx < srCap; sIdx++)
                    {
                        string sr = srArr[sIdx].AsString(string.Empty);
                        if (!string.IsNullOrEmpty(sr)) ms.SealedRules.Add(sr);
                    }
                }
                var profArr = mindNode["profiles"].AsArray();
                if (profArr != null)
                {
                    int pCap = Math.Min(profArr.Count, 12);
                    for (int p = 0; p < pCap; p++)
                    {
                        string pn = profArr[p].AsString(string.Empty);
                        if (!string.IsNullOrEmpty(pn)) ms.Profiles.Add(pn);
                    }
                }
                var chArr = mindNode["channels"].AsArray();
                if (chArr != null)
                {
                    int chCap = Math.Min(chArr.Count, 6);
                    for (int ch = 0; ch < chCap; ch++)
                    {
                        string cn = chArr[ch].AsString(string.Empty);
                        if (!string.IsNullOrEmpty(cn)) ms.Channels.Add(cn);
                    }
                }
                State.Mind = ms;
            }
            else if (d.ContainsKey("mind"))
            {
                State.Mind = null;
            }

            var ordNode = d["order"];
            if (ordNode != null && ordNode.IsObject)
            {
                var stOrd = new ArenaStandingOrderState
                {
                    Squad = ordNode.Str("squad", string.Empty),
                    Objective = ordNode.Str("objective", string.Empty),
                    Target = ordNode["target"].IsNull ? string.Empty : ordNode.Str("target", string.Empty),
                    HoldFire = ordNode.Bool("hold_fire", false),
                    ExpiresInMs = Math.Max(0L, ordNode.Long("expires_in_ms", 0))
                };
                var toArr = ordNode["to"].AsArray();
                if (toArr != null && toArr.Count >= 2)
                {
                    stOrd.HasToCell = true;
                    stOrd.ToCellX = toArr[0].AsInt(0);
                    stOrd.ToCellY = toArr[1].AsInt(0);
                }
                State.StandingOrder = stOrd;
            }
            else if (d.ContainsKey("order"))
            {
                State.StandingOrder = null;
            }

            var catchupNode = d["catchup"];
            if (catchupNode != null && catchupNode.IsObject)
            {
                long awayS = Math.Max(0L, catchupNode.Long("away_s", 0));
                var newArr = catchupNode["contacts_new"].AsArray();
                int newC = newArr != null ? newArr.Count : Math.Max(0, catchupNode.Int("contacts_new", 0));
                var lostArr = catchupNode["contacts_lost"].AsArray();
                int lostC = lostArr != null ? lostArr.Count : Math.Max(0, catchupNode.Int("contacts_lost", 0));
                var secsChanged = catchupNode["sections"].AsArray();
                int secCount = secsChanged != null ? secsChanged.Count : 0;
                int rdsSpent = 0;
                var rdsArr = catchupNode["rounds_spent"].AsArray();
                if (rdsArr != null)
                {
                    for (int ri = 0; ri < rdsArr.Count; ri++)
                    {
                        var rItem = rdsArr[ri];
                        if (rItem != null && rItem.IsObject)
                            rdsSpent += Math.Max(0, rItem.Int("rounds", 0));
                    }
                }
                State.HasReceivedCatchup = true;
                State.LastCatchupAwaySec = awayS;
                string rdsPart = rdsSpent > 0 ? $", {rdsSpent} rds spent" : string.Empty;
                State.LastCatchupSummary = $"RECLAIMED AFTER {awayS}s AWAY (+{newC}/-{lostC} CONTACTS, {secCount} SEC{rdsPart})";
            }

            State.Rules.Clear();
            var rulesArr = d["rules"].AsArray();
            if (rulesArr != null)
            {
                int rCap = Math.Min(rulesArr.Count, 12);
                for (int i = 0; i < rCap; i++)
                {
                    var r = rulesArr[i];
                    if (r == null || !r.IsObject) continue;
                    int slot = r.Int("slot", 0);
                    var ruleObj = r["rule"] != null && r["rule"].IsObject ? r["rule"] : r;
                    string action = ruleObj.Str("action", string.Empty);
                    if (string.Equals(action, "hold_fire", StringComparison.OrdinalIgnoreCase))
                        action = "hold";
                    if (slot > 0 && !string.IsNullOrEmpty(action))
                    {
                        // Only a fire rule has terms, and the server nests them.
                        var cond = ruleObj["condition"];
                        State.Rules.Add(new ArenaStandingRule
                        {
                            Slot = slot,
                            Action = action,
                            Weapon = cond.Str("weapon", string.Empty),
                            Target = cond["target"].Str("target", string.Empty),
                            MinPercent = cond.Int("min_permille", 0) / 10
                        });
                    }
                }
            }

            var objNode = d["objective"];
            if (objNode != null && objNode.IsObject)
            {
                var oc = objNode["cell"].AsArray();
                if (oc != null && oc.Count >= 2)
                {
                    State.HasDynamicObjective = true;
                    State.ObjectiveCellX = oc[0].AsInt(128);
                    State.ObjectiveCellY = oc[1].AsInt(128);
                    State.ObjectiveLetter = objNode.Str("letter", string.Empty);
                    State.ObjectiveRadiusCells = Mathf.Clamp(objNode.Int("radius_cells", 6), 1, 64);
                }
            }
            else if (d.ContainsKey("objective") && objNode != null && objNode.IsNull)
            {
                State.HasDynamicObjective = false;
            }

            // Live frames.rs:633 emits "ecm": "on" (radiating) | "off" (silent) | null (no pod); keep object fallback too.
            var ecmNode = d["ecm"];
            if (ecmNode.Kind == JsonKind.String)
            {
                State.HasEcm = true;
                State.EcmExplicitlyAbsent = false;
                State.EmconSilent = string.Equals(ecmNode.AsString(), "off", StringComparison.OrdinalIgnoreCase);
            }
            else if (ecmNode.IsObject)
            {
                State.HasEcm = true;
                State.EcmExplicitlyAbsent = false;
                State.EmconSilent = ecmNode.Bool("emcon", false);
            }
            else
            {
                State.HasEcm = false;
                State.EcmExplicitlyAbsent = d.ContainsKey("ecm") && ecmNode.IsNull;
                State.EmconSilent = false;
            }

            long? frameTMs = (d["t_ms"].Kind == JsonKind.Int || d["t_ms"].Kind == JsonKind.Float)
                ? d.Long("t_ms", 0)
                : (long?)null;
            long nowMs = CurrentHelmClockMs();
            // A read verb sends the held frame again: its place is as old as its t_ms, and the tank has driven on since.
            if (!frameTMs.HasValue || frameTMs != _placeTMs || matchId != prevMatchId)
            {
                State.Xm = d.Int("x_cm", (int)(State.Xm * 100f)) * 0.01f;
                State.Zm = d.Int("y_cm", (int)(State.Zm * 100f)) * 0.01f;
                // How far ahead the lateness of this frame leaves the drawn tank: the way that was drawn since the frame
                // before, less the way that the server drove between the two. A frame on time explains no lead.
                bool drivesOn = _lastFrameAnchorMs > 0L && matchId == prevMatchId && frameTMs.HasValue && _placeTMs.HasValue;
                float mPerMs = Mathf.Abs(State.SpeedKph) / 3600f;
                _lateLeadM = drivesOn
                    ? Mathf.Max(0f, Mathf.Max(_lateLeadM, mPerMs * Math.Min(nowMs - _lastFrameAnchorMs, Helm.ReckonCapMs))
                        - mPerMs * Math.Max(0L, frameTMs.Value - _placeTMs.Value))
                    : 0f;
                _lastFrameAnchorMs = nowMs;
            }
            _placeTMs = frameTMs;
            int headingMdeg = d["heading_mdeg"].Kind == JsonKind.Int || d["heading_mdeg"].Kind == JsonKind.Float
                ? d.Int("heading_mdeg", 90_000)
                : Mathf.RoundToInt(d.Float("heading_deg", 90f) * 1000f);
            State.HeadingDeg = ArenaPredictiveHelm.Wrap360Mdeg(headingMdeg) * 0.001f;
            State.SpeedKph = d.Float("speed_kph", d.Int("speed_cms", 0) * 0.036f);
            State.MaxSpeedKph = Mathf.Max(10f, d.Float("max_speed_kph", 54f));
            State.ReverseSpeedKph = Mathf.Max(5f, d.Float("reverse_kph", 20f));

            if (frameTMs.HasValue && frameTMs.Value >= 0L)
                State.ArenaClockMs = frameTMs.Value;
            State.TimeLeftMs = d["time_left_ms"].IsNumber ? d.Long("time_left_ms", 0) : (long?)null;
            State.TimeLeftReadAtMs = nowMs;
            int? turnRateMdegS = (d["turn_rate_mdeg_s"].Kind == JsonKind.Int || d["turn_rate_mdeg_s"].Kind == JsonKind.Float)
                ? d.Int("turn_rate_mdeg_s", 0)
                : (int?)null;
            bool canTurn = !State.IsWreck && !State.Immobile &&
                           !string.Equals(State.Power, "off", StringComparison.OrdinalIgnoreCase) &&
                           !string.Equals(State.Power, "offline", StringComparison.OrdinalIgnoreCase) &&
                           !string.Equals(State.Power, "starting", StringComparison.OrdinalIgnoreCase);
            Helm.Observe(new ArenaHelmFrame
            {
                TMs = frameTMs,
                HeadingMdeg = headingMdeg,
                Tempo = d.Str("tempo", string.Empty),
                TurnRateMdegS = turnRateMdegS,
                CanTurn = canTurn
            }, nowMs);

            Throttle.Observe(new ArenaThrottleFrame
            {
                SpeedKph = Mathf.RoundToInt(State.SpeedKph),
                MaxKph = (d["max_speed_kph"].Kind == JsonKind.Int || d["max_speed_kph"].Kind == JsonKind.Float)
                    ? Mathf.RoundToInt(State.MaxSpeedKph)
                    : (int?)null,
                ReverseKph = (d["reverse_kph"].Kind == JsonKind.Int || d["reverse_kph"].Kind == JsonKind.Float)
                    ? Mathf.RoundToInt(State.ReverseSpeedKph)
                    : (int?)null,
                Stuck = State.IsWreck || State.Immobile
            });

            var heatObj = d["heat"];
            if (heatObj.IsObject)
            {
                State.Heat = heatObj.Int("heat", 0);
                State.HeatMax = Mathf.Max(1, heatObj.Int("max", 1000));
                State.Overheated = heatObj.Bool("overheated", false);
            }
            else if (d.ContainsKey("heat"))
            {
                // This machine has no heat. An older figure is not of it.
                (State.Heat, State.HeatMax, State.Overheated) = (0, 1000, false);
            }

            ParseSectionsIntoState(d["sections"].AsArray());

            State.LockedDesignator = d.Str("lock_designator", string.Empty);
            State.LockId = d.Str("lock", string.Empty);
            State.LockRangeM = d.Float("lock_range_m", 0f);
            State.LockHitPercent = d.Int("lock_percent", 0);
            State.WeaponsFree = d.Bool("weapons_free", true);

            State.Weapons.Clear();
            State.WeaponsReadAtMs = CurrentHelmClockMs();
            var wArr = d["weapons"].AsArray();
            if (wArr != null)
            {
                int wCap = Math.Min(wArr.Count, 16);
                for (int i = 0; i < wCap; i++)
                {
                    var w = wArr[i];
                    var armedObj = w["armed"];
                    bool hasArmed = armedObj.IsObject;
                    var rbObj = w["range_band"];
                    bool hasRb = rbObj != null && rbObj.IsObject;
                    var bandsArr = w["bands_cm"].AsArray();
                    float maxRangeM = hasRb ? rbObj.Int("max_range_cm", 0) * 0.01f : 0f;
                    if (maxRangeM <= 0.1f && bandsArr != null && bandsArr.Count > 0)
                        maxRangeM = bandsArr[bandsArr.Count - 1].AsInt(0) * 0.01f;
                    string armedAspects = string.Empty;
                    int armedMinRangeM = -1;
                    int armedMaxRangeM = -1;
                    if (hasArmed)
                    {
                        var aspArr = armedObj["aspects"].AsArray();
                        if (aspArr != null && aspArr.Count > 0 && aspArr.Count < 4)
                        {
                            var aspParts = new List<string>(aspArr.Count);
                            for (int ai = 0; ai < aspArr.Count; ai++)
                            {
                                string a = (aspArr[ai].AsString() ?? string.Empty).Trim().ToLowerInvariant();
                                if (!string.IsNullOrEmpty(a)) aspParts.Add(a);
                            }
                            if (aspParts.Count > 0 && aspParts.Count < 4)
                                armedAspects = string.Join("/", aspParts);
                        }
                        if (!armedObj["min_range_m"].IsNull)
                            armedMinRangeM = armedObj.Int("min_range_m", -1);
                        if (!armedObj["max_range_m"].IsNull)
                            armedMaxRangeM = armedObj.Int("max_range_m", -1);
                    }
                    var slot = new ArenaWeaponSlotState
                    {
                        Id = w.Str("id", $"wpn_{i + 1}"),
                        Ready = w.Bool("ready", true),
                        ReadyInMs = w.Int("ready_in_ms", 0),
                        Rounds = w.Int("rounds", 0),
                        RoundsMax = w.Int("rounds_max", 0),
                        HitPercent = w.Int("percent", State.LockHitPercent),
                        HeatPerShot = w.Int("heat_per_shot", 0),
                        ArmedSlot = hasArmed ? armedObj.Int("slot", 1) : 0,
                        ArmedMinPercent = hasArmed ? armedObj.Int("percent", 0) : 0,
                        ArmedKeeps = hasArmed ? armedObj.Int("keeps", 0) : 0,
                        ArmedTarget = hasArmed ? armedObj.Str("target", string.Empty) : string.Empty,
                        ArmedAspects = armedAspects,
                        ArmedMinRangeM = armedMinRangeM,
                        ArmedMaxRangeM = armedMaxRangeM,
                        RangeBandIndex = hasRb ? rbObj.Int("index", 0) : 0,
                        RangeBandTotal = hasRb ? rbObj.Int("of", 0) : 0,
                        MaxRangeM = maxRangeM,
                        DispersionMrad = hasRb ? rbObj.Int("dispersion_mrad", 0) : 0
                    };
                    if (bandsArr != null)
                    {
                        int bCap = Math.Min(bandsArr.Count, 8);
                        for (int bi = 0; bi < bCap; bi++)
                        {
                            int edgeCm = bandsArr[bi].AsInt(0);
                            if (edgeCm > 0) slot.BandsCm.Add(edgeCm);
                        }
                    }
                    State.Weapons.Add(slot);
                }
            }

            State.ScanTables.Clear();
            var stArr = d["scan_tables"].AsArray();
            if (stArr != null)
            {
                int tCap = Math.Min(stArr.Count, 16);
                for (int t = 0; t < tCap; t++)
                {
                    var rowArr = stArr[t].AsArray();
                    var table = new List<string>(8);
                    if (rowArr != null)
                    {
                        int sCap = Math.Min(rowArr.Count, 24);
                        for (int sIdx = 0; sIdx < sCap; sIdx++)
                        {
                            string secName = rowArr[sIdx].AsString(string.Empty);
                            if (!string.IsNullOrEmpty(secName))
                                table.Add(secName);
                        }
                    }
                    State.ScanTables.Add(table);
                }
            }

            var motorNode = d["motor"];
            if (motorNode != null && motorNode.IsObject)
            {
                var goalNode = motorNode["goal"];
                State.HasMotorGoalCell = false;
                State.MotorGoalCellX = 0;
                State.MotorGoalCellY = 0;
                if (goalNode != null && goalNode.IsArray && goalNode.Count >= 2)
                {
                    int gx = goalNode[0].AsInt(-1);
                    int gy = goalNode[1].AsInt(-1);
                    if (gx >= 0 && gy >= 0)
                    {
                        State.MotorGoal = $"{gx},{gy}";
                        State.HasMotorGoalCell = true;
                        State.MotorGoalCellX = gx;
                        State.MotorGoalCellY = gy;
                    }
                    else
                    {
                        State.MotorGoal = string.Empty;
                    }
                }
                else
                {
                    State.MotorGoal = motorNode.Str("goal", string.Empty);
                    if (!string.IsNullOrEmpty(State.MotorGoal))
                    {
                        var parts = State.MotorGoal.Split(',');
                        if (parts.Length == 2
                            && int.TryParse(parts[0].Trim(), out int sx)
                            && int.TryParse(parts[1].Trim(), out int sy)
                            && sx >= 0 && sy >= 0)
                        {
                            State.HasMotorGoalCell = true;
                            State.MotorGoalCellX = sx;
                            State.MotorGoalCellY = sy;
                        }
                    }
                }
                State.MotorOutcome = motorNode["outcome"].IsNull ? string.Empty : motorNode.Str("outcome", string.Empty);
                if (!string.IsNullOrEmpty(State.MotorOutcome))
                    State.HasDriveWaypoint = false;
            }
            else
            {
                if (!string.IsNullOrEmpty(State.MotorGoal))
                    State.HasDriveWaypoint = false;
                State.MotorGoal = string.Empty;
                State.HasMotorGoalCell = false;
                State.MotorGoalCellX = 0;
                State.MotorGoalCellY = 0;
                State.MotorOutcome = string.Empty;
            }

            State.Contacts.Clear();
            var activeDesignators = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var cArr = d["contacts"].AsArray();
            int redVisibleAlive = State.IsWreck || State.Party != "R" ? 0 : 1;
            int blueVisibleAlive = State.IsWreck || State.Party != "B" ? 0 : 1;

            if (cArr != null)
            {
                const int MaxArenaContacts = 64;
                int cCap = Math.Min(cArr.Count, MaxArenaContacts);
                for (int i = 0; i < cCap; i++)
                {
                    var c = cArr[i];
                    // Nobody can place it: it is on the list, and on no map and not in the view.
                    var cellArr = c["cell"].AsArray();
                    bool isPlaced = cellArr != null && cellArr.Count >= 2;

                    string rawDesig = c.Str("designator", $"C{i + 1}");
                    string desig = MushProtocol.TryValidateSafeCommandToken(rawDesig, out string safeDesig) ? safeDesig : $"C{i + 1}";
                    if (isPlaced) activeDesignators.Add(desig);
                    float bearingDeg = c.Float("bearing_deg", 0f);
                    var cs = new ArenaContactState
                    {
                        Designator = desig,
                        ClassLabel = c.Str("class", "tank"),
                        UnitType = c.Str("unit_type", c.Str("class", "line_tank")),
                        // The server sends null for both until the scope has classified and read the contact.
                        Party = c.Str("party", c.Bool("friendly", false) ? State.Party : "?"),
                        Relation = c.Str("relation", c.Bool("friendly", false) ? "friendly" : "hostile"),
                        Friendly = c.Bool("friendly", false),
                        CellX = isPlaced ? cellArr[0].AsInt(128) : -1,
                        CellY = isPlaced ? cellArr[1].AsInt(128) : -1,
                        RangeM = c.Float("range_m", 0f),
                        BearingDeg = bearingDeg,
                        FacingDeg = ParseFacingWordOrDeg(c["facing"], bearingDeg),
                        Aspect = c.Str("aspect", "front"),
                        Band = c.Str("band", string.Empty),
                        Moving = c.Bool("moving", false),
                        AgeMs = Mathf.Max(0, c.ContainsKey("age_ms") ? c.Int("age_ms", 0) : c.Int("age_s", 0) * 1000),
                        HealthWord = c.Str("health", c.Bool("reads_dead", false) ? "wreck" : "unknown"),
                        IsWreck = c.Bool("reads_dead", false) || c.Str("health") == "wreck",
                        HitOddsPct = ParseContactHitOddsPct(c["odds"])
                    };
                    var condNode = c["condition"];
                    if (condNode != null && condNode.IsObject)
                    {
                        cs.ConditionTable = condNode.Int("table", -1);
                        cs.ConditionBands = condNode.Str("bands", string.Empty);
                        cs.ConditionAgeMs = Mathf.Max(0, condNode.Int("age_ms", 0));
                    }
                    var fatalArr = c["fatal"].AsArray();
                    if (fatalArr != null)
                    {
                        int fCap = Math.Min(fatalArr.Count, 8);
                        for (int f = 0; f < fCap; f++)
                        {
                            string fs = fatalArr[f].AsString(string.Empty);
                            if (!string.IsNullOrEmpty(fs))
                                cs.FatalSections.Add(fs);
                        }
                    }
                    if (!cs.IsWreck)
                    {
                        if (cs.Party == "R") redVisibleAlive++;
                        else if (cs.Party == "B") blueVisibleAlive++;
                    }
                    State.Contacts.Add(cs);
                    if (isPlaced) SyncLiveContact3DRig(cs);
                }
            }
            State.RedAliveCount = redVisibleAlive;
            State.BlueAliveCount = blueVisibleAlive;

            var stale = new List<string>();
            foreach (var kv in _contactRigs)
            {
                if (!activeDesignators.Contains(kv.Key))
                {
                    if (kv.Value?.Root != null)
                    {
                        if (Application.isPlaying) Destroy(kv.Value.Root);
                        else DestroyImmediate(kv.Value.Root);
                    }
                    stale.Add(kv.Key);
                }
            }
            for (int i = 0; i < stale.Count; i++) _contactRigs.Remove(stale[i]);

            if (PlayerRig == null || prevUnitType != State.UnitType || prevParty != State.Party)
                EnsurePlayerRigSpawned(State.UnitType, State.Callsign, State.Party);

            // A frame does not move a tank that drives: the next step of the client's own movement does.
            UpdateOwnPlayerRigPose(IsDriving ? 0f : 0.1f);
            DetectAndEmitPlayerArmorDamage();

            // Strict server-projected detachment roster & orders (`crates/tacsim/src/detachment/live.rs`)
            var detNode = d["detachment"];
            if (detNode != null && !detNode.IsNull)
            {
                if (ArenaDetachmentState.TryDecode(detNode, out var det))
                {
                    State.Detachment = det;
                    State.DetachmentProjectionInvalid = false;
                    if (det.MyOrder != null && string.IsNullOrEmpty(det.MyOrder.Response))
                    {
                        string ordKey = $"{det.Id}:{det.Revision}:{det.MyOrder.Sequence}";
                        if (!string.Equals(ordKey, _lastNotifiedDetachmentOrderKey, StringComparison.Ordinal))
                        {
                            _lastNotifiedDetachmentOrderKey = ordKey;
                            OnNewDetachmentOrderReceived?.Invoke(det.MyOrder);
                        }
                    }
                    else if (det.MyOrder == null)
                    {
                        _lastNotifiedDetachmentOrderKey = string.Empty;
                    }
                }
                else
                {
                    State.Detachment = null;
                    State.DetachmentProjectionInvalid = true;
                }
            }
            else
            {
                State.Detachment = null;
                State.DetachmentProjectionInvalid = false;
                _lastNotifiedDetachmentOrderKey = string.Empty;
            }

            // Wave 197: Onboard Ship Engineering Simulator drill & transit telemetry
            var shipSimNode = d["ship_sim"];
            if (shipSimNode != null && shipSimNode.IsObject)
            {
                State.IsShipSimPod = true;
                State.ShipSimRigName = shipSimNode.Str("rig_name", string.Empty);
                State.ShipSimHullName = shipSimNode.Str("hull_name", string.Empty);
                State.ActiveDrillId = shipSimNode["active_drill"].IsNull ? string.Empty : shipSimNode.Str("active_drill", string.Empty);
                State.ActiveDrillTitle = shipSimNode["drill_title"].IsNull ? string.Empty : shipSimNode.Str("drill_title", string.Empty);
                State.DrillTargetSeconds = shipSimNode["target_s"].IsNull ? 0 : shipSimNode.Int("target_s", 0);
                State.DrillMyBestScore = shipSimNode["my_best_score"].IsNull ? 0 : shipSimNode.Int("my_best_score", 0);
                State.DrillMyBestRank = shipSimNode["my_best_rank"].IsNull ? 0 : shipSimNode.Int("my_best_rank", 0);
                State.DrillMyBestMedal = shipSimNode["my_best_medal"].IsNull ? string.Empty : shipSimNode.Str("my_best_medal", string.Empty);
                State.DrillLeaderPilot = shipSimNode["leader_pilot"].IsNull ? string.Empty : shipSimNode.Str("leader_pilot", string.Empty);
                State.DrillLeaderScore = shipSimNode["leader_score"].IsNull ? 0 : shipSimNode.Int("leader_score", 0);
                State.DrillLeaderElapsedSeconds = shipSimNode["leader_elapsed_s"].IsNull ? 0 : shipSimNode.Int("leader_elapsed_s", 0);
                State.DrillPaceTargetLabel = shipSimNode["pace_target_label"].IsNull ? string.Empty : shipSimNode.Str("pace_target_label", string.Empty);
                State.DrillPaceTargetScore = shipSimNode["pace_target_score"].IsNull ? 0 : shipSimNode.Int("pace_target_score", 0);
                State.DrillPaceTargetSeconds = shipSimNode["pace_target_s"].IsNull ? 0 : shipSimNode.Int("pace_target_s", 0);
                State.ShipSimRelayDelaySeconds = shipSimNode.Int("relay_delay_s", 0);
                State.ShipSimDocked = shipSimNode.Bool("docked", false);
                State.ShipSimVoyageDest = shipSimNode["voyage_dest"].IsNull ? string.Empty : shipSimNode.Str("voyage_dest", string.Empty);
                State.ShipSimVoyageEtaSeconds = shipSimNode["voyage_eta_s"].IsNull ? 0 : shipSimNode.Int("voyage_eta_s", 0);
                State.ShipSimVoyageProgressPct = shipSimNode["voyage_pct"].IsNull ? 0 : Mathf.Clamp(shipSimNode.Int("voyage_pct", 0), 0, 100);
                State.ShipSimVoyageSummary = shipSimNode["voyage_summary"].IsNull ? string.Empty : shipSimNode.Str("voyage_summary", string.Empty);
            }
            else
            {
                State.IsShipSimPod = false;
                State.ShipSimRigName = string.Empty;
                State.ShipSimHullName = string.Empty;
                State.ActiveDrillId = string.Empty;
                State.ActiveDrillTitle = string.Empty;
                State.DrillTargetSeconds = 0;
                State.DrillMyBestScore = 0;
                State.DrillMyBestRank = 0;
                State.DrillMyBestMedal = string.Empty;
                State.DrillLeaderPilot = string.Empty;
                State.DrillLeaderScore = 0;
                State.DrillLeaderElapsedSeconds = 0;
                State.DrillPaceTargetLabel = string.Empty;
                State.DrillPaceTargetScore = 0;
                State.DrillPaceTargetSeconds = 0;
                State.ShipSimRelayDelaySeconds = 0;
                State.ShipSimDocked = false;
                State.ShipSimVoyageDest = string.Empty;
                State.ShipSimVoyageEtaSeconds = 0;
                State.ShipSimVoyageProgressPct = 0;
                State.ShipSimVoyageSummary = string.Empty;
            }

            var notices = d["notices"].AsArray();
            if (notices != null)
            {
                int nCap = Math.Min(notices.Count, 32);
                var fresh = new List<ArenaCombatNotice>(nCap);
                for (int i = 0; i < nCap; i++)
                {
                    var n = notices[i];
                    string txt = n.Str("text", string.Empty);
                    string kind = n.Str("kind", string.Empty).ToLowerInvariant();
                    string desig = n["designator"].IsNull ? string.Empty : n.Str("designator", string.Empty);
                    string was = n["was"].IsNull ? string.Empty : n.Str("was", string.Empty);
                    string section = n["section"].IsNull ? string.Empty : n.Str("section", string.Empty);
                    string weapon = n["weapon"].IsNull ? string.Empty : n.Str("weapon", string.Empty);
                    string order = n["order"].IsNull ? string.Empty : n.Str("order", string.Empty);
                    string cause = n["cause"].IsNull ? string.Empty : n.Str("cause", string.Empty);
                    string refusal = n["refusal"].IsNull ? string.Empty : n.Str("refusal", string.Empty);
                    string aspect = n["aspect"].IsNull ? string.Empty : n.Str("aspect", string.Empty);

                    float detailRadiusM = 0f;
                    float detailSecs = 0f;
                    int detailFloorPct = 0;
                    var detObj = n["detail"];
                    if (detObj != null && detObj.IsObject)
                    {
                        detailRadiusM = detObj.Float("radius_m", 0f);
                        detailSecs = detObj.Float("secs", 0f);
                        int floorPm = detObj.Int("floor_permille", 0);
                        if (floorPm > 0) detailFloorPct = floorPm / 10;
                    }

                    var parsedNotice = new ArenaCombatNotice
                    {
                        Kind = kind,
                        Designator = desig,
                        Was = was,
                        Section = section,
                        Weapon = weapon,
                        Order = order,
                        Cause = cause,
                        Refusal = refusal,
                        Aspect = aspect,
                        Text = txt,
                        Spent = n.Bool("spent", false),
                        Friendly = n.Bool("friendly", false),
                        Slot = n.Int("slot", 0),
                        HitPercent = n.Int("percent", 0),
                        DetailRadiusM = detailRadiusM,
                        DetailSecs = detailSecs,
                        DetailFloorPercent = detailFloorPct
                    };

                    if (State.RecentNotices.Count >= 10)
                        State.RecentNotices.RemoveAt(0);
                    State.RecentNotices.Add(parsedNotice);
                    fresh.Add(parsedNotice);

                    if ((kind == "emcon_on" || kind == "emcon_off") && detailRadiusM > 1f)
                    {
                        State.EcmRadiusMeters = Mathf.Clamp(detailRadiusM, 20f, 500f);
                        SyncArenaTacticalVisuals();
                    }

                    if (kind == "drive_arrived" || kind == "drive_no_route")
                    {
                        State.HasDriveWaypoint = false;
                        SyncArenaTacticalVisuals();
                    }

                    if (kind == "hit" || kind == "miss" || kind == "kill" || kind == "slot_fired" ||
                        kind == "target_section_lost" || kind.Contains("fire") || kind.Contains("shot"))
                    {
                        bool isLaser = weapon.IndexOf("laser", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                       txt.IndexOf("laser", StringComparison.OrdinalIgnoreCase) >= 0;
                        string tgtDesig = !string.IsNullOrEmpty(desig) ? desig : State.LockedDesignator;
                        if (kind != "target_section_lost")
                        {
                            OnWeaponShotFired?.Invoke(isLaser);
                            TriggerPlayerMuzzleFlash(isLaser);
                        }
                        if (_contactRigs.TryGetValue(tgtDesig, out var tgtRig) && tgtRig?.Root != null)
                        {
                            Vector3 tgtPt = tgtRig.Root.transform.position + Vector3.up * 1.6f;
                            string secUp = (section ?? string.Empty).Replace("_", " ").Trim().ToUpperInvariant();
                            if (kind == "hit" || kind == "target_section_lost" || kind == "kill")
                                tgtRig.TriggerHitFlash(isCrit: kind == "target_section_lost" || kind == "kill");
                            if (kind == "kill")
                            {
                                SpawnImpactBurst(tgtPt, ArenaImpactKind.Kill);
                                SpawnWorldCombatPopup(tgtPt + Vector3.up * 4.8f, $"DESTROYED! {tgtDesig}", new Color(1.0f, 0.28f, 0.20f), 1.35f);
                            }
                            else if (kind == "target_section_lost")
                            {
                                SpawnImpactBurst(tgtPt, ArenaImpactKind.SectionCrit);
                                string critLbl = !string.IsNullOrEmpty(secUp) ? $"CRIT! {secUp}" : "CRIT!";
                                SpawnWorldCombatPopup(tgtPt + Vector3.up * 4.2f, critLbl, new Color(1.0f, 0.78f, 0.22f), 1.18f);
                            }
                            else if (kind == "hit")
                            {
                                SpawnImpactBurst(tgtPt, ArenaImpactKind.Hit);
                                string hitLbl = !string.IsNullOrEmpty(secUp) ? $"HIT! {secUp}" : "HIT!";
                                SpawnWorldCombatPopup(tgtPt + Vector3.up * 3.6f, hitLbl, new Color(0.50f, 1.0f, 0.72f), 1.0f);
                            }
                            else if (kind == "miss")
                            {
                                Vector3 missPt = tgtPt + tgtRig.Root.transform.right * 6.5f;
                                SpawnImpactBurst(missPt, ArenaImpactKind.Miss);
                                SpawnWorldCombatPopup(missPt + Vector3.up * 2.2f, "MISS", new Color(0.68f, 0.84f, 0.94f), 0.85f);
                            }
                            if (kind != "target_section_lost" && PlayerRig?.MuzzlePoint != null)
                            {
                                Vector3 tracerEnd = kind == "miss" ? (tgtPt + tgtRig.Root.transform.right * 6.5f) : tgtPt;
                                SpawnShotTracer(PlayerRig.MuzzlePoint.position, tracerEnd, isLaser);
                            }
                        }
                    }
                    else if ((kind == "struck" || kind == "struck_spent" || kind == "section_lost" || kind == "destroyed") &&
                             PlayerRig?.Root != null)
                    {
                        Vector3 ownPt = PlayerRig.Root.transform.position + Vector3.up * 1.8f;
                        string secUp = (section ?? string.Empty).Replace("_", " ").Trim().ToUpperInvariant();
                        if (kind == "destroyed")
                        {
                            SpawnImpactBurst(ownPt, ArenaImpactKind.Kill);
                            SpawnWorldCombatPopup(ownPt + Vector3.up * 4.8f, "HULL DESTROYED!", new Color(1.0f, 0.22f, 0.18f), 1.35f);
                        }
                        else if (kind == "section_lost")
                        {
                            SpawnImpactBurst(ownPt, ArenaImpactKind.SectionCrit);
                            SpawnWorldCombatPopup(ownPt + Vector3.up * 4.2f, !string.IsNullOrEmpty(secUp) ? $"LOST {secUp}!" : "SECTION LOST!", new Color(1.0f, 0.62f, 0.18f), 1.18f);
                        }
                        else
                        {
                            SpawnImpactBurst(ownPt, ArenaImpactKind.Hit);
                            SpawnWorldCombatPopup(ownPt + Vector3.up * 3.5f, !string.IsNullOrEmpty(secUp) ? $"{secUp} HIT" : "HULL HIT", new Color(1.0f, 0.56f, 0.24f), 1.0f);
                        }
                    }

                    OnArenaNoticeReceived?.Invoke(parsedNotice);
                }
                if (fresh.Count > 0) OnNoticesRead?.Invoke(fresh);
            }

            // Another lock, or a neutral one that has turned hostile: the question is about this one alone.
            if (NeutralLockKey() != _neutralAsked) ForgetNeutral();

            OnFightFrame?.Invoke(d);
            OnArenaStateUpdated?.Invoke();
        }

        private void DetectAndEmitPlayerArmorDamage()
        {
            if (State == null) return;
            if (!_hasPrevArmorSnapshot || _prevArmorMatchId != State.MatchId)
            {
                _prevArmorMatchId = State.MatchId;
                _prevArmorFront = State.ArmorFrontPct;
                _prevArmorLeft = State.ArmorLeftPct;
                _prevArmorRight = State.ArmorRightPct;
                _prevArmorRear = State.ArmorRearPct;
                _prevInternals = State.InternalsPct;
                _hasPrevArmorSnapshot = true;
                return;
            }

            int dFront = _prevArmorFront - State.ArmorFrontPct;
            int dLeft = _prevArmorLeft - State.ArmorLeftPct;
            int dRight = _prevArmorRight - State.ArmorRightPct;
            int dRear = _prevArmorRear - State.ArmorRearPct;
            int dInt = _prevInternals - State.InternalsPct;

            _prevArmorFront = State.ArmorFrontPct;
            _prevArmorLeft = State.ArmorLeftPct;
            _prevArmorRight = State.ArmorRightPct;
            _prevArmorRear = State.ArmorRearPct;
            _prevInternals = State.InternalsPct;

            string bestFacet = "INTERNALS";
            int bestDrop = dInt;
            if (dFront > 0 && dFront >= bestDrop) { bestFacet = "FRONT"; bestDrop = dFront; }
            if (dLeft > 0 && dLeft >= bestDrop) { bestFacet = "LEFT"; bestDrop = dLeft; }
            if (dRight > 0 && dRight >= bestDrop) { bestFacet = "RIGHT"; bestDrop = dRight; }
            if (dRear > 0 && dRear >= bestDrop) { bestFacet = "REAR"; bestDrop = dRear; }

            bool internalHit = dInt > 0;
            if (bestDrop > 0 || internalHit)
            {
                int reportDelta = bestDrop > 0 ? bestDrop : dInt;
                OnPlayerArmorDamaged?.Invoke(bestFacet, reportDelta, internalHit);
                PlayerRig?.TriggerHitFlash(internalHit);
                if (PlayerRig?.Root != null)
                {
                    Vector3 hullHit = PlayerRig.Root.transform.position + Vector3.up * 1.8f;
                    Vector3 origin = hullHit + Vector3.up * 4.5f;
                    SpawnedGroundVehicleRig shooterRig = null;
                    if (TryGetLockedContact(out var lockedShooter) && lockedShooter != null &&
                        !lockedShooter.IsWreck &&
                        !TacSimGroundCombatTactics.IsFriendlyContact(lockedShooter) &&
                        !TacSimGroundCombatTactics.IsNeutralContact(lockedShooter) &&
                        _contactRigs.TryGetValue(lockedShooter.Designator, out var lockedRig) &&
                        lockedRig?.Root != null)
                    {
                        shooterRig = lockedRig;
                    }
                    else if (State.Contacts != null)
                    {
                        float bestRange = float.PositiveInfinity;
                        for (int ci = 0; ci < State.Contacts.Count; ci++)
                        {
                            var ct = State.Contacts[ci];
                            if (ct == null || ct.IsWreck ||
                                TacSimGroundCombatTactics.IsFriendlyContact(ct) ||
                                TacSimGroundCombatTactics.IsNeutralContact(ct) ||
                                string.IsNullOrEmpty(ct.Designator))
                                continue;
                            if (_contactRigs.TryGetValue(ct.Designator, out var candRig) &&
                                candRig?.Root != null &&
                                ct.RangeM < bestRange)
                            {
                                bestRange = ct.RangeM;
                                shooterRig = candRig;
                            }
                        }
                    }
                    if (shooterRig != null)
                    {
                        origin = shooterRig.MuzzlePoint != null
                            ? shooterRig.MuzzlePoint.position
                            : shooterRig.Root.transform.position + Vector3.up * 1.8f;
                    }
                    SpawnShotTracer(origin, hullHit, isLaser: false);
                }
            }
        }

        private void ParseSectionsIntoState(List<JsonNode> sections)
        {
            State.Sections.Clear();
            if (sections == null || sections.Count == 0) return;
            int cap = Math.Min(sections.Count, 24);
            for (int i = 0; i < cap; i++)
            {
                var sec = sections[i];
                if (sec == null || !sec.IsObject) continue;
                string sid = sec.Str("id", string.Empty);
                int intCur = sec.Int("internals", 100);
                int intMax = Mathf.Max(1, sec.Int("internals_max", 100));
                if (sid == "hull" || i == 0)
                    State.InternalsPct = Mathf.RoundToInt(intCur * 100f / intMax);

                var secState = new ArenaSectionState
                {
                    Id = sid,
                    Condition = sec.Str("condition", "intact"),
                    Internals = intCur,
                    InternalsMax = intMax
                };

                var facets = sec["facets"].AsArray();
                if (facets != null)
                {
                    for (int f = 0; f < facets.Count && f < 8; f++)
                    {
                        var fc = facets[f];
                        if (fc == null || !fc.IsObject) continue;
                        string fid = fc.Str("id", string.Empty);
                        int armCur = fc.Int("armor", 100);
                        int armMax = Mathf.Max(1, fc.Int("armor_max", 100));
                        secState.Facets.Add(new ArenaFacetState
                        {
                            Id = fid,
                            Armor = armCur,
                            ArmorMax = armMax
                        });
                    }
                }
                State.Sections.Add(secState);
            }

            var pctByFacet = TacSimGroundCombatTactics.ArmorPctByFacet(State.Sections, out _, out _);
            if (pctByFacet.TryGetValue("front", out int front)) State.ArmorFrontPct = front;
            if (pctByFacet.TryGetValue("left", out int left)) State.ArmorLeftPct = left;
            if (pctByFacet.TryGetValue("right", out int right)) State.ArmorRightPct = right;
            if (pctByFacet.TryGetValue("rear", out int rear)) State.ArmorRearPct = rear;
        }

        public static int ParseContactHitOddsPct(JsonNode oddsNode)
        {
            if (oddsNode == null || oddsNode.IsNull) return 0;
            // Live frames.rs:363-377 emits an array [{ weapon, p_permille, percent }, ...] with default weapon first.
            if (oddsNode.IsArray)
            {
                var arr = oddsNode.AsArray();
                if (arr == null || arr.Count == 0) return 0;
                for (int i = 0; i < arr.Count; i++)
                {
                    var row = arr[i];
                    if (!row.IsObject) continue;
                    int pct = row.ContainsKey("percent") ? row.Int("percent", 0) : row.Int("p_permille", 0) / 10;
                    return Mathf.Clamp(pct, 0, 100);
                }
                return 0;
            }
            if (oddsNode.IsObject)
            {
                int pct = oddsNode.ContainsKey("percent") ? oddsNode.Int("percent", 0) : oddsNode.Int("p_permille", 0) / 10;
                return Mathf.Clamp(pct, 0, 100);
            }
            return 0;
        }

        public static float ParseFacingWordOrDeg(JsonNode node, float bearingFromViewerDeg = 0f)
        {
            if (node == null || node.IsNull) return 0f;
            if (node.Kind == JsonKind.Int || node.Kind == JsonKind.Float) return node.AsFloat(0f);
            string s = node.AsString("").Trim().ToLowerInvariant();
            // Live frames.rs:346 emits 8-way viewer-relative aspect words ("front".."front_left").
            // Vector from contact back toward viewer is (bearingFromViewerDeg + 180).
            switch (s)
            {
                case "front":       return (bearingFromViewerDeg + 180f) % 360f;
                case "front_right": return (bearingFromViewerDeg + 135f) % 360f;
                case "right":       return (bearingFromViewerDeg + 90f) % 360f;
                case "rear_right":  return (bearingFromViewerDeg + 45f) % 360f;
                case "rear":        return ((bearingFromViewerDeg % 360f) + 360f) % 360f;
                case "rear_left":   return (bearingFromViewerDeg + 315f) % 360f;
                case "left":        return (bearingFromViewerDeg + 270f) % 360f;
                case "front_left":  return (bearingFromViewerDeg + 225f) % 360f;
                // Legacy compass strings
                case "n":  return 0f;
                case "ne": return 45f;
                case "e":  return 90f;
                case "se": return 135f;
                case "s":  return 180f;
                case "sw": return 225f;
                case "w":  return 270f;
                case "nw": return 315f;
                default:   return 0f;
            }
        }
    }
}
