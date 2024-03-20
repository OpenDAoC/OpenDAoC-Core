import { useEffect, useState } from "react";
import { invoke } from "@tauri-apps/api/tauri";
import "./Login.css";
import { appWindow } from "@tauri-apps/api/window";
import DAoCButton from "./btui/components/DAoCButton";
import { useClientStore } from "./store/clientStore";
import TauriWebSocket from "tauri-plugin-websocket-api";
import { getBTToken } from "./main";
import { emit } from "@tauri-apps/api/event";
import { MessageType } from "./websockets/MessageType";
import { openWindow } from "./websockets/handlers/OpenWindowHandler";
import { Command } from '@tauri-apps/api/shell'
import { CONFIG } from "./config";
import { Body, getClient } from "@tauri-apps/api/http"

const isdev = true;

function Login() {
  const [details, setDetails] = useState<{
    username: string,
    password: string
  }>({
    username: "",
    password: ""
  })

  useEffect(() => {
    const last_username = localStorage.getItem("last_username") || "";
    setDetails({
      username: last_username,
      password: ""
    
    })
  }, []);

  const [state, setState] = useState<"" | "missing game" | "logged in">("");

  /*
  useEffect(() => {
    console.log("Checking game exists");

    try {
      exists("game1127.dll").then(res => {
        if (!res) {
          console.log(" game does not exists");
          setError("Please place the launcher in your DAoC folder");
          setState("missing game")
        }
      })

    }
    catch (e) {

      console.log("game exists error", e);
    }
  }, []);*/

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

  const { setToken } = useClientStore();
  const login = async () => {
    setError("");

    if (!details.username || !details.password) {
      setError("Enter username and password")
      return;
    }
    localStorage.setItem("last_username", details.username);

    const client = await getClient();
    const body = Body.json({
      username: details.username,
      password: details.password
    })

    let lastMsg = "";
    try {
      lastMsg = "Logging into server";
      const response = await client.post(`http://${CONFIG.SERVER_IP}:5000/login`, body)
      console.log("response", response);
      let data: any = response.data;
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
        const token2 = await invoke("get_token");
        lastMsg = "Got token";
        console.log("TOKEN I NRUST", token2);
        console.log("tokentokentokentoken", token);
        if (window.__TAURI__) {
          console.log("TAUUUUUUUUUUUUUURRRRRIII");
          lastMsg = "Connecting to websocket";

        /*  invoke('start_websocket').catch(console.error);
          listen('websocket-event', (event: any) => {
            console.log('WebSocket event:', event.payload);
          });*/
          
          const ws = await TauriWebSocket.connect(`ws://${CONFIG.SERVER_IP}:5001`, {
            "headers": {
              "blackthorn-token": token
            }
          });
          lastMsg = "connected to websocket";
          setTimeout(async () => {
            console.log("Sending token");

            const hmmstoretoken = getBTToken();
            console.log("hmm token from store", hmmstoretoken);
            console.log("hmm token from store", hmmstoretoken);
            console.log("hmm token from store", hmmstoretoken);
            console.log("hmm token from store", hmmstoretoken);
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
          let path = "game1127.dll";
          let serverIp = CONFIG.SERVER_IP;
          console.log("running");
          try {
            //const cmd = new Command('opendaoc', [path, serverIp, details.username, details.password]);
            const cmd = new Command('opendaoc', [path, serverIp, details.username, details.password]);
            console.log("cmd", cmd);
            await cmd.execute();
          }
          catch (e) {
            console.error("Can't run command", e);
          }
        }

      }
    }
    catch (e: any) {
      setError("The gameserver is currently closed for connections " + e.toString() + " - " + lastMsg);
      console.error("ghmm login issue" + lastMsg, e);
    }
  }
  const minimize = () => {
    appWindow.minimize();
  }
  const close = () => {
    appWindow.close();
  }
  const onContextMenu = async (e: any) => {
    if (isdev) return;
    e.preventDefault();
  }
  return (
    <div className="select-none relative rounded-lg dlauncherBg flex flex-col justify-center items-center w-[800px] h-[600px] text-black" onContextMenu={(e: any) => onContextMenu(e)}>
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
      <img id="f1" src={"/test/TNN.jpg"} className="fadein z-[-1] absolute inset-0 w-full h-full" />
      <img id="f2" src={"/test/Jord3.jpg"} className="fadein z-[-1] absolute inset-0 w-full h-full" />
      <img id="f3" src={"/test/Camelot.jpg"} className="fadein z-[-1] absolute inset-0 w-full h-full" />

      <img id="f4" src={"/test/hib0.jpg"} className="fadein z-[-1] absolute inset-0 w-full h-full" />
      <img id="f5" src={"/test/Mid1.jpg"} className="fadein z-[-1] absolute inset-0 w-full h-full" />
      <img id="f6" src={"/test/Alb0.jpg"} className="fadein z-[-1] absolute inset-0 w-full h-full" />

      <img src="/blackthorn_banner_final.png" className="w-[500px] mb-12" />
      {state === "" && (
        <>
          <input value={details.username} onChange={(e) => setUsername(e.target.value)} className="border border-black hover:border-none hover:outline-none rounded-sm px-2 py-2 mb-2 bg-neutral-100 w-96" placeholder="Account Name" />
          <input type="password" value={details.password} onChange={(e) => setPassword(e.target.value)} className="border border-black rounded-sm px-2 py-2 bg-neutral-100 w-96" placeholder="Account Password" />
          <DAoCButton onClick={login} className="w-64 py-2 my-8 text-xl">Login</DAoCButton>
        </>
      )}
      {state === "logged in" && (
        <div className="text-white">Logged in</div>
      )}
      <div className="h-8 text-red-500">
        <div>{error}</div>
      </div>

    </div >
  );
}

export default Login;
