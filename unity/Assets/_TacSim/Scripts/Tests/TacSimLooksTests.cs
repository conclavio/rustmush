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
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
                UnityEngine.Object.DestroyImmediate(model);
                UnityEngine.Object.DestroyImmediate(catalog);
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
