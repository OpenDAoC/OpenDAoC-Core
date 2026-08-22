import {
  Action,
  ActionPanel,
  Color,
  Icon,
  List,
  LocalStorage,
  Toast,
  showToast,
} from "@raycast/api";
import { useEffect, useMemo, useState } from "react";
import { COMMAND_CATEGORIES, GM_COMMANDS, type CommandRisk, type GmCommand } from "./commands";

const FAVORITES_KEY = "favorite-gm-command-ids";

const riskPresentation: Record<CommandRisk, { label: string; color: Color; icon: Icon }> = {
  safe: { label: "Safe", color: Color.Green, icon: Icon.CheckCircle },
  caution: { label: "Caution", color: Color.Orange, icon: Icon.ExclamationMark },
  destructive: { label: "Destructive", color: Color.Red, icon: Icon.Warning },
};

export default function CommandCenter() {
  const [category, setCategory] = useState("all");
  const [favoriteIds, setFavoriteIds] = useState<Set<string>>(new Set());
  const [isLoadingFavorites, setIsLoadingFavorites] = useState(true);

  useEffect(() => {
    LocalStorage.getItem<string>(FAVORITES_KEY)
      .then((stored) => setFavoriteIds(new Set(stored ? JSON.parse(stored) : [])))
      .catch(() => setFavoriteIds(new Set()))
      .finally(() => setIsLoadingFavorites(false));
  }, []);

  const visibleCommands = useMemo(
    () => (category === "all" ? GM_COMMANDS : GM_COMMANDS.filter((command) => command.category === category)),
    [category],
  );

  const favorites = visibleCommands.filter((command) => favoriteIds.has(command.id));
  const grouped = COMMAND_CATEGORIES.map((name) => ({
    name,
    commands: visibleCommands.filter((command) => command.category === name && !favoriteIds.has(command.id)),
  })).filter((group) => group.commands.length > 0);

  async function toggleFavorite(command: GmCommand) {
    const next = new Set(favoriteIds);
    if (next.has(command.id)) next.delete(command.id);
    else next.add(command.id);
    setFavoriteIds(next);
    await LocalStorage.setItem(FAVORITES_KEY, JSON.stringify([...next]));
    await showToast({
      style: Toast.Style.Success,
      title: next.has(command.id) ? "Added to favorites" : "Removed from favorites",
      message: command.title,
    });
  }

  return (
    <List
      isLoading={isLoadingFavorites}
      isShowingDetail
      searchBarPlaceholder="Search GM commands, descriptions, or syntax…"
      searchBarAccessory={
        <List.Dropdown tooltip="Filter by Category" value={category} onChange={setCategory}>
          <List.Dropdown.Item title="All Commands" value="all" icon={Icon.List} />
          {COMMAND_CATEGORIES.map((name) => (
            <List.Dropdown.Item key={name} title={name} value={name} icon={Icon.Folder} />
          ))}
        </List.Dropdown>
      }
    >
      {favorites.length > 0 && (
        <List.Section title="Favorites" subtitle={`${favorites.length}`}>
          {favorites.map((command) => (
            <CommandItem
              key={command.id}
              command={command}
              isFavorite
              onToggleFavorite={() => toggleFavorite(command)}
            />
          ))}
        </List.Section>
      )}

      {grouped.map((group) => (
        <List.Section key={group.name} title={group.name} subtitle={`${group.commands.length}`}>
          {group.commands.map((command) => (
            <CommandItem
              key={command.id}
              command={command}
              isFavorite={false}
              onToggleFavorite={() => toggleFavorite(command)}
            />
          ))}
        </List.Section>
      ))}
    </List>
  );
}

function CommandItem({
  command,
  isFavorite,
  onToggleFavorite,
}: {
  command: GmCommand;
  isFavorite: boolean;
  onToggleFavorite: () => void;
}) {
  const risk = riskPresentation[command.risk];
  const detail = [
    `# ${command.title}`,
    "```text",
    command.command,
    "```",
    command.description,
    command.notes ? `> **Operator note:** ${command.notes}` : undefined,
  ]
    .filter(Boolean)
    .join("\n\n");

  return (
    <List.Item
      title={command.title}
      subtitle={command.command}
      icon={{ source: risk.icon, tintColor: risk.color }}
      keywords={[command.category, command.description, command.command, risk.label]}
      accessories={[
        ...(isFavorite ? [{ icon: { source: Icon.Star, tintColor: Color.Yellow }, tooltip: "Favorite" }] : []),
        { tag: { value: risk.label, color: risk.color } },
      ]}
      detail={
        <List.Item.Detail
          markdown={detail}
          metadata={
            <List.Item.Detail.Metadata>
              <List.Item.Detail.Metadata.Label title="Category" text={command.category} icon={Icon.Folder} />
              <List.Item.Detail.Metadata.Label
                title="Risk"
                text={{ value: risk.label, color: risk.color }}
                icon={{ source: risk.icon, tintColor: risk.color }}
              />
              <List.Item.Detail.Metadata.Separator />
              <List.Item.Detail.Metadata.Label title="Source" text="Blackthorn GMCommands.txt" icon={Icon.Code} />
            </List.Item.Detail.Metadata>
          }
        />
      }
      actions={
        <ActionPanel>
          <ActionPanel.Section>
            <Action.CopyToClipboard title="Copy Command" content={command.command} icon={Icon.Clipboard} />
            {command.risk !== "destructive" && (
              <Action.Paste title="Paste Command" content={command.command} icon={Icon.TextCursor} />
            )}
          </ActionPanel.Section>
          <ActionPanel.Section>
            <Action
              title={isFavorite ? "Remove from Favorites" : "Add to Favorites"}
              icon={Icon.Star}
              shortcut={{ modifiers: ["cmd"], key: "f" }}
              onAction={onToggleFavorite}
            />
          </ActionPanel.Section>
        </ActionPanel>
      }
    />
  );
}
