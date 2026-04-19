import { useDeferredValue, useEffect, useState } from "react";
import "./../shared.css";
import "./../components/tooltip.css";

import "react-toastify/dist/ReactToastify.css";

import { getCurrentWebviewWindow } from "@tauri-apps/api/webviewWindow";

import icon_data from "../../data/icon_data.json";
import { useListen } from "../../hooks/useListen";
import { MessageType } from "../../websockets/MessageType";
import { renderSpellIcon, WindowType } from "../../util";
import DAoCButton from "../components/DAoCButton";
import BTUIWindow from "../components/BTUIWindow";
import {
  getMacroEditorData,
  MacroEditorMacro,
  MacroEditorSkill,
} from "../api/macroEditor";
import { createMacro } from "../api/macros";
import { usePlayerInfo } from "../components/PlayerInfoProvider";

export class Macro {
  objectId?: string;
  name!: string;
  icon!: number;
  command!: string;
  dirty?: boolean;
}

type PageTab = "macros" | "popular";
type ActionBuilderTab = "spells" | "abilities" | "styles";

interface PopularMacroTemplate {
  id: string;
  name: string;
  description: string;
  icon: number;
  command: string;
  tags: string[];
}

interface BuilderSkillOption extends MacroEditorSkill {
  builderType: ActionBuilderTab;
  commandPrefix: "/cast" | "/ability" | "/style";
}

const DEFAULT_ICON = 3624;
const MACRO_SLOT_COUNT = 3;
const ICON_CHOICES = icon_data.filter((_, index) => index % 7 === 0);
const POPULAR_MACROS: PopularMacroTemplate[] = [
  {
    id: "burst-sequence",
    name: "Burst Sequence",
    description: "A mocked burst macro that chains two named spells.",
    icon: 3764,
    command: "/cast Greater Fireball\n/cast Heat Lance",
    tags: ["caster", "burst"],
  },
  {
    id: "melee-open",
    name: "Melee Opener",
    description: "A mocked style chain starter for melee characters.",
    icon: 3834,
    command: "/style Stunning Blow\n/style Follow Through",
    tags: ["melee", "styles"],
  },
  {
    id: "panic-button",
    name: "Panic Button",
    description: "A mocked panic macro that chains an ability with a spell.",
    icon: 3904,
    command: "/ability Ignore Pain\n/cast Greater Heal",
    tags: ["survival", "ability"],
  },
  {
    id: "triple-threat",
    name: "Triple Threat",
    description: "A mocked three-step macro with a spell, style, and ability.",
    icon: 4024,
    command: "/cast Heat Lance\n/style Follow Through\n/ability Determination",
    tags: ["hybrid", "three-slot"],
  },
];

const BUILDER_LABELS: Record<ActionBuilderTab, string> = {
  spells: "Spell",
  abilities: "Ability",
  styles: "Style",
};

const BUILDER_PREFIXES: Record<
  ActionBuilderTab,
  BuilderSkillOption["commandPrefix"]
> = {
  spells: "/cast",
  abilities: "/ability",
  styles: "/style",
};

const getMacroLines = (command: string) =>
  command
    .split(/\r?\n/g)
    .map((line) => line.trim())
    .filter((line) => line.length > 0);

const buildMacroCommand = (lines: string[]) => lines.join("\n");

const getEditableMacroSlots = (command: string) => {
  const lines = getMacroLines(command);
  return Array.from(
    { length: MACRO_SLOT_COUNT },
    (_, index) => lines[index] ?? "",
  );
};

const getIconBackground = (spellId?: number, div: number = 1) => {
  const location = icon_data.find(
    (icon) => icon.spellId === spellId,
  )?.iconLocation;
  return location !== undefined ? renderSpellIcon(location, div) : undefined;
};

const getLineTone = (line: string) => {
  if (line.startsWith("/cast ")) return "Spell";
  if (line.startsWith("/ability ")) return "Ability";
  if (line.startsWith("/style ")) return "Style";
  return "Action";
};

const getDisplayTextForMacroLine = (
  line: string,
  actions?: BuilderSkillOption[],
) => {
  const trimmedLine = line.trim();
  if (!trimmedLine) return "";

  const matchedSkill = actions
    ? getSkillForMacroLine(trimmedLine, actions)
    : undefined;
  if (matchedSkill) {
    return matchedSkill.name;
  }

  const lowerLine = trimmedLine.toLowerCase();
  const knownPrefix = ["/cast ", "/ability ", "/style "].find((prefix) =>
    lowerLine.startsWith(prefix),
  );

  return knownPrefix ? trimmedLine.slice(knownPrefix.length) : trimmedLine;
};

const getSkillForMacroLine = (line: string, actions: BuilderSkillOption[]) => {
  const normalizedLine = line.trim().toLowerCase();

  return actions.find((action) => {
    const actionLine = `${action.commandPrefix} ${action.name}`.toLowerCase();
    return actionLine === normalizedLine;
  });
};

function Macros() {
  const { setPlayerInfo, authStatus } = usePlayerInfo();

  const handleWebsocketMsg = (wspayload: any) => {
    const message = wspayload.payload;
    if (message.Type == MessageType.ClientState) {
      getCurrentWebviewWindow().destroy();
    } else if (message.Type === MessageType.PlayerInfo) {
      setPlayerInfo(message.Data);
    }
  };

  useListen("btwebsocketmessage", handleWebsocketMsg);

  const [existingMacros, setExistingMacros] = useState<Macro[]>([]);
  const [selectedMacroId, setSelectedMacroId] = useState<string | undefined>();
  const [pageTab, setPageTab] = useState<PageTab>("macros");
  const [isChangingIcon, setIsChangingIcon] = useState(false);
  const [macroSearch, setMacroSearch] = useState("");
  const [builderSearch, setBuilderSearch] = useState("");
  const [popularSearch, setPopularSearch] = useState("");
  const [activeSlotIndex, setActiveSlotIndex] = useState(0);
  const [isLoading, setIsLoading] = useState(true);
  const [abilities, setAbilities] = useState<MacroEditorSkill[]>([]);
  const [spells, setSpells] = useState<MacroEditorSkill[]>([]);
  const [styles, setStyles] = useState<MacroEditorSkill[]>([]);

  const deferredMacroSearch = useDeferredValue(macroSearch);
  const deferredBuilderSearch = useDeferredValue(builderSearch);
  const deferredPopularSearch = useDeferredValue(popularSearch);

  const currentMacro = existingMacros.find(
    (macro) => macro.objectId === selectedMacroId,
  );
  const currentMacroSlots = currentMacro
    ? getEditableMacroSlots(currentMacro.command)
    : Array.from({ length: MACRO_SLOT_COUNT }, () => "");
  const overflowActionCount = currentMacro
    ? Math.max(0, getMacroLines(currentMacro.command).length - MACRO_SLOT_COUNT)
    : 0;

  const searchableActionItems: BuilderSkillOption[] = [
    ...spells.map((item) => ({
      ...item,
      builderType: "spells" as const,
      commandPrefix: BUILDER_PREFIXES.spells,
    })),
    ...abilities.map((item) => ({
      ...item,
      builderType: "abilities" as const,
      commandPrefix: BUILDER_PREFIXES.abilities,
    })),
    ...styles.map((item) => ({
      ...item,
      builderType: "styles" as const,
      commandPrefix: BUILDER_PREFIXES.styles,
    })),
  ];
  const currentMacroSlotSkills = currentMacroSlots.map((slot) =>
    getSkillForMacroLine(slot, searchableActionItems),
  );

  const filteredMacros = existingMacros.filter((macro) => {
    const query = deferredMacroSearch.trim().toLowerCase();
    if (!query) return true;
    return (
      macro.name.toLowerCase().includes(query) ||
      macro.command.toLowerCase().includes(query)
    );
  });

  const filteredActionItems = searchableActionItems.filter((item) => {
    const query = deferredBuilderSearch.trim().toLowerCase();
    if (!query) return true;

    return (
      item.name.toLowerCase().includes(query) ||
      BUILDER_LABELS[item.builderType].toLowerCase().includes(query) ||
      item.category?.toLowerCase().includes(query) ||
      item.lineName?.toLowerCase().includes(query)
    );
  });

  const filteredPopularMacros = POPULAR_MACROS.filter((template) => {
    const query = deferredPopularSearch.trim().toLowerCase();
    if (!query) return true;

    return (
      template.name.toLowerCase().includes(query) ||
      template.description.toLowerCase().includes(query) ||
      template.tags.some((tag) => tag.includes(query))
    );
  });

  useEffect(() => {
    void loadData();
  }, []);

  useEffect(() => {
    setActiveSlotIndex(0);
  }, [selectedMacroId]);

  const loadData = async () => {
    setIsLoading(true);

    try {
      const editorData = await getMacroEditorData();
      if (!editorData.success) {
        alert(editorData.error || "Error loading macro editor data");
        setExistingMacros([]);
        setAbilities([]);
        setSpells([]);
        setStyles([]);
        return;
      }

      const macros = (editorData.macros || []) as MacroEditorMacro[];
      setExistingMacros(macros);
      setSelectedMacroId((selectedId) => selectedId || macros[0]?.objectId);
      setAbilities(editorData.abilities || []);
      setSpells(editorData.spells || []);
      setStyles(editorData.styles || []);
    } catch (error) {
      console.error("[Macros] Failed to load macro editor data", error);
      alert("Failed to load macro editor data.");
      setExistingMacros([]);
      setAbilities([]);
      setSpells([]);
      setStyles([]);
    } finally {
      setIsLoading(false);
    }
  };

  const updateMacro = (
    macroId: string | undefined,
    updater: (macro: Macro) => Macro,
  ) => {
    if (!macroId) return;

    setExistingMacros((current) =>
      current.map((macro) =>
        macro.objectId === macroId ? updater(macro) : macro,
      ),
    );
  };

  const updateMacroSlots = (
    macroId: string | undefined,
    updater: (slots: string[]) => string[],
  ) => {
    if (!macroId) return;

    updateMacro(macroId, (macro) => {
      const currentSlots = getEditableMacroSlots(macro.command);
      const nextSlots = updater([...currentSlots])
        .slice(0, MACRO_SLOT_COUNT)
        .map((slot) => slot.trim());

      return {
        ...macro,
        command: buildMacroCommand(nextSlots.filter((slot) => slot.length > 0)),
        dirty: true,
      };
    });
  };

  const assignActionToSlot = (skill: BuilderSkillOption) => {
    if (!currentMacro?.objectId) return;

    const nextSlots = [...currentMacroSlots];
    nextSlots[activeSlotIndex] = `${skill.commandPrefix} ${skill.name}`;

    updateMacro(currentMacro.objectId, (macro) => ({
      ...macro,
      command: buildMacroCommand(nextSlots.filter((slot) => slot.length > 0)),
      name: macro.name === "New Macro" ? skill.name : macro.name,
      icon: macro.icon === DEFAULT_ICON ? skill.icon : macro.icon,
      dirty: true,
    }));

    const nextEmptyIndex = nextSlots.findIndex(
      (slot, index) => index > activeSlotIndex && slot.length === 0,
    );

    if (nextEmptyIndex !== -1) {
      setActiveSlotIndex(nextEmptyIndex);
      return;
    }

    setActiveSlotIndex(Math.min(activeSlotIndex + 1, MACRO_SLOT_COUNT - 1));
  };

  const clearSlot = (slotIndex: number) => {
    if (!currentMacro?.objectId) return;
    updateMacroSlots(currentMacro.objectId, (slots) => {
      slots[slotIndex] = "";
      return slots;
    });
    setActiveSlotIndex(slotIndex);
  };

  const saveCurrentMacro = async () => {
    if (!currentMacro) return;

    const response = await createMacro(currentMacro);
    if (response.error) {
      alert("Failed to save macro: " + response.error);
      return;
    }

    updateMacro(currentMacro.objectId, (macro) => ({ ...macro, dirty: false }));
  };

  const onCreateMacro = async (seed?: Partial<Macro>) => {
    const macro: Macro = {
      objectId: "",
      name: seed?.name ?? "New Macro",
      icon: seed?.icon ?? DEFAULT_ICON,
      command: seed?.command ?? "",
      dirty: false,
    };

    const response = await createMacro(macro);
    if (response.error) {
      alert("Failed to create macro: " + response.error);
      return;
    }

    macro.objectId = response.objectId;
    setExistingMacros((current) => [macro, ...current]);
    setSelectedMacroId(macro.objectId);
    setPageTab("macros");
  };

  const onAddPopularMacro = async (template: PopularMacroTemplate) => {
    await onCreateMacro({
      name: template.name,
      icon: template.icon,
      command: buildMacroCommand(
        getMacroLines(template.command).slice(0, MACRO_SLOT_COUNT),
      ),
    });
  };

  return (
    <BTUIWindow
      containerClassName="bg_152p w-[1092px] h-[756px]"
      type={WindowType.Macros}
      width={1092}
      height={756}
      authStatus={authStatus}
    >
      <div id="mainBTUI">
        {/* Right border overlay — bg_152p cover-scales to 1151×756 on this container,
            clipping the right 59px. This div pins the right edge of the frame image. */}
        <div
          style={{
            position: "absolute",
            top: 0,
            right: 0,
            bottom: 0,
            width: "20px",
            backgroundImage: "url(/client/bg_152pn.jpg)",
            backgroundPosition: "right top",
            backgroundSize: "1151px 756px",
            backgroundRepeat: "no-repeat",
            pointerEvents: "none",
            zIndex: 50,
          }}
        />
        <main className="relative pl-[11px] pr-[34px] select-none text-base text-white">
          <div
            data-tauri-drag-region
            className="h-[42px] leading-[40px] absolute top-0 font-bold text-lg left-0 w-full text-center"
          >
            Macros
          </div>
          <button
            onClick={() => getCurrentWebviewWindow().hide()}
            className="absolute right-0 top-0 w-[30px] h-[30px]"
          ></button>

          <div className="w-full px-4 pt-14 pb-4 h-full">
            <div className="flex items-center gap-2 mb-4">
              <button
                onClick={() => setPageTab("macros")}
                className={`px-4 py-2 rounded-md border text-sm ${
                  pageTab === "macros"
                    ? "border-amber-300 bg-amber-900/40"
                    : "border-neutral-700 bg-neutral-900/60"
                }`}
              >
                My Macros
              </button>
              <button
                onClick={() => setPageTab("popular")}
                className={`px-4 py-2 rounded-md border text-sm ${
                  pageTab === "popular"
                    ? "border-amber-300 bg-amber-900/40"
                    : "border-neutral-700 bg-neutral-900/60"
                }`}
              >
                Popular Macros
              </button>
            </div>

            {isLoading && (
              <div className="h-[640px] flex items-center justify-center text-lg text-neutral-200">
                Loading macro editor...
              </div>
            )}

            {!isLoading && pageTab === "macros" && (
              <div className="h-[640px] flex gap-4">
                <section className="w-[238px] shrink-0 rounded-lg border border-neutral-700 bg-neutral-950/65 p-3 flex flex-col">
                  <div className="flex items-center justify-between gap-2 mb-3">
                    <div>
                      <div className="text-sm font-semibold">Macro Library</div>
                      <div className="text-xs text-neutral-400">
                        {existingMacros.length} saved
                      </div>
                    </div>
                    <DAoCButton
                      className="py-2 px-3 text-sm"
                      onClick={() => void onCreateMacro()}
                    >
                      New
                    </DAoCButton>
                  </div>

                  <input
                    value={macroSearch}
                    onChange={(event) => setMacroSearch(event.target.value)}
                    placeholder="Search macros"
                    className="mb-3 bg-neutral-900 border border-neutral-700 rounded-md px-3 py-2 text-sm focus:outline-none focus:border-amber-300"
                  />

                  <div className="overflow-y-auto pr-1 flex flex-col gap-2">
                    {filteredMacros.map((macro) => {
                      const lines = getMacroLines(macro.command);
                      return (
                        <button
                          key={macro.objectId}
                          onClick={() => setSelectedMacroId(macro.objectId)}
                          className={`text-left rounded-lg border px-3 py-3 transition ${
                            currentMacro?.objectId === macro.objectId
                              ? "border-amber-300 bg-amber-950/30"
                              : "border-neutral-800 bg-neutral-900/60 hover:border-neutral-600"
                          }`}
                        >
                          <div className="flex items-start gap-3">
                            <div
                              className="w-[32px] h-[32px] rounded-md shrink-0 border border-neutral-700 bg-neutral-800"
                              style={{
                                background: getIconBackground(macro.icon, 0.5),
                              }}
                            ></div>
                            <div className="min-w-0 flex-1">
                              <div className="text-sm font-semibold truncate">
                                {macro.name}
                              </div>
                              <div className="text-xs text-neutral-400 truncate">
                                {getDisplayTextForMacroLine(
                                  lines[0] || "",
                                  searchableActionItems,
                                ) || "Empty macro"}
                              </div>
                              <div className="text-[11px] text-neutral-500 mt-1">
                                {Math.min(lines.length, MACRO_SLOT_COUNT)} /{" "}
                                {MACRO_SLOT_COUNT} slots
                                {macro.dirty ? " • unsaved" : ""}
                              </div>
                            </div>
                          </div>
                        </button>
                      );
                    })}

                    {filteredMacros.length === 0 && (
                      <div className="rounded-lg border border-dashed border-neutral-700 p-4 text-sm text-neutral-400 text-center">
                        No macros match your search.
                      </div>
                    )}
                  </div>
                </section>

                <section className="flex-1 rounded-lg border border-neutral-700 bg-neutral-950/65 p-4 flex flex-col overflow-hidden">
                  {!currentMacro && (
                    <div className="h-full flex items-center justify-center text-neutral-400 text-sm">
                      Create or select a macro to start building actions.
                    </div>
                  )}

                  {currentMacro && (
                    <div className="flex flex-col flex-1 min-h-0">
                      <div className="flex items-start justify-between gap-4 mb-4">
                        <div className="flex items-center gap-3">
                          <button
                            onClick={() =>
                              setIsChangingIcon((current) => !current)
                            }
                            className="relative w-[64px] h-[64px] rounded-md border border-neutral-700 bg-neutral-800 shrink-0"
                            style={{
                              background: getIconBackground(
                                currentMacro.icon,
                                1,
                              ),
                            }}
                          >
                            {isChangingIcon && (
                              <div className="absolute left-0 top-[78px] z-20 w-[420px] rounded-lg border border-neutral-700 bg-neutral-950 p-4 shadow-2xl">
                                <div className="flex items-center justify-between mb-3">
                                  <div>
                                    <div className="font-semibold">
                                      Choose Icon
                                    </div>
                                    <div className="text-xs text-neutral-400">
                                      Pick the icon shown on your macro bar.
                                    </div>
                                  </div>
                                  <button
                                    onClick={() => setIsChangingIcon(false)}
                                    className="text-xs text-neutral-400 hover:text-white"
                                  >
                                    Close
                                  </button>
                                </div>

                                <div className="max-h-[280px] overflow-y-auto grid grid-cols-5 gap-2 pr-1">
                                  {ICON_CHOICES.map((spell) => (
                                    <button
                                      key={spell.spellId}
                                      onClick={() => {
                                        updateMacro(
                                          currentMacro.objectId,
                                          (macro) => ({
                                            ...macro,
                                            icon: spell.spellId,
                                            dirty: true,
                                          }),
                                        );
                                        setIsChangingIcon(false);
                                      }}
                                      className="w-[64px] h-[64px] rounded-md border border-neutral-700 bg-neutral-900"
                                      style={{
                                        background: renderSpellIcon(
                                          spell.iconLocation,
                                        ),
                                      }}
                                    ></button>
                                  ))}
                                </div>
                              </div>
                            )}
                          </button>

                          <div>
                            <input
                              value={currentMacro.name}
                              onChange={(event) =>
                                updateMacro(currentMacro.objectId, (macro) => ({
                                  ...macro,
                                  name: event.target.value,
                                  dirty: true,
                                }))
                              }
                              className="bg-transparent text-2xl font-semibold focus:outline-none w-[320px]"
                            />
                            <div className="text-sm text-neutral-400 mt-1">
                              Search once, add actions into three slots, then
                              save the macro to use it in game.
                            </div>
                          </div>
                        </div>

                        <DAoCButton
                          className="py-3 px-4 text-sm"
                          onClick={() => void saveCurrentMacro()}
                        >
                          Save Macro
                        </DAoCButton>
                      </div>

                      {overflowActionCount > 0 && (
                        <div className="mb-4 rounded-lg border border-amber-700/70 bg-amber-950/20 px-4 py-3 text-sm text-amber-200">
                          This macro has {overflowActionCount} extra saved
                          action{overflowActionCount === 1 ? "" : "s"}. This
                          simplified editor only manages the first three slots.
                        </div>
                      )}

                      <div className="grid grid-cols-3 gap-3 mb-4">
                        {currentMacroSlots.map((slot, index) => (
                          <button
                            key={index}
                            onClick={() => setActiveSlotIndex(index)}
                            className={`rounded-lg border p-4 text-left ${
                              activeSlotIndex === index
                                ? "border-amber-300 bg-amber-950/20"
                                : "border-neutral-800 bg-neutral-900/70"
                            }`}
                          >
                            <div className="flex items-start justify-between gap-3 mb-3">
                              <div>
                                <div className="text-[11px] uppercase tracking-wide text-neutral-400">
                                  Slot {index + 1}
                                </div>
                                {slot && (
                                  <div className="text-[11px] uppercase tracking-wide text-amber-300 mt-1">
                                    {getLineTone(slot)}
                                  </div>
                                )}
                              </div>
                              {slot && (
                                <button
                                  onClick={(event) => {
                                    event.stopPropagation();
                                    clearSlot(index);
                                  }}
                                  className="text-xs text-neutral-400 hover:text-white"
                                >
                                  Clear
                                </button>
                              )}
                            </div>

                            {!slot && (
                              <div className="text-sm text-neutral-500">
                                Search below and click a spell, style, or
                                ability to place it here.
                              </div>
                            )}

                            {slot && (
                              <div className="flex items-center gap-3">
                                <div
                                  className="w-[32px] h-[32px] rounded-md border border-neutral-700 bg-neutral-800 shrink-0"
                                  style={{
                                    background: getIconBackground(
                                      currentMacroSlotSkills[index]?.icon,
                                      0.5,
                                    ),
                                  }}
                                ></div>
                                <div className="text-sm break-words min-w-0">
                                  {currentMacroSlotSkills[index]?.name ||
                                    getDisplayTextForMacroLine(
                                      slot,
                                      searchableActionItems,
                                    )}
                                </div>
                              </div>
                            )}
                          </button>
                        ))}
                      </div>

                      <div className="rounded-lg border border-neutral-800 bg-neutral-900/60 p-3 flex flex-col min-h-0 flex-1">
                        <div className="mb-3">
                          <div className="font-semibold">Action Search</div>
                          <div className="text-xs text-neutral-400">
                            Searching matches spells, abilities, and styles
                            together. Selected results go into slot{" "}
                            {activeSlotIndex + 1}.
                          </div>
                        </div>

                        <input
                          value={builderSearch}
                          onChange={(event) =>
                            setBuilderSearch(event.target.value)
                          }
                          placeholder="Search spells, abilities, and styles"
                          className="mb-3 bg-neutral-950 border border-neutral-700 rounded-md px-3 py-2 text-sm focus:outline-none focus:border-amber-300"
                        />

                        <div className="overflow-y-auto grid grid-cols-2 gap-2 pr-1">
                          {filteredActionItems.map((skill) => (
                            <button
                              key={`${skill.builderType}-${skill.id}-${skill.lineKey || skill.name}`}
                              onClick={() => assignActionToSlot(skill)}
                              className="text-left rounded-lg border border-neutral-800 bg-neutral-950/70 px-3 py-3 hover:border-neutral-600"
                            >
                              <div className="flex items-center gap-3">
                                <div
                                  className="w-[32px] h-[32px] rounded-md border border-neutral-700 bg-neutral-800 shrink-0"
                                  style={{
                                    background: getIconBackground(
                                      skill.icon,
                                      0.5,
                                    ),
                                  }}
                                ></div>
                                <div className="min-w-0 flex-1">
                                  <div className="text-sm font-semibold truncate">
                                    {skill.name}
                                  </div>
                                  <div className="text-xs text-neutral-400 truncate">
                                    {skill.lineName ||
                                      skill.category ||
                                      "Ready to add"}
                                  </div>
                                </div>
                                <div className="shrink-0 rounded-full border border-neutral-700 px-2 py-1 text-[10px] uppercase tracking-wide text-neutral-300">
                                  {BUILDER_LABELS[skill.builderType]}
                                </div>
                              </div>
                            </button>
                          ))}

                          {filteredActionItems.length === 0 && (
                            <div className="col-span-2 rounded-lg border border-dashed border-neutral-700 px-4 py-10 text-center text-sm text-neutral-400">
                              Nothing matched your search.
                            </div>
                          )}
                        </div>
                      </div>
                    </div>
                  )}
                </section>
              </div>
            )}

            {!isLoading && pageTab === "popular" && (
              <div className="h-[640px] rounded-lg border border-neutral-700 bg-neutral-950/65 p-4 flex flex-col">
                <div className="flex items-center justify-between gap-4 mb-4">
                  <div>
                    <div className="text-xl font-semibold">Popular Macros</div>
                    <div className="text-sm text-neutral-400 mt-1">
                      Mocked starter macros for now. Click one to copy it to
                      your character instantly.
                    </div>
                  </div>

                  <input
                    value={popularSearch}
                    onChange={(event) => setPopularSearch(event.target.value)}
                    placeholder="Search templates"
                    className="w-[240px] bg-neutral-950 border border-neutral-700 rounded-md px-3 py-2 text-sm focus:outline-none focus:border-amber-300"
                  />
                </div>

                <div className="overflow-y-auto pr-1 grid grid-cols-2 gap-3">
                  {filteredPopularMacros.map((template) => (
                    <div
                      key={template.id}
                      className="rounded-lg border border-neutral-800 bg-neutral-900/60 p-4 flex flex-col"
                    >
                      <div className="flex items-start gap-3 mb-3">
                        <div
                          className="w-[64px] h-[64px] rounded-md border border-neutral-700 bg-neutral-800 shrink-0"
                          style={{
                            background: getIconBackground(template.icon, 1),
                          }}
                        ></div>
                        <div className="min-w-0 flex-1">
                          <div className="text-lg font-semibold">
                            {template.name}
                          </div>
                          <div className="text-sm text-neutral-400">
                            {template.description}
                          </div>
                        </div>
                      </div>

                      <div className="flex flex-wrap gap-2 mb-3">
                        {template.tags.map((tag) => (
                          <div
                            key={tag}
                            className="px-2 py-1 rounded-full bg-neutral-950 border border-neutral-700 text-[11px] uppercase tracking-wide text-neutral-300"
                          >
                            {tag}
                          </div>
                        ))}
                      </div>

                      <div className="rounded-md border border-neutral-800 bg-neutral-950/70 p-3 text-sm text-neutral-300 whitespace-pre-line mb-4 flex-1">
                        {buildMacroCommand(
                          getMacroLines(template.command)
                            .slice(0, MACRO_SLOT_COUNT)
                            .map((line) => getDisplayTextForMacroLine(line)),
                        )}
                      </div>

                      <DAoCButton
                        className="py-3 text-sm"
                        onClick={() => void onAddPopularMacro(template)}
                      >
                        Add To Character
                      </DAoCButton>
                    </div>
                  ))}

                  {filteredPopularMacros.length === 0 && (
                    <div className="col-span-2 rounded-lg border border-dashed border-neutral-700 px-4 py-16 text-center text-sm text-neutral-400">
                      No popular macros matched your search.
                    </div>
                  )}
                </div>
              </div>
            )}
          </div>
        </main>
      </div>
    </BTUIWindow>
  );
}

export default Macros;
