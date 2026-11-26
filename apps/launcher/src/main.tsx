import "./instrument";

import { lazy, Suspense } from "react";
import ReactDOM from "react-dom/client";
import { Navigate, RouterProvider } from "react-router-dom";
import { reactErrorHandler, wrapCreateBrowserRouterV7 } from "@sentry/react";
import { createBrowserRouter } from "react-router-dom";
import "./styles.css";
import LauncherProvider from "./components/LauncherProvider";
import ErrorBoundary from "./components/ErrorBoundary";
import RouterErrorBoundary from "./components/RouterErrorBoundary";
import "./services/errorReportingService"; // Initialize error reporting service
import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { isBTUIRuntime, isTauri } from "./http/http";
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
const EzCompass = lazy(() => import("./btui/ezcompass"));
const Feedback = lazy(() => import("./btui/feedback"));
const FloatingUi = lazy(() => import("./btui/floating-ui"));
const FloatingUiPositionEditor = lazy(
  () => import("./btui/floating-ui/position-editor"),
);
const GmNpcWindow = lazy(() => import("./btui/gmnpc"));
const TrainingDummyWindow = lazy(() => import("./btui/trainingdummy"));
const GroupWindow = lazy(() => import("./btui/group"));
const GuildContainer = lazy(() => import("./btui/guild/container"));
const GuildFinderContainer = lazy(() => import("./btui/guildfinder/container"));
const TimeTrialsContainer = lazy(() => import("./btui/timetrials/container"));
const InGameSettings = lazy(() => import("./btui/ingamesettings"));
const KeybindingsWindow = lazy(() => import("./btui/keybindings"));
const InventoryWindow = lazy(() => import("./btui/inventory"));
const CharacterBagsWindow = lazy(() => import("./btui/characterbags"));
const ItemDatabaseWindow = lazy(() => import("./btui/itemdatabase"));
const Journal = lazy(() => import("./btui/journal"));
const LFGContainer = lazy(() => import("./btui/lfg/container"));
const Login = lazy(() => import("./Login"));
const LoyaltyWindow = lazy(() => import("./btui/loyalty"));
const StandingWindow = lazy(() => import("./btui/standing"));
const ScoutReportWindow = lazy(() => import("./btui/scoutreport"));
const LootChestWindow = lazy(() => import("./btui/lootchest"));
const BuybackWindow = lazy(() => import("./btui/buyback"));
const BestiaryWindow = lazy(() => import("./btui/bestiary"));
const LootRollWindow = lazy(() => import("./btui/lootroll"));
const Map = lazy(() => import("./btui/map"));
const MerchantWindow = lazy(() => import("./btui/merchant"));
const BTUIMenu = lazy(() => import("./btui/menu"));
const MiniMenu = lazy(() => import("./btui/minimenu"));
const MiniMenuToggle = lazy(() => import("./btui/minimenu-toggle"));
const MyRefreshTest = lazy(() => import("./btui/myrefreshtest"));
const NegativeEffects = lazy(() => import("./btui/negativeeffects"));
const PositiveEffects = lazy(() => import("./btui/positiveeffects"));
const MyTest = lazy(() => import("./btui/mytest"));
const PatchNotesWindow = lazy(() => import("./btui/patchnotes"));
const PatternsWindow = lazy(() => import("./btui/patterns"));
const PlayerDashboard = lazy(() => import("./btui/dashboard"));
const QuestLog = lazy(() => import("./btui/questlog"));
const RealmHonorMenu = lazy(() => import("./btui/realmhonor/menu"));
const RealmWarContainer = lazy(() => import("./btui/realmwar/container"));
const Sequences = lazy(() => import("./btui/macros"));
const TipsWindow = lazy(() => import("./btui/tips"));
const WikiWindow = lazy(() => import("./btui/wiki"));
const HelpWindow = lazy(() => import("./btui/help"));
const TooltipOverlayWindow = lazy(() => import("./btui/tooltip-overlay"));
const UITest = lazy(() => import("./btui/uitest"));
const WindowSettingsWindow = lazy(() => import("./btui/window-settings"));
const WSTestContainer = lazy(() => import("./btui/wstest/container"));

const USE_PATTERN_MOCK_ROUTE = import.meta.env.DEV && true;
const CAN_OPEN_BTUI_WEB_PREVIEW =
  isBTUIRuntime ||
  import.meta.env.DEV ||
  window.location.search.includes("mock=1");

// Moved to LauncherProvider to avoid breaking fast refresh
const router = wrapCreateBrowserRouterV7(createBrowserRouter)([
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
    element: isBTUIRuntime ? <AuctionHouse /> : <Login />,
    errorElement: <RouterErrorBoundary />,
  },
  {
    path: "/btui/itemdatabase",
    element: isBTUIRuntime ? <ItemDatabaseWindow /> : <Login />,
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
    element: isBTUIRuntime ? <LFGContainer /> : <Login />,
    errorElement: <RouterErrorBoundary />,
  },
  {
    path: "/btui/guildfinder",
    element: isBTUIRuntime ? <GuildFinderContainer /> : <Login />,
    errorElement: <RouterErrorBoundary />,
  },
  {
    path: "/btui/timetrials",
    element: isBTUIRuntime ? <TimeTrialsContainer /> : <Login />,
    errorElement: <RouterErrorBoundary />,
  },
  {
    path: "/btui/guild",
    element: isBTUIRuntime ? <GuildContainer /> : <Login />,
    errorElement: <RouterErrorBoundary />,
  },
  {
    path: "/btui/group",
    element: isBTUIRuntime ? <GroupWindow /> : <Login />,
    errorElement: <RouterErrorBoundary />,
  },
  {
    path: "/btui/trainingdummy",
    element: isBTUIRuntime ? <TrainingDummyWindow /> : <Login />,
    errorElement: <RouterErrorBoundary />,
  },
  {
    path: "/btui/gmnpc",
    element: isBTUIRuntime ? <GmNpcWindow /> : <Login />,
    errorElement: <RouterErrorBoundary />,
  },
  {
    path: "/btui/realmwar",
    element: isBTUIRuntime ? <RealmWarContainer /> : <Login />,
    errorElement: <RouterErrorBoundary />,
  },
  {
    path: "/btui/delve",
    element: <DelveWindow />,
    errorElement: <RouterErrorBoundary />,
  },
  {
    path: "/btui/bugs",
    element: isBTUIRuntime ? <Bugs /> : <Login />,
    errorElement: <RouterErrorBoundary />,
  },
  {
    path: "/btui/chat",
    element: isBTUIRuntime ? <Chat /> : <Login />,
    errorElement: <RouterErrorBoundary />,
  },
  {
    path: "/btui/map",
    element: isBTUIRuntime ? <Map /> : <Login />,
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
    element: isBTUIRuntime ? <Sequences /> : <Navigate to="/" replace />,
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
    element: isBTUIRuntime ? <LoyaltyWindow /> : <Login />,
    errorElement: <RouterErrorBoundary />,
  },
  {
    path: "/btui/standing",
    element: isBTUIRuntime ? <StandingWindow /> : <Login />,
    errorElement: <RouterErrorBoundary />,
  },
  {
    path: "/btui/scoutreport",
    element: CAN_OPEN_BTUI_WEB_PREVIEW ? <ScoutReportWindow /> : <Login />,
    errorElement: <RouterErrorBoundary />,
  },
  {
    path: "/btui/tips",
    element: isBTUIRuntime ? <TipsWindow /> : <Login />,
    errorElement: <RouterErrorBoundary />,
  },
  {
    path: "/btui/wiki",
    element: CAN_OPEN_BTUI_WEB_PREVIEW ? <WikiWindow /> : <Login />,
    errorElement: <RouterErrorBoundary />,
  },
  {
    path: "/btui/help",
    element: CAN_OPEN_BTUI_WEB_PREVIEW ? <HelpWindow /> : <Login />,
    errorElement: <RouterErrorBoundary />,
  },
  {
    path: "/btui/floating-ui",
    element: isBTUIRuntime ? <FloatingUi /> : <Login />,
    errorElement: <RouterErrorBoundary />,
  },
  {
    path: "/btui/tooltip-overlay",
    element: isBTUIRuntime ? <TooltipOverlayWindow /> : <Login />,
    errorElement: <RouterErrorBoundary />,
  },
  {
    path: "/btui/window-settings",
    element: isBTUIRuntime ? <WindowSettingsWindow /> : <Login />,
    errorElement: <RouterErrorBoundary />,
  },
  {
    path: "/btui/floating-ui-position-editor",
    element: isBTUIRuntime ? <FloatingUiPositionEditor /> : <Login />,
    errorElement: <RouterErrorBoundary />,
  },
  {
    path: "/btui/lootchest",
    element: CAN_OPEN_BTUI_WEB_PREVIEW ? <LootChestWindow /> : <Login />,
    errorElement: <RouterErrorBoundary />,
  },
  {
    path: "/btui/buyback",
    element: CAN_OPEN_BTUI_WEB_PREVIEW ? <BuybackWindow /> : <Login />,
    errorElement: <RouterErrorBoundary />,
  },
  {
    path: "/btui/bestiary",
    element: CAN_OPEN_BTUI_WEB_PREVIEW ? <BestiaryWindow /> : <Login />,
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
    path: "/btui/charactercustomiser",
    element: isBTUIRuntime ? <CharacterCustomiser /> : <Login />,
    errorElement: <RouterErrorBoundary />,
  },
  {
    path: "/btui/character",
    element: <CharacterPage />,
    errorElement: <RouterErrorBoundary />,
  },
  {
    path: "/btui/feedback",
    element: isBTUIRuntime ? <Feedback /> : <Login />,
    errorElement: <RouterErrorBoundary />,
  },
  {
    path: "/btui/characterbags",
    element: isBTUIRuntime ? <CharacterBagsWindow /> : <Login />,
    errorElement: <RouterErrorBoundary />,
  },
  {
    path: "/btui/character/equipment",
    element: isBTUIRuntime ? (
      <CharacterBagsWindow only="equipment" />
    ) : (
      <Login />
    ),
    errorElement: <RouterErrorBoundary />,
  },
  {
    path: "/btui/character/bonuses",
    element: isBTUIRuntime ? <CharacterBagsWindow only="bonuses" /> : <Login />,
    errorElement: <RouterErrorBoundary />,
  },
  {
    path: "/btui/character/bags",
    element: isBTUIRuntime ? <CharacterBagsWindow only="bags" /> : <Login />,
    errorElement: <RouterErrorBoundary />,
  },
  {
    path: "/btui/character/titles",
    element: isBTUIRuntime ? <CharacterBagsWindow only="titles" /> : <Login />,
    errorElement: <RouterErrorBoundary />,
  },
  {
    path: "/btui/character/vault",
    element: isBTUIRuntime ? <CharacterBagsWindow only="vault" /> : <Login />,
    errorElement: <RouterErrorBoundary />,
  },
  {
    path: "/btui/inventory",
    element: isBTUIRuntime ? <InventoryWindow /> : <Login />,
    errorElement: <RouterErrorBoundary />,
  },
  {
    path: "/btui/keybindings",
    element: CAN_OPEN_BTUI_WEB_PREVIEW ? <KeybindingsWindow /> : <Login />,
    errorElement: <RouterErrorBoundary />,
  },
  {
    path: "/btui/ingamesettings",
    element: CAN_OPEN_BTUI_WEB_PREVIEW ? <InGameSettings /> : <Login />,
    errorElement: <RouterErrorBoundary />,
  },
  {
    path: "/btui/patterns",
    element: isBTUIRuntime ? <PatternsWindow /> : <Login />,
    errorElement: <RouterErrorBoundary />,
  },
  {
    path: "/btui/patchnotes",
    element: CAN_OPEN_BTUI_WEB_PREVIEW ? <PatchNotesWindow /> : <Login />,
    errorElement: <RouterErrorBoundary />,
  },
  {
    path: "/btui/commandcenter",
    element: isBTUIRuntime ? <CommandCenter /> : <Login />,
    errorElement: <RouterErrorBoundary />,
  },
  {
    path: "/btui/merchant",
    element: isBTUIRuntime ? <MerchantWindow /> : <Login />,
    errorElement: <RouterErrorBoundary />,
  },
  {
    path: "/btui/form",
    element: isBTUIRuntime ? <BTFormWindow /> : <Login />,
    errorElement: <RouterErrorBoundary />,
  },
  {
    path: "/btui/positiveeffects",
    element: CAN_OPEN_BTUI_WEB_PREVIEW ? <PositiveEffects /> : <Login />,
    errorElement: <RouterErrorBoundary />,
  },
  {
    path: "/btui/negativeeffects",
    element: CAN_OPEN_BTUI_WEB_PREVIEW ? <NegativeEffects /> : <Login />,
    errorElement: <RouterErrorBoundary />,
  },
  {
    path: "/btui/ezcompass",
    element: CAN_OPEN_BTUI_WEB_PREVIEW ? <EzCompass /> : <Login />,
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
ReactDOM.createRoot(document.getElementById("root") as HTMLElement, {
  onUncaughtError: reactErrorHandler(),
  onCaughtError: reactErrorHandler(),
  onRecoverableError: reactErrorHandler(),
}).render(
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
