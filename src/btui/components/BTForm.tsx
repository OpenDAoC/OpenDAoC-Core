import { FormEvent, useEffect, useMemo, useState } from "react";
import BTInput from "./BTInput";
import DAoCButton from "./DAoCButton";

export type BTFormValue = string | number | boolean;

export type BTFormOption = {
  label: string;
  value: BTFormValue;
  disabled?: boolean;
};

export type BTFormElement =
  | {
      id?: string;
      type: "text";
      text?: string;
      value?: string;
      variant?: "title" | "body" | "muted";
    }
  | {
      id?: string;
      type: "image";
      src?: string;
      url?: string;
      alt?: string;
      width?: number;
      height?: number;
    }
  | {
      id: string;
      type: "input";
      label?: string;
      placeholder?: string;
      value?: BTFormValue;
      inputType?: "text" | "number" | "password" | "email";
      required?: boolean;
      disabled?: boolean;
      maxLength?: number;
    }
  | {
      id: string;
      type: "select";
      label?: string;
      value?: BTFormValue;
      options?: BTFormOption[];
      required?: boolean;
      disabled?: boolean;
    }
  | {
      id: string;
      type: "button";
      label?: string;
      text?: string;
      action?: string;
      disabled?: boolean;
    };

export type BTFormDefinition = {
  id?: string;
  title?: string;
  text?: string;
  elements?: BTFormElement[];
  buttons?: Array<Extract<BTFormElement, { type: "button" }>>;
};

export type BTFormSubmitPayload = {
  formId?: string;
  buttonId: string;
  action?: string;
  values: Record<string, BTFormValue>;
};

type Props = {
  form: BTFormDefinition;
  onSubmit: (payload: BTFormSubmitPayload) => void | Promise<void>;
  disabled?: boolean;
};

function getInitialValues(form: BTFormDefinition): Record<string, BTFormValue> {
  const values: Record<string, BTFormValue> = {};
  for (const element of form.elements ?? []) {
    if (element.type === "input" || element.type === "select") {
      values[element.id] =
        element.value ??
        (element.type === "select" ? (element.options?.[0]?.value ?? "") : "");
    }
  }
  return values;
}

function fieldLabel(element: Extract<BTFormElement, { id: string }>) {
  return element.label || element.id;
}

export default function BTForm({ form, onSubmit, disabled }: Props) {
  const initialValues = useMemo(() => getInitialValues(form), [form]);
  const [values, setValues] =
    useState<Record<string, BTFormValue>>(initialValues);

  useEffect(() => {
    setValues(initialValues);
  }, [initialValues]);

  const buttons = form.buttons?.length
    ? form.buttons
    : (form.elements ?? []).filter(
        (element): element is Extract<BTFormElement, { type: "button" }> =>
          element.type === "button",
      );

  const updateValue = (id: string, value: BTFormValue) => {
    setValues((current) => ({ ...current, [id]: value }));
  };

  const submitButton = async (
    button: Extract<BTFormElement, { type: "button" }>,
  ) => {
    await onSubmit({
      formId: form.id,
      buttonId: button.id,
      action: button.action,
      values,
    });
  };

  const submitDefault = (event: FormEvent) => {
    event.preventDefault();
    const defaultButton = buttons.find((button) => !button.disabled);
    if (defaultButton) {
      void submitButton(defaultButton);
    }
  };

  return (
    <form onSubmit={submitDefault} className="flex h-full flex-col text-white">
      <div className="min-h-0 flex-1 overflow-y-auto px-[22px] pb-[12px] pt-[22px]">
        {form.title && (
          <div className="daoc-yellow mb-[10px] text-lg font-bold">
            {form.title}
          </div>
        )}
        {form.text && (
          <div className="mb-[14px] whitespace-pre-wrap text-sm leading-5 text-[#d8d0b0]">
            {form.text}
          </div>
        )}

        <div className="space-y-[12px]">
          {(form.elements ?? []).map((element, index) => {
            if (element.type === "button") return null;

            if (element.type === "text") {
              const text = element.text ?? element.value ?? "";
              const textClass =
                element.variant === "title"
                  ? "daoc-yellow text-base font-bold"
                  : element.variant === "muted"
                    ? "text-xs text-[#a9a18c]"
                    : "text-sm text-[#d8d0b0]";

              return (
                <div
                  key={element.id ?? index}
                  className={`${textClass} whitespace-pre-wrap leading-5`}
                >
                  {text}
                </div>
              );
            }

            if (element.type === "image") {
              const src = element.src ?? element.url;
              if (!src) return null;
              return (
                <div key={element.id ?? index} className="flex justify-center">
                  <img
                    src={src}
                    alt={element.alt ?? ""}
                    className="max-h-[220px] max-w-full border border-[#5b5244] object-contain"
                    style={{
                      width: element.width,
                      height: element.height,
                    }}
                  />
                </div>
              );
            }

            if (element.type === "input") {
              return (
                <label key={element.id} className="block">
                  <div className="daoc-yellow mb-[4px] text-xs">
                    {fieldLabel(element)}
                  </div>
                  <BTInput
                    value={String(values[element.id] ?? "")}
                    type={element.inputType ?? "text"}
                    placeholder={element.placeholder}
                    required={element.required}
                    disabled={disabled || element.disabled}
                    maxLength={element.maxLength}
                    onChange={(event) =>
                      updateValue(
                        element.id,
                        element.inputType === "number"
                          ? Number(event.target.value)
                          : event.target.value,
                      )
                    }
                    className="h-[30px] w-full border border-[#5b5244] bg-black/60 px-[8px] text-sm text-white outline-none focus:border-[#b3a16c]"
                  />
                </label>
              );
            }

            return (
              <label key={element.id} className="block">
                <div className="daoc-yellow mb-[4px] text-xs">
                  {fieldLabel(element)}
                </div>
                <select
                  value={String(values[element.id] ?? "")}
                  required={element.required}
                  disabled={disabled || element.disabled}
                  onChange={(event) =>
                    updateValue(element.id, event.target.value)
                  }
                  className="h-[30px] w-full border border-[#5b5244] bg-black/80 px-[8px] text-sm text-white outline-none focus:border-[#b3a16c]"
                >
                  {(element.options ?? []).map((option) => (
                    <option
                      key={String(option.value)}
                      value={String(option.value)}
                      disabled={option.disabled}
                    >
                      {option.label}
                    </option>
                  ))}
                </select>
              </label>
            );
          })}
        </div>
      </div>

      {buttons.length > 0 && (
        <div className="flex h-[58px] shrink-0 items-center justify-end gap-[10px] border-t border-[#3b3328] px-[18px]">
          {buttons.map((button) => (
            <DAoCButton
              key={button.id}
              type="ingame"
              disabled={disabled || button.disabled}
              onClick={() => void submitButton(button)}
              className="min-w-[96px]"
            >
              {button.label ?? button.text ?? button.id}
            </DAoCButton>
          ))}
        </div>
      )}
    </form>
  );
}
