import { BTPanel, BTText, BTTextButton } from "../design-system";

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
      className="fixed inset-0 z-[99990] flex items-center justify-center bg-black/80"
      onClick={onCancel}
    >
      <BTPanel
        variant="framed"
        className="w-[360px] p-0"
        onClick={(e) => e.stopPropagation()}
      >
        <div className="border-b border-neutral-800 bg-black px-4 py-3">
          <BTText as="div" bold size="text-base" tone="gold">
            {title}
          </BTText>
        </div>
        <div className="px-4 py-4">
          <BTText as="div" size="text-sm">
            {text}
          </BTText>
        </div>
        <div className="flex justify-end gap-2 border-t border-neutral-800 px-4 py-3">
          <BTTextButton className="w-[96px]" onClick={onCancel}>
            Cancel
          </BTTextButton>
          <BTTextButton
            className="w-[96px]"
            variant="danger"
            onClick={onConfirm}
          >
            Yes
          </BTTextButton>
        </div>
      </BTPanel>
    </div>
  );
}
