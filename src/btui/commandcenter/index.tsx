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

interface CommandParameter {
  label: string;
  optional: boolean;
}

interface CommandSuggestion {
  id: string;
  command: CommandInfo;
  text: string;
  title: string;
  detail: string;
  token: string;
  parameters: CommandParameter[];
  score: number;
  isUsage: boolean;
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

const getActionText = (text: string) =>
  normalizeCommandText(text)
    .replace(/\s*(?:<[^>]+>|\[[^\]]+\])\s*/g, " ")
    .trim();

const getParameters = (text: string): CommandParameter[] => {
  const matches = normalizeCommandText(text).matchAll(/(<[^>]+>|\[[^\]]+\])/g);

  return Array.from(matches, (match) => {
    const marker = match[0];
    return {
      label: marker.slice(1, -1).trim() || "value",
      optional: marker.startsWith("["),
    };
  });
};

const getToken = (text: string, index: number) =>
  text.split(/\s+/).filter(Boolean)[index] ?? "";

const removePlaceholderMarkers = (value: string) =>
  value.replace(/[<>\[\]]/g, "");

const scoreSuggestion = (suggestion: CommandSuggestion, query: string) => {
  const q = normalizeCommandText(query.toLowerCase());
  const command = suggestion.command.command.toLowerCase();
  const text = removePlaceholderMarkers(suggestion.text.toLowerCase());
  const action = getActionText(text);
  const haystack =
    `${suggestion.title} ${suggestion.detail} ${suggestion.parameters
      .map((param) => param.label)
      .join(" ")}`.toLowerCase();

  if (!q || q === "/") return suggestion.isUsage ? 20 : 30;
  if (action.startsWith(q)) return 150;
  if (text.startsWith(q)) return 140;
  if (command.startsWith(q)) return 120;
  if (suggestion.token.toLowerCase().startsWith(q.split(/\s+/).pop() ?? q)) {
    return 95;
  }
  if (action.includes(q) || text.includes(q)) return 75;
  if (haystack.includes(q.replace("/", ""))) return 40;
  return 0;
};

const buildSuggestions = (commands: CommandInfo[], query: string) =>
  commands
    .flatMap((command) => {
      const base: CommandSuggestion = {
        id: command.command,
        command,
        text: command.command,
        title: command.command,
        detail: command.description,
        token: command.command,
        parameters: [],
        score: 0,
        isUsage: false,
      };

      const usages = command.usage.map((usage, index) => {
        const text = getUsageCommandText(usage, command.command);
        return {
          id: `${command.command}:${index}`,
          command,
          text,
          title: getActionText(text),
          detail: usage,
          token: getToken(text, 1),
          parameters: getParameters(text),
          score: 0,
          isUsage: true,
        };
      });

      return [base, ...usages];
    })
    .map((suggestion) => ({
      ...suggestion,
      score: scoreSuggestion(suggestion, query),
    }))
    .filter((suggestion) => suggestion.score > 0)
    .sort((a, b) => {
      if (b.score !== a.score) return b.score - a.score;
      return a.title.localeCompare(b.title);
    })
    .slice(0, 36);

const buildCommand = (action: CommandSuggestion, values: string[]) => {
  const parts = [getActionText(action.text)];

  for (const [index, parameter] of action.parameters.entries()) {
    const value = values[index]?.trim() ?? "";
    if (!value && parameter.optional) continue;
    parts.push(value || parameter.label);
  }

  return normalizeCommandText(parts.join(" "));
};

export default function CommandCenter() {
  const searchRef = useRef<HTMLInputElement>(null);
  const parameterRefs = useRef<Array<HTMLInputElement | null>>([]);
  const [query, setQuery] = useState("/");
  const [selectedIndex, setSelectedIndex] = useState(0);
  const [activeAction, setActiveAction] = useState<CommandSuggestion | null>(
    null,
  );
  const [parameterValues, setParameterValues] = useState<string[]>([]);
  const [status, setStatus] = useState("");

  const { data, isLoading } = useQuery({
    queryKey: ["availableCommands"],
    queryFn: getAvailableCommands,
    staleTime: 60_000,
  });

  const commands = data?.commands ?? [];
  const suggestions = useMemo(
    () => buildSuggestions(commands, query),
    [commands, query],
  );
  const selected = suggestions[selectedIndex] ?? suggestions[0];
  const commandCount = commands.length;
  const usageCount = commands.reduce(
    (total, command) => total + command.usage.length,
    0,
  );
  const previewCommand = activeAction
    ? buildCommand(activeAction, parameterValues)
    : "";

  useEffect(() => {
    setSelectedIndex(0);
  }, [query]);

  useEffect(() => {
    searchRef.current?.focus();
  }, []);

  const focusParameter = (index = 0) => {
    requestAnimationFrame(() => {
      parameterRefs.current[index]?.focus();
      parameterRefs.current[index]?.select();
    });
  };

  const openAction = (suggestion = selected) => {
    if (!suggestion) return;

    const action = suggestion.isUsage
      ? suggestion
      : {
          ...suggestion,
          title: getActionText(suggestion.text),
          parameters: getParameters(suggestion.text),
        };

    setActiveAction(action);
    setQuery(getActionText(action.text));
    setParameterValues([]);
    setStatus(
      action.parameters.length > 0
        ? `Fill ${action.parameters[0].label}`
        : "Ready to send.",
    );

    if (action.parameters.length > 0) {
      focusParameter(0);
      return;
    }

    requestAnimationFrame(() => searchRef.current?.focus());
  };

  const resetAction = () => {
    setActiveAction(null);
    setParameterValues([]);
    requestAnimationFrame(() => searchRef.current?.focus());
  };

  const sendCommand = async (commandText: string) => {
    const normalized = normalizeCommandText(commandText.trim());
    if (!normalized || normalized === "/") return;

    if (!isTauri) {
      setStatus(normalized);
      return;
    }

    try {
      await invoke("send_chat_to_game", { message: normalized });
      setStatus(`Sent ${normalized}`);
      resetAction();
      setQuery("/");
    } catch (error) {
      setStatus(error instanceof Error ? error.message : String(error));
    }
  };

  const runActiveAction = () => {
    if (!activeAction) {
      openAction();
      return;
    }

    const missing = activeAction.parameters.find(
      (parameter) =>
        !parameter.optional &&
        !parameterValues[activeAction.parameters.indexOf(parameter)]?.trim(),
    );

    if (missing) {
      const index = activeAction.parameters.indexOf(missing);
      setStatus(`Fill ${missing.label}`);
      focusParameter(index);
      return;
    }

    void sendCommand(previewCommand);
  };

  const handleSearchKeyDown = (
    event: React.KeyboardEvent<HTMLInputElement>,
  ) => {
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
      openAction();
      return;
    }

    if (event.key === "Enter") {
      event.preventDefault();
      openAction();
    }
  };

  const handleParameterKeyDown = (
    event: React.KeyboardEvent<HTMLInputElement>,
    index: number,
  ) => {
    if (!activeAction) return;

    if (event.key === "Escape") {
      event.preventDefault();
      resetAction();
      return;
    }

    if (event.key === "Tab") {
      event.preventDefault();
      const nextIndex = event.shiftKey ? index - 1 : index + 1;
      if (nextIndex >= 0 && nextIndex < activeAction.parameters.length) {
        focusParameter(nextIndex);
      }
      return;
    }

    if (event.key === "Enter") {
      event.preventDefault();
      if (index < activeAction.parameters.length - 1) {
        focusParameter(index + 1);
        return;
      }
      runActiveAction();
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
        onMouseDown={(event) => {
          if (event.target === event.currentTarget) searchRef.current?.focus();
        }}
      >
        <div className="flex h-full w-full gap-[10px]">
          <div className="h-full w-[512px] border border-neutral-700 bg-black/45 shadow-[inset_0_1px_0_rgba(255,255,255,0.06)]">
            <div className="h-[70px] border-b border-neutral-700 bg-neutral-950/80 px-[12px] py-[10px]">
              <div className="mb-[6px] flex h-[18px] items-center justify-between text-[12px] uppercase text-neutral-400">
                <span>Command Center</span>
                <span>PL {data?.privLevel ?? "-"}</span>
              </div>
              <input
                ref={searchRef}
                value={query}
                onChange={(event) => {
                  setQuery(event.currentTarget.value);
                  setActiveAction(null);
                  setParameterValues([]);
                }}
                onKeyDown={handleSearchKeyDown}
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
                    onClick={() => openAction(suggestion)}
                    className={`flex h-[30px] w-full items-center border-b border-neutral-800 px-[10px] text-left ${
                      index === selectedIndex
                        ? "bg-slate-700/55 text-white"
                        : "bg-transparent text-neutral-300 hover:bg-neutral-800/65"
                    }`}
                  >
                    <span className="w-[220px] truncate font-mono text-[13px]">
                      {suggestion.title}
                    </span>
                    <span className="w-[92px] truncate text-[12px] text-neutral-500">
                      {suggestion.parameters.length === 0
                        ? "No inputs"
                        : `${suggestion.parameters.length} input${
                            suggestion.parameters.length === 1 ? "" : "s"
                          }`}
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
              {activeAction ? "Action" : "Selected Action"}
            </div>
            <div className="h-[336px] overflow-hidden px-[12px] py-[10px]">
              {activeAction ? (
                <>
                  <div className="mb-[7px] truncate font-mono text-[17px] text-slate-100">
                    {activeAction.title}
                  </div>
                  <div className="mb-[9px] h-[36px] overflow-hidden text-[13px] leading-[18px] text-neutral-300">
                    {activeAction.command.description}
                  </div>
                  <div className="mb-[7px] text-[12px] uppercase text-neutral-500">
                    Inputs
                  </div>
                  <div className="h-[178px] overflow-y-auto border border-neutral-800 bg-black/35 px-[8px] py-[8px]">
                    {activeAction.parameters.length === 0 ? (
                      <div className="pt-[54px] text-center text-[12px] text-neutral-500">
                        This action has no inputs.
                      </div>
                    ) : (
                      activeAction.parameters.map((parameter, index) => (
                        <label
                          key={`${parameter.label}:${index}`}
                          className="mb-[8px] block h-[44px]"
                        >
                          <span className="mb-[3px] flex h-[14px] items-center justify-between text-[11px] uppercase text-neutral-500">
                            <span className="truncate">{parameter.label}</span>
                            <span>
                              {parameter.optional ? "Optional" : "Required"}
                            </span>
                          </span>
                          <input
                            ref={(element) => {
                              parameterRefs.current[index] = element;
                            }}
                            value={parameterValues[index] ?? ""}
                            onChange={(event) =>
                              setParameterValues((current) => {
                                const next = [...current];
                                next[index] = event.currentTarget.value;
                                return next;
                              })
                            }
                            onKeyDown={(event) =>
                              handleParameterKeyDown(event, index)
                            }
                            className="h-[25px] w-full border border-neutral-700 bg-black px-[8px] font-mono text-[13px] text-neutral-100 outline-none focus:border-slate-300"
                            spellCheck={false}
                          />
                        </label>
                      ))
                    )}
                  </div>
                  <div className="mt-[8px] text-[12px] uppercase text-neutral-500">
                    Preview
                  </div>
                  <div className="mt-[4px] h-[42px] overflow-hidden border border-neutral-800 bg-black/45 px-[8px] py-[6px] font-mono text-[12px] leading-[15px] text-neutral-300">
                    {previewCommand}
                  </div>
                </>
              ) : selected ? (
                <>
                  <div className="mb-[8px] truncate font-mono text-[17px] text-slate-100">
                    {selected.title}
                  </div>
                  <div className="mb-[12px] h-[54px] overflow-hidden text-[13px] leading-[18px] text-neutral-300">
                    {selected.command.description}
                  </div>
                  <div className="mb-[6px] text-[12px] uppercase text-neutral-500">
                    Usage
                  </div>
                  <div className="h-[204px] overflow-hidden border border-neutral-800 bg-black/35">
                    {selected.command.usage.slice(0, 8).map((usage) => {
                      const text = getUsageCommandText(
                        usage,
                        selected.command.command,
                      );
                      return (
                        <button
                          key={usage}
                          onClick={() =>
                            openAction({
                              ...selected,
                              id: `${selected.command.command}:${usage}`,
                              text,
                              title: getActionText(text),
                              detail: usage,
                              parameters: getParameters(text),
                              isUsage: true,
                            })
                          }
                          className="block h-[25px] w-full truncate border-b border-neutral-900 px-[8px] text-left font-mono text-[11px] text-neutral-400 hover:bg-neutral-800 hover:text-neutral-100"
                        >
                          {usage}
                        </button>
                      );
                    })}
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
                  onClick={() => openAction()}
                  className="h-[27px] w-[105px] text-[13px]"
                >
                  Open
                </DAoCButton>
                <DAoCButton
                  onClick={runActiveAction}
                  className="h-[27px] w-[105px] text-[13px]"
                >
                  Send
                </DAoCButton>
              </div>
              <div className="mt-[7px] h-[18px] truncate text-[12px] text-neutral-500">
                {status || "Tab opens action. Enter sends."}
              </div>
            </div>
          </div>
        </div>
      </div>
    </BTUIWindow>
  );
}
