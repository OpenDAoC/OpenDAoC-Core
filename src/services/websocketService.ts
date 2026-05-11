import { listen } from "@tauri-apps/api/event";
import { MessageType } from "../websockets/MessageType";
import { handleServerMessage } from "./serverMessageRouter";
import { Config, LogFilter } from "../models/config";
import { isTauri } from "../http/http";
import { getBTToken } from "../main";
import { signalRService } from "./signalRService";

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
      keepBtuiVisibleOnBlur: false,
      btuiWindowMode: "companion",
      linuxGameLaunchMode: "manual",
    },
    keyBindings: {},
  };

  constructor() {}

  async checkConnected() {
    if (!this.token) {
      this.token = await getBTToken();
    }

    if (this.token) {
      await this.connect(this.token);
    }

    return signalRService.isConnected();
  }

  async connect(token: string): Promise<void> {
    this.token = token;
    this.cleanupEventListeners();
    this.setupMessageListener();
    await signalRService.connect(token);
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

    if (isTauri) {
      listen<string>("open-window", async (event) => {
        if (!this.pendingKeybind && !this.typing) {
          console.debug(`[WS Svc] got open window from rust ${event.payload}`);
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
        console.debug(`[WS Svc] got ${event.event} from rust`);
        if (!this.gotTyping) {
          this.typing = !this.typing;
          this.gotTyping = true;
        }
        setTimeout(() => {
          this.gotTyping = false;
        }, 2500);
      }).then((unlisten) => this.eventUnlisteners.push(unlisten));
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
    this.cleanupEventListeners();
    void signalRService.disconnect();
  }

  isConnected(): boolean {
    return signalRService.isConnected();
  }
}

export const websocketService = new WebSocketService();
