// What a capture can do in the client: press and type as a player does, and open a window by the client's own call.
import type { Locator, Page } from "@playwright/test";

import type { RoomName } from "./parts";

export class Hand {
  constructor(
    readonly page: Page,
    /** Lets the answers, the lazy code and the timers come in. */
    readonly settle: () => Promise<void>,
  ) {}

  async click(target: Locator): Promise<void> {
    await target.click({ timeout: 20_000 });
    await this.settle();
  }

  press(name: string | RegExp, at = 0): Promise<void> {
    return this.click(this.page.getByRole("button", { name }).nth(at));
  }

  async keys(...keys: string[]): Promise<void> {
    for (const key of keys) await this.page.keyboard.press(key);
    await this.settle();
  }

  async type(label: string | RegExp, words: string): Promise<void> {
    await this.page.getByLabel(label).first().fill(words, { timeout: 20_000 });
    await this.settle();
  }

  /** One of the screens of the strip at the top, by its id. */
  async screen(id: string): Promise<void> {
    const open = await this.page.evaluate((to) => window.screens.app.switchScreen(to), id);
    if (!open) throw new Error(`the client has no screen ${id}`);
    await this.settle();
  }

  /** One of the windows over the scene, and a tab or a button in it. */
  async window(kind: string, ...press: (string | RegExp)[]): Promise<void> {
    await this.page.evaluate((to) => window.screens.app.tacsim.openModal(to as never), kind);
    await this.settle();
    for (const name of press) await this.press(name);
  }

  /** Brings a part of a window to its top. */
  async show(target: Locator): Promise<void> {
    await target.first().evaluate((node) => node.scrollIntoView({ block: "start" }), undefined, { timeout: 20_000 });
    await this.settle();
  }

  region(name: string | RegExp): Locator {
    return this.page.getByLabel(name);
  }

  heading(name: string | RegExp): Locator {
    return this.page.getByRole("heading", { name });
  }
}

export interface Capture {
  /** Its id in `docs/interface/screens.json`. */
  id: string;
  /** Where the player stands: the exchange at Ceres when it is left out. `null` is before the sign-in. */
  room?: RoomName | null;
  /** Runs in the page before the client is drawn, so it can use nothing but `window`. */
  before?: () => void;
  /** Goes from the first picture of the client to the one that is wanted. */
  go?: (hand: Hand) => Promise<void>;
  /** The state lasts only some seconds: no more time passes before the picture. */
  soon?: boolean;
}
