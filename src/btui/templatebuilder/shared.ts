import { eProperty } from "../../util";
import classDataJson from "../../data/class_data.json";

export type StatImportance = "primary" | "secondary" | "tertiary";

export type CharacterAttributeKey =
  | "strength"
  | "constitution"
  | "dexterity"
  | "quickness"
  | "intelligence"
  | "piety"
  | "empathy"
  | "charisma";

export interface CharacterAttributeDefinition {
  key: CharacterAttributeKey;
  name: string;
  property: eProperty;
  max: number;
}

export interface TemplateStatDefinition {
  name: string;
  property: eProperty;
  max: number;
}

export const CHARACTER_ATTRIBUTE_DEFINITIONS: CharacterAttributeDefinition[] = [
  {
    key: "strength",
    name: "Strength",
    property: eProperty.Strength,
    max: 75,
  },
  {
    key: "constitution",
    name: "Constitution",
    property: eProperty.Constitution,
    max: 75,
  },
  {
    key: "dexterity",
    name: "Dexterity",
    property: eProperty.Dexterity,
    max: 75,
  },
  {
    key: "quickness",
    name: "Quickness",
    property: eProperty.Quickness,
    max: 75,
  },
  {
    key: "intelligence",
    name: "Intelligence",
    property: eProperty.Intelligence,
    max: 75,
  },
  {
    key: "piety",
    name: "Piety",
    property: eProperty.Piety,
    max: 75,
  },
  {
    key: "empathy",
    name: "Empathy",
    property: eProperty.Empathy,
    max: 75,
  },
  {
    key: "charisma",
    name: "Charisma",
    property: eProperty.Charisma,
    max: 75,
  },
];

export const TEMPLATE_STAT_DEFINITIONS: {
  left: TemplateStatDefinition[];
  right: TemplateStatDefinition[];
} = {
  left: [
    {
      name: "Strength",
      property: eProperty.Strength,
      max: 75,
    },
    {
      name: "Constitution",
      property: eProperty.Constitution,
      max: 75,
    },
    {
      name: "Dexterity",
      property: eProperty.Dexterity,
      max: 75,
    },
    {
      name: "Quickness",
      property: eProperty.Quickness,
      max: 75,
    },
    {
      name: "Hits",
      property: eProperty.MaxHealth,
      max: 200,
    },
  ],
  right: [
    {
      name: "Intelligence",
      property: eProperty.Intelligence,
      max: 75,
    },
    {
      name: "Empathy",
      property: eProperty.Empathy,
      max: 75,
    },
    {
      name: "Piety",
      property: eProperty.Piety,
      max: 75,
    },
    {
      name: "Charisma",
      property: eProperty.Charisma,
      max: 75,
    },
    {
      name: "Power",
      property: eProperty.MaxMana,
      max: 26,
    },
  ],
};

// 1=Strength, 2=Dexterity, 3=Constitution, 4=Quickness, 5=Intelligence, 6=Piety, 7=Empathy, 8=Charisma
const STAT_PROPERTY_TO_ID: Partial<Record<eProperty, number>> = {
  [eProperty.Strength]: 1,
  [eProperty.Dexterity]: 2,
  [eProperty.Constitution]: 3,
  [eProperty.Quickness]: 4,
  [eProperty.Intelligence]: 5,
  [eProperty.Piety]: 6,
  [eProperty.Empathy]: 7,
  [eProperty.Charisma]: 8,
};

export const getClassStatImportance = (
  property: eProperty,
  classId: number,
): StatImportance | null => {
  const statId = STAT_PROPERTY_TO_ID[property];
  if (!statId || classId === 0) {
    return null;
  }

  const classInfo = classDataJson.find((entry: any) => entry.id === classId);
  if (!classInfo) {
    return null;
  }

  if (classInfo.primaryStat === statId) {
    return "primary";
  }

  if (classInfo.secondaryStat === statId) {
    return "secondary";
  }

  if (classInfo.tertiaryStat === statId) {
    return "tertiary";
  }

  return null;
};

export const getStatImportancePresentation = (
  importance: StatImportance | null,
) => {
  if (importance === "primary") {
    return {
      label: "Primary",
      shortLabel: "P",
      rowClass:
        "bg-yellow-500/10 border-l-2 border-yellow-500/50 pl-2 -ml-2 rounded",
      labelClass: "text-yellow-300 font-semibold",
      badgeClass: "border-yellow-500/50 bg-yellow-500/15 text-yellow-200",
    };
  }

  if (importance === "secondary") {
    return {
      label: "Secondary",
      shortLabel: "S",
      rowClass:
        "bg-cyan-500/10 border-l-2 border-cyan-500/50 pl-2 -ml-2 rounded",
      labelClass: "text-cyan-300 font-medium",
      badgeClass: "border-cyan-500/50 bg-cyan-500/15 text-cyan-200",
    };
  }

  if (importance === "tertiary") {
    return {
      label: "Tertiary",
      shortLabel: "T",
      rowClass:
        "bg-purple-500/10 border-l-2 border-purple-500/50 pl-2 -ml-2 rounded",
      labelClass: "text-purple-300",
      badgeClass: "border-purple-500/50 bg-purple-500/15 text-purple-200",
    };
  }

  return {
    label: "",
    shortLabel: "",
    rowClass: "",
    labelClass: "text-neutral-300",
    badgeClass: "",
  };
};
