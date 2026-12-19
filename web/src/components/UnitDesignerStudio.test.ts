// @vitest-environment jsdom
import { fireEvent, render, screen } from "@testing-library/svelte";
import { tick } from "svelte";
import { describe, expect, it } from "vitest";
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
        "crates/tacsim/content/units/new_design.json",
        "crates/mush-pixel/looks/new_design.json",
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
});
