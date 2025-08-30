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

    // Vite options tailored for Tauri development and only applied in `tauri dev` or `tauri build`
    //
    // 1. prevent vite from obscuring rust errors
    clearScreen: false,
    // 2. tauri expects a fixed port, fail if that port is not available
    server: {
        port: 1420,
        strictPort: true,
        hmr: {
            // Ensure HMR works properly
            overlay: true,
        },
        watch: {
            // 3. tell vite to ignore watching `src-tauri`
            ignored: ["**/src-tauri/**"],
            usePolling: true,
        },
    },
    build: {
        rollupOptions: {
            input: {
                main: resolve(__dirname, "index.html"),
            },
        },
    },
}));
