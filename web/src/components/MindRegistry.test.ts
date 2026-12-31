// @vitest-environment jsdom
// The Registry's part of the Mind Workshop (doc 53 unit CL.36). `mind_registry_words.json` is read by the tests of all
// three clients: the same words of the player make the same request, and the second press says the same.

import { readFileSync } from "node:fs";
import { resolve } from "node:path";

import { cleanup, fireEvent, render, screen } from "@testing-library/svelte";
import { tick } from "svelte";
import { afterEach, describe, expect, it, vi } from "vitest";

import MindRegistry from "./MindRegistry.svelte";
import { registryAct, type RegistryForm, type RegistryKind } from "$lib/mind-registry";
import type { MindRequest, MindResponse } from "$lib/proto";
import { type MindRpc, MindsStore } from "$lib/stores/minds.svelte";

interface Case {
  kind: RegistryKind;
  form: Partial<RegistryForm>;
  request?: MindRequest;
  names?: string;
  missing?: string;
}
const { cases } = JSON.parse(readFileSync(resolve(process.cwd(), "src/lib/fixtures/mind_registry_words.json"), "utf8")) as { cases: Case[] };
const EMPTY: RegistryForm = { name: "", revision: "", charter: "", filed: "", hulls: "", text: "" };

const read = (revision: number): MindResponse => ({
  status: "read", name: "scout", revision: null, base: { edit: 3, revision },
  draft: { source: "", schema: {}, profiles: {}, rules: {}, presets: {}, declared_class: "II", mind_abi: "v1" },
  rules_text: {}, rules_source: {}, diagnostics: [],
});
const button = (name: string | RegExp) => screen.getByRole<HTMLButtonElement>("button", { name });

afterEach(cleanup);

describe("the Registry in the Mind Workshop", () => {
  it.each(cases)("asks for $kind as the other clients do: $form", ({ kind, form, request, names, missing }) => {
    expect(registryAct(kind, { ...EMPTY, ...form })).toEqual(missing ?? { request, names });
  });

  it("files the last saved revision on the second press, and shows what the server answered", async () => {
    const rpc = vi.fn<MindRpc>().mockResolvedValueOnce(read(4)).mockResolvedValue({ status: "staged", line: "Filing scout@4 as scout." });
    const minds = new MindsStore(rpc);
    await minds.load("scout");
    render(MindRegistry, { props: { minds } });
    await fireEvent.click(button("File"));
    expect(rpc).toHaveBeenCalledTimes(1);
    await fireEvent.click(button(/^Confirm: File scout@4 under the charter scout\./));
    await tick();
    expect(rpc.mock.calls[1]![0]).toEqual({ op: "file", name: "scout", revision: "4", charter_name: null });
    await vi.waitFor(() => expect(minds.notice).toBe("Filing scout@4 as scout."));
  });

  it("asks anew after a change of the form, and never files the revision before a save (B-093)", async () => {
    const rpc = vi.fn<MindRpc>().mockResolvedValueOnce(read(4)).mockResolvedValueOnce(read(5)).mockResolvedValue({ status: "error", code: "not_rated", message: "It has no finished Registry rating." });
    const minds = new MindsStore(rpc);
    await minds.load("scout");
    render(MindRegistry, { props: { minds } });
    await fireEvent.click(button("File"));
    await minds.load("scout");
    await tick();
    await fireEvent.click(button("File"));
    expect(rpc).toHaveBeenCalledTimes(2);
    await fireEvent.click(button(/^Confirm: File scout@5/));
    await vi.waitFor(() => expect(minds.error).toBe("It has no finished Registry rating."));
    // A claim lacks its hulls, and nothing goes out.
    await fireEvent.click(button("File a claim"));
    expect(screen.getByRole("alert").textContent).toBe("Name one to eight hulls by number, as #77 #91.");
    expect(rpc).toHaveBeenCalledTimes(3);
  });
});
