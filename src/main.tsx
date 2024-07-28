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
  const defaultToken = "eyJ0eXAiOiJKV1QiLCJhbGciOiJSUzI1NiJ9.eyJleHAiOjE3MjA3MzExNjYsImFjY291bnQiOiJnZXNoIiwidmVyc2lvbiI6IjEuMC4wIn0.WxytoxllYxp22IpoHjKxkHmp7j1rTj0OO66NKle82SzEeckinHaV09TebuEv_LXGws8zpKEsnZdaDUkTjlyt-kveCxzenWc4vZVJ6zkSwptS5dZyqOUQg6yw25jun1pguniojI1Tlr8r8RXD6JsjGTOlHPN2X-FfiqtkmdVpMYCWs05tl7uooVZQbw7RZ1BAMgj1MKrtj6CBxdl25kkmSH4Myp5Ct7TYC1jzXsXGZawT3JC5jjTvRqLdfDSBq0476ok8-ecaWf7SBf1OyF4zRKfHnvdPCXF6576PWUIMRwREYAN3MdlWBPSlDpr4vhheyO3ij12LUOL6f9cXobhspQ";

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
