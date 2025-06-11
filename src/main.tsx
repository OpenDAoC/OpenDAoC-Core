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
  const defaultToken = "eyJ0eXAiOiJKV1QiLCJhbGciOiJSUzI1NiJ9.eyJleHAiOjE3NDk2NjAyODQsImFjY291bnQiOiJnZXNoIiwidmVyc2lvbiI6IjAuNS4yIn0.JNVTwi9ERMYEckoQCrIZU5OubJfRO8Cu-nyw6mxxFUUsl9V_8eQvmtrp8xEaA_9jQ_ravpC0ASAynW5a5qY7I2EztEqZttSmwLT0XfdUu8A-N18xXr7UpazCRozSxvHYJBuGK4M9Zf8WiA7XSzyHNKuOfO4T-MBCHuF6JMDO6bS3oU6Ru-kbHGhJdnNvGKzTkkvuYmVj1MRWE-W4lKA-SNu4jO96TpVFn10owuQo4Xz2uoaFHJfsk5f_UNX_13DOffLX6cUxrw5fnVwtAbceffKQe_G6sPtK7c3bIEI1UsP9kXLnCvBJTSyMqr2_eri_4Cb05iRyjEIjKfrjwxF1tg";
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
