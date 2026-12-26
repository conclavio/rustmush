using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using TacSim.Character;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>
    /// CL.14a: the pickers and the figure are held to web/src/lib/fixtures/looks.json, the one sample of looks. The
    /// server's test, the web's and the terminal's read the same file, so the picture here is what the game's line says.
    /// </summary>
    public sealed class TacSimLooksTests
    {
        private static readonly AvatarGearFlags[] Gear =
        {
            AvatarGearFlags.Headgear, AvatarGearFlags.Visor, AvatarGearFlags.Backpack,
            AvatarGearFlags.OuterLayer, AvatarGearFlags.Accessories, AvatarGearFlags.Weathered
        };

        private static JsonNode Sample()
        {
            string dir = TestContext.CurrentContext.TestDirectory;
            while (!string.IsNullOrEmpty(dir))
            {
                string path = Path.Combine(dir, "web", "src", "lib", "fixtures", "looks.json");
                if (File.Exists(path)) return JsonNode.Parse(File.ReadAllText(path));
                dir = Path.GetDirectoryName(dir);
            }
            Assert.Fail("looks.json was not found above the test directory");
            return null;
        }

        private static List<string> Column(JsonNode sample, string list, string key) =>
            sample[list].AsArray().Select(row => row.Str(key, string.Empty)).ToList();

        private static string Hex(Color c) =>
            string.Concat(new[] { c.r, c.g, c.b }.Select(channel => Mathf.RoundToInt(channel * 255f).ToString("x2")));

        [Test]
        public void ThePickers_OfferWhatTheSampleOffers()
        {
            JsonNode sample = Sample();
            var bodies = sample["bodies"].AsArray();
            Assert.AreEqual(6, bodies.Count);
            foreach (JsonNode body in bodies)
            {
                string id = body.Str("id", string.Empty);
                Assert.IsTrue(TacSimAvatarProfile.TryParseArchetype(id, out var archetype), id);
                Assert.AreEqual(id, TacSimAvatarProfile.GetArchetypeWireId(archetype));
                Assert.AreEqual(body.Int("max_face", -1), TacSimAvatarProfile.GetMaxFaceIndex(archetype), id);
                Assert.AreEqual(body.Int("max_hair", -1), TacSimAvatarProfile.GetMaxHairIndex(archetype), id);
                Assert.AreEqual(body.Int("max_bangs", -1), TacSimAvatarProfile.GetMaxBangsIndex(archetype), id);
                Assert.AreEqual(body.Bool("tips", false), TacSimAvatarProfile.HasHairTips(archetype), id);
                var first = TacSimAvatarProfile.CreateDefault(archetype);
                Assert.AreEqual(body.Int("first_hair", -1), first.Hair, id);
                Assert.AreEqual(body.Int("first_gear", -1), (int)first.Gear, id);
                foreach (var flag in Gear)
                {
                    string label = TacSimAvatarProfile.GetGearLabel(archetype, flag) ?? string.Empty;
                    Assert.AreEqual(body["gear"].Str(((int)flag).ToString(), string.Empty), label, id);
                }
            }
            CollectionAssert.AreEqual(Column(sample, "hair", "name"), TacSimAvatarProfile.HairSwatches.Select(s => s.Name));
            CollectionAssert.AreEqual(Column(sample, "hair", "hex"), TacSimAvatarProfile.HairSwatches.Select(s => s.Hex));
            CollectionAssert.AreEqual(Column(sample, "eyes", "name"), TacSimAvatarProfile.EyeNames);
            CollectionAssert.AreEqual(Column(sample, "outfits", "name"), TacSimAvatarProfile.OutfitNames);
            CollectionAssert.AreEqual(Column(sample, "outfits", "hex"), TacSimAvatarProfile.OutfitHexes.Append(string.Empty));
            CollectionAssert.AreEqual(Column(sample, "suit_colors", "name"), TacSimAvatarProfile.PrimarySwatches.Select(s => s.Name));
            CollectionAssert.AreEqual(Column(sample, "suit_colors", "hex"), TacSimAvatarProfile.PrimarySwatches.Select(s => s.Hex));
            CollectionAssert.AreEqual(Column(sample, "trim_colors", "name"), TacSimAvatarProfile.AccentSwatches.Select(s => s.Name));
            CollectionAssert.AreEqual(Column(sample, "trim_colors", "hex"), TacSimAvatarProfile.AccentSwatches.Select(s => s.Hex));
        }

        [Test]
        public void EachLookOfTheSample_IsReadSavedAndPaintedAsItSays()
        {
            JsonNode sample = Sample();
            foreach (JsonNode look in sample["looks"].AsArray())
            {
                string typed = look.Str("typed", string.Empty);
                Assert.IsTrue(TacSimAvatarProfile.TryParse(typed, out var profile), typed);
                Assert.AreEqual(look.Str("saved", string.Empty), profile.ToWireSpec(), typed);
                JsonNode picture = look["picture"];
                Assert.AreEqual(picture.Str("suit", string.Empty), Hex(profile.GetSuitColor()), typed);
                Assert.AreEqual(picture.Str("trim", string.Empty), Hex(profile.GetTrimColor()), typed);
                Assert.AreEqual(picture.Str("hair", string.Empty), Hex(profile.GetHairRootColor()), typed);
                Assert.AreEqual(picture.Str("tips", string.Empty), Hex(profile.GetHairTipColor()), typed);
                Assert.AreEqual(picture.Str("skin", string.Empty), Hex(profile.GetSkinColor()), typed);
                Assert.AreEqual(picture.Bool("bangs", false), profile.ShowsBangs, typed);
                CollectionAssert.AreEqual(
                    picture["gear"].AsArray().Select(g => g.AsString(string.Empty)),
                    Gear.Where(profile.HasGear).Select(g => TacSimAvatarProfile.GetGearLabel(profile.Archetype, g)), typed);
            }
            foreach (JsonNode refused in sample["refused"].AsArray())
                Assert.IsFalse(TacSimAvatarProfile.TryParse(refused.AsString("v1:a=astra"), out _), refused.AsString("?"));
        }

        /// <summary>
        /// The suit of every outfit takes the outfit's own color. The packs' materials for the first five are other colors:
        /// one body's Crimson was violet, and another's Emerald was a worn copy of its Standard.
        /// </summary>
        [Test]
        public void TheSuit_IsPaintedInTheColorOfItsOutfit()
        {
            var root = new GameObject("LooksSuit");
            var model = new GameObject("MockTrooper");
            var catalog = ScriptableObject.CreateInstance<TacSimAssetCatalog>();
            try
            {
                foreach (string part in new[] { "SK_TROOPER_F_SUIT", "SK_TROOPER_F_HAIR_02" })
                {
                    var go = new GameObject(part);
                    go.transform.SetParent(model.transform, false);
                    go.AddComponent<MeshRenderer>().sharedMaterial = UrpMaterialFactory.GetOpaque("LooksPack" + part, Color.white, 0.5f, 0.5f);
                }
                catalog.stellarTrooperFemaleModular = model;
                catalog.trooperSuitMaterials.Add(UrpMaterialFactory.GetOpaque("LooksPackCustom", Color.white, 0.5f, 0.5f));
                var spawner = root.AddComponent<CharacterVisualSpawner>();
                foreach (JsonNode look in Sample()["looks"].AsArray())
                {
                    TacSimAvatarProfile.TryParse(look.Str("saved", string.Empty), out var profile);
                    if (profile.Archetype != PlayerAvatarPreset.StellarTrooperFemale) continue;
                    spawner.BuildAvatarVisual(catalog, profile);
                    var suit = root.GetComponentsInChildren<MeshRenderer>(true).First(r => r.name == "SK_TROOPER_F_SUIT");
                    // The packs' own shader has a color for each zone of a suit, and the plain one has one.
                    Material shown = suit.sharedMaterials[0];
                    string zone = shown.HasProperty("_To_Texture_Color_1") ? "_To_Texture_Color_1" : "_BaseColor";
                    Assert.AreEqual(look["picture"].Str("suit", string.Empty), Hex(shown.GetColor(zone)));
                    Assert.AreEqual(catalog.trooperSuitMaterials[0].GetColor("_Emission_Color"), shown.GetColor("_Emission_Color"), "no suit glows");
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
                UnityEngine.Object.DestroyImmediate(model);
                UnityEngine.Object.DestroyImmediate(catalog);
            }
        }

        /// <summary>
        /// The hair of these two bodies comes with no color of its own for a root or a tip, so the one that it has is painted,
        /// with tips picked or without. The packs' ready colors differ from the names: one Silver was dark gray.
        /// </summary>
        [Test]
        public void TheHairOfAstraAndCeleste_IsPaintedInTheColorOfTheLook()
        {
            var root = new GameObject("LooksHair");
            var catalog = ScriptableObject.CreateInstance<TacSimAssetCatalog>();
            Material pack = UrpMaterialFactory.GetOpaque("LooksPackHair", Color.white, 0.5f, 0.5f);
            catalog.astraHairMaterials.Add(pack);
            catalog.celesteHairMaterials.Add(pack);
            catalog.stellarGirlAstraModular = new GameObject("MockAstra");
            catalog.stellarGirlCelesteModular = new GameObject("MockCeleste");
            try
            {
                foreach (var (model, hair) in new[]
                {
                    (catalog.stellarGirlAstraModular, "SK_STELLARGIRL_HAIR_LONG"), (catalog.stellarGirlCelesteModular, "SK_CELESTE_HAIR_02")
                })
                {
                    var go = new GameObject(hair);
                    go.transform.SetParent(model.transform, false);
                    go.AddComponent<MeshRenderer>().sharedMaterials = new[] { pack };
                }
                var spawner = root.AddComponent<CharacterVisualSpawner>();
                var painted = new List<string>();
                foreach (JsonNode look in Sample()["looks"].AsArray())
                {
                    TacSimAvatarProfile.TryParse(look.Str("saved", string.Empty), out var profile);
                    if (profile.Archetype != PlayerAvatarPreset.StellarGirlAstra && profile.Archetype != PlayerAvatarPreset.StellarGirlCeleste) continue;
                    foreach (int tip in new[] { 0, 5 })
                    {
                        profile.HairTip = tip;
                        spawner.BuildAvatarVisual(catalog, profile);
                        Material shown = root.GetComponentsInChildren<MeshRenderer>(true).First(r => r.name.Contains("_HAIR_")).sharedMaterials[0];
                        Assert.AreEqual(look["picture"].Str("hair", string.Empty), Hex(shown.GetColor("_BaseColor")), look.Str("saved", string.Empty));
                        painted.Add(TacSimAvatarProfile.GetArchetypeWireId(profile.Archetype));
                    }
                }
                CollectionAssert.IsSubsetOf(new[] { "astra", "celeste" }, painted);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
                UnityEngine.Object.DestroyImmediate(catalog.stellarGirlAstraModular);
                UnityEngine.Object.DestroyImmediate(catalog.stellarGirlCelesteModular);
                UnityEngine.Object.DestroyImmediate(catalog);
            }
        }

        /// <summary>Some hair of the packs is white with a brown map. The map goes when a color is picked, or the color hardly shows.</summary>
        [Test]
        public void HairWithItsColorInTheMap_TakesTheColorOfTheLook()
        {
            var root = new GameObject("LooksHairMap");
            var catalog = ScriptableObject.CreateInstance<TacSimAssetCatalog>();
            var model = new GameObject("MockTrooper");
            var brown = new Texture2D(1, 1) { name = "BrownHair" };
            try
            {
                Material Pack(string name, Color own)
                {
                    var pack = new Material(UrpMaterialFactory.GetOpaque(name, Color.white, 0.5f, 0.5f)) { name = name };
                    pack.EnableKeyword("_ALPHATEST_ON");
                    pack.SetColor("_Root_Color", own);
                    pack.SetTexture("_Basecolor_Map", brown);
                    return pack;
                }
                var go = new GameObject("SK_TROOPER_F_HAIR_01");
                go.transform.SetParent(model.transform, false);
                go.AddComponent<MeshRenderer>().sharedMaterials = new[] { Pack("LooksWhiteHair", Color.white), Pack("LooksGrayHair", Color.gray) };
                catalog.stellarTrooperFemaleModular = model;
                var spawner = root.AddComponent<CharacterVisualSpawner>();
                TacSimAvatarProfile.TryParse(Sample()["looks"].AsArray().Select(l => l.Str("saved", string.Empty)).First(saved =>
                    TacSimAvatarProfile.TryParse(saved, out var p) && p.Archetype == PlayerAvatarPreset.StellarTrooperFemale), out var profile);
                spawner.BuildAvatarVisual(catalog, profile);
                Material[] shown = root.GetComponentsInChildren<MeshRenderer>(true).First(r => r.name == "SK_TROOPER_F_HAIR_01").sharedMaterials;
                if (!shown[0].HasProperty("_Root_Color")) Assert.Ignore("the hair shader of the packs is not here");
                Assert.IsTrue(shown.All(m => Hex(m.GetColor("_Root_Color")) == Hex(profile.GetHairRootColor())));
                Assert.IsNull(shown[0].GetTexture("_Basecolor_Map"));
                Assert.AreSame(brown, shown[1].GetTexture("_Basecolor_Map"), "a map that goes with a color stays");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
                UnityEngine.Object.DestroyImmediate(model);
                UnityEngine.Object.DestroyImmediate(brown);
                UnityEngine.Object.DestroyImmediate(catalog);
            }
        }

        /// <summary>
        /// The other bodies' eyes are named by color in their packs. These have numbers, and here is what each of the plain
        /// ones looks like. The last five of the list are patterns, for which the game's line names no color.
        /// </summary>
        [Test]
        public void TheStreetFightersEyes_HaveTheColorsOfTheirNames()
        {
            var seen = new Dictionary<string, string>
            {
                { "MAT_EYES_01", "yellow" }, { "MAT_EYES_05", "blue" }, { "MAT_EYES_06", "green" }, { "MAT_EYES_10", "green" },
                { "MAT_EYES_15", "brown" }, { "MAT_EYES_16", "gray" }, { "MAT_EYES_17", "gray" }, { "MAT_EYES_19", "gray" },
                { "MAT_EYES_28", "crimson" }, { "MAT_EYES_29", "amber" }, { "MAT_EYES_30", "violet" }
            };
            List<string> words = Column(Sample(), "eyes", "words");
            Assert.AreEqual(words.Count, TacSimAssetCatalog.CyberEyes.Length);
            CollectionAssert.AllItemsAreUnique(TacSimAssetCatalog.CyberEyes);
            CollectionAssert.AreEqual(words.Take(7), TacSimAssetCatalog.CyberEyes.Take(7).Select(name => seen.TryGetValue(name, out string color) ? color : name));
        }

        /// <summary>Every socket starts with a hello, also after a short drop of the network.</summary>
        [Test]
        public void ADescriptionInTheMaking_OutlivesAReconnect_AndNotAChangeOfCharacter()
        {
            var root = new GameObject("LooksReconnect");
            try
            {
                var coord = root.AddComponent<TacSimGameCoordinator>();
                coord.EnsureSubsystems();
                var ws = (MushWsClient)typeof(TacSimGameCoordinator).GetField("_ws", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(coord);
                void Connect(string id, string own)
                {
                    foreach (string json in new[]
                    {
                        @"{ ""t"": ""hello"", ""d"": { ""server"": ""t"", ""panels"": [""tacsim.avatar""] } }",
                        @"{ ""t"": ""session_info"", ""d"": { ""character"": { ""id"": """ + id + @""", ""name"": ""Ann"" } } }",
                        @"{ ""t"": ""panel"", ""d"": { ""feed"": ""tacsim.avatar"", ""kind"": ""keyframe"", ""data"": { ""self_id"": """ + id +
                            @""", ""self_avatar"": null, ""self_line"": null, ""self_description"": """ + own + @""", ""avatars"": {} } } }"
                    })
                    {
                        ws.InjectSyntheticEnvelope(MushProtocol.ParseEnvelope(@"{ ""seq"": 0, ""ts"": 1, " + json.Substring(1)));
                        ws.PumpMainThread();
                    }
                }
                coord.Hud.CharacterSheet.SetOpen(true);
                Connect("#7", "A scar.");
                var bodies = typeof(TacSimCharacterSheet).GetField("_subTabBodies", BindingFlags.Instance | BindingFlags.NonPublic);
                var box = ((GameObject[])bodies.GetValue(coord.Hud.CharacterSheet))[3].GetComponentInChildren<InputField>(true);
                Assert.AreEqual("A scar.", box.text);
                box.text = "A scar, and half a sent";
                Connect("#7", "A scar.");
                Assert.AreEqual("A scar, and half a sent", box.text);
                Connect("#8", "Tall.");
                Assert.AreEqual("Tall.", box.text);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void TheSheet_OffersTipsWhereTheHairCanHaveThem()
        {
            var root = new GameObject("LooksTips");
            try
            {
                var coord = root.AddComponent<TacSimGameCoordinator>();
                coord.EnsureSubsystems();
                var sheet = coord.Hud.CharacterSheet;
                sheet.SetOpen(true);
                var bodies = typeof(TacSimCharacterSheet).GetField("_subTabBodies", BindingFlags.Instance | BindingFlags.NonPublic);
                var pane = ((GameObject[])bodies.GetValue(sheet))[0];
                var row = pane.GetComponentsInChildren<Transform>(true).Single(t => t.name == "HairTipSwatches").gameObject;
                foreach (JsonNode body in Sample()["bodies"].AsArray())
                {
                    string id = body.Str("id", string.Empty);
                    TacSimAvatarProfile.TryParseArchetype(id, out var archetype);
                    sheet.SetAvatarProfile(TacSimAvatarProfile.CreateDefault(archetype), markSynced: false);
                    Assert.AreEqual(body.Bool("tips", false), row.activeSelf, id);
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void TheSheet_ShowsBothPartsOfWhatPeopleRead_AndSavesOnlyThePlayersOwn()
        {
            var root = new GameObject("LooksParts");
            try
            {
                var coord = root.AddComponent<TacSimGameCoordinator>();
                coord.EnsureSubsystems();
                var sent = new List<string>();
                coord.OnCommandDispatched += sent.Add;
                var sheet = coord.Hud.CharacterSheet;
                sheet.SetOpen(true);
                var bodies = typeof(TacSimCharacterSheet).GetField("_subTabBodies", BindingFlags.Instance | BindingFlags.NonPublic);
                var pane = ((GameObject[])bodies.GetValue(sheet))[3];
                bool Shows(string words) => pane.GetComponentsInChildren<Text>(true).Any(t => t.text == words);
                var box = pane.GetComponentInChildren<InputField>(true);
                var save = pane.GetComponentInChildren<Button>(true);

                JsonNode look = Sample()["looks"].AsArray()[0];
                string line = look.Str("line", string.Empty);
                coord.ApplyServerAvatarPanel(JsonNode.Parse(
                    @"{ ""self_id"": ""#7"", ""self_avatar"": """ + look.Str("saved", string.Empty) + @""", ""self_line"": """ + line +
                    @""", ""self_description"": ""A scar."" }"));
                Assert.IsTrue(Shows(line));
                Assert.AreEqual("A scar.", box.text);
                Assert.IsFalse(save.interactable, "nothing to save");

                box.text = "Two scars.\n\n A limp. ";
                Assert.IsTrue(save.interactable);
                // A room view brings both parts meanwhile, and leaves the edit.
                coord.ApplyServerAvatarPanel(JsonNode.Parse(@"{ ""self_line"": ""Another line."", ""self_description"": ""A scar."" }"));
                Assert.IsTrue(Shows("Another line."));
                Assert.AreEqual("Two scars.\n\n A limp. ", box.text);
                sent.Clear();
                save.onClick.Invoke();
                CollectionAssert.AreEqual(new[] { "@desc me=Two scars. A limp." }, sent);
                Assert.IsTrue(save.interactable, "it is saved when the server says so");
                coord.ApplyServerAvatarPanel(JsonNode.Parse(@"{ ""self_description"": ""Two scars. A limp."" }"));
                Assert.IsFalse(save.interactable);

                // No look: no line. The next character starts with neither part.
                coord.ApplyServerAvatarPanel(JsonNode.Parse(@"{ ""self_line"": null }"));
                Assert.IsTrue(Shows("None, as you have no saved look."));
                sheet.ClearLookParts();
                Assert.AreEqual(string.Empty, box.text);
                Assert.IsFalse(save.interactable);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }
    }
}
