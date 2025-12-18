import { useEffect } from "react";
import { isTauri } from "../../http/http";

interface Props {
  children: React.ReactNode;
}
export default function BTUIProvider({ children }: Props) {
  useEffect(() => {
    if (!isTauri) {
      document.body.classList.add("is-web");
    }
  }, []);
  return (
    <div className="text-white">
      <div className=" ">{children}</div>
    </div>
  );
}
