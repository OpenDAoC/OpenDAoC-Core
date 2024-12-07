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
import BTMenu from "./btui/menu";
import { isInExecutable } from "./http/http";
import {
  QueryClient,
  QueryClientProvider,
} from '@tanstack/react-query'
import RealmHonorMenu from "./btui/realmhonor/menu";
import CraftContainer from "./btui/craft/container";
export const getBTToken = async (): Promise<string> => {
  const defaultToken = "eyJ0eXAiOiJKV1QiLCJhbGciOiJSUzI1NiJ9.eyJleHAiOjE3MzMxNTUzMTksImFjY291bnQiOiJnZXNoIiwidmVyc2lvbiI6IjAuNC4yIn0.gLucj_SH0RMpDZT3agnziiizXmE4WuIk3a1hLwYDmGf_uVFQcHRXEuipWjYWFFzAnSyxc6k5I3F9Vz4Slw-0WnbcEofYW1SQ0_SGjCaWlbrXfVHH53ILg4TveWjT2sHBP5p1hXClxJtVP4EvWa0LQUAODUK3XTtNpzKOpYTNv_kZYtWfrL8zOTUtq5JSXUIlQqT7mT0NoJZkm_g5A5JF32rjwTnRW1bjqFRIPcjBgbnkYOSMc_CzIyp0VKBQlbjay4rdH7FQa7LcIPgFyuYna1f5tSosT166ZHRdrHZ2emKuUUSdr5RxCoppxIdXdTPh7UDHl6uCOLSeLl9EqSpxaA";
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
