import { execFile } from "node:child_process";
import { promisify } from "node:util";

const execFileAsync = promisify(execFile);

export type RepositoryKey = "launcher" | "core";

export type RepositoryDefinition = {
  key: RepositoryKey;
  displayName: string;
  owner: string;
  name: string;
  url: string;
};

export type PublishedTag = {
  name: string;
  sha: string;
  publishedAt: string;
  message: string;
  commitUrl: string;
};

export type RepositoryTags = RepositoryDefinition & {
  tags: PublishedTag[];
};

export const REPOSITORIES: RepositoryDefinition[] = [
  {
    key: "launcher",
    displayName: "bt-launcher",
    owner: "daoc-blackthorn",
    name: "launcher",
    url: "https://github.com/daoc-blackthorn/launcher",
  },
  {
    key: "core",
    displayName: "blackthorn-core",
    owner: "daoc-blackthorn",
    name: "blackthorn",
    url: "https://github.com/daoc-blackthorn/blackthorn",
  },
];

type CommitTarget = {
  oid: string;
  committedDate: string;
  messageHeadline: string;
  url: string;
};

type RefTarget =
  | ({ __typename: "Commit" } & CommitTarget)
  | {
      __typename: "Tag";
      tagger: { date: string } | null;
      message: string | null;
      target: CommitTarget | null;
    };

type GraphResponse = {
  data?: Record<RepositoryKey, { refs: { nodes: Array<{ name: string; target: RefTarget }> } } | null>;
  errors?: Array<{ message: string }>;
};

const TAGS_QUERY = `
query LatestBlackthornTags {
  launcher: repository(owner: "daoc-blackthorn", name: "launcher") {
    refs(refPrefix: "refs/tags/", first: 20, orderBy: { field: TAG_COMMIT_DATE, direction: DESC }) {
      nodes {
        name
        target {
          __typename
          ... on Commit { oid committedDate messageHeadline url }
          ... on Tag {
            tagger { date }
            message
            target { ... on Commit { oid committedDate messageHeadline url } }
          }
        }
      }
    }
  }
  core: repository(owner: "daoc-blackthorn", name: "blackthorn") {
    refs(refPrefix: "refs/tags/", first: 20, orderBy: { field: TAG_COMMIT_DATE, direction: DESC }) {
      nodes {
        name
        target {
          __typename
          ... on Commit { oid committedDate messageHeadline url }
          ... on Tag {
            tagger { date }
            message
            target { ... on Commit { oid committedDate messageHeadline url } }
          }
        }
      }
    }
  }
}`;

export async function fetchPublishedTags(): Promise<RepositoryTags[]> {
  let stdout: string;

  try {
    const result = await execFileAsync("gh", ["api", "graphql", "--raw-field", `query=${TAGS_QUERY}`], {
      windowsHide: true,
      maxBuffer: 2 * 1024 * 1024,
      timeout: 20_000,
    });
    stdout = result.stdout;
  } catch (error) {
    const details = error instanceof Error ? error.message : String(error);
    if (/ENOENT|not recognized|cannot find/i.test(details)) {
      throw new Error("GitHub CLI is required. Install `gh`, then run `gh auth login`.");
    }
    throw new Error(`Unable to load private repository tags with GitHub CLI. ${details}`);
  }

  const response = JSON.parse(stdout) as GraphResponse;
  if (response.errors?.length) throw new Error(response.errors.map((error) => error.message).join("\n"));
  if (!response.data) throw new Error("GitHub returned no tag data.");

  return REPOSITORIES.map((repository) => {
    const graphRepository = response.data?.[repository.key];
    if (!graphRepository) throw new Error(`GitHub repository ${repository.owner}/${repository.name} was not found.`);

    const tags = graphRepository.refs.nodes.flatMap(({ name, target }): PublishedTag[] => {
      const commit = target.__typename === "Commit" ? target : target.target;
      if (!commit) return [];
      return [
        {
          name,
          sha: commit.oid,
          publishedAt: target.__typename === "Tag" ? (target.tagger?.date ?? commit.committedDate) : commit.committedDate,
          message:
            target.__typename === "Tag" ? (target.message?.split("\n", 1)[0] ?? commit.messageHeadline) : commit.messageHeadline,
          commitUrl: commit.url,
        },
      ];
    });

    return { ...repository, tags };
  });
}
