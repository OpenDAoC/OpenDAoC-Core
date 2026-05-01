import { useEffect, useState } from "react";
import { getCurrentWebviewWindow } from "@tauri-apps/api/webviewWindow";
import BTUIWindow from "../components/BTUIWindow";
import BTForm, {
  BTFormDefinition,
  BTFormSubmitPayload,
} from "../components/BTForm";
import { usePlayerInfo } from "../components/PlayerInfoProvider";
import { signalRService } from "../../services/signalRService";
import { WindowType } from "../../util";
import "../shared.css";

const SIZE = {
  Width: 520,
  Height: 430,
};

function readExtraData(): BTFormDefinition | null {
  try {
    const raw = localStorage.getItem("WindowExtraData");
    return raw ? JSON.parse(raw) : null;
  } catch {
    return null;
  }
}

const fallbackForm: BTFormDefinition = {
  id: "empty",
  title: "Form",
  text: "No form data was provided.",
  buttons: [{ id: "close", type: "button", label: "Close", action: "close" }],
};

export default function BTFormWindow() {
  const { authStatus } = usePlayerInfo();
  const [form, setForm] = useState<BTFormDefinition>(
    readExtraData() ?? fallbackForm,
  );
  const [busy, setBusy] = useState(false);

  useEffect(() => {
    const applyExtraData = (event?: Event) => {
      const detail = (event as CustomEvent<BTFormDefinition | undefined>)
        ?.detail;
      setForm(detail || readExtraData() || fallbackForm);
    };

    window.addEventListener("btui-window-extra-data", applyExtraData);
    return () =>
      window.removeEventListener("btui-window-extra-data", applyExtraData);
  }, []);

  const submit = async (payload: BTFormSubmitPayload) => {
    setBusy(true);
    try {
      await signalRService.submitDialogResponse({
        type: "BTForm",
        ...payload,
      });

      if (payload.action === "close") {
        await getCurrentWebviewWindow().hide();
      }
    } finally {
      setBusy(false);
    }
  };

  return (
    <BTUIWindow
      authStatus={authStatus}
      width={SIZE.Width}
      height={SIZE.Height}
      type={WindowType.BTForm}
      containerClassName={`bg_152p w-[${SIZE.Width}px] h-[${SIZE.Height}px]`}
    >
      <div className="h-full w-full select-none overflow-hidden pl-[10px] pr-[33px] pt-[35px] text-white">
        <div className="h-[382px] w-[477px] bg-black/35">
          <BTForm form={form} onSubmit={submit} disabled={busy} />
        </div>
      </div>
    </BTUIWindow>
  );
}
