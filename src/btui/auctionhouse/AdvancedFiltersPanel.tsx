import { RefObject, useEffect, useMemo, useRef, useState } from "react";
import DAoCCheckbox from "../components/DAoCCheckbox";
import DAoCStatSelection from "../components/DAoCStatSelection";
import BTInput from "../components/BTInput";
import { SearchFilter } from "./types";
import { CHARGES_DATA } from "../itemdatabase/charges";
import { PROCS_DATA } from "../itemdatabase/procs";

// Map realm numbers to data keys
const REALM_KEY_MAP: Record<number, keyof typeof PROCS_DATA> = {
  0: "None",
  1: "_FirstPlayerRealm",
  2: "Midgard",
  3: "_LastPlayerRealm",
};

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
  realm?: number;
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
  realm = 0,
}: AdvancedFiltersPanelProps) {
  const [showProcDropdown, setShowProcDropdown] = useState(false);
  const [showChargeDropdown, setShowChargeDropdown] = useState(false);
  const procDropdownRef = useRef<HTMLDivElement>(null);
  const chargeDropdownRef = useRef<HTMLDivElement>(null);

  // Close dropdowns when clicking outside
  useEffect(() => {
    const handleClickOutside = (event: MouseEvent) => {
      if (
        procDropdownRef.current &&
        !procDropdownRef.current.contains(event.target as Node)
      ) {
        setShowProcDropdown(false);
      }
      if (
        chargeDropdownRef.current &&
        !chargeDropdownRef.current.contains(event.target as Node)
      ) {
        setShowChargeDropdown(false);
      }
    };

    document.addEventListener("mousedown", handleClickOutside);
    return () => document.removeEventListener("mousedown", handleClickOutside);
  }, []);

  // Get unique proc types for the current realm
  const procTypes = useMemo(() => {
    const realmKey = REALM_KEY_MAP[realm] || "None";
    const procs = PROCS_DATA[realmKey] || [];
    const uniqueProcs = [
      ...new Set(procs.filter((p): p is string => p !== null)),
    ];
    return uniqueProcs.sort();
  }, [realm]);

  // Get unique charge types for the current realm
  const chargeTypes = useMemo(() => {
    const realmKey = REALM_KEY_MAP[realm] || "None";
    const charges = CHARGES_DATA[realmKey] || [];
    const uniqueCharges = [
      ...new Set(charges.filter((c): c is string => c !== null)),
    ];
    return uniqueCharges.sort();
  }, [realm]);

  return (
    <div
      className={`flex-grow overflow-visible p-4 ${visible ? "block" : "hidden"}`}
    >
      <div className="flex justify-start items-center gap-px">
        <div className="font-bold mr-2 w-24 text-left">Min Quality</div>
        <BTInput
          type="number"
          min={0}
          value={searchFilter.minQuality}
          onChange={(e) =>
            setSearchFilter({
              ...searchFilter,
              minQuality: isNaN(e.target.valueAsNumber)
                ? 0
                : e.target.valueAsNumber,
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
      <div className="mt-2 flex items-center justify-start gap-px">
        <div className="font-bold mr-2 w-24 text-left">Hand Use</div>
        <select
          value={
            searchFilter.handFilter ??
            (searchFilter.useableInLeftHandOnly ? 1 : 0)
          }
          onChange={(e) => {
            const handFilter = Number(e.target.value);
            setSearchFilter({
              ...searchFilter,
              handFilter,
              useableInLeftHandOnly: handFilter === 1,
            });
          }}
          className="w-[180px] bg-neutral-800 border border-neutral-700 rounded-md px-2 py-1 text-sm text-neutral-200 focus:outline-none"
        >
          <option value={0}>Any</option>
          <option value={1}>Left Hand</option>
          <option value={2}>Two-Handed</option>
        </select>
      </div>

      <div className="flex justify-start items-center gap-px mt-4">
        <div className="font-bold mr-2 w-24 text-left">Proc Type</div>
        <div className="relative" ref={procDropdownRef}>
          <div
            className="bg-neutral-800 py-1 px-2 rounded-md cursor-pointer w-[280px]"
            onClick={() => {
              setShowProcDropdown((prev) => !prev);
              setShowChargeDropdown(false);
            }}
          >
            {searchFilter.btProcType || "Any"}
          </div>
          {showProcDropdown && (
            <div className="z-20 w-[280px] absolute top-[34px] left-0 bg-neutral-800 border border-neutral-700 rounded-md flex flex-col">
              <div
                className="px-2 py-1 cursor-pointer hover:bg-neutral-700 border-b border-neutral-700 text-sm"
                onClick={() => {
                  setSearchFilter({ ...searchFilter, btProcType: undefined });
                  setShowProcDropdown(false);
                }}
              >
                Any
              </div>
              <div className="overflow-y-auto max-h-[220px]">
                {procTypes.map((proc) => (
                  <div
                    key={proc}
                    className="hover:bg-neutral-700 px-2 py-0.5 cursor-pointer text-sm"
                    onClick={() => {
                      setSearchFilter({
                        ...searchFilter,
                        btProcType: proc ?? "",
                      });
                      setShowProcDropdown(false);
                    }}
                  >
                    {proc}
                  </div>
                ))}
              </div>
            </div>
          )}
        </div>
      </div>

      <div className="flex justify-start items-center gap-px mt-2">
        <div className="font-bold mr-2 w-24 text-left">Charge Type</div>
        <div className="relative" ref={chargeDropdownRef}>
          <div
            className="bg-neutral-800 py-1 px-2 rounded-md cursor-pointer w-[280px]"
            onClick={() => {
              setShowChargeDropdown((prev) => !prev);
              setShowProcDropdown(false);
            }}
          >
            {searchFilter.btChargeType || "Any"}
          </div>
          {showChargeDropdown && (
            <div className="z-20 w-[280px] absolute top-[34px] left-0 bg-neutral-800 border border-neutral-700 rounded-md flex flex-col">
              <div
                className="px-2 py-1 cursor-pointer hover:bg-neutral-700 border-b border-neutral-700 text-sm"
                onClick={() => {
                  setSearchFilter({ ...searchFilter, btChargeType: undefined });
                  setShowChargeDropdown(false);
                }}
              >
                Any
              </div>
              <div className="overflow-y-auto max-h-[220px]">
                {chargeTypes.map((charge) => (
                  <div
                    key={charge}
                    className="hover:bg-neutral-700 px-2 py-0.5 cursor-pointer text-sm"
                    onClick={() => {
                      setSearchFilter({
                        ...searchFilter,
                        btChargeType: charge ?? "",
                      });
                      setShowChargeDropdown(false);
                    }}
                  >
                    {charge}
                  </div>
                ))}
              </div>
            </div>
          )}
        </div>
      </div>

      <div className="font-bold mr-2 mt-4 w-24 text-left">Stats</div>
      <DAoCStatSelection ref={stat1Ref} refType={stat1TypeRef} />
      <DAoCStatSelection ref={stat2Ref} refType={stat2TypeRef} />
      <DAoCStatSelection ref={stat3Ref} refType={stat3TypeRef} />
    </div>
  );
}
