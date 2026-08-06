process.loadEnvFile(".env.local");
const { rebuildRepositoryIndex } = await import("../lib/repository-index.js");
const includeEmbeddings = process.argv.includes("--embeddings");
console.log(JSON.stringify(await rebuildRepositoryIndex(includeEmbeddings), null, 2));
