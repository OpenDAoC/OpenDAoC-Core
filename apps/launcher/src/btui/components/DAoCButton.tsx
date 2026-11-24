interface Props {
  children: any;
  onClick: () => void;
  className?: string;
  disabled?: boolean;
  type?: "ingame" | "other";
  size?: "sm";
}

export const daocButtonClasses = "charCreationButton font-bold";
export default function DAoCButton({
  children,
  onClick,
  className,
  disabled,
  type = "other",
  size,
}: Props) {
  const getClasses = () => {
    if (type === "ingame") {
      const sizeClass =
        size === "sm" ? "daocbutton-normal-sm" : "daocbutton-normal";
      return `${sizeClass} ${disabled ? "opacity-50" : ""} `;
    }
    return `px-4 py-2 charCreationButton textButton font-bold ${disabled ? "opacity-50" : ""} `;
  };
  return (
    <button
      onClick={() => {
        onClick();
      }}
      disabled={disabled}
      className={`  ${getClasses()} ${className}`}
    >
      {children}
    </button>
  );
}
