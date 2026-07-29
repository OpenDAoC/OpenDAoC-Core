import { useClientStore } from "../store/clientStore";
import { useListen } from "../hooks/useListen";

interface Props {}

export default function LauncherProvider({}: Props) {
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
  });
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
