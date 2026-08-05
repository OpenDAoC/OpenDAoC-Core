import { BTPanel, BTText, BTTextButton } from "../design-system";

interface Props {
  onSelect: (version: "old" | "new") => void;
}

export default function IconVersionPicker({ onSelect }: Props) {
  return (
    <div className="fixed inset-0 z-[99999] flex items-center justify-center bg-black/80">
      <BTPanel variant="framed" className="w-[360px] p-0">
        <div className="border-b border-neutral-800 bg-black px-4 py-3">
          <BTText as="div" bold size="text-base" tone="gold">
            Choose Icon Style
          </BTText>
        </div>
        <div className="px-4 py-4">
          <BTText as="div" size="text-sm">
            Would you like to use classic or new icons for spells and abilities?
            This can be changed later in the launcher settings.
          </BTText>
        </div>
        <div className="flex justify-end gap-2 border-t border-neutral-800 px-4 py-3">
          <BTTextButton className="w-[96px]" onClick={() => onSelect("old")}>
            Classic
          </BTTextButton>
          <BTTextButton className="w-[96px]" onClick={() => onSelect("new")}>
            New
          </BTTextButton>
        </div>
      </BTPanel>
    </div>
  );
}
