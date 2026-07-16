import { useEffect, useMemo, useRef, useState } from "react";
import propertyData from "./../../data/property_data.json";
import { getPropertiesForRealm } from "../../util";
import { usePlayerRealm } from "./PlayerInfoProvider";
import BTInput from "./BTInput";
const getAvailableProperties = (realm: number) =>
  getPropertiesForRealm(realm)
    .filter((a) => {
      if (a.name >= 98 && a.name <= 114) return false; //catacombs
      return a.name <= 115;
    })
    .sort((a, b) => a.value.localeCompare(b.value));
export const getPropertyName = (property: number) => {
  return propertyData.find((a) => property == a.name)?.value || "Unknown";
};
interface Props {
  ref: React.MutableRefObject<HTMLInputElement | null>;
  refType: React.MutableRefObject<{
    value: number;
    text: string;
  } | null>;
}

export default function DAoCStatSelection({ ref, refType }: Props) {
  const [showSelectStat, setShowSelectStat] = useState<boolean>(false);
  const dropdownRef = useRef<HTMLDivElement>(null);

  const [filter, setFilter] = useState<string>("");
  const playerRealm = usePlayerRealm();
  const filteredStats = useMemo(
    () =>
      getAvailableProperties(playerRealm).filter((a) =>
        a.value.toLowerCase().includes(filter.toLowerCase()),
      ),
    [playerRealm, filter],
  );

  useEffect(() => {
    const handleClickOutside = (e: MouseEvent) => {
      if (
        dropdownRef.current &&
        !dropdownRef.current.contains(e.target as Node)
      ) {
        setShowSelectStat(false);
      }
    };
    if (showSelectStat) {
      document.addEventListener("mousedown", handleClickOutside);
    }
    return () => document.removeEventListener("mousedown", handleClickOutside);
  }, [showSelectStat]);

  return (
    <div className="bg-neutral-50a0 rounded-md flex justify-start items-center gap-4 text-left">
      <div className="w-48 overflow-none relative" ref={dropdownRef}>
        <div
          className="bg-neutral-800 py-2 px-2 rounded-md"
          onClick={() => setShowSelectStat((A) => !A)}
        >
          {refType?.current?.value
            ? `${getPropertyName(refType.current.value)} is at least`
            : "Undefined"}
        </div>

        {showSelectStat && (
          <div className="z-10 w-64 absolute top-[34px] left-0 bg-neutral-800 border border-neutral-700 rounded-md flex flex-col">
            <div className="p-1.5 border-b border-neutral-700">
              <BTInput
                className="text-white bg-neutral-700 w-full px-2"
                placeholder="Filter stats…"
                value={filter}
                onChange={(e) => setFilter(e.target.value)}
              />
            </div>
            <div className="overflow-y-auto max-h-[180px] p-1">
              <div
                className="hover:bg-neutral-700 px-2 py-0.5 rounded cursor-pointer text-sm text-neutral-400 italic"
                onClick={() => {
                  if (refType.current) {
                    refType.current.text = "";
                    refType.current.value = 0 as any;
                  }
                  if (ref.current) ref.current.value = "";
                  setShowSelectStat(false);
                }}
              >
                Undefined
              </div>
              {filteredStats.map((b) => (
                <div
                  key={b.name}
                  className="hover:bg-neutral-700 px-2 py-0.5 rounded cursor-pointer text-sm"
                  onClick={() => {
                    refType.current!.text = b.value;
                    refType.current!.value = b.name;
                    if (ref.current && !Number(ref.current.value)) {
                      ref.current.value = "1";
                    }
                    setShowSelectStat(false);
                  }}
                >
                  {b.value}
                </div>
              ))}
            </div>
          </div>
        )}
      </div>
      <div>
        <BTInput
          type="number"
          ref={ref}
          min={0}
          max={999}
          onChange={(_) => {}}
          className={`daocInputSmaller`}
        />
      </div>
    </div>
  );
}
