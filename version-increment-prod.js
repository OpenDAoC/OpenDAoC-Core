import tauri from "./src-tauri/tauri.conf.json" with { type: "json" };
import fs from "fs";

function increment() {
    let versions = tauri.version.split(".");

    if (versions[2].includes("-")) {
        let patches = versions[2].split("-");
        versions[2] = patches[0];
    }

    let build = parseInt(versions[2]);
    versions[2] = (build + 1).toString();

    let newConf = tauri;
    newConf.version = versions.slice(0, -1).join(".");
    fs.writeFileSync("./src-tauri/tauri.conf.json", JSON.stringify(newConf, null, 2));
}

increment();
