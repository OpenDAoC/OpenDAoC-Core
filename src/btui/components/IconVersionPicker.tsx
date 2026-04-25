import DAoCButton from "./DAoCButton";

interface Props {
  onSelect: (version: "old" | "new") => void;
}

export default function IconVersionPicker({ onSelect }: Props) {
  return (
    <div className="fixed inset-0 z-[99999] bg-black/80 flex flex-col justify-center items-center">
      <div
        className="fixed alignMiddle2 rounded-md p-6 bg-neutral-800 z-[100000]"
        style={{ minWidth: "320px" }}
        onClick={(e) => e.stopPropagation()}
      >
        <div className="ysabeauBold text-2xl mb-4">Choose Icon Style</div>
        <div className="mb-6 text-neutral-300 text-sm">
          Would you like to use classic or new icons for spells and abilities?
          This can be changed later in the launcher settings.
        </div>
        <div className="flex gap-3 justify-between">
          <DAoCButton onClick={() => onSelect("old")} className="flex-1">
            Classic
          </DAoCButton>
          <DAoCButton onClick={() => onSelect("new")} className="flex-1">
            New
          </DAoCButton>
        </div>
      </div>
    </div>
  );
}
