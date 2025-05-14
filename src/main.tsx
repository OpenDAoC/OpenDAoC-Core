import React from "react";
import ReactDOM from "react-dom/client";
import {
  createBrowserRouter,
  RouterProvider,
} from "react-router-dom";
import "./styles.css";
import AuctionHouse from "./btui/auctionhouse";
import { emit, listen } from '@tauri-apps/api/event'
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
import { register } from "@tauri-apps/plugin-global-shortcut";
export const getBTToken = async (): Promise<string> => {
  const defaultToken = "eyJ0eXAiOiJKV1QiLCJhbGciOiJSUzI1NiJ9.eyJleHAiOjE3NDY3MTUwMDEsImFjY291bnQiOiJnZXNoIiwidmVyc2lvbiI6IjAuNS4yIn0.avGs9a50mOQL8rg5rHSq5aQ7T-1YNICLFh1yKBUrbF_uf7yVikFutt6_IIleW-59t7W1co2udI7oDsDxUxemjfbNLNX9qPDKUSsIVeYsNHjwthyOfO4aWHUEfaLYK_a2tZIcH2L6TkniTMFgrrEoGAAdQmYfAY68hgCtnscRmfVhn8ez5rds_sl-RNNFyb5bngvrbT02wyITjaQDqKlUfTq0xY6_1iiTAPw8a7DKm6SAwwUUaz2uH7wpDAGuJy_f5o4C0URsY1y524cSoSJz7IfHv4yLZqtwPbC3KitS23yaGDIQxUktyk9EObbYac1Bg3nn_D_Clmyr_G8VUbpdiw";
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
register('J', () => {
  emit("keyboardinput", { key: 'J' });
  console.log('J S triggered');
})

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
