import { spawn } from "node:child_process";
import path from "node:path";

// Eve evaluates authored channel modules while bundling. These non-secret,
// build-only placeholders keep credentials out of Docker layers; the
// container's real runtime variables replace them when the server starts.
const env = {
  ...process.env,
  DISCORD_APPLICATION_ID: process.env.DISCORD_APPLICATION_ID || "0",
  DISCORD_BOT_TOKEN: process.env.DISCORD_BOT_TOKEN || "build-only-placeholder",
  DISCORD_PUBLIC_KEY: process.env.DISCORD_PUBLIC_KEY || "0".repeat(64),
  OPENAI_API_KEY: process.env.OPENAI_API_KEY || "build-only-placeholder",
};
const eve = path.resolve("node_modules", "eve", "bin", "eve.js");
const child = spawn(process.execPath, [eve, "build"], { env, stdio: "inherit" });
child.once("error", (error) => { throw error; });
child.once("exit", (code, signal) => {
  if (signal) process.kill(process.pid, signal);
  process.exitCode = code ?? 1;
});
