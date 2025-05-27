import React from "react";
import ReactDOM from "react-dom/client";
import {
  createBrowserRouter,
  RouterProvider,
} from "react-router-dom";
import "./styles.css";
import AuctionHouse from "./btui/auctionhouse";
import { listen } from '@tauri-apps/api/event'
import LauncherProvider from "./components/LauncherProvider";
import Login from "./Login";
import { invoke } from "@tauri-apps/api/core";
import Enhance from "./btui/enhance";
import Macros from "./btui/macros";
import Journal from "./btui/journal";
import Map from "./btui/map";
import BTMenu from "./btui/menu";
import { isInExecutable } from "./http/http";
import {
  QueryClient,
  QueryClientProvider,
} from '@tanstack/react-query'
import RealmHonorMenu from "./btui/realmhonor/menu";
import CraftContainer from "./btui/craft/container";
import Bugs from "./btui/bugs";
import Chat from "./btui/chat";
export const getBTToken = async (): Promise<string> => {
  const defaultToken = "eyJ0eXAiOiJKV1QiLCJhbGciOiJSUzI1NiJ9.eyJleHAiOjE3NDgzNjY5MzcsImFjY291bnQiOiJnZXNoIiwidmVyc2lvbiI6IjAuNS4yIn0.MbZ05NmXjV_7UcQ3rTFU-nGMQyuG5Ygql4Lf92Z_8NgDmkCT7uHkhi-FAx38VFWxgyxv-By8H0Be3FhOvs1NVGJaPrU8ZqGSa30Z6oiqkagzmvTXzFE-bfmVHMm-hzrswkJ-3HFIBdnk5iCQ1NEvcyBl2ihWceJjqJ_AYJoe3lSarNtf7wTstdtQNxiS0VCofyohmZzsIwDTBPzkAKCatdd-62p2ow8DIZhHXGrmd1jkNBq-D1WiIHHLRdkoib0xqNqcoFvLXX527zH1ynmpDZlgS1H48hVhe0nLPM4iQhCVSYxicWia_PK7ig1fC_7VD3wQVqwE_8TEOiZoH2Poxw";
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
    element: <CraftContainer />,
  },
  {
    path: "/btui/bugs",
    element: <Bugs />,
  },
  {
    path: "/btui/chat",
    element: <Chat />,
  },
  {
    path: "/btui/map",
    element: <Map />,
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
    path: "/btui/realmhonormenu",
    element: <RealmHonorMenu />,
  },
  {
    path: "/btui/menu",
    element: <BTMenu />
  }
]);

const queryClient = new QueryClient({
});
ReactDOM.createRoot(document.getElementById("root") as HTMLElement).render(
  <React.StrictMode>
    <QueryClientProvider client={queryClient}>
      <LauncherProvider />
      <RouterProvider router={router} />
    </QueryClientProvider>
    {/*<App />*/}
  </React.StrictMode>,
);
