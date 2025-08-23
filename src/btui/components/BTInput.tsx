//import { invoke } from '@tauri-apps/api/core';
import React, { InputHTMLAttributes, forwardRef } from "react";
import { useClientStore } from "../../store/clientStore";

interface BTInputProps extends InputHTMLAttributes<HTMLInputElement> {
    // All input props are inherited from InputHTMLAttributes
}

const BTInput = forwardRef<HTMLInputElement, BTInputProps>(({ onFocus, onBlur, ...props }, ref) => {
    const setIsInInput = useClientStore((a) => a.setIsInInput);
    const handleFocus = async (e: React.FocusEvent<HTMLInputElement>) => {
        // Call the original onFocus handler if provided
        if (onFocus) {
            onFocus(e);
        }
        /*
    await invoke('dotnet_request', {
      request: JSON.stringify({ controller: 'home', action: 'inInput', data: "true" })
    })*/
        setIsInInput(true);
    };

    const handleBlur = async (e: React.FocusEvent<HTMLInputElement>) => {
        // Call the original onBlur handler if provided
        if (onBlur) {
            onBlur(e);
        }
        /*
    console.log("handleBlur BTInput");
    await invoke('dotnet_request', {
      request: JSON.stringify({ controller: 'home', action: 'inInput', data: "false" })
    })*/
        // await invoke('dotnet_request', {
        //   request: JSON.stringify({ controller: 'home', action: 'changeToGame', data: document.activeElement?.tagName })
        // })
        setIsInInput(false);
    };

    return <input {...props} ref={ref} onFocus={handleFocus} onBlur={handleBlur} />;
});

export default BTInput;
