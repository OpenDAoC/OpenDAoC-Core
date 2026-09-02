import { useMemo, useState } from "react";
import { Delaunay } from "d3-delaunay";

interface AreaData {
  name: string;
  x: number;
  y: number;
  z: number;
  zoneId: number;
}

interface AreaRegionsProps {
  areas: AreaData[];
  currentZoneId: number;
  mapWidth?: number;
  mapHeight?: number;
  showLabels?: boolean;
  onAreaClick?: (area: AreaData) => void;
}

const AreaRegions: React.FC<AreaRegionsProps> = ({
  areas,
  currentZoneId,
  mapWidth = 588,
  mapHeight = 588,
  showLabels = false,
  onAreaClick,
}) => {
  const [hoveredArea, setHoveredArea] = useState<string | null>(null);

  // Filter areas for current zone and convert coordinates to map space
  const zoneAreas = useMemo(() => {
    return areas
      .filter((area) => area.zoneId === currentZoneId)
      .map((area) => ({
        ...area,
        mapX: (area.x / 65536) * mapWidth,
        mapY: (area.y / 65536) * mapHeight,
      }));
  }, [areas, currentZoneId, mapWidth, mapHeight]);

  // Generate Voronoi diagram
  const voronoi = useMemo(() => {
    if (zoneAreas.length < 3) return null;

    const points = zoneAreas.map(
      (area) => [area.mapX, area.mapY] as [number, number],
    );
    const delaunay = Delaunay.from(points);
    return delaunay.voronoi([0, 0, mapWidth, mapHeight]);
  }, [zoneAreas, mapWidth, mapHeight]);

  if (!voronoi || zoneAreas.length < 3) {
    return null;
  }

  return (
    <svg
      className="absolute top-0 left-0 pointer-events-none"
      width={mapWidth}
      height={mapHeight}
      style={{ zIndex: 10 }}
    >
      {/* Render Voronoi cells */}
      {zoneAreas.map((area, i) => {
        const cell = voronoi.cellPolygon(i);
        if (!cell) return null;

        const pathData = `M${cell.map((p) => p.join(",")).join("L")}Z`;
        const isHovered = hoveredArea === area.name;

        return (
          <g key={area.name}>
            {/* Fill area with transparent hover effect */}
            <path
              d={pathData}
              fill={isHovered ? "rgba(255, 255, 255, 0.1)" : "transparent"}
              stroke="rgba(100, 100, 100, 0.5)"
              strokeWidth="1"
              className="pointer-events-auto cursor-pointer transition-all"
              onMouseEnter={() => setHoveredArea(area.name)}
              onMouseLeave={() => setHoveredArea(null)}
              onClick={() => onAreaClick?.(area)}
            />

            {/* Area label */}
            {(showLabels || isHovered) && (
              <text
                x={area.mapX}
                y={area.mapY}
                textAnchor="middle"
                className="pointer-events-none select-none"
                style={{
                  fontSize: "10px",
                  fill: "white",
                  stroke: "black",
                  strokeWidth: "0.5px",
                  paintOrder: "stroke",
                  fontWeight: isHovered ? "bold" : "normal",
                }}
              >
                {area.name}
              </text>
            )}

            {/* Area center point */}
            <circle
              cx={area.mapX}
              cy={area.mapY}
              r="2"
              fill={isHovered ? "yellow" : "rgba(255, 255, 255, 0.6)"}
              className="pointer-events-none"
            />
          </g>
        );
      })}
    </svg>
  );
};

export default AreaRegions;
