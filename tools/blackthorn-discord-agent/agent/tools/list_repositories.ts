import { defineTool } from "eve/tools";
import { z } from "zod";
import { listRepositories } from "../../lib/local-repository.js";

export default defineTool({
  description: "List the configured Blackthorn code repositories and the exact checked-out commits used for code citations.",
  inputSchema: z.object({}),
  async execute() {
    return { repositories: (await listRepositories()).map(({ name, githubUrl, commit }) => ({ name, githubUrl, commit })) };
  },
});
