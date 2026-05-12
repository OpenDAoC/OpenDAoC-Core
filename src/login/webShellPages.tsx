import { type ComponentType, type ReactNode } from "react";
import AuctionHouse from "../btui/auctionhouse";
import Bugs from "../btui/bugs";
import CharacterCustomiser from "../btui/charactercustomiser";
import CraftContainer from "../btui/craft/container";
import Feedback from "../btui/feedback";
import InventoryWindow from "../btui/inventory";
import MerchantWindow from "../btui/merchant";
import ItemDatabaseWindow from "../btui/itemdatabase";
import MapPage from "../btui/map";
import TemplateBuilderContainer from "../btui/templatebuilder/container";
import LFGContainer from "../btui/lfg/container";
import GuildFinderContainer from "../btui/guildfinder/container";
import RealmWarContainer from "../btui/realmwar/container";
import Chat from "../btui/chat";
import BTFormWindow from "../btui/form";
import GuildContainer from "../btui/guild/container";
import Sequences, { Sequence } from "../btui/macros";
import GmNpcWindow from "../btui/gmnpc";
import LoyaltyWindow from "../btui/loyalty";
import PatternsWindow from "../btui/patterns";
import CommandCenter from "../btui/commandcenter";
import KeyBindingsWindow from "../btui/keybindings";
import KeepReforgeWindow from "../btui/keepreforge";

export interface WebShellPageDefinition {
  label: string;
  path: string;
  Component: ComponentType;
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
    label: "Sequences",
    path: "/btui/sequences",
    Component: Sequences,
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
  },
  {
    label: "Guild",
    path: "/btui/guild",
    Component: GuildContainer,
  },
  {
    label: "Realm War",
    path: "/btui/realmwar",
    Component: RealmWarContainer,
  },
  {
    label: "Chat",
    path: "/btui/chat",
    Component: Chat,
  },
  {
    label: "Command Center",
    path: "/btui/commandcenter",
    Component: CommandCenter,
  },
  {
    label: "Keybindings",
    path: "/btui/keybindings",
    Component: KeyBindingsWindow,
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
  },
  {
    label: "GM NPC",
    path: "/btui/gmnpc",
    Component: GmNpcWindow,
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

  if (!page) {
    return null;
  }

  const PageComponent = page.Component;
  return <PageComponent />;
}
