/**
 * Formats a Unix timestamp into a relative time string (e.g., "4 days 3h ago", "3h 31m ago", "21m ago", "21s ago")
 * @param timestamp Unix timestamp in seconds (can be number or string)
 * @returns Formatted relative time string
 */
export function formatTimeAgo(timestamp: number | string): string {
  // Convert string timestamp to number if needed
  const timestampNum =
    typeof timestamp === "string" ? parseInt(timestamp) : timestamp;
  const now = Math.floor(Date.now() / 1000); // Current time in seconds
  const diff = now - timestampNum; // Difference in seconds

  if (diff < 60) {
    // Less than a minute
    return `${diff}s ago`;
  } else if (diff < 3600) {
    // Less than an hour
    const minutes = Math.floor(diff / 60);
    const seconds = diff % 60;
    return seconds > 0 ? `${minutes}m ${seconds}s ago` : `${minutes}m ago`;
  } else if (diff < 86400) {
    // Less than a day
    const hours = Math.floor(diff / 3600);
    const minutes = Math.floor((diff % 3600) / 60);
    return minutes > 0 ? `${hours}h ${minutes}m ago` : `${hours}h ago`;
  } else {
    // Days or more
    const days = Math.floor(diff / 86400);
    const hours = Math.floor((diff % 86400) / 3600);
    return hours > 0 ? `${days} days ${hours}h ago` : `${days} days ago`;
  }
}
