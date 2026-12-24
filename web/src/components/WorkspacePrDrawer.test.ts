// @vitest-environment jsdom
import { describe, expect, it, vi } from "vitest";
import { fireEvent, render, waitFor } from "@testing-library/svelte";
import type { JsonValue } from "$lib/proto";
import { computeSha256Hex } from "$lib/content/workspace-pr";
import WorkspacePrDrawer from "./WorkspacePrDrawer.svelte";

/** The text of a blob; the one of jsdom has no `text()`. */
function textOf(blob: Blob): Promise<string> {
  return new Promise((resolve) => {
    const reader = new FileReader();
    reader.onload = () => resolve(String(reader.result));
    reader.readAsText(blob);
  });
}

describe("WorkspacePrDrawer component", () => {
  it("displays staged files, unified JSON diff, and triggers batch Check & Sign All", async () => {
    const onCheckAll = vi.fn().mockResolvedValue(undefined);
    const onRevertFile = vi.fn();
    const { getByText } = render(WorkspacePrDrawer, {
      props: {
        stagedFiles: [
          {
            id: "tacsim.pack.dray",
            repoPath: "units/dray.json",
            baselineDoc: { label: "Dray" },
            currentDoc: { label: "Dray Mk2" },
            checked: true,
            digest: "abcdef0123456789",
            refusals: [],
            cascade: false,
            latchedVersion: null,
            preserveHistorical: false,
          },
        ],
        onCheckAll,
        onSelectFile: vi.fn(),
        onRevertFile,
        onToggleHistorical: vi.fn(),
      },
    });

    expect(getByText("crates/tacsim/content/units/dray.json")).toBeTruthy();
    expect(getByText("All Signed")).toBeTruthy();
    await fireEvent.click(getByText("Check & Sign All"));
    expect(onCheckAll).toHaveBeenCalledTimes(1);

    await fireEvent.click(getByText("Revert"));
    expect(onRevertFile).toHaveBeenCalledWith("tacsim.pack.dray");
  });

  it("includes historical -vN snapshots in preflight payload and imports snapshot JSON files", async () => {
    const preflightSpy = vi.fn().mockResolvedValue({
      ok: true,
      data: {
        ok: true,
        base_branch: "main",
        base_sha: "abcd1234",
        has_conflicts: false,
        has_errors: false,
        files: [],
        studio_branches: [],
      },
    });
    const onImportSnapshot = vi.fn();
    const { getByText, getByLabelText, findByText } = render(WorkspacePrDrawer, {
      props: {
        stagedFiles: [
          {
            id: "neighborhood.ceres_freeport",
            repoPath: "atlas/neighborhood.ceres_freeport.json",
            baselineDoc: { manifest: { version: 4 } },
            currentDoc: { manifest: { version: 5 } },
            checked: true,
            digest: "abcdef0123456789",
            refusals: [],
            cascade: false,
            latchedVersion: 4,
            preserveHistorical: true,
          },
        ],
        onCheckAll: vi.fn().mockResolvedValue(undefined),
        onSelectFile: vi.fn(),
        onRevertFile: vi.fn(),
        onToggleHistorical: vi.fn(),
        onImportSnapshot,
        preflightFn: preflightSpy,
      },
    });

    await fireEvent.click(getByText("Preflight Drift Check"));
    await waitFor(() => expect(preflightSpy).toHaveBeenCalledTimes(1));
    const payload = preflightSpy.mock.calls[0]![1];
    expect(payload.files).toHaveLength(2);
    expect(payload.files[0].path).toBe("crates/tacsim/content/atlas/neighborhood.ceres_freeport.json");
    expect(payload.files[1].path).toBe("crates/tacsim/content/atlas/neighborhood.ceres_freeport-v4.json");

    const fileInput = getByLabelText("Import workspace snapshot file") as HTMLInputElement;
    const snapJson = JSON.stringify({ schema: 1, files: [] });
    const mockFile = {
      name: "unity-workspace.snapshot.json",
      text: async () => snapJson,
    };
    Object.defineProperty(fileInput, "files", { value: [mockFile], configurable: true });
    await fireEvent.change(fileInput);
    expect(await findByText(/Loaded workspace snapshot file unity-workspace\.snapshot\.json/)).toBeTruthy();
    expect(onImportSnapshot).toHaveBeenCalledWith(snapJson);
  });

  it("renders server dry-run diff, new-pack registration snippets, staged queue filters, and Revert All", async () => {
    const submitPrSpy = vi.fn().mockResolvedValue({
      ok: true,
      data: {
        ok: true,
        dry_run: true,
        branch: "content-studio/vesta",
        base_branch: "main",
        base_sha: "abcd1234",
        commit_sha: null,
        files_changed: ["crates/tacsim/content/atlas/neighborhood.vesta_outpost.json"],
        diff: "--- a/crates/tacsim/content/atlas/neighborhood.vesta_outpost.json\n+++ b/crates/tacsim/content/atlas/neighborhood.vesta_outpost.json\n@@ -1,0 +1,2 @@\n+{\"manifest\":{\"id\":\"neighborhood.vesta_outpost\"}}",
        diff_truncated: false,
        pushed: false,
        pr_url: null,
        next_command: "git status",
      },
    });
    const onRevertAll = vi.fn();
    const { getByLabelText, getByRole, findByLabelText } = render(WorkspacePrDrawer, {
      props: {
        stagedFiles: [
          {
            id: "neighborhood.vesta_outpost",
            repoPath: "atlas/neighborhood.vesta_outpost.json",
            baselineDoc: null,
            currentDoc: { manifest: { id: "neighborhood.vesta_outpost", version: 1 } },
            checked: false,
            digest: null,
            refusals: [],
            cascade: false,
            latchedVersion: null,
            preserveHistorical: false,
          },
          {
            id: "tacsim.pack.dray",
            repoPath: "units/dray.json",
            baselineDoc: { label: "Dray" },
            currentDoc: { label: "Dray Mk2" },
            checked: true,
            digest: "abcdef0123456789",
            refusals: [],
            cascade: false,
            latchedVersion: null,
            preserveHistorical: false,
          },
        ],
        onCheckAll: vi.fn().mockResolvedValue(undefined),
        onSelectFile: vi.fn(),
        onRevertFile: vi.fn(),
        onRevertAll,
        onToggleHistorical: vi.fn(),
        submitPrFn: submitPrSpy,
      },
    });

    // New pack registration snippets box appears for brand-new content pack only
    const regBox = getByLabelText("New pack source-tree registration snippets");
    expect(regBox.textContent).toContain("neighborhood.vesta_outpost");
    expect(regBox.textContent).not.toContain("units/dray.json");

    // Filter staged files by New (1)
    await fireEvent.click(getByRole("button", { name: "New (1)" }));
    expect(getByRole("heading", { name: "Staged Changes (1/2)" })).toBeTruthy();

    // Preview Server Diff (Dry Run) renders syntax-colored server diff
    await fireEvent.click(getByRole("button", { name: "Preview Server Diff (Dry Run)" }));
    await waitFor(() => expect(submitPrSpy).toHaveBeenCalledTimes(1));
    const prResult = await findByLabelText("Pull request submission result");
    expect(prResult.textContent).toContain("Server Dry-Run Diff");
    expect(prResult.textContent).toContain("neighborhood.vesta_outpost");

    // Revert All invokes callback
    await fireEvent.click(getByRole("button", { name: "Revert All" }));
    expect(onRevertAll).toHaveBeenCalledTimes(1);
  });

  it("B-115, B-117, B-118: gates Create PR on signed readiness + two-click confirm, sends Keep vN snapshot, and clears stale preflight on change", async () => {
    const submitPrSpy = vi.fn().mockResolvedValue({
      ok: true,
      data: {
        ok: true,
        dry_run: false,
        branch: "content-studio/ceres-v5",
        base_branch: "main",
        base_sha: "abcd1234",
        commit_sha: "deadbeef1234",
        files_changed: [
          "crates/tacsim/content/atlas/neighborhood.ceres_freeport.json",
          "crates/tacsim/content/atlas/neighborhood.ceres_freeport-v4.json",
        ],
        diff: "",
        diff_truncated: false,
        pushed: true,
        pr_url: "https://github.com/conclavio/rustmush/pull/9999",
        next_command: "git status",
      },
    });
    const preflightSpy = vi.fn().mockResolvedValue({
      ok: true,
      data: {
        ok: true,
        base_branch: "main",
        base_sha: "abcd1234",
        has_conflicts: false,
        has_errors: false,
        files: [
          {
            path: "crates/tacsim/content/atlas/neighborhood.ceres_freeport.json",
            status: "clean",
            upstream_exists: true,
            detail: "Clean.",
          },
        ],
        studio_branches: [],
      },
    });

    const unsignedFile = {
      id: "neighborhood.ceres_freeport",
      repoPath: "atlas/neighborhood.ceres_freeport.json",
      baselineDoc: { manifest: { id: "neighborhood.ceres_freeport", version: 4 }, entries: {} },
      currentDoc: { manifest: { id: "neighborhood.ceres_freeport", version: 5 }, entries: {} },
      checked: false,
      digest: null,
      refusals: [],
      cascade: false,
      latchedVersion: 4,
      preserveHistorical: true,
    };

    const { getByRole, queryByText, rerender } = render(WorkspacePrDrawer, {
      props: {
        stagedFiles: [unsignedFile],
        onCheckAll: vi.fn().mockResolvedValue(undefined),
        onSelectFile: vi.fn(),
        onRevertFile: vi.fn(),
        onToggleHistorical: vi.fn(),
        preflightFn: preflightSpy,
        submitPrFn: submitPrSpy,
      },
    });

    // B-115: unsigned file disables Create Branch & Open PR
    const openBtn = getByRole("button", { name: "Create Branch & Open PR" }) as HTMLButtonElement;
    expect(openBtn.disabled).toBe(true);

    // Run preflight, then mutate stagedFiles -> stale preflight badge must clear (B-118)
    await fireEvent.click(getByRole("button", { name: "Preflight Drift Check" }));
    await waitFor(() => expect(preflightSpy).toHaveBeenCalledTimes(1));
    await waitFor(() => expect(queryByText(/· clean/)).toBeTruthy());

    const signedFile = {
      ...unsignedFile,
      checked: true,
      digest: "abcdef0123456789",
    };
    await rerender({
      stagedFiles: [signedFile],
      onCheckAll: vi.fn().mockResolvedValue(undefined),
      onSelectFile: vi.fn(),
      onRevertFile: vi.fn(),
      onToggleHistorical: vi.fn(),
      preflightFn: preflightSpy,
      submitPrFn: submitPrSpy,
    });
    expect(queryByText(/· clean/)).toBeNull();

    // Now signed: first click arms confirm (does not call submitPrSpy yet)
    const armedBtn = getByRole("button", { name: "Create Branch & Open PR" }) as HTMLButtonElement;
    expect(armedBtn.disabled).toBe(false);
    await fireEvent.click(armedBtn);
    expect(submitPrSpy).not.toHaveBeenCalled();

    // Second click confirms and submits BOTH main file and historical -v4 snapshot (B-117)
    await fireEvent.click(getByRole("button", { name: "Confirm Create Branch & Open PR" }));
    await waitFor(() => expect(submitPrSpy).toHaveBeenCalledTimes(1));
    const submitted = submitPrSpy.mock.calls[0]![1];
    expect(submitted.dry_run).toBe(false);
    // B-044: the server refuses a stale base, so it is told what the edit started from.
    expect(submitted.files[0].baseline_sha256).toMatch(/^[0-9a-f]{64}$/);
    expect(submitted.files.map((f: { path: string }) => f.path)).toEqual([
      "crates/tacsim/content/atlas/neighborhood.ceres_freeport.json",
      "crates/tacsim/content/atlas/neighborhood.ceres_freeport-v4.json",
    ]);
  });

  it("53a B-044: the downloaded bundle says what each edit started from", async () => {
    const bundles: Blob[] = [];
    vi.stubGlobal("URL", Object.assign(URL, {
      createObjectURL: (blob: Blob) => `blob:${bundles.push(blob)}`,
      revokeObjectURL: () => {},
    }));
    const { getByRole, findByText } = render(WorkspacePrDrawer, {
      props: {
        stagedFiles: [
          {
            id: "tacsim.pack.dray",
            repoPath: "units/dray.json",
            baselineDoc: { label: "Dray" },
            currentDoc: { label: "Dray Mk2" },
            checked: true,
            digest: "abcdef0123456789",
            refusals: [],
            cascade: false,
            latchedVersion: null,
            preserveHistorical: false,
          },
        ],
        onCheckAll: vi.fn(),
        onSelectFile: vi.fn(),
        onRevertFile: vi.fn(),
        onToggleHistorical: vi.fn(),
      },
    });
    await fireEvent.click(getByRole("button", { name: "Download PR Bundle" }));
    await findByText(/Downloaded content-studio-pr-bundle\.json \(1 file\(s\)\)\. Put it at the root of a checkout/);
    expect(bundles).toHaveLength(1);
    const { files } = JSON.parse(await textOf(bundles[0]!));
    expect(files).toEqual([
      {
        path: "crates/tacsim/content/units/dray.json",
        content: '{\n  "label": "Dray Mk2"\n}\n',
        baseline_sha256: await computeSha256Hex('{"label":"Dray"}'),
      },
    ]);
  });

  it("says which file the preflight refused, and why", async () => {
    const path = "crates/tacsim/content/cast/dep.json";
    const detail = "Pins station.new@1, but the base branch has no such pack.";
    const doc = { manifest: { id: "tacsim.cast.dep", version: 1 }, entries: {} };
    const { getByRole, findByText } = render(WorkspacePrDrawer, {
      props: {
        stagedFiles: [
          {
            id: "tacsim.cast.dep",
            repoPath: "cast/dep.json",
            baselineDoc: null,
            currentDoc: doc,
            checked: true,
            digest: "abcdef0123456789",
            refusals: [],
            cascade: false,
            latchedVersion: null,
            preserveHistorical: false,
          },
        ],
        onCheckAll: vi.fn().mockResolvedValue(undefined),
        onSelectFile: vi.fn(),
        onRevertFile: vi.fn(),
        onToggleHistorical: vi.fn(),
        preflightFn: async () => ({
          ok: true as const,
          data: {
            ok: false,
            base_branch: "main",
            base_sha: "1a2b3c4d5e6f",
            has_conflicts: false,
            has_errors: true,
            files: [{ path, status: "invalid" as const, upstream_exists: false, detail }],
            studio_branches: [],
          },
        }),
      },
    });
    await fireEvent.click(getByRole("button", { name: "Preflight Drift Check" }));
    expect(await findByText(`Preflight refused ${path}: ${detail}`)).toBeTruthy();
    expect((getByRole("button", { name: "Create Branch & Open PR" }) as HTMLButtonElement).disabled).toBe(true);
  });

  it("filters staged cascade packs, focuses preferredSelectedId, and filters unified diff by changes-only and search query", async () => {
    const { getByRole, getByLabelText, getByTestId } = render(WorkspacePrDrawer, {
      props: {
        preferredSelectedId: "tacsim.cast.ceres_freeport",
        stagedFiles: [
          {
            id: "neighborhood.ceres_freeport",
            repoPath: "atlas/neighborhood.ceres_freeport.json",
            baselineDoc: { manifest: { id: "neighborhood.ceres_freeport", version: 4 }, title: "Old" },
            currentDoc: { manifest: { id: "neighborhood.ceres_freeport", version: 5 }, title: "New" },
            checked: true,
            digest: "111111111111",
            refusals: [],
            cascade: false,
            latchedVersion: 4,
            preserveHistorical: false,
          },
          {
            id: "tacsim.cast.ceres_freeport",
            repoPath: "cast/ceres_freeport.json",
            baselineDoc: {
              manifest: { id: "tacsim.cast.ceres_freeport", version: 1, requires: [{ id: "neighborhood.ceres_freeport", version: 4 }] },
              entries: { keep_me: "same", price_major: 10 },
            },
            currentDoc: {
              manifest: { id: "tacsim.cast.ceres_freeport", version: 2, requires: [{ id: "neighborhood.ceres_freeport", version: 5 }] },
              entries: { keep_me: "same", price_major: 25 },
            },
            checked: true,
            digest: "222222222222",
            refusals: [],
            cascade: true,
            latchedVersion: 1,
            preserveHistorical: false,
          },
        ],
        onCheckAll: vi.fn().mockResolvedValue(undefined),
        onSelectFile: vi.fn(),
        onRevertFile: vi.fn(),
        onToggleHistorical: vi.fn(),
      },
    });

    // preferredSelectedId automatically selects the cascade file
    const diffPre = getByTestId("active-unified-diff");
    expect(diffPre.textContent).toContain("cast/ceres_freeport.json");
    expect(diffPre.textContent).toContain("keep_me");

    // Cascade (1) filter pill narrows staged list to cascade packs
    await fireEvent.click(getByRole("button", { name: "Cascade (1)" }));
    expect(getByRole("heading", { name: "Staged Changes (1/2)" })).toBeTruthy();

    // Changes only drops unchanged context lines (keep_me) while retaining changed lines
    await fireEvent.click(getByLabelText("Show diff changes only"));
    expect(getByTestId("active-unified-diff").textContent).not.toContain("keep_me");
    expect(getByTestId("active-unified-diff").textContent).toContain("price_major");

    // Diff search narrows further to matching lines + hunk/file headers
    await fireEvent.input(getByLabelText("Filter diff lines"), { target: { value: "price_major" } });
    const filteredText = getByTestId("active-unified-diff").textContent ?? "";
    expect(filteredText).toContain("price_major");
    expect(filteredText).not.toContain("neighborhood.ceres_freeport");
  });

  it("prunes unchanged staged files from the readiness bar and runs passenger fare batch macros", async () => {
    const onRevertFile = vi.fn();
    const onApplyBatchEdits = vi.fn();
    const { getByRole, getByLabelText } = render(WorkspacePrDrawer, {
      props: {
        stagedFiles: [
          {
            id: "tacsim.pack.noop",
            repoPath: "units/noop.json",
            baselineDoc: { manifest: { id: "tacsim.pack.noop", version: 1 }, entries: {} },
            currentDoc: { manifest: { id: "tacsim.pack.noop", version: 1 }, entries: {} },
            checked: true,
            digest: "111111111111",
            refusals: [],
            cascade: false,
            latchedVersion: null,
            preserveHistorical: false,
          },
          {
            id: "tacsim.passengers.ceres",
            repoPath: "passengers/ceres.json",
            baselineDoc: {
              entries: {
                "passenger.nadia": {
                  kind: "passenger",
                  def: { npc: "npc.nadia", origin: "ceres", destination: "stickney", opening_fare_minor: 30000, max_fare_minor: 50000, funding_minor: 50000 },
                },
              },
            },
            currentDoc: {
              entries: {
                "passenger.nadia": {
                  kind: "passenger",
                  def: { npc: "npc.nadia", origin: "ceres", destination: "stickney", opening_fare_minor: 32000, max_fare_minor: 50000, funding_minor: 50000 },
                },
              },
            },
            checked: true,
            digest: "222222222222",
            refusals: [],
            cascade: false,
            latchedVersion: null,
            preserveHistorical: false,
          },
        ],
        onCheckAll: vi.fn().mockResolvedValue(undefined),
        onSelectFile: vi.fn(),
        onRevertFile,
        onToggleHistorical: vi.fn(),
        onApplyBatchEdits,
      },
    });

    // Readiness bar surfaces Prune Unchanged (1) and reverts only the no-op file
    await fireEvent.click(getByRole("button", { name: "Prune Unchanged (1)" }));
    expect(onRevertFile).toHaveBeenCalledTimes(1);
    expect(onRevertFile).toHaveBeenCalledWith("tacsim.pack.noop");

    // Batch Macros drawer supports scale_passenger_fares and applies updated doc
    await fireEvent.click(getByRole("button", { name: "Batch Macros" }));
    const macroSelect = getByLabelText("Macro") as HTMLSelectElement;
    await fireEvent.change(macroSelect, { target: { value: "scale_passenger_fares" } });
    await fireEvent.click(getByRole("button", { name: "Apply Batch to Workspace" }));
    expect(onApplyBatchEdits).toHaveBeenCalledTimes(1);
    const updates = onApplyBatchEdits.mock.calls[0]![0] as Array<{ id: string }>;
    expect(updates.map((u) => u.id)).toEqual(["tacsim.passengers.ceres"]);
  });

  it("renders Domain Impact Matrix, companion advisories, and executes 1-click Auto-Fix Ready Issues", async () => {
    const onToggleHistorical = vi.fn();
    const onRevertFile = vi.fn();
    const onApplyBatchEdits = vi.fn();
    const { getByRole, getByTestId } = render(WorkspacePrDrawer, {
      props: {
        stagedFiles: [
          {
            id: "neighborhood.ceres_freeport",
            repoPath: "atlas/neighborhood.ceres_freeport.json",
            baselineDoc: { manifest: { id: "neighborhood.ceres_freeport", version: 4, requires: [] }, entries: { "room.a": { def: { name: "Old" } } } },
            currentDoc: { manifest: { id: "neighborhood.ceres_freeport", version: 5, requires: [] }, entries: { "room.a": { def: { name: "New" } } } },
            checked: true,
            digest: "aaa111",
            refusals: [],
            cascade: false,
            latchedVersion: 4,
            preserveHistorical: false,
          },
          {
            id: "tacsim.pack.scout_new",
            repoPath: "units/scout_new.json",
            baselineDoc: null,
            currentDoc: {
              manifest: { id: "tacsim.pack.scout_new", version: 1, requires: [{ id: "neighborhood.ceres_freeport", version: 4 }] },
              entries: { "tacsim.unit.scout_new": { def: { label: "Scout" } } },
            },
            checked: false,
            digest: null,
            refusals: [],
            cascade: false,
            latchedVersion: null,
            preserveHistorical: false,
          },
          {
            id: "tacsim.quest.noop",
            repoPath: "quests/noop.json",
            baselineDoc: { manifest: { id: "tacsim.quest.noop", version: 1 }, entries: {} },
            currentDoc: { manifest: { id: "tacsim.quest.noop", version: 1 }, entries: {} },
            checked: true,
            digest: "bbb222",
            refusals: [],
            cascade: false,
            latchedVersion: null,
            preserveHistorical: false,
          },
        ],
        onCheckAll: vi.fn().mockResolvedValue(undefined),
        onSelectFile: vi.fn(),
        onRevertFile,
        onToggleHistorical,
        onApplyBatchEdits,
      },
    });

    expect(getByTestId("pr-domain-impact").textContent).toContain("station (1)");
    expect(getByTestId("pr-domain-impact").textContent).toContain("unit (1");
    expect(getByTestId("pr-companion-warnings").textContent).toContain("LATCHED_VERSION_NO_SNAPSHOT");
    expect(getByTestId("pr-companion-warnings").textContent).toContain("MISSING_COMPANION_LOOK");
    expect(getByTestId("pr-remediation-plan").textContent).toContain("Auto-Fix Ready Issues (3)");

    await fireEvent.click(getByRole("button", { name: "Auto-Fix Ready Issues (3)" }));
    expect(onToggleHistorical).toHaveBeenCalledWith("neighborhood.ceres_freeport", true);
    expect(onRevertFile).toHaveBeenCalledWith("tacsim.quest.noop");
    expect(onApplyBatchEdits).toHaveBeenCalledTimes(1);
    const syncedUpdates = onApplyBatchEdits.mock.calls[0]![0] as Array<{ id: string }>;
    expect(syncedUpdates.map((u) => u.id)).toEqual(["tacsim.pack.scout_new"]);
  });

  it("renders Workspace Content Quality Rollup pill/drawer and shows each heal before it applies one", async () => {
    const quest = (prerequisite: JsonValue): JsonValue => ({
      kind: "quest",
      def: { npc: "npc.a", title: "A", introduction: "B", completion: "C", destination: "ceres", prerequisite, checkpoints: [] },
    });
    const onApplyBatchEdits = vi.fn();
    const stagedFiles: Array<import("$lib/content/workspace-pr").StagedWorkspaceFile> = [
      {
        id: "neighborhood.broken_hub",
        repoPath: "atlas/neighborhood.broken_hub.json",
        baselineDoc: null,
        currentDoc: {
          manifest: { id: "neighborhood.broken_hub", version: 1, kind: "neighborhood" },
          entries: {
            neighborhood: { kind: "neighborhood", def: { name: "Broken Hub", region: "sol", setting: "station" } },
            "structure.hub": {
              kind: "structure",
              def: { name: "Hub", floors: [{ index: 0, name: "Deck 0", z_offset_m: 0, height_m: 4.5 }] },
            },
            "room.dock": {
              kind: "room",
              def: {
                name: "Main Dock",
                short_desc: "",
                desc: "You see warp hulls landing on gravity plating.",
                kind: "indoor",
                surface: { floor: ["structure.hub", 0] },
                footprint: { rect: [[0, 0], [20, 20]] },
                markers: ["port.dock"],
                details: {},
              },
            },
          },
        },
        checked: false,
        digest: null,
        refusals: [],
        cascade: false,
        latchedVersion: null,
        preserveHistorical: false,
      },
      {
        id: "tacsim.quests.pair",
        repoPath: "quests/pair.json",
        baselineDoc: null,
        currentDoc: {
          manifest: { id: "tacsim.quests.pair", version: 1, kind: "campaign_seed", requires: [] },
          entries: { "quest.one": quest("open"), "quest.two": quest({ completed: { quest: "quest.one" } }) },
        },
        checked: false,
        digest: null,
        refusals: [],
        cascade: false,
        latchedVersion: null,
        preserveHistorical: false,
      },
    ];

    const { getByTestId, queryByTestId } = render(WorkspacePrDrawer, {
      props: {
        stagedFiles,
        onCheckAll: vi.fn().mockResolvedValue(undefined),
        onSelectFile: vi.fn(),
        onRevertFile: vi.fn(),
        onToggleHistorical: vi.fn(),
        onApplyBatchEdits,
      },
    });

    const pill = getByTestId("workspace-quality-pill");
    expect(pill.textContent).toContain("0/2 passing");
    await fireEvent.click(pill);
    const drawer = getByTestId("workspace-quality-drawer");
    expect(drawer.textContent).toContain("Content advice score");
    expect(drawer.textContent).toContain("2 to look at");
    expect(drawer.textContent).not.toMatch(/Grade|Ready|Blocked/);

    await fireEvent.click(getByTestId("workspace-heal-all-btn"));
    expect(onApplyBatchEdits).not.toHaveBeenCalled();
    expect(getByTestId("heal-preview").textContent).toContain("tacsim.quests.pair/quest.one");
    await fireEvent.click(getByTestId("heal-cancel-btn"));
    expect(queryByTestId("heal-preview")).toBeNull();
    expect(onApplyBatchEdits).not.toHaveBeenCalled();

    await fireEvent.click(getByTestId("workspace-heal-all-btn"));
    await fireEvent.click(getByTestId("heal-accept-btn"));
    expect(onApplyBatchEdits).toHaveBeenCalledTimes(1);
    const updates = onApplyBatchEdits.mock.calls[0]![0] as Array<{ id: string }>;
    // The station healer writes prose, so Heal All leaves the station alone.
    expect(updates.map((u) => u.id)).toEqual(["tacsim.quests.pair"]);
  });

  it("displays baseline-vs-staged quality delta, and Prepare PR heals nothing", async () => {
    const onApplyBatchEdits = vi.fn();
    const onRevertFile = vi.fn();
    const onToggleHistorical = vi.fn();
    const cleanDrill = {
      version: 1,
      id: "tacsim.tool.drill_core_mk1",
      label: "Mk1 core drill",
      role: {
        drill: {
          cycle_s: 1800,
          rock_factor: 2,
          energy_cu: 2000,
          yield_t: { lean: 1, fair: 2, rich: 3 },
        },
      },
      note: "Standard Mk1 drill.",
    };
    const stagedFiles: Array<import("$lib/content/workspace-pr").StagedWorkspaceFile> = [
      {
        id: "tacsim.tool.drill_core_mk1",
        repoPath: "tools/drill_core_mk1.json",
        baselineDoc: cleanDrill,
        currentDoc: {
          version: 1,
          id: "tacsim.tool.drill_core_mk1",
          label: "",
          role: { drill: { cycle_s: 0, rock_factor: 0, energy_cu: 0, yield_t: { lean: 0, fair: 0, rich: 0 } } },
        },
        checked: false,
        digest: null,
        refusals: [],
        cascade: false,
        latchedVersion: null,
        preserveHistorical: false,
      },
      {
        id: "tacsim.tool.unchanged",
        repoPath: "tools/unchanged.json",
        baselineDoc: cleanDrill,
        currentDoc: cleanDrill,
        checked: true,
        digest: "sig",
        refusals: [],
        cascade: false,
        latchedVersion: null,
        preserveHistorical: false,
      },
    ];

    const { getByTestId } = render(WorkspacePrDrawer, {
      props: {
        stagedFiles,
        onCheckAll: vi.fn().mockResolvedValue(undefined),
        onSelectFile: vi.fn(),
        onRevertFile,
        onToggleHistorical,
        onApplyBatchEdits,
      },
    });

    const pill = getByTestId("workspace-quality-pill");
    expect(pill.textContent).toContain("1 regr");
    await fireEvent.click(pill);
    expect(getByTestId("workspace-delta-tacsim.tool.drill_core_mk1").textContent).toContain("regressed");

    await fireEvent.click(getByTestId("workspace-release-pipeline-btn"));
    expect(onRevertFile).toHaveBeenCalledWith("tacsim.tool.unchanged");
    expect(onApplyBatchEdits).not.toHaveBeenCalled();
  });

  it("surfaces staged room-rename cross-pack breakage and rewires NPCs via 1-click Sync Cross-Pack Refs", async () => {
    const onApplyBatchEdits = vi.fn();
    const stagedFiles: Array<import("$lib/content/workspace-pr").StagedWorkspaceFile> = [
      {
        id: "neighborhood.ceres_freeport",
        repoPath: "atlas/neighborhood.ceres_freeport.json",
        baselineDoc: {
          manifest: { id: "neighborhood.ceres_freeport", version: 4, kind: "neighborhood" },
          entries: {
            "room.c10_slack_line": { kind: "room", def: { name: "The Slack Line", zone: "public" } },
          },
        },
        currentDoc: {
          manifest: { id: "neighborhood.ceres_freeport", version: 5, kind: "neighborhood" },
          entries: {
            "room.c10_crew_lounge": { kind: "room", def: { name: "The Slack Line", zone: "public" } },
          },
        },
        checked: false,
        digest: null,
        refusals: [],
        cascade: false,
        latchedVersion: 4,
        preserveHistorical: true,
      },
      {
        id: "tacsim.cast.ceres_freeport",
        repoPath: "cast/ceres_freeport.json",
        baselineDoc: null,
        currentDoc: {
          manifest: { id: "tacsim.cast.ceres_freeport", version: 1, kind: "campaign_seed" },
          entries: {
            "npc.nadia": {
              kind: "npc",
              def: { name: "Nadia", room_pack: "neighborhood.ceres_freeport", room: "room.c10_slack_line", tier: "minor", profile: {} },
            },
          },
        },
        checked: false,
        digest: null,
        refusals: [],
        cascade: false,
        latchedVersion: null,
        preserveHistorical: false,
      },
    ];

    const { getByTestId } = render(WorkspacePrDrawer, {
      props: {
        stagedFiles,
        onCheckAll: vi.fn().mockResolvedValue(undefined),
        onSelectFile: vi.fn(),
        onRevertFile: vi.fn(),
        onToggleHistorical: vi.fn(),
        onApplyBatchEdits,
      },
    });

    const refsPill = getByTestId("workspace-cross-pack-pill");
    expect(refsPill.textContent).toContain("1 broken");
    await fireEvent.click(refsPill);
    expect(getByTestId("workspace-cross-pack-drawer").textContent).toContain("1 from staged edits");

    await fireEvent.click(getByTestId("workspace-cross-pack-sync-btn"));
    expect(onApplyBatchEdits).toHaveBeenCalledTimes(1);
    const updates = onApplyBatchEdits.mock.calls[0]![0] as Array<{ id: string; nextDoc: { entries: { "npc.nadia": { def: { room: string } } } } }>;
    expect(updates).toHaveLength(1);
    expect(updates[0]!.id).toBe("tacsim.cast.ceres_freeport");
    expect(updates[0]!.nextDoc.entries["npc.nadia"].def.room).toBe("room.c10_crew_lounge");
  });

  it("B-160: asks for the target of a broken reference that no rename explains", async () => {
    const onApplyBatchEdits = vi.fn();
    const file = (id: string, repoPath: string, entries: JsonValue) => ({
      id, repoPath, baselineDoc: null, currentDoc: { manifest: { id, version: 1 }, entries } as JsonValue,
      checked: false, digest: null, refusals: [], cascade: false, latchedVersion: null, preserveHistorical: false,
    });
    const { getByTestId, getByLabelText, queryByTestId } = render(WorkspacePrDrawer, {
      props: {
        stagedFiles: [
          file("neighborhood.vesta", "atlas/neighborhood.vesta.json", {
            "room.bar": { kind: "room", def: { name: "Bar" } },
            "room.quay": { kind: "room", def: { name: "Quay" } },
          }),
          file("tacsim.cast.vesta", "cast/vesta.json", {
            "npc.vale": { kind: "npc", def: { name: "Vale", tier: "minor", room_pack: "neighborhood.vesta", room: "room.gone", profile: {} } },
          }),
        ],
        onCheckAll: vi.fn().mockResolvedValue(undefined),
        onSelectFile: vi.fn(),
        onRevertFile: vi.fn(),
        onToggleHistorical: vi.fn(),
        onApplyBatchEdits,
      },
    });
    await fireEvent.click(getByTestId("workspace-cross-pack-pill"));
    expect(queryByTestId("workspace-cross-pack-sync-btn")).toBeNull();
    await fireEvent.change(getByLabelText("Choose a target for npc.vale"), {
      target: { value: "neighborhood.vesta::room.quay" },
    });
    await fireEvent.click(getByTestId("workspace-cross-pack-sync-btn"));
    expect(JSON.stringify(onApplyBatchEdits.mock.calls[0]![0])).toContain('"room":"room.quay"');
  });

  it("displays live semantic breaking-change audit and appends reviewer checklist to PR body", async () => {
    const stagedFiles = [
      {
        id: "tacsim.pack.line_tank",
        repoPath: "units/line_tank.json",
        baselineDoc: {
          manifest: { id: "tacsim.pack.line_tank", version: 2 },
          entries: {
            "tacsim.unit.line_tank": { kind: "unit", def: { armor: 400 } },
            "tacsim.unit.legacy": { kind: "unit", def: { armor: 200 } },
          },
        },
        currentDoc: {
          manifest: { id: "tacsim.pack.line_tank", version: 2 },
          entries: {
            "tacsim.unit.line_tank": { kind: "unit", def: { armor: 900 } },
          },
        },
        checked: false,
        digest: null,
        refusals: [],
        cascade: false,
        latchedVersion: 2,
        preserveHistorical: false,
      },
    ];

    const { getByTestId } = render(WorkspacePrDrawer, {
      props: {
        stagedFiles,
        onCheckAll: vi.fn().mockResolvedValue(undefined),
        onSelectFile: vi.fn(),
        onRevertFile: vi.fn(),
        onToggleHistorical: vi.fn(),
      },
    });

    const auditBox = getByTestId("workspace-breaking-change-audit");
    expect(auditBox.textContent).toContain("SemVer major");
    expect(auditBox.textContent).toContain("ENTRY_DELETED");
    expect(auditBox.textContent).toContain("LATCHED_INPLACE_EDIT");

    await fireEvent.click(getByTestId("append-checklist-btn"));
    expect(auditBox.parentElement?.textContent).toContain("Appended Migration Risk & Reviewer Checklist");
  });

  it("displays live Source-Tree PR Payload Gate fingerprint and unsigned digest warning (PR 240)", () => {
    const { getByTestId } = render(WorkspacePrDrawer, {
      props: {
        stagedFiles: [
          {
            id: "tacsim.pack.new_hull",
            repoPath: "units/new_hull.json",
            baselineDoc: null,
            currentDoc: {
              manifest: { id: "tacsim.pack.new_hull", version: 1, digest: "0".repeat(64) },
              entries: {},
            },
            checked: false,
            digest: null,
            refusals: [],
            cascade: false,
            latchedVersion: null,
            preserveHistorical: false,
          },
        ],
        onCheckAll: vi.fn().mockResolvedValue(undefined),
        onSelectFile: vi.fn(),
        onRevertFile: vi.fn(),
        onToggleHistorical: vi.fn(),
      },
    });

    const gate = getByTestId("pr-payload-verifier");
    expect(gate.textContent).toContain("Source-Tree PR Payload Gate:");
    expect(gate.textContent).toContain("PR Payload: advice score 94%");
    expect(gate.textContent).toContain("UNSIGNED_PLACEHOLDER_DIGEST");
  });

  it("pins Release Dossier baseline and shows live revision diff after staged edits (PR 252)", async () => {
    const brokenFile = {
      id: "region.pin_test",
      repoPath: "atlas/region.pin_test.json",
      baselineDoc: null,
      currentDoc: { manifest: { id: "region.pin_test", kind: "atlas_region", version: 1, requires: [] }, entries: {} },
      checked: true,
      digest: "b".repeat(64),
      refusals: [],
      cascade: false,
      latchedVersion: null,
      preserveHistorical: false,
    };
    const fixedFile = {
      ...brokenFile,
      currentDoc: {
        manifest: { id: "region.pin_test", kind: "atlas_region", version: 1, requires: [] },
        entries: {
          "region.pin_test": {
            kind: "region",
            def: {
              name: "Pin Test Basin",
              kind: "surface",
              body: "pin_test",
              extent: [[0, 0], [400, 400]],
              datum_m: 0,
              background: { surface: "regolith", mix: [], relief_cm: 0, relief_period_cm: 1000, seed: 2350 },
              ground_resolution_cm: 1000,
              theme: {
                name: "TacSim 2350",
                banned: ["warp", "hyperspace", "FTL", "teleport", "alien", "android", "gravity plating", "you see"],
                desc_length: "medium",
                pov_rules: "Present tense, no second person.",
              },
            },
          },
        },
      },
    };

    const props = {
      stagedFiles: [brokenFile],
      onCheckAll: vi.fn().mockResolvedValue(undefined),
      onSelectFile: vi.fn(),
      onRevertFile: vi.fn(),
      onToggleHistorical: vi.fn(),
    };
    const { getByTestId, rerender } = render(WorkspacePrDrawer, { props });

    await fireEvent.click(getByTestId("workspace-dossier-btn"));
    await fireEvent.click(getByTestId("dossier-pin-baseline-btn"));
    expect(getByTestId("dossier-revision-diff-panel").textContent).toContain("neutral");

    await rerender({ ...props, stagedFiles: [fixedFile] });
    const diffPanel = getByTestId("dossier-revision-diff-panel");
    expect(diffPanel.textContent).toContain("improved");
    expect(diffPanel.textContent).toContain("~1");
    expect(getByTestId("dossier-copy-diff-btn")).toBeTruthy();
  });

  it("opens PR Wave Planner, lists dependency-stacked waves, applies wave metadata, and exports Markdown", async () => {
    const stagedFiles: Array<import("$lib/content/workspace-pr").StagedWorkspaceFile> = [
      {
        id: "region.vesta_ridge",
        repoPath: "atlas/region.vesta_ridge.json",
        baselineDoc: null,
        currentDoc: { manifest: { id: "region.vesta_ridge", version: 1, requires: [] }, entries: {} },
        checked: true,
        digest: null,
        refusals: [],
        cascade: false,
        latchedVersion: null,
        preserveHistorical: false,
      },
      {
        id: "neighborhood.vesta_ridge",
        repoPath: "atlas/neighborhood.vesta_ridge.json",
        baselineDoc: null,
        currentDoc: {
          manifest: {
            id: "neighborhood.vesta_ridge",
            version: 1,
            requires: [{ id: "region.vesta_ridge", version: 1 }],
          },
          entries: {},
        },
        checked: true,
        digest: null,
        refusals: [],
        cascade: false,
        latchedVersion: null,
        preserveHistorical: false,
      },
    ];

    const { getByTestId, getAllByTestId } = render(WorkspacePrDrawer, {
      props: {
        stagedFiles,
        onCheckAll: vi.fn().mockResolvedValue(undefined),
        onSelectFile: vi.fn(),
        onRevertFile: vi.fn(),
        onToggleHistorical: vi.fn(),
      },
    });

    const toggleBtn = getByTestId("workspace-pr-waves-btn");
    expect(toggleBtn.textContent).toContain("PR Waves (2)");
    await fireEvent.click(toggleBtn);

    const panel = getByTestId("workspace-pr-waves-panel");
    expect(panel.textContent).toContain("PR Wave Planner: advice score 100%");
    expect(panel.textContent).toContain("1 parallel, 1 stacked");
    const rows = getAllByTestId("pr-wave-row");
    expect(rows).toHaveLength(2);
    expect(rows[0]!.textContent).toContain("content/wave-1-region");
    expect(rows[1]!.textContent).toContain("base content/wave-1-region");

    await fireEvent.click(getByTestId("copy-pr-wave-plan-btn"));
    expect(getByTestId("pr-wave-copy-note").textContent).toContain("PR Wave Plan (.md)");

    expect(getByTestId("pr-wave-stack-summary").textContent).toContain("2/2 executable");
    expect(getByTestId("pr-wave-stack-summary").textContent).toContain("Every file is signed");

    await fireEvent.click(getByTestId("copy-pr-wave-bash-btn"));
    expect(getByTestId("pr-wave-copy-note").textContent).toContain("PR Wave Stack (.sh)");

    await fireEvent.click(getByTestId("copy-pr-wave-ps1-btn"));
    expect(getByTestId("pr-wave-copy-note").textContent).toContain("PR Wave Stack (.ps1)");

    await fireEvent.click(getByTestId("copy-pr-wave-manifest-btn"));
    expect(getByTestId("pr-wave-copy-note").textContent).toContain("PR Wave Manifest (.json)");
  });

  it("renders Executive Catalog Matrix scorecard bar and copies/appends Release Dossier Markdown (Engine #160)", async () => {
    const stagedFiles: Array<import("$lib/content/workspace-pr").StagedWorkspaceFile> = [
      {
        id: "tacsim.tool.battery_mk1",
        repoPath: "tools/battery_mk1.json",
        baselineDoc: null,
        currentDoc: {
          version: 1,
          id: "tacsim.tool.battery_mk1",
          label: "Mk1 rig battery",
          role: {
            battery: {
              capacity_cu: 100000,
              bay_recharge_cu_per_ic_hour: 50000,
              drive_cu_per_nominal_cell: 15,
              reserve_permille: 50,
            },
          },
          note: "Standard Mk1 rig battery.",
        },
        checked: true,
        digest: "sig1",
        refusals: [],
        cascade: false,
        latchedVersion: null,
        preserveHistorical: false,
      },
      {
        id: "tacsim.tool.drill_core_mk1",
        repoPath: "tools/drill_core_mk1.json",
        baselineDoc: null,
        currentDoc: {
          version: 1,
          id: "tacsim.tool.drill_core_mk1",
          label: "Mk1 core drill",
          role: {
            drill: {
              cycle_s: 1800,
              rock_factor: 2,
              energy_cu: 2000,
              yield_t: { lean: 1, fair: 2, rich: 3 },
            },
          },
          note: "Standard Mk1 core drill.",
        },
        checked: true,
        digest: "sig2",
        refusals: [],
        cascade: false,
        latchedVersion: null,
        preserveHistorical: false,
      },
      {
        id: "tacsim.tool.scanner_mk1",
        repoPath: "tools/scanner_mk1.json",
        baselineDoc: null,
        currentDoc: {
          version: 1,
          id: "tacsim.tool.scanner_mk1",
          label: "Mk1 survey mast",
          role: {
            scanner: {
              scan_s: 600,
              scan_radius_cells: 48,
              mast_cm: 250,
              scan_cu: 1000,
              sound_s: 1200,
              sound_radius_cells: 16,
              quiet_radius_cells: 8,
              sound_cu: 2000,
            },
          },
          note: "Standard Mk1 survey mast.",
        },
        checked: true,
        digest: "sig3",
        refusals: [],
        cascade: false,
        latchedVersion: null,
        preserveHistorical: false,
      },
    ];

    const { getByTestId, getAllByTestId } = render(WorkspacePrDrawer, {
      props: {
        stagedFiles,
        onCheckAll: vi.fn().mockResolvedValue(undefined),
        onSelectFile: vi.fn(),
        onRevertFile: vi.fn(),
        onToggleHistorical: vi.fn(),
      },
    });

    const execBar = getByTestId("workspace-executive-matrix-bar");
    expect(execBar.textContent).toContain("Executive Catalog Matrix:");
    expect(execBar.textContent).toContain("1/15 domains");
    expect(getAllByTestId("executive-domain-chip")).toHaveLength(1);
    expect(getAllByTestId("executive-domain-chip")[0]!.textContent).toContain(
      "Surface Mining & Field-Ops Suite",
    );
    expect(getByTestId("executive-remediation-plan").textContent).toContain("Remediation Plan");
    expect(getAllByTestId("executive-remediation-row").length).toBeGreaterThan(0);

    await fireEvent.click(getByTestId("copy-executive-dossier-md-btn"));
    expect(getByTestId("executive-dossier-copy-note").textContent).toContain(
      "Executive Dossier (.md)",
    );

    await fireEvent.click(getByTestId("append-executive-dossier-btn"));
    expect(document.body.textContent).toContain(
      "Appended Executive Catalog Matrix Dossier to PR description.",
    );

    const deltaBar = getByTestId("executive-matrix-delta-bar");
    expect(deltaBar.textContent).toContain("Cross-Domain Matrix Gate");
    await fireEvent.click(getByTestId("copy-executive-delta-md-btn"));
    expect(getByTestId("executive-dossier-copy-note").textContent).toContain(
      "Executive Delta (.md)",
    );
    await fireEvent.click(getByTestId("append-executive-delta-btn"));
    expect(document.body.textContent).toContain(
      "Appended Cross-Domain Executive Matrix Regression Gate to PR description.",
    );
  });
});
