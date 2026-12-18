// @vitest-environment jsdom
import { fireEvent, render } from "@testing-library/svelte";
import { describe, expect, it, vi } from "vitest";
import CatalogStudio from "./CatalogStudio.svelte";
import WorkspacePrDrawer from "./WorkspacePrDrawer.svelte";
import { buildMindStarterTemplate } from "$lib/content/mind-script-editor";
import type { StagedWorkspaceFile } from "$lib/content/workspace-pr";

describe("Semantic Diff & Mind Script Studio UI", () => {
  it("renders Rhai Mind Script op-budget inspector and applies starter templates", async () => {
    const onChange = vi.fn();
    const mindDoc = {
      kind: "mind_script",
      repo_path: "minds/kirkwood_picket.rhai",
      sha256: "0".repeat(64),
      source: buildMindStarterTemplate("picket"),
    };
    const { getByLabelText, getByRole, getByText } = render(CatalogStudio, {
      documentJson: mindDoc,
      onChange,
    });
    expect(getByLabelText("Rhai tactical mind script editor")).toBeTruthy();
    expect(getByText(/Recommended: Class I/)).toBeTruthy();

    await fireEvent.click(getByRole("button", { name: "Miner Template" }));
    expect(onChange).toHaveBeenCalled();
    const updated = onChange.mock.calls[0]![0] as { source: string };
    expect(updated.source).toContain("miner_cycle_clear");
  });

  it("renders Semantic JSON Changes and auto-fills PR Markdown summary in WorkspacePrDrawer", async () => {
    const staged: StagedWorkspaceFile[] = [
      {
        id: "tacsim.pack.line_tank",
        repoPath: "units/line_tank.json",
        baselineDoc: { entries: { u: { def: { armor: 100 } } } },
        currentDoc: { entries: { u: { def: { armor: 150 } } } },
        checked: true,
        digest: "abcd1234",
        refusals: [],
        cascade: false,
        latchedVersion: 1,
        preserveHistorical: false,
      },
    ];
    const { getByLabelText, getByRole, container } = render(WorkspacePrDrawer, {
      stagedFiles: staged,
      onCheckAll: vi.fn(async () => {}),
      onSelectFile: vi.fn(),
      onRevertFile: vi.fn(),
      onToggleHistorical: vi.fn(),
    });
    const semBox = getByLabelText("Semantic JSON changes");
    expect(semBox.textContent).toContain("(+50)");

    await fireEvent.click(getByRole("button", { name: "Auto-Fill Semantic Summary" }));
    const textarea = container.querySelector("textarea") as HTMLTextAreaElement;
    expect(textarea.value).toContain("Content Studio Change Summary");
    expect(textarea.value).toContain("(+50)");
  });
});
