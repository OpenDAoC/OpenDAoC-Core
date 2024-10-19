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
import RealmHonor from "./btui/realmhonor/tree";
import { isInExecutable } from "./http/http";
import {
  QueryClient,
  QueryClientProvider,
} from '@tanstack/react-query'
import RealmHonorMenu from "./btui/realmhonor/menu";
export const getBTToken = async (): Promise<string> => {
  const defaultToken = "eyJ0eXAiOiJKV1QiLCJhbGciOiJSUzI1NiJ9.eyJleHAiOjE3MjkyNDQ3MzEsImFjY291bnQiOiJnZXNoIiwidmVyc2lvbiI6IjAuMC4wIn0.gZhdFD_CToJ_PwREKdLmZc_rGGb61Y508Gf6RI_ukjk9q5pIvI-OZATjhjlIEZDHoDsrPj3XZq6BwtmtV3UBtRrTKvRQlBuU7OpiPGsLJsIeATTbP2iuVIdwqWL99R7wHQ6XGETtGsyVdotCpugvdowXmFmqxn7Jq32aTRwdSBz3eHBal-VfZ70fffCDZxKjlv26Yui03oOUO1RS_uYmfVKOjXx-k-JVy4D3MCO0COYxmM7B6YyXTBQypJY2bULRmpeJr2s2Jmgk6SIgAKoctgdHLYl0agF8_7MFlr9kG_SLjgehNpLG4pDORn8dh5UI8zmmaJO1x6_ZKHM70ERCeg";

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
