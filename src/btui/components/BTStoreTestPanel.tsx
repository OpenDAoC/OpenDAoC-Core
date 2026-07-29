import BTInput from "./BTInput";
import { setBTStoreState, useBTStore } from "../hooks/useBTStore";

interface BTStoreTestPanelProps {
  windowName: string;
  className?: string;
}

const TEST_NAME_KEY = "temporaryStoreTestName";
const TEST_COUNT_KEY = "temporaryStoreTestCount";

export default function BTStoreTestPanel({
  windowName,
  className = "",
}: BTStoreTestPanelProps) {
  const sharedNameValue = useBTStore((state) => state[TEST_NAME_KEY]);
  const sharedCountValue = useBTStore((state) => state[TEST_COUNT_KEY]);
  const sharedName = typeof sharedNameValue === "string" ? sharedNameValue : "";
  const sharedCount =
    typeof sharedCountValue === "number" ? sharedCountValue : 0;

  return (
    <div
      data-testid={`bt-store-test-${windowName.toLowerCase()}`}
      className={`absolute z-[100000] w-[300px] border border-neutral-500 bg-neutral-950/95 p-2 text-left text-xs text-neutral-200 shadow-[0_4px_14px_rgba(0,0,0,0.85)] ${className}`}
      onClick={(event) => event.stopPropagation()}
      onMouseDown={(event) => event.stopPropagation()}
    >
      <div className="mb-1 flex items-center justify-between">
        <span className="font-semibold text-neutral-100">
          Shared store test — {windowName}
        </span>
        <span className="text-green-400">updates: {sharedCount}</span>
      </div>
      <div className="flex gap-1">
        <BTInput
          aria-label="Shared BTUI test name"
          value={sharedName}
          placeholder="Type in Craft or Map..."
          className="h-[26px] min-w-0 flex-1 border border-neutral-600 bg-black px-2 text-xs text-white outline-none focus:border-neutral-300"
          onChange={(event) =>
            setBTStoreState({ [TEST_NAME_KEY]: event.target.value })
          }
        />
        <button
          type="button"
          className="h-[26px] border border-neutral-600 bg-neutral-800 px-2 text-xs text-neutral-100 hover:border-neutral-400 hover:bg-neutral-700"
          onClick={() =>
            setBTStoreState((state) => ({
              [TEST_COUNT_KEY]:
                (typeof state[TEST_COUNT_KEY] === "number"
                  ? state[TEST_COUNT_KEY]
                  : 0) + 1,
            }))
          }
        >
          Update
        </button>
      </div>
    </div>
  );
}
