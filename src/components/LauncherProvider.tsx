import { useClientStore } from "../store/clientStore";
import { useQuery } from "@tanstack/react-query";
//import { invoke } from "@tauri-apps/api/core";
import { useListen } from "../hooks/useListen";

interface Props {}

export default function LauncherProvider({}: Props) {
    //const clientStore = useClientStore();

    const isInInput = useClientStore((a) => a.isInInput);
    useListen("request-focus-change", async (_event: any) => {
        //console.log("requestfocusChange", isInInput);
        //console.log("requestfocuschange  document.activeElement " + document.activeElement?.tagName ,  document.activeElement);
        if (
            document.activeElement?.tagName === "INPUT" ||
            document.activeElement?.tagName === "TEXTAREA"
        ) {
            return;
        }
        if (document.activeElement?.tagName === "BODY") {
            return;
        }
        if (isInInput) {
            return;
        }
        //console.log("requestfocuschange calling changeToGame");
        // await invoke('dotnet_request', {
        //     request: JSON.stringify({ controller: 'home', action: 'changeToGame', data: document.activeElement?.tagName})
        // })
    });
    // const {} = useQuery({
    //     queryKey: ["launcher_config"],
    //     queryFn: async () => {
    //         try {
    //             // const response: any = await invoke('dotnet_request', {
    //             //     request: JSON.stringify({ controller: 'home', action: 'appConfig' })
    //             // })
    //             //console.log("launcherConfig", response)
    //             //clientStore.setConfig(JSON.parse(response).data);
    //             //return response;
    //         } catch (e) {
    //             return null;
    //         }
    //     },
    //     enabled: true,
    //     staleTime: 120000,
    // });
    /*
     
    const response = await invoke('dotnet_request', {
      request: JSON.stringify({ controller: 'home', action: 'greet', data: "josh" })
    })*/
    // const clientStore = useClientStore();
    /*
    useInterval(
        async () => {
            if (isInExecutable()) {
                const daocActive: boolean = await invoke("is_daoc_active");
                const storeisWindowActive = useClientStore.getState().isWindowActive
                if (daocActive !== storeisWindowActive) {
                    //emit("daocActiveChanged", daocActive)
                    console.log("Updated to", {
                        daocActive,
                        storeisWindowActive
                    });
                    clientStore.setIsWindowActive(daocActive)
                    // useClientStore.setState({ isWindowActive: daocActive })
                }
            }
        }, 500
    )*/
    return <></>;
}
