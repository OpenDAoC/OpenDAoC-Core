import { useEffect, useState } from "react";
import { useZoneMapImage } from "./useZoneMapImage";

interface LazyZoneImageProps {
  zoneId?: number;
  zoneImageUrl: string;
  zoneName: string;
  className?: string;
  style?: React.CSSProperties;
}

// IntersectionObserver cannot track elements inside a CSS-transformed container
// (it measures layout position, not visual position). Zone images are positioned
// at large absolute coords and scaled down by the parent transform, so the
// observer never fires. Instead, start loading immediately and show a dark
// placeholder until the network response arrives.
const LazyZoneImage: React.FC<LazyZoneImageProps> = ({
  zoneImageUrl: fallbackUrl,
  zoneId,
  className,
  style,
}) => {
  const selectedUrl = useZoneMapImage(zoneId);
  const zoneImageUrl = zoneId === undefined ? fallbackUrl : selectedUrl;
  const [isLoaded, setIsLoaded] = useState(false);

  useEffect(() => {
    setIsLoaded(false);
    if (!zoneImageUrl) return;
    let cancelled = false;
    const img = new Image();
    img.onload = () => {
      if (!cancelled) setIsLoaded(true);
    };
    img.onerror = () => {
      if (!cancelled) setIsLoaded(true);
    };
    img.src = zoneImageUrl;
    return () => {
      cancelled = true;
    };
  }, [zoneImageUrl]);

  return (
    <div
      className={className}
      style={{
        ...style,
        backgroundImage:
          isLoaded && zoneImageUrl ? `url('${zoneImageUrl}')` : "none",
        backgroundColor: isLoaded ? "transparent" : "#1a1a1a",
      }}
    />
  );
};

export default LazyZoneImage;
