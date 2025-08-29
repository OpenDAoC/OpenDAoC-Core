import { getCurrentWebviewWindow } from "@tauri-apps/api/webviewWindow";
import { useEffect, useRef, useState } from "react";
import { useClientStore } from "../../store/clientStore";
import { useListen } from "../../hooks/useListen";
import { isInExecutable } from "../../http/http";
import { listen } from "@tauri-apps/api/event";
import { MessageType } from "../../websockets/MessageType";

import * as fs from "@tauri-apps/plugin-fs";
import { BaseDirectory } from "@tauri-apps/api/path";
import { WindowType } from "../../util";
import DAoCButton from "./DAoCButton";
import { LogicalSize } from "@tauri-apps/api/dpi";
import { Channel, invoke } from "@tauri-apps/api/core";
import { message } from "@tauri-apps/plugin-dialog";
//import { openWindow } from "../../websockets/handlers/OpenWindowHandler";
//import { invoke } from "@tauri-apps/api/core";

let ws = 1;

type MajorEvents =
    | {
          event: "actwin";
          data: {
              btui: boolean;
              daoc: boolean;
          };
      }
    | {
          event: "keybind";
          data: {
              keybind: string;
          };
      };

interface Props {
    containerClassName: string;
    type: WindowType;
    children: any;
    style?: any;
    onWebsocketMessage?: (message: any) => void;
    width?: number;
    height?: number;
}

export default function BTUIWindow({
    width,
    height,
    style,
    containerClassName,
    type,
    children,
    onWebsocketMessage,
}: Props) {
    // const isWindowActive = useClientStore((state) => state.isWindowActive);
    const [isBTUIWindowActive, setIsBTUIWindowActive] = useState<boolean>(false);
    const [isGameWindowActive, setIsGameWindowActive] = useState<boolean>(true);
    //const [isClosed, setIsClosed] = useState<boolean>(false);
    const [isIngame, setIsIngame] = useState<boolean>(true);
    const messages = useClientStore((state) => state.messages);
    const setMessages = useClientStore((state) => state.setMessages);
    // const [number, setNumber] = useState<number>(0);
    useEffect(() => {
        console.log("[BTUIWindow] Location changed", window.location);
        const queryString = window.location.search;
        const urlParams = new URLSearchParams(queryString);
        console.log("[BTUIWindow] urlParams", urlParams);
        const wss = Number(urlParams.get("windowScale")) || 1;
        console.log("[BTUIWindow] windowScale", wss);
        setWindowScale(wss);
        ws = wss;
    }, [window.location]);
    useEffect(() => {
        /*
        getCurrentWebviewWindow().onMoved(({ payload: position }) => {
            console.log('Window moved', position);
        });*/
        if (isInExecutable()) {
            /*
            try {
                fs.readTextFile(`data/window_${WindowType[type]}`, { baseDir: BaseDirectory.Resource }).then((data) => {
                    const pos = JSON.parse(data);
                    console.log(`[BTUIWindow] Read file :)`, pos);
                    getCurrentWebviewWindow().setPosition(new LogicalPosition(pos.x, pos.y));
                }).catch((e) => {
                    console.error(e);
                });
            }
            catch (e) {

            }*/

            try {
                getCurrentWebviewWindow().onCloseRequested(async (_event: any) => {
                    const pos = await getCurrentWebviewWindow().outerPosition();
                    const scaleFactor = await (await getCurrentWebviewWindow()).scaleFactor();
                    pos.x = pos.x / scaleFactor;
                    pos.y = pos.y / scaleFactor;
                    const windowSettings = {
                        ...pos,
                        windowScale: ws,
                    };
                    console.log("[BTUIWindow] SAING");
                    console.log("[BTUIWindow] SAING");
                    console.log("[BTUIWindow] SAING");
                    try {
                        await fs.writeTextFile(
                            `data/window_${WindowType[type]}`,
                            JSON.stringify(windowSettings),
                            { baseDir: BaseDirectory.Resource },
                        );
                    } catch (ex) {}
                });
            } catch (e) {}
        }
    }, []);

    useEffect(() => {
        let unlisten: any = null;
        if (isInExecutable()) {
            const subscribeEvent = async () => {
                unlisten = listen("websocketmessage", async (message: any) => {
                    if (message.payload.Type == MessageType.ClientState) {
                        //close the window when client state changes
                        // Lets not do this lol
                        //getCurrentWebviewWindow().close();
                        //window.location.reload();
                    }
                    if (onWebsocketMessage) {
                        onWebsocketMessage(message);
                    }
                    const nn = [...messages, message];
                    if (nn.length > 50) {
                        nn.shift();
                    }
                    setMessages(nn);
                });
            };
            subscribeEvent();
        }
        return () => {
            if (unlisten) {
                unlisten.then((f: any) => f());
            }
        };
    }, []);

    const handleClientStateUpdate = (wspayload: any) => {
        const { payload } = wspayload;
        setIsIngame(payload === 4);
    };
    useListen("clientstateupdate", handleClientStateUpdate);

    const handleIsGameActive = (payload: any) => {
        console.log("[BTUIWindow] isGameActive", payload.payload);
        let isActive = payload.payload == "true";

        if (!isActive) {
            getCurrentWebviewWindow().hide();
            getCurrentWebviewWindow().setIgnoreCursorEvents(true);
            getCurrentWebviewWindow().setAlwaysOnTop(false);
        }
        //setIsWindowActive(isActive);
    };

    const onEvent = new Channel<MajorEvents>();

    onEvent.onmessage = (message) => {
        console.log(`got download event ${JSON.stringify(message.event)}`);
    };

    invoke("start_active_window_check", { onEvent });
    //useListen("isGameActive", handleIsGameActive);

    // useListen("force_show", (payload: any) => {
    //     console.log("[BTUIWindow] FORCE SHOW", payload);
    //     console.log("[BTUIWindow] document.title", document.title);
    //     console.log("[BTUIWindow] path", window.location.pathname);

    //     if (payload.payload.url === window.location.pathname) {
    //         setIsClosed(false);
    //     }
    // });

    const [initialised, setInitialised] = useState(false);

    const lastWindowScale = useRef<number>(1);
    const [windowScale, setWindowScale] = useState<number>(1);

    useEffect(() => {
        async function dstuff() {
            try {
                const container = document.getElementById("mainBTUI");
                if (!container) {
                    console.error(`autosize: Container not loaded yet?`);
                    return;
                }
                let textScale = window.devicePixelRatio / lastWindowScale.current;
                const scaleFactor = await (await getCurrentWebviewWindow()).scaleFactor();

                console.log(`[BTUIWindow] textScale: ${textScale}`);
                console.log(`[BTUIWindow] scaleFactor: ${scaleFactor}`);
                console.log(`[BTUIWindow] scaleFactor: ${scaleFactor}`);

                textScale = textScale / scaleFactor;
                //  textScale = windowScale / textScale;

                /*
                    Round 1:
                        Scale 1
                        devicePixelRatio: 1.1
                    Round 2:
                        Scale 0.5   



                    get the real via:
                        textScale = textScale 
                */

                const newScale = windowScale; // 0.5;

                // width = 500 base

                //last scale was 0.5, so now we're at 250, but the new scale is 200
                //so we need width = 1000

                //windowWidth / lastScale = (250 / 0.5) = 500

                /*
                var offsetWidth = 0 + (width * textScale);
                var offsetHeight = 0 + container.clientHeight * textScale;
                offsetWidth *= newScale;
                offsetHeight *= newScale;
                console.log(`[BTUIWindow] ${windowScale} (was ${lastWindowScale.current}) autoresize: eChanging window size to " + offsetWidth + " (" + width + ")`, {
                    clientWidth: container.clientWidth,
                    realOffsetWidth: container.offsetWidth,
                    offsetWidth,
                    offsetHeight, textScale,
                    screen: window.screen,
                    windowScale,
                    devicePixelRatio: window.devicePixelRatio,
                    scaleFactor


                })*/

                getCurrentWebviewWindow()
                    .setZoom(newScale)
                    .then(() => {
                        // alert(`Done? ${a}`)
                        if (width && height) {
                            var newWidth = width * textScale * newScale;
                            var newHeight = height * textScale * newScale;
                            console.log(
                                `[BTUIWindow] Changing window size to ${newWidth}x${newHeight}`,
                            );
                            getCurrentWebviewWindow().setSize(new LogicalSize(newWidth, newHeight));
                        } else {
                            alert("no width/height");
                        }
                    })
                    .catch(() => {
                        alert("problem");
                    });
                /*
           await Promise.allSettled([
               getCurrentWebview().setZoom(newScale),
               getCurrentWebviewWindow().
               //getCurrentWebviewWindow().setSize(new LogicalSize(offsetWidth, offsetHeight))
           ]);*/
                setInitialised(true);
            } catch (e) {
                console.error(`autosize: Error changing window size `, e);
            }
            //  getCurrentWebviewWindow().setSize(new LogicalSize(offsetWidth, offsetHeight));
            lastWindowScale.current = windowScale;
        }
        if (isInExecutable()) {
            dstuff();
        } else {
            setInitialised(true);
        }
    }, [windowScale]);

    // This is handled with hiding a window
    // useEffect(() => {
    //     try {
    //         if (isInExecutable()) {
    //             if (!isWindowActive || isClosed) {
    //                 //getCurrentWebviewWindow().minimize()
    //                 console.log("[BTUIWindow] ignore cursor!");
    //                 getCurrentWebviewWindow().setIgnoreCursorEvents(true);
    //             } else {
    //                 console.log("[BTUIWindow] need cursor!");
    //                 getCurrentWebviewWindow().setIgnoreCursorEvents(false);
    //             }
    //         }
    //     } catch (e) {}
    // }, [isWindowActive, isClosed]);

    const onContextMenu = async (e: any) => {
        let d = 3;
        if (d === 3) {
            e.preventDefault();
        }
    };

    const [showSettings, setShowSettings] = useState<boolean>(false);
    const changeScale = async (scale: number) => {
        //   getCurrentWebView().setZoom(scale);
        setWindowScale(scale);
        const pos = await getCurrentWebviewWindow().outerPosition();
        ws = scale;
        const windowSettings = {
            ...pos,
            windowScale: ws,
        };
        console.log("[BTUIWindow] SAING");
        await fs.writeTextFile(`data/window_${WindowType[type]}`, JSON.stringify(windowSettings), {
            baseDir: BaseDirectory.Resource,
        });
    };
    const renderContent = () => {
        if (showSettings) {
            return (
                <div className="pt-16 text-white px-8 bg-neutral-900">
                    <div className="font-bold">Window Scale</div>
                    <div className="flex justify-center items-center flex-wrap w-full gap-0">
                        <DAoCButton
                            onClick={() => {
                                changeScale(0.5);
                            }}
                            className="py-4"
                        >
                            50%
                        </DAoCButton>
                        <DAoCButton
                            onClick={() => {
                                changeScale(0.75);
                            }}
                            className="py-4"
                        >
                            75%
                        </DAoCButton>
                        <DAoCButton
                            onClick={() => {
                                changeScale(1.0);
                            }}
                            className="py-4"
                        >
                            100%
                        </DAoCButton>
                        <DAoCButton
                            onClick={() => {
                                changeScale(1.25);
                            }}
                            className="py-4"
                        >
                            125%
                        </DAoCButton>
                        <DAoCButton
                            onClick={() => {
                                changeScale(1.5);
                            }}
                            className="py-4"
                        >
                            150%
                        </DAoCButton>
                    </div>

                    <div className="flex justify-center items-center flex-wrap w-full gap-0 mt-16 font-bold">
                        <DAoCButton
                            onClick={() => {
                                setShowSettings(false);
                            }}
                            className="py-4"
                        >
                            Continue
                        </DAoCButton>
                    </div>
                </div>
            );
        }
        return children;
    };
    const alwaysShow = false;
    const onClickDragButton = async (e: React.MouseEvent<HTMLButtonElement, MouseEvent>) => {
        if (e.buttons === 1 && e.detail === 1) {
            e.preventDefault();
            //setWindowHasFocus(true)
            await getCurrentWebviewWindow().startDragging();

            setTimeout(() => {
                //  setWindowHasFocus(false);
            }, 5000);
        }
    };

    const onMainMouseDown = async (e: React.MouseEvent<HTMLElement, MouseEvent>) => {
        // Check for shift+left-click
        if (e.shiftKey && e.button === 0) {
            e.preventDefault();
            e.stopPropagation();
            e.nativeEvent.stopImmediatePropagation();
            // Small delay to avoid system-level hooks
            setTimeout(async () => {
                await getCurrentWebviewWindow().startDragging();
            }, 1);
        }
    };

    const mouseup = () => {};
    const stopKeyDown = (e: React.KeyboardEvent<HTMLButtonElement>) => {
        e.preventDefault();
    };

    const debugWindowState = false;
    return (
        <>
            {debugWindowState && (
                <div className="absolute top-0 left-0 bg-red-500 text-white p-4">
                    {isGameWindowActive ? "active" : "inactive"}
                    <br />
                    {isIngame ? "ingame" : "not ingame"}
                    <br />
                    {/* {isClosed ? "closed" : "open"} */}
                </div>
            )}
            <main
                tabIndex={-1}
                style={style}
                onFocus={(_e) => {
                    /*e.target.blur()*/
                }}
                onMouseUp={mouseup}
                onMouseDown={onMainMouseDown}
                id="mainBTUI"
                className={`${containerClassName} relative ${
                    alwaysShow || (isGameWindowActive && isIngame)
                        ? "block"
                        : "pointer-events-none  hidden"
                } ${initialised || alwaysShow ? "o" : "opacity-0"}`}
                onContextMenu={(e: any) => onContextMenu(e)}
            >
                {/*<div className="bg-red-500 text-white p-4">{initialised ? 'initialised' : ' not yet'}</div>*/}
                <button
                    tabIndex={-1}
                    id="btuidrag"
                    onMouseDown={(e) => onClickDragButton(e)}
                    onKeyDown={stopKeyDown}
                    className="absolute left-[0px] top-0 w-[20px] h-[20px] cursor-move z-10 "
                ></button>
                <button
                    tabIndex={-1}
                    onClick={() => {
                        try {
                            /*getCurrentWebviewWindow().close();*/ //setWindowHasFocus(false);
                            const currentWindow = getCurrentWebviewWindow();
                            currentWindow.hide();
                            currentWindow.setIgnoreCursorEvents(true);
                            //setIsClosed(true);
                            console.log("[BTUIWindow] clicked");
                        } catch (err) {}
                    }}
                    className="absolute z-10 right-[0px] top-0 w-[30px] h-[30px]"
                ></button>
                <button
                    tabIndex={-1}
                    onClick={() => {
                        setShowSettings(true);
                    }}
                    className="absolute z-10 bottom-[0px] right-0  w-[20px] h-[20px] p-2"
                >
                    <svg
                        xmlns="http://www.w3.org/2000/svg"
                        fill="none"
                        viewBox="0 0 24 24"
                        strokeWidth={1.5}
                        stroke="#FFFFFF"
                        className="size-3"
                    >
                        <path
                            strokeLinecap="round"
                            strokeLinejoin="round"
                            d="m4.5 4.5 15 15m0 0V8.25m0 11.25H8.25"
                        />
                    </svg>
                </button>
                <div className="h-full">{renderContent()}</div>
            </main>
        </>
    );
}
