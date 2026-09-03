import { ServerStats } from "../../hooks/useServerStatus";

interface ServerStatusBadgeProps {
  serverStats: ServerStats;
}

export function ServerStatusBadge({ serverStats }: ServerStatusBadgeProps) {
  const isOffline = serverStats.status === "Offline";
  const isStaffOnly = serverStats.accessState === "staff_only";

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
          isOffline
            ? "text-red-500"
            : isStaffOnly
              ? "text-orange-500"
              : "text-green-500"
        }
      >
        Server Status:{" "}
        {isOffline ? "Offline" : isStaffOnly ? "Staff Only" : "Online"}
      </span>
    </div>
  );
}
