export const defaultTicketEditorBaseUrl = "https://legion.blackthorn-daoc.com";

export function ticketEditorBaseUrl(): string {
  return (process.env.BLACKTHORN_TICKET_EDITOR_BASE_URL?.trim() || defaultTicketEditorBaseUrl).replace(/\/+$/, "");
}

export function ticketUrl(ticketId: string): string {
  return `${ticketEditorBaseUrl()}/bugs/${encodeURIComponent(ticketId.trim())}`;
}

export function ticketMarkdownLink(ticketId: string): string {
  const cleanId = ticketId.trim();
  return `[${cleanId}](${ticketUrl(cleanId)})`;
}

const ticketIdPattern = "(?:[a-f0-9]{32}|BT-[0-9]+)";

export function linkBareTicketIds(content: string): string {
  const withoutCodeTicks = content.replace(new RegExp("`(" + ticketIdPattern + ")`", "gi"), (_match, ticketId: string) => ticketMarkdownLink(ticketId));
  return withoutCodeTicks.replace(new RegExp(`(?<![\\w\\[/])(${ticketIdPattern})(?![\\w\\]])`, "gi"), (_match, ticketId: string) => ticketMarkdownLink(ticketId));
}
