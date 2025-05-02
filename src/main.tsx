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
  const defaultToken = "eyJ0eXAiOiJKV1QiLCJhbGciOiJSUzI1NiJ9.eyJleHAiOjE3MzUyNDEyMDAsImFjY291bnQiOiJnZXNoIiwidmVyc2lvbiI6IjAuNC42In0.g0YhID8j7nh-Dr13fx8UL1Ptkz0ysaDb7beyjmIoSxeFHUIhi5s3NwpJSQpxz3Rc9m88Xrj5gl9PyNhOqPg7Ag2BRFCGBQy9DVov4u9OiEUq7VJOyAs1IvTxtmTyY4QQTEdTA5xWR95-B31EowIXfIgj9hbYJyjzUw-_wRVxXK1MQTXfe4chqPXwj8on-Un8_r-ATqjDHvYqF91S03BVUcxCykH0QmtPiMXE04dGa4rlbqj6ot9q8QbslvtKCCm_Gy1KNt8rciyAemMxrX6qu28lrME9tW-BKvSPRDy3gRhKL-MzeP77xRNbF3WdJjYziyop_aSpa6CSCuqvVG7h3g";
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
