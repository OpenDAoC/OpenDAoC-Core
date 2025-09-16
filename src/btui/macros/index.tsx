import { useEffect, useState } from "react";
import "./../shared.css";
import "./../components/tooltip.css";

import "react-toastify/dist/ReactToastify.css";

import { getCurrentWebviewWindow } from "@tauri-apps/api/webviewWindow";

import icon_data from "../../data/icon_data.json";
import DAoCButton from "../components/DAoCButton";
import { useListen } from "../../hooks/useListen";
import { createMacro, getMacros } from "../api/macros";
import { useInterval } from "../../hooks/useInterval";
import { MessageType } from "../../websockets/MessageType";
import { renderSpellIcon, WindowType } from "../../util";
import BTUIWindow from "../components/BTUIWindow";

export class Macro {
    objectId?: string;
    name!: string;
    icon!: number;
    command!: string;
    dirty?: boolean;
}
class Icon {
    xIndex!: number;
    yIndex!: number;
}
const icons: Icon[] = [];
let xIndex = 0;
let yIndex = 75;
for (let i = 0; i < 64; i++) {
    //10x10
    icons.push({
        xIndex,
        yIndex,
    });
    xIndex += 75;
    if (xIndex >= 750) {
        xIndex = 0;
        yIndex += 75;
    }
}
console.log("[Macros] icons", icons);
let spells: Array<any> = [];
for (let i = 0; i <= 500; i += 7) {
    spells.push(icon_data[i]);
}
console.log("[Macros] spells", spells);

function Macros() {
    const handleWebsocketMsg = (message: any) => {
        if (message.payload.Type == MessageType.ClientState) {
            //close the window when client state changes
            getCurrentWebviewWindow().destroy();
        }
    };
    useListen("websocketmessage", handleWebsocketMsg);

    const slots = [
        1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 1, 2, 5, 8, 3, 4, 5, 6, 7, 12, 13,
        14, 15, 16,
    ];

    const [existingMacros, setExistingMacros] = useState<Macro[]>([]);

    const [currentMacro, setCurrentMacro] = useState<Macro | undefined>(undefined);

    const [commandHelper, setCommandHelper] = useState<"" | "cast" | "style" | "target">("");

    useEffect(() => {
        if (currentMacro) {
            const newArr = [...existingMacros];
            for (let macro of newArr) {
                if (macro.objectId === currentMacro.objectId) {
                    macro.command = currentMacro.command;
                    macro.name = currentMacro.name;
                    macro.icon = currentMacro.icon;
                    macro.dirty = currentMacro.dirty;
                    console.log("[Macros] updated");
                }
            }
            setExistingMacros(newArr);
        }
    }, [currentMacro]);
    const [isChangingIcon, setIsChangingIcon] = useState(false);

    useEffect(() => {
        getExistingMacros();
    }, []);

    const getExistingMacros = async () => {
        let respBody = await getMacros();
        console.log("[Macros] results", respBody);
        if (!respBody.macros) {
            alert("Error getting macros items");
        } else {
            setExistingMacros(respBody.macros);
        }
    };

    const saveMacro = async () => {
        if (!currentMacro) return;

        const response = await createMacro(currentMacro);
        if (response.error) {
            alert("Failed to list item: " + response.error);
        }
        getExistingMacros();
    };

    useInterval(async () => {
        let updated = 0;
        for (let macro of existingMacros) {
            if (!macro.objectId) continue;
            if (!macro.dirty) continue;
            console.log("[Macros] Saving macro", macro.objectId);
            await createMacro(macro);
            macro.dirty = false;
            updated += 1;
        }
        if (updated > 0) {
            setExistingMacros([...existingMacros]);
        }
    }, 1000);

    const onCreateMacro = async () => {
        const macro: Macro = {
            objectId: "",
            name: "New Macro",
            icon: 3624,
            command: "",
            dirty: false,
        };
        const response = await createMacro(macro);
        macro.objectId = response.objectId;
        setExistingMacros((a) => [...a, macro]);
        setCurrentMacro(macro);
    };
    const getBrightnessAmountForItem = (item: any) => {
        if (!currentMacro) return 100;
        if (currentMacro?.objectId === item.objectId) return 130;

        return 40;
    };
    const [, setCursorPosition] = useState(0);

    const handleCursorPosition = (event: any) => {
        // Getting the current cursor position
        const position = event.target.selectionStart;
        console.log("[Macros] handleCursorPositionhandleCursorPosition", position);
        setCursorPosition(position);
    };
    const addToMacro = (text: string) => {
        const macro: Macro = Object.assign(new Macro(), currentMacro!);

        macro.command = macro.command + text + "\n";
        macro.dirty = true;
        setCurrentMacro(macro);
    };
    return (
        <BTUIWindow containerClassName="bg w-[461px] h-[756px]" type={WindowType.Macros}>
            <div id="mainBTUI">
                <main className="relative pl-[11px] pr-[34px] bg_61p select-none text-base rounded-md text-white">
                    <div
                        data-tauri-drag-region
                        className=" h-[42px] leading-[40px] absolute top-[0px] font-bold text-lg left-0 w-full text-center"
                    >
                        Macros
                    </div>
                    <button
                        onClick={() => getCurrentWebviewWindow().minimize()}
                        className="absolute right-[0px] top-0 w-[30px] h-[30px]"
                    ></button>
                    <div className="w-full p-4 pt-14 h-full">
                        <div className="h-[655px] w-full flex flex-col">
                            <div className="overflow-y-scroll flex justify-start items-start flex-wrap gap-4">
                                <div className="w-full flex justify-start items-start flex-wrap gap-[30px]">
                                    {existingMacros?.map((macro) => {
                                        return (
                                            <button
                                                onClick={() => setCurrentMacro(macro)}
                                                className=" rounded-md w-[64px] h-[64px]"
                                                style={{
                                                    filter: `brightness(${getBrightnessAmountForItem(
                                                        macro,
                                                    )}%)`,
                                                    background: renderSpellIcon(
                                                        icon_data.find(
                                                            (a) => a.spellId === macro!.icon,
                                                        )?.iconLocation,
                                                    ),
                                                }}
                                            >
                                                <div className="text-xs opacity-50">
                                                    {macro.name}
                                                </div>
                                            </button>
                                        );
                                    })}
                                    {slots.map((_, index) => {
                                        if (existingMacros.length + index >= 30) return null;
                                        return (
                                            <button
                                                onClick={() => onCreateMacro()}
                                                className="relative rounded-md w-[64px] h-[64px] bg-neutral-800 border border-neutral-600"
                                            >
                                                <svg
                                                    xmlns="http://www.w3.org/2000/svg"
                                                    fill="none"
                                                    viewBox="0 0 24 24"
                                                    strokeWidth={1.5}
                                                    stroke="currentColor"
                                                    className="alignMiddle2 w-6 h-6"
                                                >
                                                    <path
                                                        strokeLinecap="round"
                                                        strokeLinejoin="round"
                                                        d="M12 4.5v15m7.5-7.5h-15"
                                                    />
                                                </svg>
                                            </button>
                                        );
                                    })}
                                </div>
                            </div>

                            <div className="w-full flex justify-start items-center mt-2 gap-2">
                                <button
                                    onClick={() => setIsChangingIcon(!isChangingIcon)}
                                    className="relative shrink-0 rounded-md w-[64px] h-[64px] "
                                    style={{
                                        background: renderSpellIcon(
                                            icon_data.find((a) => a.spellId === currentMacro?.icon)
                                                ?.iconLocation,
                                        ),
                                    }}
                                >
                                    {isChangingIcon && currentMacro && (
                                        <div className="bg_61p absolute left-[0px] top-[-16px] w-[420px] z-10 bg-neutral-700 rounded-md p-6 py-16 pb-4 pr-12">
                                            <div className="absolute left-0 top-[5px] w-full font-bold text-xl">
                                                Select an Icon
                                            </div>
                                            <div className=" flex  h-[300px]  justify-start items-start flex-wrap gap-[7px] overflow-y-scroll">
                                                {spells.map((spell) => {
                                                    return (
                                                        <button
                                                            onClick={() =>
                                                                setCurrentMacro({
                                                                    ...currentMacro,
                                                                    dirty: true,
                                                                    command: currentMacro?.command,
                                                                    objectId:
                                                                        currentMacro!.objectId,
                                                                    icon: spell.spellId,
                                                                    name: currentMacro!.name,
                                                                })
                                                            }
                                                            className="relative rounded-md w-[64px] h-[64px]"
                                                            style={{
                                                                background: renderSpellIcon(
                                                                    spell.iconLocation,
                                                                ),
                                                            }}
                                                        ></button>
                                                    );
                                                })}
                                            </div>
                                        </div>
                                    )}
                                </button>
                                {currentMacro && (
                                    <>
                                        <input
                                            value={currentMacro?.name}
                                            onChange={(e) =>
                                                setCurrentMacro({
                                                    ...currentMacro,
                                                    name: e.target.value,
                                                    dirty: true,
                                                })
                                            }
                                            className=" bg-transparent focus:outline-none focus:border-none  text-2xl"
                                        />
                                    </>
                                )}
                            </div>
                            {currentMacro && (
                                <div className="mt-2 w-full">
                                    <div className="text-base text-left">Enter Macro Commands:</div>
                                    <div className="flex justify-start items-center gap-2 mb-2 flex-wrap">
                                        <DAoCButton
                                            className="py-3 text-sm"
                                            onClick={() => {
                                                setCommandHelper("cast");
                                            }}
                                        >
                                            Cast
                                        </DAoCButton>
                                        <DAoCButton
                                            className="py-3 text-sm"
                                            onClick={() => {
                                                setCommandHelper("style");
                                            }}
                                        >
                                            Style
                                        </DAoCButton>
                                        <DAoCButton
                                            className="py-3 text-sm"
                                            onClick={() => {
                                                setCommandHelper("target");
                                            }}
                                        >
                                            Target
                                        </DAoCButton>
                                    </div>
                                    <div className="relative w-full">
                                        <textarea
                                            placeholder="/target self                                                                        /cast spellname                                                                        /bind                                                                              /dance                                                                        /style style name"
                                            style={{ resize: "none" }}
                                            value={currentMacro?.command}
                                            onKeyUp={handleCursorPosition}
                                            onChange={(e) => {
                                                console.log("[Macros] changed", e);
                                                setCurrentMacro({
                                                    ...currentMacro,
                                                    command: e.target.value,
                                                    dirty: true,
                                                });
                                            }}
                                            className="bg-neutral-800 w-full border-2 border-neutral-700 rounded-lg focus:border-neutral-500 focus:outline-none p-1 text-base"
                                            rows={8}
                                        />
                                        {commandHelper === "cast" && (
                                            <div className="absolute left-0 top-0 w-full bg-neutral-900">
                                                <div>Enter a spell to cast</div>
                                                <input className="text-black px-2" />
                                            </div>
                                        )}
                                        {commandHelper === "target" && (
                                            <div className="absolute left-0 top-0 w-full bg-neutral-900">
                                                <div>Select the type of target</div>
                                                <div className="w-full flex justify-between items-center gap-2 mb-2 flex-wrap">
                                                    <button
                                                        className="py-1 text-sm border border-neutral-600 rounded-md px-8"
                                                        onClick={() => {
                                                            addToMacro("/target self");
                                                            setCommandHelper("");
                                                        }}
                                                    >
                                                        Self
                                                    </button>
                                                    <button
                                                        className="py-1 text-sm border border-neutral-600 rounded-md px-8"
                                                        onClick={() => {
                                                            addToMacro("/target leader");
                                                            setCommandHelper("");
                                                        }}
                                                    >
                                                        Group Leader
                                                    </button>
                                                    <button
                                                        className="py-1 text-sm border border-neutral-600 rounded-md px-8"
                                                        onClick={() => {
                                                            addToMacro("/target pet");
                                                            setCommandHelper("");
                                                        }}
                                                    >
                                                        Pet
                                                    </button>
                                                </div>
                                            </div>
                                        )}
                                    </div>
                                </div>
                            )}
                        </div>
                        <div className="mt-auto w-full flex justify-between items-center py-2">
                            <DAoCButton
                                onClick={() => {
                                    onCreateMacro();
                                }}
                                className="py-4"
                            >
                                Create Macro
                            </DAoCButton>
                            <DAoCButton
                                onClick={() => {
                                    saveMacro();
                                }}
                                className="py-4"
                            >
                                Save Macro
                            </DAoCButton>
                        </div>
                    </div>
                </main>
            </div>
        </BTUIWindow>
    );
}
export default Macros;
