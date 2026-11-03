import { useEffect, useState } from "react";

/** Decorative work should never compete with the game or a hidden window. */
export function useLoginAmbientMotion(gameRunning: boolean): boolean {
  const [allowed, setAllowed] = useState(
    () =>
      document.visibilityState === "visible" &&
      !window.matchMedia("(prefers-reduced-motion: reduce)").matches,
  );

  useEffect(() => {
    const media = window.matchMedia("(prefers-reduced-motion: reduce)");
    const update = () =>
      setAllowed(document.visibilityState === "visible" && !media.matches);
    update();
    document.addEventListener("visibilitychange", update);
    media.addEventListener("change", update);
    return () => {
      document.removeEventListener("visibilitychange", update);
      media.removeEventListener("change", update);
    };
  }, []);

  return allowed && !gameRunning;
}
