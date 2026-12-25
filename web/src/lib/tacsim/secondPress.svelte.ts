import { actOf } from "./acts";

/** How long a first press waits for the second one. */
export const SECOND_PRESS_MS = 8_000;

/** The part of the app a second press reads: who is playing, and which dialog is open. */
interface SecondPressScope {
  session?: { character?: { id?: unknown } | null } | null;
  tacsim?: { activeModal?: unknown } | null;
}

/**
 * The second press for an act that spends or ends something (Q-53-7).
 *
 * It holds the exact lines the first press would have sent and what they name, so the second press
 * can only send what the player was shown. When the form changes, the lines differ and the button
 * reads as at rest again. Every desk uses this: none keeps an armed flag of its own
 * (`secondPress.svelte.test.ts` scans for one).
 */
export class SecondPress {
  #waiting = $state.raw<{ sends: string; names: string } | null>(null);
  #timer: ReturnType<typeof setTimeout> | null = null;

  /** What waits for its second press, to show beside the buttons. */
  get waiting(): { readonly sends: string; readonly names: string } | null {
    return this.#waiting;
  }

  /** Whether the next press of this act sends it. Give the same `names` as `press`. */
  armed(command: string | readonly string[] | null | undefined, names = ""): boolean {
    const waiting = this.#waiting;
    return waiting !== null && waiting.sends === linesOf(command) && waiting.names === names;
  }

  /**
   * `true` when this press is the second one for exactly this act: send it now. Otherwise the act
   * waits, and whatever waited before it is dropped.
   */
  press(command: string | readonly string[] | null | undefined, names = ""): boolean {
    const second = this.armed(command, names);
    this.disarm();
    const sends = linesOf(command);
    if (second) letGo(sends.split("\n"));
    if (second || !sends) return second;
    this.#waiting = { sends, names };
    this.#timer = setTimeout(() => this.disarm(), SECOND_PRESS_MS);
    return false;
  }

  disarm(): void {
    if (this.#timer !== null) clearTimeout(this.#timer);
    this.#timer = null;
    this.#waiting = null;
  }
}

/** The lines that a second press sends now. */
let going: string[] = [];

/** Lets `lines` out, once each, before anything else can be pressed. */
export function letGo(lines: readonly string[]): void {
  going = lines.map((line) => line.trim());
  const these = going;
  queueMicrotask(() => {
    if (going === these) going = [];
  });
}

/** Whether `line` may go out from a button: it spends and ends nothing, or this is its second press. */
export function mayGo(line: string): boolean {
  if (actOf(line) === null) return true;
  const at = going.indexOf(line.trim());
  if (at >= 0) going.splice(at, 1);
  return at >= 0;
}

function linesOf(command: string | readonly string[] | null | undefined): string {
  return (typeof command === "string" ? [command] : (command ?? []))
    .map((line) => line.trim())
    .filter((line) => line.length > 0)
    .join("\n");
}

/**
 * A desk's second press. Call it while the component starts: closing the desk, opening another
 * dialog and playing another character each drop what waits.
 */
export function secondPress(app: () => SecondPressScope): SecondPress {
  const press = new SecondPress();
  $effect(() => {
    void app().session?.character?.id;
    void app().tacsim?.activeModal;
    return () => press.disarm();
  });
  return press;
}
