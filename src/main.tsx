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
import GameMap from "./btui/gamemap";
import MiniMenu from "./btui/minimenu";
import MyRefreshTest from "./btui/myrefreshtest";
import DelveWindow from "./btui/delve-window";
import { isInExecutable } from "./http/http";
import { getDevMode } from "./util";

export const getBTToken = async (): Promise<string> => {
    const defaultToken =
        "eyJ0eXAiOiJKV1QiLCJhbGciOiJSUzI1NiJ9.eyJleHAiOjE3NTYwNTU5MTQsImFjY291bnQiOiJnZXNoIiwidmVyc2lvbiI6IjAuNS4yIn0.D3__Atz1v6ur4D_2GDmKG4pfGN71Dv3Mn5y2Ux9Ul7aqqkY-HAj_eOrUcMbRr_h1yMaUbO51ugioxBYwpDdui4PC5EE4XIrANeaQxrwLbUlfYCTc-98-NKqqOQBvQ3pOateO8LfrF5m8dsnAjnWtchnrWCir6bUCuLYvZHV2MAqVqOU3znCDOCwSAtnqbrc26TzX-zI_MSZau0by_EifkNLHNbBucGrZSI-0rvnhjK_MOi7MRNztsNt1f7KZ0Rs4yF_YQtXSmU6QyoRrKHbR2l_jewQa3cNqsag7Ot57gvd-9KN1j4a1-pxcWu1SYoD_c0QThJ3qxw4l0jK6XbFtnw";
    try {
        return (await invoke("get_token")) || defaultToken;
    } catch (e) {
        return defaultToken;
    }
};

function forwardConsole(
    fnName: "log" | "debug" | "info" | "warn" | "error",
    logger: (message: string, ...args: any) => Promise<void>,
) {
    const original = console[fnName];
    console[fnName] = (message, ...args) => {
        original(message, ...args);
        if (isInExecutable()) {
            logger(`${message}: ${args.join("\n")}`);
        }
    };
}

const showDebugLog = true;

if (getDevMode() || showDebugLog) {
    forwardConsole("log", trace);
    forwardConsole("debug", debug);
    forwardConsole("info", info);
    forwardConsole("warn", warn);
    forwardConsole("error", error);
}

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
        path: "/btui/gamemap",
        element: <GameMap />,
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
