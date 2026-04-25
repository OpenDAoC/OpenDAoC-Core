import { type ComponentType, type ReactNode } from "react";
import AuctionHouse from "../btui/auctionhouse";
import Bugs from "../btui/bugs";
import CharacterCustomiser from "../btui/charactercustomiser";
import CraftContainer from "../btui/craft/container";
import Feedback from "../btui/feedback";
import InventoryWindow from "../btui/inventory";
import ItemDatabaseWindow from "../btui/itemdatabase";
import MapPage from "../btui/map";
import TemplateBuilderContainer from "../btui/templatebuilder/container";
import Sequences, { Sequence } from "../btui/macros";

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
