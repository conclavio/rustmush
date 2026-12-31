// A native modal dialog lies in the top layer of the browser, over every z-index, and all outside it takes neither a click nor
// Tab. So what has to be seen and pressed over every window stands inside the dialog that is open.

/** The open modal dialog that the player is in, or the last one. The game opens each of its dialogs with `showModal`. */
function topModal(): Element | null {
  return document.activeElement?.closest("dialog[open]") ?? [...document.querySelectorAll("dialog[open]")].at(-1) ?? null;
}

/** Puts `node` into the modal dialog that is open, for as long as one is, and back to its own place after that. A Svelte action. */
export function overModals(node: HTMLElement): { destroy: () => void } {
  const place = document.createComment("over the modals");
  node.before(place);
  const follow = (): void => {
    const modal = topModal();
    if (modal) {
      if (node.parentElement !== modal) modal.append(node);
    } else if (node.previousSibling !== place) {
      place.after(node);
    }
  };
  follow();
  const watch = new MutationObserver(follow);
  // A dialog can also leave the page without closing.
  watch.observe(document.body, { subtree: true, childList: true, attributeFilter: ["open"] });
  return {
    destroy: () => {
      watch.disconnect();
      place.remove();
      node.remove();
    },
  };
}
