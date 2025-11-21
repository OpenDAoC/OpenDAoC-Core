import "./../shared.css";
import "./../components/tooltip.css";

import "react-toastify/dist/ReactToastify.css";
import BTUIWindow from "../components/BTUIWindow";
import { invoke } from "@tauri-apps/api/core";
import { useEffect, useRef, useState } from "react";
import { WindowType } from "../../util";

interface Command {
  name: string;
  description: string;
  template: string;
}

interface CommandPart {
  type: "text" | "variable";
  content: string;
  value: string;
}

const commands: Command[] = [
  {
    name: "invite",
    description: "Invite a player to your group",
    template: "/invite {player}",
  },
  {
    name: "gc invite",
    description: "Invite a player to your guild",
    template: "/gc invite {player}",
  },
  {
    name: "whisper",
    description: "Send a private message",
    template: "/w {player} {message}",
  },
];

import { ToastContainer } from "react-toastify";

const Chat: React.FC = () => {
  const [input, setInput] = useState("");
  const [suggestions, setSuggestions] = useState<Command[]>([]);
  const [showCommandPalette, setShowCommandPalette] = useState(false);
  const [selectedIndex, setSelectedIndex] = useState(0);
  const [commandParts, setCommandParts] = useState<CommandPart[]>([]);
  const [selectedCommand, setSelectedCommand] = useState<Command | null>(null);
  const inputRef = useRef<HTMLInputElement>(null);

  const parseCommandTemplate = (template: string): CommandPart[] => {
    const parts: CommandPart[] = [];
    let currentText = template;

    while (currentText.length > 0) {
      const varMatch = currentText.match(/^(.*?)\{([^}]+)\}/);

      if (varMatch) {
        // Add text before variable if it exists
        if (varMatch[1]) {
          parts.push({
            type: "text",
            content: varMatch[1],
            value: varMatch[1],
          });
        }

        // Add the variable
        parts.push({
          type: "variable",
          content: varMatch[2],
          value: "",
        });

        // Move to remaining text
        currentText = currentText.slice(varMatch[0].length);
      } else {
        // Add remaining text
        parts.push({
          type: "text",
          content: currentText,
          value: currentText,
        });
        break;
      }
    }

    return parts;
  };

  const getCommandText = (): string => {
    if (!selectedCommand || !commandParts.length) return input;

    return commandParts
      .map((part) => (part.type === "text" ? part.content : part.value))
      .join("");
  };

  useEffect(() => {
    const handleKeyDown = (e: KeyboardEvent) => {
      if (e.ctrlKey && e.key === "k") {
        e.preventDefault();
        setShowCommandPalette(true);
        inputRef.current?.focus();
      } else if (e.key === "Escape") {
        setShowCommandPalette(false);
      }
    };

    window.addEventListener("keydown", handleKeyDown);
    return () => window.removeEventListener("keydown", handleKeyDown);
  }, []);

  const handleInputChange = (e: React.ChangeEvent<HTMLInputElement>) => {
    const value = e.target.value;
    setInput(value);

    if (value.startsWith("/")) {
      setShowCommandPalette(true);
      const searchTerm = value.slice(1).toLowerCase();
      const filtered = commands.filter((cmd) =>
        cmd.name.toLowerCase().includes(searchTerm),
      );
      setSuggestions(filtered);
    } else {
      setShowCommandPalette(false);
      setSuggestions([]);
    }
  };

  const handleVariableChange = (index: number, value: string) => {
    const newParts = [...commandParts];
    if (newParts[index].type === "variable") {
      newParts[index].value = value;
    }
    setCommandParts(newParts);
  };

  const handleKeyDown = (e: React.KeyboardEvent<HTMLInputElement>) => {
    if (suggestions.length > 0) {
      if (e.key === "ArrowDown") {
        e.preventDefault();
        setSelectedIndex((prev) => Math.min(prev + 1, suggestions.length - 1));
      } else if (e.key === "ArrowUp") {
        e.preventDefault();
        setSelectedIndex((prev) => Math.max(prev - 1, 0));
      } else if (e.key === "Enter" && selectedIndex >= 0) {
        e.preventDefault();
        const selectedCommand = suggestions[selectedIndex];
        const parts = parseCommandTemplate(selectedCommand.template);
        setCommandParts(parts);
        setSelectedCommand(selectedCommand);
        setInput("");
        setSuggestions([]);
      }
    } else if (e.key === "Enter" && selectedCommand) {
      // Execute command if all variables are filled
      const allFilled = commandParts.every(
        (part) =>
          part.type === "text" ||
          (part.type === "variable" && part.value.trim()),
      );

      if (allFilled) {
        const command = getCommandText();
        console.log("Execute:", command);
        setCommandParts([]);
        setSelectedCommand(null);
        setInput("");
      }
    }
  };

  return (
    <BTUIWindow
      width={400}
      height={600}
      containerClassName={`bg_61p w-[400px] h-[600px]`}
      type={WindowType.Craft}
    >
      <div id="mainBTdUI">
        <ToastContainer position="top-right" autoClose={3000} />
        <div
          className={`pl-[15px] pr-[15px] select-none pt-[15px] select-none overflow-y-auto text-white text-base flex flex-col justify-start items-start gap-4`}
        >
          <button
            data-tauri-drag-region
            className="absolute left-[0px] top-0 w-[20px] h-[20px] cursor-move"
          ></button>
          <button
            onClick={() => invoke("window_close").then(() => {})}
            className="absolute right-[0px] top-0 w-[30px] h-[30px]"
          ></button>

          <div className="flex justify-start items-start gap-2 w-full ysabeau">
            <div className="border border-black border-opacity-50 rounded-md w-full">
              <div className="flex justify-between items-center px-2 bg-black rounded-t-md">
                <div className="text-center ysabeauBold text-lg">Chat</div>
              </div>
              <div className="p-4 w-full bg-neutral-900/30 rounded-b-md">
                <div className="flex flex-col gap-4 w-full bg-neutral-900/50 p-4 rounded-md border border-neutral-700 shadow-md">
                  <div className="relative">
                    <div className="absolute inset-y-0 left-3 flex items-center pointer-events-none text-amber-200/50">
                      <svg
                        xmlns="http://www.w3.org/2000/svg"
                        className="h-5 w-5"
                        viewBox="0 0 20 20"
                        fill="currentColor"
                      >
                        <path
                          fillRule="evenodd"
                          d="M18 10c0 3.866-3.582 7-8 7a8.841 8.841 0 01-4.083-.98L2 17l1.338-3.123C2.493 12.767 2 11.434 2 10c0-3.866 3.582-7 8-7s8 3.134 8 7zM7 9H5v2h2V9zm8 0h-2v2h2V9zM9 9h2v2H9V9z"
                          clipRule="evenodd"
                        />
                      </svg>
                    </div>
                    <input
                      ref={inputRef}
                      type="text"
                      value={input}
                      onChange={handleInputChange}
                      onKeyDown={handleKeyDown}
                      placeholder={
                        showCommandPalette
                          ? "Type a command..."
                          : "Type a message or / for commands"
                      }
                      className="w-full pl-10 pr-4 py-3 bg-neutral-700/70 border border-neutral-600 rounded-md text-amber-50 placeholder-amber-200/30 focus:outline-none focus:border-amber-500 transition-all duration-200"
                      spellCheck={false}
                    />

                    {suggestions.length > 0 && (
                      <div className="absolute w-full top-full mt-2 bg-neutral-900/95 backdrop-blur-sm rounded-md border border-neutral-700 shadow-xl overflow-hidden z-10">
                        <div className="max-h-[300px] overflow-y-auto custom-scrollbar">
                          {suggestions.map((cmd, index) => (
                            <div
                              key={cmd.name}
                              className={`p-3 mb-2 cursor-pointer bg-neutral-800 border border-neutral-600 rounded-md shadow-md hover:border-amber-500 transition-colors ${selectedIndex === index ? "border-amber-500 bg-neutral-800/80" : ""}`}
                              onClick={() => {
                                const parts = parseCommandTemplate(
                                  cmd.template,
                                );
                                setCommandParts(parts);
                                setSelectedCommand(cmd);
                                setInput("");
                                setSuggestions([]);
                              }}
                            >
                              <div className="font-bold text-amber-100">
                                {cmd.name}
                              </div>
                              <div className="text-sm text-amber-50/80 mt-1">
                                {cmd.description}
                              </div>
                              <div className="flex justify-end items-center mt-2 border-t border-neutral-700 pt-1">
                                <span className="text-xs text-amber-400">
                                  Press Enter to select
                                </span>
                              </div>
                            </div>
                          ))}
                        </div>
                      </div>
                    )}

                    {selectedCommand && commandParts.length > 0 && (
                      <div className="mt-2 bg-neutral-900/50 p-4 rounded-md border border-neutral-700 shadow-md">
                        <div className="text-sm font-medium text-amber-100 mb-2">
                          {selectedCommand.description}
                        </div>
                        <div className="grid grid-cols-2 gap-2">
                          {commandParts.map(
                            (part, index) =>
                              part.type === "variable" && (
                                <div key={index} className="flex flex-col">
                                  <label className="text-xs text-amber-200/70 mb-1">
                                    {part.content}
                                  </label>
                                  <input
                                    type="text"
                                    value={part.value}
                                    onChange={(e) =>
                                      handleVariableChange(
                                        index,
                                        e.target.value,
                                      )
                                    }
                                    placeholder={`Enter ${part.content}`}
                                    className="px-3 py-2 bg-neutral-700/70 border border-neutral-600 rounded-md text-amber-50 placeholder-amber-200/30 focus:outline-none focus:border-amber-500 transition-all duration-200"
                                  />
                                </div>
                              ),
                          )}
                        </div>
                      </div>
                    )}
                  </div>
                </div>
              </div>
            </div>
          </div>
        </div>
      </div>
    </BTUIWindow>
  );
};

export default Chat;
