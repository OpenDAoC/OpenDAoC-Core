import { useState } from "react";
import {
  getAllRealmHonorSkills,
  getPlayerRealmHonorSkills,
} from "../btui/api/player";
import { usePlayerInfo } from "../btui/components/PlayerInfoProvider";
import { useQuery } from "@tanstack/react-query";

export class RealmHonorCategory {
  key!: number;
  name!: string;
  skills!: RealmHonorSkill[];
}
export class RealmHonorSkill {
  type!: number;
  name!: string;
  description!: string;

  playerSkill: PlayerRealmHonorSkill | undefined;

  error?: string;
}
export class PlayerRealmHonorSkill {
  type!: number;
  tier!: number;
}
export function useGetRealmHonorSkills() {
  const [error, setError] = useState<string>("");
  const { playerInfo } = usePlayerInfo();

  const key = `rh_skills`;
  console.log("key", key);
  const { data, refetch } = useQuery({
    queryKey: [key],
    queryFn: async () => {
      const [allSkills, playerSkills] = await Promise.all([
        getAllRealmHonorSkills(),
        getPlayerRealmHonorSkills(),
      ]);
      console.log("[Hooks: realmHonor] allskills refetch", allSkills);
      if (allSkills.error) {
        setError(allSkills.error);
        //setAllSkills([]);
        console.error(allSkills.error);
        return;
      }

      for (let skill of allSkills.skills) {
        skill.playerSkill = playerSkills.skills.find(
          (ps: PlayerRealmHonorSkill) => ps.type === skill.type,
        );
      }
      console.log("[Hooks: realmHonor] allSkills", allSkills.skills);
      let categories: RealmHonorCategory[] = [];
      for (let skill of allSkills.skills) {
        let category = categories.find((c) => c.key === skill.category);

        const pointsInPreviousTier = allSkills.skills
          .filter(
            (s: any) =>
              s.category === skill.category && s.tier === skill.tier - 1,
          )
          .reduce(
            (total: number, skill: any) =>
              (total += skill.playerSkill?.tier || 0),
            0,
          );
        console.log(
          `[Hooks: realmHonor] ${skill.name} has ${pointsInPreviousTier} pointsInPreviousTier`,
          pointsInPreviousTier,
        );
        if (pointsInPreviousTier < 3 && skill.tier > 1) {
          skill.error = `You must spend 3 points in the previous tier to unlock this skill`;
        }
        if (!category) {
          category = new RealmHonorCategory();
          switch (skill.category) {
            case 1:
              category.name = "Path of the Artisan";
              break;
            case 2:
              category.name = "Path of the Huntsman";
              break;
            case 10:
              category.name = "Path of the Alpha";
              break;
          }
          category.key = skill.category;
          category.skills = [];
          categories.push(category);
        }
        category.skills.push(skill);
      }

      return {
        totalPoints: playerSkills.totalPoints,
        spentPoints: playerSkills.spentPoints,
        allCategories: categories,
        allSkills,
        playerSkills,
      };
    },
    enabled: !!playerInfo,
    staleTime: 120000,
  });

  return {
    skillsError: error,
    allSkills: data?.allSkills,
    playerSkills: data?.playerSkills,
    allCategories: data?.allCategories,
    spentPoints: data?.spentPoints,
    totalPoints: data?.totalPoints,
    refetchSkills: refetch,
  };
}
