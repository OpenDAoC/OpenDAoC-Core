import React from "react";
import ReactDOM from "react-dom/client";
import {
  createBrowserRouter,
  RouterProvider,
} from "react-router-dom";
import "./styles.css";
import AuctionHouse from "./btui/auctionhouse";
import Craft from "./btui/craft";
import { appWindow } from "@tauri-apps/api/window";
import { listen } from '@tauri-apps/api/event'
import Salvage from "./btui/salvage";
import LauncherProvider from "./components/LauncherProvider";
import Login from "./Login";
import { invoke } from "@tauri-apps/api";
import Enhance from "./btui/enhance";
import Macros from "./btui/macros";

export const getBTToken = async (): Promise<string> => {
  const defaultToken = "eyJ0eXAiOiJKV1QiLCJhbGciOiJSUzI1NiJ9.eyJleHAiOjE3MTE4MTU4NzksImFjY291bnQiOiJnZXNoIiwiY2xhaW0yIjoiY2xhaW0yLXZhbHVlIn0.cyCoaPjMIIS-MGoWXel9oq0GpBFh5bmdRzM41RnFVJZA0XXltW0VFB5i42nOZzp9bbIYrNp4qnEYniwd58g6cLtUQ4lGIPM2CUX8VoJUejS_CDs54vQi0oCqN0Vj_JFkNEJbDILKd9B9A5lz9uE_W3WVg80_DKSqLri2JvnewHZjF_nsw8ev3ZKRgQUYzNJDpemwAqVMrZ6QL9s3mqEcxsyHo8-aDP_wxvvf2LwK3d8-zlmD88GxKZwWue_84k5d-PgWB7cdODM18qBo6hSQbtNaP6jnuf_KU2Uhrr3Ut6ah7keXgrVzPOAKxNfEhm725bgjnS_h_6xuypOa_SP83A";

  try {
    return (await invoke("get_token")) || defaultToken;
  }
  catch (e) {
    return defaultToken
  }
}


appWindow.onFocusChanged((focused) => {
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
