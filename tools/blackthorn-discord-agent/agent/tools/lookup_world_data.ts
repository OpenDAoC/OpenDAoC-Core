import { defineTool } from "eve/tools";
import { z } from "zod";
import { queryWorldData } from "../../lib/database.js";

export default defineTool({
  description: "Look up non-personal, read-only Blackthorn world data: mobs/NPCs, item templates, zones, or areas. Searches by name or stable ID and returns a bounded result set.",
  inputSchema: z.object({
    entity: z.enum(["mob", "item", "zone", "area"]),
    search: z.string().trim().min(1).max(100),
    limit: z.number().int().min(1).max(25).default(10),
  }),
  async execute(input) {
    return { entity: input.entity, rows: await queryWorldData(input.entity, input.search, input.limit) };
  },
});
