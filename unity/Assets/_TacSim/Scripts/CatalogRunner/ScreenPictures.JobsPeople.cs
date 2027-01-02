#if UNITY_EDITOR || TACSIM_CATALOG_RUNNER
using System;
using TacSim.Core;
using TacSim.UI;

namespace TacSim.Tests
{
    /// <summary>The pictures of the people, the salvage and the forms of the tab Jobs &amp; crew.</summary>
    internal static partial class ScreenPictures
    {
        private const string OperationsFeed = "port.operations", OwnerOfThings = "#7";

        // A method, since the order of static fields over two files is not defined.
        private static ScreenPicture[] JobsPeoplePictures() => new[]
        {
            OfJobs("trade-jobs-crew", TacSimJobsSection.Crew, "Sana Okonkwo", RecordedCrew),
            OfJobs("crew-hire", TacSimJobsSection.Crew, "Press again to send: hires Sana Okonkwo for 20 cr an hour (game day), paid to Freeport Registry.", stage =>
            {
                RecordedCrew(stage);
                WithoutAQuest(stage);
            }, OneAct("crew:#804:hire")),
            OfJobs("crew-owed", TacSimJobsSection.Crew, "Press again to send: ends the hire of Ilya Mendes", OwedCrew, OneAct("crew:#802:discharge")),
            OfJobs("trade-jobs-passengers", TacSimJobsSection.Passengers, "held until arrival", null),
            OfJobs("passengers-finished", TacSimJobsSection.Passengers, "Press again to send: ends the passage of Tomas Quispe.", MorePassengers, Named(TacSimPassengersView.FinishedName), Settles, OneAct("fare:#806:cancel")),
            OfJobs("trade-jobs-salvage", TacSimJobsSection.Salvage, "can be contested for", RecordedSalvage),
            OfJobs("salvage-contest", TacSimJobsSection.Salvage, "Press again to send: contests the claim on the Belt Raider on its procedure.", MoreSalvage, OneAct("hull:#896:contest"), stage => stage.Hud.JobsSalvage.PickGround("procedure"), OneAct("hull:#896:contest")),
            OfJobs("salvage-authorize", TacSimJobsSection.Salvage, "Press again to send: lets", OwnHulls, OneAct("form:authorize"), Settles, stage =>
            {
                stage.Hud.JobsSalvage.Card.What.Pick("#564");
                stage.Hud.JobsSalvage.Card.Who.Pick("#3");
            }, OneAct("salvage:authorize")),
            OfJobs("salvage-retrieval", TacSimJobsSection.Salvage, "Press again to send: posts a job to bring OWP-TV-08 to Ceres Freeport.", OwnHulls, OneAct("form:retrieval"), Settles, stage =>
            {
                stage.Hud.JobsSalvage.Card.What.Pick("#585");
                stage.Hud.JobsSalvage.Card.Port.Pick("ceres");
                stage.Hud.JobsSalvage.Card.Fee.Input.text = "20000";
            }, OneAct("salvage:retrieve")),
            OfJobs("salvage-evidence", TacSimJobsSection.Salvage, "Press again to send: hands your evidence", MoreSalvage, OneAct("form:evidence"), Settles, stage =>
            {
                stage.Hud.JobsSalvage.Card.What.Pick("#897");
                stage.Hud.JobsSalvage.Card.Who.Pick(TacSimAccountPicks.ByNumber);
                stage.Hud.JobsSalvage.Card.Who.Field.Input.text = "Mara Lindqvist";
            }, OneAct("salvage:report")),
            OfJobs("post-haul", TacSimJobsSection.Post, "Press again to send: posts a haul of 10 t of metal concentrate to Stickney Yards", stage => OwnHaul(stage, 10, 0), Settles, FillHaul("metals", "10", "stickney", "250", "1000"), OneAct("post:haul")),
            OfJobs("post-haul-empty", TacSimJobsSection.Post, "4 t, 12 t aboard", stage =>
            {
                OwnHaul(stage, 4, 12);
                WithoutAQuest(stage);
            }, Settles, Named($"{TacSimPostJobView.WhatName}_Box")),
            OfJobs("post-haul-short", TacSimJobsSection.Post, "The locker has 4 of 10 t of metal concentrate.", stage => OwnHaul(stage, 4, 12), Settles, FillHaul("metals", "10", "stickney", "250", string.Empty)),
            OfJobs("post-haul-no-locker", TacSimJobsSection.Post, TacSimHaulForm.NoLocker, null),
            OfJobs("post-haul-org", TacSimJobsSection.Post, "Press again to send: posts a haul of 10 t of metal concentrate to Stickney Yards for Larkline", stage =>
            {
                OwnHaul(stage, 10, 0);
                // Made: a second organization, whose vault gets the goods.
                AddMoneyRow(stage, "accounts", LikeMoneyRow(stage, "accounts", 1, @"{""id"":48,""name"":""Kestrel/root"",""organization_id"":31,""organization_name"":""House Kestrel"",""scope_id"":31}"));
            }, Settles, stage => stage.Hud.JobsPost.For.Pick("30"), FillHaul("metals", "10", "stickney", "250", "1000"), stage => stage.Hud.JobsPost.Into.Pick("31"), OneAct("post:haul")),
            OfJobs("post-haul-typed", TacSimJobsSection.Post, "Press again to send: posts a haul of 10 t of metal concentrate to Stickney Yards for occator, into the vault of isidis_tank_farm", stage => OwnHaul(stage, 10, 0), Settles, stage =>
            {
                stage.Hud.JobsPost.For.Pick(TacSimAccountPicks.ByNumber);
                stage.Hud.JobsPost.For.Field.Input.text = "occator";
            }, FillHaul("metals", "10", "stickney", "250", string.Empty), stage =>
            {
                stage.Hud.JobsPost.Into.Pick(TacSimAccountPicks.ByNumber);
                stage.Hud.JobsPost.Into.Field.Input.text = "isidis_tank_farm";
            }, OneAct("post:haul")),
            OfJobs("post-haul-aboard", TacSimJobsSection.Post, TacSimHaulForm.Ashore, stage => FullHoldFeed.StepAboard(stage.Server.Frames["port.trade"])),
            OfJobs("post-escort", TacSimJobsSection.Post, "Press again to send: posts an escort for the Passenger Moth on its next passage, from Stickney Yards to Ceres Freeport.", OwnHulls, stage => stage.Hud.JobsPost.Turn(TacSimPostJobView.Escort), Settles, stage =>
            {
                stage.Hud.JobsPost.Hull.Pick("#449");
                stage.Hud.JobsPost.To.Pick("ceres");
                stage.Hud.JobsPost.Fee.Input.text = "12000";
            }, OneAct("post:escort")),
            OfJobs("post-escort-field", TacSimJobsSection.Post, "Press again to send: posts an escort for OWP-TV-01 in the field at Ahuna Flank.", OwnHulls, stage => stage.Hud.JobsPost.Turn(TacSimPostJobView.Escort), stage => stage.Hud.JobsPost.TurnOf(TacSimEscortOf.Field), Settles, stage =>
            {
                stage.Hud.JobsPost.Hull.Pick("#564");
                stage.Hud.JobsPost.Site.Pick("ahuna");
                stage.Hud.JobsPost.Fee.Input.text = "300";
            }, OneAct("post:escort")),
            OfJobs("post-escort-haul", TacSimJobsSection.Post, "posted, waiting for a hauler", MoreWork, stage => stage.Hud.JobsPost.Turn(TacSimPostJobView.Escort), stage => stage.Hud.JobsPost.TurnOf(TacSimEscortOf.Haul), Settles, Named($"{TacSimPostJobView.WhatName}Haul_Box")),
        };

        private static Action<ScreenStage> FillHaul(string good, string amount, string port, string fee, string value) => stage =>
        {
            var form = stage.Hud.JobsPost;
            form.Good.Pick(good);
            form.Amount.Input.text = amount;
            form.To.Pick(port);
            form.Fee.Input.text = fee;
            form.Value.Input.text = value;
        };

        private static JsonNode Like(JsonNode row, string fields)
        {
            var made = row.Clone();
            WithFields(made, fields);
            return made;
        }

        private static void RecordedCrew(ScreenStage stage)
        {
            stage.Take(JobsFeed, "port_jobs_crew.json", "crew_for_hire", "crew");
            InOrder(stage);
        }

        /// <summary>Made beside the recorded hire, to whom a wage is owed now: one who is held, and one in a rig.</summary>
        private static void OwedCrew(ScreenStage stage)
        {
            RecordedCrew(stage);
            WithoutAQuest(stage);
            foreach (var row in Rows(stage, "crew_for_hire")) WithFields(row, @"{""can_hire"":false,""hire_blocked_text"":""Settle your unpaid crew wages before hiring again.""}");
            var crew = stage.Server.Frames[JobsFeed]["crew"];
            var first = crew["rows"][0];
            WithFields(first, @"{""arrears_minor"":2000,""arrears_text"":""20.00cr""}");
            crew["rows"].Add(Like(first, @"{""person"":{""id"":""#807"",""name"":""Jonas Achterberg-Nkemelu""},""arrears_minor"":0,""location"":{""kind"":""captured""},""can_board"":false,""board_blocked_text"":""Jonas Achterberg-Nkemelu is in custody."",
                ""can_discharge"":false,""discharge_blocked_text"":""Jonas Achterberg-Nkemelu is in custody: a hire another party holds cannot be discharged.""}"));
            crew["rows"].Add(Like(first, @"{""person"":{""id"":""#808"",""name"":""Mirela Duarte""},""rank"":""officer"",""payee"":null,""daily_wage_minor"":null,""arrears_minor"":0,""location"":{""kind"":""unit"",""unit_id"":""#564"",""unit_name"":""OWP-TV-01""},
                ""can_unseat"":true,""unseat_blocked_text"":null,""can_board"":false,""board_blocked_text"":""Your ship is not docked where Mirela Duarte is.""}"));
            crew["total"] = JsonNode.FromLong(3);
        }

        /// <summary>Made beside the recorded passenger, who is aboard: one who waits at the berth, and with the tick two whose passage is over.</summary>
        private static void MorePassengers(ScreenStage stage)
        {
            WithoutAQuest(stage);
            var fleet = stage.Server.Frames["port.fleet"];
            var aboard = fleet["passengers"]["rows"][0];
            var waits = Like(aboard, @"{""id"":15,""npc_id"":""#806"",""npc_name"":""Tomas Quispe"",""phase"":""booked"",""fare_minor"":42000,""fare_reserved"":false,""can_board"":true,""board_blocked_text"":null,""can_cancel"":true,""cancel_blocked_text"":null,""remaining_deadline_ic_secs"":2419200}");
            fleet["passengers"]["rows"] = ListOfRows(waits, aboard);
            fleet["passengers"]["total"] = JsonNode.FromLong(2);
            var all = fleet.Clone();
            all["passengers"]["rows"] = ListOfRows(waits, aboard, Like(aboard, @"{""id"":9,""npc_id"":""#805"",""npc_name"":""Nadia Okafor-Sato"",""phase"":""delivered"",""paid"":true,""fare_minor"":30000}"),
                Like(aboard, @"{""id"":8,""npc_id"":""#809"",""npc_name"":""Ivo Brandt"",""phase"":""canceled"",""fare_reserved"":false,""fare_minor"":28000}"));
            all["passengers"]["total"] = JsonNode.FromLong(4);
            stage.Server.FramesBy["port.fleet"] = query => query.Bool("include_completed_passengers") ? all : null;
        }

        private static JsonNode ListOfRows(params JsonNode[] rows)
        {
            var list = JsonNode.NewArray();
            foreach (var row in rows) list.Add(row.Clone());
            return list;
        }

        private static void RecordedSalvage(ScreenStage stage)
        {
            stage.Take(OperationsFeed, "port_operations_salvage.json", "salvage");
            stage.Take(OperationsFeed, "port_operations_used_hulls.json", "used_hulls");
        }

        /// <summary>Made of the recorded claim: that of somebody else on a hull of the player's, one with evidence, and a hull that the player holds and has claimed nothing on yet.</summary>
        private static void MoreSalvage(ScreenStage stage)
        {
            RecordedSalvage(stage);
            WithoutAQuest(stage);
            var custody = stage.Server.Frames[OperationsFeed]["salvage"]["custody"];
            var row = custody["rows"][0];
            long now = stage.Server.Frames[OperationsFeed].Long("now_utc");
            var theirs = Like(row, $@"{{""roles"":[""title""],""can_file"":null,""file_blocked_text"":null,""can_contest"":true,""contest_blocked_text"":null,""claim_window_ends_utc"":{now + 169_200},""carrier_name"":""Red Moth""}}");
            var proof = Like(row, $@"{{""hull_id"":""#897"",""hull_name"":""Dust Mule"",""roles"":[""evidence""],""can_file"":null,""file_blocked_text"":null,""can_contest"":false,""contest_blocked_text"":""The registry's books are closed while the world clock is stopped; the Dust Mule's contest window is paused."",""claim_window_paused"":true,""claim_window_ends_utc"":null,""claim_contest_count"":1,""in_space"":false,""port_name"":""Ceres Freeport"",""carrier_name"":""Red Moth""}}");
            var held = Like(row, @"{""hull_id"":""#898"",""hull_name"":""Drifter"",""claim_status"":""owed"",""claim_contract_id"":null,""claim_window_ends_utc"":null,""claim_window_paused"":null,""claim_contest_count"":null,""can_file"":true,""file_blocked_text"":null}");
            custody["rows"] = ListOfRows(held, theirs, proof);
            custody["total"] = JsonNode.FromLong(3);
        }

        /// <summary>Made: a rig and a ship of the player's own beside the chartered ship and the leased rig of the samples.</summary>
        private static void OwnHulls(ScreenStage stage)
        {
            RecordedSalvage(stage);
            WithoutAQuest(stage);
            var assets = stage.Server.Frames["port.finance"]["assets"];
            string Owned(string id, string name, string kind) => $@"{{""object_id"":""{id}"",""object_name"":""{name}"",""kind"":""{kind}"",""is_personal"":true,""owner"":{{""kind"":""object"",""id"":""{OwnerOfThings}"",""name"":""Ann""}}}}";
            assets["rows"].Add(Like(assets["rows"][0], Owned("#585", "OWP-TV-08", "rig")));
            assets["rows"].Add(Like(assets["rows"][0], Owned("#601", "Grey Tern", "ship")));
            WithFields(MoneyRows(stage, "accounts")[0], @"{""available_minor"":3349300,""available_text"":""33493.00cr""}");
        }

        /// <summary>The player's own ship with so much metal in its hold, and so much of it in the locker here.</summary>
        private static void OwnHaul(ScreenStage stage, int locker, int hold)
        {
            IsOwn(stage);
            var trade = stage.Server.Frames["port.trade"];
            if (hold > 0) FullHoldFeed.Load(trade, 100, FullHoldFeed.Held("metals", hold, 20_000), FullHoldFeed.Held("industrial_parts", 5, 51_000));
            else FullHoldFeed.Load(trade, 100, FullHoldFeed.Held("industrial_parts", 5, 51_000));
            LockerHas(stage, FullHoldFeed.Held("metals", locker, 20_000), FullHoldFeed.Held("structural_alloys", 2, 45_000));
        }
    }
}
#endif
