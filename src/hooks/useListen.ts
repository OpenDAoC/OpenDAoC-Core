import { listen } from '@tauri-apps/api/event';
import { useEffect } from 'react'
import { isInExecutable } from '../http/http';
export function useListen(key: string, callback: (param: any) => void) {
  useEffect(() => {

    let unlisten: any = null;
    console.log("useListen " + key);
    if (isInExecutable()) {
      console.log("useListen logging in! " + key);
      const subscribeEvent = async () => {
        unlisten = await listen(key, callback);
      };
      subscribeEvent();
    } else {

      console.log("useListen  booooooo " + key);
    }
    return () => {
      if (unlisten) {
        console.log("unlisten", unlisten);
        try {
          unlisten.then(({ unlisten }: { unlisten: any }) => unlisten());
        }
        catch (e) {
          console.error("something bad went wrong with unlisten", e)
        }
      }
    }
  }, []);

}