import { Action, ActionPanel, Color, Icon, List } from "@raycast/api";
import { useCachedPromise } from "@raycast/utils";
import { fetchPublishedTags, type PublishedTag, type RepositoryTags } from "./github";

export default function Tags() {
  const { data, error, isLoading, revalidate } = useCachedPromise(fetchPublishedTags, [], {
    keepPreviousData: true,
  });

  return (
    <List
      isLoading={isLoading}
      searchBarPlaceholder="Search tags, commits, or repositories…"
      navigationTitle="Latest Published Tags"
    >
      {error ? (
        <List.EmptyView
          icon={{ source: Icon.Warning, tintColor: Color.Red }}
          title="Couldn’t Load Git Tags"
          description={error.message}
          actions={
            <ActionPanel>
              <Action title="Try Again" icon={Icon.ArrowClockwise} onAction={revalidate} />
              <Action.OpenInBrowser title="Open GitHub CLI Setup" url="https://cli.github.com/" />
            </ActionPanel>
          }
        />
      ) : (
        data?.map((repository) => <RepositorySection key={repository.key} repository={repository} revalidate={revalidate} />)
      )}
    </List>
  );
}

function RepositorySection({ repository, revalidate }: { repository: RepositoryTags; revalidate: () => void }) {
  return (
    <List.Section title={repository.displayName} subtitle={`${repository.tags.length} latest tags`}>
      {repository.tags.map((tag, index) => (
        <TagItem
          key={`${repository.key}-${tag.name}`}
          repository={repository}
          tag={tag}
          previousTag={repository.tags[index + 1]}
          isLatest={index === 0}
          revalidate={revalidate}
        />
      ))}
    </List.Section>
  );
}

function TagItem({
  repository,
  tag,
  previousTag,
  isLatest,
  revalidate,
}: {
  repository: RepositoryTags;
  tag: PublishedTag;
  previousTag?: PublishedTag;
  isLatest: boolean;
  revalidate: () => void;
}) {
  const tagUrl = `${repository.url}/tree/${encodeURIComponent(tag.name)}`;
  const compareUrl = previousTag
    ? `${repository.url}/compare/${encodeURIComponent(previousTag.name)}...${encodeURIComponent(tag.name)}`
    : undefined;

  return (
    <List.Item
      title={tag.name}
      subtitle={tag.message}
      icon={{ source: Icon.Tag, tintColor: isLatest ? Color.Green : Color.SecondaryText }}
      keywords={[repository.displayName, repository.name, tag.sha, tag.message]}
      accessories={[
        ...(isLatest ? [{ tag: { value: "Latest", color: Color.Green } }] : []),
        { date: new Date(tag.publishedAt), tooltip: formatDate(tag.publishedAt) },
        { text: tag.sha.slice(0, 7), tooltip: tag.sha },
      ]}
      actions={
        <ActionPanel>
          <ActionPanel.Section>
            <Action.OpenInBrowser title="Open Tag on GitHub" url={tagUrl} icon={Icon.Globe} />
            <Action.OpenInBrowser title="Open Commit" url={tag.commitUrl} icon={Icon.Code} />
            {compareUrl && <Action.OpenInBrowser title={`Compare with ${previousTag?.name}`} url={compareUrl} icon={Icon.Diff} />}
          </ActionPanel.Section>
          <ActionPanel.Section>
            <Action.CopyToClipboard title="Copy Tag" content={tag.name} icon={Icon.Clipboard} />
            <Action.CopyToClipboard title="Copy Commit SHA" content={tag.sha} icon={Icon.Hashtag} />
            <Action.CopyToClipboard
              title="Copy Repository and Tag"
              content={`${repository.displayName}@${tag.name}`}
              icon={Icon.Document}
            />
          </ActionPanel.Section>
          <ActionPanel.Section>
            <Action title="Refresh Tags" icon={Icon.ArrowClockwise} shortcut={{ modifiers: ["cmd"], key: "r" }} onAction={revalidate} />
            <Action.OpenInBrowser title={`Open ${repository.displayName}`} url={repository.url} icon={Icon.Globe} />
          </ActionPanel.Section>
        </ActionPanel>
      }
    />
  );
}

function formatDate(value: string) {
  return new Intl.DateTimeFormat(undefined, {
    dateStyle: "medium",
    timeStyle: "short",
  }).format(new Date(value));
}
