import { useState } from "react";



interface Props {
    children: React.ReactElement;
    onToggled: (toggled: boolean) => void;
    className?: string;
    disabled?: boolean;
}

export default function DAoCCheckbox({ onToggled, className, children }: Props) {


    const [toggled, setToggled] = useState<boolean>(false);

    return (
        <button className='flex justify-start items-center' onClick={() => { const newValue = !toggled; setToggled(newValue); onToggled(newValue) }} >
            <div className={`${toggled ? 'toggled' : ''} daocCheckbox ${className}`}> </div>
            <div className='ml-1'>{children}</div>
        </button>
    )

}
