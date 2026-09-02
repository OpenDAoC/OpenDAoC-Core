import { defineConfig } from "vite";
import react from "@vitejs/plugin-react";
import tailwindcss from "@tailwindcss/vite";

import { resolve } from "path";
// https://vitejs.dev/config/
export default defineConfig(async () => ({
  plugins: [
    react({
      // Include .tsx files in fast refresh
      include: "src/**/*.{jsx,tsx}",
    }),
    tailwindcss(),
  ],

  // Keep renderer diagnostics visible when Electron is launched alongside Vite.
  clearScreen: false,
  server: {
    port: 1420,
    strictPort: true,
    hmr: {
      // Ensure HMR works properly
      overlay: true,
    },
    watch: {
      usePolling: false,
      // Playwright writes traces and videos while the dev server is running.
      // CEF session caches also contain exclusively locked Chromium databases,
      // which make the native watcher terminate Vite with EBUSY on Windows.
      ignored: ["**/artifacts/**", "**/native/btui-ingame/build*/**"],
    },
  },
  build: {
    // Electron ships a known modern Chromium, so avoid compatibility transforms
    // intended for older standalone browsers.
    target: "chrome144",
    reportCompressedSize: false,
    rollupOptions: {
      input: {
        main: resolve(__dirname, "index.html"),
      },
    },
  },
}));
