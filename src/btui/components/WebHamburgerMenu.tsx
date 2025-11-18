import { useState } from "react";
import { useNavigate } from "react-router-dom";
import WebHamburgerMenuOptions from "./WebHamburgerMenuOptions";

interface Props {

}
export default function WebHamburgerMenu({ 
}: Props) {

    const [showMenu, setShowMenu] = useState<boolean>(false);
    const navigate = useNavigate();
    return (
        <div className="absolute z-50 right-[12px] top-0 w-[20px] h-[20px]">
            <button
                onClick={() => setShowMenu(!showMenu)}
                className="bg-black hover:bg-gray-700 rounded-tr-md text-white p-2 shadow-lg transition-colors"
                aria-label="Navigation menu"
            >
                <svg
                    xmlns="http://www.w3.org/2000/svg"
                    fill="none"
                    viewBox="0 0 24 24"
                    strokeWidth={2}
                    stroke="currentColor"
                    className="w-4 h-4"
                >
                    <path
                        strokeLinecap="round"
                        strokeLinejoin="round"
                        d="M3.75 6.75h16.5M3.75 12h16.5m-16.5 5.25h16.5"
                    />
                </svg>
            </button>

            {showMenu && (
                <WebHamburgerMenuOptions/>
            )}
        </div>
    )
}