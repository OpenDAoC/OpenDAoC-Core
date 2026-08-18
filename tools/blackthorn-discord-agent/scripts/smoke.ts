process.loadEnvFile(".env.local");

const [{ fetchOnlineStats, checkPublicHealth, findSimilarBugTickets }, { lookupPlayerCharacters, queryDailyQuestLeaderboard }, { hybridRepositorySearch }, { listRepositories }, { bugApiBaseUrl, bugApiKey }] = await Promise.all([
  import("../lib/public-api.js"), import("../lib/database.js"), import("../lib/repository-index.js"), import("../lib/local-repository.js"), import("../lib/configuration.js"),
]);

const [stats, health, player, search, repositories] = await Promise.all([
  fetchOnlineStats(),
  checkPublicHealth([{ name: "game-stats", url: "https://game-prod.blackthorn-daoc.com/api/stats" }, { name: "legion", url: "https://legion.blackthorn-daoc.com" }]),
  lookupPlayerCharacters(process.env.BLACKTHORN_SMOKE_PLAYER ?? "Empty"),
  hybridRepositorySearch("NPC backup assist BAF brain", 3),
  listRepositories(),
]);
const apiKey = bugApiKey();
const similarBugs = apiKey ? await findSimilarBugTickets(bugApiBaseUrl(), apiKey, "blackthorn agent smoke sentinel") : undefined;
const questLeaderboard = await queryDailyQuestLeaderboard(3);
const deploymentTool = (await import("../agent/tools/get_deployment_status.js")).default;
const deployment = await deploymentTool.execute({}, undefined as never);

console.log(JSON.stringify({
  stats: { total: stats.total, realmSum: stats.albion + stats.midgard + stats.hibernia, accessState: stats.accessState },
  health: { healthy: health.healthy, services: health.services.map((service) => ({ name: service.name, healthy: service.healthy, status: "status" in service ? service.status : undefined })) },
  player: { found: player.found, characterCount: player.characters.length, linksValid: player.characters.every((character) => character.url.startsWith("https://legion.blackthorn-daoc.com/players/")) },
  retrieval: { indexed: search.indexed, results: search.results.map((result) => ({ repository: result.repository, hasCommitLineLink: /\/blob\/[0-9a-f]{40}\/.+#L\d+/.test(result.url) })) },
  repositories: repositories.map(({ name, commit }) => ({ name, commitPinned: /^[0-9a-f]{40}$/.test(commit) })),
  bugApi: { configured: Boolean(apiKey), readSucceeded: similarBugs !== undefined, safeMatchCount: similarBugs?.length },
  deployment: { componentCount: deployment.components.length, liveLauncherVersion: deployment.liveArtifacts.launcherVersion, hasLiveCefManifest: Boolean(deployment.liveArtifacts.cefRuntime) },
  quests: { rows: questLeaderboard.rows.length, linksValid: questLeaderboard.rows.every((row) => row.url.startsWith("https://legion.blackthorn-daoc.com/players/")), includesAllPersistenceSystems: /reward\/data/.test(questLeaderboard.methodology) },
}, null, 2));
