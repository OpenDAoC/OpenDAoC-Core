import TauriWebSocket from "@tauri-apps/plugin-websocket";
import { emit, listen } from "@tauri-apps/api/event";
//import { invoke } from "@tauri-apps/api/core";
import { MessageType } from "../websockets/MessageType";
import { openWindow } from "../websockets/handlers/OpenWindowHandler";
import { CONFIG } from "../config"; 
//import { invoke } from "@tauri-apps/api/core";
import { Config, LogFilter } from "../models/config";
import { readTextFile, BaseDirectory } from "@tauri-apps/plugin-fs";
import { isTauri } from "../http/http";
import { getBTToken } from "../main";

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
    private token: string = "";
    private pendingKeybind = false;
    private typing = false;
    private gotTyping = false;
    private pingInterval: number | null = null;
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
        }
    };

    constructor() { }

    async checkConnected() {  
        if (this.ws) { 
            return true;
        }
        if (!this.token) {
            this.token = await getBTToken();
            console.log("updatead wstoken to ", this.token); 
        } 
        await this.connect(this.token);
        return true;
    }

    async connect(token: string): Promise<void> {
        if (isTauri) {
            const contents = await readTextFile("config.json", {
                baseDir: BaseDirectory.Resource,
            });
            this.config = JSON.parse(contents);
        }
        this.token = token;

        // Clear any existing ping interval
        this.stopPing();

       // const wsUrl = `ws://${getDevMode() ? CONFIG.DEV_SERVER_IP : CONFIG.SERVER_IP}:5001`;

       const wsUrl = CONFIG.WS_SERVER_IP + "?token=" + token;
        try {
            if (isTauri) {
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
                        // Tauri WebSocket doesn't expose close method explicitly
                        // Will be cleaned up when reference is lost
                    }
                };
            } else {
                // Use browser WebSocket implementation
                const browserWs = new WebSocket(wsUrl);
                
                // Wait for connection to open
                await new Promise<void>((resolve, reject) => {
                    browserWs.onopen = () => {
                        console.log("[WS] Browser WebSocket connected");
                        resolve();
                    };
                    browserWs.onerror = (error) => {
                        console.error("[WS] Browser WebSocket error during connection:", error);
                        reject(error);
                    };
                });

                // Set up error and close handlers
                browserWs.onerror = (error) => {
                    console.error("[WS] Browser WebSocket error:", error);
                };
                
                browserWs.onclose = (event) => {
                    console.log(`[WS] Browser WebSocket closed: code=${event.code}, reason=${event.reason}`);
                    this.ws = null;
                    this.stopPing();
                    
                    // Attempt to reconnect after 1 second
                    if (this.token) {
                        console.log("[WS] Attempting to reconnect...");
                        setTimeout(() => {
                            this.connect(this.token);
                        }, 1000);
                    }
                };

                // Create adapter for browser WebSocket
                this.ws = {
                    send: async (data: string) => {
                        if (browserWs.readyState === WebSocket.OPEN) {
                            browserWs.send(data);
                        } else {
                            console.error("[WS] Cannot send message, WebSocket not open. State:", browserWs.readyState);
                        }
                    },
                    addListener: (callback: (message: any) => void) => {
                        browserWs.onmessage = (event) => {
                            callback({ data: event.data });
                        };
                    },
                    close: () => {
                        browserWs.close();
                    }
                };
            }

            this.setupMessageListener();

            // Browser WebSocket needs to send auth as a message since it can't use custom headers
            if (!isTauri) {
                console.log("[WS] Sending browser auth message");
                // Give the message listener a moment to be set up
                /*setTimeout(async () => {
                    await this.sendMessage({
                        type: "auth",
                        token: token
                    });
                    console.log("[WS] Browser auth message sent");
                }, 100);*/
            }

            // Send initial authentication message after connection
            setTimeout(async () => {
                console.log("[WS] Sending Type 1 auth message");
                await this.sendMessage({
                    Type: 1,
                    Data: JSON.stringify({
                        jwt: token,
                    }),
                });
                console.log("[WS] Type 1 auth message sent");
            }, 3000);

            // Start ping interval
            this.startPing();
        } catch (error) {
            console.error("Failed to connect to websocket:", error);
            throw error;
        }
    }

    private setupMessageListener(): void {
        if (!this.ws) return;
        
        // Only set up Tauri-specific event listeners when in Tauri mode
        if (isTauri) {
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
            });

            listen<string>("typing-chatbox", async (event) => {
                console.debug(`[WS Svc] got ${event.event} from rust`);
                if (!this.gotTyping) {
                    this.typing = !this.typing;
                    this.gotTyping = true;
                }
                setTimeout(() => {
                    this.gotTyping = false;
                }, 2500);
            });
        }

        this.ws.addListener((messageStr: any) => {
            if (typeof messageStr.data === "object") {
                console.log("Object! conert to string");
                messageStr.data = JSON.stringify(messageStr.data);
            }
            console.log("Received msgstrr", messageStr);
            console.log("Received msgstrr data", messageStr.data);
            if (messageStr.data === "pong") {
                console.log("pong received");
                return;
            }
            try {
                let message = JSON.parse(messageStr.data);
                if (message.reason === "Connection closed") {
                    console.log("connection closed, Reconnecting to websocket");
                    setTimeout(() => {
                        this.connect(this.token);
                    }, 1000);
                    return;
                }

                // Emit the message for other components to listen to
                if (isTauri) {
                    emit(`websocketmessage`, message);
                } else {
                    window.dispatchEvent(new CustomEvent("websocketmessage", { detail: message }));
                }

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
                    this.connect(this.token);
                }
            }
        });
    }

    private handleMessage(message: any): void {
        if (message.Type) {
            console.log("[WS Svc] Processing message type:", message.Type);

            switch (message.Type) {
                case MessageType.OpenWindow:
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
                    console.debug(`[WS Svc] client state update ${JSON.stringify(message)}`);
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
        // Send ping every 10 seconds (10000 milliseconds)
        this.pingInterval = window.setInterval(async () => {
            try {
                await this.sendMessage({
                    Type: MessageType.Ping,
                    Data: "ping",
                });
                console.log("[WS Svc] Ping sent");
            } catch (error) {
                console.error("[WS Svc] Failed to send ping:", error);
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
