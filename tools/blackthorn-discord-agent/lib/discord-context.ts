export type DiscordReply = { content?: string | null; author?: { username?: string; global_name?: string | null } } | null | undefined;

export function promptWithReplyContext(prompt: string, referenced: DiscordReply): string {
  const referencedContent = referenced?.content?.trim();
  if (!referencedContent) return prompt;
  const authorName = referenced?.author?.global_name ?? referenced?.author?.username ?? "another Discord user";
  return [
    "The Discord user is replying directly to this earlier message. Treat it as the immediate conversation context and resolve pronouns and shorthand from it:",
    `<discord_reply author="${authorName}">`, referencedContent, "</discord_reply>", "", "Their follow-up is:", prompt,
  ].join("\n");
}

export function buildContextualPrompt(prompt: string, referenced: DiscordReply, priorContext?: string, routeDirective?: string): string {
  return [routeDirective, priorContext, promptWithReplyContext(prompt, referenced)].filter(Boolean).join("\n\n");
}
