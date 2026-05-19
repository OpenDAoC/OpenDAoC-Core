process.argv[2] = "local";
process.argv[3] = "tauri";

await import("./run-env.mjs");
