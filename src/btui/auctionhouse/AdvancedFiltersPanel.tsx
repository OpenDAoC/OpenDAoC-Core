import { RefObject } from "react";
import DAoCCheckbox from "../components/DAoCCheckbox";
import DAoCStatSelection from "../components/DAoCStatSelection";
import { setWindowHasFocus } from "../../util";
import { SearchFilter } from "./types";

interface AdvancedFiltersPanelProps {
  searchFilter: SearchFilter;
  setSearchFilter: (filter: SearchFilter) => void;
  stat1Ref: RefObject<number | null>;
  stat1TypeRef: RefObject<number | null>;
  stat2Ref: RefObject<number | null>;
  stat2TypeRef: RefObject<number | null>;
  stat3Ref: RefObject<number | null>;
  stat3TypeRef: RefObject<number | null>;
}

export default function AdvancedFiltersPanel({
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
    <div className="flex-grow overflow-hidden h-[433px] p-4">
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
