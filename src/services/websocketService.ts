import { listen } from "../runtime";
import { MessageType } from "../websockets/MessageType";
import { handleServerMessage } from "./serverMessageRouter";
import {
  Config,
  FIXED_NAMEPLATE_PLAYER_RANGE,
  LogFilter,
} from "../models/config";
import { isTauri } from "../http/http";
import { getBTToken } from "../auth/token";
import { signalRService } from "./signalRService";
import { DEFAULT_FLOATING_UI_APPEARANCE } from "../btui/floating-ui/settings";

export class WebSocketService {
  private token: string | undefined = undefined;
  private pendingKeybind = false;
  private typing = false;
  private gotTyping = false;
  private eventUnlisteners: (() => void)[] = [];
  /** Called when launcher auth needs a full username/password re-login. */
  onReauthNeeded: (() => void) | null = null;
  config: Config = {
    gamePath: "",
    devOptions: {
      logLevel: LogFilter.Info,
      localServer: false,
    },
    loginOptions: {
      autoLogin: false,
    },
    uiOptions: {
      disableMapPatching: false,
      keepBtuiVisibleOnBlur: false,
      btuiPresentation: { mode: "inGame" },
      btuiWindowMode: "companion",
      linuxGameLaunchMode: "manual",
      linuxGameCustomCommand: "",
      floatingUiAppearance: DEFAULT_FLOATING_UI_APPEARANCE,
      nameplateDistancePatch: {
        enabled: true,
        playerRange: FIXED_NAMEPLATE_PLAYER_RANGE,
        monsterRange: 1200,
      },
      clipboardPasteEnabled: true,
    },
    keyBindings: {},
  };

  constructor() {}

  async checkConnected() {
    console.info("[WS Svc] checkConnected requested", {
      hasCachedToken: Boolean(this.token),
      signalRConnected: signalRService.isConnected(),
    });

    if (!this.token) {
      this.token = await getBTToken();
      console.info("[WS Svc] checkConnected token lookup complete", {
        hasToken: Boolean(this.token),
      });
    }

    if (this.token) {
      await this.connect(this.token);
    }

    const connected = signalRService.isConnected();
    console.info("[WS Svc] checkConnected complete", {
      connected,
    });
    return connected;
  }

  async connect(token: string): Promise<void> {
    console.info("[WS Svc] connect requested", {
      hadToken: Boolean(this.token),
      listenerCount: this.eventUnlisteners.length,
      signalRConnected: signalRService.isConnected(),
    });
    this.token = token;
    this.cleanupEventListeners();
    this.setupMessageListener();
    await signalRService.connect(token);
    console.info("[WS Svc] connect complete", {
      signalRConnected: signalRService.isConnected(),
    });
  }

  private cleanupEventListeners(): void {
    for (const unlisten of this.eventUnlisteners) {
      try {
        unlisten();
      } catch (e) {
        console.error("[WS Svc] Error cleaning up event listener", e);
      }
    }
    this.eventUnlisteners = [];
  }

  private setupMessageListener(): void {
    this.cleanupEventListeners();

    if (isTauri || window.blackthorn) {
      console.info("[WS Svc] setting up launcher event listeners");
      listen<string>("open-window", async (event) => {
        if (!this.pendingKeybind && !this.typing) {
          console.debug(`[WS Svc] got open window from host ${event.payload}`);
          const parsed = JSON.parse(event.payload);
          handleServerMessage(parsed);
          this.pendingKeybind = true;
        }
        // Reset keybind listener after 15 seconds to avoid issues.
        setTimeout(() => {
          this.pendingKeybind = false;
        }, 15000);
      }).then((unlisten) => this.eventUnlisteners.push(unlisten));
      listen<string>("typing-chatbox", async (event) => {
        console.debug(`[WS Svc] got ${event.event} from host`);
        if (!this.gotTyping) {
          this.typing = !this.typing;
          this.gotTyping = true;
        }
        setTimeout(() => {
          this.gotTyping = false;
        }, 2500);
      }).then((unlisten) => this.eventUnlisteners.push(unlisten));
      listen<{
        windowName?: unknown;
        isOpen?: unknown;
      }>("companion-window-open-state", (event) => {
        const windowName = event.payload?.windowName;
        const isOpen = event.payload?.isOpen;
        if (typeof windowName !== "string" || typeof isOpen !== "boolean") {
          console.warn(
            "[WS Svc] ignored malformed companion window state",
            event.payload,
          );
          return;
        }

        void signalRService.setWindowOpen(windowName, isOpen).catch((error) =>
          console.warn("[WS Svc] failed to forward companion window state", {
            windowName,
            isOpen,
            error,
          }),
        );
      }).then((unlisten) => this.eventUnlisteners.push(unlisten));
    } else {
      console.info(
        "[WS Svc] skipped host event listeners outside the launcher",
      );
    }
  }

  async sendMessage(message: any): Promise<void> {
    if (!message?.Type) {
      return;
    }

    if (
      message.Type === MessageType.Login ||
      message.Type === MessageType.Ping
    ) {
      return;
    }

    console.warn(
      "[WS Svc] Ignoring unsupported legacy client message type",
      message.Type,
    );
  }

  async submitDialogResponse(response: unknown): Promise<void> {
    await signalRService.submitDialogResponse(response);
  }

  disconnect(): void {
    console.info("[WS Svc] disconnect requested", {
      listenerCount: this.eventUnlisteners.length,
      signalRConnected: signalRService.isConnected(),
    });
    this.cleanupEventListeners();
    void signalRService.disconnect();
  }

  isConnected(): boolean {
    return signalRService.isConnected();
  }
}

export const websocketService = new WebSocketService();
