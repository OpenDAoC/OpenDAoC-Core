import { useClientStore } from "../store/clientStore";
import { useInterval } from "../hooks/useInterval";
import { isInExecutable } from "../http/http";
import { invoke } from "@tauri-apps/api/core";



interface Props {
}

export default function LauncherProvider({  }: Props) {


    const clientStore = useClientStore();
    useInterval(
        async () => {
            if (isInExecutable()) {
                const daocActive: boolean = await invoke("is_daoc_active");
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
