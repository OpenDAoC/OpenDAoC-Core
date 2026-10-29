import { useCallback, useRef, useState } from "react";
import { httpGet, httpPost } from "../http/http";
import { useSettingsRefresh } from "./refresh";
import { SettingRow, SettingsSelect, SettingsText } from "./skin";

const modes = [
  { value: "global", label: "Global" },
  { value: "pvp", label: "PvP zones only" },
  { value: "zone", label: "Current zone only" },
  { value: "off", label: "Off" },
] as const;

const validMode = (mode: unknown): mode is string =>
  modes.some((option) => option.value === mode);

export function KillSpamSetting() {
  const [mode, setMode] = useState("global");
  const [loaded, setLoaded] = useState(false);
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState("");
  const request = useRef(0);
  const writing = useRef(false);

  const load = useCallback(() => {
    if (writing.current) return;
    const id = ++request.current;
    setLoaded(false);
    setError("");
    httpGet("account/killspam")
      .then((response) => {
        if (id !== request.current) return;
        if (!response?.success || !validMode(response.mode)) {
          setError(
            response?.error || "Could not load frontier kill spam setting.",
          );
          return;
        }
        setMode(response.mode);
        setLoaded(true);
      })
      .catch(() => {
        if (id === request.current)
          setError("Could not load frontier kill spam setting.");
      });
  }, []);

  useSettingsRefresh(load);

  const save = async (next: string) => {
    if (writing.current || !loaded || !validMode(next)) return;
    writing.current = true;
    ++request.current;
    setSaving(true);
    setError("");
    try {
      const response = await httpPost("account/killspam", { mode: next });
      if (!response?.success || !validMode(response.mode)) {
        setError(
          response?.error || "Could not save frontier kill spam setting.",
        );
        return;
      }
      setMode(response.mode);
    } catch {
      setError("Could not save frontier kill spam setting.");
    } finally {
      writing.current = false;
      setSaving(false);
    }
  };

  return (
    <>
      <SettingRow
        title="Frontier kill spam"
        description="Receive frontier kill messages everywhere, in PvP zones, in your current zone, or turn them off. Applies immediately to all characters on this account. Your own kill and death messages still appear. You can also use /killspam in game."
        control={
          <fieldset
            disabled={!loaded || saving}
            className="min-w-0 border-0 p-0 m-0"
          >
            <SettingsSelect
              value={mode}
              options={modes}
              ariaLabel="Frontier kill spam"
              onChange={(next) => void save(next)}
            />
          </fieldset>
        }
      />
      {error && <SettingsText tone="danger">{error}</SettingsText>}
    </>
  );
}
