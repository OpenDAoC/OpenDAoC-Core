import { ticketMarkdownLink } from "./ticket-links.js";

const stopWords = new Set([
  "about", "after", "again", "also", "been", "before", "being", "blackthorn", "could", "does", "from", "have", "into", "just", "more", "not", "only", "other", "should", "that", "their", "there", "these", "they", "this", "ticket", "when", "where", "which", "while", "with", "would",
]);

export type BugTicketForComparison = {
  ID: unknown;
  Title: unknown;
  Description: unknown;
  Status?: unknown;
  CreatedAt?: unknown;
  DevNotes?: unknown;
};

export type TicketRelationship = { ticketId: string; reason: string };

function tokens(value: unknown) {
  return new Set((String(value ?? "").toLowerCase().match(/[a-z0-9]{3,}/g) ?? []).filter((word) => !stopWords.has(word)));
}

function jaccard(left: Set<string>, right: Set<string>) {
  if (!left.size || !right.size) return 0;
  let overlap = 0;
  for (const word of left) if (right.has(word)) overlap += 1;
  return overlap / (left.size + right.size - overlap);
}

export function extractAgentAnalysis(devNotes: unknown, ownerId = "agent-markjacobs-root-cause") {
  const notes = typeof devNotes === "string" ? devNotes : "";
  const marker = `[agent:${ownerId}]`;
  const markerIndex = notes.toLowerCase().lastIndexOf(marker.toLowerCase());
  if (markerIndex < 0) return undefined;
  return notes.slice(markerIndex + marker.length).trim().slice(0, 3500) || undefined;
}

export function rankRelatedBugTickets(tickets: BugTicketForComparison[], targetId: string, limit = 10, rootCauseSummary?: string) {
  const target = tickets.find((ticket) => String(ticket.ID).toLowerCase() === targetId.toLowerCase());
  if (!target) throw new Error(`Ticket '${targetId}' was not found.`);
  const targetTitle = tokens(target.Title);
  const targetText = tokens(`${String(target.Title ?? "")} ${String(target.Description ?? "")}`);
  const rootCauseTokens = tokens(rootCauseSummary);

  return tickets
    .filter((ticket) => String(ticket.ID).toLowerCase() !== targetId.toLowerCase())
    .map((ticket) => {
      const titleScore = jaccard(targetTitle, tokens(ticket.Title));
      const textScore = jaccard(targetText, tokens(`${String(ticket.Title ?? "")} ${String(ticket.Description ?? "")}`));
      const symptomSimilarity = titleScore * 0.65 + textScore * 0.35;
      const priorAgentAnalysis = extractAgentAnalysis(ticket.DevNotes);
      const rootCauseSimilarity = jaccard(rootCauseTokens, tokens(priorAgentAnalysis));
      const similarity = Math.max(symptomSimilarity, rootCauseSimilarity * 0.9);
      return {
        id: String(ticket.ID),
        title: String(ticket.Title ?? ""),
        description: String(ticket.Description ?? ""),
        status: ticket.Status == null ? null : String(ticket.Status),
        createdAt: ticket.CreatedAt,
        similarity: Number(similarity.toFixed(4)),
        symptomSimilarity: Number(symptomSimilarity.toFixed(4)),
        rootCauseSimilarity: Number(rootCauseSimilarity.toFixed(4)),
        priorAgentAnalysis,
      };
    })
    .filter((ticket) => ticket.similarity > 0)
    .sort((left, right) => right.similarity - left.similarity)
    .slice(0, Math.max(1, Math.min(20, Math.floor(limit))));
}

export function formatInternalTriageNote(note: string, duplicates: TicketRelationship[], sameRootCause: TicketRelationship[]) {
  const clean = (items: TicketRelationship[]) => items.map((item) => ({ ticketId: item.ticketId.trim(), reason: item.reason.trim() })).filter((item) => item.ticketId && item.reason);
  const duplicateItems = clean(duplicates);
  const duplicateIds = new Set(duplicateItems.map((item) => item.ticketId.toLowerCase()));
  const rootCauseItems = clean(sameRootCause).filter((item) => !duplicateIds.has(item.ticketId.toLowerCase()));
  const relationshipLines = [
    ...duplicateItems.map((item) => `**Duplicate of:** ${ticketMarkdownLink(item.ticketId)} - ${item.reason}`),
    ...rootCauseItems.map((item) => `**Same root cause as:** ${ticketMarkdownLink(item.ticketId)} - ${item.reason}`),
  ];
  return relationshipLines.length ? `${note.trim()}\n\n**Related tickets**\n${relationshipLines.join("\n")}` : note.trim();
}
