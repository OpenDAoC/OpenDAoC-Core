process.argv[2] = "local";
process.argv[3] = "electron";

await import("./run-env.mjs");
