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

export const getBTToken = async (): Promise<string> => {
  const defaultToken = "eyJ0eXAiOiJKV1QiLCJhbGciOiJSUzI1NiJ9.eyJleHAiOjE3MTcwMTM4NzAsImFjY291bnQiOiJnZXNoIiwidmVyc2lvbiI6IjEuMC4wIn0.E_VeaGGkUZ_NgYQo5dV5QeHDOJQasbyN8bY1n7ftEU-EjFhwlvrwpwFzoGUKcXko4IDBjSsLyCApAsgAebJdbCvonn9kr3mm623O5x7h9dhw4wvkSZrmjIOTEXanwfrbyIYJpTlfRWhdNeFFo2u1U8icF-HmxY2OWHsNfU5XNZJJYnRTTBbmJgKWPTDwzypp2SP0l2BG6SMwlmXfKy281hxxddZBlJh4Rci01CkaayKM778MKBt1vIHIpkG6oPqF6-4TDkbywb2UkQf0U_RH2-v5p_51thvI8mQbHs2p083neGRUOMGulL31PKEgVA-S69dWfHx8CX-yCgMv5UH-LQ";

  try {
    return (await invoke("get_token")) || defaultToken;
  }
  catch (e) {
    return defaultToken
  }
}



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
  {
    path: "/btui/journal",
    element: <Journal />,
  },
  {
    path: "/btui/menu",
    element: <BTMenu/>
  }
]);

ReactDOM.createRoot(document.getElementById("root") as HTMLElement).render(
  <React.StrictMode>
    <LauncherProvider />
    <RouterProvider router={router} />
    {/*<App />*/}
  </React.StrictMode>,
);
