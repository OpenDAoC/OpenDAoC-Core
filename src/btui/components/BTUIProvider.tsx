import { useEffect } from "react";
import { isCefInGame, isTauri } from "../../http/http";
import { signalRService } from "../../services/signalRService";
import { handleServerMessage } from "../../services/serverMessageRouter";
import {
  type CefRealtimeCommandName,
  subscribeCefServerMessages,
} from "../../services/cefRealtimeBridge";
import { listen } from "../../runtime";

interface Props {
  children: React.ReactNode;
}
export default function BTUIProvider({ children }: Props) {
  useEffect(() => {
    let unsubscribeCefMessages: (() => void) | undefined;
    let unsubscribeCefCommands: (() => void) | undefined;
    let cancelled = false;
    if (isCefInGame) {
      document.body.classList.remove("is-web");
      document.body.classList.add("is-cef-ingame");
      unsubscribeCefMessages = subscribeCefServerMessages((message) => {
        handleServerMessage(message, {
          relayToCefWindows: false,
          executeGlobalActions: false,
        });
      });
    } else if (isTauri) {
      void listen<{ command: CefRealtimeCommandName; payload?: unknown }>(
        "cef-realtime-command",
        (event) => {
          void signalRService
            .executeRelayedCommand(event.payload.command, event.payload.payload)
            .catch((error) =>
              console.error("[BTUIProvider] CEF command failed", error),
            );
        },
      ).then((unlisten) => {
        if (cancelled) unlisten();
        else unsubscribeCefCommands = unlisten;
      });
    } else if (!isTauri) {
      document.body.classList.add("is-web");
    }

    return () => {
      cancelled = true;
      unsubscribeCefMessages?.();
      unsubscribeCefCommands?.();
      document.body.classList.remove("is-cef-ingame");
    };
  }, []);
  return (
    <div className="text-white">
      <div className=" ">{children}</div>
    </div>
  );
}
