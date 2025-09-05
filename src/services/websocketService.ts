import WebSocket from "@tauri-apps/plugin-websocket";
import { emit, listen } from "@tauri-apps/api/event";
//import { invoke } from "@tauri-apps/api/core";
import { MessageType } from "../websockets/MessageType";
import { openWindow } from "../websockets/handlers/OpenWindowHandler";
import { CONFIG } from "../config";
import { getDevMode } from "../util";
import { invoke } from "@tauri-apps/api/core";
import { Config } from "../models/config";
import { readTextFile, BaseDirectory } from "@tauri-apps/plugin-fs";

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
    private ws: WebSocket | null = null;
    private token: string = "";
    private pendingKeybind = false;
    private typing = false;
    private gotTyping = false;
    config: Config = {
        devMode: false,
        gamePath: "",
    };

    constructor() {}

    async connect(token: string): Promise<void> {
        const contents = await readTextFile("config.json", {
            baseDir: BaseDirectory.Resource,
        });
        this.config = JSON.parse(contents);
        this.token = token;

        try {
            this.ws = await WebSocket.connect(
                `ws://${getDevMode() ? CONFIG.DEV_SERVER_IP : CONFIG.SERVER_IP}:5001`,
                {
                    headers: {
                        "blackthorn-token": token,
                    },
                },
            );

            this.setupMessageListener();

            // Send initial authentication message after connection
            setTimeout(async () => {
                await this.sendMessage({
                    Type: 1,
                    Data: JSON.stringify({
                        jwt: token,
                    }),
                });
            }, 3000);
        } catch (error) {
            console.error("Failed to connect to websocket:", error);
            throw error;
        }
    }

    private setupMessageListener(): void {
        if (!this.ws) return;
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

        this.ws.addListener((messageStr: any) => {
            if (typeof messageStr.data === "object") {
                console.log("Object! conert to string");
                messageStr.data = JSON.stringify(messageStr.data);
            }
            console.log("Received msgstrr", messageStr);
            console.log("Received msgstrr data", messageStr.data);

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
                    //openWindow(message.Data, message.ExtraData);

                    // This is the send to rust to handle open unhide of windows
                    /* This code snippet is handling the opening of a window based on a message
                    received over the WebSocket connection. Here's a breakdown of what it does: */
                    console.debug(`[WS Svc] opening window: ${message.Data.WindowName}`);
                    if (message.Data.WindowName == "Craft") {
                        localStorage.setItem(
                            "Tab",
                            JSON.stringify({
                                tab: "Craft",
                            }),
                        );
                    } else if (message.Data.WindowName == "Enhance") {
                        localStorage.setItem(
                            "Tab",
                            JSON.stringify({
                                tab: "Enhance",
                            }),
                        );
                    }
                    invoke("open_window", { open: message.Data.WindowName }).then(() => {
                        console.debug(`[WS Svc] Got response from rust`);
                    });
                    break;
                case MessageType.ClientState:
                    console.debug(`[WS Svc] client state update ${JSON.stringify(message)}`);
                    if (message.Data.state === 3) {
                        setTimeout(async () => {
                            await openWindow({ WindowName: "Map" });
                            //await openWindow({ WindowName: "Journal" });
                            await openWindow({ WindowName: "MarketExplorer" });
                            await openWindow({ WindowName: "Bug" });

                            // open craft last as it has issues .....
                            await openWindow({ WindowName: "Craft" });
                            console.debug(`[WS Svc] Closing all open windows`);
                            setTimeout(async () => {
                                await invoke("open_window", { open: "None" });
                            }, 2000);

                            // setTimeout(async () => {
                            //     await invoke("test_mem_read");
                            // }, 15000);

                            // onEvent.onmessage = async (message) => {
                            //     console.debug("Got MajorEvent message");
                            //     const contents = await readTextFile("config.json", {
                            //         baseDir: BaseDirectory.Resource,
                            //     });
                            //     config = JSON.parse(contents);
                            //     switch (message.event) {
                            //         case "actwin":
                            //             console.debug(
                            //                 "Got actwin message",
                            //                 JSON.stringify(message),
                            //             );

                            //             emit("activeWindow", message.data);
                            //             break;
                            //         case "keybind":
                            //         // console.debug(
                            //         //     "Got keybind message",
                            //         //     JSON.stringify(message),
                            //         //     `with config: ${JSON.stringify(config.keyBindings)}`,
                            //         // );
                            //         // switch (message.data.keybind) {
                            //         //     case config.keyBindings?.craft:
                            //         //         openWindow({ WindowName: "Craft" });
                            //         //         break;
                            //         //     case config.keyBindings?.journal:
                            //         //         openWindow({ WindowName: "Journal" });
                            //         //         break;
                            //         //     case config.keyBindings?.map:
                            //         //         openWindow({ WindowName: "Map" });
                            //         //         break;
                            //         // }
                            //         // break;
                            //     }
                            // };
                            // invoke("start_active_window_check", { onEvent });
                        }, 3000);
                    }
                    emit(`clientstateupdate`, { payload: message.Data.state });

                    break;
                default:
                    console.log(`[WS Svc] Unknown message type: ${message.Type}`);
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

    disconnect(): void {
        if (this.ws) {
            // Note: WebSocket from tauri doesn't seem to have a close method in the API
            // The connection will be closed when the component unmounts or app closes
            this.ws = null;
        }
    }

    isConnected(): boolean {
        return this.ws !== null;
    }
}

// Export a singleton instance
export const websocketService = new WebSocketService();
