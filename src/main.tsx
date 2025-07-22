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
import MyRefreshTest from "./btui/myrefreshtest";
import DelveWindow from "./btui/delve-window";
export const getBTToken = async (): Promise<string> => {
  const defaultToken = "eyJ0eXAiOiJKV1QiLCJhbGciOiJSUzI1NiJ9.eyJleHAiOjE3NTMwMzA3NzQsImFjY291bnQiOiJnZXNoIiwidmVyc2lvbiI6IjAuNS4yIn0.NtFS-DyQy6GVrIOCsBWOyibucrQIxL_rv3ugbpbabCwGbaq3chgnePSgt7narse-cJ6YbAaEf2qy5SzaSx5Px_pOvcgyhlESVEtphq3vLleUHQLKoDov4MlbPUfI86kM4yt-V1GA4DdJ4tBxzlmCn96FDSbqNpM9WYaHn2nCyEVMgyS3P-B3aa_3evEuG3zSLlusDb5RdqVprhTeLSW_I6fTgqmncU8yFCeXB3eKGB64xby59yzc2Sqs3d9pBsi3h6e97XxPUIbQrl5JxnpFKw2A32SdZeviL4ROUYjDHo40zA2d6DBUVvRmlDodu5D4LMcDq5sR6UkJ_AdLXSJEzQ";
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
