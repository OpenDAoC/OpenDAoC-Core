import { BTTooltip } from "../design-system";

interface Props {
  children: any;
  onClick: () => void;
  className?: string;
  title?: string;
  disabled?: boolean;
  type?: "ingame" | "other";
}

export const daocButtonClasses = "charCreationButton font-bold";
export default function DAoCButtonSmall({
  children,
  onClick,
  className,
  disabled,
  type = "other",
  title,
}: Props) {
  const getClasses = () => {
    if (type === "ingame") {
      return "daocbutton-normal  ";
    }
    return "charCreationButton ";
  };
  return (
    <BTTooltip tooltip={title}>
      <span className="inline-flex">
        <button
          onClick={() => {
            onClick();
          }}
          disabled={disabled}
          className={`  ${getClasses()} ${className}`}
        >
          {children}
        </button>
      </span>
    </BTTooltip>
  );
}
