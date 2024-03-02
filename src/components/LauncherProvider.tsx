import { invoke } from "@tauri-apps/api";
import { useClientStore } from "../store/clientStore";
import { useInterval } from "../hooks/useInterval";



interface Props {
}

export default function LauncherProvider({  }: Props) {


    const clientStore = useClientStore();
    useInterval(
        async () => {
            if (window.__TAURI__) {
                const daocActive: boolean = await invoke("isDAoCActive");
                console.log("daocActive", daocActive);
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
        }, 200
    )
    return (
        <></>
    )

}
