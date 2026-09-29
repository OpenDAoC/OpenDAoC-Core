import { useEffect, useState } from "react";
import { invoke } from "../../runtime";
import { useWindowSettings } from "../hooks/useWindowSettings";
import { DEFAULT_MAP_SETTINGS } from "./mapSettings";
import { getZoneMapUrl } from "./mapImageLoading";

export function useZoneMapImage(zoneId: number | undefined) {
  const [settings] = useWindowSettings("mapSettings", DEFAULT_MAP_SETTINGS);
  const [clientImage, setClientImage] = useState<{
    zoneId: number;
    url: string;
  }>();
  useEffect(() => {
    let cancelled = false;
    setClientImage(undefined);
    if (settings.useClientMapImages && zoneId !== undefined) {
      void invoke<string | null>("get_client_map_image", { zoneId })
        .then((url) => {
          if (!cancelled)
            setClientImage({ zoneId, url: url ?? getZoneMapUrl(zoneId) });
        })
        .catch(() => {
          if (!cancelled)
            setClientImage({ zoneId, url: getZoneMapUrl(zoneId) });
        });
    }
    return () => {
      cancelled = true;
    };
  }, [zoneId, settings.useClientMapImages]);
  if (zoneId === undefined) return undefined;
  if (!settings.useClientMapImages) return getZoneMapUrl(zoneId);
  return clientImage?.zoneId === zoneId ? clientImage.url : undefined;
}
