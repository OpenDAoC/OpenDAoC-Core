interface Props {
    children: any;
    onClick: () => void;
    className?: string;
    title?: string;
    disabled?: boolean;
    type?: "ingame" | "other";
}

export const daocButtonClasses = "charCreationButton font-bold";
export default function DAoCButtonSmall({ children, onClick, className, disabled, type = "other", title}: Props) {



    const getClasses = () => {
        if (type === "ingame") {
            return "daocbutton-normal  ";
        }
        return "px-[5px] py-[5px] charCreationButton font-bold text-xs";
    }
    return (
        <button onClick={() => { onClick()}} disabled={disabled} title={title} className={`  ${getClasses()} ${className}`}>{children}</button>
    )

}
