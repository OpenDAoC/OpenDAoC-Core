import DAoCButton from "./DAoCButton";

interface Props {
  title: string;
  text: string;
  onConfirm: () => void;
  onCancel: () => void;
}
export default function ConfirmDialog({
  title,
  text,
  onConfirm,
  onCancel,
}: Props) {
  return (
    <div
      className="fixed inset-0 z-[99999] bg-black/80 flex flex-col justify-center items-center"
      onClick={onCancel}
    >
      <div
        className="fixed alignMiddle2 rounded-md p-6 bg-neutral-800 z-[100000]"
        onClick={(e) => e.preventDefault()}
      >
        <div className="ysabeauBold text-2xl mb-4">{title}</div>
        <div className="mb-6">{text}</div>

        <div className="flex gap-3 justify-between">
          <DAoCButton onClick={onCancel} className="flex-1">
            Cancel
          </DAoCButton>
          <DAoCButton onClick={onConfirm} className="flex-1">
            Yes
          </DAoCButton>
        </div>
      </div>
    </div>
  );
}
