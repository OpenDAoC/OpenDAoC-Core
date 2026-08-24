import type { CSSProperties } from "react";

const FLAKE_COUNT = 64;

interface SnowflakeStyle extends CSSProperties {
  "--snow-left": string;
  "--snow-size": string;
  "--snow-duration": string;
  "--snow-delay": string;
  "--snow-drift": string;
  "--snow-end-drift": string;
  "--snow-opacity": string;
}

const snowflakes: SnowflakeStyle[] = Array.from(
  { length: FLAKE_COUNT },
  (_, index) => {
    // Keep the distribution deterministic so React does not move flakes when
    // the launcher re-renders during login, patching, or account updates.
    const seed = (index * 47 + 19) % 101;
    const size = 2 + ((index * 13) % 5);
    const drift = -30 + ((index * 23) % 61);

    return {
      "--snow-left": `${seed}%`,
      "--snow-size": `${size}px`,
      "--snow-duration": `${9 + ((index * 17) % 9)}s`,
      "--snow-delay": `-${(index * 11) % 17}s`,
      "--snow-drift": `${drift}px`,
      "--snow-end-drift": `${Math.round(drift * -0.5)}px`,
      "--snow-opacity": `${0.3 + ((index * 7) % 6) / 10}`,
    };
  },
);

export function Snowfall() {
  return (
    <div className="login-snowfall" aria-hidden="true">
      {snowflakes.map((style, index) => (
        <span key={index} className="login-snowflake" style={style} />
      ))}
    </div>
  );
}
