/**
 * The help page that holds the rules of each trade tab. Rules text is written once, in `docs/help`
 * (Q-53-3), and the tab's Help button asks the server for its page. Unity's twin is
 * `TacSimEconomyPanels.HelpPageFor`.
 */
export const TRADE_HELP_PAGES = {
  book: "trade",
  history: "exchange",
  jobs: "exchange",
  industry: "works",
  sailing: "orders",
} as const;

export type TradeTab = keyof typeof TRADE_HELP_PAGES;

/** `help` sends a page as one line with headings in it, right after a line with its title. */
export const isHelpPage = (line: string): boolean => line.includes("\n## ");
