import react from "@vitejs/plugin-react";
import { defineConfig } from "vitest/config";

export default defineConfig({
  plugins: [react()],
  test: {
    environment: "jsdom",
    globals: true,
    setupFiles: ["./src/test/setup.ts"],
    include: ["src/**/*.test.{ts,tsx}"],
    coverage: {
      provider: "v8",
      reporter: ["text", "json-summary", "html"],
      reportsDirectory: "artifacts/coverage/frontend",
      include: [
        "src/auth/**/*.ts",
        "src/http/**/*.ts",
        "src/btui/api/**/*.ts",
        "src/btui/design-system/**/*.tsx",
      ],
      exclude: ["**/*.stories.tsx"],
      thresholds: {
        // Keep a little headroom below the measured baseline so harmless
        // instrumentation changes do not make the gate flaky.
        statements: 45,
        branches: 17,
        functions: 33,
        lines: 46,
      },
    },
    restoreMocks: true,
    clearMocks: true,
  },
});
