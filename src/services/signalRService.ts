import {
  HubConnection,
  HubConnectionBuilder,
  HubConnectionState,
  LogLevel,
} from "@microsoft/signalr";
import { MessagePackHubProtocol } from "@microsoft/signalr-protocol-msgpack";
import { CONFIG } from "../config";
import { isTauri } from "../http/http";
import { getBTToken } from "../main";
import { getDevMode } from "../util";
import { handleServerMessage } from "./serverMessageRouter";
import { MessageType } from "../websockets/MessageType";

export class SignalRService {
  private connection: HubConnection | null = null;
  private connectPromise: Promise<void> | null = null;
  private token: string | undefined;

  async connect(token?: string): Promise<void> {
    if (token) {
      this.token = token;
    } else if (!this.token) {
      this.token = await getBTToken();
    }

    if (
      this.connection &&
      (this.connection.state === HubConnectionState.Connected ||
        this.connection.state === HubConnectionState.Connecting ||
        this.connection.state === HubConnectionState.Reconnecting)
    ) {
      if (this.connectPromise) {
        await this.connectPromise;
      }
      return;
    }

    if (!this.connection) {
      this.connection = this.createConnection();
    }

    this.connectPromise = this.connection
      .start()
      .catch((error) => {
        this.connection = null;
        throw error;
      })
      .finally(() => {
        this.connectPromise = null;
      });

    await this.connectPromise;
  }

  async disconnect(): Promise<void> {
    const connection = this.connection;
    this.connectPromise = null;
    this.connection = null;

    if (connection && connection.state !== HubConnectionState.Disconnected) {
      await connection.stop();
    }
  }

  isConnected(): boolean {
    return this.connection?.state === HubConnectionState.Connected;
  }

  async submitDialogResponse(response: unknown): Promise<void> {
    await this.connect();
    await this.connection?.send(
      "SubmitDialogResponse",
      JSON.stringify(response),
    );
  }

  private createConnection(): HubConnection {
    const hubUrl = `${getDevMode() ? CONFIG.DEV_SERVER_API_URL : CONFIG.SERVER_API_URL}/launcherhub`;

    const connection = new HubConnectionBuilder()
      .withUrl(hubUrl, {
        accessTokenFactory: async () => {
          return this.token ?? (await getBTToken()) ?? "";
        },
        withCredentials: false,
      })
      .withAutomaticReconnect([0, 2000, 5000, 10000])
      .withHubProtocol(new MessagePackHubProtocol())
      .configureLogging(getDevMode() ? LogLevel.Information : LogLevel.Warning)
      .build();

    connection.onclose((error) => {
      if (error) {
        console.warn("[SignalR] closed with error", error);
      } else {
        console.warn("[SignalR] closed without error");
      }
    });

    connection.onreconnecting((error) => {
      console.warn("[SignalR] reconnecting", error);
    });

    connection.onreconnected((connectionId) => {
      console.info("[SignalR] reconnected", connectionId);
    });

    connection.on("ClientStateUpdated", (message: { State: number }) => {
      handleServerMessage({
        Type: MessageType.ClientState,
        Data: {
          state: message.State,
        },
      });
    });

    connection.on(
      "SpecSwapUpdated",
      (message: {
        CharacterName: string;
        PreviousSpecSwapId: number;
        NewSpecSwapId: number;
      }) => {
        handleServerMessage({
          Type: MessageType.SpecSwap,
          Data: {
            characterName: message.CharacterName,
            previousSpecSwapId: message.PreviousSpecSwapId,
            newSpecSwapId: message.NewSpecSwapId,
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

    connection.on("AccountHomeUpdated", () => {
      handleServerMessage({
        Type: MessageType.AccountHomeUpdate,
        Data: {},
      });
    });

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
        });
      },
    );

    connection.on(
      "OpenWindowRequested",
      (message: {
        WindowName: string;
        Scale: number;
        ExtraDataJson?: string | null;
      }) => {
        let extraData: unknown;

        if (message.ExtraDataJson) {
          try {
            extraData = JSON.parse(message.ExtraDataJson);
          } catch (error) {
            console.error(
              "[SignalR] failed to parse OpenWindow extra data",
              error,
            );
          }
        }

        handleServerMessage({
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
        Steps: Array<{
          StepId: number;
          Current: number;
          Max: number;
          IsActive: boolean;
        }>;
      }) => {
        handleServerMessage({
          Type: MessageType.UpdateQuestProgress,
          Data: {
            questId: message.QuestId,
            currentStepId: message.CurrentStepId,
            activeStepIds: message.ActiveStepIds,
            isComplete: message.IsComplete,
            steps: (message.Steps ?? []).map((step) => ({
              stepId: step.StepId,
              current: step.Current,
              max: step.Max,
              isActive: step.IsActive,
            })),
          },
        });
      },
    );

    connection.on("ServerMessage", (messageJson: string) => {
      try {
        handleServerMessage(JSON.parse(messageJson));
      } catch (error) {
        console.error("[SignalR] failed to parse server message", error);
      }
    });

    return connection;
  }
}

export const signalRService = new SignalRService();
