import { invoke } from "@tauri-apps/api/core";
import { useQuery } from "@tanstack/react-query";
import { useEffect, useMemo, useRef, useState } from "react";
import BTUIWindow from "../components/BTUIWindow";
import DAoCButton from "../components/DAoCButton";
import { getAvailableCommands, type CommandInfo } from "../api/commands";
import { isTauri } from "../../http/http";
import { WindowType } from "../../util";
import "./../shared.css";

const SIZE = {
  Width: 850,
  Height: 580,
};

interface CommandSuggestion {
  id: string;
  command: CommandInfo;
  text: string;
  title: string;
  detail: string;
  token: string;
  score: number;
  isUsage: boolean;
}

interface PlaceholderRange {
  label: string;
  start: number;
  end: number;
}

interface CompletionState {
  suggestionId: string;
  ranges: PlaceholderRange[];
  index: number;
}

const stripUsageQuotes = (value: string) =>
  value
    .trim()
    .replace(/^['"]/, "")
    .replace(/['"].*$/, "")
    .trim();

const normalizeCommandText = (value: string) =>
  value.trim().replace(/^&/, "/").replace(/\s+/g, " ");

const getUsageCommandText = (usage: string, fallback: string) => {
  const stripped = stripUsageQuotes(usage);
  const match = stripped.match(/\/[^\s']+(?:\s+[^']*)?/);
  return normalizeCommandText(match?.[0] ?? fallback);
};

const buildCompletionText = (text: string) => {
  const ranges: PlaceholderRange[] = [];
  const normalizedText = normalizeCommandText(text);
  let completionText = "";
  let lastIndex = 0;
  const placeholderPattern = /(<[^>]+>|\[[^\]]+\])/g;
  let match: RegExpExecArray | null;

  while ((match = placeholderPattern.exec(normalizedText)) !== null) {
    const rawPlaceholder = match[0];
    const label = rawPlaceholder.slice(1, -1).trim() || "value";

    completionText += normalizedText.slice(lastIndex, match.index);
    const start = completionText.length;
    completionText += label;
    ranges.push({
      label,
      start,
      end: completionText.length,
    });
    lastIndex = match.index + rawPlaceholder.length;
  }

  completionText += normalizedText.slice(lastIndex);
  return {
    text: completionText,
    ranges,
  };
};

const getToken = (text: string, index: number) =>
  text.split(/\s+/).filter(Boolean)[index] ?? "";

const removePlaceholderMarkers = (value: string) =>
  value.replace(/[<>\[\]]/g, "");

const scoreSuggestion = (
  suggestion: CommandSuggestion,
  query: string,
  activeSuggestionId?: string,
) => {
  if (activeSuggestionId && suggestion.id === activeSuggestionId) {
    return 10_000;
  }

  const q = normalizeCommandText(query.toLowerCase());
  const command = suggestion.command.command.toLowerCase();
  const text = removePlaceholderMarkers(suggestion.text.toLowerCase());
  const haystack = `${suggestion.title} ${suggestion.detail}`.toLowerCase();

  if (!q || q === "/") return suggestion.isUsage ? 20 : 30;
  if (text.startsWith(q)) return 120;
  if (command.startsWith(q)) return 110;
  if (suggestion.token.toLowerCase().startsWith(q.split(/\s+/).pop() ?? q)) {
    return 90;
  }
  if (text.includes(q)) return 70;
  if (haystack.includes(q.replace("/", ""))) return 40;
  return 0;
};

const buildSuggestions = (
  commands: CommandInfo[],
  query: string,
  activeSuggestionId?: string,
) =>
  commands
    .flatMap((command) => {
      const base: CommandSuggestion = {
        id: command.command,
        command,
        text: command.command,
        title: command.command,
        detail: command.description,
        token: command.command,
        score: 0,
        isUsage: false,
      };

      const usages = command.usage.map((usage, index) => {
        const text = getUsageCommandText(usage, command.command);
        return {
          id: `${command.command}:${index}`,
          command,
          text,
          title: text,
          detail: usage,
          token: getToken(text, 1),
          score: 0,
          isUsage: true,
        };
      });

      return [base, ...usages];
    })
    .map((suggestion) => ({
      ...suggestion,
      score: scoreSuggestion(suggestion, query, activeSuggestionId),
    }))
    .filter((suggestion) => suggestion.score > 0)
    .sort((a, b) => {
      if (b.score !== a.score) return b.score - a.score;
      return a.text.localeCompare(b.text);
    })
    .slice(0, 36);

export default function CommandCenter() {
  const inputRef = useRef<HTMLInputElement>(null);
  const [query, setQuery] = useState("/");
  const [selectedIndex, setSelectedIndex] = useState(0);
  const [status, setStatus] = useState("");
  const [completionState, setCompletionState] =
    useState<CompletionState | null>(null);

  const { data, isLoading } = useQuery({
    queryKey: ["availableCommands"],
    queryFn: getAvailableCommands,
    staleTime: 60_000,
  });

  const commands = data?.commands ?? [];
  const suggestions = useMemo(
    () => buildSuggestions(commands, query, completionState?.suggestionId),
    [commands, query, completionState?.suggestionId],
  );
  const selected = suggestions[selectedIndex] ?? suggestions[0];
  const commandCount = commands.length;
  const usageCount = commands.reduce(
    (total, command) => total + command.usage.length,
    0,
  );

  useEffect(() => {
    setSelectedIndex(0);
  }, [query]);

  useEffect(() => {
    inputRef.current?.focus();
  }, []);

  const selectPlaceholder = (range: PlaceholderRange) => {
    requestAnimationFrame(() => {
      inputRef.current?.focus();
      inputRef.current?.setSelectionRange(range.start, range.end);
    });
    setStatus(`Type ${range.label}`);
  };

  const advancePlaceholder = () => {
    if (!completionState || completionState.ranges.length === 0) {
      return false;
    }

    const nextIndex = completionState.index + 1;
    const nextRange = completionState.ranges[nextIndex];

    if (!nextRange) {
      requestAnimationFrame(() => {
        inputRef.current?.focus();
        inputRef.current?.setSelectionRange(query.length, query.length);
      });
      setCompletionState(null);
      setStatus("Ready to send.");
      return true;
    }

    setCompletionState({
      ...completionState,
      index: nextIndex,
    });
    selectPlaceholder(nextRange);
    return true;
  };

  const applyCompletion = (suggestion = selected) => {
    if (!suggestion) return;
    const completion = buildCompletionText(suggestion.text);
    const nextText =
      completion.ranges.length === 0 && !completion.text.endsWith(" ")
        ? `${completion.text} `
        : completion.text;
    setQuery(nextText);

    if (completion.ranges.length > 0) {
      setCompletionState({
        suggestionId: suggestion.id,
        ranges: completion.ranges,
        index: 0,
      });
      selectPlaceholder(completion.ranges[0]);
      return;
    }

    setCompletionState(null);
    requestAnimationFrame(() => {
      inputRef.current?.focus();
      inputRef.current?.setSelectionRange(nextText.length, nextText.length);
    });
  };

  const runCommand = async (suggestion = selected) => {
    const commandText = normalizeCommandText(query.trim() || suggestion?.text);
    if (!commandText || commandText === "/") return;

    if (!isTauri) {
      setStatus(commandText);
      return;
    }

    try {
      await invoke("send_chat_to_game", { message: commandText });
      setStatus(`Sent ${commandText}`);
    } catch (error) {
      setStatus(error instanceof Error ? error.message : String(error));
    }
  };

  const handleKeyDown = (event: React.KeyboardEvent<HTMLInputElement>) => {
    if (event.key === "ArrowDown") {
      event.preventDefault();
      setSelectedIndex((current) =>
        Math.min(current + 1, Math.max(0, suggestions.length - 1)),
      );
      return;
    }

    if (event.key === "ArrowUp") {
      event.preventDefault();
      setSelectedIndex((current) => Math.max(0, current - 1));
      return;
    }

    if (event.key === "Tab") {
      event.preventDefault();
      if (advancePlaceholder()) {
        return;
      }
      applyCompletion();
      return;
    }

    if (event.key === "Enter") {
      event.preventDefault();
      void runCommand();
    }
  };

  return (
    <BTUIWindow
      width={SIZE.Width}
      height={SIZE.Height}
      containerClassName={`bg_craft_enhance w-[${SIZE.Width}px] h-[${SIZE.Height}px]`}
      style={{ width: `${SIZE.Width}px`, height: `${SIZE.Height}px` }}
      type={WindowType.CommandCenter}
      stickyInputFocus
    >
      <div
        className="ysabeau relative h-full w-full select-none overflow-hidden px-[14px] pb-[42px] pl-[11px] pr-[34px] pt-[34px] text-white"
        onMouseDown={() => inputRef.current?.focus()}
      >
        <div className="flex h-full w-full gap-[10px]">
          <div className="h-full w-[512px] border border-neutral-700 bg-black/45 shadow-[inset_0_1px_0_rgba(255,255,255,0.06)]">
            <div className="h-[70px] border-b border-neutral-700 bg-neutral-950/80 px-[12px] py-[10px]">
              <div className="mb-[6px] flex h-[18px] items-center justify-between text-[12px] uppercase text-neutral-400">
                <span>Command Center</span>
                <span>PL {data?.privLevel ?? "-"}</span>
              </div>
              <input
                ref={inputRef}
                value={query}
                onChange={(event) => {
                  setQuery(event.currentTarget.value);
                  setCompletionState(null);
                }}
                onKeyDown={handleKeyDown}
                className="h-[30px] w-full border border-neutral-600 bg-black px-[10px] font-mono text-[16px] text-neutral-100 outline-none focus:border-slate-300"
                spellCheck={false}
              />
            </div>

            <div className="h-[430px] overflow-hidden">
              {isLoading ? (
                <div className="flex h-full items-center justify-center text-[14px] text-neutral-400">
                  Loading commands...
                </div>
              ) : (
                suggestions.slice(0, 14).map((suggestion, index) => (
                  <button
                    key={suggestion.id}
                    onMouseEnter={() => setSelectedIndex(index)}
                    onClick={() => applyCompletion(suggestion)}
                    className={`flex h-[30px] w-full items-center border-b border-neutral-800 px-[10px] text-left ${
                      index === selectedIndex
                        ? "bg-slate-700/55 text-white"
                        : "bg-transparent text-neutral-300 hover:bg-neutral-800/65"
                    }`}
                  >
                    <span className="w-[230px] truncate font-mono text-[13px]">
                      {suggestion.title}
                    </span>
                    <span className="min-w-0 flex-1 truncate text-[12px] text-neutral-400">
                      {suggestion.detail}
                    </span>
                  </button>
                ))
              )}
            </div>
          </div>

          <div className="h-full w-[283px] border border-neutral-700 bg-neutral-950/70">
            <div className="h-[36px] border-b border-neutral-700 px-[10px] py-[8px] text-[13px] uppercase text-neutral-300">
              Selected Command
            </div>
            <div className="h-[336px] overflow-hidden px-[12px] py-[10px]">
              {selected ? (
                <>
                  <div className="mb-[8px] font-mono text-[17px] text-slate-100">
                    {selected.text}
                  </div>
                  <div className="mb-[12px] text-[13px] leading-[18px] text-neutral-300">
                    {selected.command.description}
                  </div>
                  <div className="mb-[6px] text-[12px] uppercase text-neutral-500">
                    Usage
                  </div>
                  <div className="h-[204px] overflow-hidden border border-neutral-800 bg-black/35">
                    {selected.command.usage.slice(0, 8).map((usage) => (
                      <button
                        key={usage}
                        onClick={() =>
                          applyCompletion({
                            ...selected,
                            text: getUsageCommandText(
                              usage,
                              selected.command.command,
                            ),
                          })
                        }
                        className="block h-[25px] w-full truncate border-b border-neutral-900 px-[8px] text-left font-mono text-[11px] text-neutral-400 hover:bg-neutral-800 hover:text-neutral-100"
                      >
                        {usage}
                      </button>
                    ))}
                  </div>
                </>
              ) : (
                <div className="text-[13px] text-neutral-500">
                  No matching command.
                </div>
              )}
            </div>
            <div className="border-t border-neutral-700 px-[10px] py-[8px]">
              <div className="mb-[8px] flex justify-between text-[12px] text-neutral-500">
                <span>{commandCount} commands</span>
                <span>{usageCount} forms</span>
              </div>
              <div className="flex gap-[7px]">
                <DAoCButton
                  onClick={() => applyCompletion()}
                  className="h-[27px] w-[105px] text-[13px]"
                >
                  Complete
                </DAoCButton>
                <DAoCButton
                  onClick={() => void runCommand()}
                  className="h-[27px] w-[105px] text-[13px]"
                >
                  Send
                </DAoCButton>
              </div>
              <div className="mt-[7px] h-[18px] truncate text-[12px] text-neutral-500">
                {status || "Tab completes. Enter sends."}
              </div>
            </div>
          </div>
        </div>
      </div>
    </BTUIWindow>
  );
}
