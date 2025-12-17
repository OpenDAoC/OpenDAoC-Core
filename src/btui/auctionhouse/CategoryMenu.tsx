import { Menu } from "./types";

interface CategoryMenuProps {
  menus: Menu[];
  toggledType: string;
  setToggledType: (type: string) => void;
  setToggledMenu: (menu: string) => void;
  setSelectedMenu: (menu: Menu | undefined) => void;
}

export default function CategoryMenu({
  menus,
  toggledType,
  setToggledType,
  setToggledMenu,
  setSelectedMenu,
}: CategoryMenuProps) {
  return (
    <div className="h-[360px] overflow-y-auto overflow-x-hidden mb-4">
      {menus.map((menu, key) => (
        <div key={key}>
          <button
            onClick={() => {
              if (toggledType.startsWith(menu.value)) {
                setSelectedMenu(undefined);
                setToggledType("");
                return;
              }
              setSelectedMenu(menu);
              setToggledMenu(menu.value);
              setToggledType(menu.value + ".");
            }}
            className={`toggleButton ${
              toggledType.includes(`${menu.value}.`) ? "current" : ""
            } text-lg w-[170px] h-[36px] mb-1 rounded-md w-full text-left py-2 px-2`}
          >
            <div className="text">{menu.name}</div>
          </button>
          {toggledType.includes(`${menu.value}.`) && (
            <div
              className={`pl-2 ${
                (menu.children?.length || 0) > 0 ? "mb-2" : ""
              }`}
            >
              {menu.children?.map((child, key3) => (
                <div key={key3}>
                  <button
                    onClick={() => {
                      if (
                        toggledType.startsWith(`${menu.value}.${child.value}`)
                      ) {
                        setSelectedMenu(menu);
                        setToggledType(menu.value + ".");
                        return;
                      }
                      setSelectedMenu(child);
                      setToggledMenu(`${menu.value}.${child.value}`);
                      setToggledType(`${menu.value}.${child.value}`);
                    }}
                    className={`toggleButton ${
                      toggledType.includes(`.${child.value}`) ? "current" : ""
                    } mb-1 w-[165px] h-[34px] text-left py-1 px-2`}
                  >
                    <div className="text">{child.name}</div>
                  </button>
                  {toggledType.includes("." + child.value) && (
                    <div className="pl-2">
                      {child.children?.map((child2, key2) => (
                        <div key={key2}>
                          <button
                            onClick={() => {
                              setSelectedMenu(child2);
                              setToggledMenu(
                                `${menu.value}.${child.value}.${child2.value}`,
                              );
                              setToggledType(
                                `${menu.value}.${child.value}.${child2.value}`,
                              );
                            }}
                            className={`toggleButton ${
                              toggledType.includes(`.${child2.value}`)
                                ? "current"
                                : ""
                            } mb-1 w-[165px] h-[34px] text-left py-1 px-2`}
                          >
                            <div className="text">{child2.name}</div>
                          </button>
                        </div>
                      ))}
                    </div>
                  )}
                </div>
              ))}
            </div>
          )}
        </div>
      ))}
    </div>
  );
}
