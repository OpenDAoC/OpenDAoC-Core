import { setBTStore, useBTStore } from "../hooks/useBTStore";

export const SHARED_COUNTER_KEY = "sharedExampleCounter";

interface Props {
  className?: string;
  compact?: boolean;
}

export default function SharedBTStoreCounter({
  className = "",
  compact = false,
}: Props) {
  const count = useBTStore((state) => {
    const value = state[SHARED_COUNTER_KEY];
    return typeof value === "number" ? value : 0;
  });

  const increment = () =>
    setBTStore((state) => {
      const value = state[SHARED_COUNTER_KEY];
      state[SHARED_COUNTER_KEY] = (typeof value === "number" ? value : 0) + 1;
    });

  return (
    <div
      className={`flex items-center border border-[#8c7954]/70 bg-black/75 text-[#f0ddb0] shadow-md ${
        compact ? "gap-1 px-1.5 py-1 text-xs" : "gap-2 px-3 py-2 text-sm"
      } ${className}`}
      data-testid="shared-btstore-counter"
    >
      <span className="whitespace-nowrap">Shared counter: {count}</span>
      <button
        type="button"
        className={`border border-[#a88e5d] bg-[#342b20] font-semibold text-[#f4dfa9] hover:bg-[#4a3b29] active:bg-[#241d17] ${
          compact ? "h-5 min-w-5 px-1" : "h-7 min-w-7 px-2"
        }`}
        onClick={increment}
        aria-label="Increment shared BTStore counter"
      >
        +1
      </button>
    </div>
  );
}
