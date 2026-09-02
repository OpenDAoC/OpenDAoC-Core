import BTInput from "../components/BTInput";
import { BTTextButton } from "../design-system";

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
  return (
    <div
      className="fixed inset-0 bg-black bg-opacity-70 flex items-center justify-center z-[1000]"
      onClick={onClose}
    >
      <div
        className="bt-border bg-[#1a1a1a] p-6 w-[400px] shadow-2xl"
        onClick={(e) => e.stopPropagation()}
      >
        <h2 className="text-xl ysabeauBold mb-4 text-center outlineText text-yellow-500">
          Save Filter
        </h2>

        <div className="mb-4">
          <label className="block text-sm mb-2 text-neutral-300">
            Filter Name:
          </label>
          <BTInput
            className="bt-field w-full"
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
          <BTTextButton className="w-[120px]" onClick={onClose}>
            Cancel
          </BTTextButton>

          <BTTextButton className="w-[120px]" onClick={onSave}>
            Save
          </BTTextButton>
        </div>
      </div>
    </div>
  );
}
