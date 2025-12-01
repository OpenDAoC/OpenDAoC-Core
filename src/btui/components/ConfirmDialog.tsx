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
      className="fixed inset-0 z-50 bg-black border border-black bg-opacity-50 flex flex-col justify-center items-center"
      onClick={onCancel}
    >
      <div
        className="fixed alignMiddle2 rounded-md p-4 bg-neutral-800"
        onClick={(e) => e.preventDefault()}
      >
        <div className="ysabeauBold text-2xl">{title}</div>
        <div>{text}</div>

        <div
          className="mt-4 hover:text-yellow-500  cursor-pointer"
          onClick={onConfirm}
        >
          Yes
        </div>
        <div className="hover:text-red-500 cursor-pointer" onClick={onCancel}>
          Cancel
        </div>
      </div>
    </div>
  );
}
