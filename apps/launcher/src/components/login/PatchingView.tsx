import { LoginState } from "../../types/login";

interface PatchingViewProps {
  updateProgress: { patching: boolean; percent: number };
  patchData: { currentFile: string; total: number; current: number };
  currentFile: string;
  state: LoginState;
  setState: React.Dispatch<React.SetStateAction<LoginState>>;
}

export function PatchingView({
  updateProgress,
  patchData,
  currentFile,
  state,
  setState,
}: PatchingViewProps) {
  if (updateProgress.patching) {
    return (
      <div className="text-white">
        <div className="mb-4">Patching</div>
        <div className="ml-2 bg-neutral-900 relative w-[200px] h-6 rounded-md overflow-hidden">
          <div className="absolute inset-0 text-2xl text-white z-50">
            {updateProgress.percent === 1000
              ? "Complete"
              : updateProgress.percent + "%"}
          </div>
          <div
            className="absolute inset-0 bg-yellow-500 h-6"
            style={{ width: (updateProgress.percent / 100) * 100 + "%" }}
          ></div>
        </div>
      </div>
    );
  }

  if (state === "patching") {
    const percentage = Math.floor((patchData.current / patchData.total) * 300);
    return (
      <>
        <div className="text-lg text-white leading-none">
          Downloading game files
        </div>
        <div className="text-sm text-neutral-300">
          This may take a few minutes
        </div>
        <div className="bg-black relative rounded-md w-[300px] h-8 mt-4">
          <div
            className={"h-8 absolute top-0 left-0 bg-white rounded-md z-10"}
            style={{ width: percentage + "px" }}
          ></div>
          <div
            className={
              "h-8 absolute top-0 left-0 w-full text-center rounded-md z-20 text-white mt-2 text-xs"
            }
          >
            {currentFile}
          </div>
        </div>
        <button
          className="mt-4 text-gray-200 text-xs"
          onClick={() => setState("ready to login")}
        >
          Skip Patching
        </button>
      </>
    );
  }

  // patchingold
  return (
    <>
      <div className="text-lg text-white leading-none">
        Downloading game files
      </div>
      <div className="text-sm text-neutral-300">
        This may take a few minutes
      </div>
      <div className="bg-black relative rounded-md w-[300px] h-8 mt-4">
        <div
          className={
            "h-8 absolute top-0 left-0 w-full text-center rounded-md z-20 text-blue-500 mt-2 text-xs"
          }
        >
          {currentFile}
        </div>
      </div>
      <button
        className="mt-4 text-gray-200 text-xs"
        onClick={() => setState("ready to login")}
      >
        Skip Patching
      </button>
    </>
  );
}
