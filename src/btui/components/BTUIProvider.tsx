import { useEffect } from "react";
import { isCefInGame, isTauri } from "../../http/http";

interface Props {
  children: React.ReactNode;
}
export default function BTUIProvider({ children }: Props) {
  useEffect(() => {
    if (isCefInGame) {
      document.body.classList.remove("is-web");
      document.body.classList.add("is-cef-ingame");
    } else if (!isTauri) {
      document.body.classList.add("is-web");
    }

    return () => {
      document.body.classList.remove("is-cef-ingame");
    };
  }, []);
  return (
    <div className="text-white">
      <div className=" ">{children}</div>
    </div>
  );
}
