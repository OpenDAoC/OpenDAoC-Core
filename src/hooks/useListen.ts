import { listen, UnlistenFn } from "@tauri-apps/api/event";
import { useEffect, useRef } from "react";
import { isInExecutable } from "../http/http";
export function useListen(key: string, callback: (param: any) => void) {
    const unlisten = useRef<UnlistenFn>(undefined);
    useEffect(() => {
        let isMounted = true;

        if (unlisten.current) {
            unlisten.current();
        }

        if (isInExecutable() && isMounted) {
            const subscribe = async () => {
                try {
                    const unsub = await listen(key, callback);
                    if (isMounted) {
                        unlisten.current = unsub;
                    }
                } catch (e) {
                    console.error("[Hooks: listen] Error subscribing to event", e);
                }
            };
            subscribe();
        }

        return () => {
            isMounted = false;
            if (unlisten.current) {
                try {
                    unlisten.current();
                } catch (e) {
                    console.error("[Hooks: listen] Error during unlisten", e);
                }
            }
        };
    }, []);
}
