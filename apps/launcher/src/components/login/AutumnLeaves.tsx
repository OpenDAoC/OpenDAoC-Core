import type { CSSProperties } from "react";

// A short entrance effect, rather than a permanent full-window render loop.
const LEAF_COUNT = 12;
const LEAF_COLORS = [
  // A restrained autumn mix: maple red, burnt orange, amber, russet, and
  // the last moss-green leaves before winter.
  "rgba(166, 57, 30, 0.84)",
  "rgba(192, 76, 34, 0.82)",
  "rgba(211, 112, 28, 0.8)",
  "rgba(31, 56, 34, 0.86)",
  "rgba(145, 70, 31, 0.84)",
  "rgba(112, 77, 42, 0.8)",
  "rgba(132, 113, 44, 0.72)",
];

interface LeafStyle extends CSSProperties {
  "--leaf-left": string;
  "--leaf-size": string;
  "--leaf-duration": string;
  "--leaf-delay": string;
  "--leaf-drift": string;
  "--leaf-end-drift": string;
  "--leaf-opacity": string;
  "--leaf-color": string;
  "--leaf-rotation": string;
}

const leaves: LeafStyle[] = Array.from({ length: LEAF_COUNT }, (_, index) => {
  // Keep the distribution deterministic so React does not move leaves when
  // login state, patch progress, or account data causes a re-render.
  const seed = (index * 47 + 19) % 101;
  const size = 8 + ((index * 13) % 8);
  const drift = -70 + ((index * 29) % 141);

  return {
    "--leaf-left": `${seed}%`,
    "--leaf-size": `${size}px`,
    "--leaf-duration": `${13 + ((index * 17) % 11)}s`,
    "--leaf-delay": `-${(index * 11) % 22}s`,
    "--leaf-drift": `${drift}px`,
    "--leaf-end-drift": `${Math.round(drift * -0.65)}px`,
    "--leaf-opacity": `${0.42 + ((index * 7) % 5) / 10}`,
    "--leaf-color": LEAF_COLORS[index % LEAF_COLORS.length],
    "--leaf-rotation": `${-35 + ((index * 23) % 71)}deg`,
  };
});

export function AutumnLeaves() {
  return (
    <div className="login-autumn-leaves" aria-hidden="true">
      {leaves.map((style, index) => (
        <span key={index} className="login-autumn-leaf" style={style} />
      ))}
    </div>
  );
}
