import ReactDOM from "react-dom/client";
import {
  createBrowserRouter,
  RouterProvider,
} from "react-router-dom";
import "./styles.css";
import AuctionHouse from "./btui/auctionhouse";
import LauncherProvider from "./components/LauncherProvider";
import ErrorBoundary from "./components/ErrorBoundary";
import RouterErrorBoundary from "./components/RouterErrorBoundary";
import "./services/errorReportingService"; // Initialize error reporting service
import Login from "./Login";
import { invoke } from "@tauri-apps/api/core";
import Enhance from "./btui/enhance";
import Macros from "./btui/macros";
import Journal from "./btui/journal";
import Map from "./btui/map";
import BTMenu from "./btui/menu";
import {
  QueryClient,
  QueryClientProvider,
} from '@tanstack/react-query'
import RealmHonorMenu from "./btui/realmhonor/menu";
import CraftContainer from "./btui/craft/container";
import Bugs from "./btui/bugs";
import Chat from "./btui/chat";
import MyTest from "./btui/mytest";
import GameMap from "./btui/gamemap";
import MiniMenu from "./btui/minimenu";
import DelveWindowExample from "./btui/delve-window/example";
import MyRefreshTest from "./btui/myrefreshtest";
export const getBTToken = async (): Promise<string> => {
  const defaultToken = "eyJ0eXAiOiJKV1QiLCJhbGciOiJSUzI1NiJ9.eyJleHAiOjE3NTI1NzQ3MjgsImFjY291bnQiOiJnZXNoIiwidmVyc2lvbiI6IjAuNS4yIn0.B_UqV4IXVTzZ5UyhyCWvuN1Yvx4jlStglWZzjyN-e6WBfPfc3X7Yhamf-OJUiXJEboK5ljunu-5Z9X4-ywNCrkwlV1cAZHFvUzXIUZqt9Cdy98TAbd5ye7_g6ZW-rrQMNqZgrdRd8aoFOiyZS6hJNC39x-B2Tmh5GyXkb0s8kQGOyi8n-VYMGzJYuw7YilTsjMHz3Lvr5HrXc6ooegZefyPiL5DJ2QSUZmgCp2Bgli3f6SzXVtAqVFQHGFtbWoIO1IBl17yiRk3x5mvNnLSEy6n4zpiEpbnWyy8xtz1OL7_Ixg429tbncB6AsaXIR2pNlwY9G2Ez8-5HqxFGxpmmfw";
  try {
    return (await invoke("get_token")) || defaultToken;
  }
  catch (e) {
    return defaultToken
  }
}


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
    element: <DelveWindowExample />,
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
    path: "/btui/enhance",
    element: <Enhance />,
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

const queryClient = new QueryClient({
});
ReactDOM.createRoot(document.getElementById("root") as HTMLElement).render(
  <QueryClientProvider client={queryClient}>
    <ErrorBoundary>
      <LauncherProvider />
      <RouterProvider router={router} />
    </ErrorBoundary>
  </QueryClientProvider>
);
