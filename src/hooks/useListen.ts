import { listen } from '@tauri-apps/api/event';
import { useEffect } from 'react'
export function useListen(key: string, callback: (param: any) => void) {
  useEffect(() => {

    let unlisten: any = null;
    if (window.__TAURI__) {
      const subscribeEvent = async () => {
        unlisten = await listen(key, callback);
      };
      subscribeEvent();
    }
    return () => {
      if (unlisten) {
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