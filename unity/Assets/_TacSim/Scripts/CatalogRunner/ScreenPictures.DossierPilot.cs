#if UNITY_EDITOR || TACSIM_CATALOG_RUNNER
using System;
using System.Linq;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;

namespace TacSim.Tests
{
    /// <summary>The dossier: the page `Pilot and look`.</summary>
    internal static partial class ScreenPictures
    {
        internal const string SavedLook = "v1:a=trooper_f;f=0;h=0;b=0;hc=1;ht=0;e=1;o=0;g=4;p=365a82;x=33ddff";
        internal const string LineOfTheGame = "Blue eyes, fair skin and dark brown hair. Wears a steel blue pressure suit and a backpack.";
        internal const string OwnWords = "Walks like someone used to low spin. Grease under the nails, a Co-op patch sewn on by hand, and a habit of reading the price board before saying hello.";
        internal const string LongWords = OwnWords + " The left glove is older than the right. Ask about it and you get the story of a jammed hatch on a cold pad, told a little differently each time, with the same ending: the hatch opened, and nobody has thrown a glove away since. Carries a pencil behind one ear and a second one somewhere else, and signs for cargo with neither.";

        private static ScreenPicture[] DossierPilotPictures() => new[]
        {
            Pilot("sheet-pilot", "Saved. This is the look others see."),
            Pilot("avatar-hair", "Two choices differ from the saved look: the hairstyle and the hair color.", stage => ALook(stage, SavedLook, LineOfTheGame, LongWords),
                InThePage(Hums), InThePage(page => page.Choices.Hair.On.onClick.Invoke()), Named("HairColor_11")),
            Pilot("avatar-gear", "Field Wear", stage => ALook(stage, "v1:a=cyber_f;f=3;h=1;b=1;hc=4;ht=9;e=2;o=1;g=63;p=365a82;x=33ddff", "Green eyes and copper hair with cyan tips, behind a cyber mask. Wears a dark street suit, a jacket and a backpack.", OwnWords),
                Named("LookGroups_gear")),
            Pilot("avatar-colors", "Solar Gold", null, Named("LookGroups_colors"), Named("Suit_7"), Named("Trim_2")),
            Pilot("look-none", "You have no saved look.", stage => ALook(stage, null, null, null)),
            Pilot("look-celeste", "Over-Cloak", stage => ALook(stage, "v1:a=celeste;f=1;h=2;b=1;hc=6;ht=0;e=8;o=4;g=8;p=365a82;x=33ddff", "Eyes like a nebula, warm skin and silver hair. Wears a dark green suit and an over-cloak.", OwnWords), Named("LookGroups_gear")),
            Pilot("look-remove", "Press again to send: removes your saved look", null, Act(TacSimDossier.RemoveLookId)),
            Pilot("self-held", "You are held aboard the Red Moth, in the custody of Bob.", stage => Condition(stage, "injured", HeldBy, blocked: "You are held aboard the Red Moth. In about 3 IC h a recovery service may negotiate your release: +sortie/extract then.")),
            Pilot("self-stranded", "Press again to send: asks a recovery service to bring you to a port.", stage => Condition(stage, "injured", @"{""kind"":""stranded"",""unit_id"":""#812"",""unit_name"":""Prospector"",""port"":""ahuna_port"",""venue"":""ahuna"",""port_name"":""Ahuna Flank""}"),
                Act(TacSimConditionRows.ExtractId)),
            Pilot("self-treated", "You are under treatment at Ceres Freeport", stage =>
            {
                Condition(stage, "incapacitated", @"{""kind"":""port"",""port"":""ceres_port"",""venue"":""ceres"",""port_name"":""Ceres Freeport""}", blocked: NotStranded);
                stage.Server.Frames["port.fleet"]["crew_status"]["treatment"] = JsonNode.Parse($@"{{""port"":""ceres_port"",""venue"":""ceres"",""port_name"":""Ceres Freeport"",""started_ic"":0,""due_ic"":{NowIc(stage) + 86_400},""medical"":false,""waiting_for_bed"":true}}");
            }),
            Pilot("license-grace", "Grace runs out in", stage => Licensed(stage, "grace", 18L * 86_400L)),
            Pilot("license-none", "Press again to send: pays 2,500 cr for 7 days (168 game days) of the prospecting license", stage => Licensed(stage, "unlicensed", null), Act(TacSimPortActs.LicenseId)),
            Pilot("license-other", "of another character of yours".ToUpperInvariant(), stage => Licensed(stage, "other_character", null, "The Freeport Registry already licenses another character of your account: one license an account.")),
        };

        private const string NotStranded = "You are not stranded: extraction is for a character left in a hull that cannot bring them home.";
        internal const string HeldBy = @"{""kind"":""captured"",""carrier_id"":""#411"",""carrier_name"":""Red Moth"",""captor_id"":""#9"",""captor_name"":""Bob"",""since_ic"":0,""extract_from_ic"":990000000}";

        /// <summary>The words are made by the last way, so the page is opened by the first one and the picked look comes after it.</summary>
        private static ScreenPicture Pilot(string id, string words, Action<ScreenStage> before = null, params Action<ScreenStage>[] ways) => new ScreenPicture
        {
            Id = id, At = "sheet Pilot", Words = words, Go = new[] { Named("Nav_Sheet") }.Concat(ways).ToArray(),
            Before = stage =>
            {
                // The other pages come from other files.
                DossierStandIn.Use();
                ALook(stage, SavedLook, LineOfTheGame, OwnWords);
                OneShip(stage);
                before?.Invoke(stage);
            },
        };

        private static Action<ScreenStage> InThePage(Action<TacSimPilotPage> way) => stage => way((TacSimPilotPage)stage.Hud.Dossier.PageOf(TacSimDossierPage.Pilot));

        /// <summary>Somebody types a word more at the end of the own words.</summary>
        private static void Hums(TacSimPilotPage page)
        {
            page.Read.Words.Input.MoveTextEnd(shift: false);
            page.Read.Words.Input.Paste(" Hums.");
        }

        private static JsonNode Text(string words) => words == null ? JsonNode.Null : JsonNode.FromString(words);

        /// <summary>The look of the player as the server holds it, and what others read.</summary>
        internal static void ALook(ScreenStage stage, string saved, string line, string own) => stage.Server.Frames["tacsim.avatar"] = RecordedPortServer.Object(
            ("self_id", JsonNode.FromString("#7")), ("self_avatar", Text(saved)), ("self_line", Text(line)), ("self_description", Text(own)), ("avatars", JsonNode.NewObject()));

        /// <summary>The samples of the fleet and of the trade are of two recorded worlds, and name two ships. Here both are the Salt Moth.</summary>
        private static void OneShip(ScreenStage stage)
        {
            var ship = stage.Server.Frames["port.trade"]["ship"];
            stage.Server.Frames["port.fleet"] = JsonNode.Parse(stage.Server.Frames["port.fleet"].ToJson().Replace("Passenger Moth", ship.Str("hull_name")).Replace("#449", ship.Str("hull_id")));
        }

        private static long NowIc(ScreenStage stage) => stage.Server.Frames["port.fleet"].Long("now_ic");

        internal static void Condition(ScreenStage stage, string condition, string location, string blocked = null)
        {
            var crew = stage.Server.Frames["port.fleet"]["crew_status"];
            crew["condition"] = JsonNode.FromString(condition);
            crew["location"] = JsonNode.Parse(location);
            crew["can_extract"] = JsonNode.FromBool(blocked == null);
            crew["extract_blocked_text"] = Text(blocked);
        }

        internal static void Licensed(ScreenStage stage, string status, long? left, string blocked = null)
        {
            var license = stage.Server.Frames["port.operations"]["license"];
            license["status"] = JsonNode.FromString(status);
            license["authorized"] = JsonNode.FromBool(status == "grace");
            license["remaining_ic_secs"] = left is { } secs ? JsonNode.FromLong(secs) : JsonNode.Null;
            license["can_buy"] = JsonNode.FromBool(blocked == null);
            license["buy_blocked_text"] = Text(blocked);
        }
    }
}
#endif
