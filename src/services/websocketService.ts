import TauriWebSocket from "@tauri-apps/plugin-websocket";
import { emit as tauriEmit, listen } from "@tauri-apps/api/event";
import { invoke } from "@tauri-apps/api/core";
import { MessageType } from "../websockets/MessageType";
import { openWindow } from "../websockets/handlers/OpenWindowHandler";
import { CONFIG } from "../config";
import { getDevMode } from "../util";
//import { invoke } from "@tauri-apps/api/core";
import { Config, LogFilter } from "../models/config";
import { readTextFile, BaseDirectory } from "@tauri-apps/plugin-fs";
import { isTauri } from "../http/http";
import { getBTToken } from "../main";

// Cross-platform event emitter that works in both Tauri and browser environments
function emit(event: string, payload?: any): void {
  if (isTauri) {
    tauriEmit(event, payload);
  } else {
    window.dispatchEvent(new CustomEvent(event, { detail: payload }));
  }
}

// WebSocket abstraction to handle both Tauri and browser implementations
type WebSocketAdapter = {
  send: (data: string) => Promise<void>;
  addListener: (callback: (message: any) => void) => void;
  close?: () => void;
};

// type MajorEvents =
//     | {
//           event: "actwin";
//           data: {
//               btui: boolean;
//               daoc: boolean;
//           };
//       }
//     | {
//           event: "keybind";
//           data: {
//               keybind: string;
//           };
//       };

//const onEvent = new Channel<MajorEvents>();

export class WebSocketService {
  private ws: WebSocketAdapter | null = null;
  private token: string | undefined = undefined;
  private pendingKeybind = false;
  private typing = false;
  private gotTyping = false;
  private pingInterval: number | null = null;
  private lastPingSentTime: number | null = null;
  private lastPongReceivedTime: number | null = null;
  private eventUnlisteners: (() => void)[] = [];
  /** Called when the WS JWT has expired and a full username/password re-login is needed. */
  onReauthNeeded: (() => void) | null = null;
  config: Config = {
    //devMode: false,
    gamePath: "",
    devOptions: {
      logLevel: LogFilter.Info,
      localServer: false,
    },
    loginOptions: {
      autoLogin: false,
    },
    keyBindings: {
      craft: "C",
      map: "M",
      journal: "J",
    },
  };

  constructor() {}

  async checkConnected() {
    if (this.ws) {
      return true;
    }
    if (!this.token) {
      this.token = await getBTToken();
      console.log("updatead wstoken to ", this.token);
    }
    if (this.token) {
      await this.connect(this.token);
    }
    return true;
  }
  async connect(token: string): Promise<void> {
    this.token = token;
    console.log("[WS Svc] connect()");

    // Clear any existing ping interval and close any existing socket first
    this.stopPing();
    this.cleanupEventListeners();
    if (this.ws) {
      try {
        if (this.ws.close) this.ws.close();
      } catch (e) {
        console.warn("[WS Svc] Error closing old WebSocket:", e);
      }
      this.ws = null;
    }

    const wsUrl = getDevMode()
      ? CONFIG.DEV_SERVER_WS_URL
      : CONFIG.SERVER_WS_URL;

    try {
      if (isTauri && true) {
        // Use Tauri WebSocket implementation
        const tauriWs = await TauriWebSocket.connect(wsUrl, {
          headers: {
            "blackthorn-token": token,
          },
        });
        // Create adapter for Tauri WebSocket
        this.ws = {
          send: async (data: string) => {
            await tauriWs.send(data);
          },
          addListener: (callback: (message: any) => void) => {
            tauriWs.addListener(callback);
          },
          close: () => {
            tauriWs.disconnect();
          },
        };
      } else {
        // Use browser WebSocket implementation
        const browserWs = new WebSocket(wsUrl);

        // Wait for connection to open
        await new Promise<void>((resolve, reject) => {
          browserWs.onopen = () => {
            // Send auth header as first message since browser WebSocket doesn't support headers

            resolve();
          };
          browserWs.onerror = (error) => {
            reject(error);
          };
        });

        // Create adapter for browser WebSocket
        this.ws = {
          send: async (data: string) => {
            try {
              if (browserWs.readyState === WebSocket.OPEN) {
                browserWs.send(data);
              } else {
                console.log(
                  "WebSocket is not open. readyState=" + browserWs.readyState,
                );
              }
            } catch (error) {
              console.log("Error sending data over WebSocket:", error);
            }
          },
          addListener: (callback: (message: any) => void) => {
            browserWs.onmessage = (event) => {
              callback({ data: event.data });
            };
          },
          close: () => {
            browserWs.close();
          },
        };
      }

      this.setupMessageListener();

      // Send initial authentication message immediately after connection.
      // Previously this had a 3-second delay which meant the server had no
      // token mapping for the player for 3 seconds after every reconnect.
      // During a zone change the player can easily use a command in that
      // window and receive the "reconnect using launcher" message.
      setTimeout(async () => {
        await this.sendMessage({
          Type: 1,
          Data: JSON.stringify({
            jwt: token,
          }),
        });
      }, 200);

      // Start ping interval
      this.startPing();
    } catch (error) {
      console.error("Failed to connect to websocket:", error);
      throw error;
    }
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
    if (!this.ws) return;

    // Clean up any existing event listeners before setting up new ones
    this.cleanupEventListeners();

    // Only set up Tauri-specific event listeners when in Tauri mode
    if (isTauri) {
      console.log("setup tauri message listeners");
      listen<string>("open-window", async (event) => {
        // lets only detect one keybind at a time even though we get it multiple times we will ignore them
        if (!this.pendingKeybind && !this.typing) {
          console.debug(`[WS Svc] got open window from rust ${event.payload}`);
          const parsed = JSON.parse(event.payload);
          this.handleMessage(parsed);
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

    this.ws.addListener((messageStr: any) => {
      // Handle WebSocket Close events from the Tauri WS plugin.
      // Format: { type: "Close", data: { code, reason } | null }
      // Abnormal closures (NAT drop, server restart) have an empty reason so
      // we cannot rely on the reason string — check the type instead.
      if (messageStr.type === "Close") {
        console.warn("[WS Svc] WebSocket Close event received — reconnecting");
        this.ws = null;
        setTimeout(() => {
          if (this.token) this.connect(this.token);
        }, 1000);
        return;
      }

      if (typeof messageStr.data === "object") {
        console.log("Object! conert to string");
        messageStr.data = JSON.stringify(messageStr.data);
      }
      //console.log("Received msgstrr", messageStr);
      //console.log("Received msgstrr data", messageStr.data);
      if (messageStr.data === "pong") {
        console.log("pong received");
        this.lastPongReceivedTime = Date.now();
        return;
      }
      try {
        let message = JSON.parse(messageStr.data);
        if (message.reason === "Connection closed") {
          console.log("connection closed, Reconnecting to websocket");
          setTimeout(() => {
            this.connect(this.token!);
          }, 1000);
          return;
        }
        // Server explicitly rejected our JWT (expired or invalidated by a
        // login from another device).  A simple WS reconnect won't help —
        // we need a full username/password re-login to get a new JWT.
        if (message.Type === "AuthFailed" || message.reason === "AuthFailed") {
          console.warn(
            "[WS Svc] Auth rejected by server — triggering re-login",
          );
          localStorage.removeItem("accessToken");
          this.disconnect();
          if (this.onReauthNeeded) this.onReauthNeeded();
          return;
        }

        // Emit the message for other components to listen to
        emit(`websocketmessage`, message);

        this.handleMessage(message);
        // Send to dotnet -- not needed anymore
        // invoke("dotnet_request", {
        //     request: JSON.stringify({
        //         controller: "home",
        //         action: "websocketMessage",
        //         data: messageStr.data,
        //     }),
        // });
      } catch (error) {
        console.error("Error parsing websocket message:", error);
        if (messageStr.includes("An existing connection was forcibly closed")) {
          console.log("Reconnecting to websocket");
          this.connect(this.token!);
        }
      }
    });
  }

  private handleMessage(message: any): void {
    if (message.Type) {
      console.log("[WS Svc] Processing message type:", message.Type);

      switch (message.Type) {
        case MessageType.OpenWindow:
          if (message.Data.Scale) {
            console.log(`[WS Svc] opening scale: ${message.Data.Scale}`);
            if (!message.ExtraData) {
              message.ExtraData = {};
            }
            message.ExtraData.scale = message.Data.Scale;
          }
          openWindow(message.Data, message.ExtraData);
          break;
        // This is the send to rust to handle open unhide of windows
        /* This code snippet is handling the opening of a window based on a message
                    received over the WebSocket connection. Here's a breakdown of what it does: */
        // console.debug(`[WS Svc] opening window: ${message.Data.WindowName}`);
        // if (message.Data.WindowName == "Craft") {
        //     localStorage.setItem(
        //         "Tab",
        //         JSON.stringify({
        //             tab: "Craft",
        //         }),
        //     );
        // } else if (message.Data.WindowName == "Enhance") {
        //     localStorage.setItem(
        //         "Tab",
        //         JSON.stringify({
        //             tab: "Enhance",
        //         }),
        //     );
        // }
        // invoke("open_window", { open: message.Data.WindowName }).then(() => {
        //     console.debug(`[WS Svc] Got response from rust`);
        // });
        // break;
        case MessageType.ClientState:
          console.debug(
            `[WS Svc] client state update ${JSON.stringify(message)}`,
          );
          // switch (message.Data.state) {
          //     case 2:
          //         openWindow({ WindowName: "Destroy" });
          //         break;
          //     case 3:
          //         setTimeout(async () => {
          //             await openWindow({ WindowName: "Map" });
          //             //await openWindow({ WindowName: "Journal" });
          //             await openWindow({ WindowName: "MarketExplorer" });
          //             await openWindow({ WindowName: "Bug" });

          //             // open craft last as it has issues .....
          //             await openWindow({ WindowName: "Craft" });
          //             console.debug(`[WS Svc] Closing all open windows`);
          //             setTimeout(async () => {
          //                 await invoke("open_window", { open: "None" });
          //             }, 2000);
          //         }, 3000);
          //         break;
          // }

          emit(`clientstateupdate`, { payload: message.Data.state });

          break;
        case MessageType.SpecSwap:
          if (!isTauri) {
            console.warn(
              "[WS Svc] SpecSwap received outside Tauri; skipping INI sync.",
            );
            break;
          }

          invoke("handle_spec_swap_ini", {
            characterName: message.Data.characterName,
            previousSpecSwapId: message.Data.previousSpecSwapId,
            newSpecSwapId: message.Data.newSpecSwapId,
          })
            .then((result) => {
              console.log("[WS Svc] SpecSwap INI handling result:", result);
              emit("specswapiniupdated", { payload: result });
            })
            .catch((error) => {
              console.error("[WS Svc] SpecSwap INI handling failed:", error);
            });
          break;
        case MessageType.AccountHomeUpdate:
          emit("accounthomeupdate", {});
          break;
        default:
          console.log(`[WS Svc] Unknown message type: ${message.Type}`);

          emit("btwebsocketmessage", message);
      }
    } else {
      console.log("[WS Svc] Message without type received");
    }
  }

  // private handleMessage(message: any): void {
  //   if (message.Type) {
  //     //console.log("Processing message type:", message.Type);

  //     switch (message.Type) {
  //       case MessageType.OpenWindow:
  //         openWindow(message.Data, message.ExtraData);
  //         break;
  //       case MessageType.ClientState:
  //         emit(`clientstateupdate`, { payload: message.Data.state });
  //         break;
  //       default:
  //         console.log("Unknown message type:", message.Type);
  //     }
  //   } else {
  //     console.log("Message without type received");
  //   }
  // }

  async sendMessage(message: any): Promise<void> {
    if (!this.ws) {
      throw new Error("WebSocket not connected");
    }

    try {
      await this.ws.send(JSON.stringify(message));
    } catch (error) {
      console.error("Failed to send websocket message :", error);

      //throw error;
    }
  }

  private startPing(): void {
    this.lastPingSentTime = null;
    this.lastPongReceivedTime = null;

    // Send ping every 10 seconds (10000 milliseconds)
    this.pingInterval = window.setInterval(async () => {
      // Check if there is an outstanding unanswered ping.
      // IMPORTANT: we must NOT update lastPingSentTime when a ping is already
      // outstanding — otherwise the 20s timeout resets on every tick and can
      // never fire, which was the original bug.
      const pingIsOutstanding =
        this.lastPingSentTime !== null &&
        (this.lastPongReceivedTime === null ||
          this.lastPongReceivedTime < this.lastPingSentTime);

      if (pingIsOutstanding) {
        if (Date.now() - this.lastPingSentTime! > 20000) {
          console.warn("[WS Svc] Pong not received within 20 s — reconnecting");
          if (this.token) {
            this.connect(this.token);
          }
        }
        // Don't send another ping while one is still outstanding.
        return;
      }

      try {
        this.lastPingSentTime = Date.now();
        await this.sendMessage({
          Type: MessageType.Ping,
          Data: "ping",
        });
        console.log("[WS Svc] Ping sent");
      } catch (error) {
        console.error("[WS Svc] Failed to send ping — reconnecting:", error);
        if (this.token) {
          this.connect(this.token);
        }
      }
    }, 10000);
  }

  private stopPing(): void {
    if (this.pingInterval !== null) {
      clearInterval(this.pingInterval);
      this.pingInterval = null;
    }
  }

  disconnect(): void {
    this.stopPing();
    this.cleanupEventListeners();
    if (this.ws) {
      if (this.ws.close) {
        this.ws.close();
      }
      this.ws = null;
    }
  }

  isConnected(): boolean {
    return this.ws !== null;
  }
}

// Export a singleton instance
export const websocketService = new WebSocketService();
