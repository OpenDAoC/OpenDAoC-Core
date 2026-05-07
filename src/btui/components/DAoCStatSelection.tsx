import { useEffect, useState } from "react";
import propertyData from "./../../data/property_data.json";
import BTInput from "./BTInput";
const availablePropertyies: any[] = propertyData.filter((a) => {
  if (a.name >= 98 && a.name <= 114) return false; //catacombs
  if (a.name <= 115) return true;
  return false;
});
availablePropertyies.sort((a, b) => a.value.localeCompare(b.value));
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

  const [filter, setFilter] = useState<string>("");
  const [filteredStats, setFilteredStats] =
    useState<any[]>(availablePropertyies);
  useEffect(() => {
    setFilteredStats(
      availablePropertyies.filter((a) =>
        a.value.toLowerCase().includes(filter.toLowerCase()),
      ),
    );
  }, [filter]);
  return (
    <div className="bg-neutral-50a0 rounded-md flex justify-start items-center gap-4 text-left">
      <div className="w-48 overflow-none relative">
        <div
          className="bg-neutral-800 py-2 px-2 rounded-md"
          onClick={() => setShowSelectStat((A) => !A)}
        >
          {getPropertyName(refType?.current?.value || 0)} is at least
        </div>

        {showSelectStat && (
          <div className="z-10 overflow-y-scroll h-[200px] w-64 absolute top-[30px] left-0 bg-neutral-800 p-2 border border-neutral-700 rounded-md">
            <div className="w-full sticky top-0">
              <BTInput
                className="text-white bg-neutral-700"
                placeholder="Filter"
                value={filter}
                onChange={(e) => setFilter(e.target.value)}
              />
            </div>
            {filteredStats.map((b) => (
              <div
                className="hover:bg-neutral-900 w-full"
                onClick={() => {
                  refType.current!.text = b.value;
                  refType.current!.value = b.name;
                  // Default value to 1 if not already set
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
