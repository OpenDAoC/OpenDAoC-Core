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
    watch: { usePolling: true },
  },
  build: {
    rollupOptions: {
      input: {
        main: resolve(__dirname, "index.html"),
      },
    },
  },
}));
