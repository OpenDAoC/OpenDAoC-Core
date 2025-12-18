import BTInput from "../components/BTInput";

interface SaveFilterModalProps {
  filterName: string;
  setFilterName: (name: string) => void;
  onSave: () => void;
  onClose: () => void;
}

export default function SaveFilterModal({
  filterName,
  setFilterName,
  onSave,
  onClose,
}: SaveFilterModalProps) {
  const daocInputClasses = "daocInput focus:outline-none ";

  return (
    <div
      className="fixed inset-0 bg-black bg-opacity-70 flex items-center justify-center z-[1000]"
      onClick={onClose}
    >
      <div
        className="bg-[#1a1a1a] border-2 border-neutral-600 rounded-lg p-6 w-[400px] shadow-2xl"
        onClick={(e) => e.stopPropagation()}
      >
        <h2 className="text-xl font-bold mb-4 text-center outlineText text-yellow-500">
          Save Filter
        </h2>

        <div className="mb-4">
          <label className="block text-sm mb-2 text-neutral-300">
            Filter Name:
          </label>
          <BTInput
            className={`px-2 w-full ${daocInputClasses}`}
            value={filterName}
            onChange={(e) => setFilterName(e.target.value)}
            onKeyDown={(e) => {
              if (e.key === "Enter") {
                onSave();
              }
            }}
            placeholder="Enter filter name..."
          />
        </div>

        <div className="flex gap-2 justify-end">
          <button
            className="charCreationButton w-[120px] h-[32px] px-4 text-xs"
            onClick={onClose}
          >
            <div className="text outlineText">Cancel</div>
          </button>

          <button
            className="charCreationButton w-[120px] h-[32px] px-4 text-xs"
            onClick={onSave}
          >
            <div className="text outlineText">Save</div>
          </button>
        </div>
      </div>
    </div>
  );
}
