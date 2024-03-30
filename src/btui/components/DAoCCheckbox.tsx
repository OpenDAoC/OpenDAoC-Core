import { useState } from "react";



interface Props {
    children: React.ReactElement;
    onToggled: (toggled: boolean) => void;
    className?: string;
    disabled?: boolean;
    defaultValue?: boolean;
}

export default function DAoCCheckbox({ defaultValue, onToggled, className, children }: Props) {


    const [toggled, setToggled] = useState<boolean>(defaultValue ? defaultValue : false);

    return (
        <button className='flex justify-start items-center' onClick={() => { const newValue = !toggled; setToggled(newValue); onToggled(newValue) }} >
            <div className={`${toggled ? 'toggled' : ''} daocCheckbox ${className}`}> </div>
            <div className='ml-1'>{children}</div>
        </button>
    )

}
