import { useEffect, useState } from 'react'
import { getAllRealmHonorSkills, getPlayerRealmHonorSkills } from '../btui/api/player';
import { usePlayerInfo } from './usePlayerInfo';
 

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

}
export class PlayerRealmHonorSkill {
  type!: number;
  tier!: number;

}
let allCategoriesCached: RealmHonorCategory[] = [];
let allCached: RealmHonorSkill[] = [];
let playerCached: PlayerRealmHonorSkill[] = [];
export function useGetRealmHonorSkills() {

  const [data, setData] = useState<{
    totalPoints: number,
    spentPoints: number,
    allSkills: RealmHonorSkill[],
    playerSkills: PlayerRealmHonorSkill[],
    allCategories: RealmHonorCategory[],
  }>({
    totalPoints: 0,
    spentPoints: 0,
    allSkills:allCached,
    playerSkills: playerCached,
    allCategories: allCategoriesCached,
  }); 
  /*
  const [allCategories, setAllCategories] = useState<RealmHonorCategory[]>(allCategoriesCached);
  const [allSkills, setAllSkills] = useState<RealmHonorSkill[]>(allCached);
  const [playerSkills, setPlayerSkills] = useState<PlayerRealmHonorSkill[]>(playerCached);
  const [error, setError] = useState<string>("");*/
  const [error, setError] = useState<string>("");
  const { playerInfo } = usePlayerInfo();

  useEffect(() => {
    if (playerInfo) {
      refetch();
    }
  }, [playerInfo]);

  const refetch = async () => {
    const [allSkills, playerSkills] = await Promise.all([
      getAllRealmHonorSkills(),
      getPlayerRealmHonorSkills()
    ])
    console.log("allskills refetch", allSkills);
    if (allSkills.error) {
      setError(allSkills.error);
      //setAllSkills([]);
      console.error(allSkills.error);
      return;
    }

    for (let skill of allSkills.skills) {
      skill.playerSkill = playerSkills.skills.find((ps: PlayerRealmHonorSkill) => ps.type === skill.type);
    }
    console.log("allSkills", allSkills.skills);
    allCached = allSkills.skills;
    playerCached = playerSkills.skills;
    /*
    setAllSkills(allSkills.skills);
    setPlayerSkills(playerSkills.skills);
*/

    let categories: RealmHonorCategory[] = [];
    for (let skill of allSkills.skills) {

      let category = categories.find((c) => c.key === skill.category);
      if (!category) {
        category = new RealmHonorCategory();
        switch (skill.category) {
          case 1:
            category.name = "Path of the Artisan";
            break;
          case 2:
            category.name = "Path of the Huntsman";
            break;

        }
        category.key = skill.category; 
        category.skills = [];
        categories.push(category);
      }
      category.skills.push(skill);
    }
    allCategoriesCached = categories;
   // setAllCategories(categories);
    console.log("categories", categories);

    setData({
      totalPoints: playerSkills.totalPoints,
      spentPoints: playerSkills.spentPoints,
      allCategories: categories,
      allSkills,
      playerSkills,
    })
  }

  return {
    skillsError: error,
    allSkills: data.allSkills,
    playerSkills: data.playerSkills,
    allCategories: data.allCategories,
    spentPoints: data.spentPoints,
    totalPoints: data.totalPoints,
    refetchSkills: refetch,
  }

}