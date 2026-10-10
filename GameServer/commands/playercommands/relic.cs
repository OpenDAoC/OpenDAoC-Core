/*
* DAWN OF LIGHT - The first free open source DAoC server emulator
*
* This program is free software; you can redistribute it and/or
* modify it under the terms of the GNU General Public License
* as published by the Free Software Foundation; either version 2
* of the License, or (at your option) any later version.
*
* This program is distributed in the hope that it will be useful,
* but WITHOUT ANY WARRANTY; without even the implied warranty of
* MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
* GNU General Public License for more details.
*
* You should have received a copy of the GNU General Public License
* along with this program; if not, write to the Free Software
* Foundation, Inc., 59 Temple Place - Suite 330, Boston, MA  02111-1307, USA.
*
*/

using System;
using System.Collections.Generic;
using DOL.GS.PacketHandler;
using System.Collections;
using DOL.Language;
using DOL.GS.Keeps;
using DOL.GS.ServerRules;
using DOL.GS.ServerProperties;

namespace DOL.GS.Commands
{
	[CmdAttribute(
	"&relics",
	new string[] {"&relic"},
	ePrivLevel.Player,
	"Displays the current relic status.", "/relics")]
   public class RelicCommandHandler : AbstractCommandHandler, ICommandHandler
   {
        /*          Relic status
         *
         * Albion Relics:
         * Strength: RelicPadName or (ZoneName) returns in Ns
         * Power: RelicPadName or (ZoneName) returns in Ns
         *
         * Midgard Relics:
         * Strength: RelicPadName or (ZoneName) returns in Ns
         * Power: RelicPadName or (ZoneName) returns in Ns
         *
         * Hibernia Relics:
         * Strength: RelicPadName or (ZoneName) returns in Ns
         * Power: RelicPadName or (ZoneName) returns in Ns
         *
         * Use '/realm' for Realm Info.
         */

        public void OnCommand(GameClient client, string[] args)
        {
			if (IsSpammingCommand(client.Player, "relic"))
				return;

            string albStr = string.Empty, albPwr = string.Empty, midStr = string.Empty, midPwr = string.Empty, hibStr = string.Empty, hibPwr = string.Empty;
			var relicInfo = new List<string>();
            


            #region Reformat Relics  '[Type]: [PadOrReturnStatus]'
            foreach (GameRelic relic in RelicMgr.GetRelics())
            {
                string relicLocation;

                if (relic.IsMounted && relic.CurrentRelicPad != null)
                {
                    relicLocation = relic.CurrentRelicPad.Name;
                }
                else
                {
                    int minsLeft = (int) Math.Ceiling(relic.GetReturnTimeLeftSeconds() / 60.0);
                    relicLocation = relic.CurrentZone != null
                        ? $"({relic.CurrentZone.Description}) returns in {minsLeft}min"
                        : $"(unknown zone) returns in {minsLeft}min";
                }

                switch (relic.OriginalRealm)
                {
                    case eRealm.Albion:
                        {
                            if (relic.RelicType == eRelicType.Strength)
								albStr = LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Relic.Strength") + ": " + relicLocation;
                            if (relic.RelicType == eRelicType.Magic)
								albPwr = LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Relic.Power") + ": " + relicLocation;
                            break;
                        }

                    case eRealm.Midgard:
                        {
                            if (relic.RelicType == eRelicType.Strength)
								midStr = LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Relic.Strength") + ": " + relicLocation;
                            if (relic.RelicType == eRelicType.Magic)
								midPwr = LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Relic.Power") + ": " + relicLocation;
                            break;
                        }

                    case eRealm.Hibernia:
                        {
                            if (relic.RelicType == eRelicType.Strength)
								hibStr = LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Relic.Strength") + ": " + relicLocation;
                            if (relic.RelicType == eRelicType.Magic)
								hibPwr = LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Relic.Power") + ": " + relicLocation;
                            break;
                        }
                }
            }
            #endregion

            relicInfo.Add(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Relic.AlbRelics")+ ":");
            relicInfo.Add(albStr);
            relicInfo.Add(albPwr);
            relicInfo.Add("");
            relicInfo.Add(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Relic.MidRelics") + ":");
            relicInfo.Add(midStr);
            relicInfo.Add(midPwr);
            relicInfo.Add("");
            relicInfo.Add(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Relic.HibRelics") + ":");
            relicInfo.Add(hibStr);
            relicInfo.Add(hibPwr);
            relicInfo.Add("");
            relicInfo.Add("");
            relicInfo.Add("Blackthorn Relic Rules:");
            relicInfo.Add($"- Each enemy Strength relic: +{RelicBonusPolicy.MonsterDamagePerEnemyRelic * 100.0:0.#}% weapon damage to monsters and guards.");
            relicInfo.Add($"- Each enemy Power relic: +{RelicBonusPolicy.MonsterDamagePerEnemyRelic * 100.0:0.#}% spell damage to monsters and guards.");
            relicInfo.Add($"- Each enemy relic: +{RelicBonusPolicy.StructureDamagePerEnemyRelic * 100.0:0.#}% damage to structures and siege from any source, and +{RelicBonusPolicy.GuardBonusPerEnemyRelic * 100.0:0.#}% damage and health for your realm's guards.");
            relicInfo.Add($"- Each enemy relic: your realm's supply camps generate resources {Properties.RELIC_CAMP_RESOURCE_RATE_PERCENT}% faster, and repairing a keep with resources increases by {Properties.RELIC_REPAIR_BONUS_PERCENT}%");
            relicInfo.Add($"- Each enemy relic: realm standing bonuses are worth {RelicBonusPolicy.StandingGainPerEnemyRelic * 100.0:0.#}% more and the daily standing cap rises by a little.");
            relicInfo.Add($"- Each of your relics an enemy holds: realm standing bonuses are worth {RelicBonusPolicy.StandingLossPerHomeRelicLost * 100.0:0.#}% less and the daily standing cap falls by a little.");
            relicInfo.Add("- Enemy relics are meant to be defended inside captured keeps in their own frontier.");
            relicInfo.Add("");
            relicInfo.Add("");
            relicInfo.Add("Relic Chains:");
            relicInfo.Add("Albion Strength: Caer Benowyc -> Caer Erasleigh -> Caer Sursbrooke -> Caer Renaris");
            relicInfo.Add("Albion Power: Caer Benowyc -> Caer Berkstead -> Caer Boldiam -> Caer Hurbury");
            relicInfo.Add("");
            relicInfo.Add("Midgard Strength: Bledmeer Faste -> Blendrake Faste -> Hlidskialf Faste -> Fensalir Faste");
            relicInfo.Add("Midgard Power: Bledmeer Faste -> Nottmor Faste -> Glenlock Faste -> Arvakr Faste");
            relicInfo.Add("");
            relicInfo.Add("Hibernia Strength: Dun Crauchon -> Dun Bolg -> Dun da Behnn -> Dun Ailinne");
            relicInfo.Add("Hibernia Power: Dun Crauchon -> Dun Crimthain -> Dun nGed -> Dun Scathaig");
            relicInfo.Add("");
            relicInfo.Add("");
            eRealm realm = client.Player.Realm;
            RealmRelicState state = RelicMgr.GetRealmState(realm);
            relicInfo.Add($"{GlobalConstants.RealmToName(realm)} active bonuses:");
            relicInfo.Add($"- Enemy relics held: {state.EnemyRelics}. Own relics lost: {state.HomeRelicsLost}.");
            relicInfo.Add($"- Weapon damage to monsters and guards: {FormatPercent(RelicBonusPolicy.GetMonsterDamageMultiplier(state, eRelicType.Strength))}");
            relicInfo.Add($"- Spell damage to monsters and guards: {FormatPercent(RelicBonusPolicy.GetMonsterDamageMultiplier(state, eRelicType.Magic))}");
            relicInfo.Add($"- Damage to structures: {FormatPercent(RelicBonusPolicy.GetStructureDamageMultiplier(state))}");
            relicInfo.Add($"- Guard damage and health: {FormatPercent(RelicBonusPolicy.GetGuardMultiplier(state))}");
            relicInfo.Add($"- Supply camp resource rate: {FormatPercent(RelicBonusPolicy.GetCampResourceRateMultiplier(state, Properties.RELIC_CAMP_RESOURCE_RATE_PERCENT))}");
            relicInfo.Add($"- Keep repair per resource tick: {RelicBonusPolicy.GetRepairPercent(basePercent: RepairCommandHandler.StructureRepairPercent, state: state, percentPerEnemyRelic: Properties.RELIC_REPAIR_BONUS_PERCENT)}% of the structure");
            relicInfo.Add($"- Realm standing bonuses: {FormatPercent(state.StandingFactor)}");
            relicInfo.Add("");
            relicInfo.Add("");
            relicInfo.Add(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Relic.UseRealmCommand"));

            client.Out.SendCustomTextWindow(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Relic.Title"), relicInfo);
        }

        private static string FormatPercent(double multiplier)
        {
            return ((multiplier - 1.0) * 100.0).ToString("+0.#;-0.#;0") + "%";
        }
   }
}
