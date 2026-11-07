import { useEffect, useState } from "react";
import { httpGet, httpPost } from "../../http/http";
import { useCharacterChange } from "../hooks/useCharacterChange";

const SECTION_CLASS = "ysabeauBold text-base text-btgold";

interface Title {
  type: string;
  description: string;
  value: string;
}

interface TitlesResponse {
  success: boolean;
  current: string | null;
  forced: boolean;
  titles: Title[];
  error?: string;
}

/** The titles the character has earned; clicking one shows it over the character's head (as /settitle). */
export default function TitlesTab() {
  const [data, setData] = useState<TitlesResponse | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  const load = () => {
    httpGet(`character-titles`)
      .then((response: TitlesResponse) => {
        if (response?.success) {
          setData(response);
          setError(null);
        } else setError(response?.error ?? "Could not read your titles.");
      })
      .catch(() => setError("Could not read your titles."));
  };
  useEffect(load, []);
  useCharacterChange(load);

  const choose = async (type: string | null) => {
    if (busy || !data || data.forced || type === data.current) return;
    setBusy(true);
    try {
      const response: TitlesResponse = await httpPost(`character-title`, { type: type ?? "" });
      if (response?.success) {
        setData(response);
        setError(null);
      } else setError(response?.error ?? "Could not change your title.");
    } finally {
      setBusy(false);
    }
  };

  const row = (key: string, type: string | null, label: string, value?: string) => {
    const selected = (data?.current ?? null) === type;
    return (
      <button
        key={key}
        type="button"
        disabled={busy || data?.forced}
        onClick={() => void choose(type)}
        className={`flex h-[32px] w-full items-center gap-3 border px-[8px] text-left text-sm outline-none ${
          selected
            ? "border-neutral-400/70 bg-neutral-800/80 text-white"
            : "border-transparent text-neutral-300 hover:bg-neutral-800/50"
        }`}
      >
        <span
          className={`h-[10px] w-[10px] shrink-0 rounded-full border ${
            selected ? "border-neutral-200 bg-neutral-200" : "border-neutral-500"
          }`}
        />
        <span className="min-w-0 flex-1 truncate">{label}</span>
        {value && value !== label && (
          <span className="max-w-[45%] shrink-0 truncate text-[13px] text-neutral-500">{value}</span>
        )}
      </button>
    );
  };

  return (
    <div className="flex h-full min-h-0 flex-col">
      <div className="mb-[6px] flex h-[28px] shrink-0 items-center justify-between border-b border-neutral-700/55 px-[2px]">
        <span className={SECTION_CLASS}>Titles</span>
        <span className="text-[13px] text-neutral-400">
          {data ? data.titles.filter((t) => t.description?.trim() && !t.type.endsWith(".ClearTitle")).length : ""}
        </span>
      </div>
      {data?.forced && (
        <div className="mb-[6px] px-[2px] text-[13px] text-yellow-300">
          Your current title is set for you and cannot be changed right now.
        </div>
      )}
      {error && <div className="mb-[6px] px-[2px] text-[13px] text-yellow-300">{error}</div>}
      <div className="min-h-0 flex-1 overflow-y-auto pr-1" style={{ scrollbarGutter: "stable" }}>
        {!data && !error && <div className="px-[2px] py-2 text-sm text-neutral-500">Loading...</div>}
        {data && (
          <div className="grid grid-cols-2 gap-x-[16px]">
            {row("none", null, "No title")}
            {data.titles
              // the server's own "no title" entry and titles with nothing to show
              .filter((t) => t.description?.trim() && !t.type.endsWith(".ClearTitle"))
              .map((t) => row(t.type, t.type, t.description, t.value))}
          </div>
        )}
      </div>
    </div>
  );
}
