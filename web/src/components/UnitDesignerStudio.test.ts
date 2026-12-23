// @vitest-environment jsdom
import { fireEvent, render, screen, waitFor } from "@testing-library/svelte";
import { tick } from "svelte";
import { describe, expect, it, vi } from "vitest";
import { computeSha256Hex, type SubmitContentPrRequest } from "$lib/content/workspace-pr";
import type { GameApp } from "$lib/game.svelte";
import UnitDesignerStudio from "./UnitDesignerStudio.svelte";

/** A connection whose `unit_design` check answers `answer`. */
function fakeApp(answer: unknown): { app: GameApp; sent: unknown[] } {
  const sent: unknown[] = [];
  let handler: ((e: unknown) => void) | null = null;
  const client = {
    on: (_t: string, fn: (e: unknown) => void) => {
      handler = fn;
      return () => {
        handler = null;
      };
    },
    invoke: (request: unknown) => {
      sent.push(request);
      queueMicrotask(() => handler?.({ d: { id: 1, result: { service: "unit_design", result: answer } } }));
      return 1;
    },
  };
  return { app: { client } as unknown as GameApp, sent };
}

describe("UnitDesignerStudio (doc 31 cut UD.2)", () => {
  it("opens on a template draft with its four panes", () => {
    localStorage.clear();
    const { app } = fakeApp(null);
    render(UnitDesignerStudio, { props: { app } });
    for (const pane of ["Chassis and model", "Rules", "Look", "Compare"]) {
      expect(screen.getByRole("region", { name: pane })).toBeTruthy();
    }
    expect((screen.getByLabelText("Unit id") as HTMLInputElement).value).toBe("new_design");
    // The draft's id is in the published-design namespace (D-31-9).
    expect(screen.getByRole("button", { name: "Export" }).hasAttribute("disabled")).toBe(true);
  });

  it("sends the draft to the server and shows its refusal", async () => {
    localStorage.clear();
    const { app, sent } = fakeApp({ status: "checked", refusals: ["a unit has at most 16 sections"], pack: null });
    render(UnitDesignerStudio, { props: { app } });
    await fireEvent.click(screen.getByRole("button", { name: "Check on server" }));
    await tick();
    await new Promise((r) => setTimeout(r, 0));
    await tick();
    expect(sent).toHaveLength(1);
    expect((sent[0] as { service: string }).service).toBe("unit_design");
    expect(screen.getByText("rules: a unit has at most 16 sections")).toBeTruthy();
  });

  it("publishes a checked design and says when it is fieldable (doc 31 cut UD.3)", async () => {
    localStorage.clear();
    const answers: unknown[] = [
      { status: "checked", refusals: [], pack: { manifest: { id: "tacsim.pack.new_design" }, entries: {} } },
      { status: "published", id: "tacsim.unit.new_design", version: 1, refusals: [] },
    ];
    const sent: unknown[] = [];
    let handler: ((e: unknown) => void) | null = null;
    let next = 1;
    const client = {
      on: (_t: string, fn: (e: unknown) => void) => {
        handler = fn;
        return () => {
          handler = null;
        };
      },
      invoke: (request: unknown) => {
        sent.push(request);
        const id = next++;
        const answer = answers.shift();
        queueMicrotask(() => handler?.({ d: { id, result: { service: "unit_design", result: answer } } }));
        return id;
      },
    };
    render(UnitDesignerStudio, { props: { app: { client } as unknown as GameApp } });
    const settle = async () => {
      await tick();
      await new Promise((r) => setTimeout(r, 0));
      await tick();
    };
    await fireEvent.click(screen.getByRole("button", { name: "Check on server" }));
    await settle();
    const publishButton = screen.getByRole("button", { name: "Publish" });
    // No picture module under jsdom, so the look check is clean and Publish opens.
    expect(publishButton.hasAttribute("disabled")).toBe(false);
    await fireEvent.click(publishButton);
    await settle();
    expect((sent[1] as { request: { op: string; look: unknown } }).request.op).toBe("publish");
    expect((sent[1] as { request: { look: unknown } }).request.look).toBeTruthy();
    expect(screen.getByText(/fieldable after the next restart/)).toBeTruthy();
  });

  it("shows the test hit for a clicked doll part", async () => {
    localStorage.clear();
    const { app } = fakeApp(null);
    render(UnitDesignerStudio, { props: { app } });
    const part = screen.getAllByTitle("turret")[0]!;
    await fireEvent.click(part);
    expect(screen.getByText("turret destroyed:")).toBeTruthy();
  });

  it("edits sensors and cores and coordinates paired unit+look source-tree PRs", async () => {
    localStorage.clear();
    const checkedPack = { manifest: { id: "tacsim.pack.new_design" }, entries: {} };
    const { app } = fakeApp({ status: "checked", refusals: [], pack: checkedPack });
    const submitted: Array<{ token: string; dryRun: boolean; paths: string[] }> = [];
    const submitPrFn = async (
      token: string,
      payload: {
        branch_slug: string;
        title: string;
        body: string;
        base_branch?: string;
        dry_run: boolean;
        files: Array<{ path: string; content: string }>;
      },
    ) => {
      submitted.push({ token, dryRun: payload.dry_run, paths: payload.files.map((f) => f.path) });
      return {
        ok: true as const,
        data: {
          ok: true,
          dry_run: payload.dry_run,
          branch: `content-studio/${payload.branch_slug}`,
          base_branch: payload.base_branch ?? "main",
          base_sha: "abc1234",
          commit_sha: payload.dry_run ? null : "def5678",
          files_changed: payload.files.map((f) => f.path),
          diff: "+++ b/crates/tacsim/content/units/new_design.json\n+  \"manifest\": {}",
          diff_truncated: false,
          pushed: !payload.dry_run,
          pr_url: payload.dry_run ? null : "https://github.com/conclavio/rustmush/pull/9999",
          next_command: "git push -u origin content-studio/unit-new-design",
        },
      };
    };

    render(UnitDesignerStudio, { props: { app, submitPrFn } });

    // Swap sensor and core components directly in Rules pane
    const sensorSelect = screen.getByLabelText("Sensor visual_sensor") as HTMLSelectElement;
    const coreSelect = screen.getByLabelText("Core core") as HTMLSelectElement;
    await fireEvent.change(sensorSelect, { target: { value: "tacsim.sensor.thermal_mk1" } });
    await fireEvent.change(coreSelect, { target: { value: "tacsim.core.command" } });
    expect(sensorSelect.value).toBe("tacsim.sensor.thermal_mk1");
    expect(coreSelect.value).toBe("tacsim.core.command");

    // Source-Tree PR starts disabled until server check succeeds
    const prToggle = screen.getByRole("button", { name: "Source-Tree PR" });
    expect(prToggle.hasAttribute("disabled")).toBe(true);

    await fireEvent.click(screen.getByRole("button", { name: "Check on server" }));
    await tick();
    await new Promise((r) => setTimeout(r, 0));
    await tick();
    expect(prToggle.hasAttribute("disabled")).toBe(false);

    await fireEvent.click(prToggle);
    expect(screen.getByRole("region", { name: "Source-Tree PR" })).toBeTruthy();
    expect(screen.getByText(/Rust Pack Registration Snippet/)).toBeTruthy();

    await fireEvent.input(screen.getByLabelText("PR bearer token"), { target: { value: "secret-tok" } });
    await fireEvent.click(screen.getByRole("button", { name: "Dry-Run Diff" }));
    await tick();
    expect(submitted).toHaveLength(1);
    expect(submitted[0]).toEqual({
      token: "secret-tok",
      dryRun: true,
      paths: [
        "crates/tacsim/content/units/design_new_design.json",
        "crates/mush-pixel/looks/design_new_design.json",
      ],
    });
    expect(screen.getByText(/Server Git Diff/)).toBeTruthy();

    await fireEvent.click(screen.getByRole("button", { name: "Create Branch & Open PR" }));
    await tick();
    expect(submitted).toHaveLength(2);
    expect(submitted[1]!.dryRun).toBe(false);
    expect(
      screen.getByRole("link", { name: "https://github.com/conclavio/rustmush/pull/9999" }),
    ).toBeTruthy();
  });

  it("53a B-044: revises a merged design from the text it submitted, and says when it cannot", async () => {
    localStorage.clear();
    const pack = { manifest: { id: "tacsim.pack.new_design" }, entries: { note: "first" } };
    const { app } = fakeApp({ status: "checked", refusals: [], pack });
    // A server that holds the submitted files to its base branch, as /api/content-studio/pr does.
    const base = new Map<string, string>();
    let pullRequest: Array<{ path: string; content: string }> = [];
    let requests = 0;
    const submitPrFn = async (_token: string, payload: SubmitContentPrRequest) => {
      requests += 1;
      const hashes = new Map<string, string | null>();
      for (const [path, text] of base) hashes.set(path, await computeSha256Hex(sortedJson(text)));
      const stale = payload.files.find(
        (f) => base.has(f.path) && !f.accepted_sha256?.includes(hashes.get(f.path) ?? ""),
      );
      if (stale) return { ok: false as const, error: `Refused: ${stale.path} changed.`, conflict: true };
      if (!payload.dry_run) pullRequest = payload.files;
      return {
        ok: true as const,
        data: {
          ok: true, dry_run: payload.dry_run, branch: "content-studio/x", base_branch: "main", base_sha: "abc",
          commit_sha: null, files_changed: payload.files.map((f) => f.path), diff: "", diff_truncated: false,
          pushed: false, pr_url: null, next_command: "",
        },
      };
    };
    const merge = (): void => pullRequest.forEach((f) => base.set(f.path, f.content));
    const settle = async (): Promise<void> => {
      await tick();
      await new Promise((r) => setTimeout(r, 0));
      await tick();
    };
    const submit = async (note: string): Promise<void> => {
      pack.entries.note = note;
      // By text: a search by role is slow in this large view.
      await fireEvent.click(screen.getByText("Check on server"));
      await settle();
      const before = requests;
      await fireEvent.click(screen.getByText("Create Branch & Open PR"));
      // The hashes are made off the main thread, so the request comes some time after the click.
      await waitFor(() => expect(requests).toBeGreaterThan(before));
      await waitFor(() => expect(screen.queryByText("Create Branch & Open PR")).toBeTruthy());
      await settle();
    };
    render(UnitDesignerStudio, { props: { app, submitPrFn } });
    await fireEvent.click(screen.getByRole("button", { name: "Check on server" }));
    await settle();
    await fireEvent.click(screen.getByRole("button", { name: "Source-Tree PR" }));
    await submit("first");
    merge();
    // The second is not merged when the third is sent, so the base still has the first.
    await submit("second");
    await submit("third");
    expect(pullRequest[0]!.content).toContain("third");
    expect(screen.queryByText(/Refused/)).toBeNull();
    // The route takes five requests at once and then one each half minute, so each submission is one.
    expect(requests).toBe(3);

    merge();
    base.set(pullRequest[0]!.path, "edited in the Content Studio");
    await submit("fourth");
    expect(pullRequest[0]!.content).toContain("third");
    expect(screen.getByText(/Refused.*revise this design in the Content Studio/)).toBeTruthy();
  });

  it("53a B-044: a second bundle of a design names the text of the first, which may be merged by then", async () => {
    localStorage.clear();
    const bundles: Blob[] = [];
    vi.stubGlobal("URL", Object.assign(URL, {
      createObjectURL: (blob: Blob) => `blob:${bundles.push(blob)}`,
      revokeObjectURL: () => {},
    }));
    const pack = { manifest: { id: "tacsim.pack.new_design" }, entries: { note: "first" } };
    const { app } = fakeApp({ status: "checked", refusals: [], pack });
    render(UnitDesignerStudio, { props: { app } });
    const bundle = async (note: string): Promise<SubmitContentPrRequest["files"]> => {
      pack.entries.note = note;
      await fireEvent.click(screen.getByText("Check on server"));
      await new Promise((r) => setTimeout(r, 0));
      await tick();
      if (screen.queryByText("Source-Tree PR")) await fireEvent.click(screen.getByText("Source-Tree PR"));
      const before = bundles.length;
      await fireEvent.click(screen.getByText("Download PR Bundle"));
      await waitFor(() => expect(bundles.length).toBeGreaterThan(before));
      const reader = new FileReader();
      const read = new Promise((resolve) => (reader.onload = resolve));
      reader.readAsText(bundles.at(-1)!);
      await read;
      return (JSON.parse(String(reader.result)) as { files: SubmitContentPrRequest["files"] }).files;
    };
    const first = await bundle("first");
    expect(first).toHaveLength(2);
    expect(first[0]!.accepted_sha256).toBeUndefined();
    const second = await bundle("second");
    expect(second[0]!.content).toContain("second");
    expect(second[0]!.accepted_sha256).toEqual([await computeSha256Hex(sortedJson(first[0]!.content))]);
  });

  it("53a B-048: does not take a slow check for the check of a design edited meanwhile", async () => {
    localStorage.clear();
    const pack = { manifest: { id: "tacsim.pack.new_design" }, entries: {} };
    const { app, sent } = fakeApp({ status: "checked", refusals: [], pack });
    render(UnitDesignerStudio, { props: { app } });
    const settle = async (): Promise<void> => {
      await new Promise((r) => setTimeout(r, 0));
      await tick();
    };
    const exportButton = (): HTMLElement => screen.getByRole("button", { name: "Export" });
    screen.getByRole("button", { name: "Check on server" }).click();
    // Edited before the reply, which comes in a later microtask.
    const label = screen.getByLabelText("Unit id") as HTMLInputElement;
    label.value = "renamed_design";
    label.dispatchEvent(new Event("change", { bubbles: true }));
    label.dispatchEvent(new Event("input", { bubbles: true }));
    await settle();
    expect(sent).toHaveLength(1);
    expect(exportButton().hasAttribute("disabled")).toBe(true);
    expect(screen.getByText(/changed while it was checked/)).toBeTruthy();
    await fireEvent.click(screen.getByRole("button", { name: "Check on server" }));
    await settle();
    expect(exportButton().hasAttribute("disabled")).toBe(false);
  });

  it("B-459: another check keeps the pull request title that was typed", async () => {
    localStorage.clear();
    const { app } = fakeApp({ status: "checked", refusals: [], pack: { manifest: { id: "tacsim.pack.new_design" }, entries: {} } });
    render(UnitDesignerStudio, { props: { app } });
    const check = async (): Promise<void> => {
      await fireEvent.click(screen.getByRole("button", { name: "Check on server" }));
      await tick();
      await new Promise((r) => setTimeout(r, 0));
      await tick();
    };
    await check();
    await fireEvent.click(screen.getByRole("button", { name: "Source-Tree PR" }));
    const field = (label: string) => screen.getByLabelText(label) as HTMLInputElement;
    expect(field("PR branch slug").value).toBe("unit-design-new-design");
    await fireEvent.input(field("PR title"), { target: { value: "A faster scout" } });
    await fireEvent.change(field("Unit id"), { target: { value: "fast_scout" } });
    await check();
    expect(field("PR title").value).toBe("A faster scout");
    // A default that nobody touched follows the design.
    expect(field("PR branch slug").value).toBe("unit-design-fast-scout");

    // The text was about that design, so the next one starts with its own.
    await fireEvent.input(field("Design name"), { target: { value: "Second design" } });
    await fireEvent.click(screen.getByRole("button", { name: "New from template" }));
    await check();
    expect(field("PR title").value).toContain("Second design");
    expect(field("PR branch slug").value).toBe("unit-design-second-design");
  });
});

/** JSON as the server hashes it; a text that is none stays as it is. */
function sortedJson(text: string): string {
  const write = (v: unknown): string => {
    if (Array.isArray(v)) return `[${v.map(write).join(",")}]`;
    if (v === null || typeof v !== "object") return JSON.stringify(v);
    const entries = Object.entries(v).sort(([a], [b]) => (a < b ? -1 : 1));
    return `{${entries.map(([k, x]) => `${JSON.stringify(k)}:${write(x)}`).join(",")}}`;
  };
  try {
    return write(JSON.parse(text));
  } catch {
    return text;
  }
}
