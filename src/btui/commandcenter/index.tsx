import { useQuery } from "@tanstack/react-query";
import { invoke } from "@tauri-apps/api/core";
import { getCurrentWebviewWindow } from "@tauri-apps/api/webviewWindow";
import { useCallback, useEffect, useMemo, useRef, useState } from "react";
import BTUIWindow from "../components/BTUIWindow";
import { getAvailableCommands, type CommandInfo } from "../api/commands";
import { isTauri } from "../../http/http";
import { WindowType } from "../../util";
import { useListen } from "../../hooks/useListen";
import { MessageType } from "../../websockets/MessageType";
import { signalRService } from "../../services/signalRService";
import "./../shared.css";

const SIZE = {
  Width: 595,
  Height: 406,
};

interface CommandParameter {
  label: string;
  optional: boolean;
}

interface CommandAction {
  id: string;
  command: CommandInfo;
  commandText: string;
  actionText: string;
  title: string;
  subtitle: string;
  parameters: CommandParameter[];
  order: number;
  score: number;
}

interface CommandGroup {
  id: string;
  command: CommandInfo;
  actions: CommandAction[];
  title: string;
  subtitle: string;
  order: number;
  score: number;
}

interface CommandOutputMessage {
  id: string;
  message: string;
  severity: string;
  timestamp: string;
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
      optional: false,
    };
  });
};

const prettyTitle = (value: string) =>
  value
    .replace(/^\//, "")
    .split(/\s+/)
    .filter(Boolean)
    .map((part) => part.charAt(0).toUpperCase() + part.slice(1))
    .join(" ");

const getActionTitle = (action: CommandAction) => {
  const commandPrefix = normalizeCommandText(
    action.command.command,
  ).toLowerCase();
  const actionText = action.actionText.toLowerCase();

  if (actionText === commandPrefix) return "Run Command";
  if (actionText.startsWith(`${commandPrefix} `)) {
    return prettyTitle(action.actionText.slice(commandPrefix.length).trim());
  }

  return action.title;
};

const scoreCommandGroup = (group: CommandGroup, query: string) => {
  const q = normalizeCommandText(query.toLowerCase()).replace(/^\//, "");
  const command = normalizeCommandText(group.command.command).toLowerCase();
  const commandName = command.replace(/^\//, "");
  const haystack =
    `${group.title} ${group.subtitle} ${commandName}`.toLowerCase();

  if (!q) return 20;
  if (commandName === q || command === `/${q}`) return 220;
  if (commandName.startsWith(q)) return 190;
  if (haystack.includes(q)) return 70;
  return 0;
};

const scoreAction = (action: CommandAction, query: string) => {
  const q = normalizeCommandText(query.toLowerCase()).replace(/^\//, "");
  const actionTitle = getActionTitle(action).toLowerCase();
  const actionText = action.actionText
    .toLowerCase()
    .replace(normalizeCommandText(action.command.command).toLowerCase(), "")
    .replace(/[<>\[\]]/g, "")
    .trim();
  const haystack = `${actionTitle} ${actionText} ${action.parameters
    .map((param) => param.label)
    .join(" ")}`.toLowerCase();

  if (!q) return 20;
  if (actionTitle === q || actionText === q) return 220;
  if (actionTitle.startsWith(q) || actionText.startsWith(q)) return 190;
  if (haystack.includes(q)) return 85;
  return 0;
};

const buildCommandGroups = (
  commands: CommandInfo[],
  query: string,
): CommandGroup[] =>
  commands
    .map((command, commandIndex) => {
      const usageLines =
        command.usage.length > 0 ? command.usage : [command.command];
      const actions = usageLines.map((usage, index) => {
        const commandText = getUsageCommandText(usage, command.command);
        const actionText = getActionText(commandText);
        return {
          id: `${command.command}:${index}:${commandText}`,
          command,
          commandText,
          actionText,
          title: prettyTitle(actionText),
          subtitle: command.description || usage,
          parameters: getParameters(commandText),
          order: commandIndex * 1000 + index,
          score: 0,
        };
      });

      const commandText = normalizeCommandText(command.command);
      const group: CommandGroup = {
        id: commandText,
        command,
        actions,
        title: prettyTitle(commandText),
        subtitle: command.description || `${actions.length} actions`,
        order: commandIndex,
        score: 0,
      };

      return {
        ...group,
        score: scoreCommandGroup(group, query),
      };
    })
    .filter((group) => group.score > 0)
    .sort((a, b) => {
      if (b.score !== a.score) return b.score - a.score;
      return a.order - b.order;
    });

const filterActions = (actions: CommandAction[], query: string) =>
  actions
    .map((action) => ({
      ...action,
      title: getActionTitle(action),
      score: scoreAction(action, query),
    }))
    .filter((action) => !query.trim() || action.score > 0)
    .sort((a, b) => {
      if (b.score !== a.score) return b.score - a.score;
      return a.order - b.order;
    });

const buildCommand = (action: CommandAction, values: string[]) => {
  const parts = [action.actionText];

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
  const [actionQuery, setActionQuery] = useState("");
  const [selectedIndex, setSelectedIndex] = useState(0);
  const [selectedCommandId, setSelectedCommandId] = useState<string | null>(
    null,
  );
  const [activeActionId, setActiveActionId] = useState<string | null>(null);
  const [parameterValues, setParameterValues] = useState<string[]>([]);
  const [status, setStatus] = useState("");
  const [outputMessages, setOutputMessages] = useState<CommandOutputMessage[]>(
    [],
  );

  const { data, isLoading } = useQuery({
    queryKey: ["availableCommands"],
    queryFn: getAvailableCommands,
    staleTime: 60_000,
  });

  const liveCommands = data?.commands ?? [];
  const commands = liveCommands;
  const commandGroups = useMemo(
    () => buildCommandGroups(commands, query),
    [commands, query],
  );
  const selectedCommand =
    commandGroups.find((command) => command.id === selectedCommandId) ??
    (selectedCommandId
      ? null
      : (commandGroups[selectedIndex] ?? commandGroups[0]));
  const actions = useMemo(
    () => filterActions(selectedCommand?.actions ?? [], actionQuery),
    [selectedCommand?.actions, actionQuery],
  );
  const selected = selectedCommandId
    ? (actions[selectedIndex] ?? actions[0])
    : null;
  const activeAction =
    (selectedCommand?.actions ?? []).find(
      (action) => action.id === activeActionId,
    ) ?? (activeActionId ? selected : null);
  const previewCommand = activeAction
    ? buildCommand(activeAction, parameterValues)
    : (selected?.commandText ?? selectedCommand?.command.command ?? "");
  const commandCount = commands.length;
  const actionCount = commands.reduce(
    (total, command) => total + Math.max(1, command.usage.length),
    0,
  );

  useEffect(() => {
    setSelectedIndex(0);
  }, [query, actionQuery, selectedCommandId]);

  useEffect(() => {
    searchRef.current?.focus();
  }, []);

  useEffect(() => {
    void signalRService.setWindowOpen("CommandCenter", true).catch(() => {});
    return () => {
      void signalRService.setWindowOpen("CommandCenter", false).catch(() => {});
    };
  }, []);

  useListen("btwebsocketmessage", (event) => {
    const message = event?.payload;
    if (message?.Type !== MessageType.CommandCenterMessage) {
      return;
    }

    const text = message.Data?.message ?? message.Data?.raw;
    if (!text) {
      return;
    }

    setOutputMessages((current) =>
      [
        ...current,
        {
          id: `${Date.now()}:${current.length}`,
          message: text,
          severity: message.Data?.severity ?? "info",
          timestamp: message.Data?.timestamp ?? new Date().toISOString(),
        },
      ].slice(-6),
    );
    setStatus(text);
  });

  useEffect(() => {
    if (!activeActionId) return;
    const stillExists = (selectedCommand?.actions ?? []).some(
      (action) => action.id === activeActionId,
    );
    if (!stillExists) {
      setActiveActionId(null);
      setParameterValues([]);
    }
  }, [selectedCommand?.actions, activeActionId]);

  const focusParameter = (index = 0) => {
    requestAnimationFrame(() => {
      if (isTauri) {
        void invoke("set_btui_input_focus", { focused: true });
      }
      parameterRefs.current[index]?.focus();
      parameterRefs.current[index]?.select();
    });
  };

  const activateInputMode = () => {
    if (isTauri) {
      void invoke("set_btui_input_focus", { focused: true });
    }
  };

  const focusActiveInput = () => {
    requestAnimationFrame(() => {
      activateInputMode();
      if (activeAction?.parameters.length) {
        const activeParameter = parameterRefs.current.find(
          (element) => element === document.activeElement,
        );
        if (activeParameter) return;

        parameterRefs.current[0]?.focus();
        return;
      }

      searchRef.current?.focus();
    });
  };

  const hideCommandCenter = useCallback(() => {
    if (!isTauri) {
      return;
    }

    const label = getCurrentWebviewWindow().label;
    void invoke("hide_btui_window", { label });
  }, []);

  const openCommand = (command = selectedCommand) => {
    if (!command) return;

    setSelectedCommandId(command.id);
    setActionQuery("");
    setActiveActionId(null);
    setParameterValues([]);
    setStatus(`${command.actions.length} actions`);
    requestAnimationFrame(() => searchRef.current?.focus());
  };

  const openAction = (action = selected) => {
    if (!action) return;

    setActiveActionId(action.id);
    setParameterValues([]);
    setStatus(
      action.parameters.length > 0
        ? `Fill ${action.parameters[0].label}`
        : "Ready",
    );

    if (action.parameters.length > 0) {
      focusParameter(0);
      return;
    }

    requestAnimationFrame(() => searchRef.current?.focus());
  };

  const closeAction = () => {
    setActiveActionId(null);
    setParameterValues([]);
    requestAnimationFrame(() => searchRef.current?.focus());
  };

  const closeCommand = () => {
    setSelectedCommandId(null);
    setActionQuery("");
    setActiveActionId(null);
    setParameterValues([]);
    setStatus("");
    requestAnimationFrame(() => searchRef.current?.focus());
  };

  const sendCommand = async (commandText: string) => {
    const normalized = normalizeCommandText(commandText);
    if (!normalized || normalized === "/") return;

    if (!isTauri) {
      setStatus(`Preview ${normalized}`);
      return;
    }

    try {
      setOutputMessages([]);
      setStatus(`Sent ${normalized}`);
      await signalRService.sendCommandCenterCommand(normalized);
      setStatus(`Sent ${normalized}`);
      setQuery("/");
      setActionQuery("");
      setSelectedCommandId(null);
      closeAction();
    } catch (error) {
      setStatus(error instanceof Error ? error.message : String(error));
    }
  };

  const runAction = () => {
    if (!activeAction) {
      openAction(selected);
      return;
    }

    const missingIndex = activeAction.parameters.findIndex(
      (parameter, index) =>
        !parameter.optional && !parameterValues[index]?.trim(),
    );

    if (missingIndex >= 0) {
      setStatus(`Fill ${activeAction.parameters[missingIndex].label}`);
      focusParameter(missingIndex);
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
        Math.min(
          current + 1,
          Math.max(
            0,
            (selectedCommandId ? actions.length : commandGroups.length) - 1,
          ),
        ),
      );
      return;
    }

    if (event.key === "ArrowUp") {
      event.preventDefault();
      setSelectedIndex((current) => Math.max(0, current - 1));
      return;
    }

    if (event.key === "Escape" && selectedCommandId) {
      event.preventDefault();
      closeCommand();
      return;
    }

    if (event.key === "Tab" || event.key === "Enter") {
      event.preventDefault();
      if (selectedCommandId) {
        if (selected?.parameters.length) {
          openAction(selected);
        } else if (selected) {
          void sendCommand(selected.actionText);
        }
      } else {
        openCommand(selectedCommand);
      }
    }
  };

  const handleParameterKeyDown = (
    event: React.KeyboardEvent<HTMLInputElement>,
    index: number,
  ) => {
    if (!activeAction) return;

    if (event.key === "Escape") {
      event.preventDefault();
      closeAction();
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
      runAction();
    }
  };

  const rowCount = selectedCommandId ? actions.length : commandGroups.length;

  useEffect(() => {
    const handleKeyDown = (event: KeyboardEvent) => {
      if (event.key !== "Escape") {
        return;
      }

      if (activeActionId || selectedCommandId) {
        return;
      }

      event.preventDefault();
      hideCommandCenter();
    };

    document.addEventListener("keydown", handleKeyDown, true);
    return () => document.removeEventListener("keydown", handleKeyDown, true);
  }, [hideCommandCenter]);

  return (
    <BTUIWindow
      width={SIZE.Width}
      height={SIZE.Height}
      containerClassName={`w-[${SIZE.Width}px] h-[${SIZE.Height}px]`}
      style={{ width: `${SIZE.Width}px`, height: `${SIZE.Height}px` }}
      type={WindowType.CommandCenter}
      stickyInputFocus
    >
      <div
        className="relative h-full w-full select-none overflow-hidden text-white"
        onMouseDown={(event) => {
          const target = event.target as HTMLElement | null;
          if (target?.closest("input, textarea, [contenteditable='true']")) {
            return;
          }

          event.preventDefault();
          focusActiveInput();
        }}
      >
        <div className="flex h-full w-full flex-col overflow-hidden border border-white/[0.10] bg-[#1f2026]/[0.98] shadow-[0_26px_80px_rgba(0,0,0,0.62),inset_0_1px_0_rgba(255,255,255,0.08)]">
          {!activeAction ? (
            <>
              <div className="grid h-[52px] grid-cols-[36px_minmax(0,1fr)_auto] items-center border-b border-white/[0.08] px-[12px]">
                {selectedCommandId ? (
                  <button
                    onClick={closeCommand}
                    className="flex h-[26px] w-[26px] items-center justify-center rounded-[7px] bg-white/[0.07] text-[16px] text-white/55 hover:bg-white/[0.10] hover:text-white/85"
                  >
                    {"<"}
                  </button>
                ) : (
                  <div className="flex h-[26px] w-[26px] items-center justify-center rounded-[7px] bg-white/[0.07] text-[10px] font-semibold text-white/60">
                    CMD
                  </div>
                )}
                <input
                  ref={searchRef}
                  value={selectedCommandId ? actionQuery : query}
                  onChange={(event) => {
                    if (selectedCommandId) {
                      setActionQuery(event.currentTarget.value);
                    } else {
                      setQuery(event.currentTarget.value);
                    }
                    setActiveActionId(null);
                    setParameterValues([]);
                    setStatus("");
                  }}
                  onKeyDown={handleSearchKeyDown}
                  onMouseDown={activateInputMode}
                  onFocus={activateInputMode}
                  className="h-[50px] min-w-0 bg-transparent px-[2px] text-[20px] font-medium text-[#f4f4f5] outline-none placeholder:text-white/30"
                  placeholder={selectedCommand?.command.command ?? "/"}
                  spellCheck={false}
                />
                <div className="flex items-center gap-[6px] text-[12px] text-white/35">
                  <span>
                    {selectedCommandId && selectedCommand
                      ? selectedCommand.command.command
                      : `PL ${data?.privLevel ?? "-"}`}
                  </span>
                </div>
              </div>

              <div className="min-h-0 flex-1 overflow-hidden px-[8px] py-[8px]">
                {isLoading ? (
                  <div className="flex h-full items-center justify-center text-[14px] text-white/35">
                    Loading
                  </div>
                ) : rowCount === 0 ? (
                  <div className="flex h-full items-center justify-center text-[14px] text-white/35">
                    No Results
                  </div>
                ) : !selectedCommandId ? (
                  commandGroups.slice(0, 7).map((command, index) => {
                    const selectedRow = index === selectedIndex;
                    return (
                      <button
                        key={command.id}
                        onMouseEnter={() => setSelectedIndex(index)}
                        onClick={() => openCommand(command)}
                        className={`grid h-[40px] w-full grid-cols-[36px_minmax(0,1fr)_auto] items-center gap-[8px] rounded-[8px] px-[8px] text-left ${
                          selectedRow
                            ? "bg-[#3b82f6] text-white"
                            : "bg-transparent text-white/85 hover:bg-white/[0.06]"
                        }`}
                      >
                        <span
                          className={`flex h-[26px] w-[26px] items-center justify-center rounded-[6px] text-[11px] font-semibold ${
                            selectedRow
                              ? "bg-white/20 text-white"
                              : "bg-white/[0.08] text-white/70"
                          }`}
                        >
                          {command.command.command.slice(1, 3).toUpperCase()}
                        </span>
                        <span className="min-w-0">
                          <span className="block truncate text-[14px] font-medium leading-[18px]">
                            {command.title}
                          </span>
                          <span
                            className={`block truncate text-[12px] leading-[16px] ${
                              selectedRow ? "text-white/70" : "text-white/38"
                            }`}
                          >
                            {command.subtitle}
                          </span>
                        </span>
                        <span
                          className={`flex items-center gap-[7px] text-[12px] ${
                            selectedRow ? "text-white/80" : "text-white/34"
                          }`}
                        >
                          <span>{command.actions.length} Actions</span>
                          <span className="rounded-[5px] bg-black/20 px-[6px] py-[2px]">
                            Enter
                          </span>
                        </span>
                      </button>
                    );
                  })
                ) : (
                  actions.slice(0, 7).map((action, index) => {
                    const selectedRow = index === selectedIndex;
                    return (
                      <button
                        key={action.id}
                        onMouseEnter={() => setSelectedIndex(index)}
                        onClick={() => openAction(action)}
                        className={`grid h-[40px] w-full grid-cols-[36px_minmax(0,1fr)_auto] items-center gap-[8px] rounded-[8px] px-[8px] text-left ${
                          selectedRow
                            ? "bg-[#3b82f6] text-white"
                            : "bg-transparent text-white/85 hover:bg-white/[0.06]"
                        }`}
                      >
                        <span
                          className={`flex h-[26px] w-[26px] items-center justify-center rounded-[6px] text-[11px] font-semibold ${
                            selectedRow
                              ? "bg-white/20 text-white"
                              : "bg-white/[0.08] text-white/70"
                          }`}
                        >
                          {getActionTitle(action).slice(0, 2).toUpperCase()}
                        </span>
                        <span className="min-w-0">
                          <span className="block truncate text-[14px] font-medium leading-[18px]">
                            {getActionTitle(action)}
                          </span>
                          <span
                            className={`block truncate font-mono text-[12px] leading-[16px] ${
                              selectedRow ? "text-white/70" : "text-white/38"
                            }`}
                          >
                            {action.commandText}
                          </span>
                        </span>
                        <span
                          className={`flex items-center gap-[7px] text-[12px] ${
                            selectedRow ? "text-white/80" : "text-white/34"
                          }`}
                        >
                          {action.parameters.length > 0 && (
                            <span>{action.parameters.length} Arg</span>
                          )}
                          <span className="rounded-[5px] bg-black/20 px-[6px] py-[2px]">
                            Enter
                          </span>
                        </span>
                      </button>
                    );
                  })
                )}
              </div>

              {outputMessages.length > 0 && (
                <div className="mx-[16px] mb-[10px] max-h-[96px] overflow-hidden rounded-[9px] border border-white/[0.08] bg-black/[0.18] px-[12px] py-[8px]">
                  {outputMessages.map((message) => (
                    <div
                      key={message.id}
                      className={`truncate text-[12px] leading-[20px] ${
                        message.severity === "error"
                          ? "text-red-300"
                          : message.severity === "warning"
                            ? "text-amber-200"
                            : "text-white/68"
                      }`}
                    >
                      {message.message}
                    </div>
                  ))}
                </div>
              )}

              <div className="grid h-[42px] grid-cols-[minmax(0,1fr)_auto] items-center border-t border-white/[0.08] px-[12px] text-[11px] text-white/36">
                <span className="truncate">
                  {status ||
                    `${commandCount} commands - ${actionCount} actions`}
                </span>
                <span className="truncate font-mono text-white/42">
                  {previewCommand}
                </span>
              </div>
            </>
          ) : (
            <>
              <div className="grid h-[52px] grid-cols-[30px_minmax(0,1fr)_auto] items-center border-b border-white/[0.08] px-[12px]">
                <button
                  onClick={closeAction}
                  className="flex h-[24px] w-[24px] items-center justify-center rounded-[6px] text-[15px] text-white/48 hover:bg-white/[0.07] hover:text-white/80"
                >
                  {"<"}
                </button>
                <div className="min-w-0">
                  <div className="truncate text-[17px] font-semibold text-white/95">
                    {getActionTitle(activeAction)}
                  </div>
                  <div className="truncate text-[12px] text-white/38">
                    {activeAction.subtitle}
                  </div>
                </div>
                <button
                  onClick={runAction}
                  className="h-[26px] rounded-[7px] bg-[#3b82f6] px-[10px] text-[12px] font-medium text-white shadow-[inset_0_1px_0_rgba(255,255,255,0.18)]"
                >
                  Send
                </button>
              </div>

              <div className="min-h-0 flex-1 overflow-y-auto px-[16px] py-[14px]">
                <div className="mb-[14px] rounded-[9px] border border-white/[0.08] bg-black/[0.18] px-[10px] py-[8px] font-mono text-[12px] text-white/58">
                  {activeAction.commandText}
                </div>

                {activeAction.parameters.length === 0 ? (
                  <div className="pt-[106px] text-center text-[14px] text-white/34">
                    Ready
                  </div>
                ) : (
                  <div className="space-y-[14px]">
                    {activeAction.parameters.map((parameter, index) => (
                      <label
                        key={`${parameter.label}:${index}`}
                        className="block"
                      >
                        <span className="mb-[7px] flex h-[16px] items-center justify-between text-[12px] text-white/45">
                          <span>{parameter.label}</span>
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
                          onMouseDown={activateInputMode}
                          onFocus={activateInputMode}
                          className="h-[34px] w-full rounded-[8px] border border-white/[0.10] bg-white/[0.055] px-[10px] text-[13px] text-white outline-none placeholder:text-white/24 focus:border-[#3b82f6] focus:bg-white/[0.075]"
                          placeholder={parameter.label}
                          spellCheck={false}
                        />
                      </label>
                    ))}
                  </div>
                )}
              </div>

              <div className="grid h-[42px] grid-cols-[minmax(0,1fr)_auto] items-center border-t border-white/[0.08] px-[12px] text-[11px] text-white/38">
                <span className="truncate font-mono text-white/55">
                  {previewCommand}
                </span>
                <span>{status || "Command Center"}</span>
              </div>
            </>
          )}
        </div>
      </div>
    </BTUIWindow>
  );
}
