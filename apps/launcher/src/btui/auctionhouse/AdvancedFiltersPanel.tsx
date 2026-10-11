import {
  RefObject,
  useEffect,
  useLayoutEffect,
  useMemo,
  useRef,
  useState,
} from "react";
import DAoCCheckbox from "../components/DAoCCheckbox";
import DAoCStatSelection from "../components/DAoCStatSelection";
import BTInput from "../components/BTInput";
import { BTSelect } from "../design-system";
import { SearchFilter } from "./types";
import { CHARGES_DATA } from "../itemdatabase/charges";
import { PROCS_DATA } from "../itemdatabase/procs";
import {
  ALBION_CLASSES,
  MIDGARD_CLASSES,
  HIBERNIA_CLASSES,
  ALL_CLASSES,
} from "../templatebuilder/ClassData";

// Map realm numbers to data keys
const REALM_KEY_MAP: Record<number, keyof typeof PROCS_DATA> = {
  0: "None",
  1: "_FirstPlayerRealm",
  2: "Midgard",
  3: "_LastPlayerRealm",
};

// Classes available for the "Search for Class" dropdown, keyed by realm.
const REALM_CLASSES: Record<number, { id: number; name: string }[]> = {
  1: ALBION_CLASSES,
  2: MIDGARD_CLASSES,
  3: HIBERNIA_CLASSES,
};

const DROPDOWN_LIST_MAX_HEIGHT = 220;
const DROPDOWN_LIST_MIN_HEIGHT = 60;
const DROPDOWN_WINDOW_MARGIN = 8;

// Caps a dropdown list so it ends inside the BTUI window surface, which clips
// overflow. Measured in screen pixels and converted back through the window scale.
function useWindowBoundedMaxHeight(
  open: boolean,
  listRef: RefObject<HTMLDivElement | null>,
) {
  const [maxHeight, setMaxHeight] = useState(DROPDOWN_LIST_MAX_HEIGHT);

  useLayoutEffect(() => {
    const list = listRef.current;
    if (!open || !list) return;

    const rect = list.getBoundingClientRect();
    const surfaceBottom = list
      .closest(".btui-window-surface")
      ?.getBoundingClientRect().bottom;
    const bottom = Math.min(
      surfaceBottom ?? window.innerHeight,
      window.innerHeight,
    );
    const scale = list.offsetHeight > 0 ? rect.height / list.offsetHeight : 1;
    const available = (bottom - rect.top) / scale - DROPDOWN_WINDOW_MARGIN;

    setMaxHeight(
      Math.max(
        DROPDOWN_LIST_MIN_HEIGHT,
        Math.min(DROPDOWN_LIST_MAX_HEIGHT, available),
      ),
    );
  }, [open, listRef]);

  return maxHeight;
}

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
  showClassFilter?: boolean;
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
  showClassFilter = false,
}: AdvancedFiltersPanelProps) {
  const [showProcDropdown, setShowProcDropdown] = useState(false);
  const [showChargeDropdown, setShowChargeDropdown] = useState(false);
  const procDropdownRef = useRef<HTMLDivElement>(null);
  const chargeDropdownRef = useRef<HTMLDivElement>(null);
  const procListRef = useRef<HTMLDivElement>(null);
  const chargeListRef = useRef<HTMLDivElement>(null);
  const procListMaxHeight = useWindowBoundedMaxHeight(
    showProcDropdown,
    procListRef,
  );
  const chargeListMaxHeight = useWindowBoundedMaxHeight(
    showChargeDropdown,
    chargeListRef,
  );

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

  // Classes to offer in the "Search for Class" dropdown for the current realm.
  // Falls back to every class when no realm is known.
  const classOptions = useMemo(() => {
    const classes = REALM_CLASSES[realm] ?? ALL_CLASSES;
    return [...classes].sort((a, b) => a.name.localeCompare(b.name));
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
      className={`flex-grow overflow-visible h-[433px] p-4 ${visible ? "block" : "hidden"}`}
    >
      <div className="flex justify-start items-center gap-px">
        <div className="mr-2 w-24 text-left text-neutral-200">Min Quality</div>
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
          onFocus={(e) => e.target.select()}
          className="bt-field w-[52px] text-center"
        />
      </div>
      <div className="flex items-center gap-6">
        <DAoCCheckbox
          checked={searchFilter.useableOnly}
          onToggled={(toggled) =>
            setSearchFilter({
              ...searchFilter,
              useableOnly: toggled,
            })
          }
        >
          <div>Only Show Useable Items</div>
        </DAoCCheckbox>
        <DAoCCheckbox
          checked={searchFilter.playerCrafted}
          onToggled={(toggled) =>
            setSearchFilter({
              ...searchFilter,
              playerCrafted: toggled,
            })
          }
        >
          <div>Player Crafted</div>
        </DAoCCheckbox>
      </div>
      <div className="mt-2 flex items-center justify-start gap-px">
        <div className="mr-2 w-24 text-left text-neutral-200">Hand Use</div>
        <BTSelect
          ariaLabel="Hand Use"
          className="bt-field w-[180px]"
          value={
            searchFilter.handFilter ??
            (searchFilter.useableInLeftHandOnly ? 2 : 0)
          }
          options={[
            { value: 0, label: "Any" },
            { value: 1, label: "Two-Handed" },
            { value: 2, label: "Left Hand" },
            { value: 3, label: "Right Hand Only" },
          ]}
          onChange={(handFilter) =>
            setSearchFilter({
              ...searchFilter,
              handFilter,
              useableInLeftHandOnly: handFilter === 2,
            })
          }
        />
      </div>

      {showClassFilter && (
        <div className="mt-2 flex items-center justify-start gap-px">
          <div className="mr-2 w-24 text-left text-neutral-200">
            Search for Class
          </div>
          <BTSelect
            ariaLabel="Search for Class"
            className="bt-field w-[180px]"
            value={searchFilter.characterClass ?? 0}
            options={[
              { value: 0, label: "Any" },
              ...classOptions.map((c) => ({ value: c.id, label: c.name })),
            ]}
            onChange={(characterClass) =>
              setSearchFilter({ ...searchFilter, characterClass })
            }
          />
        </div>
      )}

      <div className="flex justify-start items-center gap-px mt-4">
        <div className="mr-2 w-24 text-left text-neutral-200">Proc Type</div>
        <div className="relative" ref={procDropdownRef}>
          <div
            className="bt-field flex w-[280px] cursor-pointer items-center"
            onClick={() => {
              setShowProcDropdown((prev) => !prev);
              setShowChargeDropdown(false);
            }}
          >
            <span className="truncate">{searchFilter.btProcType || "Any"}</span>
          </div>
          {showProcDropdown && (
            <div className="bt-border absolute left-0 top-full z-20 mt-[2px] flex w-[280px] flex-col bg-neutral-950">
              <div
                className="bt-border-b px-2 py-1 cursor-pointer hover:bg-neutral-800 text-sm"
                onClick={() => {
                  setSearchFilter({ ...searchFilter, btProcType: undefined });
                  setShowProcDropdown(false);
                }}
              >
                Any
              </div>
              <div
                ref={procListRef}
                className="overflow-y-auto"
                style={{ maxHeight: procListMaxHeight }}
              >
                {procTypes.map((proc) => (
                  <div
                    key={proc}
                    className="hover:bg-neutral-800 px-2 py-0.5 cursor-pointer text-sm"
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
        <div className="mr-2 w-24 text-left text-neutral-200">Charge Type</div>
        <div className="relative" ref={chargeDropdownRef}>
          <div
            className="bt-field flex w-[280px] cursor-pointer items-center"
            onClick={() => {
              setShowChargeDropdown((prev) => !prev);
              setShowProcDropdown(false);
            }}
          >
            <span className="truncate">
              {searchFilter.btChargeType || "Any"}
            </span>
          </div>
          {showChargeDropdown && (
            <div className="bt-border absolute left-0 top-full z-20 mt-[2px] flex w-[280px] flex-col bg-neutral-950">
              <div
                className="bt-border-b px-2 py-1 cursor-pointer hover:bg-neutral-800 text-sm"
                onClick={() => {
                  setSearchFilter({ ...searchFilter, btChargeType: undefined });
                  setShowChargeDropdown(false);
                }}
              >
                Any
              </div>
              <div
                ref={chargeListRef}
                className="overflow-y-auto"
                style={{ maxHeight: chargeListMaxHeight }}
              >
                {chargeTypes.map((charge) => (
                  <div
                    key={charge}
                    className="hover:bg-neutral-800 px-2 py-0.5 cursor-pointer text-sm"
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

      <div className="mr-2 mt-4 w-24 text-left text-neutral-200">Stats</div>
      <DAoCStatSelection ref={stat1Ref} refType={stat1TypeRef} />
      <DAoCStatSelection ref={stat2Ref} refType={stat2TypeRef} />
      <DAoCStatSelection ref={stat3Ref} refType={stat3TypeRef} />
    </div>
  );
}
