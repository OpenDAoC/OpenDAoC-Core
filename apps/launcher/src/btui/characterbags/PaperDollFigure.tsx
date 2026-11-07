import { useEffect, useRef, useState } from "react";
import {
  createPaperDoll,
  dollArchMask,
  type PaperDoll,
  type PaperDollLook,
} from "../figure/paperDoll";

interface Props {
  look: PaperDollLook | null | undefined;
  /** Drawn only while shown (another tab hides it). */
  visible?: boolean;
  width: number;
  height: number;
  /** The figure's turn about its up axis, in radians (dragged by the player). */
  yaw?: number;
}

/** The character's 3D figure in the doll's well, as the game's own inventory doll draws it (figure/paperDoll.js). */
export default function PaperDollFigure({ look, width, height, visible = true, yaw = 0 }: Props) {
  const canvasRef = useRef<HTMLCanvasElement | null>(null);
  const dollRef = useRef<PaperDoll | null>(null);
  const [status, setStatus] = useState("loading");
  const [mask, setMask] = useState<string | null>(null);

  // The game cuts its doll picture with data/ppdmask.tga (the arch); the arch keeps its own shape, as tall as the
  // well and centred, and hides what lies outside it.
  useEffect(() => {
    let live = true;
    void dollArchMask().then((url) => { if (live) setMask(url); });
    return () => { live = false; };
  }, []);

  useEffect(() => {
    dollRef.current?.setYaw(yaw);
  }, [yaw]);

  useEffect(() => {
    const canvas = canvasRef.current;
    if (!canvas) return;
    const doll = createPaperDoll(canvas, { onStatus: setStatus });
    dollRef.current = doll;
    doll.show(true);
    return () => {
      doll.dispose();
      dollRef.current = null;
    };
  }, []);

  useEffect(() => {
    dollRef.current?.show(visible);
  }, [visible]);

  useEffect(() => {
    dollRef.current?.resize(width, height);
  }, [width, height]);

  useEffect(() => {
    dollRef.current?.update(look);
  }, [look]);

  useEffect(() => {
    if (status.startsWith("error")) console.warn("[CharacterBags] figure", status);
  }, [status]);

  return (
    <>
      <canvas
        ref={canvasRef}
        width={width}
        height={height}
        className="pointer-events-none absolute left-0 top-0"
        style={{
          width,
          height,
          ...(mask
            ? {
                WebkitMaskImage: `url(${mask})`,
                maskImage: `url(${mask})`,
                WebkitMaskSize: "auto 100%",
                maskSize: "auto 100%",
                WebkitMaskRepeat: "no-repeat",
                maskRepeat: "no-repeat",
                WebkitMaskPosition: "center",
                maskPosition: "center",
              }
            : {}),
        }}
      />
      {status !== "ready" && (
        <div className="pointer-events-none absolute inset-x-0 top-1/2 -translate-y-1/2 px-2 text-center text-[13px] text-neutral-500">
          {status.startsWith("error") ? "The figure could not be drawn." : ""}
        </div>
      )}
    </>
  );
}
