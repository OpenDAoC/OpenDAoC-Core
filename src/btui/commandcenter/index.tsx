import { useQuery } from "@tanstack/react-query";
import { invoke } from "@tauri-apps/api/core";
import { getCurrentWebviewWindow } from "@tauri-apps/api/webviewWindow";
import {
  CSSProperties,
  useCallback,
  useEffect,
  useMemo,
  useRef,
  useState,
} from "react";
import BTUIWindow from "../components/BTUIWindow";
import BTInput from "../components/BTInput";
import {
  BTChip,
  BTEmptyState,
  BTHeaderButton,
  BTListRowButton,
  BTSearchField,
  BTTextButton,
} from "../design-system";
import { getAvailableCommands, type CommandInfo } from "../api/commands";
import { isTauri } from "../../http/http";
import { WindowType } from "../../util";
import { useListen } from "../../hooks/useListen";
import { MessageType } from "../../websockets/MessageType";
import { signalRService } from "../../services/signalRService";
import "./../shared.css";

const SIZE = {
  Width: 640,
  Height: 456,
};

const rowClasses = "grid w-full items-center gap-2";

const rowWithBadgeClasses = "grid-cols-[26px_minmax(0,1fr)_96px]";

const rowWithoutBadgeClasses = "grid-cols-[minmax(0,1fr)_96px]";

const badgeClasses =
  "bt-border-strong flex h-[26px] w-[26px] items-center justify-center bg-black/45 text-[13px] leading-none";

const getPrivLevelBadge = (privLevel: number) =>
  privLevel > 1 ? String(privLevel) : "P";

const hintChipClasses =
  "bt-border px-[6px] py-[1px] text-[13px] leading-[16px]";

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
  const showPrivLevelBadge = (data?.privLevel ?? 1) > 1;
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
    if (outputMessages.length === 0) return;

    const timeout = window.setTimeout(() => {
      setOutputMessages([]);
    }, 3000);

    return () => window.clearTimeout(timeout);
  }, [outputMessages]);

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
  }, [activeActionId, hideCommandCenter, selectedCommandId]);

  return (
    <BTUIWindow
      width={SIZE.Width}
      height={SIZE.Height}
      containerClassName=""
      type={WindowType.CommandCenter}
      stickyInputFocus
      showCornerIcons
    >
      <div
        className="ysabeau relative nine-slice-frame select-none text-neutral-100"
        style={
          {
            width: SIZE.Width,
            height: SIZE.Height,
            "--nine-slice-border": "8px",
          } as CSSProperties
        }
      >
        <div
          className="relative h-full w-full overflow-hidden"
          onMouseDown={(event) => {
            const target = event.target as HTMLElement | null;
            if (target?.closest("input, textarea, [contenteditable='true']")) {
              return;
            }

            event.preventDefault();
            focusActiveInput();
          }}
        >
          <div className="flex h-full flex-col p-1">
            <div className="relative flex h-[34px] shrink-0 items-center justify-between px-3">
              <div className="relative z-10 flex items-center gap-2">
                {(activeAction || selectedCommandId) && (
                  <BTHeaderButton
                    onClick={activeAction ? closeAction : closeCommand}
                  >
                    ← Back
                  </BTHeaderButton>
                )}
              </div>
              <div className="pointer-events-none absolute inset-0 flex items-center justify-center">
                <div className="ysabeauBold text-lg text-white outlineText">
                  {activeAction
                    ? getActionTitle(activeAction)
                    : "Command Center"}
                </div>
              </div>
              <div className="relative z-10 flex items-center gap-2">
                {activeAction ? (
                  <BTTextButton height={24} onClick={runAction}>
                    Send
                  </BTTextButton>
                ) : (
                  <span className="pr-2 text-[13px] text-neutral-400">
                    {selectedCommandId && selectedCommand
                      ? selectedCommand.command.command
                      : `PL ${data?.privLevel ?? "-"}`}
                  </span>
                )}
              </div>
            </div>

            {!activeAction ? (
              <>
                <div className="shrink-0 px-2 pb-2">
                  <BTSearchField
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
                    placeholder={selectedCommand?.command.command ?? "/"}
                    spellCheck={false}
                  />
                </div>

                <div className="min-h-0 flex-1 overflow-y-auto px-2">
                  {isLoading ? (
                    <BTEmptyState className="h-full">Loading</BTEmptyState>
                  ) : rowCount === 0 ? (
                    <BTEmptyState className="h-full">No Results</BTEmptyState>
                  ) : !selectedCommandId ? (
                    commandGroups.map((command, index) => {
                      const selectedRow = index === selectedIndex;
                      return (
                        <BTListRowButton
                          key={command.id}
                          surface="embedded"
                          selected={selectedRow}
                          onMouseEnter={() => setSelectedIndex(index)}
                          onClick={() => openCommand(command)}
                          className={`${rowClasses} ${
                            showPrivLevelBadge
                              ? rowWithBadgeClasses
                              : rowWithoutBadgeClasses
                          }`}
                        >
                          {showPrivLevelBadge && (
                            <span className={badgeClasses}>
                              {getPrivLevelBadge(command.command.privLevel)}
                            </span>
                          )}
                          <span className="min-w-0">
                            <span className="ysabeauBold block truncate text-sm leading-[17px]">
                              {command.title}
                            </span>
                            <span className="block truncate text-[13px] leading-[16px] text-neutral-400">
                              {command.subtitle}
                            </span>
                          </span>
                          <span className="flex min-w-0 items-center justify-end gap-1.5 text-[13px] text-neutral-400">
                            <span className="truncate">
                              {command.actions.length} Actions
                            </span>
                            <BTChip
                              surface="flat"
                              className={hintChipClasses}
                              tone={selectedRow ? "highlight" : "default"}
                            >
                              Enter
                            </BTChip>
                          </span>
                        </BTListRowButton>
                      );
                    })
                  ) : (
                    actions.map((action, index) => {
                      const selectedRow = index === selectedIndex;
                      return (
                        <BTListRowButton
                          key={action.id}
                          surface="embedded"
                          selected={selectedRow}
                          onMouseEnter={() => setSelectedIndex(index)}
                          onClick={() => openAction(action)}
                          className={`${rowClasses} ${
                            showPrivLevelBadge
                              ? rowWithBadgeClasses
                              : rowWithoutBadgeClasses
                          }`}
                        >
                          {showPrivLevelBadge && (
                            <span className={badgeClasses}>
                              {getPrivLevelBadge(action.command.privLevel)}
                            </span>
                          )}
                          <span className="min-w-0">
                            <span className="ysabeauBold block truncate text-sm leading-[17px]">
                              {getActionTitle(action)}
                            </span>
                            <span className="block truncate font-mono text-[13px] leading-[16px] text-neutral-400">
                              {action.commandText}
                            </span>
                          </span>
                          <span className="flex min-w-0 items-center justify-end gap-1.5 text-[13px] text-neutral-400">
                            {action.parameters.length > 0 && (
                              <span className="truncate">
                                {action.parameters.length} Arg
                              </span>
                            )}
                            <BTChip
                              surface="flat"
                              className={hintChipClasses}
                              tone={selectedRow ? "highlight" : "default"}
                            >
                              Enter
                            </BTChip>
                          </span>
                        </BTListRowButton>
                      );
                    })
                  )}
                </div>

                {outputMessages.length > 0 && (
                  <div className="bt-border mx-2 mb-2 max-h-[96px] shrink-0 overflow-hidden bg-black/45 px-3 py-2">
                    {outputMessages.map((message) => (
                      <div
                        key={message.id}
                        className={`truncate text-[13px] leading-[20px] ${
                          message.severity === "error"
                            ? "text-red-300"
                            : message.severity === "warning"
                              ? "text-amber-200"
                              : "text-neutral-300"
                        }`}
                      >
                        {message.message}
                      </div>
                    ))}
                  </div>
                )}
              </>
            ) : (
              <div className="min-h-0 flex-1 overflow-y-auto px-3 pb-2">
                <div className="bt-border mb-3 bg-black/45 px-2.5 py-2 font-mono text-[13px] text-neutral-300">
                  {activeAction.commandText}
                </div>

                <div className="mb-3 truncate text-[13px] text-neutral-400">
                  {activeAction.subtitle}
                </div>

                {activeAction.parameters.length === 0 ? (
                  <BTEmptyState className="pt-[86px]">Ready</BTEmptyState>
                ) : (
                  <div className="space-y-3">
                    {activeAction.parameters.map((parameter, index) => (
                      <label
                        key={`${parameter.label}:${index}`}
                        className="block"
                      >
                        <span className="mb-1.5 flex items-center justify-between text-[13px] text-neutral-400">
                          <span>{parameter.label}</span>
                          <span>
                            {parameter.optional ? "Optional" : "Required"}
                          </span>
                        </span>
                        <BTInput
                          ref={(element) => {
                            parameterRefs.current[index] = element;
                          }}
                          value={parameterValues[index] ?? ""}
                          onChange={(event) => {
                            const value = event.currentTarget.value;
                            setParameterValues((current) => {
                              const next = [...current];
                              next[index] = value;
                              return next;
                            });
                          }}
                          onKeyDown={(event) =>
                            handleParameterKeyDown(event, index)
                          }
                          onMouseDown={activateInputMode}
                          onFocus={activateInputMode}
                          className="bt-field w-full"
                          placeholder={parameter.label}
                          spellCheck={false}
                        />
                      </label>
                    ))}
                  </div>
                )}
              </div>
            )}

            <div className="grid h-[30px] shrink-0 grid-cols-[minmax(0,1fr)_minmax(0,auto)] items-center gap-3 border-t border-neutral-800 px-3 text-[13px] text-neutral-400">
              <span className="truncate text-left">
                {status || `${commandCount} commands - ${actionCount} actions`}
              </span>
              <span className="truncate pr-2 text-right font-mono text-neutral-300">
                {previewCommand}
              </span>
            </div>
          </div>
        </div>
      </div>
    </BTUIWindow>
  );
}
