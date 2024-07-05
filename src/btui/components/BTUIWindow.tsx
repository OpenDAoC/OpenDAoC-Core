import { getCurrent, getCurrent as getCurrentWindow } from '@tauri-apps/api/window';
import { useEffect, useState } from "react";
import { useClientStore } from "../../store/clientStore";
import { useListen } from "../../hooks/useListen";
import { isInExecutable } from "../../http/http";
import { LogicalSize } from "@tauri-apps/api/window";
import { listen } from '@tauri-apps/api/event';
import { MessageType } from '../../websockets/MessageType';



interface Props {
    children: any;
    width: number;
    onWebsocketMessage?: (message: any) => void;
}

export default function BTUIWindow({ children, width, onWebsocketMessage }: Props) {


    const isWindowActive = useClientStore((state) => state.isWindowActive);
    const [isIngame, setIsIngame] = useState<boolean>(true);
    const messages = useClientStore((state) => state.messages);
    const setMessages = useClientStore((state) => state.setMessages);

    useEffect(() => {

        let unlisten: any = null;
        if (isInExecutable()) {
            const subscribeEvent = async () => {
                unlisten = listen("websocketmessage", async (message: any) => {
                    if (message.payload.Type == MessageType.ClientState) {
                        //close the window when client state changes
                        getCurrentWindow().close();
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
        }
    }, []);

    const handleClientStateUpdate = (wspayload: any) => {
        const { payload } = wspayload;
        setIsIngame(payload === 4);
    };
    useListen('clientstateupdate', handleClientStateUpdate);

    useEffect(() => {
        async function dstuff() {

            const container = document.getElementById('mainBTUI');
            if (!container) {
                console.error(`autosize: Container not loaded yet?`);
                return;
            }
            console.log("container", container);
            let textScale = window.devicePixelRatio;
            const scaleFactor = await (await getCurrent()).scaleFactor();
            textScale = textScale / scaleFactor;

            var offsetWidth = 0 + (width * textScale);
            var offsetHeight = 0 + container.clientHeight * textScale;
            /*console.log("aaautosize: eChanging window size to " + offsetWidth + " (" + width + ")", {
                clientWidth: container.clientWidth,
                realOffsetWidth: container.offsetWidth,
                offsetWidth,
                offsetHeight, textScale,
                screen: window.screen

            })*/
            try {
                getCurrentWindow().setSize(new LogicalSize(offsetWidth, offsetHeight));
            }
            catch (e) {

            }
            //  getCurrent().setSize(new LogicalSize(offsetWidth, offsetHeight));


        }
        dstuff();
    }, []);

    useEffect(() => {
        try {
            if (isInExecutable()) {
                if (!isWindowActive) {
                    //getCurrent().minimize()
                    getCurrentWindow().setIgnoreCursorEvents(true);
                } else {
                    getCurrentWindow().setIgnoreCursorEvents(false);
                }
            }
        }
        catch (e) {

        }
    }, [isWindowActive]);

    const onContextMenu = async (e: any) => {
        e.preventDefault();
    }

    return (
        <>
            <main className={`${false || (isWindowActive && isIngame) ? 'block' : 'pointer-events-none  hidden'}`} onContextMenu={(e: any) => onContextMenu(e)}>
                {children}
            </main>
        </>
    )

}
