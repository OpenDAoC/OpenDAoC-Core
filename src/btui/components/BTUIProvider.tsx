import { useEffect } from "react";
import { isCefInGame, isTauri } from "../../http/http";
import { websocketService } from "../../services/websocketService";

interface Props {
  children: React.ReactNode;
}
export default function BTUIProvider({ children }: Props) {
  useEffect(() => {
    const connectCefRealtime = () => {
      void websocketService.checkConnected().catch((error) => {
        console.error("[BTUIProvider] CEF realtime connection failed", error);
      });
    };
    const handleStorage = (event: StorageEvent) => {
      if (event.key === "accessToken" && event.newValue) {
        connectCefRealtime();
      }
    };

    if (isCefInGame) {
      document.body.classList.remove("is-web");
      document.body.classList.add("is-cef-ingame");
      const launcherControlsWindows =
        new URLSearchParams(window.location.search).get("btuiController") ===
        "launcher";
      if (!launcherControlsWindows) {
        connectCefRealtime();
        window.addEventListener("storage", handleStorage);
      }
    } else if (!isTauri) {
      document.body.classList.add("is-web");
    }

    return () => {
      window.removeEventListener("storage", handleStorage);
      document.body.classList.remove("is-cef-ingame");
    };
  }, []);
  return (
    <div className="text-white">
      <div className=" ">{children}</div>
    </div>
  );
}
