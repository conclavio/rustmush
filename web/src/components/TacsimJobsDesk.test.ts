// @vitest-environment jsdom
// The Jobs & Crew tab against a recorded server (doc 53 unit CL.37). What its lines say is in `jobsDesk.test.ts`. This
// holds what it asks for and what a press does.

import { cleanup, fireEvent, render, screen, within } from "@testing-library/svelte";
import { tick } from "svelte";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

import TacsimPortModals from "./TacsimPortModals.svelte";
import { LATENCY_MS, RecordedServer, sample } from "$lib/fixtures/recordedServer";
import { GATHER_MS } from "$lib/stores/portFeeds.svelte";

type Frame = Record<string, any>;

let server: RecordedServer;
const pass = async (): Promise<void> => {
  await tick();
  vi.advanceTimersByTime(GATHER_MS + LATENCY_MS);
  await tick();
};
const jobs = (): Frame => server.frames["port.jobs"]!;
const button = (box: HTMLElement, name: string | RegExp): HTMLButtonElement => within(box).getByRole<HTMLButtonElement>("button", { name });
const box = (name: string): HTMLElement => screen.getByRole("group", { name });

async function openTab(tab = "Jobs & Crew"): Promise<void> {
  server.app.tacsim.openModal("trade");
  render(TacsimPortModals, { props: { app: server.app, onCmd: (cmd: string) => server.app.press(cmd) } });
  await fireEvent.click(screen.getByRole("button", { name: tab }));
  await pass();
}
const asked = (feed: string): Frame[] => server.asked.filter((ask) => ask.feed === feed).map(({ params }) => params);

beforeEach(() => {
  vi.useFakeTimers();
  server = new RecordedServer();
});
afterEach(() => {
  cleanup();
  vi.useRealTimers();
});

describe("the job board", () => {
  it("asks for the sections of the tab and sends no command", async () => {
    await openTab();
    expect(server.commands).toEqual([]);
    expect(asked("port.jobs")).toEqual([{ sections: ["board", "work", "crew_for_hire", "crew"] }]);
    // The window shows the filed sailing plan too, which is in `hulls`.
    expect(asked("port.fleet")).toEqual([{ sections: ["hulls", "passengers"] }]);
    expect(asked("port.operations")).toEqual([{ sections: ["salvage", "used_hulls"] }]);
  });

  it("names the pay and the bond before a haul is taken, and takes it once", async () => {
    await openTab();
    const haul = box("Haul 19: 3 of metal concentrate to Stickney Yards");
    const take = button(haul, "Take");
    await fireEvent.click(take);
    expect(server.commands).toEqual([]);
    expect(take.textContent?.trim()).toBe("Confirm: Take haul 19 for 200.00cr, and leave a bond of 150.00cr");
    server.asked.length = 0;
    await fireEvent.click(take);
    await fireEvent.click(take);
    expect(server.commands).toEqual(["+haul/accept 19 go"]);
    await pass();
    // The board has no hint, so it is asked for again.
    expect(asked("port.jobs")).toEqual([{ sections: ["board", "work", "crew_for_hire", "crew"] }]);
  });

  it.each(["haul", "escort", "retrieval"])("is asked for again when the player posts a job: %s", async (kind) => {
    await openTab();
    // An organization's haul does not wait for what is in the player's own locker.
    if (kind === "haul") await fireEvent.input(screen.getByLabelText("haul post as organization"), { target: { value: "org:vcc" } });
    if (kind === "escort") {
      await fireEvent.change(screen.getByLabelText("escort contract mode"), { target: { value: "haul" } });
      await fireEvent.input(screen.getByLabelText("escort haul job id"), { target: { value: "19" } });
    }
    if (kind === "retrieval") await fireEvent.input(screen.getByLabelText("retrieval hull ref"), { target: { value: "#892" } });
    server.asked.length = 0;
    await fireEvent.click(screen.getByRole("button", { name: new RegExp(`^Post ${kind}`, "i") }));
    await pass();
    expect([server.commands, asked("port.jobs")]).toEqual([[], []]);
    if (kind !== "retrieval") expect(screen.getByText(/Press again to send/).textContent).toContain("sets the fee of 250.00 Cr aside");
    await fireEvent.click(screen.getByRole("button", { name: new RegExp(`^Confirm Post ${kind}`, "i") }));
    await pass();
    expect(server.commands).toHaveLength(1);
    expect(server.commands[0]).toMatch(/ go$/);
    expect(asked("port.jobs")).toEqual([{ sections: ["board", "work"] }]);
  });

  it("asks for one kind and for the board of another port", async () => {
    await openTab();
    server.asked.length = 0;
    await fireEvent.click(button(box("job board filter"), "Armed Escort"));
    await pass();
    expect(asked("port.jobs")).toEqual([{ sections: ["board"], kind: "escort" }]);
    server.asked.length = 0;
    await fireEvent.change(screen.getByLabelText("job board venue"), { target: { value: "stickney" } });
    await pass();
    expect(asked("port.jobs")).toEqual([{ sections: ["board"], venue: "stickney", kind: "escort" }]);
    expect(server.commands).toEqual([]);
  });

  it("puts the jobs for the planned port on top, and leaves out what the player cannot take", async () => {
    server.app.tacsim.selectedDestination = "stickney";
    await openTab();
    const titles = (): (string | null)[] => within(box("job board")).getAllByRole("group").map((group) => group.getAttribute("aria-label"));
    expect(titles().slice(0, 4).map((title) => title!.split(":")[0])).toEqual(["Haul 19", "Escort 20", "Passage #805", "Retrieval #585"]);
    await fireEvent.click(button(box("job board filter"), "Takeable Only"));
    expect(titles().map((title) => title!.split(":")[0])).toEqual(["Haul 19", "Escort 20", "Retrieval #585", "Escort 17", "Crew #836"]);
  });

  // Done when: a player who offers to crew shows on the board.
  it("shows a player who offers to work, and a press writes a page to them", async () => {
    await openTab();
    const fill = vi.spyOn(server.app, "fillComposer").mockImplementation(() => undefined);
    await fireEvent.click(button(box("Crew #836: Hand, a rating for mining, technician"), "Page"));
    expect(fill.mock.calls).toEqual([["page Hand="]]);
    expect(server.app.tacsim.activeModal).toBeNull();
    expect(server.commands).toEqual([]);
  });

  it("shows the reason when the server refuses, and not an empty board", async () => {
    server.refusal = "You're doing that too fast.";
    await openTab();
    expect(box("job board").textContent).toContain("You're doing that too fast.");
    expect(box("job board").textContent).not.toContain("No job");
  });
});

describe("the player's own work", () => {
  // Done when: a shipper sees no Deliver button (B-251).
  it("gives the pilot the Deliver button, and the shipper none", async () => {
    const haul = jobs()["work"].rows[0] as Frame;
    Object.assign(haul, { can_deliver: true, deliver_blocked_text: null });
    await openTab();
    const title = "Haul 18: 3 of metal concentrate to Stickney Yards";
    await fireEvent.click(button(box(title), "Deliver"));
    expect(server.commands).toEqual(["+haul/deliver 18 go"]);
    Object.assign(haul, { roles: ["poster"], can_deliver: false, deliver_blocked_text: "Haul 18 is not aboard a ship of yours." });
    server.change("port.jobs/work");
    await pass();
    expect(within(box(title)).queryByRole("button", { name: "Deliver" })).toBeNull();
  });

  it("opens the sailing plan for a port that a job ends at", async () => {
    await openTab();
    await fireEvent.click(button(box("your work"), "Plan the Voyage to Ceres Freeport"));
    expect(server.app.tacsim.selectedDestination).toBe("ceres");
    expect(server.app.tacsim.activeModal).toBe("sailing");
  });
});

describe("the crew and the passengers", () => {
  beforeEach(() => {
    const { crew, crew_for_hire } = sample("port_jobs_crew.json");
    Object.assign(jobs(), { crew, crew_for_hire });
  });

  // Done when: My Crew lists a hired person, for the first time.
  it("list a hired person, who boards on one press and is discharged on two", async () => {
    await openTab();
    const ilya = box("Ilya Mendes (#802)");
    expect(ilya.textContent).toContain("The wage is 10.00cr an IC day, paid to Freeport Registry.");
    await fireEvent.click(button(ilya, "Discharge"));
    expect(server.commands).toEqual([]);
    await fireEvent.click(button(ilya, "Confirm: End the hire of Ilya Mendes and settle the last wage"));
    expect(server.commands).toEqual(["+sortie/discharge #802"]);
    await pass();
    await fireEvent.click(button(ilya, "Board"));
    expect(server.commands.at(-1)).toBe("+sortie/board #802");
  });

  it("hire on the terms that the player read, on the second press", async () => {
    await openTab();
    const hire = within(box("crew for hire")).getAllByRole<HTMLButtonElement>("button", { name: "Hire" })[0]!;
    await fireEvent.click(hire);
    expect(server.commands).toEqual([]);
    expect(hire.textContent?.trim()).toBe("Confirm: Hire Rook Adeyemi for 10.00cr an IC day");
    await fireEvent.click(hire);
    expect(server.commands).toEqual(["+sortie/hire #803=ca1d3a514ffcbf9b60b954405a84b87e504f20dda472d976a2689440acee7f23"]);
  });

  it("invite a passenger whose fare is held", async () => {
    const booking = server.frames["port.fleet"]!["passengers"] as Frame;
    Object.assign(booking["rows"][0], { phase: "booked", can_board: true, board_blocked_text: null });
    await openTab();
    await fireEvent.click(button(box("your passengers"), "Invite Aboard"));
    expect(server.commands).toEqual(["+passage/board #801"]);
  });
});

describe("the salvage desk", () => {
  it("files a claim on the second press, and says why it cannot", async () => {
    await openTab();
    const claim = box("Grey Tern (#892)");
    expect(button(claim, "File Claim").disabled).toBe(true);
    expect(claim.textContent).toContain("The registry's books for Occator Rim wait while a field is open there.");
    Object.assign((server.frames["port.operations"]!["salvage"] as Frame)["custody"].rows[0], { can_file: true, file_blocked_text: null });
    server.change("port.operations/salvage");
    await pass();
    await fireEvent.click(button(claim, "File Claim"));
    expect(server.commands).toEqual([]);
    await fireEvent.click(button(claim, "Confirm: File your claim on Grey Tern"));
    expect(server.commands).toEqual(["+salvage/claim #892 go"]);
  });

  it("contests on a ground of the player's choice, and hands evidence over", async () => {
    await openTab();
    const form = box("salvage evidence and contest");
    await fireEvent.change(screen.getByLabelText("salvage contest ground"), { target: { value: "procedure" } });
    await fireEvent.click(button(form, "Contest on This Ground"));
    await fireEvent.click(button(form, "Confirm Contest"));
    expect(button(form, "Hand Over Evidence").disabled).toBe(true);
    await fireEvent.input(screen.getByLabelText("evidence recipient"), { target: { value: "Maren" } });
    await fireEvent.click(button(form, "Hand Over Evidence"));
    await fireEvent.click(button(form, "Confirm Hand-Over"));
    await fireEvent.click(button(form, "Read Black Box"));
    expect(server.commands).toEqual(["+salvage/contest #892=procedure go", "+salvage/report #892=Maren go", "+salvage/inspect #892"]);
  });

  it("names the price of a restored hull before the press", async () => {
    server.frames["port.operations"]!["used_hulls"] = sample("port_operations_used_hulls.json")["used_hulls"];
    await openTab();
    const buy = button(box("Restored hulls for sale"), "Buy");
    await fireEvent.click(buy);
    expect(buy.textContent?.trim()).toBe("Confirm: Buy OWP-TV-02 (#567) from Tycho Mutual Assurance & Salvage for 21415.00cr");
    await fireEvent.click(buy);
    expect(server.commands).toEqual(["+salvage/buy #567 go"]);
  });
});

describe("the cards of the profit advisor", () => {
  it("take a stacked job on the second press, in the ship that can guard her (B-261)", async () => {
    const guard = jobs()["board"].rows[2] as Frame;
    jobs()["board"].rows = [guard];
    guard["escort"].with.reverse();
    await openTab("Works & Yard");
    await fireEvent.click(screen.getByRole("button", { name: "Smelt & Route Advisor" }));
    await pass();
    const card = screen.getByLabelText("optimal cargo mix and contract stacker");
    expect(card.textContent).toMatch(/Est\. Profit \+\S+ before fuel/);
    await fireEvent.click(button(card, "Take"));
    expect(server.commands).toEqual([]);
    await fireEvent.click(button(card, "Confirm: Take escort 20 with Sentry (#468) for 300.00cr"));
    expect(server.commands).toEqual(["+escort/accept 20 with=#468 go"]);
  });

  it("open the tab in place of a command that prints the same", async () => {
    await openTab("Works & Yard");
    await fireEvent.click(screen.getByRole("button", { name: "Smelt & Route Advisor" }));
    await fireEvent.click(screen.getByRole("button", { name: "Crew Terms" }));
    await pass();
    expect(box("crew for hire")).toBeTruthy();
    expect(server.commands).toEqual([]);
  });

  it("say what the crew costs, and that it was not read", async () => {
    jobs()["crew"] = sample("port_jobs_crew.json")["crew"];
    await openTab("Works & Yard");
    await fireEvent.click(screen.getByRole("button", { name: "Smelt & Route Advisor" }));
    const card = (): string => screen.getByLabelText("crew payroll and passage burn economics").textContent!;
    expect(card()).toContain("What your crew and your passengers cost was not read.");
    await pass();
    expect(card()).toContain("1 crew · 1 pax");
    expect(server.commands).toEqual([]);
  });
});
