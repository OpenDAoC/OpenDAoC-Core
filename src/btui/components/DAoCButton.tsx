interface Props {
  children: any;
  onClick: () => void;
  className?: string;
  disabled?: boolean;
  type?: "ingame" | "other";
}

export const daocButtonClasses = "charCreationButton font-bold";
export default function DAoCButton({
  children,
  onClick,
  className,
  disabled,
  type = "other",
}: Props) {
  const getClasses = () => {
    if (type === "ingame") {
      return `daocbutton-normal ${disabled ? "opacity-50" : ""} `;
    }
    return `px-4 py-2  charCreationButton font-bold ${disabled ? "opacity-50" : ""} `;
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
