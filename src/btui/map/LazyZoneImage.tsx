import { useEffect, useRef, useState } from "react";

interface LazyZoneImageProps {
  zoneImageUrl: string;
  zoneName: string;
  className?: string;
  style?: React.CSSProperties;
}

const LazyZoneImage: React.FC<LazyZoneImageProps> = ({
  zoneImageUrl,
  className,
  style,
}) => {
  const [isLoaded, setIsLoaded] = useState(false);
  const [isInView, setIsInView] = useState(false);
  const imgRef = useRef<HTMLDivElement>(null);

  useEffect(() => {
    const observer = new IntersectionObserver(
      ([entry]) => {
        if (entry.isIntersecting) {
          setIsInView(true);
          observer.disconnect();
        }
      },
      { threshold: 0.1, rootMargin: "100px" }, // Start loading 100px before the element comes into view
    );

    if (imgRef.current) {
      observer.observe(imgRef.current);
    }

    return () => observer.disconnect();
  }, []);

  useEffect(() => {
    if (isInView && !isLoaded) {
      const img = new Image();
      img.onload = () => setIsLoaded(true);
      img.onerror = () => setIsLoaded(true); // Still mark as loaded even if error to prevent infinite loading
      img.src = zoneImageUrl;
    }
  }, [isInView, isLoaded, zoneImageUrl]);

  return (
    <div
      ref={imgRef}
      className={className}
      style={{
        ...style,
        backgroundImage: isLoaded ? `url('${zoneImageUrl}')` : "none",
        backgroundColor: isLoaded ? "transparent" : "#1a1a1a", // Dark placeholder background
      }}
    >
      {!isLoaded && (
        <div className="w-full h-full flex items-center justify-center text-xs text-gray-400">
          {isInView ? "Loading..." : ""}
        </div>
      )}
    </div>
  );
};

export default LazyZoneImage;
