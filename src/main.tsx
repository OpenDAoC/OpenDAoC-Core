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
  const defaultToken = "eyJ0eXAiOiJKV1QiLCJhbGciOiJSUzI1NiJ9.eyJleHAiOjE3MTg2NTk5MjEsImFjY291bnQiOiJnZXNoIiwidmVyc2lvbiI6IjEuMC4wIn0.P0BF402Hc292n3DA-62rBc7qliqZzD63Z4Y0oenQUWi-kY_bVKOxsgN3yX1l-yJ7ym-Dh5gF2yxnNT_RXUoQKRn2LOukx2BN_t8vtmXI_HFm3eRcCUU0-0m0LjEgSnnqpXHUa16yeg5rpK-nsZIvQH6mjHFPnz3w3ia6xTIU0eaFYHyQS_zm6D0ImxvRVXhnv9ObGMbGbRYAJTjQGkplBmDWRY0WY1p5hSVwYxzBdft9XmiYwUViaCX08-aGt5IAII-2fw1xwhoTxi6Emz4mipnS9LPm788zPCRza_bqxj5xpYzaFrsp2no9TM6yAHXWMJCR_dwybuD8oMNGGRrbkA";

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
