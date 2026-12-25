// @vitest-environment jsdom

import { fireEvent, screen } from "@testing-library/svelte";

import { render } from "$lib/fixtures/passages";
import { tick } from "svelte";
import { describe, expect, it, vi } from "vitest";

import QuestDialogModal from "./QuestDialogModal.svelte";
import type { GameApp } from "$lib/game.svelte";
import { GUIDED_TOUR_KEYS, QuestsStore } from "$lib/stores/quests.svelte";

describe("QuestDialogModal guided corridor tour roadmap", () => {
  it("renders all 7 labeled roadmap steps and opens quest dialog when clicking an active or available step", async () => {
    const quests = new QuestsStore();
    quests.applyFrame({
      schema: 1,
      room_id: "#15",
      room_name: "Registry & Co-op Desk",
      completed: [
        { key: GUIDED_TOUR_KEYS[0], title: "First Papers at the Registry" },
      ],
      active: [
        {
          key: GUIDED_TOUR_KEYS[1],
          title: "Stock the Locker and Tanks",
          introduction: "Buy 10 provisions and 5t propellant.",
          giver_name: "Ilse Oduya-Brandt",
          turn_in_name: "Ilse Oduya-Brandt",
          reward_summary: "Guided Tour Step 2/7",
          next_step: "Buy 10 provisions",
          checkpoints: [
            {
              id: "buy_provisions",
              title: "Buy 10 provisions",
              instructions: "Visit Co-op Chandlery.",
              room_entry: "room.c08_chandlery",
              room_name: "Co-op Chandlery",
              checked: false,
              live_ready: false,
            },
          ],
        },
      ],
      available: [
        {
          key: GUIDED_TOUR_KEYS[2],
          title: "Metals Down the Corridor",
          introduction: "Haul 5t metals to Stickney.",
          giver_name: "Ilse Oduya-Brandt",
          turn_in_name: "Jonas Achterberg-Nkemelu",
          reward_summary: "Guided Tour Step 3/7",
          accept_cmd: "+quest/accept #18 tok3",
          checkpoints: [],
        },
      ],
    });
    quests.openLog("active");

    const app = {
      quests,
      tacsim: { trade: null },
      focusComposer: vi.fn(),
    } as unknown as GameApp;

    render(QuestDialogModal, { app, onCmd: vi.fn() });

    const step1 = screen.getByText("1. Co-op Charter").closest(".tour-step");
    const step2Btn = screen.getByRole("button", { name: /2\. Locker & Tanks/ });
    const step3Btn = screen.getByRole("button", { name: /3\. Metals Haul/ });
    const step7 = screen.getByText("7. Sell Mined Ore").closest(".tour-step");

    expect(step1?.classList.contains("done")).toBe(true);
    expect(step2Btn.classList.contains("current")).toBe(true);
    expect(step3Btn.classList.contains("avail")).toBe(true);
    expect(step7?.classList.contains("upcoming")).toBe(true);

    // Clicking an available step opens its quest dialog directly
    await fireEvent.click(step3Btn);
    expect(quests.dialogOpen).toBe(true);
    expect(quests.dialogQuestKey).toBe(GUIDED_TOUR_KEYS[2]);
    expect(screen.getByRole("dialog", { name: "Quest dialog" })).toBeTruthy();
  });

  it("displays live hold progress and Step 5 refit hold check inside Quest Log and NPC Quest Dialog", () => {
    const quests = new QuestsStore();
    quests.applyFrame({
      schema: 1,
      room_id: "#17",
      room_name: "Exchange Hall",
      active: [
        {
          key: GUIDED_TOUR_KEYS[2],
          title: "Metals Down the Corridor",
          giver_name: "Ilse Oduya-Brandt",
          turn_in_name: "Jonas Achterberg-Nkemelu",
          next_step: "Buy 5t metals and sail to Stickney",
          checkpoints: [
            {
              id: "deliver_metals",
              title: "Buy 5 tonnes of metals at Ceres and deliver to Stickney",
              instructions: "Buy 5t metals at Exchange and +market/sell at Stickney.",
              checked: false,
              live_ready: false,
            },
          ],
        },
        {
          key: GUIDED_TOUR_KEYS[4],
          title: "Refit the Dray for Surface Mining",
          giver_name: "Ilse Oduya-Brandt",
          turn_in_name: "Rosalind Qureshi-Mbeki",
          next_step: "Run +coop/refit prospector",
          checkpoints: [
            {
              id: "refit_dray_p",
              title: "Refit your Dray into a Dray-P prospector",
              instructions: "Empty hold and run +coop/refit prospector.",
              checked: false,
              live_ready: false,
            },
          ],
        },
      ],
      available: [],
      completed: [],
    });
    quests.openLog("active");

    const app = {
      quests,
      tacsim: {
        trade: {
          hullId: "#99",
          stowage: {
            cargoKg: 2000,
            propellantKg: 10000,
            provisionsCrewDays: 8,
            cargoLines: [{ good: "tacsim:metals", label: "Metals", qty: 2 }],
          },
        },
      },
      focusComposer: vi.fn(),
    } as unknown as GameApp;

    const first = render(QuestDialogModal, { app, onCmd: vi.fn() });
    expect(screen.getByText(/METALS: 2\/5 u/i)).toBeTruthy();
    expect(screen.getByText(/\[REFIT CHECK\]/i)).toBeTruthy();
    expect(screen.getByText(/Stores 8d/i)).toBeTruthy();
    first.unmount();

    // Open NPC Quest Dialog for Step 3 with 5/5 metals loaded -> shows [HOLD READY]
    (app.tacsim as unknown as { trade: { hullId: string; stowage: Record<string, unknown> } }).trade.stowage = {
      cargoKg: 5000,
      propellantKg: 10000,
      provisionsCrewDays: 8,
      cargoLines: [{ good: "tacsim:metals", label: "Metals", qty: 5 }],
    };
    quests.openQuestDialog(GUIDED_TOUR_KEYS[2]!);
    render(QuestDialogModal, { app, onCmd: vi.fn() });
    expect(screen.getByText(/\[HOLD READY\]/i)).toBeTruthy();
    expect(screen.getByText(/METALS: 5\/5 u/i)).toBeTruthy();
  });

  it("shows Optional · Restartable indicator, switches to Completed tab from done roadmap step, and celebrates 7/7 completion", async () => {
    const quests = new QuestsStore();
    quests.applyFrame({
      schema: 1,
      room_id: "#15",
      room_name: "Registry & Co-op Desk",
      active: [
        {
          key: GUIDED_TOUR_KEYS[0],
          title: "First Papers at the Registry",
          category: "guided",
          giver_name: "Maren Halvorsen",
          turn_in_name: "Ilse Oduya-Brandt",
          allow_restart: true,
          reward_summary: "Guided Tour Step 1/7",
          next_step: "Enroll with Ilse",
          checkpoints: [],
        },
      ],
      available: [],
      completed: [
        {
          key: GUIDED_TOUR_KEYS[1],
          title: "Stock the Locker and Tanks",
          turn_in_name: "Ilse Oduya-Brandt",
          completion: "Tanks topped and galley stocked.",
          reward_summary: "Guided Tour Step 2/7",
        },
      ],
    });
    quests.openLog("active");
    const app = { quests, tacsim: { trade: null }, focusComposer: vi.fn() } as unknown as GameApp;

    const first = render(QuestDialogModal, { app, onCmd: vi.fn() });
    expect(screen.getByText(/Guided · Restartable/i)).toBeTruthy();
    // Clicking a completed roadmap pill switches Quest Log to Completed tab
    const donePill = screen.getByRole("button", { name: /2\. Locker & Tanks/ });
    await fireEvent.click(donePill);
    expect(quests.logTab).toBe("completed");
    expect(screen.getByText("Step 2/7")).toBeTruthy();
    expect(screen.getByText(/Reward: Guided Tour Step 2\/7/)).toBeTruthy();
    first.unmount();

    // Active quest dialog also shows Optional · Restartable footnote
    quests.openQuestDialog(GUIDED_TOUR_KEYS[0]!);
    const second = render(QuestDialogModal, { app, onCmd: vi.fn() });
    expect(screen.getByText(/Optional · Restartable/i)).toBeTruthy();
    second.unmount();

    // All 7/7 completed -> Completed tab shows Corridor Captain celebration banner
    quests.applyFrame({
      schema: 1,
      active: [],
      available: [],
      completed: GUIDED_TOUR_KEYS.map((key, idx) => ({
        key,
        title: `Guided Step ${idx + 1}`,
        turn_in_name: "Corridor Host",
        completion: `Completed step ${idx + 1}.`,
        reward_summary: `Tour Step ${idx + 1}/7`,
      })),
    });
    quests.openLog("completed");
    render(QuestDialogModal, { app, onCmd: vi.fn() });
    const banner = screen.getByRole("status", { name: "Guided corridor tour complete" });
    expect(banner.textContent).toContain("Guided Corridor Tour Complete (7/7) — Corridor Captain");
  });

  it("advances Step 2 dual-item hold readiness past loaded provisions and shows secondary OK status", () => {
    const quests = new QuestsStore();
    quests.applyFrame({
      schema: 1,
      room_id: "#17",
      room_name: "Exchange Hall",
      active: [
        {
          key: GUIDED_TOUR_KEYS[1],
          title: "Stock the Locker and Tanks",
          giver_name: "Ilse Oduya-Brandt",
          turn_in_name: "Ilse Oduya-Brandt",
          next_step: "Buy 10 provisions and 5t propellant",
          checkpoints: [
            {
              id: "buy_provisions",
              title: "Buy 10 provisions",
              instructions: "Buy 10 provisions at the Chandlery.",
              checked: false,
              live_ready: false,
            },
            {
              id: "buy_propellant",
              title: "Buy 5t propellant",
              instructions: "Buy 5 tonnes of propellant at the Exchange.",
              checked: false,
              live_ready: false,
            },
          ],
        },
      ],
      available: [],
      completed: [],
    });
    quests.openQuestDialog(GUIDED_TOUR_KEYS[1]!);

    const app = {
      quests,
      tacsim: {
        trade: {
          hullId: "#99",
          stowage: {
            cargoKg: 0,
            propellantKg: 1000,
            provisionsCrewDays: 10,
            cargoLines: [],
          },
        },
      },
      focusComposer: vi.fn(),
    } as unknown as GameApp;

    const first = render(QuestDialogModal, { app, onCmd: vi.fn() });
    const strip = screen.getByLabelText("quest hold progress");
    expect(strip.textContent).toContain("[HOLD]");
    expect(strip.textContent).toContain("PROPELLANT: 1/5 t");
    expect(strip.textContent).toContain("PROVISIONS 10/10d OK");
    first.unmount();

    // Also verify Quest Log active card shows the same multi-item summary once both are ready
    (app.tacsim as unknown as { trade: { hullId: string; stowage: Record<string, unknown> } }).trade.stowage = {
      cargoKg: 0,
      propellantKg: 5000,
      provisionsCrewDays: 10,
      cargoLines: [],
    };
    quests.openLog("active");
    render(QuestDialogModal, { app, onCmd: vi.fn() });
    const logStrip = screen.getByLabelText("quest hold progress");
    expect(logStrip.textContent).toContain("[HOLD READY]");
    expect(logStrip.textContent).toContain("PROVISIONS: 10/10 d");
    expect(logStrip.textContent).toContain("PROPELLANT 5/5t OK");
  });

  it("updates header crest and resets abandon confirmation when switching multi-quest NPC tabs, and supports permanent decline in Quest Log Available tab", async () => {
    const quests = new QuestsStore();
    quests.applyMarks({ room_id: "#15", marks: [
        {
          npc_id: "#18",
          npc_name: "Ilse Oduya-Brandt",
          marker: "turn_in",
          quest_key: GUIDED_TOUR_KEYS[0],
          title: "First Papers at the Registry",
          category: "guided",
        },
      ] });
    quests.applyFrame({
      schema: 1,
      room_id: "#15",
      room_name: "Registry & Co-op Desk",
      active: [
        {
          key: "side.in_progress",
          title: "In-Progress Favor",
          giver_id: "#18",
          giver_name: "Ilse Oduya-Brandt",
          turn_in_id: "#18",
          turn_in_name: "Ilse Oduya-Brandt",
          can_finish_now: false,
          ready_to_finish: false,
          abandon_cmd: "+quest/abandon side.in_progress",
          checkpoints: [],
        },
        {
          key: GUIDED_TOUR_KEYS[0],
          title: "First Papers at the Registry",
          giver_id: "#11",
          giver_name: "Maren Halvorsen",
          turn_in_id: "#18",
          turn_in_name: "Ilse Oduya-Brandt",
          can_finish_now: true,
          ready_to_finish: true,
          finish_cmd: "+quest/finish #18 tok1",
          abandon_cmd: "+quest/abandon q1",
          checkpoints: [],
        },
      ],
      available: [
        {
          key: "side.one_shot",
          title: "One-Shot Charter Audit",
          giver_id: "#18",
          giver_name: "Ilse Oduya-Brandt",
          turn_in_id: "#18",
          turn_in_name: "Ilse Oduya-Brandt",
          allow_restart: false,
          accept_cmd: "+quest/accept #18 tok_side",
          decline_cmd: "+quest/decline #18 tok_side",
          introduction: "Audit one ledger entry.",
          reward_summary: "250 cr",
          checkpoints: [],
        },
        {
          key: GUIDED_TOUR_KEYS[1],
          title: "Stock the Locker and Tanks",
          giver_id: "#18",
          giver_name: "Ilse Oduya-Brandt",
          turn_in_id: "#18",
          turn_in_name: "Ilse Oduya-Brandt",
          allow_restart: true,
          accept_cmd: "+quest/accept #18 tok_g2",
          decline_cmd: "",
          introduction: "Guided step 2.",
          reward_summary: "Guided Step 2/7",
          checkpoints: [],
        },
      ],
      completed: [],
    });

    const sent: string[] = [];
    const app = { quests, tacsim: { trade: null }, focusComposer: vi.fn() } as unknown as GameApp;

    // 1. Open NPC dialog for Ilse -> turn-in quest selected first, crest is '?' turn_in
    quests.openNpcDialog("#18");
    const first = render(QuestDialogModal, { app, onCmd: (c) => sent.push(c) });
    const getBadge = () => first.container.querySelector(".qbadge") as HTMLElement;
    expect(getBadge().dataset.marker).toBe("turn_in");
    expect(getBadge().textContent?.trim()).toBe("?");

    // Arm abandon on turn-in quest, then switch to the [!] offer tab -> crest switches to '!' and confirm resets
    await fireEvent.click(screen.getByRole("button", { name: "Abandon Quest" }));
    expect(screen.getByRole("button", { name: "Confirm Abandon" })).toBeTruthy();

    await fireEvent.click(screen.getByRole("button", { name: /One-Shot Charter Audit/ }));
    expect(getBadge().dataset.marker).toBe("available");
    expect(getBadge().textContent?.trim()).toBe("!");

    // Switch back to turn-in quest -> abandon button must have reset (not armed)
    await fireEvent.click(screen.getByRole("button", { name: /First Papers at the Registry/ }));
    expect(screen.getByRole("button", { name: "Abandon Quest" })).toBeTruthy();
    first.unmount();

    // 2. Quest Log Available tab shows 2-click Decline Permanently ONLY for non-restartable offers
    quests.openLog("available");
    render(QuestDialogModal, { app, onCmd: (c) => sent.push(c) });
    const declineBtns = screen.getAllByRole("button", { name: "Decline Permanently" });
    expect(declineBtns).toHaveLength(1);
    await fireEvent.click(declineBtns[0]!);
    const confirmDecline = screen.getByRole("button", { name: "Confirm Permanent Decline" });
    await fireEvent.click(confirmDecline);
    expect(sent).toContain("+quest/decline #18 tok_side");
  });

  it("sorts ready turn-ins first in Active tab, prioritizes guided offers first in Available tab, and renders Step n/7 badges across Dialog and Log", () => {
    const quests = new QuestsStore();
    quests.applyFrame({
      schema: 1,
      room_id: "#15",
      room_name: "Registry & Co-op Desk",
      active: [
        {
          key: "side.delivery",
          title: "Side Hauler Favor",
          category: "optional",
          giver_id: "#30",
          giver_name: "Dock Clerk",
          turn_in_id: "#30",
          turn_in_name: "Dock Clerk",
          can_finish_now: false,
          ready_to_finish: false,
          next_step: "Deliver parcel",
          checkpoints: [],
        },
        {
          key: GUIDED_TOUR_KEYS[1],
          title: "Stock the Locker and Tanks",
          category: "guided",
          giver_id: "#18",
          giver_name: "Ilse Oduya-Brandt",
          turn_in_id: "#18",
          turn_in_name: "Ilse Oduya-Brandt",
          can_finish_now: true,
          ready_to_finish: true,
          finish_cmd: "+quest/complete #18 tok2",
          next_step: "Turn in to Ilse",
          checkpoints: [],
        },
      ],
      available: [
        {
          key: "side.audit",
          title: "Optional Ledger Audit",
          category: "optional",
          giver_id: "#18",
          giver_name: "Ilse Oduya-Brandt",
          turn_in_id: "#18",
          turn_in_name: "Ilse Oduya-Brandt",
          accept_cmd: "+quest/accept #18 side_tok",
          checkpoints: [],
        },
        {
          key: GUIDED_TOUR_KEYS[2],
          title: "Metals Down the Corridor",
          category: "guided",
          giver_id: "#18",
          giver_name: "Ilse Oduya-Brandt",
          turn_in_id: "#40",
          turn_in_name: "Jonas Achterberg-Nkemelu",
          accept_cmd: "+quest/accept #18 g3_tok",
          checkpoints: [],
        },
      ],
      completed: [],
    });

    const app = { quests, tacsim: { trade: null }, focusComposer: vi.fn() } as unknown as GameApp;

    // 1. Active tab sorts ready turn-in Step 2/7 first and shows Step 2/7 pill
    quests.openLog("active");
    const activeView = render(QuestDialogModal, { app, onCmd: vi.fn() });
    const activeCards = [...activeView.container.querySelectorAll("article.qcard")];
    expect(activeCards).toHaveLength(2);
    expect(activeCards[0]!.textContent).toContain("Stock the Locker and Tanks");
    expect(activeCards[0]!.textContent).toContain("Step 2/7");
    activeView.unmount();

    // 2. Available tab sorts Guided Step 3/7 ahead of optional audit and shows Step 3/7 pill
    quests.openLog("available");
    const availView = render(QuestDialogModal, { app, onCmd: vi.fn() });
    const availCards = [...availView.container.querySelectorAll("article.qcard")];
    expect(availCards).toHaveLength(2);
    expect(availCards[0]!.textContent).toContain("Metals Down the Corridor");
    expect(availCards[0]!.textContent).toContain("Step 3/7");
    availView.unmount();

    // 3. NPC Dialog for Step 3 offer also shows Step 3/7 pill
    quests.openQuestDialog(GUIDED_TOUR_KEYS[2]!);
    render(QuestDialogModal, { app, onCmd: vi.fn() });
    expect(screen.getByText("Step 3/7")).toBeTruthy();
  });

  it("shows 1-click off-port Sail button for between-steps Next Guided offer and View Offers shortcut in empty Active tab", async () => {
    const quests = new QuestsStore();
    quests.applyFrame({
      schema: 1,
      room_id: "#15",
      room_name: "Ceres Registry",
      completed: [
        { key: GUIDED_TOUR_KEYS[0], title: "S1" },
        { key: GUIDED_TOUR_KEYS[1], title: "S2" },
        { key: GUIDED_TOUR_KEYS[2], title: "S3" },
      ],
      active: [],
      available: [],
    });

    const focusComposer = vi.fn();
    const app = {
      quests,
      tacsim: {
        ambient: { port: "ceres" },
        trade: { venueId: "ceres", hullPort: "ceres" },
      },
      focusComposer,
    } as unknown as GameApp;

    quests.openLog("active");
    const first = render(QuestDialogModal, { app, onCmd: vi.fn() });
    const sailBtn = screen.getByRole("button", { name: /Sail → Stickney Yards \(\+ship\/plan stickney\)/i });
    await fireEvent.click(sailBtn);
    expect(focusComposer).toHaveBeenCalledWith("+ship/plan stickney");
    expect(quests.logOpen).toBe(false);
    first.unmount();

    // When room has offers but no active quests -> empty Active tab offers 1-click jump to Available Here
    quests.applyFrame({
      schema: 1,
      room_id: "#10",
      room_name: "Port Watch Arrivals",
      completed: [],
      active: [],
      available: [
        {
          key: GUIDED_TOUR_KEYS[0],
          title: "First Papers at the Registry",
          category: "guided",
          giver_id: "#11",
          giver_name: "Maren Halvorsen",
          accept_cmd: "+quest/accept #11=tok1",
          checkpoints: [],
        },
      ],
    });
    quests.openLog("active");
    render(QuestDialogModal, { app, onCmd: vi.fn() });
    const viewOffersBtn = screen.getByRole("button", { name: /View 1 Offer Here/i });
    await fireEvent.click(viewOffersBtn);
    expect(quests.logTab).toBe("available");
  });

  it("shows Corridor Captain (7/7) mastery card with post-tour shortcuts in empty Active tab once all 7 guided steps finish", async () => {
    const quests = new QuestsStore();
    quests.applyFrame({
      schema: 1,
      room_id: "#22",
      room_name: "Service Counter",
      completed: GUIDED_TOUR_KEYS.map((key, i) => ({
        key,
        title: `Guided Step ${i + 1}`,
      })),
      active: [],
      available: [],
    });

    const onCmd = vi.fn();
    const app = { quests, tacsim: { trade: null }, focusComposer: vi.fn() } as unknown as GameApp;
    quests.openLog("active");
    render(QuestDialogModal, { app, onCmd });

    const card = screen.getByLabelText("guided tour mastery");
    expect(card.textContent).toContain("Corridor Captain — Guided Tour Complete (7/7)");
    expect(card.textContent).not.toContain("Maren Halvorsen");

    await fireEvent.click(screen.getByRole("button", { name: /Jobs Board \(\+market\/jobs\)/i }));
    expect(onCmd).toHaveBeenCalledWith("+market/jobs");
    expect(quests.logOpen).toBe(false);
  });

  it("displays Step 6 live ore hold readiness and Step 7 cross-port pre-flight checks in Quest Dialog and Log", () => {
    const quests = new QuestsStore();
    quests.applyFrame({
      schema: 1,
      room_id: "#19",
      room_name: "Exchange Hall",
      active: [
        {
          key: GUIDED_TOUR_KEYS[5],
          title: "Scan, Sound, and Mine a Landing Site",
          category: "guided",
          giver_id: "#31",
          giver_name: "Rosalind Qureshi-Mbeki",
          turn_in_id: "#31",
          turn_in_name: "Rosalind Qureshi-Mbeki",
          next_room_entry: "room.c07_exchange",
          checkpoints: [
            { id: "scan_landing_site", title: "Scan site", instructions: "+tv/1 scan go", checked: true, live_ready: true },
            { id: "sound_mineral_pocket", title: "Sound pocket", instructions: "+tv/1 sound go", checked: true, live_ready: true },
            { id: "mine_carbon_ore", title: "Mine 1t carbon_ore", instructions: "+tv/1 mine go", checked: false, live_ready: false },
          ],
        },
        {
          key: GUIDED_TOUR_KEYS[6],
          title: "Deliver Your Mined Ore to Market",
          category: "guided",
          giver_id: "#31",
          giver_name: "Rosalind Qureshi-Mbeki",
          turn_in_id: "#44",
          turn_in_name: "Wren Castillo-Haugen",
          next_room_entry: "room.p11_service",
          checkpoints: [
            {
              id: "sell_carbon_ore",
              title: "Sell 1t carbon_ore at Stickney Yards",
              instructions: "Fly to Stickney Yards (+ship/plan stickney) and +market/sell carbon_ore.",
              checked: false,
              live_ready: false,
            },
          ],
        },
      ],
      available: [],
      completed: [],
    });

    const app = {
      quests,
      tacsim: {
        trade: {
          hullId: "#99",
          stowage: {
            cargoKg: 2000,
            propellantKg: 12_000,
            provisionsCrewDays: 0,
            cargoLines: [{ good: "tacsim:carbon_ore", label: "Carbon Ore", qty: 2 }],
          },
        },
      },
      focusComposer: vi.fn(),
    } as unknown as GameApp;

    // 1. Quest Log Active tab shows Step 6 [ORE HOLD READY] and Step 7 [CHECK BEFORE UNDOCK]
    quests.openLog("active");
    const logView = render(QuestDialogModal, { app, onCmd: vi.fn() });
    expect(logView.container.textContent).toContain("[ORE HOLD READY]");
    expect(logView.container.textContent).toContain("CARBON ORE: 2/1 t");
    const preflightLog = screen.getByLabelText("quest sailing preflight");
    expect(preflightLog.textContent).toContain("[PROVISIONS SHORT]");
    expect(preflightLog.textContent).toContain("Fuel 12/1 t");
    expect(preflightLog.textContent).toContain("Provisions 0/1 d (1 d short)");
    expect(preflightLog.textContent).toContain("→ Stickney Yards");
    logView.unmount();

    // 2. Quest Dialog for Step 7 also shows live pre-flight fuel & stores strip
    quests.openQuestDialog(GUIDED_TOUR_KEYS[6]!);
    render(QuestDialogModal, { app, onCmd: vi.fn() });
    const preflightDlg = screen.getByLabelText("quest sailing preflight");
    expect(preflightDlg.textContent).toContain("[PROVISIONS SHORT]");
    expect(preflightDlg.textContent).toContain("Provisions 0/1 d (1 d short)");
  });

  it("shows Next Guided Step continuation (1-6/7) and Corridor Captain Jobs Board handoff (7/7) in Completed tab", async () => {
    const quests = new QuestsStore();
    quests.applyFrame({
      schema: 1,
      room_id: "#15",
      room_name: "Ceres Registry",
      completed: [
        { key: GUIDED_TOUR_KEYS[0], title: "First Papers at the Registry", turn_in_name: "Ilse" },
        { key: GUIDED_TOUR_KEYS[1], title: "Stock the Locker and Tanks", turn_in_name: "Ilse" },
        { key: GUIDED_TOUR_KEYS[2], title: "Metals Down the Corridor", turn_in_name: "Jonas" },
      ],
      active: [],
      available: [],
    });

    const focusComposer = vi.fn();
    const app = {
      quests,
      tacsim: {
        ambient: { port: "ceres" },
        trade: { venueId: "ceres", hullPort: "ceres" },
      },
      focusComposer,
    } as unknown as GameApp;

    // 1. Mid-tour Completed tab (3/7 done, 0 active, standing at Ceres -> Next Step 4/7 at Stickney)
    quests.openLog("completed");
    const midView = render(QuestDialogModal, { app, onCmd: vi.fn() });
    const nextCard = screen.getByLabelText("Next guided step from completed log");
    expect(nextCard.textContent).toContain("Next Guided Step (4/7)");
    expect(nextCard.textContent).toContain("Jonas Achterberg-Nkemelu");
    await fireEvent.click(screen.getByRole("button", { name: /Sail → Stickney Yards \(\+ship\/plan stickney\)/i }));
    expect(focusComposer).toHaveBeenCalledWith("+ship/plan stickney");
    expect(quests.logOpen).toBe(false);
    midView.unmount();

    // 2. Full 7/7 completion -> Corridor Captain banner offers 1-click Jobs Board (+market/jobs)
    quests.applyFrame({
      schema: 1,
      room_id: "#25",
      room_name: "Service Counter",
      completed: GUIDED_TOUR_KEYS.map((key, idx) => ({
        key,
        title: `Guided Step ${idx + 1}`,
        turn_in_name: "Contact",
      })),
      active: [],
      available: [],
    });
    quests.openLog("completed");
    render(QuestDialogModal, { app, onCmd: vi.fn() });
    const doneBanner = screen.getByRole("status", { name: "Guided corridor tour complete" });
    expect(doneBanner.textContent).toContain("Corridor Captain");
    await fireEvent.click(screen.getByRole("button", { name: /Jobs Board \(\+market\/jobs\)/i }));
    expect(focusComposer).toHaveBeenLastCalledWith("+market/jobs");
    expect(quests.logOpen).toBe(false);
  });

  it("annotates individual Step 2 and Step 5 checkpoints with live [STOWED], partial progress, [CLEAR HOLD], and [HOLD CLEAR] badges", () => {
    const quests = new QuestsStore();
    quests.applyFrame({
      schema: 1,
      room_id: "#19",
      room_name: "Co-op Chandlery",
      active: [
        {
          key: GUIDED_TOUR_KEYS[1],
          title: "Stock the Locker and Tanks",
          category: "guided",
          giver_id: "#18",
          giver_name: "Ilse Oduya-Brandt",
          turn_in_id: "#18",
          turn_in_name: "Ilse Oduya-Brandt",
          checkpoints: [
            {
              id: "buy_provisions",
              title: "Buy 10 crew-days of provisions",
              instructions: "Buy 10 provisions at Co-op Chandlery.",
              room_name: "Co-op Chandlery",
              checked: false,
              live_ready: false,
            },
            {
              id: "buy_propellant",
              title: "Buy 5t propellant",
              instructions: "Buy 5t propellant at Exchange Hall.",
              room_name: "Exchange Hall",
              checked: false,
              live_ready: false,
            },
          ],
        },
        {
          key: GUIDED_TOUR_KEYS[4],
          title: "Refit the Dray for Surface Mining",
          category: "guided",
          giver_id: "#18",
          giver_name: "Ilse Oduya-Brandt",
          turn_in_id: "#31",
          turn_in_name: "Rosalind Qureshi-Mbeki",
          checkpoints: [
            {
              id: "refit_dray_p",
              title: "Refit your Dray into a Dray-P prospector",
              instructions: "Empty cargo and stores, then run +coop/refit prospector.",
              room_name: "Registry & Co-op Desk",
              checked: false,
              live_ready: false,
            },
          ],
        },
      ],
      available: [],
      completed: [],
    });

    // 1. 10d provisions stowed + 2t propellant (partial) + 2t cargo -> Step 2 shows [STOWED] and [2/5t]; Step 5 shows [CLEAR HOLD]
    const app1 = {
      quests,
      tacsim: {
        trade: {
          hullId: "#99",
          stowage: {
            cargoKg: 2000,
            propellantKg: 2000,
            provisionsCrewDays: 10,
            cargoLines: [{ good: "tacsim:metals", label: "Metals", qty: 2 }],
          },
        },
      },
      focusComposer: vi.fn(),
    } as unknown as GameApp;

    quests.openQuestDialog(GUIDED_TOUR_KEYS[1]!);
    const dlg1 = render(QuestDialogModal, { app: app1, onCmd: vi.fn() });
    expect(dlg1.container.textContent).toContain("[STOWED]");
    expect(dlg1.container.textContent).toContain("[2/5t]");
    dlg1.unmount();

    quests.openLog("active");
    const log1 = render(QuestDialogModal, { app: app1, onCmd: vi.fn() });
    expect(log1.container.textContent).toContain("[STOWED]");
    expect(log1.container.textContent).toContain("[2/5t]");
    expect(log1.container.textContent).toContain("[CLEAR HOLD]");
    log1.unmount();

    // 2. Clear cargo (provisions & propellant stay aboard) -> Step 5 checkpoint flips to [HOLD CLEAR]
    const app2 = {
      quests,
      tacsim: {
        trade: {
          hullId: "#99",
          stowage: {
            cargoKg: 0,
            propellantKg: 8000,
            provisionsCrewDays: 10,
            cargoLines: [],
          },
        },
      },
      focusComposer: vi.fn(),
    } as unknown as GameApp;
    quests.openQuestDialog(GUIDED_TOUR_KEYS[4]!);
    const dlg2 = render(QuestDialogModal, { app: app2, onCmd: vi.fn() });
    expect(dlg2.container.textContent).toContain("[HOLD CLEAR]");
    expect(dlg2.container.textContent).not.toContain("[CLEAR HOLD]");
    dlg2.unmount();
  });

  it("adapts suggested quest commands to live stowage on Steps 3, 5, and 6 (Buy Cargo -> Plan, Clear Hold -> Refit, Recover -> Plan Ceres)", async () => {
    const quests = new QuestsStore();
    quests.observeRigStatus({ rig: { slot: 1, state: "out" } });
    quests.applyFrame({
      schema: 1,
      room_id: "#18",
      room_name: "Exchange Hall",
      active: [
        {
          key: GUIDED_TOUR_KEYS[2],
          title: "Metals Down the Corridor",
          next_room_entry: "room.p07_receiving",
          checkpoints: [
            {
              id: "deliver_metals",
              title: "Buy 5t metals and deliver to Stickney Yards",
              instructions: "Buy 5t metals then +ship/plan stickney and sell.",
              checked: false,
              live_ready: false,
            },
          ],
        },
        {
          key: GUIDED_TOUR_KEYS[4],
          title: "Refit the Dray for Surface Mining",
          next_room_entry: "room.c05_registry",
          checkpoints: [
            {
              id: "refit_dray_p",
              title: "Refit your Dray into a Dray-P prospector",
              instructions: "Empty hold then +coop/refit prospector.",
              checked: false,
              live_ready: false,
            },
          ],
        },
        {
          key: GUIDED_TOUR_KEYS[5],
          title: "Scan, Sound, and Mine a Landing Site",
          next_room_entry: "room.c07_exchange",
          checkpoints: [
            { id: "scan_landing_site", title: "Scan site", instructions: "+tv/1 scan go", checked: true, live_ready: true },
            { id: "sound_pocket", title: "Sound pocket", instructions: "+tv/1 sound go", checked: true, live_ready: true },
            { id: "mine_carbon_ore", title: "Mine 1t carbon_ore", instructions: "+tv/1 mine go", checked: true, live_ready: true },
          ],
        },
      ],
      available: [],
      completed: [],
    });

    const focusComposer = vi.fn();
    const makeAppWith = (stowage: {
      cargoKg: number;
      propellantKg: number;
      provisionsCrewDays: number;
      cargoLines: Array<{ good: string; label: string; qty: number }>;
    }) =>
      ({
        quests,
        tacsim: { trade: { hullId: "#99", stowage } },
        focusComposer,
      }) as unknown as GameApp;

    // 1. Step 3 with 0t metals -> suggests Buy Cargo (+market/list); with 5t metals -> Plan Stickney Yards
    quests.openQuestDialog(GUIDED_TOUR_KEYS[2]!);
    const r3Empty = render(QuestDialogModal, {
      app: makeAppWith({ cargoKg: 0, propellantKg: 8000, provisionsCrewDays: 10, cargoLines: [] }),
      onCmd: vi.fn(),
    });
    await fireEvent.click(screen.getByRole("button", { name: /Buy Cargo \(\+market\/list\)/i }));
    expect(focusComposer).toHaveBeenCalledWith("+market/list");
    r3Empty.unmount();

    quests.openQuestDialog(GUIDED_TOUR_KEYS[2]!);
    const r3Loaded = render(QuestDialogModal, {
      app: makeAppWith({
        cargoKg: 5000,
        propellantKg: 8000,
        provisionsCrewDays: 10,
        cargoLines: [{ good: "tacsim:metals", label: "Metals", qty: 5 }],
      }),
      onCmd: vi.fn(),
    });
    await fireEvent.click(screen.getByRole("button", { name: /Plan Stickney Yards/i }));
    expect(focusComposer).toHaveBeenLastCalledWith("+ship/plan stickney");
    r3Loaded.unmount();

    // 2. Step 5 with 2t cargo -> Clear Hold (+market/list); empty cargo (8d provisions OK) -> Refit Dray-P
    quests.openQuestDialog(GUIDED_TOUR_KEYS[4]!);
    const r5Blocked = render(QuestDialogModal, {
      app: makeAppWith({
        cargoKg: 2000,
        propellantKg: 8000,
        provisionsCrewDays: 8,
        cargoLines: [{ good: "tacsim:metals", label: "Metals", qty: 2 }],
      }),
      onCmd: vi.fn(),
    });
    await fireEvent.click(screen.getByRole("button", { name: /Clear Hold \(\+market\/list\)/i }));
    expect(focusComposer).toHaveBeenLastCalledWith("+market/list");
    r5Blocked.unmount();

    quests.openQuestDialog(GUIDED_TOUR_KEYS[4]!);
    const r5Clear = render(QuestDialogModal, {
      app: makeAppWith({ cargoKg: 0, propellantKg: 8000, provisionsCrewDays: 8, cargoLines: [] }),
      onCmd: vi.fn(),
    });
    await fireEvent.click(screen.getByRole("button", { name: /Refit Dray-P/i }));
    expect(focusComposer).toHaveBeenLastCalledWith("+coop/refit prospector");
    r5Clear.unmount();

    // 3. Step 6 post-mine with 0t in hold -> Recover Rig; with 1t carbon_ore stowed -> Plan Ceres Freeport
    quests.openQuestDialog(GUIDED_TOUR_KEYS[5]!);
    const r6Hopper = render(QuestDialogModal, {
      app: makeAppWith({ cargoKg: 0, propellantKg: 8000, provisionsCrewDays: 10, cargoLines: [] }),
      onCmd: vi.fn(),
    });
    await fireEvent.click(screen.getByRole("button", { name: "Recover Rig" }));
    expect(focusComposer).toHaveBeenLastCalledWith("+tv/1 recover go");
    r6Hopper.unmount();

    quests.openQuestDialog(GUIDED_TOUR_KEYS[5]!);
    render(QuestDialogModal, {
      app: makeAppWith({
        cargoKg: 1000,
        propellantKg: 8000,
        provisionsCrewDays: 10,
        cargoLines: [{ good: "tacsim:carbon_ore", label: "Carbon Ore", qty: 1 }],
      }),
      onCmd: vi.fn(),
    });
    await fireEvent.click(screen.getByRole("button", { name: /Plan Ceres Freeport/i }));
    expect(focusComposer).toHaveBeenLastCalledWith("+ship/plan ceres");
  });

  it("surfaces cargo shortfall in sailing preflight, shows Step 6 recover-rig hint, and hides redundant Recover Rig prep once ore is stowed", () => {
    const quests = new QuestsStore();
    quests.observeRigStatus({ rig: { slot: 1, state: "out" } });
    quests.applyFrame({
      schema: 1,
      room_id: "#18",
      room_name: "Exchange Hall",
      active: [
        {
          key: GUIDED_TOUR_KEYS[2],
          title: "Metals Down the Corridor",
          next_room_entry: "room.p07_receiving",
          checkpoints: [
            {
              id: "deliver_metals",
              title: "Buy 5t metals and deliver to Stickney Yards",
              instructions: "Buy 5t metals then +ship/plan stickney and sell.",
              checked: false,
              live_ready: false,
            },
          ],
        },
        {
          key: GUIDED_TOUR_KEYS[5],
          title: "Scan, Sound, and Mine a Landing Site",
          next_room_entry: "room.c07_exchange",
          checkpoints: [
            { id: "scan_landing_site", title: "Scan site", instructions: "+tv/1 scan go", checked: true, live_ready: true },
            { id: "sound_pocket", title: "Sound pocket", instructions: "+tv/1 sound go", checked: true, live_ready: true },
            { id: "mine_carbon_ore", title: "Mine 1t carbon_ore", instructions: "+tv/1 mine go", checked: true, live_ready: true },
          ],
        },
      ],
      available: [],
      completed: [],
    });

    const makeApp = (cargoLines: Array<{ good: string; label: string; qty: number }>) =>
      ({
        quests,
        tacsim: {
          trade: {
            hullId: "#99",
            stowage: {
              cargoKg: cargoLines.reduce((acc, l) => acc + l.qty * 1000, 0),
              propellantKg: 10_000,
              provisionsCrewDays: 12,
              cargoLines,
            },
          },
        },
        focusComposer: vi.fn(),
      }) as unknown as GameApp;

    // 1. Step 3 with 0t metals -> preflight explicitly explains cargo shortfall (✗ metals 0/5) in Dialog and Log
    quests.openQuestDialog(GUIDED_TOUR_KEYS[2]!);
    const dlg3Empty = render(QuestDialogModal, { app: makeApp([]), onCmd: vi.fn() });
    const pf3Empty = screen.getByLabelText("quest sailing preflight");
    expect(pf3Empty.textContent).toContain("[CARGO MISSING]");
    expect(pf3Empty.textContent).toContain("✗ metals 0/5");
    dlg3Empty.unmount();

    // 2. Step 6 post-mine with 0t carbon_ore -> crimson .recover alert + recover rig hint + live Ship Hold readout, suppresses premature [READY TO LEAVE], keeps Recover Rig prep chip
    quests.openQuestDialog(GUIDED_TOUR_KEYS[5]!);
    const dlg6Recover = render(QuestDialogModal, { app: makeApp([]), onCmd: vi.fn() });
    const hold6Recover = screen.getByLabelText("quest hold progress");
    expect(hold6Recover.textContent).toContain("[RECOVER RIG FIRST]");
    expect(hold6Recover.textContent).toContain("recover rig (+tv/1 recover go)");
    expect(hold6Recover.classList.contains("recover")).toBe(true);
    expect(screen.getByLabelText("ship hold telemetry").textContent).toContain("Ship Hold: 0.0t cargo · 10t propellant · 12d provisions");
    expect(screen.queryByLabelText("quest sailing preflight")).toBeNull();
    expect(screen.getByLabelText("surface prospecting quick commands")).toBeTruthy();
    dlg6Recover.unmount();

    // 3. Step 6 post-mine with 1t carbon_ore stowed -> emerald [ORE HOLD READY] + updated Ship Hold, shows [READY TO LEAVE] -> Ceres Freeport, hides redundant Recover Rig prep strip
    quests.openQuestDialog(GUIDED_TOUR_KEYS[5]!);
    const dlg6Stowed = render(QuestDialogModal, {
      app: makeApp([{ good: "tacsim:carbon_ore", label: "Carbon Ore", qty: 1 }]),
      onCmd: vi.fn(),
    });
    const hold6Ok = screen.getByLabelText("quest hold progress");
    expect(hold6Ok.textContent).toContain("[ORE HOLD READY]");
    expect(hold6Ok.classList.contains("ready")).toBe(true);
    expect(hold6Ok.classList.contains("recover")).toBe(false);
    expect(screen.getByLabelText("ship hold telemetry").textContent).toContain("Ship Hold: 1.0t cargo · 10t propellant · 12d provisions");
    const pf6Ready = screen.getByLabelText("quest sailing preflight");
    expect(pf6Ready.textContent).toContain("[READY TO LEAVE]");
    expect(pf6Ready.classList.contains("ready")).toBe(false);
    expect(pf6Ready.textContent).toContain("→ Ceres Freeport");
    expect(screen.queryByLabelText("surface prospecting quick commands")).toBeNull();
    dlg6Stowed.unmount();

    // 4. Active Log tab mirrors cargo shortfall on Step 3, crimson [RECOVER RIG FIRST] on Step 6, and live Ship Hold telemetry
    quests.openLog("active");
    const logView = render(QuestDialogModal, { app: makeApp([]), onCmd: vi.fn() });
    const preflights = screen.getAllByLabelText("quest sailing preflight");
    expect(preflights).toHaveLength(1);
    expect(preflights[0]!.textContent).toContain("✗ metals 0/5");
    const logHolds = screen.getAllByLabelText("quest hold progress");
    const recoverLogHold = logHolds.find((el) => el.textContent?.includes("[RECOVER RIG FIRST]"));
    expect(recoverLogHold?.classList.contains("recover")).toBe(true);
    expect(logView.container.textContent).toContain("recover rig (+tv/1 recover go)");
    expect(logView.container.textContent).toContain("Ship Hold: 0.0t cargo · 10t propellant · 12d provisions");
    logView.unmount();
  });

  it("guards Quest Dialog, Quest Log Active cards, and 7-step Roadmap against premature Step 6 Complete while 0t ore is stowed", async () => {
    const quests = new QuestsStore();
    quests.observeRigStatus({ rig: { slot: 1, state: "out" } });
    quests.applyFrame({
      schema: 1,
      room_id: "#19",
      room_name: "Exchange Hall",
      active: [
        {
          key: GUIDED_TOUR_KEYS[5],
          title: "Scan, Sound, and Mine a Landing Site",
          giver_id: "#31",
          giver_name: "Rosalind Qureshi-Mbeki",
          turn_in_id: "#31",
          turn_in_name: "Rosalind Qureshi-Mbeki",
          next_room_entry: "room.c07_exchange",
          next_step: "Recover rig and report back",
          ready_to_finish: true,
          can_finish_now: false,
          finish_cmd: "+quest/finish #31=tok6",
          checkpoints: [
            { id: "scan_landing_site", title: "Scan", instructions: "+tv/1 scan go", checked: true, live_ready: true },
            { id: "sound_mineral_pocket", title: "Sound", instructions: "+tv/1 sound go", checked: true, live_ready: true },
            { id: "mine_carbon_ore", title: "Mine 1t carbon_ore", instructions: "+tv/1 mine go", checked: true, live_ready: true },
          ],
        },
      ],
      available: [],
      completed: [],
    });

    const focusComposer = vi.fn();
    const onCmd = vi.fn();
    const makeApp = (cargoLines: Array<{ good: string; label: string; qty: number }>) =>
      ({
        quests,
        tacsim: {
          trade: {
            hullId: "#99",
            stowage: {
              cargoKg: cargoLines.reduce((acc, l) => acc + l.qty * 1000, 0),
              propellantKg: 10_000,
              provisionsCrewDays: 10,
              cargoLines,
            },
          },
        },
        focusComposer,
      }) as unknown as GameApp;

    // 1. Dialog with the giver elsewhere & 0t ore -> crimson ! crest, Recover Rig First pill, crimson Recover Rig CTA (NO Complete Quest)
    quests.openQuestDialog(GUIDED_TOUR_KEYS[5]!);
    const dlgBlocked = render(QuestDialogModal, { app: makeApp([]), onCmd });
    expect(dlgBlocked.container.querySelector(".qbadge")?.getAttribute("data-marker")).toBe("recover");
    expect(dlgBlocked.container.querySelector(".qbadge")?.textContent).toBe("!");
    expect(dlgBlocked.container.textContent).toContain("Recover Rig First");
    expect(dlgBlocked.container.textContent).not.toContain("Ready to Complete");
    expect(screen.queryByRole("button", { name: /^Complete Quest$/ })).toBeNull();
    const dlgRecBtn = screen.getByRole("button", { name: /^Recover Rig$/ });
    expect(dlgRecBtn.classList.contains("recover")).toBe(true);
    await fireEvent.click(dlgRecBtn);
    expect(focusComposer).toHaveBeenCalledWith("+tv/1 recover go");
    expect(onCmd).not.toHaveBeenCalled();
    dlgBlocked.unmount();

    // 2. Quest Log Active tab & 7-step roadmap with 0t ore -> crimson ! step 6 pill & Recover Rig CTA (NO Complete)
    quests.openLog("active");
    const logBlocked = render(QuestDialogModal, { app: makeApp([]), onCmd });
    const step6Pill = logBlocked.container.querySelector(".tour-step.recover");
    expect(step6Pill).toBeTruthy();
    expect(step6Pill?.textContent).toContain("6. Surface Mining");
    expect(step6Pill?.querySelector(".tour-step-badge")?.textContent).toBe("!");
    expect(logBlocked.container.querySelector('.mini-sym[data-marker="recover"]')).toBeTruthy();
    expect(screen.queryByRole("button", { name: /^Complete$/ })).toBeNull();
    expect(screen.getByRole("button", { name: /^Recover Rig$/ }).classList.contains("recover")).toBe(true);
    logBlocked.unmount();

    // 3. Once 1t carbon_ore is stowed and the player stands with the giver -> Dialog Complete Quest & gold ? resume
    quests.active[0]!.canFinishNow = true;
    quests.openQuestDialog(GUIDED_TOUR_KEYS[5]!);
    const dlgReady = render(QuestDialogModal, {
      app: makeApp([{ good: "tacsim:carbon_ore", label: "Carbon Ore", qty: 1 }]),
      onCmd,
    });
    expect(dlgReady.container.querySelector(".qbadge")?.getAttribute("data-marker")).toBe("turn_in");
    expect(dlgReady.container.textContent).toContain("Ready to Complete");
    await fireEvent.click(screen.getByRole("button", { name: /^Complete Quest$/ }));
    expect(onCmd).toHaveBeenCalledWith("+quest/finish #31=tok6");
    dlgReady.unmount();
  });

  it("shows between-steps off-port preflight readiness and Step Ashore CTA on Quest Log Active and Completed tabs", async () => {
    const quests = new QuestsStore();
    quests.applyFrame({
      schema: 1,
      active: [],
      available: [],
      completed: GUIDED_TOUR_KEYS.slice(0, 3).map((key, i) => ({ key, title: `Step ${i + 1}` })),
    });
    const focusComposer = vi.fn();
    const makeApp = (storesDays: number, aboard: boolean) =>
      ({
        quests,
        tacsim: {
          isAboardShip: aboard,
          ambient: {
            port: "ceres",
            docked: aboard,
            settledPad: false,
            ownStowage: {
              cargoKg: 0,
              propellantKg: 12_000,
              provisionsCrewDays: storesDays,
              cargoLines: [],
            },
          },
        },
        focusComposer,
      }) as unknown as GameApp;

    // 1. Active tab while aboard docked at Ceres with 0d provisions -> [CHECK BEFORE UNDOCK] + Step Ashore CTA
    quests.openLog("active");
    const vActive = render(QuestDialogModal, { app: makeApp(0, true), onCmd: vi.fn() });
    const pfActive = screen.getByLabelText("next guided sailing preflight");
    expect(pfActive.textContent).toContain("[PROVISIONS SHORT]");
    expect(pfActive.textContent).toContain("→ Stickney Yards");
    expect(pfActive.textContent).toContain("Step ashore (+ship/leave) → Co-op Chandlery");
    await fireEvent.click(screen.getByRole("button", { name: "Step Ashore (+ship/leave)" }));
    expect(focusComposer).toHaveBeenCalledWith("+ship/leave");
    vActive.unmount();

    // 2. Completed tab while ashore at Ceres with 0d provisions -> Restock provisions at Co-op Chandlery
    quests.openLog("completed");
    const vDone = render(QuestDialogModal, { app: makeApp(0, false), onCmd: vi.fn() });
    const pfDone = screen.getByLabelText("next guided sailing preflight");
    expect(pfDone.textContent).toContain("[PROVISIONS SHORT]");
    expect(pfDone.textContent).toContain("Restock provisions at Co-op Chandlery");
    vDone.unmount();
  });

  it("names the turn-in on the check only beside the person who takes the quest in", () => {
    for (const [here, name] of [
      [false, "Verify Step"],
      [true, "Verify & Turn In"],
    ] as const) {
      const quests = new QuestsStore();
      quests.applyFrame({
        schema: 1,
        active: [
          {
            key: GUIDED_TOUR_KEYS[1]!,
            title: "Stock the Locker and Tanks",
            category: "guided",
            giver_id: "#55",
            turn_in_id: "#55",
            turn_in_here: here,
            can_check_now: true,
            check_cmd: "+quest/check #55=tok1",
            checkpoints: [{ id: "buy_propellant", title: "Buy propellant", checked: false, live_ready: true }],
          },
        ],
        available: [],
        completed: [],
      });
      quests.openQuestDialog(GUIDED_TOUR_KEYS[1]!);
      const app = { quests, tacsim: { ambient: {} }, focusComposer: vi.fn() } as unknown as GameApp;
      const view = render(QuestDialogModal, { app, onCmd: vi.fn() });
      expect(screen.getByRole("button", { name })).toBeTruthy();
      view.unmount();
    }
  });

  it("Wave 162: 1-click Verify & Turn In chains +quest/check to +quest/finish and auto-reopens same-NPC follow-up", async () => {
    const quests = new QuestsStore();
    const step1 = GUIDED_TOUR_KEYS[0]!;
    const step2 = GUIDED_TOUR_KEYS[1]!;
    quests.applyFrame({
      schema: 1,
      room_id: "#15",
      room_name: "Co-op Registry",
      active: [
        {
          key: step1,
          title: "First Berth: Enroll in the Belt Co-op",
          category: "guided",
          giver_id: "#55",
          giver_name: "Ilse Oduya-Brandt",
          turn_in_id: "#55",
          turn_in_name: "Ilse Oduya-Brandt",
          turn_in_here: true,
          can_check_now: true,
          can_finish_now: false,
          check_cmd: "+quest/check #55=tok1",
          finish_cmd: "+quest/finish #55=tok1",
          checkpoints: [
            { id: "enroll", title: "Enroll in Belt Co-op", checked: false, live_ready: true },
          ],
        },
      ],
      available: [],
      completed: [],
    });
    quests.openNpcDialog("#55");

    const cmds: string[] = [];
    const app = { quests, tacsim: { ambient: {} }, focusComposer: vi.fn() } as unknown as GameApp;
    const view = render(QuestDialogModal, { app, onCmd: (c: string) => cmds.push(c) });

    // 1. Clicking "Verify & Turn In" emits +quest/check and arms auto-finish
    await fireEvent.click(screen.getByRole("button", { name: /^Verify & Turn In$/ }));
    expect(cmds).toEqual(["+quest/check #55=tok1"]);

    // 2. Server replies with can_finish_now=true -> automatically chains +quest/finish!
    quests.applyFrame({
      schema: 1,
      room_id: "#15",
      room_name: "Co-op Registry",
      active: [
        {
          key: step1,
          title: "First Berth: Enroll in the Belt Co-op",
          category: "guided",
          giver_id: "#55",
          giver_name: "Ilse Oduya-Brandt",
          turn_in_id: "#55",
          turn_in_name: "Ilse Oduya-Brandt",
          turn_in_here: true,
          can_check_now: false,
          can_finish_now: true,
          ready_to_finish: true,
          check_cmd: "+quest/check #55=tok1",
          finish_cmd: "+quest/finish #55=tok1",
          checkpoints: [
            { id: "enroll", title: "Enroll in Belt Co-op", checked: true, live_ready: true },
          ],
        },
      ],
      available: [],
      completed: [],
    });
    await tick();
    expect(cmds).toEqual(["+quest/check #55=tok1", "+quest/finish #55=tok1"]);
    expect(quests.dialogOpen).toBe(false);

    // 3. Server confirms Step 1 done and Step 2 unlocked on Ilse (#55) -> dialog reopens onto Step 2 offer!
    quests.applyFrame({
      schema: 1,
      room_id: "#15",
      room_name: "Co-op Registry",
      active: [],
      available: [
        {
          key: step2,
          title: "Provisions and Reaction Mass",
          category: "guided",
          giver_id: "#55",
          giver_name: "Ilse Oduya-Brandt",
          turn_in_id: "#55",
          turn_in_name: "Ilse Oduya-Brandt",
          accept_cmd: "+quest/accept #55=tok2",
          checkpoints: [],
        },
      ],
      completed: [{ key: step1, title: "First Berth: Enroll in the Belt Co-op" }],
    });
    await tick();
    expect(quests.dialogOpen).toBe(true);
    expect(quests.dialogQuestKey).toBe(step2);
    expect(screen.getByRole("button", { name: /^Accept Quest$/ })).toBeTruthy();

    view.unmount();
  });

  it("Wave 184: Quest Dialog and Log preflight evaluates live sky.chart fuel/stores burn, real ETA, and destination cargo payout", () => {
    const quests = new QuestsStore();
    quests.applyFrame({
      schema: 1,
      room_id: "#18",
      room_name: "Exchange Hall",
      active: [
        {
          key: GUIDED_TOUR_KEYS[2],
          title: "Metals Down the Corridor",
          next_room_entry: "room.p07_receiving",
          checkpoints: [
            {
              id: "deliver_metals",
              title: "Buy 5t metals and deliver to Stickney Yards",
              instructions: "Buy 5t metals then +ship/plan stickney and sell.",
              checked: false,
              live_ready: false,
            },
          ],
        },
      ],
      available: [],
      completed: [],
    });

    const chartFrame = {
      chart: {
        vantage: { body: "ceres", port: "ceres" },
        routes: [
          {
            to: "Stickney Yards",
            venue: "stickney",
            body: "phobos",
            loaded: { burn_t: 50, crew_days: 5, total_s: 356_451 },
            empty: { burn_t: 45, crew_days: 5, total_s: 356_451 },
          },
        ],
      },
    };

    const makeApp = (propellantKg: number, provisionsCrewDays: number) =>
      ({
        quests,
        chart: { frame: chartFrame },
        tacsim: {
          trade: {
            hullId: "#104",
            stowage: {
              cargoKg: 40_000,
              propellantKg,
              provisionsCrewDays,
              cargoLines: [
                { good: "metals", label: "Metals", qty: 30 },
                { good: "water_ice", label: "Water Ice", qty: 10 },
              ],
            },
          },
        },
        focusComposer: vi.fn(),
      }) as unknown as GameApp;

    // 1. 10t fuel & 2d stores against 50t / 5d Stickney route -> [CHECK BEFORE UNDOCK] with deficits, real ETA, & cargo payout
    quests.openQuestDialog(GUIDED_TOUR_KEYS[2]!);
    const lowView = render(QuestDialogModal, { app: makeApp(10_000, 2), onCmd: vi.fn() });
    const pfLow = screen.getByLabelText("quest sailing preflight");
    expect(pfLow.classList.contains("ready")).toBe(false);
    expect(pfLow.textContent).toContain("[FUEL AND PROVISIONS SHORT]");
    expect(pfLow.textContent).toContain("Fuel 10/50 t (40 t short)");
    expect(pfLow.textContent).toContain("Provisions 2/5 d (3 d short)");
    expect(pfLow.textContent).toContain("4.1 IC days, ~4h 08m real");
    expect(pfLow.textContent).toContain("Cargo ~10400cr");
    lowView.unmount();

    // 2. Refueled to 55t & 10d -> [READY TO LEAVE], never green, with 55/50t, 10/5d, real ETA, & Cargo ~10400cr
    quests.openQuestDialog(GUIDED_TOUR_KEYS[2]!);
    const okView = render(QuestDialogModal, { app: makeApp(55_000, 10), onCmd: vi.fn() });
    const pfOk = screen.getByLabelText("quest sailing preflight");
    expect(pfOk.classList.contains("ready")).toBe(false);
    expect(pfOk.textContent).toContain("[READY TO LEAVE]");
    expect(pfOk.classList.contains("ready")).toBe(false);
    expect(pfOk.textContent).toContain("Fuel 55/50 t");
    expect(pfOk.textContent).toContain("Provisions 10/5 d");
    expect(pfOk.textContent).toContain("4.1 IC days, ~4h 08m real");
    expect(pfOk.textContent).toContain("Cargo ~10400cr");
    okView.unmount();
  });

  it("Wave KO: hides Step Ashore restock prompts and +ship/plan CTAs when wrecked, docking, or under way", () => {
    const quests = new QuestsStore();
    quests.applyFrame({
      schema: 1,
      room_id: "#99",
      room_name: "Bridge",
      active: [],
      available: [],
      completed: [
        { key: GUIDED_TOUR_KEYS[0]!, title: "Step 1" },
        { key: GUIDED_TOUR_KEYS[1]!, title: "Step 2" },
        { key: GUIDED_TOUR_KEYS[2]!, title: "Step 3" },
      ],
    });

    const makeLogApp = (opts: {
      hullPct?: number;
      docking?: boolean;
      voyage?: Record<string, unknown> | null;
    }) =>
      ({
        quests,
        picture: {
          spaceMode: opts.docking ? "docking" : "cockpit",
          spaceDockingData: opts.docking ? { active: true, target_label: "Ceres Bay 2" } : null,
        },
        tacsim: {
          isAboardShip: true,
          ambient: { port: "ceres", settledPad: false },
          spaceFire: typeof opts.hullPct === "number" ? { hullPct: opts.hullPct } : null,
          trade: {
            hullId: "#99",
            hullPort: "ceres",
            voyage: opts.voyage ?? null,
            stowage: {
              cargoKg: 0,
              propellantKg: 12_000,
              provisionsCrewDays: 0,
              cargoLines: [],
            },
          },
        },
        focusComposer: vi.fn(),
      }) as unknown as GameApp;

    // 1. Docked aboard at Ceres with 0d provisions -> shows Step Ashore (+ship/leave) & Sail CTA
    quests.openLog("active");
    const dockedView = render(QuestDialogModal, { app: makeLogApp({ hullPct: 95 }), onCmd: vi.fn() });
    expect(screen.getByRole("button", { name: "Step Ashore (+ship/leave)" })).toBeTruthy();
    expect(screen.getByRole("button", { name: /Sail → Stickney Yards/ })).toBeTruthy();
    expect(screen.getByLabelText("next guided sailing preflight").textContent).toContain("Step ashore (+ship/leave)");
    dockedView.unmount();

    // 2. Active 6-DOF docking -> hides Step Ashore (+ship/leave), ashore hint, and Sail CTA
    quests.openLog("active");
    const dockingView = render(QuestDialogModal, { app: makeLogApp({ hullPct: 95, docking: true }), onCmd: vi.fn() });
    expect(screen.queryByRole("button", { name: "Step Ashore (+ship/leave)" })).toBeNull();
    expect(screen.queryByRole("button", { name: /Sail → Stickney Yards/ })).toBeNull();
    expect(screen.getByLabelText("next guided sailing preflight").textContent).not.toContain("Step ashore (+ship/leave)");
    dockingView.unmount();

    // 3. Hull wrecked -> hides Step Ashore (+ship/leave), ashore hint, and Sail CTA
    quests.openLog("active");
    const wreckView = render(QuestDialogModal, { app: makeLogApp({ hullPct: 0 }), onCmd: vi.fn() });
    expect(screen.queryByRole("button", { name: "Step Ashore (+ship/leave)" })).toBeNull();
    expect(screen.queryByRole("button", { name: /Sail → Stickney Yards/ })).toBeNull();
    expect(screen.getByLabelText("next guided sailing preflight").textContent).not.toContain("Step ashore (+ship/leave)");
    wreckView.unmount();

    // 4. Voyage under way -> hides Step Ashore (+ship/leave) and ashore hint
    quests.openLog("active");
    const underWayView = render(QuestDialogModal, {
      app: makeLogApp({ hullPct: 95, voyage: { from: "ceres", to: "stickney" } }),
      onCmd: vi.fn(),
    });
    expect(screen.queryByRole("button", { name: "Step Ashore (+ship/leave)" })).toBeNull();
    expect(screen.getByLabelText("next guided sailing preflight").textContent).not.toContain("Step ashore (+ship/leave)");
    underWayView.unmount();
  });

  it("Wave LA: hides blocked suggested +market/list, +ship/undock, +ship/leave, and +tv/bay actions in active quest dialog and log when aboard hull is wrecked, docking, or under way", () => {
    const quests = new QuestsStore();
    quests.applyFrame({
      schema: 1,
      room_id: "#99",
      room_name: "Bridge",
      active: [
        {
          key: GUIDED_TOUR_KEYS[1]!,
          title: "Stock the Locker and Tanks",
          category: "guided",
          next_room_entry: "room.c07_exchange",
          checkpoints: [
            {
              id: "buy_fuel",
              title: "Buy propellant",
              instructions: "Use +market/list at the Exchange.",
              checked: false,
              live_ready: false,
            },
          ],
        },
      ],
      available: [],
      completed: [],
    });

    const makeDialogApp = (opts: { hullPct?: number; docking?: boolean; underway?: boolean }) =>
      ({
        quests,
        picture: {
          spaceMode: opts.docking ? "docking" : "cockpit",
          spaceDockingData: opts.docking ? { active: true } : null,
        },
        tacsim: {
          isAboardShip: true,
          ambient: { port: "ceres", settledPad: false },
          spaceFire: { hullPct: opts.hullPct ?? 95 },
          trade: {
            hullId: "#99",
            hullPort: "ceres",
            voyage: opts.underway ? { status: "departing", destination: "Stickney Yards" } : null,
            stowage: {
              cargoKg: 0,
              propellantKg: 2_000,
              provisionsCrewDays: 0,
              cargoLines: [],
            },
          },
        },
        focusComposer: vi.fn(),
      }) as unknown as GameApp;

    // Healthy docked baseline shows suggested +market/list button in Quest Dialog & Log
    quests.openQuestDialog(GUIDED_TOUR_KEYS[1]!);
    const okDlg = render(QuestDialogModal, { app: makeDialogApp({}), onCmd: vi.fn() });
    expect(screen.queryByRole("button", { name: /\+market\/list|Market|Stock/i })).not.toBeNull();
    okDlg.unmount();

    // Wrecked, docking, and departing voyage hide +market/list button in Quest Dialog & Log
    for (const opts of [{ hullPct: 0 }, { docking: true }, { underway: true }]) {
      quests.openQuestDialog(GUIDED_TOUR_KEYS[1]!);
      const dlg = render(QuestDialogModal, { app: makeDialogApp(opts), onCmd: vi.fn() });
      expect(screen.queryByRole("button", { name: /\+market\/list|Market|Stock/i })).toBeNull();
      dlg.unmount();

      quests.openLog("active");
      const log = render(QuestDialogModal, { app: makeDialogApp(opts), onCmd: vi.fn() });
      expect(screen.queryByRole("button", { name: /\+market\/list|Market|Stock/i })).toBeNull();
      log.unmount();
    }
  });
});
