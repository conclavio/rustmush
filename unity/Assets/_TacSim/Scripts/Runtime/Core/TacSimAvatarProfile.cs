using System;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace TacSim.Core
{
    [Flags]
    public enum AvatarGearFlags
    {
        None = 0,
        Headgear = 1 << 0,     // Helmet (Trooper), Cyber Mask (Street Fighter), Hood (Astra)
        Visor = 1 << 1,        // Helmet/Mask Visor Glass, or Alt Head Accessory (Astra)
        Backpack = 1 << 2,     // Tactical Pack (Trooper, Street Fighter)
        OuterLayer = 1 << 3,   // Jacket (Street Fighter), Scarf (Astra), Over-Cloak (Celeste)
        Accessories = 1 << 4,  // Earrings (Trooper F / SF F), Belts & Bracers (SF), Head Ornament (Astra)
        Weathered = 1 << 5     // Field-worn dirt / battle wear shader mask (Trooper, SF)
    }

    public readonly struct AvatarColorSwatch
    {
        public readonly string Name;
        public readonly string Hex;
        public readonly Color Color;

        public AvatarColorSwatch(string name, string hex)
        {
            Name = name;
            Hex = hex;
            Color = ColorUtility.TryParseHtmlString("#" + hex, out Color c) ? c : Color.white;
        }
    }

    /// <summary>
    /// Canonical 3D character appearance profile synchronized across Unity, Web 3D,
    /// and the Rust server (`+avatar/set` / `tacsim.avatar` panel feed).
    /// Wire format: `v1:a=astra;f=0;h=2;b=1;hc=5;ht=0;e=1;o=2;g=16;p=365a82;x=33ddff`
    /// </summary>
    [Serializable]
    public sealed class TacSimAvatarProfile : IEquatable<TacSimAvatarProfile>
    {
        public const string PrefLastAvatarSpec = "TacSim.LastAvatarSpec";
        public const string PrefLastAvatarPreset = "TacSim.LastAvatarPreset";
        public const int MaxHairColorIndex = 11;
        public const int MaxHairTipIndex = 12;
        public const int MaxEyeIndex = 11;
        public const int MaxOutfitIndex = 5;
        public const int MaxGearMask = 63;

        public PlayerAvatarPreset Archetype = PlayerAvatarPreset.StellarTrooperFemale;
        public int Face;
        public int Hair;
        public int Bangs;
        public int HairColor = 1;
        public int HairTip; // 0 = match root, 1..12 = HairSwatches[HairTip - 1]
        public int Eyes = 1;
        public int Outfit;
        public AvatarGearFlags Gear = AvatarGearFlags.Backpack;
        public string PrimaryHex = "365a82";
        public string AccentHex = "33ddff";

        public static readonly AvatarColorSwatch[] HairSwatches =
        {
            new AvatarColorSwatch("Obsidian", "17171c"),
            new AvatarColorSwatch("Espresso", "38261e"),
            new AvatarColorSwatch("Chestnut", "69422b"),
            new AvatarColorSwatch("Auburn", "8d2d22"),
            new AvatarColorSwatch("Copper", "c8622a"),
            new AvatarColorSwatch("Blonde", "d9b772"),
            new AvatarColorSwatch("Silver", "aeb6c4"),
            new AvatarColorSwatch("Frost", "e8eef6"),
            new AvatarColorSwatch("Cyan", "2ad2e8"),
            new AvatarColorSwatch("Cobalt", "2b5be0"),
            new AvatarColorSwatch("Violet", "9b48e8"),
            new AvatarColorSwatch("Crimson", "d92b5a")
        };

        public static readonly string[] EyeNames =
        {
            "Brown", "Blue", "Green", "Gray", "Amber", "Violet",
            "Crimson", "Arcane", "Cosmic Nova", "Cosmic Nebula", "Cosmic Eclipse", "Cyber Synth"
        };

        // No swatch and no outfit is named for a fleet, a side or a rank: a look tells none of them (Q-53-18).
        public static readonly string[] OutfitNames =
        {
            "Standard", "Stealth Dark", "Deep Blue", "Crimson", "Emerald", "Custom Trim"
        };

        /// <summary>The suit color of every outfit but the last, which takes the player's own.</summary>
        public static readonly string[] OutfitHexes = { "365a82", "242a34", "264c8f", "8f2a36", "2d6448" };
        private const string PlainTrimHex = "b6cadc";
        private static readonly string[] SkinHexes = { "e2baa0", "c99676", "8d5b3e" };

        public static readonly AvatarColorSwatch[] PrimarySwatches =
        {
            new AvatarColorSwatch("Slate Blue", "365a82"),
            new AvatarColorSwatch("Carbon Black", "222832"),
            new AvatarColorSwatch("Orbital White", "cfd8e3"),
            new AvatarColorSwatch("Deep Crimson", "9c2b34"),
            new AvatarColorSwatch("Moss Green", "3e5e46"),
            new AvatarColorSwatch("Cobalt Core", "26498c"),
            new AvatarColorSwatch("Amethyst", "5d3880"),
            new AvatarColorSwatch("Rust Amber", "9b5b2a")
        };

        public static readonly AvatarColorSwatch[] AccentSwatches =
        {
            new AvatarColorSwatch("Ice Cyan", "33ddff"),
            new AvatarColorSwatch("Mint Signal", "38f09c"),
            new AvatarColorSwatch("Solar Gold", "ffbb38"),
            new AvatarColorSwatch("Plasma Red", "ff4655"),
            new AvatarColorSwatch("Neon Violet", "be64ff"),
            new AvatarColorSwatch("Azure Pulse", "4d8cff"),
            new AvatarColorSwatch("Laser Lime", "a4f038"),
            new AvatarColorSwatch("Arctic White", "e8f5ff")
        };

        public static TacSimAvatarProfile CreateDefault(PlayerAvatarPreset archetype = PlayerAvatarPreset.StellarTrooperFemale)
        {
            return new TacSimAvatarProfile
            {
                Archetype = archetype,
                Face = 0,
                Hair = archetype == PlayerAvatarPreset.StellarTrooperMale ? 7 : 0,
                Bangs = 0,
                HairColor = 1,
                HairTip = 0,
                Eyes = 1,
                Outfit = 0,
                Gear = GetDefaultGear(archetype),
                PrimaryHex = "365a82",
                AccentHex = "33ddff"
            };
        }

        public static AvatarGearFlags GetDefaultGear(PlayerAvatarPreset archetype)
        {
            switch (archetype)
            {
                case PlayerAvatarPreset.StellarTrooperMale:
                case PlayerAvatarPreset.StellarTrooperFemale:
                    return AvatarGearFlags.Backpack;
                case PlayerAvatarPreset.CyberpunkStreetFighterMale:
                case PlayerAvatarPreset.CyberpunkStreetFighterFemale:
                    return AvatarGearFlags.Backpack | AvatarGearFlags.OuterLayer | AvatarGearFlags.Accessories;
                case PlayerAvatarPreset.StellarGirlAstra:
                    return AvatarGearFlags.Accessories;
                case PlayerAvatarPreset.StellarGirlCeleste:
                    return AvatarGearFlags.OuterLayer;
                default:
                    return AvatarGearFlags.Backpack;
            }
        }

        public static string GetArchetypeWireId(PlayerAvatarPreset archetype)
        {
            switch (archetype)
            {
                case PlayerAvatarPreset.StellarTrooperMale: return "trooper_m";
                case PlayerAvatarPreset.StellarTrooperFemale: return "trooper_f";
                case PlayerAvatarPreset.CyberpunkStreetFighterMale: return "cyber_m";
                case PlayerAvatarPreset.CyberpunkStreetFighterFemale: return "cyber_f";
                case PlayerAvatarPreset.StellarGirlAstra: return "astra";
                case PlayerAvatarPreset.StellarGirlCeleste: return "celeste";
                default: return "trooper_f";
            }
        }

        public static string GetArchetypeLabel(PlayerAvatarPreset archetype)
        {
            switch (archetype)
            {
                case PlayerAvatarPreset.StellarTrooperMale: return "Trooper (M)";
                case PlayerAvatarPreset.StellarTrooperFemale: return "Trooper (F)";
                case PlayerAvatarPreset.CyberpunkStreetFighterMale: return "Street Fighter (M)";
                case PlayerAvatarPreset.CyberpunkStreetFighterFemale: return "Street Fighter (F)";
                case PlayerAvatarPreset.StellarGirlAstra: return "Astra";
                case PlayerAvatarPreset.StellarGirlCeleste: return "Celeste";
                default: return "Trooper (F)";
            }
        }

        public static bool TryParseArchetype(string raw, out PlayerAvatarPreset archetype)
        {
            archetype = PlayerAvatarPreset.StellarTrooperFemale;
            if (string.IsNullOrWhiteSpace(raw)) return false;
            switch (raw.Trim().ToLowerInvariant())
            {
                case "trooper_m":
                case "stellar_trooper_m":
                case "0":
                    archetype = PlayerAvatarPreset.StellarTrooperMale;
                    return true;
                case "trooper_f":
                case "stellar_trooper_f":
                case "1":
                    archetype = PlayerAvatarPreset.StellarTrooperFemale;
                    return true;
                case "cyber_m":
                case "street_fighter_m":
                case "2":
                    archetype = PlayerAvatarPreset.CyberpunkStreetFighterMale;
                    return true;
                case "cyber_f":
                case "street_fighter_f":
                case "3":
                    archetype = PlayerAvatarPreset.CyberpunkStreetFighterFemale;
                    return true;
                case "astra":
                case "stellar_girl_astra":
                case "4":
                    archetype = PlayerAvatarPreset.StellarGirlAstra;
                    return true;
                case "celeste":
                case "stellar_girl_celeste":
                case "5":
                    archetype = PlayerAvatarPreset.StellarGirlCeleste;
                    return true;
                default:
                    return false;
            }
        }

        public static int GetMaxFaceIndex(PlayerAvatarPreset archetype)
        {
            switch (archetype)
            {
                case PlayerAvatarPreset.StellarTrooperMale: return 5;
                case PlayerAvatarPreset.StellarTrooperFemale:
                case PlayerAvatarPreset.CyberpunkStreetFighterMale: return 2;
                case PlayerAvatarPreset.CyberpunkStreetFighterFemale: return 4;
                case PlayerAvatarPreset.StellarGirlAstra:
                case PlayerAvatarPreset.StellarGirlCeleste: return 1;
                default: return 2;
            }
        }

        public static int GetMaxHairIndex(PlayerAvatarPreset archetype)
        {
            switch (archetype)
            {
                case PlayerAvatarPreset.StellarTrooperMale: return 7;
                case PlayerAvatarPreset.StellarGirlAstra: return 3;
                default: return 2;
            }
        }

        public static int GetMaxBangsIndex(PlayerAvatarPreset archetype)
        {
            switch (archetype)
            {
                case PlayerAvatarPreset.StellarTrooperMale: return 0;
                case PlayerAvatarPreset.CyberpunkStreetFighterMale: return 3;
                default: return 1;
            }
        }

        /// <summary>Whether the tips of the hair can have a color of their own. Two of the bodies have hair of one color.</summary>
        public static bool HasHairTips(PlayerAvatarPreset archetype) =>
            archetype != PlayerAvatarPreset.StellarGirlAstra && archetype != PlayerAvatarPreset.StellarGirlCeleste;

        public static string GetFaceLabel(PlayerAvatarPreset archetype, int face)
        {
            switch (archetype)
            {
                case PlayerAvatarPreset.StellarTrooperMale:
                {
                    string[] labels = { "Face 1, fair skin", "Face 1, warm skin", "Face 1, deep skin", "Face 2, fair skin", "Face 2, warm skin", "Face 2, deep skin" };
                    return labels[Mathf.Clamp(face, 0, labels.Length - 1)];
                }
                case PlayerAvatarPreset.StellarTrooperFemale:
                {
                    string[] labels = { "Fair skin", "Warm skin", "Deep skin" };
                    return labels[Mathf.Clamp(face, 0, labels.Length - 1)];
                }
                case PlayerAvatarPreset.CyberpunkStreetFighterMale:
                {
                    string[] labels = { "Classic", "Rugged", "Chiseled" };
                    return labels[Mathf.Clamp(face, 0, labels.Length - 1)];
                }
                case PlayerAvatarPreset.CyberpunkStreetFighterFemale:
                {
                    string[] labels = { "Face 1", "Face 2", "Face 3", "Face 4", "Face 5" };
                    return labels[Mathf.Clamp(face, 0, labels.Length - 1)];
                }
                case PlayerAvatarPreset.StellarGirlAstra:
                    return face == 1 ? "Circuit glow" : "Standard";
                case PlayerAvatarPreset.StellarGirlCeleste:
                    return face == 1 ? "Warm skin" : "Standard";
                default:
                    return $"Face {face + 1}";
            }
        }

        public static string GetHairLabel(PlayerAvatarPreset archetype, int hair)
        {
            switch (archetype)
            {
                case PlayerAvatarPreset.StellarTrooperMale:
                {
                    string[] labels = { "Buzzcut", "Short Crop", "Tactical Fade", "Wavy Sweep", "Dreadlocks", "Spiked", "Slick Back", "Medium Tousled" };
                    return labels[Mathf.Clamp(hair, 0, labels.Length - 1)];
                }
                case PlayerAvatarPreset.StellarGirlAstra:
                {
                    string[] labels = { "Short Cut", "Shoulder Mid", "Long Flow", "High Ponytail" };
                    return labels[Mathf.Clamp(hair, 0, labels.Length - 1)];
                }
                default:
                    return $"Style {hair + 1}";
            }
        }

        public static string GetBangsLabel(PlayerAvatarPreset archetype, int bangs)
        {
            if (GetMaxBangsIndex(archetype) == 0) return "N/A";
            if (bangs <= 0) return "Off";
            return GetMaxBangsIndex(archetype) > 1 ? $"Bangs {bangs}" : "On";
        }

        public static string GetGearLabel(PlayerAvatarPreset archetype, AvatarGearFlags flag)
        {
            switch (flag)
            {
                case AvatarGearFlags.Headgear:
                    if (archetype == PlayerAvatarPreset.StellarTrooperMale || archetype == PlayerAvatarPreset.StellarTrooperFemale) return "Helmet";
                    if (archetype == PlayerAvatarPreset.CyberpunkStreetFighterMale || archetype == PlayerAvatarPreset.CyberpunkStreetFighterFemale) return "Cyber Mask";
                    if (archetype == PlayerAvatarPreset.StellarGirlAstra) return "Hood";
                    return null;
                case AvatarGearFlags.Visor:
                    if (archetype == PlayerAvatarPreset.StellarTrooperMale || archetype == PlayerAvatarPreset.StellarTrooperFemale) return "Visor Glass";
                    if (archetype == PlayerAvatarPreset.CyberpunkStreetFighterMale || archetype == PlayerAvatarPreset.CyberpunkStreetFighterFemale) return "Mask Glass";
                    if (archetype == PlayerAvatarPreset.StellarGirlAstra) return "Alt Ornament";
                    return null;
                case AvatarGearFlags.Backpack:
                    if (archetype == PlayerAvatarPreset.StellarGirlAstra || archetype == PlayerAvatarPreset.StellarGirlCeleste) return null;
                    return "Backpack";
                case AvatarGearFlags.OuterLayer:
                    if (archetype == PlayerAvatarPreset.CyberpunkStreetFighterMale || archetype == PlayerAvatarPreset.CyberpunkStreetFighterFemale) return "Jacket";
                    if (archetype == PlayerAvatarPreset.StellarGirlAstra) return "Scarf";
                    if (archetype == PlayerAvatarPreset.StellarGirlCeleste) return "Over-Cloak";
                    return null;
                case AvatarGearFlags.Accessories:
                    if (archetype == PlayerAvatarPreset.StellarTrooperFemale) return "Earrings";
                    if (archetype == PlayerAvatarPreset.CyberpunkStreetFighterMale) return "Belts & Bracers";
                    if (archetype == PlayerAvatarPreset.CyberpunkStreetFighterFemale) return "Belts & Earrings";
                    if (archetype == PlayerAvatarPreset.StellarGirlAstra) return "Head Ornament";
                    return null;
                case AvatarGearFlags.Weathered:
                    if (archetype == PlayerAvatarPreset.StellarGirlAstra || archetype == PlayerAvatarPreset.StellarGirlCeleste) return null;
                    return "Field Wear";
                default:
                    return null;
            }
        }

        /// <summary>The gear that this body can wear. The server saves no other.</summary>
        private static AvatarGearFlags GearMask(PlayerAvatarPreset archetype)
        {
            var mask = AvatarGearFlags.None;
            foreach (AvatarGearFlags flag in Enum.GetValues(typeof(AvatarGearFlags)))
                if (GetGearLabel(archetype, flag) != null) mask |= flag;
            return mask;
        }

        public bool HasGear(AvatarGearFlags flag) => (Gear & flag) != 0;

        public void SetGear(AvatarGearFlags flag, bool enabled)
        {
            if (enabled) Gear |= flag;
            else Gear &= ~flag;
        }

        public void ClampForArchetype()
        {
            Face = Mathf.Clamp(Face, 0, GetMaxFaceIndex(Archetype));
            Hair = Mathf.Clamp(Hair, 0, GetMaxHairIndex(Archetype));
            Bangs = Mathf.Clamp(Bangs, 0, GetMaxBangsIndex(Archetype));
            HairColor = Mathf.Clamp(HairColor, 0, MaxHairColorIndex);
            HairTip = Mathf.Clamp(HairTip, 0, MaxHairTipIndex);
            Eyes = Mathf.Clamp(Eyes, 0, MaxEyeIndex);
            Outfit = Mathf.Clamp(Outfit, 0, MaxOutfitIndex);
            Gear &= GearMask(Archetype);
            PrimaryHex = SanitizeHex6(PrimaryHex, "365a82");
            AccentHex = SanitizeHex6(AccentHex, "33ddff");
        }

        public TacSimAvatarProfile Clone()
        {
            return new TacSimAvatarProfile
            {
                Archetype = Archetype,
                Face = Face,
                Hair = Hair,
                Bangs = Bangs,
                HairColor = HairColor,
                HairTip = HairTip,
                Eyes = Eyes,
                Outfit = Outfit,
                Gear = Gear,
                PrimaryHex = PrimaryHex,
                AccentHex = AccentHex
            };
        }

        public void SwitchArchetype(PlayerAvatarPreset next)
        {
            if (Archetype == next) return;
            Archetype = next;
            Gear = GetDefaultGear(next);
            if (next == PlayerAvatarPreset.StellarTrooperMale && Hair == 0)
                Hair = 7;
            ClampForArchetype();
        }

        public void Randomize(System.Random rng = null)
        {
            rng = rng ?? new System.Random();
            Face = rng.Next(0, GetMaxFaceIndex(Archetype) + 1);
            Hair = rng.Next(0, GetMaxHairIndex(Archetype) + 1);
            Bangs = rng.Next(0, GetMaxBangsIndex(Archetype) + 1);
            HairColor = rng.Next(0, MaxHairColorIndex + 1);
            HairTip = rng.Next(0, 4) == 0 ? rng.Next(1, MaxHairTipIndex + 1) : 0;
            Eyes = rng.Next(0, MaxEyeIndex + 1);
            Outfit = rng.Next(0, MaxOutfitIndex + 1);
            Gear = GetDefaultGear(Archetype);
            if (GetGearLabel(Archetype, AvatarGearFlags.Headgear) != null && rng.Next(0, 3) == 0)
                SetGear(AvatarGearFlags.Headgear, true);
            if (GetGearLabel(Archetype, AvatarGearFlags.Visor) != null && HasGear(AvatarGearFlags.Headgear))
                SetGear(AvatarGearFlags.Visor, rng.Next(0, 2) == 0);
            if (GetGearLabel(Archetype, AvatarGearFlags.OuterLayer) != null)
                SetGear(AvatarGearFlags.OuterLayer, rng.Next(0, 3) != 0);
            if (GetGearLabel(Archetype, AvatarGearFlags.Accessories) != null)
                SetGear(AvatarGearFlags.Accessories, rng.Next(0, 2) == 0);
            PrimaryHex = PrimarySwatches[rng.Next(0, PrimarySwatches.Length)].Hex;
            AccentHex = AccentSwatches[rng.Next(0, AccentSwatches.Length)].Hex;
            ClampForArchetype();
        }

        public Color GetHairRootColor() => HairSwatches[Mathf.Clamp(HairColor, 0, HairSwatches.Length - 1)].Color;

        public Color GetHairTipColor()
        {
            if (HairTip <= 0 || !HasHairTips(Archetype)) return GetHairRootColor();
            return HairSwatches[Mathf.Clamp(HairTip - 1, 0, HairSwatches.Length - 1)].Color;
        }

        private bool OwnColors => Outfit >= OutfitHexes.Length;
        public string SuitHex => OwnColors ? PrimaryHex : OutfitHexes[Outfit];
        /// <summary>The plates of the suit: pale steel, or the player's own second color with the last outfit.</summary>
        public string TrimHex => OwnColors ? AccentHex : PlainTrimHex;
        /// <summary>Astra's second face has circuits on it, and not another tone.</summary>
        public string SkinHex => SkinHexes[Archetype == PlayerAvatarPreset.StellarGirlAstra ? 0 : Face % SkinHexes.Length];
        /// <summary>Two of the packs have bangs for their third hairstyle alone.</summary>
        public bool ShowsBangs => Bangs > 0 && (Hair == 2 ||
            (Archetype != PlayerAvatarPreset.StellarTrooperFemale && Archetype != PlayerAvatarPreset.CyberpunkStreetFighterFemale));

        public Color GetSuitColor() => ParseHexColor(SuitHex, new Color(0.21f, 0.35f, 0.51f));
        public Color GetTrimColor() => ParseHexColor(TrimHex, Color.white);
        public Color GetSkinColor() => ParseHexColor(SkinHex, Color.white);
        public Color GetAccentColor() => ParseHexColor(AccentHex, new Color(0.20f, 0.87f, 1.0f));

        public string ToWireSpec()
        {
            ClampForArchetype();
            var sb = new StringBuilder(96);
            sb.Append("v1:a=").Append(GetArchetypeWireId(Archetype))
              .Append(";f=").Append(Face)
              .Append(";h=").Append(Hair)
              .Append(";b=").Append(Bangs)
              .Append(";hc=").Append(HairColor)
              .Append(";ht=").Append(HairTip)
              .Append(";e=").Append(Eyes)
              .Append(";o=").Append(Outfit)
              .Append(";g=").Append((int)Gear & MaxGearMask)
              .Append(";p=").Append(PrimaryHex)
              .Append(";x=").Append(AccentHex);
            return sb.ToString();
        }

        private static bool TryIndex(string raw, int max, out int? index)
        {
            bool ok = int.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out int value) && value <= max;
            index = value;
            return ok;
        }

        /// <summary>Reads a look by the server's own rules: what it refuses is refused here.</summary>
        public static bool TryParse(string raw, out TacSimAvatarProfile profile)
        {
            profile = null;
            if (string.IsNullOrWhiteSpace(raw)) return false;
            string trimmed = raw.Trim();
            if (trimmed.Length > 160) return false;

            string body = trimmed;
            if (body.StartsWith("v1:", StringComparison.Ordinal))
                body = body.Substring(3);
            else if (body.IndexOf(':') >= 0)
                return false;

            PlayerAvatarPreset? arch = null;
            int? face = null, hair = null, bangs = null, hc = null, ht = null, eyes = null, outfit = null, gear = null;
            string pHex = null, xHex = null;

            string[] parts = body.Split(';');
            for (int i = 0; i < parts.Length; i++)
            {
                string part = parts[i].Trim();
                if (part.Length == 0) continue;
                int eq = part.IndexOf('=');
                if (eq <= 0 || eq >= part.Length - 1) return false;
                string key = part.Substring(0, eq).Trim().ToLowerInvariant();
                string val = part.Substring(eq + 1).Trim();
                switch (key)
                {
                    case "a":
                    case "archetype":
                        if (!TryParseArchetype(val, out PlayerAvatarPreset parsedArch)) return false;
                        arch = parsedArch;
                        break;
                    case "f":
                    case "face":
                        if (!TryIndex(val, 5, out face)) return false;
                        break;
                    case "h":
                    case "hair":
                        if (!TryIndex(val, 7, out hair)) return false;
                        break;
                    case "b":
                    case "bangs":
                        if (!TryIndex(val, 3, out bangs)) return false;
                        break;
                    case "hc":
                    case "hair_color":
                        if (!TryIndex(val, MaxHairColorIndex, out hc)) return false;
                        break;
                    case "ht":
                    case "hair_tip":
                        if (!TryIndex(val, MaxHairTipIndex, out ht)) return false;
                        break;
                    case "e":
                    case "eyes":
                        if (!TryIndex(val, MaxEyeIndex, out eyes)) return false;
                        break;
                    case "o":
                    case "outfit":
                        if (!TryIndex(val, MaxOutfitIndex, out outfit)) return false;
                        break;
                    case "g":
                    case "gear":
                        if (!TryIndex(val, MaxGearMask, out gear)) return false;
                        break;
                    case "p":
                    case "primary":
                        pHex = SanitizeHex6(val, null);
                        if (pHex == null) return false;
                        break;
                    case "x":
                    case "accent":
                        xHex = SanitizeHex6(val, null);
                        if (xHex == null) return false;
                        break;
                    default:
                        return false;
                }
            }

            var resolved = CreateDefault(arch ?? PlayerAvatarPreset.StellarTrooperFemale);
            if (face > GetMaxFaceIndex(resolved.Archetype) || hair > GetMaxHairIndex(resolved.Archetype) ||
                bangs > GetMaxBangsIndex(resolved.Archetype))
                return false;
            if (face.HasValue) resolved.Face = face.Value;
            if (hair.HasValue) resolved.Hair = hair.Value;
            if (bangs.HasValue) resolved.Bangs = bangs.Value;
            if (hc.HasValue) resolved.HairColor = hc.Value;
            if (ht.HasValue) resolved.HairTip = ht.Value;
            if (eyes.HasValue) resolved.Eyes = eyes.Value;
            if (outfit.HasValue) resolved.Outfit = outfit.Value;
            if (gear.HasValue) resolved.Gear = (AvatarGearFlags)gear.Value;
            if (!string.IsNullOrEmpty(pHex)) resolved.PrimaryHex = pHex;
            if (!string.IsNullOrEmpty(xHex)) resolved.AccentHex = xHex;
            resolved.ClampForArchetype();
            profile = resolved;
            return true;
        }

        /// <summary>The login answer names a character 7, and every later frame names the same one #7.</summary>
        internal static string ScopedPrefKey(string baseKey, string characterId)
        {
            if (string.IsNullOrWhiteSpace(characterId)) return baseKey;
            string clean = characterId.Trim();
            var sb = new System.Text.StringBuilder(baseKey.Length + clean.Length + 1);
            sb.Append(baseKey).Append('.');
            if (char.IsDigit(clean[0])) sb.Append('#');
            for (int i = 0; i < clean.Length; i++)
            {
                char ch = clean[i];
                if (char.IsLetterOrDigit(ch) || ch == '_' || ch == '-' || ch == '#')
                    sb.Append(ch);
            }
            return sb.ToString();
        }

        public static TacSimAvatarProfile LoadLocalOrDefault(
            PlayerAvatarPreset fallbackPreset = PlayerAvatarPreset.StellarTrooperFemale,
            string characterId = null)
        {
            if (Application.isPlaying)
            {
                // Review B-166: Scope avatar persistence by character ID so Character A's saved look
                // never leaks onto Character B after logout or character switch.
                string specKey = ScopedPrefKey(PrefLastAvatarSpec, characterId);
                string presetKey = ScopedPrefKey(PrefLastAvatarPreset, characterId);
                string savedSpec = PlayerPrefs.GetString(specKey, string.Empty);
                if (!string.IsNullOrEmpty(savedSpec) && TryParse(savedSpec, out var parsed))
                    return parsed;

                if (PlayerPrefs.HasKey(presetKey))
                {
                    int savedInt = PlayerPrefs.GetInt(presetKey, (int)fallbackPreset);
                    if (savedInt >= 0 && savedInt <= (int)PlayerAvatarPreset.StellarGirlCeleste)
                        return CreateDefault((PlayerAvatarPreset)savedInt);
                }
            }
            return CreateDefault(fallbackPreset);
        }

        /// <summary>A look is saved for this character: every one of them came from the server or went to it.</summary>
        public static bool HasLocal(string characterId) =>
            Application.isPlaying && PlayerPrefs.HasKey(ScopedPrefKey(PrefLastAvatarSpec, characterId));

        public void SaveLocal(string characterId = null)
        {
            if (!Application.isPlaying) return;
            PlayerPrefs.SetString(ScopedPrefKey(PrefLastAvatarSpec, characterId), ToWireSpec());
            PlayerPrefs.SetInt(ScopedPrefKey(PrefLastAvatarPreset, characterId), (int)Archetype);
            PlayerPrefs.Save();
        }

        /// <summary>Forgets the saved look, and the pick that the login window would send again.</summary>
        public static void ClearLocal(string characterId = null)
        {
            if (!Application.isPlaying) return;
            PlayerPrefs.DeleteKey(ScopedPrefKey(PrefLastAvatarSpec, characterId));
            PlayerPrefs.DeleteKey(ScopedPrefKey(PrefLastAvatarPreset, characterId));
            PlayerPrefs.DeleteKey(PrefLastAvatarSpec);
            PlayerPrefs.DeleteKey(PrefLastAvatarPreset);
            PlayerPrefs.Save();
        }

        public static string SanitizeHex6(string raw, string fallback)
        {
            if (string.IsNullOrWhiteSpace(raw)) return fallback;
            string s = raw.Trim();
            if (s.StartsWith("#", StringComparison.Ordinal)) s = s.Substring(1);
            if (s.Length != 6) return fallback;
            for (int i = 0; i < 6; i++)
            {
                char c = s[i];
                bool ok = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
                if (!ok) return fallback;
            }
            return s.ToLowerInvariant();
        }

        private static Color ParseHexColor(string hex, Color fallback)
        {
            string clean = SanitizeHex6(hex, null);
            if (clean != null && ColorUtility.TryParseHtmlString("#" + clean, out Color c))
                return c;
            return fallback;
        }

        public bool Equals(TacSimAvatarProfile other)
        {
            if (other == null) return false;
            return string.Equals(ToWireSpec(), other.ToWireSpec(), StringComparison.Ordinal);
        }

        public override bool Equals(object obj) => Equals(obj as TacSimAvatarProfile);
        public override int GetHashCode() => ToWireSpec().GetHashCode();
    }
}
