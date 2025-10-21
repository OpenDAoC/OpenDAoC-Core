import ReactDOM from "react-dom/client";
import { createBrowserRouter, RouterProvider } from "react-router-dom";
import "./styles.css";
import AuctionHouse from "./btui/auctionhouse";
import LauncherProvider from "./components/LauncherProvider";
import ErrorBoundary from "./components/ErrorBoundary";
import RouterErrorBoundary from "./components/RouterErrorBoundary";
import { error, debug, trace, info, warn } from "@tauri-apps/plugin-log";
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
import MiniMenu from "./btui/minimenu";
import MyRefreshTest from "./btui/myrefreshtest";
import DelveWindow from "./btui/delve-window";
import { isInExecutable } from "./http/http";

export const getBTToken = async (): Promise<string> => {
    const defaultToken =
        "eyJ0eXAiOiJKV1QiLCJhbGciOiJSUzI1NiJ9.eyJleHAiOjE3NjEwNjQ5NzgsImFjY291bnQiOiJnZXNoIiwidmVyc2lvbiI6IjAuOC4yIn0.bhdIl0Qn8b3lyeuqadM2ggqxM4ia5vZx7cFwb2H8T5JezFzco5eO4PUkRvfPR3xMIm76fbUiLVMuJPtGIhb1r2dhsiu1QDx2XirHsbdHtvZ4esNGyrCYxw-vcoPr7E-ggD2hxEMzpnIxXaSCDgYule5k7yIR2m8mnrPmM3n9rHawVbRMEjo6LGv_LYMXxfgAJoqYH_B8gx5PWTEBCVOKw_tGywHiShdNOmUynkcPPeruh7PFWY9Hh4LbC1KZqo0Rd_x7dtICu-lV61lTX8Z8QXF9AM4dPp33iYM9sF9fzc1h3fSvh6VTuJAVy8jNfebplc_xJnfgz9Oov0ZDkKIfOQ";
    try {
        return (await invoke("get_token")) || defaultToken;
    } catch (e) {
        return defaultToken;
    }
};

// Moved to LauncherProvider to avoid breaking fast refresh
const router = createBrowserRouter([
    {
        path: "/",
        element: <Login />,
        errorElement: <RouterErrorBoundary />,
    },
    {
        path: "/ingamee",
        element: <AuctionHouse />,
        errorElement: <RouterErrorBoundary />,
    },
    {
        path: "/btui/auctionhouse",
        element: <AuctionHouse />,
        errorElement: <RouterErrorBoundary />,
    },
    {
        path: "/btui/craft",
        element: <CraftContainer />,
        errorElement: <RouterErrorBoundary />,
    },
    {
        path: "/btui/delve",
        element: <DelveWindow />,
        errorElement: <RouterErrorBoundary />,
    },
    {
        path: "/btui/bugs",
        element: <Bugs />,
        errorElement: <RouterErrorBoundary />,
    },
    {
        path: "/btui/chat",
        element: <Chat />,
        errorElement: <RouterErrorBoundary />,
    },
    {
        path: "/btui/map",
        element: <Map />,
        errorElement: <RouterErrorBoundary />,
    },
    {
        path: "/btui/mytest",
        element: <MyTest />,
        errorElement: <RouterErrorBoundary />,
    },
    {
        path: "/btui/myrefreshtest",
        element: <MyRefreshTest />,
        errorElement: <RouterErrorBoundary />,
    },
    {
        path: "/btui/macros",
        element: <Macros />,
        errorElement: <RouterErrorBoundary />,
    },
    {
        path: "/btui/journal",
        element: <Journal />,
        errorElement: <RouterErrorBoundary />,
    },
    {
        path: "/btui/realmhonormenu",
        element: <RealmHonorMenu />,
        errorElement: <RouterErrorBoundary />,
    },
    {
        path: "/btui/menu",
        element: <BTMenu />,
        errorElement: <RouterErrorBoundary />,
    },
    {
        path: "/btui/minimenu",
        element: <MiniMenu />,
        errorElement: <RouterErrorBoundary />,
    },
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
