import { MapMarker } from "../../models/Quest";
import { MapMarkerType } from "../components/MapMarker";
import { getMarkerArt } from "../map/markerArt";

/**
 * One marker as it appears on the ribbon.
 *
 * The artwork is the map's own, resolved through the shared `getMarkerArt`, so
 * a quest giver looks the same here as it does on BTMap. The two marker types
 * the map draws as a shape rather than an image keep their shape here too.
 */

export interface CompassMarkerProps {
  marker: MapMarker;
  size: number;
  /** Faded and chevroned, because it is off the arc and pinned to an edge. */
  pinnedSide?: "left" | "right";
  opacity: number;
}

const badgeStyle = (size: number, border: string, color: string) => ({
  width: `${size}px`,
  height: `${size}px`,
  border: `1px solid ${border}`,
  color,
  fontSize: `${Math.max(Math.round(size * 0.72), 9)}px`,
});

export default function CompassMarker({
  marker,
  size,
  pinnedSide,
  opacity,
}: CompassMarkerProps) {
  const art = getMarkerArt(marker);

  const glyph = (() => {
    if (art) {
      return (
        <img
          src={art.src}
          alt={art.alt}
          draggable={false}
          className="h-full w-full object-contain"
          style={{
            filter: `drop-shadow(0 0 1px rgba(255,255,255,0.7)) drop-shadow(0 0 3px ${
              art.glow ?? "rgba(0,0,0,0.9)"
            }) drop-shadow(0 1px 2px rgba(0,0,0,0.95))`,
          }}
        />
      );
    }

    if (marker.type === MapMarkerType.QuestStepGoal) {
      return (
        <span
          className="flex items-center justify-center bg-black/85 leading-none shadow-[0_0_6px_rgba(251,146,60,0.85)]"
          style={badgeStyle(size, "rgb(254,215,170)", "rgb(254,215,170)")}
        >
          x
        </span>
      );
    }

    if (marker.type === MapMarkerType.SharedLocation) {
      return (
        <span
          className="flex items-center justify-center bg-black/85 leading-none shadow-[0_0_6px_rgba(250,204,21,0.8)]"
          style={badgeStyle(size, "rgb(254,240,138)", "rgb(254,240,138)")}
        >
          +
        </span>
      );
    }

    // Anything with no artwork and no shape of its own still gets a mark, so a
    // new marker type shows up as something rather than as nothing at all.
    return (
      <span
        className="flex items-center justify-center bg-black/85 leading-none"
        style={badgeStyle(size, "rgba(148,163,184,0.8)", "rgb(226,232,240)")}
      >
        •
      </span>
    );
  })();

  return (
    <div
      className="relative flex items-center justify-center"
      style={{ width: `${size}px`, height: `${size}px`, opacity }}
    >
      {glyph}
      {pinnedSide && (
        <span
          className="pointer-events-none absolute top-1/2 -translate-y-1/2 leading-none text-neutral-200"
          style={{
            [pinnedSide === "left" ? "right" : "left"]: `${size * 0.92}px`,
            fontSize: `${Math.max(Math.round(size * 0.6), 8)}px`,
            textShadow: "0 1px 2px rgba(0,0,0,0.95)",
          }}
        >
          {pinnedSide === "left" ? "‹" : "›"}
        </span>
      )}
    </div>
  );
}
