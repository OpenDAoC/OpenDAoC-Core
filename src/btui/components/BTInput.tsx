import React, { InputHTMLAttributes, forwardRef } from 'react';

interface BTInputProps extends InputHTMLAttributes<HTMLInputElement> {
  // All input props are inherited from InputHTMLAttributes
}

const BTInput = forwardRef<HTMLInputElement, BTInputProps>(({ onFocus, onBlur, ...props }, ref) => {
  const handleFocus = async (e: React.FocusEvent<HTMLInputElement>) => {
    // Call the original onFocus handler if provided
    if (onFocus) {
      onFocus(e);
    } 
  };

  const handleBlur = async (e: React.FocusEvent<HTMLInputElement>) => {
    // Call the original onBlur handler if provided
    if (onBlur) {
      onBlur(e);
    }
    console.log("handleBlur BTInput");
    
  
  };

  return (
    <input
      {...props}
      ref={ref}
      onFocus={handleFocus}
      onBlur={handleBlur}
    />
  );
});

export default BTInput; 