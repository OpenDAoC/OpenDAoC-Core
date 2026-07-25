import { lazy, Suspense } from "react";
import ReactDOM from "react-dom/client";
import {
  createBrowserRouter,
  Navigate,
  RouterProvider,
} from "react-router-dom";
import "./styles.css";
import LauncherProvider from "./components/LauncherProvider";
import ErrorBoundary from "./components/ErrorBoundary";
import RouterErrorBoundary from "./components/RouterErrorBoundary";
import "./services/errorReportingService"; // Initialize error reporting service
import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { isTauri } from "./http/http";
import BTUIProvider from "./btui/components/BTUIProvider";
import { PlayerInfoProvider } from "./btui/components/PlayerInfoProvider";
import { isWebShellPage } from "./login/webShellPages";
import { lockLauncherTextScaling } from "./utils/webviewZoom";
export { getBTToken } from "./auth/token";

const AuctionHouse = lazy(() => import("./btui/auctionhouse"));
const BadgesPage = lazy(() => import("./btui/badges"));
const BTFormWindow = lazy(() => import("./btui/form"));
const Bugs = lazy(() => import("./btui/bugs"));
const CharacterCustomiser = lazy(() => import("./btui/charactercustomiser"));
const CharacterPage = lazy(() => import("./btui/characterpage"));
const Chat = lazy(() => import("./btui/chat"));
const CommandCenter = lazy(() => import("./btui/commandcenter"));
const CraftContainer = lazy(() => import("./btui/craft/container"));
const DelveWindow = lazy(() => import("./btui/delve-window"));
const Feedback = lazy(() => import("./btui/feedback"));
const FloatingUi = lazy(() => import("./btui/floating-ui"));
const FloatingUiPositionEditor = lazy(
  () => import("./btui/floating-ui/position-editor"),
);
const GmNpcWindow = lazy(() => import("./btui/gmnpc"));
const GroupWindow = lazy(() => import("./btui/group"));
const GuildContainer = lazy(() => import("./btui/guild/container"));
const GuildFinderContainer = lazy(() => import("./btui/guildfinder/container"));
const InGameSettings = lazy(() => import("./btui/ingamesettings"));
const InventoryWindow = lazy(() => import("./btui/inventory"));
const ItemDatabaseWindow = lazy(() => import("./btui/itemdatabase"));
const Journal = lazy(() => import("./btui/journal"));
const KeepReforgeWindow = lazy(() => import("./btui/keepreforge"));
const KeyBindingsWindow = lazy(() => import("./btui/keybindings"));
const LFGContainer = lazy(() => import("./btui/lfg/container"));
const Login = lazy(() => import("./Login"));
const LoyaltyWindow = lazy(() => import("./btui/loyalty"));
const LootChestWindow = lazy(() => import("./btui/lootchest"));
const LootRollWindow = lazy(() => import("./btui/lootroll"));
const Map = lazy(() => import("./btui/map"));
const MerchantWindow = lazy(() => import("./btui/merchant"));
const BTUIMenu = lazy(() => import("./btui/menu"));
const MiniMenu = lazy(() => import("./btui/minimenu"));
const MiniMenuToggle = lazy(() => import("./btui/minimenu-toggle"));
const MyRefreshTest = lazy(() => import("./btui/myrefreshtest"));
const MyTest = lazy(() => import("./btui/mytest"));
const PatchNotesWindow = lazy(() => import("./btui/patchnotes"));
const PatternsWindow = lazy(() => import("./btui/patterns"));
const PlayerDashboard = lazy(() => import("./btui/dashboard"));
const QuestLog = lazy(() => import("./btui/questlog"));
const RealmHonorMenu = lazy(() => import("./btui/realmhonor/menu"));
const RealmWarContainer = lazy(() => import("./btui/realmwar/container"));
const Sequences = lazy(() => import("./btui/macros"));
const TipsWindow = lazy(() => import("./btui/tips"));
const TooltipOverlayWindow = lazy(() => import("./btui/tooltip-overlay"));
const UITest = lazy(() => import("./btui/uitest"));
const TemplateBuilderContainer = lazy(
  () => import("./btui/templatebuilder/container"),
);
const WSTestContainer = lazy(() => import("./btui/wstest/container"));

const USE_PATTERN_MOCK_ROUTE = import.meta.env.DEV && true;
const CAN_OPEN_BTUI_WEB_PREVIEW =
  isTauri || import.meta.env.DEV || window.location.search.includes("mock=1");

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
    element: CAN_OPEN_BTUI_WEB_PREVIEW ? <CraftContainer /> : <Login />,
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
    path: "/btui/group",
    element: isTauri ? <GroupWindow /> : <Login />,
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
    element: isTauri ? <Chat /> : <Login />,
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
    path: "/btui/uitest",
    element: <UITest />,
    errorElement: <RouterErrorBoundary />,
  },
  {
    path: "/btui/sequences",
    element: isTauri ? <Sequences /> : <Navigate to="/" replace />,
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
    path: "/btui/tips",
    element: isTauri ? <TipsWindow /> : <Login />,
    errorElement: <RouterErrorBoundary />,
  },
  {
    path: "/btui/floating-ui",
    element: isTauri ? <FloatingUi /> : <Login />,
    errorElement: <RouterErrorBoundary />,
  },
  {
    path: "/btui/tooltip-overlay",
    element: isTauri ? <TooltipOverlayWindow /> : <Login />,
    errorElement: <RouterErrorBoundary />,
  },
  {
    path: "/btui/floating-ui-position-editor",
    element: isTauri ? <FloatingUiPositionEditor /> : <Login />,
    errorElement: <RouterErrorBoundary />,
  },
  {
    path: "/btui/lootchest",
    element: CAN_OPEN_BTUI_WEB_PREVIEW ? <LootChestWindow /> : <Login />,
    errorElement: <RouterErrorBoundary />,
  },
  {
    path: "/btui/lootroll",
    element: CAN_OPEN_BTUI_WEB_PREVIEW ? <LootRollWindow /> : <Login />,
    errorElement: <RouterErrorBoundary />,
  },
  {
    path: "/btui/menu",
    element: <BTUIMenu />,
    errorElement: <RouterErrorBoundary />,
  },
  {
    path: "/btui/minimenu",
    element: <MiniMenu />,
    errorElement: <RouterErrorBoundary />,
  },
  {
    path: "/btui/minimenu-toggle",
    element: <MiniMenuToggle />,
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
    path: "/btui/ingamesettings",
    element: CAN_OPEN_BTUI_WEB_PREVIEW ? <InGameSettings /> : <Login />,
    errorElement: <RouterErrorBoundary />,
  },
  {
    path: "/btui/patterns",
    element: isTauri ? <PatternsWindow /> : <Login />,
    errorElement: <RouterErrorBoundary />,
  },
  {
    path: "/btui/patchnotes",
    element: CAN_OPEN_BTUI_WEB_PREVIEW ? <PatchNotesWindow /> : <Login />,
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
lockLauncherTextScaling();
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
          <Suspense fallback={null}>
            <RouterProvider router={router} />
          </Suspense>
        </BTUIProvider>
      </ErrorBoundary>
    </PlayerInfoProvider>
  </QueryClientProvider>,
);
