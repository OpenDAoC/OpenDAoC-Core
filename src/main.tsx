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
import Sequences from "./btui/macros";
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
import LFGContainer from "./btui/lfg/container";
import { getCookie } from "./util";
import { isTauri } from "./http/http";
import BTUIProvider from "./btui/components/BTUIProvider";
import { PlayerInfoProvider } from "./btui/components/PlayerInfoProvider";
import BadgesPage from "./btui/badges";
import PlayerDashboard from "./btui/dashboard";
import WSTestContainer from "./btui/wstest/container";
import TemplateBuilderContainer from "./btui/templatebuilder/container";
import ItemDatabaseWindow from "./btui/itemdatabase";
import CharacterCustomiser from "./btui/charactercustomiser";
import CharacterPage from "./btui/characterpage";
import Feedback from "./btui/feedback";
import InventoryWindow from "./btui/inventory";
import MerchantWindow from "./btui/merchant";
import { isWebShellPage } from "./login/webShellPages";
import GuildFinderContainer from "./btui/guildfinder/container";
import RealmWarContainer from "./btui/realmwar/container";
import QuestLog from "./btui/questlog";
import BTFormWindow from "./btui/form";
import GuildContainer from "./btui/guild/container";
import GmNpcWindow from "./btui/gmnpc";
import LoyaltyWindow from "./btui/loyalty";
import LootRollWindow from "./btui/lootroll";
import PatternsWindow from "./btui/patterns";
import CommandCenter from "./btui/commandcenter";
import KeyBindingsWindow from "./btui/keybindings";
import KeepReforgeWindow from "./btui/keepreforge";

const USE_PATTERN_MOCK_ROUTE = import.meta.env.DEV && true;

export const getBTToken = async (): Promise<string | undefined> => {
  const defaultToken =
    " .eyJleHAiOjE3NjM0MTU2OTcsImFjY291bnQiOiJnZXNoIiwidmVyc2lvbiI6IjAuOC4yIn0.g6-_UrS_b3nqmFUuquV2vmzguSbY2lHfShN3KrRJg32Nbig5XsQsXhLHSZce6SHBv3DyxF_XMdcGtgF7Z4IhSx_x8OjFx9HK5lj0_XlmndS7eoo2RAp2SAN2xmCm7n4ScIUZABk6U4lMEnbccacbUfcXNsToIJP7mVci_vpgmr_InU_Hn38QgTyLw5aEwyLzzfrEWrzr9kUFzL0D-4heXPsmJ0dpad7uqM7sYsuSnBHhjASqZPaMHDkU-Jg0cZDHamWAbkcmezC0SBZFHXSkHY_M3DrUcCgizBK8atNk0FgY7hZVVmsJdwxzZS7nWOK1H1gZpoy61a91LF3Z3fviJQ";

  if (!isTauri) {
    return getCookie("auth_token");
  }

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
    element: isTauri ? <AuctionHouse /> : <Login />,
    errorElement: <RouterErrorBoundary />,
  },
  {
    path: "/btui/itemdatabase",
    element: isTauri ? <ItemDatabaseWindow /> : <Login />,
    errorElement: <RouterErrorBoundary />,
  },
  {
    path: "/btui/badges",
    element: <BadgesPage />,
    errorElement: <RouterErrorBoundary />,
  },
  {
    path: "/btui/dashboard",
    element: <PlayerDashboard />,
    errorElement: <RouterErrorBoundary />,
  },
  {
    path: "/btui/craft",
    element: isTauri ? <CraftContainer /> : <Login />,
    errorElement: <RouterErrorBoundary />,
  },
  {
    path: "/btui/wstest",
    element: <WSTestContainer />,
    errorElement: <RouterErrorBoundary />,
  },
  {
    path: "/btui/lfg",
    element: isTauri ? <LFGContainer /> : <Login />,
    errorElement: <RouterErrorBoundary />,
  },
  {
    path: "/btui/guildfinder",
    element: isTauri ? <GuildFinderContainer /> : <Login />,
    errorElement: <RouterErrorBoundary />,
  },
  {
    path: "/btui/guild",
    element: isTauri ? <GuildContainer /> : <Login />,
    errorElement: <RouterErrorBoundary />,
  },
  {
    path: "/btui/gmnpc",
    element: isTauri ? <GmNpcWindow /> : <Login />,
    errorElement: <RouterErrorBoundary />,
  },
  {
    path: "/btui/realmwar",
    element: isTauri ? <RealmWarContainer /> : <Login />,
    errorElement: <RouterErrorBoundary />,
  },
  {
    path: "/btui/delve",
    element: <DelveWindow />,
    errorElement: <RouterErrorBoundary />,
  },
  {
    path: "/btui/bugs",
    element: isTauri ? <Bugs /> : <Login />,
    errorElement: <RouterErrorBoundary />,
  },
  {
    path: "/btui/chat",
    element: <Chat />,
    errorElement: <RouterErrorBoundary />,
  },
  {
    path: "/btui/map",
    element: isTauri ? <Map /> : <Login />,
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
    path: "/btui/sequences",
    element: isTauri ? <Sequences /> : <Login />,
    errorElement: <RouterErrorBoundary />,
  },
  {
    path: "/btui/journal",
    element: <Journal />,
    errorElement: <RouterErrorBoundary />,
  },
  {
    path: "/btui/questlog",
    element: <QuestLog />,
    errorElement: <RouterErrorBoundary />,
  },
  {
    path: "/btui/realmhonormenu",
    element: <RealmHonorMenu />,
    errorElement: <RouterErrorBoundary />,
  },
  {
    path: "/btui/loyalty",
    element: isTauri ? <LoyaltyWindow /> : <Login />,
    errorElement: <RouterErrorBoundary />,
  },
  {
    path: "/btui/lootroll",
    element:
      isTauri || window.location.search.includes("mock=1") ? (
        <LootRollWindow />
      ) : (
        <Login />
      ),
    errorElement: <RouterErrorBoundary />,
  },
  {
    path: "/btui/minimenu",
    element: <MiniMenu />,
    errorElement: <RouterErrorBoundary />,
  },
  {
    path: "/btui/template",
    element: isTauri ? <TemplateBuilderContainer /> : <Login />,
    errorElement: <RouterErrorBoundary />,
  },
  {
    path: "/btui/charactercustomiser",
    element: isTauri ? <CharacterCustomiser /> : <Login />,
    errorElement: <RouterErrorBoundary />,
  },
  {
    path: "/btui/character",
    element: <CharacterPage />,
    errorElement: <RouterErrorBoundary />,
  },
  {
    path: "/btui/feedback",
    element: isTauri ? <Feedback /> : <Login />,
    errorElement: <RouterErrorBoundary />,
  },
  {
    path: "/btui/inventory",
    element: isTauri ? <InventoryWindow /> : <Login />,
    errorElement: <RouterErrorBoundary />,
  },
  {
    path: "/btui/patterns",
    element: isTauri || USE_PATTERN_MOCK_ROUTE ? <PatternsWindow /> : <Login />,
    errorElement: <RouterErrorBoundary />,
  },
  {
    path: "/btui/commandcenter",
    element: isTauri ? <CommandCenter /> : <Login />,
    errorElement: <RouterErrorBoundary />,
  },
  {
    path: "/btui/keybindings",
    element: isTauri ? <KeyBindingsWindow /> : <Login />,
    errorElement: <RouterErrorBoundary />,
  },
  {
    path: "/btui/keepreforge",
    element:
      isTauri || window.location.search.includes("mock=1") ? (
        <KeepReforgeWindow />
      ) : (
        <Login />
      ),
    errorElement: <RouterErrorBoundary />,
  },
  {
    path: "/btui/merchant",
    element: isTauri ? <MerchantWindow /> : <Login />,
    errorElement: <RouterErrorBoundary />,
  },
  {
    path: "/btui/form",
    element: isTauri ? <BTFormWindow /> : <Login />,
    errorElement: <RouterErrorBoundary />,
  },
]);

const queryClient = new QueryClient({});
if (
  !window.location.pathname.startsWith("/btui") ||
  (!isTauri && isWebShellPage(window.location.pathname))
) {
  document.getElementById("root")?.classList.add("launcher-window");
}
ReactDOM.createRoot(document.getElementById("root") as HTMLElement).render(
  <QueryClientProvider client={queryClient}>
    <PlayerInfoProvider>
      <ErrorBoundary>
        <LauncherProvider />
        <BTUIProvider>
          <RouterProvider router={router} />
        </BTUIProvider>
      </ErrorBoundary>
    </PlayerInfoProvider>
  </QueryClientProvider>,
);
