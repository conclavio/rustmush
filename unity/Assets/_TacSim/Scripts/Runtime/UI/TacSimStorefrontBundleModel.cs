using System;
using System.Collections.Generic;
using TacSim.Core;

namespace TacSim.UI
{
    /// <summary>One commodity line: the vendor sells it (an ask, with stock) or buys it (a bid), never both.</summary>
    public sealed class StorefrontGoodSpec
    {
        public string Good = "structural_alloys";
        /// <summary>0 on a line that only buys.</summary>
        public int AskPriceMajor = 720;
        public int StockQty = 240;
        public int BidPriceMajor;
        public int IntakeQty = 120;
        /// <summary>A line that buys: a bid and no ask.</summary>
        public bool BuysOnly => BidPriceMajor > 0 && AskPriceMajor <= 0;
    }

    public sealed class StorefrontBundleValidation
    {
        public bool Ok => Errors.Count == 0;
        public readonly List<string> Errors = new List<string>();
        public string StorefrontItemRef = string.Empty;
        public string SignatoryNpcRef = string.Empty;
        public string OrgId = string.Empty;
    }

    /// <summary>
    /// Pure C# parity 3-file Storefront Bundle Composer generating synchronized
    /// Station Manifold (`atlas/neighborhood.&lt;station&gt;.json`), Signatory Clerk NPC
    /// (`cast/&lt;station&gt;.json`), and Port Org + Vendor (`lane/ceres_phobos.json`).
    /// </summary>
    public static class TacSimStorefrontBundleModel
    {
        private static readonly string ZeroDigest = new string('0', 64);

        public static StorefrontBundleValidation Validate(
            string stationSlug,
            string roomId,
            string vendorSlug,
            string orgName,
            string clerkName,
            int capitalMajor,
            IReadOnlyList<StorefrontGoodSpec> goods)
        {
            string st = TacSimContentWizardModel.SanitizeSlug(stationSlug, "ceres_freeport");
            string vs = TacSimContentWizardModel.SanitizeSlug(vendorSlug, "belt_factor");
            var val = new StorefrontBundleValidation
            {
                StorefrontItemRef = $"neighborhood.{st}.item.{vs}_manifold",
                SignatoryNpcRef = $"neighborhood.{st}.npc.{vs}_clerk",
                OrgId = vs,
            };

            if (string.IsNullOrWhiteSpace(roomId))
                val.Errors.Add("Room entry id is required.");
            if (string.IsNullOrWhiteSpace(orgName))
                val.Errors.Add("Organization display name cannot be empty.");
            if (string.IsNullOrWhiteSpace(clerkName))
                val.Errors.Add("Signatory clerk name cannot be empty.");
            if (capitalMajor <= 0)
                val.Errors.Add("Organization starting capital must be positive.");
            if (goods == null || goods.Count == 0)
            {
                val.Errors.Add("At least one stocked commodity is required.");
            }
            else
            {
                var seenGoods = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < goods.Count; i++)
                {
                    var g = goods[i];
                    string goodId = (g.Good ?? string.Empty).Trim();
                    if (string.IsNullOrEmpty(goodId))
                    {
                        val.Errors.Add("Commodity id cannot be empty.");
                    }
                    else if (!seenGoods.Add(goodId))
                    {
                        val.Errors.Add($"Duplicate commodity id \"{goodId}\".");
                    }
                    if (!g.BuysOnly)
                    {
                        if (g.AskPriceMajor <= 0) val.Errors.Add($"Ask price for {g.Good} must be positive.");
                        if (g.StockQty <= 0) val.Errors.Add($"Initial stock for {g.Good} must be positive.");
                    }
                    if (g.BidPriceMajor < 0)
                        val.Errors.Add($"Bid price for {g.Good} cannot be negative.");
                    else if (g.BidPriceMajor > 0 && g.AskPriceMajor > 0)
                        val.Errors.Add($"A vendor cannot both sell and buy {g.Good}. Set its ask to 0 to buy it, or its bid to 0 to sell it.");
                    else if (g.BidPriceMajor > 0 && g.IntakeQty <= 0)
                        val.Errors.Add($"Intake quantity for {g.Good} must be positive.");
                }
            }
            return val;
        }

        /// <summary>
        /// What already has the slug of a new storefront, or an empty string. BuildBundle would write over
        /// it. An org id is unique across the ports of the lane.
        /// </summary>
        public static string TakenBy(
            string stationSlug,
            string vendorSlug,
            JsonNode stationDoc,
            JsonNode castDoc,
            JsonNode laneDoc)
        {
            string st = TacSimContentWizardModel.SanitizeSlug(stationSlug, "ceres_freeport");
            string vs = TacSimContentWizardModel.SanitizeSlug(vendorSlug, "belt_factor");
            string item = "item." + vs + "_manifold";
            string clerk = "npc." + vs + "_clerk";
            if (stationDoc != null && stationDoc["entries"][item].IsObject) return $"\"{item}\" in neighborhood.{st}";
            if (castDoc != null && castDoc["entries"][clerk].IsObject) return $"\"{clerk}\" in tacsim.cast.{st}";
            var entries = laneDoc != null ? laneDoc["entries"].AsObject() : null;
            if (entries == null) return string.Empty;
            foreach (var entry in entries)
            {
                var orgs = entry.Value["def"]["orgs"].AsArray();
                var vendors = entry.Value["def"]["vendors"].AsArray();
                if ((orgs != null && orgs.Exists(o => o.Str("id") == vs)) ||
                    (vendors != null && vendors.Exists(v => v.Str("org") == vs)))
                    return $"the organization \"{vs}\" at {entry.Key}";
            }
            return string.Empty;
        }

        public static WizardResult BuildBundle(
            string stationSlug,
            string portId,
            string roomId,
            string vendorSlug,
            string orgName,
            string clerkName,
            int capitalMajor,
            string faction,
            IReadOnlyList<StorefrontGoodSpec> goods,
            JsonNode existingStationDoc = null,
            JsonNode existingCastDoc = null,
            JsonNode existingLaneDoc = null)
        {
            string st = TacSimContentWizardModel.SanitizeSlug(stationSlug, "ceres_freeport");
            string vs = TacSimContentWizardModel.SanitizeSlug(vendorSlug, "belt_factor");
            string pid = TacSimContentWizardModel.SanitizeSlug(portId, st + "_port");
            string room = string.IsNullOrWhiteSpace(roomId) ? "room.concourse" : roomId.Trim();
            string orgDisplay = string.IsNullOrWhiteSpace(orgName) ? "Belt Factor Syndicate" : orgName.Trim();
            string clerkDisplay = string.IsNullOrWhiteSpace(clerkName) ? "Factor Clerk" : clerkName.Trim();
            int cap = Math.Max(1000, capitalMajor);
            string fac = string.IsNullOrWhiteSpace(faction) ? "company" : faction.Trim();

            string stationPackId = "neighborhood." + st;
            string castPackId = "tacsim.cast." + st;
            string itemEntryId = "item." + vs + "_manifold";
            string npcEntryId = "npc." + vs + "_clerk";
            string storefrontRef = stationPackId + "." + itemEntryId;
            string signatoryRef = stationPackId + "." + npcEntryId;

            // The store stands in the port's staff spine, where the engine wants it, and the boards that
            // show the vendor's lines are the port's own room roles, the clerk's room first.
            string InStation(string reference) =>
                reference.StartsWith(stationPackId + ".", StringComparison.Ordinal)
                    ? reference.Substring(stationPackId.Length + 1)
                    : reference;
            string counterRoom = room;
            string homeBoard = string.Empty;
            bool hasReceiving = false;
            var portRooms = existingLaneDoc != null ? existingLaneDoc["entries"][pid]["def"]["rooms"].AsObject() : null;
            if (portRooms != null)
            {
                string clerkBoard = string.Empty;
                string firstBoard = string.Empty;
                bool hasExchange = false;
                foreach (var role in portRooms)
                {
                    string roleRoom = InStation(role.Value.AsString());
                    if (role.Key == "spine")
                    {
                        counterRoom = roleRoom;
                        continue;
                    }
                    if (firstBoard.Length == 0) firstBoard = role.Key;
                    if (clerkBoard.Length == 0 && roleRoom == room) clerkBoard = role.Key;
                    if (role.Key == "exchange") hasExchange = true;
                    if (role.Key == "receiving") hasReceiving = true;
                }
                homeBoard = clerkBoard.Length > 0 ? clerkBoard : hasExchange ? "exchange" : firstBoard;
            }

            // 1. Station neighborhood manifold item
            var stationDoc = existingStationDoc != null && existingStationDoc.IsObject
                ? existingStationDoc.Clone()
                : BuildEmptyCampaignSeed(stationPackId, null);
            if (!stationDoc["entries"].IsObject) stationDoc["entries"] = JsonNode.NewObject();
            var itemEntry = JsonNode.NewObject();
            itemEntry["kind"] = JsonNode.FromString("item");
            var itemDef = JsonNode.NewObject();
            itemDef["name"] = JsonNode.FromString(orgDisplay + " Counter");
            itemDef["room"] = JsonNode.FromString(counterRoom);
            itemDef["desc"] = JsonNode.FromString($"A brass-bound factor counter and transfer manifold operated by {orgDisplay}.");
            itemEntry["def"] = itemDef;
            stationDoc["entries"][itemEntryId] = itemEntry;

            // 2. Station cast signatory clerk NPC
            var castDoc = existingCastDoc != null && existingCastDoc.IsObject
                ? existingCastDoc.Clone()
                : BuildEmptyCampaignSeed(castPackId, stationPackId);
            if (!castDoc["entries"].IsObject) castDoc["entries"] = JsonNode.NewObject();
            var npcEntry = JsonNode.NewObject();
            npcEntry["kind"] = JsonNode.FromString("npc");
            var npcDef = JsonNode.NewObject();
            npcDef["name"] = JsonNode.FromString(clerkDisplay);
            npcDef["tier"] = JsonNode.FromString("minor");
            npcDef["room_pack"] = JsonNode.FromString(stationPackId);
            npcDef["room"] = JsonNode.FromString(room);
            var npcTags = JsonNode.NewArray();
            npcTags.Add(JsonNode.FromString("trade"));
            npcTags.Add(JsonNode.FromString("org_" + vs));
            npcDef["tags"] = npcTags;
            var profile = JsonNode.NewObject();
            profile["persona"] = JsonNode.FromString($"{clerkDisplay} is the bonded signatory for {orgDisplay}, keeping transfer chits, warehouse seals, and spot quotes squared to the half-ton.");
            profile["background"] = JsonNode.FromString($"Worked corridor brokerage counters before taking the signatory stamp for {orgDisplay} at {st}.");
            profile["speech_style"] = JsonNode.FromString("Crisp, ledger-minded, and attentive to cargo manifests.");
            var goals = JsonNode.NewArray();
            goals.Add(JsonNode.FromString($"Maintain stocked inventory at {orgDisplay}'s counter."));
            goals.Add(JsonNode.FromString("Verify bills of lading and issue timely settlement chits."));
            profile["goals"] = goals;
            var knows = JsonNode.NewArray();
            knows.Add(JsonNode.FromString($"Current {orgDisplay} spot asks and warehouse intake quotas."));
            knows.Add(JsonNode.FromString("Station berth schedules and transfer manifold procedures."));
            profile["knows"] = knows;
            var dnk = JsonNode.NewArray();
            dnk.Add(JsonNode.FromString("Confidential fleet patrol orders."));
            profile["does_not_know"] = dnk;
            var fb = JsonNode.NewArray();
            fb.Add(JsonNode.FromString("Show your manifest at the manifold and I will quote a firm rate."));
            profile["fallback"] = fb;
            var ifaces = JsonNode.NewArray();
            ifaces.Add(JsonNode.FromString("help"));
            ifaces.Add(JsonNode.FromString("coop"));
            profile["interfaces"] = ifaces;
            var cmdRefs = JsonNode.NewArray();
            cmdRefs.Add(JsonNode.FromString("+market"));
            cmdRefs.Add(JsonNode.FromString("+coop"));
            cmdRefs.Add(JsonNode.FromString("look"));
            profile["command_refs"] = cmdRefs;
            npcDef["profile"] = profile;
            npcEntry["def"] = npcDef;
            castDoc["entries"][npcEntryId] = npcEntry;

            // 3. Corridor lane port org + vendor
            var laneDoc = existingLaneDoc != null && existingLaneDoc.IsObject
                ? existingLaneDoc.Clone()
                : BuildEmptyCampaignSeed("tacsim.lane.ceres_phobos", null);
            if (!laneDoc["entries"].IsObject) laneDoc["entries"] = JsonNode.NewObject();
            var portEntry = laneDoc["entries"][pid].IsObject ? laneDoc["entries"][pid] : JsonNode.NewObject();
            portEntry["kind"] = JsonNode.FromString("port");
            var portDef = portEntry["def"].IsObject ? portEntry["def"] : JsonNode.NewObject();
            if (string.IsNullOrEmpty(portDef.Str("location", string.Empty)))
            {
                portDef["location"] = JsonNode.FromString(st);
                portDef["venue"] = JsonNode.FromString(st);
                portDef["area"] = JsonNode.FromString(stationPackId);
            }
            if (!portDef["orgs"].IsArray) portDef["orgs"] = JsonNode.NewArray();
            if (!portDef["vendors"].IsArray) portDef["vendors"] = JsonNode.NewArray();

            bool orgExists = false;
            var existingOrgs = portDef["orgs"].AsArray();
            if (existingOrgs != null)
            {
                for (int i = 0; i < existingOrgs.Count; i++)
                {
                    if (existingOrgs[i].IsObject && string.Equals(existingOrgs[i].Str("id", string.Empty), vs, StringComparison.Ordinal))
                    {
                        orgExists = true;
                        break;
                    }
                }
            }
            if (!orgExists)
            {
                var orgObj = JsonNode.NewObject();
                orgObj["id"] = JsonNode.FromString(vs);
                orgObj["name"] = JsonNode.FromString(orgDisplay);
                orgObj["capital_major"] = JsonNode.FromLong(cap);
                orgObj["faction"] = JsonNode.FromString(fac);
                var roles = JsonNode.NewArray();
                roles.Add(JsonNode.FromString("acceptor"));
                orgObj["roles"] = roles;
                portDef["orgs"].Add(orgObj);
            }

            var vendorObj = JsonNode.NewObject();
            vendorObj["org"] = JsonNode.FromString(vs);
            vendorObj["storefront"] = JsonNode.FromString(storefrontRef);
            vendorObj["agent"] = JsonNode.FromString(pid + ".clerk");
            vendorObj["signatory"] = JsonNode.FromString(signatoryRef);

            var stockArr = JsonNode.NewArray();
            var asksArr = JsonNode.NewArray();
            var bidsArr = JsonNode.NewArray();
            if (goods != null)
            {
                for (int i = 0; i < goods.Count; i++)
                {
                    var g = goods[i];
                    if (!g.BuysOnly)
                    {
                        var s = JsonNode.NewObject();
                        s["good"] = JsonNode.FromString(g.Good);
                        s["qty"] = JsonNode.FromLong(Math.Max(1, g.StockQty));
                        s["grade"] = JsonNode.FromLong(50);
                        s["issue"] = JsonNode.FromLong(1);
                        stockArr.Add(s);

                        var a = JsonNode.NewObject();
                        a["good"] = JsonNode.FromString(g.Good);
                        a["price_major"] = JsonNode.FromLong(Math.Max(1, g.AskPriceMajor));
                        var ab = JsonNode.NewArray();
                        if (homeBoard.Length > 0) ab.Add(JsonNode.FromString(homeBoard));
                        a["boards"] = ab;
                        asksArr.Add(a);
                    }

                    if (g.BidPriceMajor > 0)
                    {
                        int intake = Math.Max(10, g.IntakeQty);
                        var b = JsonNode.NewObject();
                        b["good"] = JsonNode.FromString(g.Good);
                        b["price_major"] = JsonNode.FromLong(g.BidPriceMajor);
                        b["intake"] = JsonNode.FromLong(intake);
                        var bb = JsonNode.NewArray();
                        if (hasReceiving && homeBoard != "receiving") bb.Add(JsonNode.FromString("receiving"));
                        if (homeBoard.Length > 0) bb.Add(JsonNode.FromString(homeBoard));
                        b["boards"] = bb;
                        var refr = JsonNode.NewObject();
                        refr["per_ic_day"] = JsonNode.FromLong(20);
                        refr["cap"] = JsonNode.FromLong(Math.Max(20, intake));
                        b["refresh"] = refr;
                        bidsArr.Add(b);
                    }
                }
            }
            vendorObj["stock"] = stockArr;
            vendorObj["asks"] = asksArr;
            if (bidsArr.Count > 0) vendorObj["bids"] = bidsArr;
            // The wizard run again over its own packs edits its vendor, and keeps what the form cannot set.
            // The goods set the bids: with none there, the old ones go, as an old ask or stock row does.
            var vendorList = portDef["vendors"].AsArray();
            int mine = vendorList.FindIndex(v => v.Str("org") == vs && v.Str("storefront") == storefrontRef);
            if (mine < 0) vendorList.Add(vendorObj);
            else
            {
                foreach (var kv in vendorObj.AsObject()) vendorList[mine][kv.Key] = kv.Value;
                if (bidsArr.Count == 0) vendorList[mine].RemoveKey("bids");
            }

            portEntry["def"] = portDef;
            laneDoc["entries"][pid] = portEntry;

            var result = new WizardResult
            {
                Primary = new WizardGeneratedFile
                {
                    Id = stationPackId,
                    RepoPath = $"atlas/{stationPackId}.json",
                    Tab = ContentStudioTab.Stations,
                    Doc = stationDoc,
                    RegistrationSnippet = TacSimContentStudioModel.NewPackRegistrationSnippet(stationPackId, $"atlas/{stationPackId}.json"),
                },
                Summary = $"Staged 3-file Storefront Bundle for '{orgDisplay}' ({storefrontRef} + {signatoryRef} + {pid}).",
            };
            result.Companions.Add(new WizardGeneratedFile
            {
                Id = castPackId,
                RepoPath = $"cast/{st}.json",
                Tab = ContentStudioTab.Npcs,
                Doc = castDoc,
                RegistrationSnippet = TacSimContentStudioModel.NewPackRegistrationSnippet(castPackId, $"cast/{st}.json"),
            });
            result.Companions.Add(new WizardGeneratedFile
            {
                Id = "tacsim.lane.ceres_phobos",
                RepoPath = "lane/ceres_phobos.json",
                Tab = ContentStudioTab.Corridor,
                Doc = laneDoc,
                RegistrationSnippet = TacSimContentStudioModel.NewPackRegistrationSnippet("tacsim.lane.ceres_phobos", "lane/ceres_phobos.json"),
            });
            return result;
        }

        private static JsonNode BuildEmptyCampaignSeed(string packId, string requiresPackId)
        {
            var doc = JsonNode.NewObject();
            var manifest = JsonNode.NewObject();
            manifest["id"] = JsonNode.FromString(packId);
            manifest["version"] = JsonNode.FromLong(1);
            manifest["kind"] = JsonNode.FromString("campaign_seed");
            manifest["digest"] = JsonNode.FromString(ZeroDigest);
            var reqs = JsonNode.NewArray();
            if (!string.IsNullOrEmpty(requiresPackId))
            {
                var r = JsonNode.NewObject();
                r["id"] = JsonNode.FromString(requiresPackId);
                r["version"] = JsonNode.FromLong(1);
                reqs.Add(r);
            }
            manifest["requires"] = reqs;
            doc["manifest"] = manifest;
            doc["entries"] = JsonNode.NewObject();
            return doc;
        }

        private static int RoundAway(double v) => (int)Math.Round(v, MidpointRounding.AwayFromZero);

        private static string GradeForScore(int score)
        {
            if (score >= 90) return "A";
            if (score >= 75) return "B";
            if (score >= 60) return "C";
            if (score >= 40) return "D";
            return "F";
        }

        private static string PickStorefrontAnchorRoom(List<StudioRoomEntry> rooms)
        {
            string[] hints = { "exchange", "concourse", "slack", "market", "commons", "plaza" };
            for (int h = 0; h < hints.Length; h++)
            {
                for (int r = 0; r < rooms.Count; r++)
                {
                    if ((rooms[r].Id ?? string.Empty).ToLowerInvariant().Contains(hints[h]))
                        return rooms[r].Id;
                }
            }
            return rooms.Count > 0 ? rooms[0].Id : string.Empty;
        }

        public static StudioStorefrontBundleEconomicsReport AnalyzeBundleEconomics(
            StudioStorefrontBundleSpec spec,
            ContentStudioCatalog catalog = null)
        {
            var rep = new StudioStorefrontBundleEconomicsReport();
            if (spec == null) return rep;

            var validation = Validate(
                spec.StationSlug, spec.RoomId, spec.VendorSlug,
                spec.OrgName, spec.ClerkName, spec.CapitalMajor, spec.Goods);
            for (int i = 0; i < validation.Errors.Count; i++)
            {
                rep.Findings.Add(new StudioStorefrontBundleFinding
                {
                    Severity = "error",
                    Code = "VALIDATION_ERROR",
                    Target = "spec",
                    AutoFixable = false,
                    Message = validation.Errors[i],
                });
            }

            string stSlug = TacSimContentWizardModel.SanitizeSlug(spec.StationSlug, "ceres_freeport");
            string stationPackId = "neighborhood." + stSlug;
            string pid = TacSimContentWizardModel.SanitizeSlug(spec.PortId, stSlug + "_port");
            string roomId = (spec.RoomId ?? string.Empty).Trim();

            if (catalog != null && catalog.Stations.Count > 0)
            {
                StudioStationEntry matchedStation = null;
                for (int i = 0; i < catalog.Stations.Count; i++)
                {
                    if (string.Equals(catalog.Stations[i].PackId, stationPackId, StringComparison.Ordinal))
                    {
                        matchedStation = catalog.Stations[i];
                        break;
                    }
                }
                if (matchedStation == null)
                {
                    rep.Findings.Add(new StudioStorefrontBundleFinding
                    {
                        Severity = "warning",
                        Code = "UNKNOWN_STATION_PACK",
                        Target = stationPackId,
                        AutoFixable = false,
                        Message = $"Station pack '{stationPackId}' is not present in the loaded catalog.",
                    });
                }
                else if (!string.IsNullOrEmpty(roomId) && matchedStation.Rooms.Count > 0)
                {
                    bool hasRoom = false;
                    for (int r = 0; r < matchedStation.Rooms.Count; r++)
                        if (string.Equals(matchedStation.Rooms[r].Id, roomId, StringComparison.Ordinal)) { hasRoom = true; break; }
                    if (!hasRoom)
                    {
                        rep.Findings.Add(new StudioStorefrontBundleFinding
                        {
                            Severity = "error",
                            Code = "UNKNOWN_STATION_ROOM",
                            Target = roomId,
                            AutoFixable = true,
                            Message = $"Room '{roomId}' does not exist in '{stationPackId}'.",
                        });
                    }
                }
            }

            if (catalog != null && catalog.Ports.Count > 0)
            {
                bool hasPort = false;
                bool hasAreaPort = false;
                for (int i = 0; i < catalog.Ports.Count; i++)
                {
                    if (string.Equals(catalog.Ports[i].Id, pid, StringComparison.Ordinal)) hasPort = true;
                    if (string.Equals(catalog.Ports[i].Area, stationPackId, StringComparison.Ordinal)) hasAreaPort = true;
                }
                if (!hasPort)
                {
                    rep.Findings.Add(new StudioStorefrontBundleFinding
                    {
                        Severity = "warning",
                        Code = "UNKNOWN_PORT_ID",
                        Target = pid,
                        AutoFixable = hasAreaPort,
                        Message = $"Port '{pid}' is not present in the loaded corridor catalog.",
                    });
                }
            }

            var goodsById = new Dictionary<string, double>(StringComparer.Ordinal);
            if (catalog != null && catalog.Goods.Count > 0)
            {
                for (int i = 0; i < catalog.Goods.Count; i++)
                    goodsById[catalog.Goods[i].Id] = catalog.Goods[i].ReferenceMajor;
            }

            int inventoryValue = 0;
            int totalBidExposure = 0;

            for (int i = 0; i < spec.Goods.Count; i++)
            {
                var g = spec.Goods[i];
                string gid = (g.Good ?? string.Empty).Trim();
                int ask = g.AskPriceMajor > 0 ? g.AskPriceMajor : 0;
                int stock = g.StockQty > 0 ? g.StockQty : 0;
                inventoryValue += ask * stock;

                if (!string.IsNullOrEmpty(gid) && goodsById.Count > 0)
                {
                    if (!goodsById.TryGetValue(gid, out double refMajor))
                    {
                        rep.Findings.Add(new StudioStorefrontBundleFinding
                        {
                            Severity = "warning",
                            Code = "UNKNOWN_COMMODITY",
                            Target = gid,
                            AutoFixable = false,
                            Message = $"Commodity '{gid}' is not defined in the loaded market goods catalog.",
                        });
                    }
                    else if (refMajor > 0.0 && ask > 0 && (ask < refMajor * 0.5 || ask > refMajor * 2.5))
                    {
                        rep.Findings.Add(new StudioStorefrontBundleFinding
                        {
                            Severity = "warning",
                            Code = "EXTREME_ASK_PRICE_DEVIATION",
                            Target = gid,
                            AutoFixable = true,
                            Message = $"Ask price ({ask} Cr) for '{gid}' deviates sharply from reference ({RoundAway(refMajor)} Cr).",
                        });
                    }
                }

                if (g.BidPriceMajor > 0)
                {
                    int bid = g.BidPriceMajor;
                    int intake = g.IntakeQty > 0 ? g.IntakeQty : 120;
                    totalBidExposure += bid * intake;
                }
            }

            int cap = spec.CapitalMajor > 0 ? spec.CapitalMajor : 0;
            int recCap = Math.Max(25000, Math.Max(RoundAway(totalBidExposure * 1.5), RoundAway(inventoryValue * 0.25)));
            int coveragePct = totalBidExposure == 0 ? 100 : Math.Min(999, RoundAway((cap * 100.0) / totalBidExposure));

            if (totalBidExposure > 0 && cap < totalBidExposure)
            {
                rep.Findings.Add(new StudioStorefrontBundleFinding
                {
                    Severity = "error",
                    Code = "UNDERCAPITALIZED_BID_EXPOSURE",
                    Target = "capitalMajor",
                    AutoFixable = true,
                    Message = $"Starting capital ({cap} Cr) cannot cover full buyback bid exposure ({totalBidExposure} Cr).",
                });
            }
            else if (cap > 0 && cap < recCap)
            {
                rep.Findings.Add(new StudioStorefrontBundleFinding
                {
                    Severity = "warning",
                    Code = "THIN_LIQUIDITY_BUFFER",
                    Target = "capitalMajor",
                    AutoFixable = true,
                    Message = $"Starting capital ({cap} Cr) is below recommended solvency buffer ({recCap} Cr).",
                });
            }

            rep.Findings.Sort((a, b) =>
            {
                int sev = (a.Severity == "error" ? 0 : 1).CompareTo(b.Severity == "error" ? 0 : 1);
                if (sev != 0) return sev;
                int c = string.CompareOrdinal(a.Code, b.Code);
                if (c != 0) return c;
                return string.CompareOrdinal(a.Target, b.Target);
            });

            int errs = 0, warns = 0, autoFix = 0;
            for (int i = 0; i < rep.Findings.Count; i++)
            {
                if (rep.Findings[i].Severity == "error") errs++; else warns++;
                if (rep.Findings[i].AutoFixable) autoFix++;
            }

            int rawScore = Math.Max(0, 100 - errs * 22 - warns * 8);
            rep.InventoryValueMajor = inventoryValue;
            rep.TotalBidExposureMajor = totalBidExposure;
            rep.CapitalMajor = cap;
            rep.RecommendedCapitalMajor = recCap;
            rep.BidCoveragePct = coveragePct;
            rep.ErrorCount = errs;
            rep.WarningCount = warns;
            rep.AutoFixableCount = autoFix;
            rep.ReadinessScore = errs > 0 ? Math.Min(rawScore, 74) : rawScore;
            rep.Grade = GradeForScore(rep.ReadinessScore);
            rep.ClientAuditsClean = errs == 0 && rep.ReadinessScore >= 80;
            rep.Summary = $"Storefront Grade {rep.Grade} {rep.ReadinessScore}% · Stock {inventoryValue} Cr · Bid Exposure {totalBidExposure} Cr · Coverage {coveragePct}% · {errs}e/{warns}w";
            return rep;
        }

        public static StudioStorefrontBundleAutoTuneResult AutoTuneBundleSpec(
            StudioStorefrontBundleSpec spec,
            ContentStudioCatalog catalog = null)
        {
            var before = AnalyzeBundleEconomics(spec, catalog);
            var tuned = new StudioStorefrontBundleSpec
            {
                StationSlug = spec.StationSlug,
                PortId = spec.PortId,
                RoomId = spec.RoomId,
                VendorSlug = spec.VendorSlug,
                OrgName = spec.OrgName,
                ClerkName = spec.ClerkName,
                CapitalMajor = spec.CapitalMajor,
                Faction = spec.Faction,
            };
            for (int i = 0; i < spec.Goods.Count; i++)
            {
                tuned.Goods.Add(new StorefrontGoodSpec
                {
                    Good = spec.Goods[i].Good,
                    AskPriceMajor = spec.Goods[i].AskPriceMajor,
                    StockQty = spec.Goods[i].StockQty,
                    BidPriceMajor = spec.Goods[i].BidPriceMajor,
                    IntakeQty = spec.Goods[i].IntakeQty,
                });
            }

            int fixedRoomOrPort = 0;
            int tunedPrices = 0;
            bool tunedCapital = false;

            string stSlug = TacSimContentWizardModel.SanitizeSlug(tuned.StationSlug, "ceres_freeport");
            string stationPackId = "neighborhood." + stSlug;

            if (catalog != null && catalog.Stations.Count > 0)
            {
                for (int i = 0; i < catalog.Stations.Count; i++)
                {
                    var st = catalog.Stations[i];
                    if (!string.Equals(st.PackId, stationPackId, StringComparison.Ordinal)) continue;
                    if (st.Rooms.Count > 0)
                    {
                        bool hasRoom = false;
                        for (int r = 0; r < st.Rooms.Count; r++)
                            if (string.Equals(st.Rooms[r].Id, (tuned.RoomId ?? string.Empty).Trim(), StringComparison.Ordinal)) { hasRoom = true; break; }
                        if (!hasRoom)
                        {
                            string anchor = PickStorefrontAnchorRoom(st.Rooms);
                            if (!string.IsNullOrEmpty(anchor)) { tuned.RoomId = anchor; fixedRoomOrPort++; }
                        }
                    }
                    break;
                }
            }

            if (catalog != null && catalog.Ports.Count > 0)
            {
                string pid = TacSimContentWizardModel.SanitizeSlug(tuned.PortId, stSlug + "_port");
                bool hasPort = false;
                string matchAreaPortId = string.Empty;
                for (int i = 0; i < catalog.Ports.Count; i++)
                {
                    if (string.Equals(catalog.Ports[i].Id, pid, StringComparison.Ordinal)) hasPort = true;
                    if (string.IsNullOrEmpty(matchAreaPortId) && string.Equals(catalog.Ports[i].Area, stationPackId, StringComparison.Ordinal))
                        matchAreaPortId = catalog.Ports[i].Id;
                }
                if (!hasPort && !string.IsNullOrEmpty(matchAreaPortId))
                {
                    tuned.PortId = matchAreaPortId;
                    fixedRoomOrPort++;
                }
            }

            var goodsById = new Dictionary<string, double>(StringComparer.Ordinal);
            if (catalog != null && catalog.Goods.Count > 0)
            {
                for (int i = 0; i < catalog.Goods.Count; i++)
                    goodsById[catalog.Goods[i].Id] = catalog.Goods[i].ReferenceMajor;
            }

            int tunedInvVal = 0;
            int tunedBidExp = 0;
            for (int i = 0; i < tuned.Goods.Count; i++)
            {
                var g = tuned.Goods[i];
                string gid = (g.Good ?? string.Empty).Trim();
                goodsById.TryGetValue(gid, out double refMajor);
                if (!g.BuysOnly)
                {
                    if (g.AskPriceMajor <= 0 || (refMajor > 0.0 && (g.AskPriceMajor < refMajor * 0.5 || g.AskPriceMajor > refMajor * 2.5)))
                    {
                        g.AskPriceMajor = Math.Max(10, RoundAway(refMajor > 0.0 ? refMajor * 1.15 : 320.0));
                        tunedPrices++;
                    }
                    if (g.StockQty <= 0)
                    {
                        g.StockQty = 120;
                        tunedPrices++;
                    }
                    tunedInvVal += g.AskPriceMajor * g.StockQty;
                }

                if (g.BidPriceMajor > 0)
                {
                    if (g.IntakeQty <= 0)
                    {
                        g.IntakeQty = 120;
                        tunedPrices++;
                    }
                    tunedBidExp += g.BidPriceMajor * g.IntakeQty;
                }
            }

            int recCap = Math.Max(25000, Math.Max(RoundAway(tunedBidExp * 1.5), RoundAway(tunedInvVal * 0.25)));
            if (tuned.CapitalMajor < recCap)
            {
                tuned.CapitalMajor = recCap;
                tunedCapital = true;
            }

            int totalActions = fixedRoomOrPort + tunedPrices + (tunedCapital ? 1 : 0);
            bool changed = totalActions > 0;
            var after = changed ? AnalyzeBundleEconomics(tuned, catalog) : before;

            return new StudioStorefrontBundleAutoTuneResult
            {
                TunedSpec = tuned,
                Changed = changed,
                TunedCapital = tunedCapital,
                TunedPricesCount = tunedPrices,
                FixedRoomOrPortCount = fixedRoomOrPort,
                TotalActions = totalActions,
                BeforeReport = before,
                AfterReport = after,
                Summary = changed
                    ? $"Auto-tuned storefront bundle ({totalActions} action(s): Grade {before.Grade} {before.ReadinessScore}% -> Grade {after.Grade} {after.ReadinessScore}%, capital {tuned.CapitalMajor} Cr)."
                    : "Storefront bundle economics and bindings are already optimal.",
            };
        }
    }

    public sealed class StudioStorefrontBundleSpec
    {
        public string StationSlug = "ceres_freeport";
        public string PortId = "ceres_port";
        public string RoomId = "room.c10_slack_line";
        public string VendorSlug = "belt_factor";
        public string OrgName = "Belt Factor Syndicate";
        public string ClerkName = "Tamsin Sato";
        public int CapitalMajor = 60000;
        public string Faction = "company";
        public readonly List<StorefrontGoodSpec> Goods = new List<StorefrontGoodSpec>();
    }

    public sealed class StudioStorefrontBundleFinding
    {
        public string Severity = "error";
        public string Code = string.Empty;
        public string Target = string.Empty;
        public bool AutoFixable;
        public string Message = string.Empty;
    }

    public sealed class StudioStorefrontBundleEconomicsReport
    {
        public int InventoryValueMajor;
        public int TotalBidExposureMajor;
        public int CapitalMajor;
        public int RecommendedCapitalMajor = 25000;
        public int BidCoveragePct = 100;
        public int ErrorCount;
        public int WarningCount;
        public int AutoFixableCount;
        public int ReadinessScore = 100;
        public string Grade = "A";
        /// <summary>This client's own audits found no error. Only the server's Check says a pack is ready.</summary>
        public bool ClientAuditsClean = true;
        public readonly List<StudioStorefrontBundleFinding> Findings = new List<StudioStorefrontBundleFinding>();
        public string Summary = string.Empty;
    }

    public sealed class StudioStorefrontBundleAutoTuneResult
    {
        public StudioStorefrontBundleSpec TunedSpec;
        public bool Changed;
        public bool TunedCapital;
        public int TunedPricesCount;
        public int FixedRoomOrPortCount;
        public int TotalActions;
        public StudioStorefrontBundleEconomicsReport BeforeReport;
        public StudioStorefrontBundleEconomicsReport AfterReport;
        public string Summary = string.Empty;
    }
}
