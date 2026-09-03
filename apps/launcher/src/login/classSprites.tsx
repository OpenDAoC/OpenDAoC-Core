import { getClassSprite } from "./classSpriteData";

export function FriendClassSprite({ className }: { className?: string }) {
  const sprite = getClassSprite(className);
  if (!sprite) {
    return (
      <img
        src="/icon_game.png"
        alt="Game icon"
        className="friend-default-icon"
        draggable={false}
      />
    );
  }

  return (
    <span
      aria-label={sprite.label}
      role="img"
      className="friend-class-sprite"
      style={{
        backgroundImage: `url(${sprite.image})`,
        backgroundPosition: `${
          sprite.count === 1 ? 0 : (sprite.index / (sprite.count - 1)) * 100
        }% center`,
        backgroundSize: `${sprite.count * 100}% 100%`,
      }}
    />
  );
}
