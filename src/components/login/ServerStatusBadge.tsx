import { ServerStats } from "../../hooks/useServerStatus";

interface ServerStatusBadgeProps {
  serverStats: ServerStats;
}

export function ServerStatusBadge({ serverStats }: ServerStatusBadgeProps) {
  return (
    <div
      style={{
        position: "absolute",
        top: "70px",
        left: "50%",
        transform: "translateX(-50%)",
        zIndex: 20,
        fontWeight: "bold",
        fontSize: "1.05em",
      }}
    >
      <span
        className={
          serverStats.status === "Offline" ? "text-red-500" : "text-green-500"
        }
      >
        Server Status: {serverStats.status || "Online"}
      </span>
    </div>
  );
}
