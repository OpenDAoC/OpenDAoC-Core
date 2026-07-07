import {
  lazy,
  Suspense,
  type ComponentType,
  type LazyExoticComponent,
  type ReactNode,
} from "react";

const AuctionHouse = lazy(() => import("../btui/auctionhouse"));
const Bugs = lazy(() => import("../btui/bugs"));
const CharacterCustomiser = lazy(() => import("../btui/charactercustomiser"));
const CraftContainer = lazy(() => import("../btui/craft/container"));
const Feedback = lazy(() => import("../btui/feedback"));
const InventoryWindow = lazy(() => import("../btui/inventory"));
const MerchantWindow = lazy(() => import("../btui/merchant"));
const ItemDatabaseWindow = lazy(() => import("../btui/itemdatabase"));
const MapPage = lazy(() => import("../btui/map"));
const TemplateBuilderContainer = lazy(
  () => import("../btui/templatebuilder/container"),
);
const LFGContainer = lazy(() => import("../btui/lfg/container"));
const GuildFinderContainer = lazy(
  () => import("../btui/guildfinder/container"),
);
const GroupWindow = lazy(() => import("../btui/group"));
const RealmWarContainer = lazy(() => import("../btui/realmwar/container"));
const Chat = lazy(() => import("../btui/chat"));
const BTFormWindow = lazy(() => import("../btui/form"));
const GuildContainer = lazy(() => import("../btui/guild/container"));
const GmNpcWindow = lazy(() => import("../btui/gmnpc"));
const LoyaltyWindow = lazy(() => import("../btui/loyalty"));
const PatternsWindow = lazy(() => import("../btui/patterns"));
const CommandCenter = lazy(() => import("../btui/commandcenter"));
const KeyBindingsWindow = lazy(() => import("../btui/keybindings"));
const KeepReforgeWindow = lazy(() => import("../btui/keepreforge"));

export interface WebShellPageDefinition {
  label: string;
  path: string;
  Component: ComponentType | LazyExoticComponent<ComponentType>;
  hidden?: boolean;
}

export const WEB_SHELL_PAGES: WebShellPageDefinition[] = [
  {
    label: "Craft",
    path: "/btui/craft",
    Component: CraftContainer,
  },
  {
    label: "Map",
    path: "/btui/map",
    Component: MapPage,
  },
  {
    label: "Bugs",
    path: "/btui/bugs",
    Component: Bugs,
  },
  {
    label: "Feedback",
    path: "/btui/feedback",
    Component: Feedback,
  },
  {
    label: "Item Database",
    path: "/btui/itemdatabase",
    Component: ItemDatabaseWindow,
  },
  {
    label: "Market Explorer",
    path: "/btui/auctionhouse",
    Component: AuctionHouse,
  },
  {
    label: "Template Builder",
    path: "/btui/template",
    Component: TemplateBuilderContainer,
  },
  {
    label: "Character Customiser",
    path: "/btui/charactercustomiser",
    Component: CharacterCustomiser,
  },
  {
    label: "Inventory",
    path: "/btui/inventory",
    Component: InventoryWindow,
  },
  {
    label: "Patterns",
    path: "/btui/patterns",
    Component: PatternsWindow,
  },
  {
    label: "Merchant",
    path: "/btui/merchant",
    Component: MerchantWindow,
    hidden: true, // !(import.meta.env.DEV && true)
  },
  {
    label: "LFG",
    path: "/btui/lfg",
    Component: LFGContainer,
  },
  {
    label: "Guild Finder",
    path: "/btui/guildfinder",
    Component: GuildFinderContainer,
    hidden: true, // !(import.meta.env.DEV && true)
  },
  {
    label: "Group",
    path: "/btui/group",
    Component: GroupWindow,
  },
  {
    label: "Guild",
    path: "/btui/guild",
    Component: GuildContainer,
    hidden: true, // !(import.meta.env.DEV && true)
  },
  {
    label: "Realm War",
    path: "/btui/realmwar",
    Component: RealmWarContainer,
    hidden: true, // !(import.meta.env.DEV && true)
  },
  {
    label: "Chat",
    path: "/btui/chat",
    Component: Chat,
    hidden: true, // !(import.meta.env.DEV && true)
  },
  {
    label: "Command Center",
    path: "/btui/commandcenter",
    Component: CommandCenter,
    hidden: true, // !(import.meta.env.DEV && true)
  },
  {
    label: "Keybindings",
    path: "/btui/keybindings",
    Component: KeyBindingsWindow,
    hidden: true, // !(import.meta.env.DEV && true)
  },
  {
    label: "Keep Reforge",
    path: "/btui/keepreforge",
    Component: KeepReforgeWindow,
  },
  {
    label: "Form",
    path: "/btui/form",
    Component: BTFormWindow,
    hidden: true, // !(import.meta.env.DEV && true)
  },
  {
    label: "GM NPC",
    path: "/btui/gmnpc",
    Component: GmNpcWindow,
    hidden: true, // !(import.meta.env.DEV && true)
  },
  {
    label: "Loyalty",
    path: "/btui/loyalty",
    Component: LoyaltyWindow,
  },
];

export function isWebShellPage(pathname: string): boolean {
  return WEB_SHELL_PAGES.some((page) => page.path === pathname);
}

export function renderWebShellPage(pathname: string): ReactNode | null {
  const page = WEB_SHELL_PAGES.find((entry) => entry.path === pathname);

  if (!page || page.hidden) {
    return null;
  }

  const PageComponent = page.Component;
  return (
    <Suspense fallback={null}>
      <PageComponent />
    </Suspense>
  );
}
