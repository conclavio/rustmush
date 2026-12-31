// An answer of `content-pr`, as the workspace drawer reads it from a file.
import { fireEvent, screen } from "@testing-library/svelte";
import { buildStagedPrFiles, contentPrFilesSha256, type StagedWorkspaceFile } from "$lib/content/workspace-pr";

/** Load `body` into the open drawer, as the program's answer about `staged`. */
export async function loadAnswer(staged: readonly StagedWorkspaceFile[], body: object): Promise<void> {
  const text = JSON.stringify({ ...body, files_sha256: contentPrFilesSha256(buildStagedPrFiles(staged)) });
  const input = screen.getByLabelText("Load an answer of content-pr");
  Object.defineProperty(input, "files", { value: [{ name: "content-studio-answer.json", text: async () => text }], configurable: true });
  await fireEvent.change(input);
}
