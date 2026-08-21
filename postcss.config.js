import tailwindcss from "@tailwindcss/postcss";
import autoprefixer from "autoprefixer";
import { transform } from "lightningcss";

// The oldest engine that has to read this CSS: the launcher window and every
// companion window are Electron 22, which is Chromium 108 — no `color-mix()`,
// no `oklch()`, no native nesting. Lightning CSS encodes a version as
// major<<16 | minor<<8 | patch.
const OLDEST_SUPPORTED_CHROMIUM = 108 << 16;

/**
 * Downlevel dev-server CSS the way the production build already does.
 *
 * Tailwind v4 writes every `/alpha` utility as a `color-mix()` over an
 * `oklch()` theme color. Its build-time optimizer resolves those to plain sRGB,
 * so a packaged launcher is fine — but nothing downlevels the CSS Vite serves
 * in `npm run dev` / `npm run local`, and Chromium 108 discards the whole
 * declaration: backgrounds stop painting and `border-color` falls back to
 * currentColor. That is why a companion panel in dev looked washed out and
 * outlined in white while the same page was correct in the in-game CEF host,
 * whose Chromium is far newer.
 *
 * Runs on OnceExit, so it sees the finished stylesheet, after Tailwind has
 * generated its utilities.
 */
const downlevelForOldChromium = () => ({
  postcssPlugin: "btui-downlevel-old-chromium",
  OnceExit(root, { postcss }) {
    const file = root.source?.input.file;
    const { code } = transform({
      filename: file ?? "input.css",
      code: Buffer.from(root.toString()),
      targets: { chrome: OLDEST_SUPPORTED_CHROMIUM },
      minify: false,
    });
    const downlevelled = postcss.parse(code.toString(), { from: file });
    root.removeAll();
    root.append(downlevelled.nodes);
  },
});
downlevelForOldChromium.postcss = true;

// The packaged build needs none of this — Tailwind's own optimizer already
// emits the sRGB fallbacks there — so it is left byte-for-byte alone.
const isProductionBuild = process.env.NODE_ENV === "production";

export default {
  plugins: [
    tailwindcss(),
    autoprefixer(),
    ...(isProductionBuild ? [] : [downlevelForOldChromium()]),
  ],
};
