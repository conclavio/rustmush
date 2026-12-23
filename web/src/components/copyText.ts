// One way to copy text (B-319): a button says "Copied" only when this answers true.
import { mount, unmount } from "svelte";

import CopyByHand from "./CopyByHand.svelte";

/**
 * Copies `text`, and answers whether it reached the clipboard. A page on plain HTTP has no clipboard, and
 * a browser can refuse one: then the text is shown, selected, for the person to copy by hand.
 */
export async function copyText(text: string): Promise<boolean> {
  try {
    await navigator.clipboard.writeText(text);
    return true;
  } catch {
    const shown = mount(CopyByHand, {
      target: document.body,
      props: { text, onclose: () => void unmount(shown) },
    });
    return false;
  }
}
