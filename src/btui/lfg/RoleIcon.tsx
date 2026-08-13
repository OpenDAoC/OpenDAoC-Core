import { eLFGClassRole } from "./LFGForm";
import roleIcons from "../../assets/role_icons.jpg";
import { BTTooltip } from "../design-system";

interface RoleIconProps {
  role: keyof typeof eLFGClassRole;
  className?: string;
  size?: number;
}

export const RoleIcon = ({
  role,
  className = "",
  size = 20,
}: RoleIconProps) => {
  // 3x3 grid
  // Row 1: Heals, Tank, Melee
  // Row 2: Caster, Speed, Bomb
  // Row 3: AoE, Stealth, Any

  const getPosition = (role: keyof typeof eLFGClassRole) => {
    switch (role) {
      case "Heals":
        return { x: 0, y: 0 };
      case "Tank":
        return { x: 1, y: 0 };
      case "Melee":
        return { x: 2, y: 0 };
      case "Caster":
        return { x: 0, y: 1 };
      case "Speed":
        return { x: 1, y: 1 };
      case "Bomb":
        return { x: 2, y: 1 };
      case "AoE":
        return { x: 0, y: 2 };
      case "Stealth":
        return { x: 1, y: 2 };
      case "Any":
        return { x: 2, y: 2 };
      default:
        return { x: 2, y: 2 }; // Default to Any
    }
  };

  const { x, y } = getPosition(role);

  // Assuming the sprite sheet is square and 3x3
  // We scale the background size to be 300% of the container size
  // And position it based on the grid index

  return (
    <BTTooltip tooltip={role}>
      <div
        className={`inline-block rounded-sm ${className}`}
        style={{
          width: size,
          height: size,
          backgroundImage: `url(${roleIcons})`,
          backgroundSize: "300% 300%",
          backgroundPosition: `${x * 50}% ${y * 50}%`,
          imageRendering: "pixelated", // Optional, for retro feel if desired
        }}
      />
    </BTTooltip>
  );
};
