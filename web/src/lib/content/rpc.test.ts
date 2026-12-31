import { afterEach, describe, expect, it, vi } from "vitest";
import type { ContentStudioResponse } from "../proto";
import type { WsClient } from "../ws";
import { ContentStudioRpc, STUDIO_TIMEOUT_MS } from "./rpc";

afterEach(() => vi.useRealTimers());

describe("ContentStudioRpc", () => {
  it("waits for a slow Content Assist draft, and gives up on it in the end", async () => {
    vi.useFakeTimers();
    let id = 0;
    let receive: (value: unknown) => void = () => {};
    const transport = {
      on: (_: string, callback: typeof receive) => {
        receive = callback;
        return () => {};
      },
      invoke: () => ++id,
    };
    const rpc = new ContentStudioRpc(transport as unknown as WsClient);
    const assist = { op: "assist", family: "npc", scope: "full", brief: "b", context: {} } as const;
    const drafted = rpc.request(assist);
    const lost = rpc.request(assist);
    const read = rpc.request({ op: "read", id: "tacsim.crew.ceres" });

    vi.advanceTimersByTime(STUDIO_TIMEOUT_MS);
    expect(await read).toMatchObject({ status: "error", code: "timeout" });

    // One model call of 60 s and its repair.
    vi.advanceTimersByTime(120_000 - STUDIO_TIMEOUT_MS);
    const result: ContentStudioResponse = { status: "assisted", patch: {}, model: "m", prompt_hash: "0" };
    receive({ d: { id: 1, result: { service: "content_studio", result } } });
    expect(await drafted).toEqual(result);

    vi.advanceTimersByTime(60_000);
    expect(await lost).toMatchObject({ status: "error", code: "timeout" });
  });
});
