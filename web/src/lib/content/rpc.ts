// The staff content studio's server half, asked over the `content_studio` invoke
// (doc 34 cut CS.0a, D-34-7): catalog indexing, pack/table check and canonical
// SHA-256 signing, live dev-world apply, and `BUILDER_LLM`-gated co-authoring.
import type { ContentStudioRequest, ContentStudioResponse, JsonValue } from "../proto";
import type { WsClient } from "../ws";

/** How long a studio invoke may take before reporting a timeout. */
export const STUDIO_TIMEOUT_MS = 30_000;
/** The same for `assist`: the server's model call may take 60 s, and one repair call as long again. */
export const STUDIO_ASSIST_TIMEOUT_MS = 150_000;

/** In front of an id, it asks for the repository's text (`REPOSITORY_ID_PREFIX` in mush-proto). */
const REPOSITORY_ID_PREFIX = "repository/";

/**
 * Read a document to edit it. `baselineDoc` is the repository's text, with which a pull request is
 * compared: after a live publish `content` is a text that was never merged, and `liveOnly` says so.
 */
export async function readForEdit(
  rpc: Pick<ContentStudioRpc, "request">,
  id: string,
): Promise<
  | (Extract<ContentStudioResponse, { status: "document" }> & { baselineDoc: JsonValue; liveOnly: boolean })
  | Exclude<ContentStudioResponse, { status: "document" }>
> {
  const live = await rpc.request({ op: "read", id });
  if (live.status !== "document") return live;
  const repository = await rpc.request({ op: "read", id: `${REPOSITORY_ID_PREFIX}${id}` });
  if (repository.status === "document") {
    return { ...live, baselineDoc: repository.content, liveOnly: true };
  }
  // `not_found`: the repository holds no other text of it.
  if (repository.status === "error" && repository.code !== "not_found") return repository;
  const baselineDoc = JSON.parse(JSON.stringify(live.content)) as JsonValue;
  return { ...live, baselineDoc, liveOnly: false };
}

/** One connection's `content_studio` requests and their answers. */
export class ContentStudioRpc {
  #pending = new Map<
    number,
    { resolve: (r: ContentStudioResponse) => void; timer: ReturnType<typeof setTimeout> }
  >();
  readonly #off: () => void;

  constructor(private client: WsClient) {
    this.#off = client.on("invoke_result", (envelope) => {
      const pending = this.#pending.get(envelope.d.id);
      if (!pending || envelope.d.result.service !== "content_studio") return;
      this.#pending.delete(envelope.d.id);
      clearTimeout(pending.timer);
      pending.resolve(envelope.d.result.result);
    });
  }

  /** Send a `content_studio` request; offline or timeout resolves to an `error` response. */
  request(request: ContentStudioRequest): Promise<ContentStudioResponse> {
    return new Promise((resolve) => {
      const id = this.client.invoke({ service: "content_studio", request });
      if (id === null) {
        resolve({
          status: "error",
          code: "offline",
          message: "Not connected, or the document exceeds the wire limit.",
        });
        return;
      }
      const timer = setTimeout(() => {
        this.#pending.delete(id);
        resolve({
          status: "error",
          code: "timeout",
          message: "The server did not answer the Content Studio request.",
        });
      }, request.op === "assist" ? STUDIO_ASSIST_TIMEOUT_MS : STUDIO_TIMEOUT_MS);
      this.#pending.set(id, { resolve, timer });
    });
  }

  /** Stop listening; every pending request is answered as closed. */
  close(): void {
    this.#off();
    for (const [, pending] of this.#pending) {
      clearTimeout(pending.timer);
      pending.resolve({
        status: "error",
        code: "closed",
        message: "The Content Studio was closed.",
      });
    }
    this.#pending.clear();
  }
}
