import { RefObject } from "react";
import DAoCCheckbox from "../components/DAoCCheckbox";
import DAoCStatSelection from "../components/DAoCStatSelection";
import { setWindowHasFocus } from "../../util";
import { SearchFilter } from "./types";

interface AdvancedFiltersPanelProps {
  visible: boolean;
  searchFilter: SearchFilter;
  setSearchFilter: (filter: SearchFilter) => void;
  stat1Ref: RefObject<HTMLInputElement | null>;
  stat1TypeRef: RefObject<{
    value: number;
    text: string;
  } | null>;
  stat2Ref: RefObject<HTMLInputElement | null>;
  stat2TypeRef: RefObject<{
    value: number;
    text: string;
  } | null>;
  stat3Ref: RefObject<HTMLInputElement | null>;
  stat3TypeRef: RefObject<{
    value: number;
    text: string;
  } | null>;
}

export default function AdvancedFiltersPanel({
  visible,
  searchFilter,
  setSearchFilter,
  stat1Ref,
  stat1TypeRef,
  stat2Ref,
  stat2TypeRef,
  stat3Ref,
  stat3TypeRef,
}: AdvancedFiltersPanelProps) {
  return (
    <div
      className={`flex-grow overflow-hidden p-4 ${visible ? "block" : "hidden"}`}
    >
      <div className="flex justify-start items-center gap-px">
        <div className="font-bold mr-2 w-24 text-left">Min Quality</div>
        <input
          onFocus={() => setWindowHasFocus(true)}
          onBlur={() => setWindowHasFocus(false)}
          type="number"
          min={0}
          value={searchFilter.minQuality}
          onChange={(e) =>
            setSearchFilter({
              ...searchFilter,
              minQuality: e.target.valueAsNumber,
            })
          }
          className={`daocInputSmaller px-2`}
        />
      </div>
      <DAoCCheckbox
        defaultValue={searchFilter.useableOnly}
        onToggled={() => {
          setSearchFilter({
            ...searchFilter,
            useableOnly: !searchFilter.useableOnly,
          });
        }}
      >
        <div>Only Show Useable Items</div>
      </DAoCCheckbox>

      <div className="font-bold mr-2 mt-4 w-24 text-left">Stats</div>
      <DAoCStatSelection ref={stat1Ref} refType={stat1TypeRef} />
      <DAoCStatSelection ref={stat2Ref} refType={stat2TypeRef} />
      <DAoCStatSelection ref={stat3Ref} refType={stat3TypeRef} />
    </div>
  );
}
