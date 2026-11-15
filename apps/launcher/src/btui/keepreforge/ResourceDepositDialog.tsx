import { useState } from "react";
import type {
  KeepReforgeOrder,
  KeepReforgeResourceSelection,
} from "../api/keepReforge";
import { FRONTIER_RESOURCES } from "../components/FrontierResources";
import { BTPanel, BTTextButton, BTTextField } from "../design-system";

interface Props {
  order: KeepReforgeOrder;
  carried: KeepReforgeResourceSelection;
  busy: boolean;
  error: string;
  onConfirm: (resources: KeepReforgeResourceSelection) => void;
  onCancel: () => void;
}

export default function ResourceDepositDialog({
  order,
  carried,
  busy,
  error,
  onConfirm,
  onCancel,
}: Props) {
  const [resources, setResources] = useState<KeepReforgeResourceSelection>({
    albion: 0,
    midgard: 0,
    hibernia: 0,
  });
  const total = resources.albion + resources.midgard + resources.hibernia;
  const limit = Math.max(0, Math.ceil(order.secondsRemaining / 900));
  const valid =
    total > 0 &&
    total <= limit &&
    Object.entries(resources).every(
      ([key, value]) =>
        Number.isSafeInteger(value) &&
        value >= 0 &&
        value <= carried[key as keyof KeepReforgeResourceSelection],
    );
  const minutes = Math.ceil(Math.min(order.secondsRemaining, total * 900) / 60);

  return (
    <div className="fixed inset-0 z-[99990] flex items-center justify-center bg-black/80">
      <BTPanel
        variant="framed"
        className="w-[400px] p-[16px]"
        role="dialog"
        aria-modal="true"
        aria-labelledby="resource-deposit-title"
      >
        <h2
          id="resource-deposit-title"
          className="ysabeauBold text-base text-neutral-100"
        >
          Add Resources
        </h2>
        <p className="mt-[6px] text-sm text-neutral-300">
          Choose supplies for {order.itemName}. Each resource cuts 15 minutes
          from the timer.
        </p>
        <p className="mt-[6px] text-sm text-neutral-400">
          At most {limit} resources are needed to finish. Veil Dust is used only
          for the initial deposit.
        </p>
        <div className="my-[12px] grid gap-[8px]">
          {FRONTIER_RESOURCES.filter((resource) => resource.capped).map(
            (resource) => {
              const key = resource.key as keyof KeepReforgeResourceSelection;
              return (
                <label
                  key={key}
                  className="flex items-center justify-between gap-[12px] text-sm"
                >
                  <span>
                    {resource.name} ({carried[key]} carried)
                  </span>
                  <BTTextField
                    aria-label={resource.name}
                    className="bt-field w-[70px] px-[6px] text-center"
                    type="number"
                    min={0}
                    max={Math.min(
                      carried[key],
                      Math.max(0, limit - total + resources[key]),
                    )}
                    step={1}
                    value={resources[key]}
                    disabled={busy}
                    onChange={(event) =>
                      setResources({
                        ...resources,
                        [key]: Number(event.target.value),
                      })
                    }
                  />
                </label>
              );
            },
          )}
        </div>
        <p className="text-sm text-neutral-200" role="status">
          Spend {total} resources to reduce the timer by up to {minutes}{" "}
          minutes.
        </p>
        {total > limit && (
          <p className="mt-[6px] text-sm text-red-300">
            Choose fewer resources to avoid wasting supplies.
          </p>
        )}
        {error && (
          <p className="mt-[6px] text-sm text-red-300" role="alert">
            {error}
          </p>
        )}
        <div className="mt-[14px] flex justify-end gap-[8px]">
          <BTTextButton disabled={busy} onClick={onCancel}>
            Cancel
          </BTTextButton>
          <BTTextButton
            disabled={busy || !valid}
            onClick={() => onConfirm(resources)}
          >
            Confirm Deposit
          </BTTextButton>
        </div>
      </BTPanel>
    </div>
  );
}
