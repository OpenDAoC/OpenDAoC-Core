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
  const defaultToken = "eyJ0eXAiOiJKV1QiLCJhbGciOiJSUzI1NiJ9.eyJleHAiOjE3MDg0NTcxMzMsImFjY291bnQiOiJnZXNoIiwiY2xhaW0yIjoiY2xhaW0yLXZhbHVlIn0.GmR5wa_clpwtbVBb-q2_1vRYf4PhD1oOXRH9xy-c-roEzhxJ-4y9SedQXiy2Y6Qan9AecoCgiM2bSiRtOukhFMp_RPCeeMzZoiz2GebNGkTZnDhrQ7XxI9ym17ScvhW36I4MtmUSV3g36Ax0zEKbN-gfryhm3JtlN8ub3z6_byheQR7NVobid-Gm9ukiGK-8p-8E-DBG4WfuxDgA1ouf8cNeOgSpyZ7RXwnZzXo1Qegi_4avWSizs_wk0WxWtyqHtnD5t-lIGsX-yIbH3qSrRutFU7MBmcbsl1NPWKPZwogvUjfV4HJ4it3bANTK5sk8G1TiXtFwVd8Y0lG0qV6Azg";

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
