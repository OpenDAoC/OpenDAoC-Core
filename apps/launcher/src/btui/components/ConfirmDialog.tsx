import { BTPanel, BTText, BTTextButton } from "../design-system";

interface Props {
  title: string;
  text: string;
  onConfirm: () => void;
  onCancel: () => void;
  confirmLabel?: string;
  panelClassName?: string;
}
export default function ConfirmDialog({
  title,
  text,
  onConfirm,
  onCancel,
  confirmLabel = "Yes",
  panelClassName = "w-[360px]",
}: Props) {
  return (
    <div
      className="fixed inset-0 z-[99990] flex items-center justify-center bg-black/80"
      onClick={onCancel}
    >
      <BTPanel
        variant="framed"
        className={`${panelClassName} p-0`}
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
            className="min-w-[96px] whitespace-nowrap px-3"
            variant="danger"
            onClick={onConfirm}
          >
            {confirmLabel}
          </BTTextButton>
        </div>
      </BTPanel>
    </div>
  );
}
