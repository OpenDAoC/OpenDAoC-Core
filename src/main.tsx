import React from "react";
import ReactDOM from "react-dom/client";
import {
  createBrowserRouter,
  RouterProvider,
} from "react-router-dom";
import "./styles.css";
import AuctionHouse from "./btui/auctionhouse";
import Craft from "./btui/craft";
import { getCurrent } from '@tauri-apps/api/window';
import { listen } from '@tauri-apps/api/event'
import Salvage from "./btui/salvage";
import LauncherProvider from "./components/LauncherProvider";
import Login from "./Login";
import { invoke } from "@tauri-apps/api/core";
import Enhance from "./btui/enhance";
import Macros from "./btui/macros";

export const getBTToken = async (): Promise<string> => {
  const defaultToken = "eyJ0eXAiOiJKV1QiLCJhbGciOiJSUzI1NiJ9.eyJleHAiOjE3MTI2MDkwODEsImFjY291bnQiOiJnZXNoIiwiY2xhaW0yIjoiY2xhaW0yLXZhbHVlIn0.HCUgWdKD9td1q34RyPEKp84SPcrsi5HqvZ12pX_UMGA4OLWV3uXFqEuXB-Io3W3jafWoY5mTCvLeVGC_x2X6GaHv-t6OvRJwE5TiMiexEmI27o1mYyIQxFYFrWbqAyiObfjCSUyOCNCot0Sg-Fj6Onn3JxYW0XjbsqnM5OJqA6ZDLZDhBg48x8ISN5avjRXUENOFQwtC0FN4fuzUKixrQdDsuxduvjp6rEqWUn6c0xayqosKM6YHXx65VXE6Gi2d6cVprnk5yLf-GyPncSV4DD025lj_uX1SS9FntFivzGT5dFelXx7KbOQRN0hHi4IOhPQA5EeG3LLNeojmLWWR5w";

  try {
    return (await invoke("get_token")) || defaultToken;
  }
  catch (e) {
    return defaultToken
  }
}


getCurrent().onFocusChanged((focused) => {
  console.log("onFocusChanged", focused);
});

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
]);

ReactDOM.createRoot(document.getElementById("root") as HTMLElement).render(
  <React.StrictMode>
    <LauncherProvider />
    <RouterProvider router={router} />
    {/*<App />*/}
  </React.StrictMode>,
);
