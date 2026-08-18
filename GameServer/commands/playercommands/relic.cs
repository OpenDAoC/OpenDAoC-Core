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
            relicInfo.Add($"- Holding an enemy mounted relic grants +{RelicMgr.AnyRelicEconomyBonusPercent}% XP, RP, BP, and gold, plus +{RelicMgr.AnyRelicCraftSpeedBonusPercent}% craft speed.");
            relicInfo.Add($"- Holding an enemy Strength relic grants up to +{RelicMgr.EnemyRelicPowerBonusPercent}% melee damage.");
            relicInfo.Add($"- Holding an enemy Magic relic grants up to +{RelicMgr.EnemyRelicPowerBonusPercent}% spell damage and healing.");
            relicInfo.Add($"- Enemy relic power decays by {RelicMgr.EnemyRelicDailyDecayPercent}% per day after capture.");
            relicInfo.Add("- Enemy relics are meant to be defended inside captured keeps in their own frontier.");
            relicInfo.Add("- A keep holding an enemy relic completes Keep Reforge work twice as fast.");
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
            relicInfo.Add($"{GlobalConstants.RealmToName(client.Player.Realm)} active bonuses:");
            relicInfo.Add($"- Economy: +{RelicMgr.GetRealmEconomyBonusPercent(client.Player.Realm)}%");
            relicInfo.Add($"- Craft speed: +{RelicMgr.GetRealmCraftSpeedBonusPercent(client.Player.Realm)}%");
            relicInfo.Add($"- Strength relic damage: +{RelicMgr.GetEnemyRelicBonusPercent(client.Player.Realm, eRelicType.Strength)}%");
            relicInfo.Add($"- Magic relic damage/healing: +{RelicMgr.GetEnemyRelicBonusPercent(client.Player.Realm, eRelicType.Magic)}%");
            relicInfo.Add("");
            relicInfo.Add("");
            relicInfo.Add(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Relic.UseRealmCommand"));

            client.Out.SendCustomTextWindow(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Relic.Title"), relicInfo);
        }
   }
}
