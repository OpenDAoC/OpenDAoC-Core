import { defineTool } from "eve/tools";
import { z } from "zod";
import { readRepositoryFile } from "../../lib/local-repository.js";

export default defineTool({
  description: "Read a bounded line range from a text file in the Blackthorn repository after finding it with search_codebase.",
  inputSchema: z.object({
    repository: z.string().trim().min(1).max(80).optional(),
    path: z.string().trim().min(1).max(500),
    startLine: z.number().int().min(1).default(1),
    endLine: z.number().int().min(1).default(200),
  }),
  async execute({ repository, path, startLine, endLine }) {
    if (endLine < startLine || endLine - startLine > 299) {
      throw new Error("Read at most 300 consecutive lines.");
    }
    return readRepositoryFile(path, startLine, endLine, repository);
  },
});
