

interface Props {
    children: React.ReactNode;
}
export default function BTUIProvider({ children }: Props) {
  return (
    <div className="text-white"> 
        <div className=" ">
        { children }
        </div>
    </div>
  );
}