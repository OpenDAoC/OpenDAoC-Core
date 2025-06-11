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
import MyTest from "./btui/mytest";
import GameMap from "./btui/gamemap";
import MiniMenu from "./btui/minimenu";
import DelveWindowExample from "./btui/delve-window/example";
export const getBTToken = async (): Promise<string> => {
  const defaultToken = "eyJ0eXAiOiJKV1QiLCJhbGciOiJSUzI1NiJ9.eyJleHAiOjE3NDk2MzYyODEsImFjY291bnQiOiJnZXNoIiwidmVyc2lvbiI6IjAuNS4yIn0.RFaIHeiOpdU8JivAxWC-_Esv8iscTQAyxV69Um5Q8rSAr-zWrOeKkJyoKIG7FiNacSmW9-40Kgz6xWC_Uxf_N0OIZ3op6XkUoONpMC_KsrBsgIW-5wujdUQ4tunq_baqXyZgzRYP6uImIG81UNFVT9bKy_5lUWhClVmQoHCqkm4xDyFYJQceG6aoFsM4rOFZ-iMmiseWBgEvvSAZByatcRAOSR1Vj_DvVtQzsaQYnr0LAwA6-HoJgVtvpRSXSszm684XPR-CT4YQ2ORiqJqR-crDuxe7M2_tOiBcWTLKR9X2Z59kO4FN_5PcgEHG4f1IFWD_KYFkEbcgOnnPLox0yA";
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
    path: "/btui/delve",
    element: <DelveWindowExample />,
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
    path: "/btui/mytest",
    element: <MyTest />,
  },
  {
    path: "/btui/gamemap",
    element: <GameMap />,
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
  },
  {
    path: "/btui/minimenu",
    element: <MiniMenu />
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
