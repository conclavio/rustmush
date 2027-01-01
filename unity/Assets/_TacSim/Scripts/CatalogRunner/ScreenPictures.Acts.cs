#if UNITY_EDITOR || TACSIM_CATALOG_RUNNER
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;

namespace TacSim.Tests
{
    /// <summary>The pictures of the quick bar and the notices.</summary>
    internal static partial class ScreenPictures
    {
        // A method, since the order of static fields over two files is not defined.
        private static ScreenPicture[] ActPictures() => new[]
        {
            new ScreenPicture { Id = "main-quick-full", At = "StationWalk", Words = "Recover rig 1", Before = AFullBar, Go = Ways(ARigIsOut) },
            new ScreenPicture { Id = "main-update", At = "StationWalk", Words = "Update · 84 MB · built Dec 29", Go = Ways(NewClient) },
            new ScreenPicture
            {
                Id = "main-update-armed", At = "StationWalk", Words = "Press again: downloads 84 MB, then closes and restarts the game.",
                Go = Ways(NewClient, Named("UpdateFace")),
            },
            new ScreenPicture
            {
                Id = "main-update-failed", At = "StationWalk", Words = "SHA-256 checksum mismatch",
                Go = Ways(NewClient, stage => stage.Hud.ShowUpdateEnd(ClientUpdateEnd.Failed, "SHA-256 checksum mismatch — aborted update for safety.")),
            },

            // ---- Orders that are not filed, and the player goes ----
            new ScreenPicture { Id = "esc-orders", At = "menu", Words = "3 orders are not filed", Go = Ways(ThreeOrders, Named("Nav_Menu")) },
            new ScreenPicture
            {
                // The ship is under way, and another one of the player has orders too.
                Id = "esc-orders-armed", Room = "underWay", Before = OnTheFirstLeg, At = "menu", Words = "A ship under way flies on by herself. 3 orders are not filed, 2 of them for the Passenger Moth, and will be lost.",
                Go = Ways(stage =>
                {
                    var draft = stage.Hud.PlanDraft;
                    // The plan may not have been read yet.
                    draft.OfShip("#200", "Salt Moth");
                    draft.OfShip("#449", "Passenger Moth");
                    draft.Add("Orders", new[] { "+ship/order buy metals 20", "+ship/order depart ceres" });
                    draft.OfShip("#200", "Salt Moth");
                    draft.Add("Orders", new[] { "+ship/order sell metals all" });
                }, Named("Nav_Menu"), Named("Menu_Quit")),
            },
            new ScreenPicture
            {
                Id = "update-orders-armed", At = "StationWalk", Words = "Press again: downloads 84 MB, then closes and restarts the game. 3 orders are not filed and will be lost.",
                Go = Ways(ThreeOrders, NewClient, Named("UpdateFace")),
            },
            new ScreenPicture { Id = "update-orders-ready", At = "StationWalk", Words = TacSimUpdateChip.HeldBack, Go = Ways(ThreeOrders, NewClient, stage => stage.Hud.ShowUpdateReady()) },
        };

        private static void ThreeOrders(ScreenStage stage) => stage.Hud.PlanDraft.Add("Orders", new[] { "+ship/order buy metals 20", "+ship/order depart stickney", "+ship/order sell metals all" });

        /// <summary>The server has a newer client, and this one can take its place. A picture asks nobody over the network.</summary>
        internal static void NewClient(ScreenStage stage)
        {
            stage.Hud.UpdateChip.CanSwap = () => true;
            stage.Hud.ShowClientUpdateAvailable(NewerClient());
        }

        internal static ClientUpdateCheckResult NewerClient(string commit = "99aa11bb2", long bytes = 88_000_000, string built = "2026-12-29T18:04:00Z") => new ClientUpdateCheckResult
        {
            CheckedOk = true, HasUpdateAvailable = true, LocalCommit = "0463442b8", RemoteCommit = commit,
            LatestEntry = new ClientReleaseEntry { Target = "windows-x64", Commit = commit, SizeBytes = bytes, BuiltAtUtc = built, DownloadUrl = $"https://example.test/{commit}.zip" },
        };

        /// <summary>
        /// As much as the game puts into the bar of one room, in the Exchange Hall: the way to the next step, a quest that is done, a
        /// rig that waits on a landing site, the license and the lease, and the three acts that are always there.
        /// </summary>
        internal static void AFullBar(ScreenStage stage) => stage.Server.Frames["tacsim.quests"] = JsonNode.Parse(@"{""schema"":1,""available"":[],""completed"":[],""active"":[
            {""key"":""tacsim.quests.guided_onboarding/quest.guide_02_provisions_fuel"",""title"":""Stock the Locker and Tanks"",""category"":""guided"",""turn_in_name"":""Ilse Oduya-Brandt"",""next_step"":""Buy at least 5 t of propellant"",
             ""next_room_entry"":""room.c08_chandlery"",""next_room_name"":""Co-op Chandlery"",""checkpoints"":[
             {""id"":""look"",""title"":""Look over the Chandlery"",""room_entry"":""room.c08_chandlery"",""room_name"":""Co-op Chandlery"",""checked"":false,""live_ready"":false}]},
            {""key"":""tacsim.quests.first_steps/quest.samples"",""title"":""A Load of Assay Samples for Ceres"",""category"":""optional"",""turn_in_name"":""Ilse Oduya-Brandt"",""turn_in_here"":true,""ready_to_finish"":true,
             ""can_finish_now"":true,""finish_cmd"":""+quest/finish #18=samples"",""checkpoints"":[]},
            {""key"":""tacsim.quests.first_steps/quest.fit_out"",""title"":""Fit out for the field"",""category"":""optional"",""checkpoints"":[
             {""id"":""license"",""title"":""Buy a prospecting license"",""checked"":false,""live_ready"":false,""objective"":{""kind"":""prospecting_license""}},
             {""id"":""rig"",""title"":""Lease a rig"",""checked"":false,""live_ready"":false,""objective"":{""kind"":""rig_aboard""}}]},
            {""key"":""tacsim.quests.first_steps/quest.dig"",""title"":""Mine a landing site"",""category"":""optional"",""checkpoints"":[
             {""id"":""mine"",""title"":""Mine 1 t of carbon ore"",""checked"":true,""live_ready"":true,""objective"":{""kind"":""surface_mine"",""commodity"":""carbon_ore""}},
             {""id"":""recover"",""title"":""Recover the rig"",""checked"":false,""live_ready"":false}]}]}");

        /// <summary>The captain heard it aboard, and it holds ashore.</summary>
        internal static void ARigIsOut(ScreenStage stage)
        {
            stage.Hud.QuestJournal.ObserveRoomRigs(new[] { (1, "out") });
            stage.Hud.RefreshContextualQuickActions("room.c07_exchange", isSeatedAtHelm: false);
        }
    }
}
#endif
