import ReactDOM from "react-dom/client";
import { createBrowserRouter, RouterProvider } from "react-router-dom";
import "./styles.css";
import AuctionHouse from "./btui/auctionhouse";
import LauncherProvider from "./components/LauncherProvider";
import ErrorBoundary from "./components/ErrorBoundary";
import RouterErrorBoundary from "./components/RouterErrorBoundary";
import "./services/errorReportingService"; // Initialize error reporting service
import Login from "./Login";
import { invoke } from "@tauri-apps/api/core";
import Macros from "./btui/macros";
import Journal from "./btui/journal";
import Map from "./btui/map";
import BTMenu from "./btui/menu";
import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import RealmHonorMenu from "./btui/realmhonor/menu";
import CraftContainer from "./btui/craft/container";
import Bugs from "./btui/bugs";
import Chat from "./btui/chat";
import MyTest from "./btui/mytest";
import GameMap from "./btui/gamemap";
import MiniMenu from "./btui/minimenu";
import MyRefreshTest from "./btui/myrefreshtest";
import DelveWindow from "./btui/delve-window";
export const getBTToken = async (): Promise<string> => {
  const defaultToken = "eyJ0eXAiOiJKV1QiLCJhbGciOiJSUzI1NiJ9.eyJleHAiOjE3NTU4MTE5MzEsImFjY291bnQiOiJnZXNoIiwidmVyc2lvbiI6IjAuNS4yIn0.BCaawOdWtoDUuj1iwafo1FvEs2UCB-xO4suhQKHHgvcFHkjSxOn7orPSj_NLHw3JFMaIywF5WFfIxkKMJPuEY6UQDUBy4o3zZVI2xelN_qgNN-nC8thPQR1m5QsVDlrd_vb_va0VSDIQl6SyDLyeq9Jq6uY8dUb1BVP_qsi3pMfD_ZeLtOFdClV3Tl61Iva75DlD9-VONIXRV_qYUitNNW39zbKN5prALEOQfqanIJ14wif3y4Qi5aR6eG-F9QqQoOOBV8-tJZCSDAcOEFsB1YrkyFD47TK9W2YfhQvJ4oZGUQ9iVqd_8LlV_1FoN_GAecC1ocoK-uxIc1IgwnabVw";
  try {
    return (await invoke("get_token")) || defaultToken;
  }
  catch (e) {
    return defaultToken
  }
}

//forwardConsole('log', trace);
//forwardConsole('debug', debug);
//forwardConsole('info', info);
//forwardConsole('warn', warn);
//forwardConsole('error', error);

// Moved to LauncherProvider to avoid breaking fast refresh
const router = createBrowserRouter([
  {
    path: "/",
    element: <Login />,
    errorElement: <RouterErrorBoundary />
  },
  {
    path: "/ingamee",
    element: <AuctionHouse />,
    errorElement: <RouterErrorBoundary />
  },
  {
    path: "/btui/auctionhouse",
    element: <AuctionHouse />,
    errorElement: <RouterErrorBoundary />
  },
  {
    path: "/btui/craft",
    element: <CraftContainer />,
    errorElement: <RouterErrorBoundary />
  },
  {
    path: "/btui/delve",
    element: <DelveWindow />,
    errorElement: <RouterErrorBoundary />
  },
  {
    path: "/btui/bugs",
    element: <Bugs />,
    errorElement: <RouterErrorBoundary />
  },
  {
    path: "/btui/chat",
    element: <Chat />,
    errorElement: <RouterErrorBoundary />
  },
  {
    path: "/btui/map",
    element: <Map />,
    errorElement: <RouterErrorBoundary />
  },
  {
    path: "/btui/mytest",
    element: <MyTest />,
    errorElement: <RouterErrorBoundary />
  },
  {
    path: "/btui/myrefreshtest",
    element: <MyRefreshTest />,
    errorElement: <RouterErrorBoundary />
  },
  {
    path: "/btui/gamemap",
    element: <GameMap />,
    errorElement: <RouterErrorBoundary />
  }, 
  {
    path: "/btui/macros",
    element: <Macros />,
    errorElement: <RouterErrorBoundary />
  },
  {
    path: "/btui/journal",
    element: <Journal />,
    errorElement: <RouterErrorBoundary />
  },
  {
    path: "/btui/realmhonormenu",
    element: <RealmHonorMenu />,
    errorElement: <RouterErrorBoundary />
  },
  {
    path: "/btui/menu",
    element: <BTMenu />,
    errorElement: <RouterErrorBoundary />
  },
  {
    path: "/btui/minimenu",
    element: <MiniMenu />,
    errorElement: <RouterErrorBoundary />
  }
]);

const queryClient = new QueryClient({});
ReactDOM.createRoot(document.getElementById("root") as HTMLElement).render(
    <QueryClientProvider client={queryClient}>
        <ErrorBoundary>
            <LauncherProvider />
            <RouterProvider router={router} />
        </ErrorBoundary>
    </QueryClientProvider>,
);
