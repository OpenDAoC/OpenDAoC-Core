


interface Props {
    children: any;
    onClick: () => void;
    className?: string;
    disabled?: boolean;
}

export const daocButtonClasses = "charCreationButton font-bold";
export default function DAoCButton({ children, onClick, className, disabled}: Props) {



    return (
        <button onClick={() => { onClick()}} disabled={disabled} className={`px-4 py-2 ${daocButtonClasses} ${className}`}>{children}</button>
    )

}
