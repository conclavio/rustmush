// @vitest-environment jsdom
// The request layer of the port feeds (doc 53 unit CL.20a) against a recorded server. Every window
// that moves onto a feed gets a test here: open it, and expect no command from it.
import { render, screen } from "@testing-library/svelte";
import { tick } from "svelte";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

import PortWindow from "../fixtures/PortWindow.svelte";
import { LATENCY_MS, RecordedServer, sample } from "../fixtures/recordedServer";
import TacsimPortModals from "../../components/TacsimPortModals.svelte";
import { ANSWER_MS, GATHER_MS, gateButton, PASSAGE_FEED, WHOLE, type SectionView } from "./portFeeds.svelte";

const ANSWERED_MS = GATHER_MS + LATENCY_MS;

let server: RecordedServer;
beforeEach(() => {
  vi.useFakeTimers();
  server = new RecordedServer();
  vi.advanceTimersByTime(ANSWERED_MS);
});
afterEach(() => vi.useRealTimers());

const feeds = () => server.app.portFeeds;
const view = (feed: string, section: string, params = {}) => feeds().view(feed, section, params);

/** The section as data, or a failed test. */
function data(feed: string, section: string, params = {}): SectionView & { state: "data" } {
  const got = view(feed, section, params);
  if (got.state !== "data") throw new Error(`${feed} ${section} is ${JSON.stringify(got)}`);
  return got;
}

describe("asking", () => {
  it("asks once for each feed, for all the sections on the screen, and sends no command", () => {
    feeds().show("port.fleet", ["hulls"]);
    feeds().show("port.finance", ["credit"]);
    vi.advanceTimersByTime(GATHER_MS - 1);
    feeds().show("port.fleet", ["passengers"]);
    expect(server.asked).toEqual([]);
    expect(view("port.fleet", "hulls")).toEqual({ state: "loading" });

    vi.advanceTimersByTime(1);
    expect(server.asked).toEqual([
      { feed: "port.fleet", params: { sections: ["hulls", "passengers"] } },
      { feed: "port.finance", params: { sections: ["credit"] } },
    ]);
    vi.advanceTimersByTime(LATENCY_MS);
    const fleet = sample("port_fleet.json");
    expect(data("port.fleet", "hulls")).toMatchObject({ data: fleet["hulls"], old: false, trouble: null });
    expect(data("port.fleet", "hulls").frame["now_utc"]).toBe(fleet["now_utc"]);
    expect(server.commands).toEqual([]);
  });

  it("reads every section of every sample file", () => {
    for (const [feed, frame] of Object.entries(server.frames)) {
      if (feed === PASSAGE_FEED) continue; // It has no sections: see passage.test.ts.
      const { sections } = (frame?.["params"] ?? { sections: [WHOLE] }) as { sections: string[] };
      feeds().show(feed, sections);
      vi.advanceTimersByTime(ANSWERED_MS);
      for (const section of sections) {
        const sent = section === WHOLE ? frame : frame![section];
        expect(view(feed, section), `${feed} ${section}`).toMatchObject(
          sent === null ? { state: "not_here" } : { state: "data", data: sent },
        );
      }
    }
  });

  it("keeps two windows filled that ask one feed for different sections, or in different ways", () => {
    feeds().show("port.fleet", ["hulls"]);
    vi.advanceTimersByTime(ANSWERED_MS);
    feeds().show("port.fleet", ["passengers"]);
    vi.advanceTimersByTime(ANSWERED_MS);
    expect(data("port.fleet", "hulls").old).toBe(false);
    expect(data("port.fleet", "passengers").old).toBe(false);

    const finished = { include_completed_passengers: true };
    server.frames["port.fleet"] = {
      ...sample("port_fleet_held.json"),
      params: sample("port_fleet.json")["params"],
    };
    feeds().show("port.fleet", ["passengers"], finished);
    vi.advanceTimersByTime(ANSWERED_MS);
    expect(data("port.fleet", "passengers").data).toEqual(sample("port_fleet.json")["passengers"]);
    expect(data("port.fleet", "passengers", finished).data).toEqual(
      sample("port_fleet_held.json")["passengers"],
    );
  });

  it("sends sections with other parameters in a request of their own", () => {
    const finished = { include_completed_passengers: true };
    feeds().show("port.fleet", ["hulls", "passengers"]);
    feeds().show("port.fleet", ["passengers"], finished);
    vi.advanceTimersByTime(ANSWERED_MS);
    expect(server.asked.map(({ params }) => params)).toEqual([
      { sections: ["hulls", "passengers"] },
      { sections: ["passengers"], ...finished },
    ]);
  });

  it("asks nothing by itself, and nothing for a window that closed", () => {
    const close = feeds().show("port.fleet", ["hulls"]);
    vi.advanceTimersByTime(ANSWERED_MS);
    vi.advanceTimersByTime(3_600_000);
    expect(server.asked).toHaveLength(1);

    close();
    feeds().refresh("port.fleet", ["hulls"]);
    feeds().show("port.fleet", ["passengers"])();
    vi.advanceTimersByTime(ANSWERED_MS);
    expect(server.asked).toHaveLength(1);
    expect(data("port.fleet", "hulls").old).toBe(true);
  });

  it("asks after the player's own act, for that section alone, and shows the old one meanwhile", () => {
    feeds().show("port.industry", ["orders", "recipes"]);
    vi.advanceTimersByTime(ANSWERED_MS);
    feeds().refresh("port.industry", ["orders"]);
    expect(data("port.industry", "orders").old).toBe(true);
    vi.advanceTimersByTime(ANSWERED_MS);
    expect(server.asked.at(-1)!.params).toEqual({ sections: ["orders"] });
    expect(data("port.industry", "orders").old).toBe(false);
  });
});

describe("a feed that has no sections", () => {
  it("is asked for whole and kept whole, and null says that nothing is there", () => {
    feeds().show("scenes", [WHOLE]);
    feeds().show("intel", [WHOLE]);
    vi.advanceTimersByTime(ANSWERED_MS);
    expect(server.asked).toEqual([
      { feed: "scenes", params: {} },
      { feed: "intel", params: {} },
    ]);
    expect(data("intel", WHOLE).data).toEqual(sample("intel.json"));
    expect(data("scenes", WHOLE).data).toEqual(sample("scenes.json"));

    server.frames["scenes"] = null;
    feeds().refresh("scenes", [WHOLE]);
    expect(data("scenes", WHOLE).old).toBe(true);
    vi.advanceTimersByTime(ANSWERED_MS);
    expect(view("scenes", WHOLE)).toEqual({ state: "not_here" });
  });

  it("takes a frame that the server pushes, before anybody asked too", () => {
    const push = (frame: unknown) => server.deliver("panel", { feed: "scenes", kind: "keyframe", data: frame });
    push(sample("scenes.json"));
    expect(data("scenes", WHOLE)).toMatchObject({ data: sample("scenes.json"), old: false });
    push(null);
    expect(view("scenes", WHOLE)).toEqual({ state: "not_here" });
    expect(server.asked).toEqual([]);
  });

  it("keeps the last push of a scene that is over, until another one begins", () => {
    const push = (frame: unknown) => server.deliver("panel", { feed: "scenes", kind: "keyframe", data: frame });
    const over = { ...sample("scenes.json"), status: "closed" };
    push(over);
    server.frames["scenes"] = null;
    feeds().show("scenes", [WHOLE]);
    vi.advanceTimersByTime(ANSWERED_MS);
    expect(server.asked).toHaveLength(1);
    expect(data("scenes", WHOLE)).toMatchObject({ data: over, old: false });
    push(sample("scenes.json"));
    expect(data("scenes", WHOLE).data).toEqual(sample("scenes.json"));
  });

  it("shows a refusal and a lost answer like any other section", () => {
    server.refusal = "No such panel.";
    feeds().show("intel", [WHOLE]);
    vi.advanceTimersByTime(ANSWERED_MS);
    expect(view("intel", WHOLE)).toEqual({ state: "refused", text: "No such panel." });
    server.silent = true;
    feeds().refresh("intel", [WHOLE]);
    vi.advanceTimersByTime(GATHER_MS + 2 * ANSWER_MS);
    expect(view("intel", WHOLE)).toEqual({ state: "no_answer" });
  });
});

describe("no answer", () => {
  it("gives up after 5 seconds, asks once more, and then says so", () => {
    server.silent = true;
    feeds().show("port.fleet", ["hulls"]);
    vi.advanceTimersByTime(GATHER_MS + ANSWER_MS - 1);
    expect(server.asked).toHaveLength(1);
    vi.advanceTimersByTime(1);
    expect(server.asked).toHaveLength(2);
    expect(server.asked[1]).toEqual(server.asked[0]);
    expect(view("port.fleet", "hulls")).toEqual({ state: "loading" });
    vi.advanceTimersByTime(ANSWER_MS);
    expect(view("port.fleet", "hulls")).toEqual({ state: "no_answer" });
    vi.advanceTimersByTime(3_600_000);
    expect(server.asked).toHaveLength(2);

    server.silent = false;
    feeds().refresh("port.fleet", ["hulls"]);
    expect(view("port.fleet", "hulls")).toEqual({ state: "loading" });
    vi.advanceTimersByTime(ANSWERED_MS);
    expect(data("port.fleet", "hulls").trouble).toBeNull();
  });

  it("shows a refusal in the server's words, and keeps it out of the scrollback", () => {
    const lines = server.app.scrollback.entries.length;
    feeds().show("port.fleet", ["no_such_section"]);
    vi.advanceTimersByTime(ANSWERED_MS);
    const refused = { state: "refused", text: "Invalid port fleet query." };
    expect(view("port.fleet", "no_such_section")).toEqual(refused);
    expect(server.app.scrollback.entries).toHaveLength(lines);
  });

  it("takes a refusal for the answer until the section changes", () => {
    server.refusal = "Not now.";
    server.change("port.fleet/hulls");
    feeds().show("port.fleet", ["hulls"]);
    vi.advanceTimersByTime(ANSWERED_MS);
    server.change("port.finance/credit");
    vi.advanceTimersByTime(2 * ANSWER_MS);
    expect(server.asked).toHaveLength(1);
    server.change("port.fleet/hulls");
    vi.advanceTimersByTime(ANSWERED_MS);
    expect(server.asked).toHaveLength(2);
  });

  it("shows no refusal while a newer request is out", () => {
    server.latencyMs = 2 * GATHER_MS;
    server.refusal = "Not now.";
    feeds().show("port.fleet", ["hulls"]);
    vi.advanceTimersByTime(GATHER_MS);
    server.refusal = null;
    feeds().refresh("port.fleet", ["hulls"]);
    vi.advanceTimersByTime(server.latencyMs);
    expect(server.asked).toHaveLength(2);
    expect(view("port.fleet", "hulls")).toEqual({ state: "loading" });
    vi.advanceTimersByTime(GATHER_MS);
    expect(data("port.fleet", "hulls").old).toBe(false);
  });

  it("takes no trouble from a read that went out before the one that is due", () => {
    feeds().show("port.fleet", ["hulls"]);
    vi.advanceTimersByTime(ANSWERED_MS);
    server.latencyMs = GATHER_MS;
    server.refusal = "Not now.";
    feeds().refresh("port.fleet", ["hulls"]);
    vi.advanceTimersByTime(2 * GATHER_MS - 10);
    server.refusal = null;
    feeds().refresh("port.fleet", ["hulls"]);
    vi.advanceTimersByTime(10);
    expect(data("port.fleet", "hulls")).toMatchObject({ old: true, trouble: null });
    vi.advanceTimersByTime(2 * GATHER_MS);
    expect(data("port.fleet", "hulls")).toMatchObject({ old: false, trouble: null });
  });

  it("takes no answer to an earlier request for the one that is due while no window shows it", () => {
    for (const refusal of [null, "Not now."]) {
      const close = feeds().show("port.fleet", ["hulls"]);
      vi.advanceTimersByTime(ANSWERED_MS);
      server.latencyMs = 2 * GATHER_MS;
      server.refusal = refusal;
      feeds().refresh("port.fleet", ["hulls"]);
      vi.advanceTimersByTime(GATHER_MS);
      feeds().refresh("port.fleet", ["hulls"]);
      close();
      vi.advanceTimersByTime(2 * GATHER_MS);
      server.latencyMs = LATENCY_MS;
      server.refusal = null;
      expect(data("port.fleet", "hulls")).toMatchObject({ old: true, trouble: null });
      const again = feeds().show("port.fleet", ["hulls"]);
      expect(data("port.fleet", "hulls").old).toBe(true);
      vi.advanceTimersByTime(ANSWERED_MS);
      expect(data("port.fleet", "hulls").old).toBe(false);
      again();
    }
  });

  // The three stores have this story and the next.
  it("takes an older answer after a newer refusal, but says that it is old, and why", () => {
    feeds().show("port.operations", ["notes"]);
    feeds().show("intel", [WHOLE]);
    server.latencyMs = 4 * GATHER_MS;
    vi.advanceTimersByTime(GATHER_MS);
    server.latencyMs = LATENCY_MS;
    server.refusal = "You're doing that too fast.";
    server.change("port.operations/notes");
    feeds().refresh("intel", [WHOLE]);
    vi.advanceTimersByTime(ANSWERED_MS);
    const trouble = { state: "refused", text: server.refusal };
    expect(view("port.operations", "notes")).toEqual(trouble);
    vi.advanceTimersByTime(4 * GATHER_MS);
    const { notes } = sample("port_operations.json");
    expect(data("port.operations", "notes")).toMatchObject({ data: notes, old: true, trouble });
    expect(data("intel", WHOLE)).toMatchObject({ old: true, trouble });
    // It has the number of the refusal still, so a hint for something else asks nothing.
    server.change("port.finance/credit");
    vi.advanceTimersByTime(ANSWERED_MS);
    expect(server.asked).toHaveLength(4);
    server.refusal = null;
    feeds().refresh("port.operations", ["notes"]);
    vi.advanceTimersByTime(ANSWERED_MS);
    expect(data("port.operations", "notes")).toMatchObject({ old: false, trouble: null });
  });

  it("drops an older answer after a newer one", () => {
    const now = () => data("port.operations", "notes").frame["now_utc"];
    const operations = server.frames["port.operations"]!;
    operations["now_utc"] = 1;
    feeds().show("port.operations", ["notes"]);
    server.latencyMs = 4 * GATHER_MS;
    vi.advanceTimersByTime(GATHER_MS);
    operations["now_utc"] = 2;
    server.latencyMs = LATENCY_MS;
    feeds().refresh("port.operations", ["notes"]);
    vi.advanceTimersByTime(ANSWERED_MS);
    expect(now()).toBe(2);
    vi.advanceTimersByTime(4 * GATHER_MS);
    expect(now()).toBe(2);
    expect(data("port.operations", "notes")).toMatchObject({ old: false, trouble: null });
  });

  it("does not ask a second time for a window that closed", () => {
    server.silent = true;
    const close = feeds().show("port.fleet", ["hulls"]);
    vi.advanceTimersByTime(GATHER_MS);
    close();
    vi.advanceTimersByTime(2 * ANSWER_MS);
    expect(server.asked).toHaveLength(1);
  });

  it("keeps what it holds, marked, when the next answer is refused or lost", () => {
    feeds().show("port.fleet", ["hulls"]);
    vi.advanceTimersByTime(ANSWERED_MS);
    const { hulls } = sample("port_fleet.json");

    server.refusal = "You're doing that too fast.";
    feeds().refresh("port.fleet", ["hulls"]);
    vi.advanceTimersByTime(ANSWERED_MS);
    const refused = { state: "refused", text: server.refusal };
    expect(data("port.fleet", "hulls")).toMatchObject({ data: hulls, old: true, trouble: refused });

    server.silent = true;
    feeds().refresh("port.fleet", ["hulls"]);
    vi.advanceTimersByTime(GATHER_MS + 2 * ANSWER_MS);
    const lost = { state: "no_answer" };
    expect(data("port.fleet", "hulls")).toMatchObject({ data: hulls, old: true, trouble: lost });
  });

  it("asks again at once after a resumed connection, on which the last request is never answered", () => {
    server.silent = true;
    feeds().show("port.fleet", ["hulls"]);
    vi.advanceTimersByTime(GATHER_MS);
    server.onclose?.({ code: 1006, wasClean: false });
    vi.advanceTimersByTime(1_000);
    server.onopen?.();
    server.silent = false;
    server.deliver("resumed", { replayed: true });
    vi.advanceTimersByTime(ANSWERED_MS);
    expect(server.asked.filter(({ feed }) => feed === "port.fleet")).toHaveLength(2);
    expect(data("port.fleet", "hulls").old).toBe(false);
  });

  it("takes no answer to another question, no unknown version, and no section that was left out", () => {
    const sent = vi.spyOn(server, "send").mockImplementation(() => {});
    const answer = (frame: object) => {
      const { id } = (JSON.parse(sent.mock.lastCall![0]) as { d: { id: number } }).d;
      const event = { t: "panel", d: { feed: "port.fleet", kind: "keyframe", data: frame } };
      server.deliver("reply", { id, event });
    };
    const show = (section: string) => {
      feeds().show("port.fleet", [section]);
      vi.advanceTimersByTime(GATHER_MS);
    };
    const fleet = sample("port_fleet.json");
    const params = { sections: ["hulls"] };
    show("hulls");
    answer({ ...fleet, params: { ...params, hull_id: "#9" } });
    expect(view("port.fleet", "hulls")).toEqual({ state: "loading" });
    vi.advanceTimersByTime(ANSWER_MS);
    answer({ ...fleet, params, schema: { id: "port.finance", version: 1 } });
    vi.advanceTimersByTime(ANSWER_MS);
    expect(view("port.fleet", "hulls")).toEqual({ state: "no_answer" });
    show("hulls");
    answer({ ...fleet, params });
    expect(data("port.fleet", "hulls").data).toEqual(fleet["hulls"]);

    show("passengers");
    answer({ ...fleet, schema: { id: "port.fleet", version: 2 } });
    expect(view("port.fleet", "passengers").state).toBe("refused");

    show("crew_status");
    const { crew_status: _, ...without } = fleet;
    answer({ ...without, params: { sections: ["crew_status"] } });
    expect(view("port.fleet", "crew_status")).toEqual({ state: "no_answer" });
  });

  it("says that nothing is here when the game is off", () => {
    server.frames["port.fleet"] = {
      schema: { id: "port.fleet", version: 1 },
      enabled: false,
      params: sample("port_fleet.json")["params"],
    };
    feeds().show("port.fleet", ["hulls"]);
    vi.advanceTimersByTime(ANSWERED_MS);
    expect(view("port.fleet", "hulls")).toEqual({ state: "not_here" });
  });
});

describe("panel.changed", () => {
  it.each([true, false])("asks for what is on the screen and marks the rest old (header %s)", (inHeader) => {
    server.numbersInHeader = inHeader;
    server.change();
    const close = feeds().show("port.fleet", ["passengers"]);
    feeds().show("port.fleet", ["hulls"]);
    feeds().show("port.finance", ["credit"]);
    vi.advanceTimersByTime(ANSWERED_MS);
    close();
    server.asked.length = 0;

    server.change("port.fleet/hulls", "port.fleet/passengers");
    vi.advanceTimersByTime(ANSWERED_MS);
    expect(server.asked).toEqual([{ feed: "port.fleet", params: { sections: ["hulls"] } }]);
    expect(data("port.fleet", "hulls").old).toBe(false);
    expect(data("port.fleet", "passengers").old).toBe(true);

    // The same numbers again, and one of a section that nobody has opened.
    server.change("port.jobs/work");
    vi.advanceTimersByTime(ANSWERED_MS);
    expect(server.asked).toHaveLength(1);
  });

  it("asks for a section that the client goes by from the first hint that names it", () => {
    feeds().watch("port.operations", "rigs");
    server.change("port.operations/license");
    vi.advanceTimersByTime(ANSWERED_MS);
    expect(server.asked).toEqual([]);
    for (const _ of [1, 2]) {
      server.change("port.operations/rigs");
      vi.advanceTimersByTime(ANSWERED_MS);
    }
    const rigs = { feed: "port.operations", params: { sections: ["rigs"] } };
    expect(server.asked).toEqual([rigs, rigs]);
  });

  it("does not ask again on the hint for a change that the answer already had", () => {
    server.numbersInHeader = true;
    server.change();
    feeds().show("port.fleet", ["hulls"]);
    vi.advanceTimersByTime(ANSWERED_MS);
    server.revisions["port.fleet/hulls"] = 1;
    feeds().refresh("port.fleet", ["hulls"]);
    vi.advanceTimersByTime(ANSWERED_MS);
    server.change();
    vi.advanceTimersByTime(ANSWERED_MS);
    expect(server.asked).toHaveLength(2);
  });

  it("asks again when a change comes while an answer is on its way", () => {
    server.change();
    feeds().show("port.fleet", ["hulls"]);
    vi.advanceTimersByTime(GATHER_MS);
    server.change("port.fleet/hulls");
    vi.advanceTimersByTime(LATENCY_MS);
    expect(data("port.fleet", "hulls").old).toBe(true);
    vi.advanceTimersByTime(ANSWERED_MS);
    expect(server.asked).toHaveLength(2);
    expect(data("port.fleet", "hulls").old).toBe(false);
  });

  it("does not ask twice for one change when a frame comes for something else", () => {
    server.change("port.fleet/hulls");
    feeds().show("port.fleet", ["hulls"]);
    vi.advanceTimersByTime(GATHER_MS);
    server.change("port.finance/credit");
    vi.advanceTimersByTime(ANSWERED_MS);
    expect(server.asked).toHaveLength(1);
  });

  it("drops everything when the server counts anew, even where the numbers agree", () => {
    server.change("port.fleet/hulls", "port.fleet/passengers");
    const close = feeds().show("port.fleet", ["passengers"]);
    feeds().show("port.fleet", ["hulls"]);
    vi.advanceTimersByTime(ANSWERED_MS);
    close();
    server.asked.length = 0;

    server.startedUtc += 60;
    server.change();
    expect(view("port.fleet", "hulls")).toEqual({ state: "loading" });
    expect(view("port.fleet", "passengers")).toEqual({ state: "loading" });
    vi.advanceTimersByTime(ANSWERED_MS);
    expect(server.asked).toEqual([{ feed: "port.fleet", params: { sections: ["hulls"] } }]);
    expect(data("port.fleet", "hulls").old).toBe(false);
  });

  it("compares an answer from before the first hint by the start that it tells", () => {
    server.numbersInHeader = true;
    feeds().show("port.operations", ["notes"]);
    vi.advanceTimersByTime(ANSWERED_MS);
    // The server was restarted, and the numbers agree.
    server.startedUtc += 60;
    server.change();
    expect(data("port.operations", "notes").old).toBe(true);
    vi.advanceTimersByTime(ANSWERED_MS);
    expect(server.asked).toHaveLength(2);
    expect(data("port.operations", "notes")).toMatchObject({ old: false, frame: { started_utc: server.startedUtc } });
    server.change();
    vi.advanceTimersByTime(ANSWERED_MS);
    expect(server.asked).toHaveLength(2);
  });

  it("asks nothing twice when the first hint tells of the same start", () => {
    server.numbersInHeader = true;
    feeds().show("port.operations", ["notes"]);
    vi.advanceTimersByTime(ANSWERED_MS);
    server.change();
    vi.advanceTimersByTime(ANSWERED_MS);
    expect(server.asked).toHaveLength(1);

    // After a login all is asked for anyway, so the hint finds that request out and asks for no other.
    server.startedUtc += 60;
    server.login("#7");
    vi.advanceTimersByTime(GATHER_MS);
    server.change();
    vi.advanceTimersByTime(ANSWERED_MS);
    expect(server.asked).toHaveLength(2);
  });
});

describe("a new connection", () => {
  it("takes what it holds for old after a login, and asks for what is on the screen", () => {
    server.change("port.fleet/hulls");
    const close = feeds().show("port.fleet", ["passengers"]);
    feeds().show("port.fleet", ["hulls"]);
    vi.advanceTimersByTime(ANSWERED_MS);
    close();
    server.asked.length = 0;
    server.login("#7");
    expect(data("port.fleet", "hulls").old).toBe(true);
    expect(data("port.fleet", "passengers").old).toBe(true);
    vi.advanceTimersByTime(ANSWERED_MS);
    expect(server.asked).toEqual([{ feed: "port.fleet", params: { sections: ["hulls"] } }]);
    // The first count of a connection is a start: nothing has changed since the answer.
    server.startedUtc += 60;
    server.revisions = {};
    server.change();
    expect(data("port.fleet", "hulls").old).toBe(false);
  });

  it.each([null, "Not now."])("keeps the answer to itself when the request went out before hello (%s)", (refusal) => {
    const whole = vi.spyOn(server.app.tacsim, "observePortTrade");
    const lines = server.app.scrollback.entries.length;
    // The socket is open while the server still attaches the player, so a request can go out first.
    server.refusal = refusal;
    feeds().show("port.trade", ["ship"]);
    vi.advanceTimersByTime(GATHER_MS);
    server.login("#7");
    vi.advanceTimersByTime(LATENCY_MS);
    expect(server.asked).toHaveLength(1);
    // Nobody waits for it any more.
    expect(whole).not.toHaveBeenCalled();
    expect(server.app.scrollback.entries).toHaveLength(lines);
    expect(view("port.trade", "ship")).toEqual({ state: "loading" });

    server.refusal = null;
    vi.advanceTimersByTime(ANSWERED_MS);
    expect(server.asked).toHaveLength(2);
    expect(data("port.trade", "ship").old).toBe(false);
    // The screens that read the snapshot of the exchange get the ship with it.
    expect(whole).toHaveBeenCalledTimes(1);
  });

  it("counts the balance like a section, and asks for the header alone when it changes", () => {
    server.numbersInHeader = true;
    feeds().show("port.trade", ["balance", "ship"]);
    vi.advanceTimersByTime(ANSWERED_MS);
    expect(data("port.trade", "balance").data).toBe(sample("port_trade.json")["balance_minor"]);
    server.change("port.trade/balance");
    vi.advanceTimersByTime(ANSWERED_MS);
    server.change();
    vi.advanceTimersByTime(ANSWERED_MS);
    expect(server.asked.map(({ params }) => params)).toEqual([{ sections: ["ship"] }, { sections: [] }]);
    expect(data("port.trade", "balance").old).toBe(false);
  });

  it("shows another character nothing of the last one's, not even an answer on its way", () => {
    const close = feeds().show("port.finance", ["credit"]);
    vi.advanceTimersByTime(ANSWERED_MS);
    feeds().refresh("port.finance", ["credit"]);
    vi.advanceTimersByTime(GATHER_MS);
    close();
    const character = { id: "#8", name: "Ben", kind: "player" };
    server.deliver("session_info", { character, account: "ann", connections: 1 });
    vi.advanceTimersByTime(ANSWERED_MS);
    expect(view("port.finance", "credit")).toEqual({ state: "loading" });

    feeds().show("port.finance", ["credit"]);
    vi.advanceTimersByTime(ANSWERED_MS);
    expect(data("port.finance", "credit").old).toBe(false);
  });

  it("drops everything at once when the player picks a character", () => {
    localStorage.setItem("rustmush.token", "token");
    server = new RecordedServer();
    localStorage.clear();
    feeds().show("port.finance", ["credit"]);
    vi.advanceTimersByTime(ANSWERED_MS);
    expect(data("port.finance", "credit").old).toBe(false);
    server.app.enterGame(8);
    expect(view("port.finance", "credit")).toEqual({ state: "loading" });
  });
});

describe("a window", () => {
  const open = (sections: string[]) =>
    render(PortWindow, { props: { app: server.app, feed: "port.fleet", sections } });
  const pass = async (ms: number) => {
    await tick();
    vi.advanceTimersByTime(ms);
    await tick();
  };
  const read = (section: string) => screen.getByRole("region", { name: section });
  const list = (section: string) => read(section).querySelector("output")?.textContent ?? null;

  it("stays filled beside another one of the same feed, and stops asking when it closes", async () => {
    const fleet = sample("port_fleet.json");
    const one = open(["hulls"]);
    expect(read("hulls").textContent).toContain("Loading");
    await pass(ANSWERED_MS);
    open(["passengers"]);
    await pass(ANSWERED_MS);
    server.change("port.fleet/hulls");
    await pass(ANSWERED_MS);
    expect(list("hulls")).toBe(JSON.stringify(fleet["hulls"]));
    expect(list("passengers")).toBe(JSON.stringify(fleet["passengers"]));
    expect(read("hulls").querySelector("time")!.textContent).toBe(String(fleet["now_utc"]));
    const asked = [["hulls"], ["passengers"], ["hulls"]].map((sections) => ({ sections }));
    expect(server.asked.map(({ params }) => params)).toEqual(asked);

    one.unmount();
    server.change("port.fleet/hulls");
    await pass(ANSWERED_MS);
    expect(server.asked).toHaveLength(3);
    expect(server.commands).toEqual([]);
  });

  it("asks once when a time on the screen has passed", async () => {
    const { rerender } = open(["hulls"]);
    await pass(ANSWERED_MS);
    await rerender({ due: true });
    for (let answer = 0; answer < 5; answer += 1) await pass(ANSWERED_MS);
    expect(server.asked).toHaveLength(2);
  });

  it("says that nobody answered, and shows no empty list", async () => {
    server.silent = true;
    open(["passengers"]);
    await pass(GATHER_MS + 2 * ANSWER_MS);
    expect(read("passengers").textContent).toContain("No answer from the game.");
    expect(list("passengers")).toBeNull();

    server.silent = false;
    screen.getByRole("button", { name: "Ask again" }).click();
    await pass(ANSWERED_MS);
    expect(list("passengers")).not.toBeNull();
    expect(screen.queryByRole("alert")).toBeNull();
  });

  it("shows a refusal, and keeps the list that it has beside it", async () => {
    // Somebody who is held reads no list of captives: the server sends null.
    server.frames["port.fleet"]!["captives"] = null;
    server.refusal = "You're doing that too fast.";
    open(["hulls", "captives"]);
    await pass(ANSWERED_MS);
    expect(read("hulls").textContent).toContain(server.refusal);
    expect(list("hulls")).toBeNull();

    server.refusal = null;
    server.app.portFeeds.refresh("port.fleet", ["hulls", "captives"]);
    await pass(ANSWERED_MS);
    expect(read("captives").textContent).toContain("nothing here for you");
    const filled = list("hulls");
    expect(filled).not.toBeNull();

    server.refusal = "You're doing that too fast.";
    server.change("port.fleet/hulls");
    await pass(ANSWERED_MS);
    expect(list("hulls")).toBe(filled);
    expect(read("hulls").textContent).toContain("This may be out of date. You're doing that too fast.");
  });
});

// Doc 53c §5.1: a tab is done when opening it sends no command. A command that is left here belongs to a
// desk on the same tab that another unit moves.
describe("a desk that has moved", () => {
  const network = (...sections: string[]) => ({ feed: "port.network", params: { sections } });
  const envelopes = { feed: "port.network", params: { sections: ["envelopes"], include_terminal_envelopes: true } };
  const exchange = { feed: "port.trade", params: { sections: ["listings", "market_bulletins", "ship", "locker"] } };
  const hulls = { feed: "port.fleet", params: { sections: ["hulls"] } };
  const works = [
    hulls,
    { feed: "port.operations", params: { sections: ["rigs"] } },
    { feed: "port.industry", params: { sections: ["facilities", "bay"] } },
    { feed: "port.industry", params: { sections: ["orders"], include_closed: true } },
  ];
  const passage = (to?: string) => ({ feed: PASSAGE_FEED, params: to ? { to } : {} });
  const finance = (sections: string[], good?: string) => ({ feed: "port.finance", params: { sections, ...(good && { good }) } });
  it.each<["world" | "squad" | "trade" | "sailing" | "coop" | "sim", (string | RegExp)[], object[], string[]]>([
    ["world", [], [network("factions", "my_memberships")], []],
    ["world", [/^Territory/], [network("regions", "isidis_operation")], []],
    [
      "world",
      [/^Record/],
      [
        { feed: "port.finance", params: { sections: ["obligations"] } },
        { feed: "port.operations", params: { sections: ["tickets"], include_closed_tickets: true } },
        { feed: "port.operations", params: { sections: ["end_user"] } },
      ],
      [],
    ],
    ["world", [/^Scene/], [{ feed: "scenes", params: {} }], []],
    ["world", [/^Intel/], [{ feed: "intel", params: {} }], []],
    ["world", [/^Site Builder/], [{ feed: "build", params: { sections: ["proposals", "standing", "places"] } }], []],
    ["squad", [/^Relay Net/], [network("relays", "relay_foundry", "relay_fleet")], []],
    [
      "squad",
      [/^Seats/],
      [
        { feed: "campaign", params: { sections: ["operations", "seats"] } },
        { feed: "port.fleet", params: { sections: ["hulls"] } },
        envelopes,
      ],
      [],
    ],
    // What the passage takes is asked for once the ports are known that she can clear for, and the next page of the board
    // once its first is there. Her hold is chartered, so the papers with the Co-op's share are asked for too.
    [
      "trade",
      [],
      [
        exchange, passage(), hulls, finance(["my_listings", "my_orders", "my_sales"]), finance(["coop"]),
        passage("ceres"), { feed: "port.trade", params: { after: 9, sections: ["listings"] } },
      ],
      [],
    ],
    ["trade", ["24-Week History"], [finance(["obligations"]), finance(["market_history"], "volatiles")], []],
    [
      "coop",
      [],
      [
        finance(["coop", "coop_offer", "accounts", "approvals", "holds", "obligations", "contracts", "vaults", "lots", "assets", "credit"]),
        { feed: "port.operations", params: { sections: ["license"] } },
        { feed: "port.fleet", params: { sections: ["unit_grants", "hulls", "crew_status"] } },
        exchange,
      ],
      [],
    ],
    ["sailing", [], [exchange, passage(), hulls, finance(["coop"]), passage("ceres")], []],
    ["sim", [], [{ feed: "port.trade", params: { sections: ["simulator", "simulator_history"] } }], []],
    ["sim", ["Refresh"], [{ feed: "port.trade", params: { sections: ["simulator_history"] } }], []],
    ["squad", [], [{ feed: "party", params: { sections: ["parties", "invitations"] } }], []],
    ["squad", [/^Quarters/], [{ feed: "home", params: { sections: ["homes", "guest_of"] } }], []],
    ["squad", [/^Travel/], [{ feed: "atlas.travel", params: { sections: ["journey", "watch"] } }], []],
    ["squad", [/^Billets/], [{ feed: "port.operations", params: { sections: ["stations"] } }], []],
    ["squad", [/^Field/], [{ feed: "port.operations", params: { sections: ["active_fields", "open_fields", "rigs"] } }], []],
    ["squad", [/^Customs/], [network("law_receipts")], []],
    ["squad", [/^Captain's/], [{ feed: "port.operations", params: { sections: ["notes"] } }], []],
    ["trade", ["Works & Yard"], works, []],
    ["trade", ["Works & Yard", "Posture & Captives"], [{ feed: "port.fleet", params: { sections: ["hulls", "captives"] } }, ...works.slice(1)], []],
    ["trade", ["Works & Yard", "Contacts"], [...works, { feed: "tactics.contacts", params: {} }, envelopes], []],
  ])("opens %s %s with one request and no command of its own", async (kind, way, asked, commands) => {
    server.app.tacsim.openModal(kind);
    render(TacsimPortModals, { props: { app: server.app, onCmd: (cmd: string) => server.app.submit(cmd) } });
    const pass = async () => {
      await tick();
      vi.advanceTimersByTime(ANSWERED_MS);
      await tick();
    };
    for (const _ of way.length > 0 ? [1, 2] : []) await pass();
    for (const [step, name] of way.entries()) {
      if (step === way.length - 1) {
        server.asked.length = 0;
        server.commands.length = 0;
      }
      screen.getByRole("button", { name }).click();
      await tick();
    }
    await pass();
    await pass();
    expect(server.asked).toEqual(asked);
    expect(server.commands).toEqual(commands);
  });
});

describe("a button from its gate", () => {
  it("is off with the server's reason, gone when it is not for the player, and never on by a guess", () => {
    const { rows } = sample("port_industry.json")["orders"] as { rows: Record<string, unknown>[] };
    const order = rows[0]!;
    expect(gateButton(order, "can_cancel")).toEqual({ offered: true, disabled: false, reason: null });
    expect(gateButton(order, "can_collect")).toEqual({
      offered: true,
      disabled: true,
      reason: order["collect_blocked_text"],
    });
    const { works } = sample("port_industry.json")["facilities"] as { works: Record<string, unknown> };
    expect(gateButton(works, "may_order_for_operator").offered).toBe(false);
    const unknown = gateButton({}, "can_cancel");
    expect(unknown.disabled).toBe(true);
    expect(unknown.reason).toMatch(/did not say/);
  });
});
