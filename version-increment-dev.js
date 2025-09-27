import tauri from "./src-tauri/tauri.conf.json" with { type: "json" };
import fs from "fs";

function increment() {
    let versions = tauri.version.split(".");
    let build = 0;
     if (versions[2].includes("-")) {
        let patches = versions[2].split("-");
        versions[2] = patches[0];
        build = parseInt(patches[1])
    }
    let patch = parseInt(versions[2]);
    versions[2] = `${patch}-${build + 1}`;
    
    let newConf = tauri;
    newConf.version = versions.join(".");
    fs.writeFileSync("./src-tauri/tauri.conf.json", JSON.stringify(newConf, null, 2));
}

increment();
