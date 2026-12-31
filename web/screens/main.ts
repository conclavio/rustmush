// The page that `take.mjs` takes pictures of: the client's own windows on the recorded server. It is no part of the
// client. `captures.test.ts` holds that nothing of the production build reaches this folder.
import { flushSync, mount } from "svelte";

import "../src/app.css";
import { attachWebStudioHook } from "../src/lib/studioSnapshot";
import { PageServer } from "./pageServer";
import Screens from "./Screens.svelte";

declare global {
  interface Window {
    screens: PageServer;
    /** Starts the server, once the page's clock stands still. */
    begin: () => void;
    /** Draws the client. What a capture sets before that is there from the first frame. */
    draw: () => void;
  }
}

window.begin = () => {
  window.screens = new PageServer();
  attachWebStudioHook(window.screens.app);
};
window.draw = () => {
  mount(Screens, { target: document.getElementById("app")!, props: { app: window.screens.app } });
  flushSync();
};
