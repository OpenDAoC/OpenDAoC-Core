import React from "react";
import ReactDOM from "react-dom/client";
import {
  createBrowserRouter,
  RouterProvider,
} from "react-router-dom";
import "./styles.css";
import AuctionHouse from "./btui/auctionhouse";
import Craft from "./btui/craft";
import { appWindow } from "@tauri-apps/api/window";
import { listen } from '@tauri-apps/api/event'
import Salvage from "./btui/salvage";
import LauncherProvider from "./components/LauncherProvider";
import Login from "./Login";
import { invoke } from "@tauri-apps/api";
import Enhance from "./btui/enhance";
import Macros from "./btui/macros";

export const getBTToken = async (): Promise<string> => {
  const defaultToken = "eyJ0eXAiOiJKV1QiLCJhbGciOiJSUzI1NiJ9.eyJleHAiOjE3MTA5NzE0MzksImFjY291bnQiOiJnZXNoIiwiY2xhaW0yIjoiY2xhaW0yLXZhbHVlIn0.IkayFl4rcvOLMTy7PLsnNgxiVBljv21O1F1wJWPmUs3N0_b0pBBfgjUcMfxzUROFokjkKnQfJgEOIo81wcVa_sG5fsmTpjMcM4AbEqHPGxCTr29nNTmlF3ja7ghUOpbjLxBX9WmnpjRhHwLl7Dt4Z3y0AMefSz166a1St4jg0F5qOz4oDwrb49qQFBymC_fW3LuPCWB8QefzWQA-Ta_oaexhnnvDYLrvc6vkscYpKVMiPxV-CdpF-wfNoCrZGTslqpwBQGNiIn8gbL7uIp1zWz2oOuqAeZ9wk7jXP1zBRe-lLuBBDpza5uhZ3_ZR5XRdKCNePy0kKdoejl7sijdSPw";

  try {
    return (await invoke("get_token")) || defaultToken;
  }
  catch (e) {
    return defaultToken
  }
}


appWindow.onFocusChanged((focused) => {
  console.log("onFocusChanged", focused);
});

listen("websocketmessage", (message) => {
  console.log("main websocket", message);
});

const router = createBrowserRouter([
  {
    path: "/",
    element: <Login />
  },
  {
    path: "/ingamee",
    element: <AuctionHouse />,
  },
  {
    path: "/btui/auctionhouse",
    element: <AuctionHouse />,
  },
  {
    path: "/btui/craft",
    element: <Craft />,
  },
  {
    path: "/btui/salvage",
    element: <Salvage />,
  },
  {
    path: "/btui/enhance",
    element: <Enhance />,
  },
  {
    path: "/btui/macros",
    element: <Macros />,
  },
]);

ReactDOM.createRoot(document.getElementById("root") as HTMLElement).render(
  <React.StrictMode>
    <LauncherProvider />
    <RouterProvider router={router} />
    {/*<App />*/}
  </React.StrictMode>,
);
