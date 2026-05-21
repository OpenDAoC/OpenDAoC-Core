import { useEffect, useState } from "react";

interface Props {
  children: React.ReactElement;
  onToggled: (toggled: boolean) => void;
  className?: string;
  containerClassName?: string;
  disabled?: boolean;
  defaultValue?: boolean;
  checked?: boolean;
}

export default function DAoCCheckbox({
  defaultValue,
  checked,
  onToggled,
  className,
  containerClassName,
  children,
}: Props) {
  const [toggled, setToggled] = useState<boolean>(
    typeof checked === "boolean"
      ? checked
      : defaultValue
        ? defaultValue
        : false,
  );

  useEffect(() => {
    if (typeof checked === "boolean") {
      setToggled(checked);
    }
  }, [checked]);

  return (
    <button
      className={`flex justify-start items-center ${containerClassName}`}
      onClick={() => {
        const newValue = !toggled;
        setToggled(newValue);
        onToggled(newValue);
      }}
    >
      <div className={`${toggled ? "toggled" : ""} daocCheckbox ${className}`}>
        {" "}
      </div>
      <div className="ml-1">{children}</div>
    </button>
  );
}
