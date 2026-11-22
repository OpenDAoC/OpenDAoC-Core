import { runLiveSpecSwap, type LiveSpecSwapMessage } from "./liveSpecSwap";
import {
  HubConnection,
  HubConnectionBuilder,
  HubConnectionState,
  LogLevel,
} from "@microsoft/signalr";
import { MessagePackHubProtocol } from "@microsoft/signalr-protocol-msgpack";
import { invoke } from "../runtime";
import { CONFIG, getLauncherHubUrl } from "../config";
import { isCompanionWindow, isLauncherCefMode, isTauri } from "../http/http";
import { getBTToken } from "../auth/token";
import {
  handleServerMessage as routeServerMessage,
  REALTIME_RECONNECTED_TYPE,
} from "./serverMessageRouter";
import { waitForBtuiMenuOnLoginEnabled } from "./btuiMenuOnLogin";
import { readAutoOpenWindows } from "../btui/autoOpenWindows";
import {
  fetchSharedPlayerInfo,
  refreshPlayerInfoForSurfaces,
} from "./playerInfoSource";
// Loaded on demand: it brings the shared store, which has no business being on
// the launcher's startup path.
const inventorySource = () => import("./inventorySource");
import { MessageType } from "../websockets/MessageType";
import { MapMarker } from "../models/Quest";
import {
  hideAllCefWindows,
  openWindow,
  showCefWindows,
} from "../websockets/handlers/OpenWindowHandler";
import {
  hasEnabledFloatingUiAppearance,
  isFloatingUiEventEnabled,
  readFloatingUiAppearanceSettings,
  readFloatingUiEnabled,
} from "../btui/floating-ui/settings";
import {
  type CefRealtimeCommandName,
  relayCefRealtimeCommand,
  shouldProxyCefRealtime,
} from "./cefRealtimeBridge";

type FloatingUiEventData = {
  type?: number | string;
  amount?: number;
  crit?: boolean;
  source?: number;
  goalType?: number | string;
  current?: number;
  target?: number;
  stepText?: string;
  stepDisplayText?: string;
};

// The launcher renderer owns global window actions. Companion windows still
// keep a SignalR connection for their feed state, but letting each surface
// execute OpenWindowRequested would make every open command fan out into one
// native open request per companion window.
function handleServerMessage(message: any): void {
  routeServerMessage(
    message,
    isCompanionWindow
      ? { relayToCefWindows: false, executeGlobalActions: false }
      : undefined,
  );
}

function parseFloatingUiNumber(value: unknown): number | undefined {
  if (typeof value === "number" && Number.isFinite(value)) {
    return value;
  }

  if (typeof value === "string") {
    const parsed = Number(value);
    if (Number.isFinite(parsed)) {
      return parsed;
    }
  }

  return undefined;
}

// Inventory pushes carry the revision they produce and the one they must be
// applied on top of. Both casings appear on the wire, and older server builds
// send neither, so absent fields stay absent rather than becoming zeroes.
function readRevisions(message: Record<string, unknown>): {
  Revision?: number;
  PrevRevision?: number;
} {
  const asNumber = (value: unknown): number | undefined =>
    typeof value === "number" && Number.isFinite(value) ? value : undefined;

  const revision = asNumber(message?.Revision ?? message?.revision);
  const prevRevision = asNumber(message?.PrevRevision ?? message?.prevRevision);

  return {
    ...(revision != null ? { Revision: revision } : {}),
    ...(prevRevision != null ? { PrevRevision: prevRevision } : {}),
  };
}

export class SignalRService {
  private pendingSpecSwaps = new Map<string, LiveSpecSwapMessage>();
  private runningSpecSwaps = new Set<string>();

  private async applyLiveSpecSwap(message: LiveSpecSwapMessage): Promise<void> {
    if (this.runningSpecSwaps.has(message.SwapId)) return;
    for (const [id, pending] of this.pendingSpecSwaps) {
      if (
        pending.CharacterName === message.CharacterName &&
        id !== message.SwapId
      )
        this.pendingSpecSwaps.delete(id);
    }
    this.pendingSpecSwaps.set(message.SwapId, message);
    this.runningSpecSwaps.add(message.SwapId);
    try {
      await runLiveSpecSwap(
        (phase) =>
          invoke("handle_live_spec_swap", {
            phase,
            characterName: message.CharacterName,
            swapId: message.SwapId,
            previousSpecSwapId: message.PreviousSpecSwapId,
            newSpecSwapId: message.NewSpecSwapId,
            spellRenames: message.SpellRenames ?? undefined,
          }),
        async (phase) => {
          if (!this.connection) throw new Error("Launcher is disconnected.");
          return this.connection.invoke(
            "AcknowledgeLiveSpecSwap",
            message.SwapId,
            phase,
          );
        },
      );
      this.pendingSpecSwaps.delete(message.SwapId);
    } catch (error) {
      console.error(
        "[SignalR] Live spec swap pending; reconnect or repeat /spec swap to retry",
        error,
      );
    } finally {
      this.runningSpecSwaps.delete(message.SwapId);
    }
  }

  private connection: HubConnection | null = null;
  private connectPromise: Promise<void> | null = null;
  private openWindows = new Set<string>();
  /** How many windows currently want each feed; see `setWindowOpen`. */
  private openWindowHolders = new Map<string, number>();
  private windowStateSendChains = new Map<string, Promise<void>>();
  private token: string | undefined;
  private connectAttempt = 0;
  private reconnectTimer: ReturnType<typeof setTimeout> | null = null;
  private intentionalDisconnect = false;
  private refreshQueueOnNextConnect = false;
  private readonly reconnectDelayMs = 15000;
  private floatingUiOpenRequested = false;
  private btMenuAutoOpenedForSession = false;
  private windowsAutoOpenedForSession = false;
  /**
   * Whether the next trip into the world is a login rather than a zone change.
   *
   * The client reports 3 then 4 for both, so those two states alone cannot tell
   * a character entering the world from one crossing a loading screen. Only
   * character select (2) separates them: it is passed on the way in and never
   * while playing. Auto-open is armed there and consumed on arrival, so a zone
   * change finds nothing armed and leaves the player's windows as they were.
   */
  private autoOpenArmed = false;
  /** Manifest keys that were up when BTUI was swept away for character select,
   *  bottom of the stack first. See `restoreWindowsForInGameState`. */
  private windowsToRestoreOnNextWorld: string[] = [];
  /** Companion labels that were visible when the desktop surfaces were swept.
   *  Electron owns these separately from the CEF manifest. */
  private companionWindowsToRestoreOnNextWorld: string[] = [];
  /** Last server client state seen by this connection. PlayerInfo can retain a
   *  zone while character select is on screen, so it must not override a
   *  known non-world state in `checkAlreadyInGame`. */
  private lastClientState: number | undefined;
  /**
   * Server OpenWindow messages can arrive during character select or the
   * loading screen. Companion windows belong to the character in the world,
   * so hold those requests until the stable state-4 transition opens the
   * desktop surfaces.
   */
  private pendingCompanionOpenWindows: any[] = [];
  private inWorldSurfaceReady = false;
  private floatingUiBatch: FloatingUiEventData[] = [];
  private floatingUiFlushQueued = false;
  /** The first native open also creates the window when a launch raced it.
   *  Later combat batches use the global runtime event instead of reopening
   *  the Electron window for every hit. */
  private floatingUiInitialWindowPromise: Promise<void> | null = null;

  async connect(token?: string): Promise<void> {
    if (shouldProxyCefRealtime) {
      console.info(
        "[SignalR] connection owned by the CEF realtime controller; skipping local connect",
      );
      return;
    }

    this.intentionalDisconnect = false;
    this.clearReconnectTimer();

    if (token) {
      this.token = token;
    } else {
      this.token = (await getBTToken()) ?? this.token;
    }

    const existingState = this.connection?.state ?? "none";
    const attempt = ++this.connectAttempt;
    console.info("[SignalR] connect requested", {
      attempt,
      existingState,
      hasToken: Boolean(this.token),
      hasConnectPromise: Boolean(this.connectPromise),
      openWindows: [...this.openWindows],
    });

    if (
      this.connection &&
      (this.connection.state === HubConnectionState.Connected ||
        this.connection.state === HubConnectionState.Connecting ||
        this.connection.state === HubConnectionState.Reconnecting)
    ) {
      if (this.connectPromise) {
        await this.connectPromise;
      }
      console.info("[SignalR] connect skipped; existing connection is active", {
        attempt,
        state: this.connection.state,
      });
      return;
    }

    if (!this.connection) {
      this.connection = this.createConnection();
    }

    const connection = this.connection;
    const connectPromise: Promise<void> = connection
      .start()
      .then(() => {
        console.info("[SignalR] connected", {
          attempt,
          connectionId: this.connection?.connectionId,
          state: this.connection?.state,
        });
      })
      .catch((error) => {
        console.error("[SignalR] connect failed", {
          attempt,
          error,
        });
        // A disconnect/connect that ran while this start was pending owns the
        // service now; dropping its connection here would orphan it.
        if (this.connection !== connection) throw error;
        this.connection = null;
        this.scheduleReconnect("connect failed");
        throw error;
      })
      .finally(() => {
        if (this.connectPromise === connectPromise) this.connectPromise = null;
      });
    this.connectPromise = connectPromise;

    await connectPromise;
    if (this.refreshQueueOnNextConnect) {
      this.refreshQueueOnNextConnect = false;
      this.broadcastRealtimeReconnected("connect after drop");
      await this.refreshQueueStateAfterReconnect();
    }
    await this.resendOpenWindowStates();
    if (!isCompanionWindow) void this.checkAlreadyInGame();
  }

  async disconnect(): Promise<void> {
    const connection = this.connection;
    this.intentionalDisconnect = true;
    this.clearReconnectTimer();
    console.info("[SignalR] disconnect requested", {
      state: connection?.state ?? "none",
      connectionId: connection?.connectionId,
      openWindows: [...this.openWindows],
    });
    this.connectPromise = null;
    this.connection = null;
    this.token = undefined;
    this.refreshQueueOnNextConnect = false;
    this.cancelInWorldSurfaceTransition();
    this.resetFloatingUiTransport();
    this.lastClientState = undefined;
    this.inWorld = false;
    this.pendingCompanionOpenWindows = [];
    this.inWorldSurfaceReady = false;
    this.companionWindowsToRestoreOnNextWorld = [];

    if (connection && connection.state !== HubConnectionState.Disconnected) {
      await connection.stop();
    }
  }

  /**
   * Remember companion surfaces that were retired because the game process
   * ended. The native windows are deliberately recreated only after the next
   * authoritative in-world transition, so this list must survive empty or
   * repeated character-select sweeps in between.
   */
  rememberCompanionWindowsForNextWorld(labels: readonly string[]): void {
    const known = new Set(this.companionWindowsToRestoreOnNextWorld);
    for (const label of labels) {
      if (typeof label !== "string") continue;
      const normalized = label.trim().toLowerCase();
      if (normalized) known.add(normalized);
    }
    this.companionWindowsToRestoreOnNextWorld = [...known];
  }

  /**
   * Reset the renderer-side session when Electron detects a game-process exit
   * that did not produce a final ClientStateUpdated message. This keeps late
   * combat/open-window messages from reviving the old session.
   */
  async handleCompanionGameSessionEnded(
    labels: readonly string[],
  ): Promise<void> {
    this.rememberCompanionWindowsForNextWorld(labels);
    this.inWorld = false;
    this.cancelInWorldSurfaceTransition();
    this.pendingCompanionOpenWindows = [];
    this.inWorldSurfaceReady = false;
    this.autoOpenArmed = true;
    this.btMenuAutoOpenedForSession = false;
    this.windowsAutoOpenedForSession = false;
    await this.releaseCompanionFloatingUiWindow();
  }

  isConnected(): boolean {
    return this.connection?.state === HubConnectionState.Connected;
  }

  async submitDialogResponse(response: unknown): Promise<void> {
    if (shouldProxyCefRealtime) {
      await relayCefRealtimeCommand("SubmitDialogResponse", response);
      return;
    }
    await this.connect();
    await this.connection?.send(
      "SubmitDialogResponse",
      JSON.stringify(response),
    );
  }

  async sendChatMessage(message: {
    channel: string;
    message: string;
  }): Promise<void> {
    if (shouldProxyCefRealtime) {
      await relayCefRealtimeCommand("SendChatMessage", message);
      return;
    }
    await this.connect();
    await this.connection?.send("SendChatMessage", {
      Channel: message.channel,
      Message: message.message,
    });
  }

  async sendCommandCenterCommand(command: string): Promise<void> {
    if (shouldProxyCefRealtime) {
      await relayCefRealtimeCommand("SendCommandCenterCommand", command);
      return;
    }
    await this.connect();
    await this.connection?.send("SendCommandCenterCommand", {
      Command: command,
    });
  }

  async sendMapPing(message: {
    zoneId: number;
    x: number;
    y: number;
    z?: number;
  }): Promise<void> {
    if (shouldProxyCefRealtime) {
      await relayCefRealtimeCommand("SendMapPing", message);
      return;
    }
    await this.connect();
    await this.connection?.send("SendMapPing", {
      ZoneId: message.zoneId,
      X: Math.round(message.x),
      Y: Math.round(message.y),
      Z: Math.round(message.z ?? 0),
    });
  }

  async setWindowOpen(windowName: string, isOpen: boolean): Promise<void> {
    // Companion surfaces share the launcher's realtime session. Opening a
    // second Electron window must not create a second hub connection whose
    // SetWindowOpen state can replace the launcher's Floating UI subscription.
    // The native host forwards this small state change to the launcher service.
    if (isCompanionWindow) {
      await invoke("set_companion_window_open", {
        windowName,
        isOpen,
      });
      return;
    }

    if (shouldProxyCefRealtime) {
      await relayCefRealtimeCommand("SetWindowOpen", {
        windowName,
        isOpen,
      });
      return;
    }
    console.info("[SignalR] setWindowOpen requested", {
      windowName,
      isOpen,
      state: this.connection?.state ?? "none",
      connectionId: this.connection?.connectionId,
    });

    // Counted rather than a plain flag: several windows can want the same feed
    // - the compass and BTMap both ask for map objects - and closing one of
    // them must not tell the server the other one has gone away too.
    const holders = this.openWindowHolders.get(windowName) ?? 0;
    const nextHolders = isOpen ? holders + 1 : Math.max(0, holders - 1);
    if (nextHolders === 0) {
      this.openWindowHolders.delete(windowName);
      this.openWindows.delete(windowName);
    } else {
      this.openWindowHolders.set(windowName, nextHolders);
      this.openWindows.add(windowName);
    }

    const previousSend = this.windowStateSendChains.get(windowName);
    const currentSend = (previousSend ?? Promise.resolve())
      .catch(() => undefined)
      .then(async () => {
        // Mount/unmount/remount can queue contradictory states while the hub is
        // still connecting. Send the latest desired state, in order, so a stale
        // cleanup cannot leave the server believing the map window is closed.
        const desiredIsOpen = this.openWindows.has(windowName);
        if (
          !desiredIsOpen &&
          this.connection?.state !== HubConnectionState.Connected
        ) {
          return;
        }

        await this.connect();
        await this.connection?.send("SetWindowOpen", {
          WindowName: windowName,
          IsOpen: desiredIsOpen,
        });
        console.info("[SignalR] setWindowOpen sent", {
          windowName,
          isOpen: desiredIsOpen,
          connectionId: this.connection?.connectionId,
        });
      });

    this.windowStateSendChains.set(windowName, currentSend);
    try {
      await currentSend;
    } finally {
      if (this.windowStateSendChains.get(windowName) === currentSend) {
        this.windowStateSendChains.delete(windowName);
      }
    }
  }

  async notifyMiniMenuToggleHidden(): Promise<void> {
    if (shouldProxyCefRealtime) {
      await relayCefRealtimeCommand("NotifyMiniMenuToggleHidden");
      return;
    }
    await this.connect();
    await this.connection?.send("NotifyMiniMenuToggleHidden");
  }

  async executeRelayedCommand(
    command: CefRealtimeCommandName,
    payload: unknown,
  ): Promise<void> {
    switch (command) {
      case "SubmitDialogResponse":
        await this.submitDialogResponse(payload);
        return;
      case "SendChatMessage":
        await this.sendChatMessage(
          payload as { channel: string; message: string },
        );
        return;
      case "SendCommandCenterCommand":
        await this.sendCommandCenterCommand(String(payload ?? ""));
        return;
      case "SendMapPing":
        await this.sendMapPing(
          payload as { zoneId: number; x: number; y: number; z?: number },
        );
        return;
      case "SetWindowOpen": {
        const request = payload as { windowName: string; isOpen: boolean };
        await this.setWindowOpen(request.windowName, request.isOpen);
        return;
      }
      case "NotifyMiniMenuToggleHidden":
        await this.notifyMiniMenuToggleHidden();
        return;
      case "RefreshPlayerInfo":
        // The answer goes back to every surface as a PlayerInfo message, so
        // one window asking refreshes them all.
        await refreshPlayerInfoForSurfaces();
        return;
      case "RefreshInventory": {
        // Same shape: the launcher reads once and the shared copy reaches
        // every surface as a store update.
        const request = payload as { maxAgeMs?: number } | undefined;
        const source = await inventorySource();
        await source.refreshSharedInventory("surface-request", {
          maxAgeMs: request?.maxAgeMs,
        });
      }
    }
  }

  private async resendOpenWindowStates(): Promise<void> {
    if (
      this.openWindows.size === 0 ||
      this.connection?.state !== HubConnectionState.Connected
    ) {
      return;
    }

    await Promise.all(
      [...this.openWindows].map((windowName) =>
        this.connection
          ?.send("SetWindowOpen", {
            WindowName: windowName,
            IsOpen: true,
          })
          .then(() => {
            console.info("[SignalR] resent open window state", {
              windowName,
              connectionId: this.connection?.connectionId,
            });
          }),
      ),
    );
  }

  /**
   * Window transitions run one after another, never overlapping.
   *
   * Showing and hiding a CEF surface each cost a round trip out to the host,
   * and leaving the world hides every window while entering it opens several.
   * Left to race, a hide issued on the way out lands after the next entry's
   * opens and puts back down what was just raised — which reads as a window
   * that flickers on and vanishes, or one that never appears until the player
   * happens to zone again. Queuing makes the last transition the one that
   * decides what is on screen.
   */
  private windowTransition: Promise<void> = Promise.resolve();

  /**
   * Whether a character is in the world, as last told by the server.
   *
   * The queue decides what order transitions run in; this decides whether one
   * still applies by the time its turn comes. A show queued while entering the
   * world is wrong if the player has left again before it runs, and the state
   * is read at execution rather than captured when the work was queued so the
   * answer is the current one.
   */
  private inWorld = false;

  private queueWindowTransition(work: () => Promise<void>): void {
    this.windowTransition = this.windowTransition
      .catch(() => undefined)
      .then(work)
      .catch((error) =>
        console.warn("[SignalR] window transition failed", error),
      );
  }

  private cancelInWorldSurfaceTransition(): void {
    // State 4 is the authoritative spawn event. The queued transition checks
    // the latest state before doing any work, so there is no stability timer
    // to cancel and no artificial delay before Patch Notes or auto-open UI.
  }

  private shouldDeferCompanionOpenWindow(message: any): boolean {
    return (
      isTauri &&
      !isCompanionWindow &&
      !isLauncherCefMode &&
      message?.Type === MessageType.OpenWindow &&
      !this.inWorldSurfaceReady
    );
  }

  private routeIncomingServerMessage(message: any): void {
    if (this.shouldDeferCompanionOpenWindow(message)) {
      this.pendingCompanionOpenWindows.push(message);
      console.info(
        "[SignalR] deferring companion BTUI window until the world is ready",
        { windowName: message.Data?.WindowName },
      );
      return;
    }
    handleServerMessage(message);
  }

  /** Route launcher-host messages through the same companion-world gate as
   * SignalR messages. The legacy host keybind uses this entry point. */
  handleIncomingServerMessage(message: any): void {
    this.routeIncomingServerMessage(message);
  }

  private flushPendingCompanionOpenWindows(): void {
    if (
      !this.inWorldSurfaceReady ||
      this.pendingCompanionOpenWindows.length === 0
    )
      return;

    const pending = this.pendingCompanionOpenWindows;
    this.pendingCompanionOpenWindows = [];
    console.info("[SignalR] releasing deferred companion BTUI windows", {
      count: pending.length,
    });
    for (const message of pending) handleServerMessage(message);
  }

  private scheduleInWorldSurfaceTransition(): void {
    this.cancelInWorldSurfaceTransition();
    this.queueWindowTransition(async () => {
      if (!this.inWorld || this.lastClientState !== 4) return;
      // Restoration may already include the persistent Floating UI. Avoid a
      // second native show request for the same state transition.
      const restoresFloatingUi =
        this.windowsToRestoreOnNextWorld.includes("floatingui");
      await this.autoOpenForInGameState();
      if (!this.inWorld || this.lastClientState !== 4) return;

      if (
        isLauncherCefMode &&
        !restoresFloatingUi &&
        readFloatingUiEnabled() &&
        hasEnabledFloatingUiAppearance(readFloatingUiAppearanceSettings())
      ) {
        await openWindow({ WindowName: "FloatingUI" }, undefined, {
          forceShow: true,
        }).catch((error) =>
          console.warn(
            "[FloatingUI] failed to create persistent CEF surface",
            error,
          ),
        );
      } else if (!isLauncherCefMode) {
        this.ensureCompanionFloatingUiWindow();
      }
    });
  }

  private resetFloatingUiTransport(): void {
    this.floatingUiOpenRequested = false;
    this.floatingUiInitialWindowPromise = null;
    this.floatingUiBatch = [];
    this.floatingUiFlushQueued = false;
  }

  /**
   * Release the launcher's server-side Floating UI holder when leaving the
   * world. Resetting only the local batch state leaves the hub subscribed and
   * allows a late combat event to recreate the companion surface during
   * character select.
   */
  private async releaseCompanionFloatingUiWindow(): Promise<void> {
    if (!isTauri || isCompanionWindow || isLauncherCefMode) return;

    const wasRegistered = this.openWindows.has("FloatingUI");
    this.resetFloatingUiTransport();
    if (wasRegistered) await this.setWindowOpen("FloatingUI", false);
  }

  /**
   * Create the companion combat-text surface before the first hit. Opening it
   * lazily from pushFloatingUiEvent made the first message wait for the hub
   * round trip and Electron page creation.
   */
  private ensureCompanionFloatingUiWindow(): void {
    if (
      !isTauri ||
      isCompanionWindow ||
      isLauncherCefMode ||
      !this.inWorld ||
      !this.inWorldSurfaceReady ||
      !readFloatingUiEnabled() ||
      !hasEnabledFloatingUiAppearance(readFloatingUiAppearanceSettings()) ||
      this.floatingUiOpenRequested
    ) {
      return;
    }

    this.floatingUiOpenRequested = true;
    if (!this.openWindows.has("FloatingUI")) {
      void this.setWindowOpen("FloatingUI", true).catch((error) =>
        console.warn(
          "[FloatingUI] failed to register companion surface",
          error,
        ),
      );
    }

    this.floatingUiInitialWindowPromise = openWindow(
      { WindowName: "FloatingUI" },
      undefined,
      { forceShow: true },
    ).catch((error) => {
      this.floatingUiOpenRequested = false;
      this.floatingUiInitialWindowPromise = null;
      throw error;
    });
    void this.floatingUiInitialWindowPromise.catch(() => undefined);
  }

  /**
   * Enable Floating UI from launcher settings while a companion session is
   * already in the world. The normal client-state path calls the private
   * helper directly; this entry point preserves the same game/world guards
   * for a setting changed after login.
   */
  async ensureFloatingUiForCurrentGame(): Promise<void> {
    if (!isTauri || isCompanionWindow || isLauncherCefMode || !this.inWorld) {
      return;
    }

    if (!(await invoke<boolean>("is_game_running"))) return;
    this.ensureCompanionFloatingUiWindow();
  }

  async disableFloatingUi(): Promise<void> {
    if (!isTauri || isCompanionWindow || isLauncherCefMode) return;

    // The native surface stays alive so it can be re-enabled without another
    // renderer startup, but its transport state must be reset. Otherwise a
    // later enable sees the old open-request flag and never registers the feed
    // again.
    await this.releaseCompanionFloatingUiWindow();
  }

  /** Opens BTMenu and the AUTO_OPEN_WINDOWS entries for this session, once.
   *  Called both from the ClientStateUpdated(4) push and, for a client that
   *  connects while already in-game, from checkAlreadyInGame. */
  private async autoOpenForInGameState(): Promise<void> {
    // The player may have left again while this waited its turn behind a hide.
    if (!this.inWorld) return;

    await this.restoreWindowsForInGameState();

    if (!this.inWorld) return;
    this.inWorldSurfaceReady = true;
    this.flushPendingCompanionOpenWindows();

    // A zone change replays the same states as a login. Restoring what the
    // player had up still applies — the sweep took it down either way — but
    // pushing the auto-open set back on screen every loading screen does not.
    if (!this.autoOpenArmed) {
      console.info(
        "[SignalR] entered world without passing character select; skipping auto-open",
      );
      return;
    }

    if (!this.btMenuAutoOpenedForSession) {
      this.btMenuAutoOpenedForSession = true;
      try {
        if (await waitForBtuiMenuOnLoginEnabled()) {
          await openWindow({ WindowName: "BTMenu" }, undefined, {
            forceShow: true,
          });
        }
      } catch (error) {
        this.btMenuAutoOpenedForSession = false;
        console.warn("[SignalR] failed to auto-open BTMenu", error);
      }
    }

    if (!this.windowsAutoOpenedForSession) {
      this.windowsAutoOpenedForSession = true;
      try {
        const failedWindows: Array<{
          windowName: string;
          error: unknown;
        }> = [];

        // Keep trying the rest of the configured set when one request fails.
        // Buffs and debuffs are later in this list than the usual Map entry, so
        // aborting the loop here made an unrelated window failure look like
        // both effect-window settings had been ignored.
        for (const entry of await readAutoOpenWindows()) {
          try {
            await openWindow({ WindowName: entry.windowName }, undefined, {
              forceShow: true,
            });
          } catch (error) {
            failedWindows.push({ windowName: entry.windowName, error });
            console.warn("[SignalR] failed to auto-open window", {
              windowName: entry.windowName,
              error,
            });
          }
        }

        // Leave the pass armed when any request failed so a reconnect can try
        // the failed windows again instead of treating a partial pass as done.
        if (failedWindows.length > 0) {
          this.windowsAutoOpenedForSession = false;
          throw new Error(
            `Failed to auto-open ${failedWindows.length} configured BTUI window(s)`,
          );
        }
      } catch (error) {
        this.windowsAutoOpenedForSession = false;
        console.warn("[SignalR] failed to auto-open windows", error);
      }
    }

    // Held on failure so the retry a reconnect brings still has its chance.
    if (this.btMenuAutoOpenedForSession && this.windowsAutoOpenedForSession) {
      this.autoOpenArmed = false;
    }
  }

  /**
   * Sweep BTUI away for character select, remembering what was up.
   *
   * Leaving the world is not one state change, and neither is coming back: the
   * select screen and the loading state on the way in each run this again, and
   * every run after the first finds nothing up and reports nothing. Only a
   * sweep that actually put something away replaces what is pending, so the
   * stack recorded on the way out survives to the restore on the way in.
   */
  private async sweepWindowsForCharacterSelect(): Promise<void> {
    const hidden = await hideAllCefWindows();
    let hiddenCompanion: string[] = [];
    if (isTauri && !isLauncherCefMode) {
      try {
        hiddenCompanion = await invoke<string[]>("hide_companion_windows");
      } catch (error) {
        console.warn("[SignalR] failed to hide companion BTUI windows", error);
      }
    }
    console.info("[SignalR] hid BTUI windows", {
      hidden,
      hiddenCompanion,
      pendingRestore: this.windowsToRestoreOnNextWorld,
    });
    if (hidden.length > 0) this.windowsToRestoreOnNextWorld = hidden;
    if (hiddenCompanion.length > 0)
      this.rememberCompanionWindowsForNextWorld(hiddenCompanion);
  }

  /**
   * Put back the windows the player had up before character select.
   *
   * Runs before the auto-open pass so those windows finish on top, and a
   * window in both lists simply gets raised twice. The list is consumed here:
   * a later trip into the world without an intervening character select — a
   * reconnect, say — has nothing of its own to restore and must not resurrect
   * a stack the player has moved on from.
   */
  private async restoreWindowsForInGameState(): Promise<void> {
    const restore = this.windowsToRestoreOnNextWorld;
    this.windowsToRestoreOnNextWorld = [];
    const companionRestore = this.companionWindowsToRestoreOnNextWorld;
    this.companionWindowsToRestoreOnNextWorld = [];
    console.info("[SignalR] restoring BTUI windows", {
      windows: restore,
      companionWindows: companionRestore,
    });
    if (restore.length === 0 && companionRestore.length === 0) return;

    if (restore.length > 0) {
      try {
        await showCefWindows(restore);
      } catch (error) {
        console.warn("[SignalR] failed to restore BTUI windows", error);
      }
    }

    if (companionRestore.length > 0 && isTauri && !isLauncherCefMode) {
      try {
        await invoke("show_companion_windows", { labels: companionRestore });
      } catch (error) {
        console.warn(
          "[SignalR] failed to restore companion BTUI windows",
          error,
        );
      }
    }
  }

  /**
   * The auto-open flow above relies on the server pushing ClientStateUpdated
   * when a character enters the world. That push only happens on the actual
   * transition, so a launcher that connects while the character is already
   * in-game (relaunched, refreshed, or reconnected after being closed) never
   * receives it. Ask the server directly once a connection is established so
   * that case still triggers the same auto-open behavior.
   */
  private async checkAlreadyInGame(): Promise<void> {
    if (this.btMenuAutoOpenedForSession && this.windowsAutoOpenedForSession) {
      return;
    }

    try {
      // A running DAoC process and cached PlayerInfo are not enough to prove
      // that the selected character has reached the world. PlayerInfo remains
      // valid on the character-select screen, which used to make this connect
      // check open BTUI during login and steal focus from DAoC. Companion mode
      // must wait for the authoritative ClientStateUpdated(4) transition.
      if (isTauri && !isLauncherCefMode) {
        console.info(
          "[SignalR] companion mode waits for ClientStateUpdated(4) before auto-open",
        );
        return;
      }

      // The remaining path is used by the CEF/browser backend, where a
      // connection can be established after the client has already entered the
      // world and no ClientStateUpdated event is replayed.
      if (this.lastClientState !== undefined && this.lastClientState !== 4) {
        console.info(
          "[SignalR] client state is not in-world on connect; skipping auto-open",
          { clientState: this.lastClientState },
        );
        return;
      }

      const info = await fetchSharedPlayerInfo();
      // `isValid` only says the server knows this character, which it still
      // does while the player sits on the character select screen — and the
      // server pushes ClientStateUpdated on transitions only, so nothing ever
      // arrives afterwards to take back windows opened on that basis. A zone
      // is the part that means in the world.
      if (!info?.isValid || (info.zoneId ?? -1) < 0) {
        console.info("[SignalR] not in world on connect; skipping auto-open", {
          isValid: info?.isValid,
          zoneId: info?.zoneId,
        });
        // Connecting outside the world means the character has yet to enter it,
        // and the character-select push that would normally arm auto-open may
        // already have gone by. Treat the connect itself as that moment.
        this.autoOpenArmed = true;
        return;
      }

      console.info(
        "[SignalR] character already in game on connect; running auto-open",
      );
      this.inWorld = true;
      this.ensureCompanionFloatingUiWindow();
      // The launcher was started or reconnected mid-session, so this stands in
      // for the login it never saw.
      this.autoOpenArmed = true;
      this.queueWindowTransition(() => this.autoOpenForInGameState());
    } catch (error) {
      console.debug("[SignalR] player-info check for auto-open skipped", error);
    }
  }

  private createConnection(): HubConnection {
    const hubUrl = getLauncherHubUrl();

    const connection = new HubConnectionBuilder()
      .withUrl(hubUrl, {
        accessTokenFactory: async () => {
          const token = await getBTToken();
          if (token && token !== this.token) {
            console.info("[SignalR] access token refreshed for hub connect");
            this.token = token;
          }

          return this.token ?? "";
        },
        withCredentials: false,
      })
      .withAutomaticReconnect([0, 2000, 5000, 10000])
      .withHubProtocol(new MessagePackHubProtocol())
      .configureLogging(
        CONFIG.ENVIRONMENT === "local"
          ? LogLevel.Information
          : LogLevel.Warning,
      )
      .build();

    connection.onclose((error) => {
      // disconnect() is not awaited by its callers, so a stopped connection can
      // report its close after connect() has already built the next one. Only
      // the current connection may reset the service, otherwise the live one
      // loses its last reference and keeps running (and auto-reconnecting)
      // beside the replacement the watchdog builds.
      if (this.connection !== connection) {
        console.info("[SignalR] ignored close of a superseded connection", {
          error,
        });
        return;
      }

      if (!this.intentionalDisconnect && this.token) {
        this.refreshQueueOnNextConnect = true;
      }

      if (error) {
        console.warn("[SignalR] closed with error", {
          error,
          intentionalDisconnect: this.intentionalDisconnect,
          willRetry: !this.intentionalDisconnect && Boolean(this.token),
        });
      } else {
        console.warn("[SignalR] closed without error", {
          intentionalDisconnect: this.intentionalDisconnect,
          willRetry: !this.intentionalDisconnect && Boolean(this.token),
        });
      }

      this.connection = null;
      this.connectPromise = null;
      this.scheduleReconnect("connection closed");
    });

    connection.onreconnecting((error) => {
      console.warn("[SignalR] reconnecting", {
        error,
        connectionId: connection.connectionId,
        openWindows: [...this.openWindows],
      });
    });

    connection.onreconnected((connectionId) => {
      for (const message of this.pendingSpecSwaps.values())
        void this.applyLiveSpecSwap(message);
      console.info("[SignalR] reconnected", {
        connectionId,
        openWindows: [...this.openWindows],
      });
      this.broadcastRealtimeReconnected("automatic reconnect");
      void this.refreshQueueStateAfterReconnect();
      void this.resendOpenWindowStates();
    });

    connection.on("ClientStateUpdated", (message: { State: number }) => {
      const clientState = Number(message.State);
      this.lastClientState = clientState;
      this.inWorld = clientState === 4;
      this.inWorldSurfaceReady = false;

      if (clientState === 4 && !isCompanionWindow) {
        if (isTauri) {
          // Retire a stale legacy B button left over from an earlier client
          // session before opening the BT menu.
          void invoke("hide_btui_window", { label: "btmenu" }).catch(() => {});
        }
        this.scheduleInWorldSurfaceTransition();
      } else if (!isCompanionWindow) {
        this.cancelInWorldSurfaceTransition();
        // Character select is the one state that means the next world entry is
        // a login. See `autoOpenArmed`.
        if (clientState === 2) this.autoOpenArmed = true;
        this.btMenuAutoOpenedForSession = false;
        this.windowsAutoOpenedForSession = false;
        // Everything, not just the menus. BTUI is a character's UI, and the
        // client sits on the select screen between characters with whatever
        // was open still on top of it. What was up is remembered here and put
        // back on the way into the next world, alongside the auto-open windows
        // the flags reset above bring in.
        this.queueWindowTransition(async () => {
          // A fast state 3 -> 4 transition can overtake this queued work. Do
          // not release or hide a surface after the player is back in-world.
          if (this.inWorld) return;
          await this.releaseCompanionFloatingUiWindow();
          await this.sweepWindowsForCharacterSelect();
        });
      }

      handleServerMessage({
        Type: MessageType.ClientState,
        Data: {
          state: clientState,
        },
      });
    });

    connection.on("LiveSpecSwapRequested", (message: LiveSpecSwapMessage) => {
      void this.applyLiveSpecSwap(message);
    });

    connection.on(
      "SpecSwapUpdated",
      (message: {
        CharacterName: string;
        PreviousSpecSwapId: number;
        NewSpecSwapId: number;
        SwapId?: string;
      }) => {
        handleServerMessage({
          Type: MessageType.SpecSwap,
          Data: {
            characterName: message.CharacterName,
            previousSpecSwapId: message.PreviousSpecSwapId,
            newSpecSwapId: message.NewSpecSwapId,
            swapId: message.SwapId,
          },
        });
      },
    );

    connection.on("RefetchQuests", () => {
      handleServerMessage({
        Type: MessageType.RefetchQuests,
        Data: {},
      });
    });

    connection.on(
      "RefetchExplorationPolygons",
      (message: { ZoneId: number }) => {
        handleServerMessage({
          Type: MessageType.RefetchExplorationPolygons,
          Data: { zoneId: message.ZoneId },
        });
      },
    );

    connection.on("AccountHomeUpdated", () => {
      handleServerMessage({
        Type: MessageType.AccountHomeUpdate,
        Data: {},
      });
    });

    connection.on("FriendPresenceUpdated", (message: unknown) => {
      handleServerMessage({
        Type: "FriendPresenceUpdated",
        Data: message,
      });
    });

    connection.on("FriendGraphUpdated", (message: unknown) => {
      handleServerMessage({
        Type: "FriendGraphUpdated",
        Data: message,
      });
    });

    connection.on(
      "QueueStateUpdated",
      (message: {
        queueEnabled?: boolean;
        QueueEnabled?: boolean;
        bypassQueue?: boolean;
        BypassQueue?: boolean;
        inQueue?: boolean;
        InQueue?: boolean;
        readyToEnter?: boolean;
        ReadyToEnter?: boolean;
        position?: number;
        Position?: number;
        waitingCount?: number;
        WaitingCount?: number;
        activeLoginAdmissions?: number;
        ActiveLoginAdmissions?: number;
        loginAdmissionCapacity?: number;
        LoginAdmissionCapacity?: number;
        activeClients?: number;
        ActiveClients?: number;
        capacity?: number;
        Capacity?: number;
        grantExpiresAtUtc?: string | Date | null;
        GrantExpiresAtUtc?: string | Date | null;
        grantRemainingMs?: number | null;
        GrantRemainingMs?: number | null;
      }) => {
        console.info("[SignalR] QueueStateUpdated received", message);
        handleServerMessage({
          Type: MessageType.QueueStateUpdate,
          Data: {
            queueEnabled: Boolean(message.queueEnabled ?? message.QueueEnabled),
            bypassQueue: Boolean(message.bypassQueue ?? message.BypassQueue),
            inQueue: Boolean(message.inQueue ?? message.InQueue),
            readyToEnter: Boolean(message.readyToEnter ?? message.ReadyToEnter),
            position: Number(message.position ?? message.Position ?? 0),
            waitingCount: Number(
              message.waitingCount ?? message.WaitingCount ?? 0,
            ),
            activeLoginAdmissions: Number(
              message.activeLoginAdmissions ??
                message.ActiveLoginAdmissions ??
                0,
            ),
            loginAdmissionCapacity: Number(
              message.loginAdmissionCapacity ??
                message.LoginAdmissionCapacity ??
                0,
            ),
            activeClients: Number(
              message.activeClients ?? message.ActiveClients ?? 0,
            ),
            capacity: Number(message.capacity ?? message.Capacity ?? 0),
            grantExpiresAtUtc:
              message.grantExpiresAtUtc ?? message.GrantExpiresAtUtc ?? null,
            grantRemainingMs:
              message.grantRemainingMs ?? message.GrantRemainingMs ?? null,
          },
        });
      },
    );

    connection.on("InventoryUpdated", () => {
      handleServerMessage({
        Type: MessageType.UpdateInventory,
        Data: {},
      });
    });

    connection.on(
      "PartialInventoryUpdated",
      (message: {
        Updates: Array<{
          Slot: number;
          Item: unknown | null;
        }>;
      }) => {
        handleServerMessage({
          Type: MessageType.PartialInventoryUpdate,
          Data: (message.Updates ?? []).map((update) => ({
            slot: update.Slot,
            item: update.Item,
          })),
          ...readRevisions(message),
        });
      },
    );

    // Raised for every change of the drawn weapon set, including the ones this
    // client asks for, so the switch endpoint's response never has to drive
    // state. Player info seeds the value at login and on reconnect.
    connection.on(
      "ActiveWeaponSlotUpdated",
      (message: { Slot?: number; slot?: number }) => {
        handleServerMessage({
          Type: MessageType.ActiveWeaponSlot,
          Data: { slot: message.Slot ?? message.slot },
        });
      },
    );

    // Note that we use different casings because we're not consistent. See  PartialInventoryUpdated where we have Updates / Slot / Item but then AppInventoryItem's properties are lowercased.
    // This is a safe-guard to ensure we handle both cases, but we should standardize on one casing in the future.
    connection.on(
      "AccountVaultUpdated",
      (message: {
        vaultType?: string;
        VaultType?: string;
        updates?: Array<{
          slot?: number;
          Slot?: number;
          item?: unknown | null;
          Item?: unknown | null;
        }>;
        Updates?: Array<{
          slot?: number;
          Slot?: number;
          item?: unknown | null;
          Item?: unknown | null;
        }>;
      }) => {
        const rawUpdates = message.updates ?? message.Updates ?? [];
        // Dispatched by SignalR method name, so it is keyed by that name rather
        // than a numeric MessageType (which only exists for the legacy
        // raw-websocket envelope path).
        handleServerMessage({
          Type: "AccountVaultUpdated",
          Data: {
            vaultType: message.vaultType ?? message.VaultType,
            updates: rawUpdates.map((update) => ({
              slot: update.slot ?? update.Slot,
              item: update.item ?? update.Item ?? null,
            })),
          },
          ...readRevisions(message),
        });
      },
    );

    connection.on(
      "HouseVaultUpdated",
      (message: {
        houseNumber?: number;
        HouseNumber?: number;
        vaultIndex?: number;
        VaultIndex?: number;
        updates?: Array<{
          slot?: number;
          Slot?: number;
          item?: unknown | null;
          Item?: unknown | null;
        }>;
        Updates?: Array<{
          slot?: number;
          Slot?: number;
          item?: unknown | null;
          Item?: unknown | null;
        }>;
      }) => {
        const rawUpdates = message.updates ?? message.Updates ?? [];
        handleServerMessage({
          Type: "HouseVaultUpdated",
          Data: {
            houseNumber: message.houseNumber ?? message.HouseNumber,
            vaultIndex: message.vaultIndex ?? message.VaultIndex,
            updates: rawUpdates.map((update) => ({
              slot: update.slot ?? update.Slot,
              item: update.item ?? update.Item ?? null,
            })),
          },
          ...readRevisions(message),
        });
      },
    );

    connection.on(
      "HouseVaultSelected",
      (message: {
        houseNumber?: number;
        HouseNumber?: number;
        vaultIndex?: number;
        VaultIndex?: number;
      }) => {
        handleServerMessage({
          Type: "HouseVaultSelected",
          Data: {
            houseNumber: message.houseNumber ?? message.HouseNumber,
            vaultIndex: message.vaultIndex ?? message.VaultIndex,
          },
        });
      },
    );

    connection.on(
      "ConsignmentMerchantUpdated",
      (message: {
        houseNumber?: number;
        HouseNumber?: number;
        updates?: Array<{
          slot?: number;
          Slot?: number;
          item?: unknown | null;
          Item?: unknown | null;
        }>;
        Updates?: Array<{
          slot?: number;
          Slot?: number;
          item?: unknown | null;
          Item?: unknown | null;
        }>;
      }) => {
        const rawUpdates = message.updates ?? message.Updates ?? [];
        handleServerMessage({
          Type: "ConsignmentMerchantUpdated",
          Data: {
            houseNumber: message.houseNumber ?? message.HouseNumber,
            updates: rawUpdates.map((update) => ({
              slot: update.slot ?? update.Slot,
              item: update.item ?? update.Item ?? null,
            })),
          },
          ...readRevisions(message),
        });
      },
    );

    connection.on(
      "ConsignmentMerchantSelected",
      (message: { houseNumber?: number; HouseNumber?: number }) => {
        handleServerMessage({
          Type: "ConsignmentMerchantSelected",
          Data: {
            houseNumber: message.houseNumber ?? message.HouseNumber,
          },
        });
      },
    );

    const getMapObjectMarkers = (message: {
      markers?: unknown[];
      Markers?: unknown[];
    }): unknown[] => {
      if (Array.isArray(message?.markers)) {
        return message.markers;
      }

      if (Array.isArray(message?.Markers)) {
        return message.Markers;
      }

      return [];
    };

    connection.on(
      "AllMapObjectsUpdated",
      (message: { markers?: unknown[]; Markers?: unknown[] }) => {
        handleServerMessage({
          Type: MessageType.AllMapObjects,
          Data: getMapObjectMarkers(message),
        });
      },
    );

    connection.on(
      "MapObjectsUpdated",
      (message: { markers?: unknown[]; Markers?: unknown[] }) => {
        handleServerMessage({
          Type: MessageType.UpdateMapObjects,
          Data: getMapObjectMarkers(message),
        });
      },
    );

    connection.on(
      "OpenWindowRequested",
      (message: {
        WindowName: string;
        Scale?: number;
        ExtraDataJson?: string | null;
        TargetNpcId?: string | number | null;
        NpcId?: string | number | null;
        GameNpcId?: string | number | null;
      }) => {
        console.info("[SignalR] OpenWindowRequested received", message);

        let extraData: Record<string, unknown> | undefined;

        if (message.ExtraDataJson) {
          try {
            const parsedExtraData = JSON.parse(message.ExtraDataJson);
            if (
              parsedExtraData &&
              typeof parsedExtraData === "object" &&
              !Array.isArray(parsedExtraData)
            ) {
              extraData = parsedExtraData;
            } else {
              extraData = { value: parsedExtraData };
            }
          } catch (error) {
            console.error(
              "[SignalR] failed to parse OpenWindow extra data",
              error,
            );
          }
        }

        const targetNpcId =
          message.TargetNpcId ?? message.NpcId ?? message.GameNpcId;
        if (targetNpcId !== undefined && targetNpcId !== null) {
          extraData = {
            ...(extraData ?? {}),
            targetNpcId,
            npcId: targetNpcId,
          };
        }

        console.info("[SignalR] forwarding OpenWindowRequested", {
          windowName: message.WindowName,
          scale: message.Scale,
          extraData,
        });

        this.routeIncomingServerMessage({
          Type: MessageType.OpenWindow,
          Data: {
            WindowName: message.WindowName,
            Scale: message.Scale,
          },
          ExtraData: extraData,
        });
      },
    );

    connection.on(
      "CloseWindowRequested",
      (message: { WindowName?: string; windowName?: string }) => {
        const windowName = message.WindowName ?? message.windowName;
        console.info("[SignalR] CloseWindowRequested received", message);
        if (!windowName) return;

        this.routeIncomingServerMessage({
          Type: MessageType.CloseWindow,
          Data: { WindowName: windowName },
        });
      },
    );

    connection.on(
      "CurrentCraftQueueUpdated",
      (message: { Idnbs: string[] }) => {
        handleServerMessage({
          Type: MessageType.CurrentCraftQueue,
          Data: {
            idnbs: message.Idnbs ?? [],
          },
        });
      },
    );

    connection.on(
      "QuestProgressUpdated",
      (message: {
        QuestId: number;
        CurrentStepId: number;
        ActiveStepIds: number[];
        IsComplete: boolean;
        Description?: string;
        description?: string;
        Steps: Array<{
          StepId: number;
          Current: number;
          Max: number;
          IsActive: boolean;
          IsComplete?: boolean;
          StepText?: string;
          StepDisplayText?: string;
        }>;
        Markers?: unknown[];
        markers?: unknown[];
      }) => {
        handleServerMessage({
          Type: MessageType.UpdateQuestProgress,
          Data: {
            questId: message.QuestId,
            currentStepId: message.CurrentStepId,
            activeStepIds: message.ActiveStepIds,
            isComplete: message.IsComplete,
            description: message.Description ?? message.description,
            steps: (message.Steps ?? []).map((step) => ({
              stepId: step.StepId,
              current: step.Current,
              max: step.Max,
              isActive: step.IsActive,
              isComplete: step.IsComplete,
              stepText: step.StepText,
              stepDisplayText: step.StepDisplayText,
            })),
            // Full replacement for this quest's markers, not a delta - same
            // marker shape as AllMapObjectsUpdated/MapObjectsUpdated.
            markers: getMapObjectMarkers(message) as MapMarker[],
          },
        });
      },
    );

    connection.on(
      "ChatMessageReceived",
      (message: {
        Channel?: string;
        From?: string | null;
        Message?: string;
        Raw?: string;
        Recipient?: string | null;
        ChatType?: string;
        ChatLocation?: string;
        CanPin?: boolean;
        Timestamp?: string;
      }) => {
        handleServerMessage({
          Type: MessageType.ChatMessage,
          Data: {
            channel: message.Channel ?? "System",
            from: message.From ?? undefined,
            message: message.Message ?? message.Raw ?? "",
            raw: message.Raw ?? message.Message ?? "",
            recipient: message.Recipient ?? undefined,
            chatType: message.ChatType,
            chatLocation: message.ChatLocation,
            canPin: message.CanPin,
            timestamp: message.Timestamp,
          },
        });
      },
    );

    connection.on(
      "BTChatTabOverwritten",
      (message: {
        TabName?: string;
        Label?: string | null;
        Jsx?: string;
        JsxSource?: string;
      }) => {
        console.info("[SignalR] BTChatTabOverwritten received", {
          tabName: message.TabName,
          label: message.Label,
          jsxLength: (message.JsxSource ?? message.Jsx ?? "").length,
          message,
        });

        handleServerMessage({
          Type: MessageType.BTChatTab,
          Data: {
            tabName: message.TabName,
            label: message.Label ?? message.TabName,
            jsxSource: message.JsxSource ?? message.Jsx ?? "",
          },
        });
      },
    );

    connection.on(
      "CommandCenterMessageReceived",
      (message: {
        Message?: string;
        Raw?: string;
        ChatType?: string;
        ChatLocation?: string;
        Severity?: string;
        Timestamp?: string;
      }) => {
        handleServerMessage({
          Type: MessageType.CommandCenterMessage,
          Data: {
            message: message.Message ?? message.Raw ?? "",
            raw: message.Raw ?? message.Message ?? "",
            chatType: message.ChatType,
            chatLocation: message.ChatLocation,
            severity: message.Severity ?? "info",
            timestamp: message.Timestamp,
          },
        });
      },
    );

    connection.on(
      "FloatingUiEventReceived",
      (message: {
        type?: number | string;
        amount?: number;
        crit?: boolean;
        source?: number | string;
        goalType?: number | string;
        current?: number;
        target?: number;
        stepText?: string;
        stepDisplayText?: string;
        Type?: number | string;
        Amount?: number;
        Crit?: boolean;
        Source?: number | string;
        GoalType?: number | string;
        Current?: number;
        Target?: number;
        StepText?: string;
        StepDisplayText?: string;
      }) => {
        const data: FloatingUiEventData = {
          type: message.type ?? message.Type,
          amount: parseFloatingUiNumber(message.amount ?? message.Amount),
          crit:
            typeof message.crit === "boolean"
              ? message.crit
              : typeof message.Crit === "boolean"
                ? message.Crit
                : undefined,
          source: parseFloatingUiNumber(message.source ?? message.Source),
          goalType: message.goalType ?? message.GoalType,
          current: parseFloatingUiNumber(message.current ?? message.Current),
          target: parseFloatingUiNumber(message.target ?? message.Target),
          stepText: message.stepText ?? message.StepText,
          stepDisplayText: message.stepDisplayText ?? message.StepDisplayText,
        };

        if (isTauri && !isLauncherCefMode) {
          this.pushFloatingUiEvent(data);
          return;
        }

        // CEF surfaces already have a persistent relay connection. Publish the
        // event there directly instead of wrapping it in OpenWindow extraData;
        // the launcher CEF window-control command intentionally carries no page
        // payload and would otherwise discard the combat batch.
        handleServerMessage({
          Type: MessageType.FloatingUiEvent,
          Data: data,
        });
      },
    );

    // The full effect list. Sent on subscribe and whenever a delta would not be
    // cheaper; it replaces whatever the client holds.
    connection.on(
      "StatusEffectsUpdated",
      (message: { Seq?: number; Effects?: unknown[] }) => {
        handleServerMessage({
          Type: "StatusEffectsUpdated",
          Data: message,
        });
      },
    );

    // The incremental form. Any of the three lists may be absent — an idle
    // player with twenty buffs up generates no traffic at all, because time
    // passing is counted down client-side rather than re-pushed.
    connection.on(
      "StatusEffectsChanged",
      (message: {
        Seq?: number;
        Added?: unknown[];
        Updated?: unknown[];
        Removed?: number[];
      }) => {
        handleServerMessage({
          Type: "StatusEffectsChanged",
          Data: message,
        });
      },
    );

    connection.on("ServerMessage", (messageJson: string) => {
      try {
        this.routeIncomingServerMessage(JSON.parse(messageJson));
      } catch (error) {
        console.error("[SignalR] failed to parse server message", error);
      }
    });

    return connection;
  }

  private clearReconnectTimer(): void {
    if (this.reconnectTimer) {
      clearTimeout(this.reconnectTimer);
      this.reconnectTimer = null;
    }
  }

  /** Asks the server to send this launcher its current queue state. */
  async refreshQueueState(): Promise<void> {
    const connection = this.connection;
    if (!connection || connection.state !== HubConnectionState.Connected) {
      return;
    }

    try {
      await connection.invoke("RefreshQueueState");
    } catch (error) {
      console.warn("[SignalR] queue state refresh failed", { error });
    }
  }

  private async refreshQueueStateAfterReconnect(): Promise<void> {
    const connection = this.connection;
    if (!connection || connection.state !== HubConnectionState.Connected) {
      return;
    }

    try {
      await connection.invoke("RefreshQueueState");
      console.info("[SignalR] queue state refreshed after reconnect");
    } catch (error) {
      console.warn("[SignalR] queue state refresh after reconnect failed", {
        error,
      });
    }
  }

  private pushFloatingUiEvent(data: {
    type?: number | string;
    amount?: number;
    crit?: boolean;
    goalType?: number | string;
    current?: number;
    target?: number;
    stepText?: string;
    stepDisplayText?: string;
  }): void {
    if (!isTauri || isCompanionWindow || !this.inWorld) {
      return;
    }

    const appearance = readFloatingUiAppearanceSettings();
    const eventType =
      typeof data.type === "number" || typeof data.type === "string"
        ? String(data.type)
        : "";
    if (!isFloatingUiEventEnabled(appearance, eventType)) {
      return;
    }

    if (!readFloatingUiEnabled()) {
      return;
    }

    this.ensureCompanionFloatingUiWindow();

    this.floatingUiBatch.push(data);

    if (this.floatingUiFlushQueued) {
      return;
    }

    // Coalesce events that arrive in the same turn without using a timer. The
    // launcher renderer is often backgrounded while DAoC is active, so even a
    // zero-delay timer can be throttled by Chromium and make combat text late.
    this.floatingUiFlushQueued = true;
    queueMicrotask(() => {
      const events = [...this.floatingUiBatch];
      this.floatingUiBatch = [];
      this.floatingUiFlushQueued = false;

      if (events.length === 0) return;

      if (!this.floatingUiInitialWindowPromise) {
        this.ensureCompanionFloatingUiWindow();
      }

      if (!this.floatingUiInitialWindowPromise) return;

      // Once the persistent surface exists, do not route combat text through
      // OpenWindow. That path performs native window/z-order work and used to
      // add a backend lookup and visible delay to every hit. Targeting the
      // floating window also prevents a newly opened BTUI renderer from
      // participating in the high-frequency event fan-out.
      void this.floatingUiInitialWindowPromise
        .then(async () => {
          const delivered = await invoke<boolean>("send_floating_ui_batch", {
            events,
          });
          if (!delivered) throw new Error("Floating UI window is unavailable");
        })
        .catch(() => {
          this.floatingUiOpenRequested = false;
          this.floatingUiInitialWindowPromise = null;
        });
    });
  }

  // Pushes sent while the hub was away are gone, and the revisions on either
  // side of the break are not comparable, so every surface re-anchors from a
  // fresh fetch. Routed like a server message so in-game CEF windows — which
  // hold no hub connection of their own — hear it too.
  private broadcastRealtimeReconnected(source: string): void {
    handleServerMessage({
      Type: REALTIME_RECONNECTED_TYPE,
      Data: { source },
    });
  }

  private scheduleReconnect(reason: string): void {
    if (this.intentionalDisconnect || !this.token || this.reconnectTimer) {
      return;
    }

    console.warn("[SignalR] scheduling reconnect", {
      reason,
      delayMs: this.reconnectDelayMs,
      openWindows: [...this.openWindows],
    });

    this.reconnectTimer = setTimeout(() => {
      this.reconnectTimer = null;
      if (this.intentionalDisconnect || !this.token) {
        return;
      }

      void this.connect()
        .then(() => {
          console.info("[SignalR] watchdog reconnect succeeded");
        })
        .catch((error) => {
          console.warn("[SignalR] watchdog reconnect failed", error);
          this.scheduleReconnect("watchdog reconnect failed");
        });
    }, this.reconnectDelayMs);
  }
}

export const signalRService = new SignalRService();
