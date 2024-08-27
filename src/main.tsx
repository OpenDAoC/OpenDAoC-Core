import React from "react";
import ReactDOM from "react-dom/client";
import {
  createBrowserRouter,
  RouterProvider,
} from "react-router-dom";
import "./styles.css";
import AuctionHouse from "./btui/auctionhouse";
import Craft from "./btui/craft";
import { listen } from '@tauri-apps/api/event'
import Salvage from "./btui/salvage";
import LauncherProvider from "./components/LauncherProvider";
import Login from "./Login";
import { invoke } from "@tauri-apps/api/core";
import Enhance from "./btui/enhance";
import Macros from "./btui/macros";
import Journal from "./btui/journal";
import BTMenu from "./btui/menu";
import RealmHonor from "./btui/realmhonor"; 
import { isInExecutable } from "./http/http";

export const getBTToken = async (): Promise<string> => {
  const defaultToken = "eyJ0eXAiOiJKV1QiLCJhbGciOiJSUzI1NiJ9.eyJleHAiOjE3MjMyMzE1NTMsImFjY291bnQiOiJnZXNoIiwidmVyc2lvbiI6IjEuMC4wIn0.eG4BhUTYSZPMsDjMAGsxMdavCKl88t9d0bhyMNT1ydU_LRlTMB8j5YSeB2Z6ADY1FDJ36RYX7f5nlc8mWWr_ZC-3aLVSAVBRI1RRPbPCUQaYYCZGp_cHoru1GjLJevb9i3318rS5HSGGpJxFIiuHszBWApbG7xqbOTAgVI92tFeiAXvZBbBOflsjhNSROfLWO_odKhN1zNeKS5-_X2i2Rk3dwh2sPPO31Yz5BRijtmtMaXzGwJitLE4Q5GvvaZV5uOgK1PQh5_KsI7HVKCsKp4HfWR1s55oGldyV-CavLYOIluyWNQr-SSqtIKGDlmAKP2b2TeXGVLNseBJteGPN9g";

  try {
    return (await invoke("get_token")) || defaultToken;
  }
  catch (e) {
    return defaultToken
  }
}


if (isInExecutable()) {
  listen("websocketmessage", (message) => {
    console.log("main websocket", message);
  });
}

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
  {
    path: "/btui/journal",
    element: <Journal />,
  },
  {
    path: "/btui/realmhonor",
    element: <RealmHonor />,
  },
  {
    path: "/btui/menu",
    element: <BTMenu />
  }
]);

ReactDOM.createRoot(document.getElementById("root") as HTMLElement).render(
  <React.StrictMode>
    <LauncherProvider />
    <RouterProvider router={router} />
    {/*<App />*/}
  </React.StrictMode>,
);
