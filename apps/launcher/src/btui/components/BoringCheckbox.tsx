interface Props {
  children?: React.ReactElement;
  showHalfValue?: boolean;
  onToggled: (toggled: boolean) => void;
  className?: string;
  containerClassName?: string;
  disabled?: boolean;
  defaultValue?: boolean;
}

export default function BoringCheckbox({ defaultValue, showHalfValue }: Props) {
  //const [toggled, setToggled] = useState<boolean>(defaultValue ? defaultValue : false);

  return (
    <div
      className={`w-5 h-5 shrink-0 bg-neutral-800 border border-neutral-600 rounded-sm relative `}
    >
      {defaultValue && (
        <svg
          xmlns="http://www.w3.org/2000/svg"
          fill="none"
          viewBox="0 0 24 24"
          strokeWidth={3}
          stroke="#E5D4A5"
          className="size-5 alignMiddle2"
        >
          <path
            strokeLinecap="round"
            strokeLinejoin="round"
            d="m4.5 12.75 6 6 9-13.5"
          />
        </svg>
      )}
      {!defaultValue && showHalfValue ? (
        <div className="alignMiddle2 w-1 h-1 bg-yellow-100 rounded-sm"></div>
      ) : null}
    </div>
  );
}
