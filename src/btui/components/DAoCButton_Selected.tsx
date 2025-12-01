interface Props {
  children: any;
  onClick: () => void;
  className?: string;
}

export const daocButtonClasses =
  "daocbuttonSelected hover:border-none outline-none border-none focus:outline-none font-bold text-[#C0C0C0] hover:text-white text-lg";
export default function DAoCButton_Selected({
  children,
  onClick,
  className,
}: Props) {
  return (
    <button
      onClick={() => {
        onClick();
      }}
      className={`px-4 py-2 ${daocButtonClasses} ${className}`}
    >
      {children}
    </button>
  );
}
