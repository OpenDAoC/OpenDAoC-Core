import { useEffect, useState } from "react";
import "./Login.css";
import { LogicalSize } from '@tauri-apps/api/window';

import DAoCButton from "./btui/components/DAoCButton";
import { useClientStore } from "./store/clientStore";
import { emit } from "@tauri-apps/api/event";
import { MessageType } from "./websockets/MessageType";
import { openWindow } from "./websockets/handlers/OpenWindowHandler";
import { CONFIG } from "./config";
import { getVersion } from '@tauri-apps/api/app';
import * as fs from "@tauri-apps/plugin-fs";
import { readTextFile, exists, mkdir, BaseDirectory } from '@tauri-apps/plugin-fs';
import { message, open } from '@tauri-apps/plugin-dialog';
import { open as openShell } from '@tauri-apps/plugin-shell';
import { fetch } from "@tauri-apps/plugin-http";
import WebSocket from "@tauri-apps/plugin-websocket";
import { invoke } from "@tauri-apps/api/core";
import { useListen } from "./hooks/useListen";
import { getCurrentWindow } from '@tauri-apps/api/window';

import { check } from '@tauri-apps/plugin-updater';
import { ask } from '@tauri-apps/plugin-dialog';

const isdev = true;

type LoginState = "" | "missing game" | "logged in" | "ready to login" | "patching" | "settings" | "patchingold";
function Login() {
  const [details, setDetails] = useState<{
    username: string,
    password: string
  }>({
    username: "",
    password: ""
  })

  const [config, setConfig] = useState<{
    gamePath: string,
    lastPatchVersion?: string
  }>({
    gamePath: ""
  })
  const [version, setVersion] = useState<string>("Error getting version");
  const [executablePath, setExecutablePath] = useState<string>("notfound");
  const [, setDebug] = useState<string>("Nothing");
  useEffect(() => {
    const last_username = localStorage.getItem("last_username") || "";
    async function doStuff() {
      setDetails({
        username: last_username,
        password: ""
      })
      const appVersion = await getVersion();
      setVersion(appVersion);
      if (!(await exists(`data`, { baseDir: BaseDirectory.Resource }))) {
        await mkdir(`data`, { baseDir: BaseDirectory.Resource });
      }

      const executableDirPath: string = await invoke("get_exe_path");
      console.log("executable", executableDirPath);

      const doesExist = await exists("config.json", { baseDir: BaseDirectory.Resource });
      if (!doesExist) {
        console.log("No ocnfig file");
        await saveConfig({
          gamePath: ""
        })
      }
      setExecutablePath(executableDirPath);
      const contents = await readTextFile("config.json", { baseDir: fs.BaseDirectory.Resource });
      console.log("reading config", contents);
      const conf = JSON.parse(contents)
      setConfig(conf);
      if (!conf.lastPatchVersion || conf.lastPatchVersion !== appVersion) {
        //alert(`${conf.lastPatchVersion} !== ${appVersion}`);
        setState("patching");
      }
      else if (conf.gamePath) {
        setState("ready to login");
        //setState("patching")
      }
    }
    doStuff();

  }, []);

  const [state, setState] = useState<LoginState>("settings");

  const [error, setError] = useState<string>("");
  const setUsername = (username: string) => {
    setDetails({
      ...details,
      username
    })
  }

  const setPassword = (password: string) => {
    setDetails({
      ...details,
      password
    })
  }

  const checkForUpdates = async () => {
    try {
      const update = await check();
      let onUserClick = true;

      if (update === null) {
        await message('Failed to check for updates.\nPlease try again later.', {
          title: 'Error',
          kind: 'error',
          okLabel: 'OK'
        });
        return;
      } else if (update?.available) {
        const yes = await ask(`Update to ${update.version} is available!\n\nRelease notes: ${update.body}`, {
          title: 'Update Available',
          kind: 'info',
          okLabel: 'Update',
          cancelLabel: 'Cancel'
        });
        if (yes) {
          await update.downloadAndInstall();
          // Restart the app after the update is installed by calling the Tauri command that handles restart for your app
          // It is good practice to shut down any background processes gracefully before restarting
          // As an alternative, you could ask the user to restart the app manually
          await invoke("graceful_restart");
        }
      } else if (onUserClick) {
        await message('You are on the latest version. Stay awesome!', {
          title: 'No Update Available',
          kind: 'info',
          okLabel: 'OK'
        });
      }
    }
    catch (ex) {
      console.error(ex);
    }
  }

  const resizeWindow = async () => {
    try {
      const container = document.getElementById('mainBTUI');
      if (!container) {
        console.error(`autosize: Container not loaded yet?`);
        return;
      }
      let textScale = window.devicePixelRatio;
      const scaleFactor = await (await getCurrentWindow()).scaleFactor();
      textScale = textScale / scaleFactor;
      const width = 800;

      var offsetWidth = 0 + (width * textScale);
      var offsetHeight = 0 + container.clientHeight * textScale;
      console.log("rect", {
        offsetWidth, offsetHeight
      })
      /*console.log("autosize: eChanging window size to " + offsetWidth + " (" + width + ")", {
        clientWidth: container.clientWidth,
        realOffsetWidth: container.offsetWidth,
        offsetWidth,
        offsetHeight, 
        textScale,
        screen: window.screen,
        scaleFactor: await (await getCurrentWindow()).scaleFactor()
      });*/
      getCurrentWindow().setSize(new LogicalSize(offsetWidth, offsetHeight));
      //  getCurrentWindow().setSize(new LogicalSize(offsetWidth, offsetHeight));
    }
    catch (err) {

    }
  }
  function delay(ms: number) {
    return new Promise(resolve => setTimeout(resolve, ms));
  }
  useEffect(() => {
    async function dstuff() {

      await delay(1);
      resizeWindow();


    }
    dstuff();
  }, []);


  const [currentFile, setCurrentFile] = useState<string>("")
  const handleDownloadProgressUpdate = (wspayload: any) => {
    const { payload } = wspayload;
    console.log("Download progress", wspayload);
    const payloadObj = JSON.parse(payload);
    console.log("payloadObj", payloadObj);
    console.log("payloadObj.current_file", payloadObj.current_file);
    setCurrentFile(payloadObj.current_file);
  };
  useListen('downloadprogress', handleDownloadProgressUpdate);

  useListen('tauri://update-status', (wspayload: any) => {
    console.log("update-status", wspayload);
    console.log(" ");
    console.log(" ");
    console.log(" ");
    console.log(" ");
  });
  useEffect(() => {

    if (CONFIG.SERVER_IP === "localhost") {
      login(true);
    }
  }, []);
  const { setToken } = useClientStore();
  const login = async (skipOpenGame: boolean = false) => {
    setError("");

    if (!details.username || !details.password) {
      setError("Enter username and password")
      return;
    }
    localStorage.setItem("last_username", details.username);



    let lastMsg = "";
    try {
      lastMsg = "Logging into server";
      const response = await fetch(`http://${CONFIG.SERVER_IP}:5000/login`, {
        "method": "POST",
        body: JSON.stringify({
          username: details.username,
          password: details.password,
          version,
          //   creatingCharacter: true
        }),
      });

      console.log("response", response);
      let data = await response.json();
      /*
            let response = await fetch(`http://${CONFIG.SERVER_IP}:5000/login`, {
              method: "POST",
              body: JSON.stringify(details),
              headers: { "Content-type": "application/json; charset=UTF-8" },
            });*/
      // const data = await response.json();
      console.log("data", data);
      if (data.error) {
        setError(data.error);
      } else {
        const token = data.token;
        setToken(token);
        lastMsg = "Setting token";
        await invoke("set_token", { val: token });
        lastMsg = "Got token";
        if (true) {
          lastMsg = "Connecting to websocket";

          /*  invoke('start_websocket').catch(console.error);
            listen('websocket-event', (event: any) => {
              console.log('WebSocket event:', event.payload);
            });*/

          const ws = await WebSocket.connect(`ws://${CONFIG.SERVER_IP}:5001`, {
            "headers": {
              "blackthorn-token": token
            }
          });
          lastMsg = "connected to websocket";
          setTimeout(async () => {
            lastMsg = "sending to websocket";
            await ws.send(JSON.stringify({
              Type: 1,
              Data: JSON.stringify({
                jwt: token
              })
            }));
            lastMsg = "sent to websocket";
          }, 3000);

          ws.addListener((messageStr: any) => {
            console.log("Received msgstrr", messageStr);
            console.log("Received msgstrr data", messageStr.data);
            const message = JSON.parse(messageStr.data);
            emit(`websocketmessage`, message);
            console.log("Received msgobj tauri", message);
            if (message.Type) {
              console.log("pog");

              switch (message.Type) {
                case MessageType.OpenWindow:
                  openWindow(message.Data);
                  break;
                case MessageType.ClientState:
                  emit(`clientstateupdate`, message.Data.state);
                  if (message.Data.state === 5 || message.Data.state === 6) {
                    setState("");
                  }
                  break;
              }
            } else {
              console.log("no type :(");
            }
          });
          //  var command = "connect.exe " + Constants.GameDLL + " " + Settings.Default.serverIP + " " + Settings.Default.internUser + " " + Settings.Default.internPass;

          setState("logged in");
          lastMsg = "opening daoc";
          let path = config.gamePath + "\\game1127.dll";
          let serverIp = CONFIG.SERVER_IP;
          console.log("running");
          //if (details.username === "gesh") return;
          try {
            //const cmd = new Command('opendaoc', [path, serverIp, details.username, details.password]);
            /*console.log("executing command");
            setDebug(`Executing command`);
            const cmd = Command.create("opendaoc", [path, serverIp, details.username, details.password]);
            console.log("Executing command", cmd);
            await cmd.execute();
            setDebug(`Executed command`);*/

            if (!skipOpenGame && details.username !== "gesh") {
              let args = [path, serverIp, details.username, data.otp ? data.otp.toString() : details.password];
              if (data.createdCharacter) {
                //args.push("Bab");
                args.push(data.createdCharacter);
                args.push(data.createdCharacterRealm.toString());
              }
              const ddd = await invoke("run_command", { command: `connect.exe`, args });
              console.log("ddd", ddd);
            }
          }
          catch (e) {
            setDebug(`Can't run command ${e}`);

            console.error("Can't run command", e);
          }
          setTimeout(() => {
            setDebug(`Ready to login`);
            setState("ready to login");
          }, 10000);
        }

      }
    }
    catch (e: any) {
      setError("The gameserver is currently closed for connections " + e.toString() + " - " + lastMsg);
      console.error("ghmm login issue" + lastMsg, e);
    }
  }
  const minimize = () => {
    getCurrentWindow().minimize()
  }
  const close = () => {
    getCurrentWindow().close();
  }
  const onContextMenu = async (e: any) => {
    if (isdev) return;
    e.preventDefault();
  }

  const [patchData, setPatchData] = useState<{
    currentFile: string,
    total: number,
    current: number
  }>({
    currentFile: "",
    total: 0,
    current: 0
  })

  useEffect(() => {
    console.log("Switched to", state);
    switch (state) {
      case "patching":
        console.log("Trypatch");
        tryPatch();
        break;
    }
  }, [state]);

  const tryPatch = async () => {
    if (!config.gamePath) {
      console.log("No path change to settings");
      setState("settings");
      return;
    }

    await invoke("write_text_file", { gamePath: config.gamePath, filePath: "D:\\games\\test.txt", content: "test" });
    const conf = {
      ...config,
      lastPatchVersion: version
    };
    setConfig(conf);
    saveConfig(conf);

    setTimeout(() => {
      setState("ready to login");
    }, 1000);
    return;

    const patchlistStamp = performance.now();


    const data = await fetch("https://blackthorn.b-cdn.net/patchlist_stamped.txt");
    const text = await data.text();
    const patchlistStampEnd = performance.now();
    console.log(`Took patchlistStamp... ${patchlistStampEnd - patchlistStamp}ms`)
    console.log("patchlist", text);
    let patchlist = text.split("\n");
    patchlist = patchlist.splice(1, patchlist.length - 1);
    console.log("patchlist", patchlist);

    if (!(await exists(`${config.gamePath}\\dump`))) {
      await mkdir(`${config.gamePath}\\dump`);
    }
    const gamePath = config.gamePath;

    let done = 0;
    for (let patch of patchlist) {
      try {
        console.log(" ");
        const patchsplit = patch.split("|");
        if (patchsplit.length <= 1) continue;
        const patchurl = patchsplit[0];
        const timestamp = Number(patchsplit[1]);
        console.log("patchurl", patchurl);
        console.log("timestamp", timestamp);


        const prettyPatchUrl = patchurl.replace(/\//g, "_").replace(/\//g, "_").replace(/\/\//g, "_").replace(/\\/g, "_") + ".txt";
        console.log("prettyPatchUrl", prettyPatchUrl);

        const metadataLocalPath = `${config.gamePath}\\dump\\${prettyPatchUrl}`
        const fileExists = await exists(metadataLocalPath);
        let shouldDownloadAgain = false;

        const localPathDirectory = metadataLocalPath.split("/").slice(0, -1).join("/")
        console.log("localPathDirectory", localPathDirectory);
        if (!(await exists(localPathDirectory))) {
          console.log(`Creatnig directory ${localPathDirectory}`);
          await mkdir(localPathDirectory, {
            "recursive": true
          });
        }
        console.log("Huh");

        if (!fileExists) {
          shouldDownloadAgain = true;
        } else {
          console.log("Reading file", metadataLocalPath);
          const contents = await readTextFile(metadataLocalPath);
          console.log("contents", contents);
          const localTimestamp = Number(contents);
          console.log(`${metadataLocalPath} timestamp`, localTimestamp);
          if (timestamp > localTimestamp) {
            shouldDownloadAgain = true;
          }
        }
        if (shouldDownloadAgain) {
          const gameFilePath = `${gamePath}/${patchurl}`
          console.log("Downloading", gameFilePath);
          const gameFilePathDirectory = gameFilePath.split("/").slice(0, -1).join("/")
          console.log("gameFilePathDirectory", gameFilePathDirectory);
          if (!(await exists(gameFilePathDirectory))) {
            console.log(`Creatnig directory ${gameFilePathDirectory}`);
            await mkdir(gameFilePathDirectory, {
              "recursive": true
            });
          }
          setPatchData({ ...patchData, currentFile: `${patchurl}`, current: done + 1, total: patchlist.length });

          await downloadFile(`https://blackthorn.b-cdn.net/${patchurl}`, gameFilePath);
          setPatchData({ ...patchData, currentFile: `${patchurl}`, current: done + 1, total: patchlist.length });
          await fs.writeTextFile(metadataLocalPath, timestamp.toString());
          console.log("Downloaded!");
        } else {
          console.log(`Don't need to download ${patchurl} now ${patchData.current}`);
          setPatchData({ ...patchData, currentFile: `${patchurl}`, current: done + 1, total: patchlist.length });
        }
        done += 1;
      }
      catch (ex) {

        await message(JSON.stringify(ex), 'Error');
      }
      //downloadFile(patchurl, patchfile);

    }
    console.log("Completed!");
    setPatchData({ ...patchData, currentFile: `Ready!`, current: done, total: patchlist.length })

    setTimeout(() => {
      setState("ready to login");
    }, 1000);
    /*
        downloadFile(fileUrl, destinationPath)
          .then(() => {
            console.log('Download completed!');
          })
          .catch(error => {
            console.error('Error downloading file:', error);
          });*/
  };
  async function downloadFile(url: string, destination: string) {

    const stamp = performance.now();
    try {
      const dataStamp = performance.now();

      const data = await fetch(url);
      const binary = await data.arrayBuffer();
      const dataStampEnd = performance.now();
      console.log(`dataEnd ${url}... took ${dataStampEnd - dataStamp}ms`);

      const writeFileStamp = performance.now();
      const arr1 = new Uint8Array(binary);
      await fs.writeFile(
        destination, // Change this to where the file should be saved
        arr1
      );

      const writeFileStampEnd = performance.now();
      console.log(`writeFile ${url}... took ${writeFileStampEnd - writeFileStamp}ms`);
      /*
            const response = await fetch(url);
      
            if (!response.ok) {
              throw new Error(`Failed to download file: ${response.statusText}`);
            }
      
            const fileBuffer = await response.arrayBuffer();
      
            await writeBinaryFile({
              path: destination,
              contents: fileBuffer
            });*/
      console.log('File downloaded successfully.');
    } catch (error) {
      console.error('Error downloading file:', error);
    }
    const end = performance.now();
    const elapsed = end - stamp;
    console.log(`Took ${url}... ${elapsed}ms`)
  }
  const openSetGamePath = async () => {
    const selectedPath = await open({
      directory: true,
      multiple: false,
      defaultPath: config.gamePath || "C:\\Program Files (x86)\\Electronic Arts\\Dark Age of Camelot"
    });

    const gameDllExists = await exists(`${selectedPath?.toString()}/game1127.dll`);
    if (!gameDllExists) {

      await message(`Please select a valid Open DAoC directory`, 'Blackthorn');
      return
    }
    const conf = {
      ...config,
      gamePath: selectedPath?.toString() || ""
    };
    const oldPath = conf.gamePath;
    setConfig(conf);
    saveConfig(conf);
    if (oldPath !== conf.gamePath) {
      //setState("patching")
    }
  }
  const saveConfig = (conf: any) => {
    let txt = JSON.stringify(conf); 
    console.log("Config saved", conf);
    fs.writeTextFile(
      "config.json",
      txt,
      {
        baseDir: BaseDirectory.Resource
      }

    );
  }
  const [scale,] = useState<number>(1);
  useEffect(() => {

    const requiredAr = 600 / 800;

    try {
      const unlisten = getCurrentWindow().onResized(async ({ payload: size }) => {
        console.log('Window resized', size);
        // getCurrentWindow().setSize(new LogicalSize(size.width, size.height)

        const requiredHeight = size.width * requiredAr;
        const currentSize = await getCurrentWindow().outerSize();
        console.log("currentSize", currentSize);
        if (currentSize.height !== requiredHeight) {
          //getCurrentWindow().setSize(new LogicalSize(size.width, requiredHeight));
        }
        //setScale(size.width / 800);
      });
      return () => {
        unlisten.then((a: () => void) => {
          a();
        })
      }
    }
    catch (err) {

    }
  }, []);

  // const currentZoom = useRef<number>(1);
  /*
  const setZoom = async (zoom: number) => {
    const oldSize = await getCurrentWindow().outerSize();
    await getCurrentWebview().setZoom(zoom);

    await getCurrentWindow().setSize(new LogicalSize(oldSize.width * (zoom / currentZoom.current), oldSize.height * (zoom / currentZoom.current)));

    currentZoom.current = zoom;
    
      currentZoom: 1
      oldWidth: 100
      newZoom: 1.5
      newWidth = (oldWidth * (newZoom / currentZoom))


      currentZoom: 1.25
      oldWidth: 125
      newZoom: 1.5
      newWidth = (oldWidth * (newZoom / currentZoom))
    

  }*/
  return (
    <div id="mainBTUI" style={{ transform: `scale(${scale})`, translate: `0% -0%` }} className="select-none relative rounded-lg dlauncherBg flex flex-col justify-center items-center w-[800px] h-[600px] text-black" onContextMenu={(e: any) => onContextMenu(e)}>
      {(executablePath.includes("Program Files") || config?.gamePath.includes("Program Files")) && (<div className="fixed left-0 top-0 bg-red-500 text-white w-full text-center py-2">If you are having any issues, please move the launcher & game directory outside of Program Files.</div>)}
      <button className="text-sm top-[10px] left-[10px] absolute text-white hover:text-yellow-500 cursor-pointer z-10" onClick={() => setState("settings")}>Settings</button>

      <div className="text-sm bottom-[10px] right-[10px] absolute text-white">v{version}</div>
      <div data-tauri-drag-region className="titlebar">
        <div onClick={minimize} className="titlebar-button" id="titlebar-minimize">
          <svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" strokeWidth={1.5} stroke="currentColor" className="w-6 h-6">
            <path strokeLinecap="round" strokeLinejoin="round" d="M5 12h14" />
          </svg>

        </div>
        <button onClick={close} className="titlebar-button" id="titlebar-close">
          <svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" strokeWidth={1.5} stroke="currentColor" className="w-6 h-6">
            <path strokeLinecap="round" strokeLinejoin="round" d="M6 18 18 6M6 6l12 12" />
          </svg>

        </button>
      </div>
      <div className="launcherBg z-[-2] rounded-lg absolute inset-0 w-full h-full"></div>
      {/*
      <div className="animLauncherBg z-[-1] absolute inset-0 w-full h-full"></div>
  */}
      <img id="f1" src={"/test/DarkMid.jpg"} className="fadein z-[-1] absolute inset-0 w-full h-full" />
      <img id="f2" src={"/test/Jord3.jpg"} className="fadein z-[-1] absolute inset-0 w-full h-full" />
      <img id="f3" src={"/test/Camelot.jpg"} className="fadein z-[-1] absolute inset-0 w-full h-full" />

      <img id="f4" src={"/test/hib0.jpg"} className="fadein z-[-1] absolute inset-0 w-full h-full" />
      <img id="f5" src={"/test/Mid1.jpg"} className="fadein z-[-1] absolute inset-0 w-full h-full" />
      <img id="f6" src={"/test/Alb0.jpg"} className="fadein z-[-1] absolute inset-0 w-full h-full" />

      <img src="/blackthorn_banner_final.png" className="w-[500px] mb-12" />
      {RenderState(state)}
      <div className="h-8 text-red-500">
        <div>{error}</div>
      </div>
      {/*<div className="text-white">
        <div>Debug: {debug}</div>
      </div>*/}
    </div >
  );

  function RenderState(state: LoginState) {
    switch (state) {
      case "ready to login":
        return (
          <>
            <input value={details.username} onChange={(e) => setUsername(e.target.value)} className="border border-black hover:border-none hover:outline-none rounded-sm px-2 py-2 mb-2 bg-neutral-900 text-white w-96" placeholder="Account Name" />
            <input type="password" value={details.password} onChange={(e) => setPassword(e.target.value)} className="border border-black rounded-sm px-2 py-2 bg-neutral-900 text-white w-96" placeholder="Account Password" />
            <div className=" my-8 flex flex-col justify-center items-center">
              <DAoCButton onClick={login} className="w-64 py-2 text-xl">Login</DAoCButton>
              <DAoCButton onClick={() => setState("patching")} className="w-32 py-2 text-xl mt-4">Patch</DAoCButton>
            </div>
          </>
        );
      case "logged in":
        return (
          <div className="text-white">Logged in</div>
        )
      case "patching":
        const percentage = Math.floor((patchData.current / patchData.total) * 300);
        return (
          <>
            <div className="text-lg text-white leading-none">Downloading game files</div>
            <div className="text-sm text-neutral-300">This may take a few minutes</div>
            <div className="bg-black relative rounded-md w-[300px] h-8 mt-4">
              <div className={`h-8 absolute top-0 left-0 w-[${percentage}px] bg-white rounded-md z-10`} style={{ width: `${percentage}px` }}></div>
              <div className={`h-8 absolute top-0 left-0 w-full text-center rounded-md z-20 text-white mt-2 text-xs`}>{currentFile}</div>
            </div>
            <button className="mt-4 text-gray-200 text-xs" onClick={() => setState("ready to login")}>Skip Patching</button>
          </>
        );
      case "patchingold":
        return (
          <>
            <div className="text-lg text-white leading-none">Downloading game files</div>
            <div className="text-sm text-neutral-300">This may take a few minutes</div>
            <div className="bg-black relative rounded-md w-[300px] h-8 mt-4">
              <div className={`h-8 absolute top-0 left-0 w-full text-center rounded-md z-20 text-blue-500 mt-2 text-xs`}>{currentFile}</div>
            </div>
            <button className="mt-4 text-gray-200 text-xs" onClick={() => setState("ready to login")}>Skip Patching</button>
          </>
        );
      case "settings":
        return (
          <div className="text-white flex flex-col items-center">
            <div className="text-lg text-white leading-none mb-4">Settings</div>
            <div className="w-[400px] text-right text-xs" onClick={() => openShell("https://www.opendaoc.com/docs/client/")}>Download OpenDAoC</div>
            <button className="text-left bg-neutral-800 border border-neutral-600 p-2 rounded-md w-[400px]" onClick={openSetGamePath}>
              <div className="flex justify-between items-center">
                <div>
                  <div className="text-neutral-200 text-xs">Game Path</div>
                  <div>{config.gamePath ? config.gamePath : "Select a Game Path"}</div>
                </div>
                <div>
                  <button className="bg-neutral-700 px-4 py-2 rounded-md">Edit</button>
                </div>
              </div>
            </button>
            <button onClick={checkForUpdates} className="text-white bg-black px-4 py-2 rounded-lg mt-2">Check for updates</button>

            <DAoCButton className="py-2 my-8 w-64 text-xl" onClick={() => setState("patching")} disabled={config.gamePath === undefined}>Continue</DAoCButton>
          </div>
        );


      case "logged in":
        return (
          <div className="text-white">Logged in</div>
        )

    }
  }
}



export default Login;