import { getCurrent } from "@tauri-apps/api/webview";
import { getCurrent as getCurrentWindow } from '@tauri-apps/api/window';
import { useEffect, useState } from "react";
import { useClientStore } from "../../store/clientStore";
import { useListen } from "../../hooks/useListen";
import { isInExecutable } from "../../http/http";
import { LogicalSize } from "@tauri-apps/api/window";



interface Props {
    children: any;
    width: number;
}

export default function BTUIWindow({ children, width }: Props) {


    const isWindowActive = useClientStore((state) => state.isWindowActive);
    const [isIngame, setIsIngame] = useState<boolean>(true);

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
            const textScale = window.devicePixelRatio; 

            const webViewSize = await getCurrent().size();
            var offsetWidth = 0 + (width* textScale);
            var offsetHeight = 0 + container.clientHeight * textScale;
            console.log("autosize: eChanging window size to " + offsetWidth + " (" + width + ")", {
                clientWidth: container.clientWidth,
                realOffsetWidth: container.offsetWidth,
                offsetWidth,
                offsetHeight, textScale

            })
            getCurrentWindow().setSize(new LogicalSize(offsetWidth, offsetHeight));
            //  getCurrent().setSize(new LogicalSize(offsetWidth, offsetHeight));


        }
        dstuff();
    }, [children]);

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
        //e.preventDefault();
    }

    return (
        <> 
            <main className={`${isWindowActive && isIngame ? 'block' : 'pointer-events-none  hidden'}`} onContextMenu={(e: any) => onContextMenu(e)}>
                {children}
            </main>
        </>
    )

}
