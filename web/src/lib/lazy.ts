// What `LazyPanel.svelte` needs when a part of the page could not be fetched (doc 53 unit CL.15).

/** Whether the server now serves another build than the one this page runs. False when it does not answer. */
export async function pageIsOutdated(): Promise<boolean> {
  const own = document.querySelector('script[type="module"][src]')?.getAttribute("src");
  if (!own) return false;
  try {
    const page = await fetch("/", { cache: "no-store" });
    return page.ok && !(await page.text()).includes(own);
  } catch {
    return false;
  }
}

/** Stylesheets that did not arrive. Their `sheet` does not tell, and the event does not bubble. */
const missing = new Set<HTMLLinkElement>();
globalThis.window?.addEventListener(
  "error",
  ({ target }) => {
    if (target instanceof HTMLLinkElement && target.rel === "stylesheet") missing.add(target);
  },
  true,
);

/** Vite asks for a stylesheet once in the life of a page, so a second try fetches the missing ones here. */
export async function fetchMissingStyles(): Promise<void> {
  const links = [...missing];
  missing.clear();
  await Promise.all(
    links.map(
      (old) =>
        new Promise<void>((resolve, reject) => {
          const link = old.cloneNode() as HTMLLinkElement;
          link.onload = () => resolve();
          link.onerror = () => reject(new Error(`could not fetch ${link.href}`));
          old.replaceWith(link);
        }),
    ),
  );
}
