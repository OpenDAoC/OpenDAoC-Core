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
  const defaultToken = "eyJ0eXAiOiJKV1QiLCJhbGciOiJSUzI1NiJ9.eyJleHAiOjE3MTk2NjE5MTMsImFjY291bnQiOiJnZXNoIiwidmVyc2lvbiI6IjEuMC4wIn0.Ai3Fy3Tqfnri2Id4uTnB1-lRG18NIaeRmxS_GlulCD96bJqsHexWXeppnqpWtQUDPTgROi98Kpl6OOyFBV0w67KFbkHSf_CVPQ3qpS-AuFQln_7t0RgINUMDwLVWeDAk14YEd1dMZflygDlITbnPRkEiRSwQTzKXo3qePT_m8k6bTjG1-3v7T732OfUrgmyEDtOpYZOJYIrYXPqEJA3GLY0wBnMK2K0R1jU__jx3rCwjTeifC4aJBiG7st3N0d6c86Pk34M3sB1JbB1WPLwWLnq2Tr1pT_cHFXo-IgUDb8fH4MShAgv5YyOSQahVH0V_V3rBHez65QEgrb3Fh5slbw";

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
