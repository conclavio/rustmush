using System;
using System.Collections.Generic;
using TacSim.Core;

namespace TacSim.UI
{
    public sealed class StorefrontGoodSpec
    {
        public string Good = "structural_alloys";
        public int AskPriceMajor = 720;
        public int StockQty = 240;
        public int BidPriceMajor;
        public int IntakeQty = 120;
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
                    if (g.AskPriceMajor <= 0) val.Errors.Add($"Ask price for {g.Good} must be positive.");
                    if (g.StockQty <= 0) val.Errors.Add($"Initial stock for {g.Good} must be positive.");
                    if (g.BidPriceMajor < 0)
                        val.Errors.Add($"Bid price for {g.Good} cannot be negative.");
                    else if (g.BidPriceMajor > 0 && g.BidPriceMajor >= g.AskPriceMajor)
                        val.Errors.Add($"Bid price ({g.BidPriceMajor}) for {g.Good} must be strictly below ask price ({g.AskPriceMajor}).");
                    else if (g.BidPriceMajor > 0 && g.IntakeQty <= 0)
                        val.Errors.Add($"Intake quantity for {g.Good} must be positive.");
                }
            }
            return val;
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

            // 1. Station neighborhood manifold item
            var stationDoc = existingStationDoc != null && existingStationDoc.IsObject
                ? existingStationDoc.Clone()
                : BuildEmptyCampaignSeed(stationPackId, null);
            if (!stationDoc["entries"].IsObject) stationDoc["entries"] = JsonNode.NewObject();
            var itemEntry = JsonNode.NewObject();
            itemEntry["kind"] = JsonNode.FromString("item");
            var itemDef = JsonNode.NewObject();
            itemDef["name"] = JsonNode.FromString(orgDisplay + " Counter");
            itemDef["room"] = JsonNode.FromString(room);
            itemDef["desc"] = JsonNode.FromString($"A brass-bound factor counter and transfer manifold operated by {orgDisplay}.");
            var itemTags = JsonNode.NewArray();
            itemTags.Add(JsonNode.FromString("storefront"));
            itemTags.Add(JsonNode.FromString("trade"));
            itemDef["tags"] = itemTags;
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
                    ab.Add(JsonNode.FromString("exchange"));
                    a["boards"] = ab;
                    asksArr.Add(a);

                    if (g.BidPriceMajor > 0)
                    {
                        int intake = Math.Max(10, g.IntakeQty);
                        var b = JsonNode.NewObject();
                        b["good"] = JsonNode.FromString(g.Good);
                        b["price_major"] = JsonNode.FromLong(g.BidPriceMajor);
                        b["intake"] = JsonNode.FromLong(intake);
                        var bb = JsonNode.NewArray();
                        bb.Add(JsonNode.FromString("receiving"));
                        bb.Add(JsonNode.FromString("exchange"));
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
            portDef["vendors"].Add(vendorObj);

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
    }
}
