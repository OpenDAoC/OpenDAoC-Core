import { defineTool } from "eve/tools";
import { z } from "zod";
import { searchRepository } from "../../lib/local-repository.js";

const resultSchema = z.object({
  repository: z.string(),
  path: z.string(),
  line: z.number().int(),
  url: z.string().url(),
  matches: z.array(z.object({ line: z.number().int(), fragment: z.string() })),
});

export default defineTool({
  description: "Search all configured Blackthorn repositories for code, symbols, configuration, or documentation. Use this before answering codebase questions. Optionally constrain the search to one repository.",
  inputSchema: z.object({
    query: z.string().trim().min(2).max(160).describe("A literal symbol or text fragment to find in the local Blackthorn checkout."),
    repository: z.string().trim().min(1).max(80).optional(),
  }),
  outputSchema: z.object({ results: z.array(resultSchema), truncated: z.boolean(), repositoriesSearched: z.array(z.string()), warnings: z.array(z.string()) }),
  async execute({ query, repository }) {
    return searchRepository(query, repository);
  },
});
