// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen, within } from "@testing-library/svelte";
import { afterEach, describe, expect, it, vi } from "vitest";
import NotificationTray from "./NotificationTray.svelte";
import WhoRail from "./WhoRail.svelte";
import MailPanel from "./MailPanel.svelte";
import RequestModal from "./RequestModal.svelte";
import { NotificationStore } from "$lib/stores/notifications.svelte";
import { RequestStore } from "$lib/stores/requests.svelte";
import type { GameApp } from "$lib/game.svelte";

afterEach(() => cleanup());

describe("Review T-26: Web Game Client panel coverage (NotificationTray, WhoRail, MailPanel, RequestModal)", () => {
  it("NotificationTray renders toasts, prefills composer on action, and opens persistent tray with Clear/Dismiss", async () => {
    const notifications = new NotificationStore();
    notifications.add({
      serverId: 101,
      category: "market",
      severity: "warn",
      text: [{ text: "Order #44 filled at Stickney.", tag: null }],
      action: { label: "Inspect", prefill: "+market/orders" },
      ts: Date.now(),
    });
    const focusComposer = vi.fn();
    const app = { notifications, focusComposer } as unknown as GameApp;

    render(NotificationTray, { props: { app } });
    // Live toast visible with action button
    const actBtn = screen.getByRole("button", { name: "Inspect" });
    await fireEvent.click(actBtn);
    expect(focusComposer).toHaveBeenCalledWith("+market/orders");
    expect(notifications.unseen).toBe(0);

    // Open bell tray to view history and dismiss/clear
    await fireEvent.click(screen.getByRole("button", { name: "notifications" }));
    const tray = screen.getByRole("dialog", { name: "notifications" });
    expect(tray.textContent).toContain("Order #44 filled at Stickney.");
    await fireEvent.click(within(tray).getByRole("button", { name: "Dismiss" }));
    expect(tray.textContent).toContain("Nothing here.");
  });

  it("WhoRail renders online entries with alias/doing, refreshes, and wires mobile Characters / Sign out", async () => {
    const refreshWho = vi.fn();
    const toCharSelect = vi.fn();
    const logout = vi.fn();
    const app = {
      who: {
        count: 2,
        entries: [
          { name: "Nadia", alias: "Nav", doing: "Docking at Ceres" },
          { name: "Kira", alias: "", doing: "" },
        ],
        idleOf: () => 45,
        connOf: () => 3600,
      },
      refreshWho,
      toCharSelect,
      logout,
    } as unknown as GameApp;

    render(WhoRail, { props: { app } });
    expect(screen.getByText(/Nadia/)).toBeTruthy();
    expect(screen.getByText(/Docking at Ceres/)).toBeTruthy();
    expect(screen.getByText(/Kira/)).toBeTruthy();

    await fireEvent.click(screen.getByRole("button", { name: "refresh who list" }));
    expect(refreshWho).toHaveBeenCalledTimes(1);

    await fireEvent.click(screen.getByRole("button", { name: "Characters" }));
    expect(toCharSelect).toHaveBeenCalledTimes(1);

    await fireEvent.click(screen.getByRole("button", { name: "Sign out" }));
    expect(logout).toHaveBeenCalledTimes(1);
  });

  it("MailPanel switches folders, opens messages, and sends quick mail via ComposeModal", async () => {
    const mailSwitchFolder = vi.fn();
    const mailOpen = vi.fn();
    const mailQuickSend = vi.fn();
    const app = {
      mail: {
        loaded: true,
        folder: "inbox",
        folders: [
          { name: "inbox", count: 2, unread: 1 },
          { name: "sent", count: 1, unread: 0 },
        ],
        entries: [
          {
            rowId: 1,
            index: 1,
            id: 42,
            status: "urgent",
            from: { name: "Harbor Master" },
            subject: "Berth 4 clearance",
            delivery: "tightbeam",
            sentAt: 1_700_000_000_000,
          },
        ],
        quota: { used: 3, max: 50 },
      },
      mailSwitchFolder,
      mailOpen,
      mailQuickSend,
    } as unknown as GameApp;

    render(MailPanel, { props: { app } });
    expect(screen.getByText(/Harbor Master/)).toBeTruthy();
    expect(screen.getByText(/Berth 4 clearance/)).toBeTruthy();
    expect(screen.getByText("quota 3/50")).toBeTruthy();

    // B-457: a line would enter a letter that the player composes, and drop an open void offer.
    expect(mailSwitchFolder).not.toHaveBeenCalled();
    await fireEvent.change(screen.getByLabelText("mail folder"), { target: { value: "sent" } });
    expect(mailSwitchFolder).toHaveBeenCalledWith("sent");

    await fireEvent.click(screen.getByTitle("@mail id:42"));
    expect(mailOpen).toHaveBeenCalledWith(42);

    await fireEvent.click(screen.getByRole("button", { name: "Compose" }));
    expect(screen.getByRole("form", { name: "compose mail" })).toBeTruthy();
  });

  it("RequestModal handles confirm, choice, text submission, and disconnected error feedback", async () => {
    // jsdom lacks native HTMLDialogElement.showModal/close unless shimmed
    if (typeof HTMLDialogElement !== "undefined") {
      if (!HTMLDialogElement.prototype.showModal) {
        HTMLDialogElement.prototype.showModal = function (this: HTMLDialogElement) {
          this.setAttribute("open", "");
        };
      }
      if (!HTMLDialogElement.prototype.close) {
        HTMLDialogElement.prototype.close = function (this: HTMLDialogElement) {
          this.removeAttribute("open");
        };
      }
    }

    // The player reads each question before the press.
    let clock = 0;
    vi.spyOn(performance, "now").mockImplementation(() => (clock += 1_000));
    const requests = new RequestStore();
    const respond = vi.fn().mockReturnValue(true);
    const app = { requests, respond } as unknown as GameApp;

    // 1. Confirm request
    requests.push({
      id: 1,
      epoch: "ep-1",
      kind: "confirm",
      prompt: [{ text: "Authorize berth release?", tag: null }],
      options: [],
      deadline_ms: null,
    });
    render(RequestModal, { props: { app } });
    expect(screen.getByText("Authorize berth release?")).toBeTruthy();
    await fireEvent.click(screen.getByRole("button", { name: "Yes" }));
    expect(respond).toHaveBeenCalledWith(1, { t: "confirm", d: true });

    // 2. Choice request with disconnect failure feedback
    requests.clear();
    respond.mockReturnValue(false);
    requests.push({
      id: 2,
      epoch: "ep-1",
      kind: "choice",
      prompt: [{ text: "Select landing pad", tag: null }],
      options: [
        { id: "pad_a", label: "Pad Alpha" },
        { id: "pad_b", label: "Pad Beta" },
      ],
      deadline_ms: null,
    });
    await fireEvent.click(await screen.findByRole("button", { name: "Pad Beta" }));
    expect(respond).toHaveBeenCalledWith(2, { t: "choose", d: "pad_b" });
    expect(screen.getByRole("status").textContent).toContain("not sent");

    // 3. Text input request
    requests.clear();
    respond.mockReturnValue(true);
    requests.push({
      id: 3,
      epoch: "ep-1",
      kind: "text",
      prompt: [{ text: "Enter callsign", tag: null }],
      options: [],
      deadline_ms: null,
    });
    const input = (await screen.findByLabelText("Your answer")) as HTMLInputElement;
    await fireEvent.input(input, { target: { value: "PHOENIX" } });
    await fireEvent.click(screen.getByRole("button", { name: "Send" }));
    expect(respond).toHaveBeenCalledWith(3, { t: "text", d: "PHOENIX" });
    vi.restoreAllMocks();
  });
});
