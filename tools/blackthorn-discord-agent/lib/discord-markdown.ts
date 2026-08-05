export function normalizeDiscordMarkdown(content: string): string {
  return content.replace(/\uE200cite\uE202(https?:\/\/[^\uE201\s]+)\uE201/gu, "[source]($1)");
}

export function splitDiscordMarkdown(content: string, limit = 1900): string[] {
  const tokens = content.match(/\[[^\]\r\n]+\]\(https?:\/\/[^\s)]+\)|\s+|[^\s]+/gu) ?? [];
  const chunks: string[] = [];
  let current = "";
  for (const token of tokens) {
    if (current && current.length + token.length > limit) { chunks.push(current.trimEnd()); current = token.trimStart(); }
    else current += token;
  }
  if (current.trim()) chunks.push(current.trim());
  return chunks.length ? chunks : ["I completed the request but received an empty response."];
}
