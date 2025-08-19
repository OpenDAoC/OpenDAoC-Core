import WebSocket from "@tauri-apps/plugin-websocket";
import { emit, listen } from "@tauri-apps/api/event";
import { invoke } from "@tauri-apps/api/core";
import { MessageType } from "../websockets/MessageType";
import { openWindow } from "../websockets/handlers/OpenWindowHandler";
import { CONFIG } from "../config";

export class WebSocketService {
    private ws: WebSocket | null = null;
    private token: string = "";

    constructor() {}

    async connect(token: string): Promise<void> {
        this.token = token;

        try {
            this.ws = await WebSocket.connect(`ws://${CONFIG.SERVER_IP}:5001`, {
                headers: {
                    "blackthorn-token": token,
                },
            });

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
            console.error("[WS Svc] Failed to connect to websocket:", error);
            throw error;
        }
    }

    private setupMessageListener(): void {
        if (!this.ws) return;
        listen<string>("open-window", (event) => {
            console.debug(`[WS Svc] got open window from rust ${event.payload}`);
            const parsed = JSON.parse(event.payload);
            this.handleMessage(parsed);
        });
        this.ws.addListener((messageStr: any) => {
            if (typeof messageStr.data === "object") {
                console.log("[WS Svc] Object! conert to string");
                messageStr.data = JSON.stringify(messageStr.data);
            }
            console.log(`[WS Svc] Received msgstrr: ${JSON.stringify(messageStr)}`);
            console.log(`[WS Svc] Received msgstrr data ${messageStr.data}`);

            try {
                let message = JSON.parse(messageStr.data);
                if (message.reason === "Connection closed") {
                    console.log("[WS Svc] connection closed, Reconnecting to websocket");
                    setTimeout(() => {
                        this.connect(this.token);
                    }, 1000);
                    return;
                }

                // Emit the message for other components to listen to
                emit(`websocketmessage`, message);

                // Send to dotnet
                // invoke("dotnet_request", {
                //     request: JSON.stringify({
                //         controller: "home",
                //         action: "websocketMessage",
                //         data: messageStr.data,
                //     }),
                // });

                console.log(`[WS Svc] Received msgobj tauri: ${message}`);

                this.handleMessage(message);
            } catch (error) {
                console.error("[WS Svc] Error parsing websocket message:", error);
                if (messageStr.includes("An existing connection was forcibly closed")) {
                    console.log("[WS Svc] Reconnecting to websocket");
                    this.connect(this.token);
                }
            }
        });
    }

    private handleMessage(message: any): void {
        if (message.Type) {
            //console.log("[WS Svc] Processing message type:", message.Type);

            switch (message.Type) {
                case MessageType.OpenWindow:
                    openWindow(message.Data, message.ExtraData);
                    console.log(`[WS Svc] opening window: ${message.Data.WindowName}`);
                    // const res = invoke("open_window", message.Data.WindowName);
                    // res.then((data) => {
                    //     console.log(`[WS Svc] Got response from rust: ${JSON.stringify(data)}`);
                    // });

                    break;
                case MessageType.ClientState:
                    emit(`clientstateupdate`, { payload: message.Data.state });
                    break;
                default:
                    console.log(`[WS Svc] Unknown message type: ${message.Type}`);
            }
        } else {
            console.log("[WS Svc] Message without type received");
        }
    }

    async sendMessage(message: any): Promise<void> {
        if (!this.ws) {
            throw new Error("WebSocket not connected");
        }

        try {
            await this.ws.send(JSON.stringify(message));
        } catch (error) {
            console.error("[WS Svc] Failed to send websocket message :", error);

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
