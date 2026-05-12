import WebHamburgerMenuOptions from "./WebHamburgerMenuOptions";

interface Props {}
export default function WebHamburgerMenu({}: Props) {
  return (
    <div className="absolute right-[500px] top-3 z-50 max-w-[calc(100%-24px)]">
      <WebHamburgerMenuOptions asDropdown />
    </div>
  );
}
