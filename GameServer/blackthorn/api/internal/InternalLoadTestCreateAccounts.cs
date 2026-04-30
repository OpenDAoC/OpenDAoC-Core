using DOL.Database;
using DOL.Database.UniqueID;
using DOL.GS.API;
using DOL.GS.API.Routes;
using DOL.GS.PacketHandler.Client.v168;
using JWT.Builder;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Dynamic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using static System.Runtime.InteropServices.JavaScript.JSType;

namespace DOL.GS
{
    [APIRoute(APIMethod.POST, "/internal/loadtestauth", "internal auth", runOnGameLoop: false )]
    public class InternalLoadTestCreateAccounts : InGameRouteHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            if (c.Request.Headers["BTAPI_KEY"] != ServerProperties.Properties.BTAPI_KEY)
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false
                });
                return;

            }

            using var reader = new StreamReader(c.Request.Body);
            var body = await reader.ReadToEndAsync();
            // As well as a bound model
            dynamic request = JsonConvert.DeserializeObject<ExpandoObject>(body);
            string username = request.username;
            username = username.ToLower();
            string password = request.password;
            Console.WriteLine($"hi> {request.accountsCount}");
            long accountsCount = request.accountsCount;
            string version = "";

            if (string.IsNullOrEmpty(username) || string.IsNullOrEmpty(password))
            {
                log.Info($"API Login Attempt - invalid fields {username}");
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "Enter a username & password",
                });
                return;

            }
            if (password.Length > 20)
            {
                log.Info($"API Login Attempt - password too long");
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "Your password is too long for the game to handle!",
                });
                return;
            }
            List<char> invalidCharacters = new List<char>()
            {
                '@', '~', '%'
            };
            char invalidPasswordChar = password.ToCharArray().Where(a => invalidCharacters.Contains(a)).FirstOrDefault();
            if (invalidPasswordChar != default(char))
            {
                log.Info($"API Login Attempt - invalid character {invalidPasswordChar}");
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = $"Your password contains an invalid character '{invalidPasswordChar}'"
                });
                return;
            }

            log.Info($"Internal load testing called for {accountsCount} accounts");
            bool madeNewStuff = false;
            for (int i = 1; i <= accountsCount; i++) 
            { 
                GamePlayer pl;
                string botUsername = $"{username}botv11{i}";
                log.Info($"Checking {botUsername}");
                DbAccount playerAccount = GameServer.Database.FindObjectByKey<DbAccount>(botUsername);
                if (playerAccount == null)
                {
                    playerAccount = new()
                    {
                        Name = botUsername,
                        Password = LoginRequestHandler.CryptPassword(password),
                        PrivLevel = 1,
                        Realm = 1,
                        CreationDate = DateTime.Now.Subtract(new TimeSpan(50, 0, 0, 0, 0, 0)),
                        DiscordID = "BlackthornSimulator",
                        Language = "EN",
                        Dirty = true
                    };
                    madeNewStuff = true;
                    GameServer.Database.AddObject(playerAccount);
                }
                //Make characters that are misisng
                List<DbCoreCharacter> characters = GameServer.Database.SelectObjects<DbCoreCharacter>(DB.Column("AccountName").IsEqualTo(botUsername)).ToList();
                string botCharName = $"{username}{i}";
                if (!characters.Exists(a => a.Name == botCharName))
                {
                    string sql = string.Format(
                $"INSERT INTO `dolcharacters`(`HasGravestone`,`GravestoneRegion`,`Constitution`,`Dexterity`,`Strength`,`Quickness`,`Intelligence`,`Piety`,`Empathy`,`Charisma`,`BountyPoints`,`RealmPoints`,`RealmLevel`,`Experience`,`MaxEndurance`,`Health`,`Mana`,`Endurance`,`Concentration`,`AccountName`,`AccountSlot`,`CreationDate`,`LastPlayed`,`Name`,`GuildID`,`Gender`,`Race`,`Level`,`Class`,`Realm`,`CreationModel`,`CurrentModel`,`Region`,`ActiveWeaponSlot`,`Xpos`,`Ypos`,`Zpos`,`BindXpos`,`BindYpos`,`BindZpos`,`BindRegion`,`BindHeading`,`BindHouseXpos`,`BindHouseYpos`,`BindHouseZpos`,`BindHouseRegion`," +
                "`BindHouseHeading`,`DeathCount`,`ConLostAtDeath`,`Direction`,`MaxSpeed`,`Copper`,`Silver`,`Gold`,`Platinum`,`Mithril`,`SerializedCraftingSkills`,`SerializedAbilities`,`SerializedSpecs`,`SerializedRealmAbilities`,`DisabledSpells`,`DisabledAbilities`,`SerializedFriendsList`,`SerializedIgnoreList`,`IsCloakHoodUp`,`IsCloakInvisible`,`IsHelmInvisible`,`SpellQueue`,`IsLevelSecondStage`,`FlagClassName`,`Advisor`,`GuildRank`,`PlayedTime`,`DeathTime`,`RespecAmountAllSkill`,`RespecAmountSingleSkill`,`RespecAmountRealmSkill`,`RespecAmountDOL`,`RespecAmountChampionSkill`,`IsLevelRespecUsed`,`RespecBought`,`SafetyFlag`," +
                "`CraftingPrimarySkill`,`CancelStyle`,`IsAnonymous`,`CustomisationStep`,`EyeSize`,`LipSize`,`EyeColor`,`HairColor`,`FaceType`,`HairStyle`,`MoodType`,`UsedLevelCommand`,`CurrentTitleType`,`KillsAlbionPlayers`,`KillsMidgardPlayers`,`KillsHiberniaPlayers`,`KillsAlbionDeathBlows`,`KillsMidgardDeathBlows`,`KillsHiberniaDeathBlows`,`KillsAlbionSolo`,`KillsMidgardSolo`,`KillsHiberniaSolo`,`CapturedKeeps`,`CapturedTowers`,`CapturedRelics`,`KillsDragon`,`DeathsPvP`,`KillsLegion`,`KillsEpicBoss`,`GainXP`,`GainRP`,`Autoloot`,`LastFreeLeveled`,`LastFreeLevel`,`GuildNote`,`ShowXFireInfo`,`NoHelp`,`ShowGuildLogins`,`Champion`," +
                "`ChampionLevel`,`ChampionExperience`,`ML`,`MLExperience`,`MLLevel`,`MLGranted`,`RPFlag`,`IgnoreStatistics`,`NotDisplayedInHerald`,`ActiveSaddleBags`,`LastTimeRowUpdated`,`DOLCharacters_ID`,`LastLevelUp`,`PlayedTimeSinceLevel`,`ReceiveROG`,`HCFlag`,`HCCompleted`,`isBoosted`,`HideSpecializationAPI`)" +
                " VALUES('0','0','400','377','400','385','9955','400','400','400','0','0',1,171175293372,'100','652','4488','0','100','{0}','100','2000-01-01 00:00:00','2022-06-28 01:27:34','{1}','c97275ad-136f-4b36-ba4c-7b8a2cdc1a2f','1','1',50,'7','1','12352','12352','239','1','390452','748464','370','390452','748464','370','1','0','0','0','0','0','0','0','0','0','191','84','63','257','0','0','1|1;2|1;3|1;4|1;6|1;7|1;8|1;9|1;10|1;11|1;12|1;13|1;14|1;15|1','Sprint|0;Weaponry: Staves|0;AlbArmor|1;QuickCast|0','Earth Magic|1;Cold Magic|50;Fire Magic|1','','','','','','0','0','0','1','0','0','0','0','358','0','0','0','0','0','0','0','0','1','0','0','0','0','0','0','0','0','0','0','0','0','','0','0','0','0','0','0','0','0','0','0','0','0','0','0','0','0','1','1','1','2022-06-28 00:42:57','0','','0','0','0','0','0','0','0','0','0','0','0','0','0','0','2022-06-28 05:27:34','{2}','2022-06-28 01:27:34','358','1','0','0','0','0');",
                botUsername, botCharName, IdGenerator.GenerateID());
                    log.Info($"Inserted new bot accounts for {botUsername}");
                    GameServer.Database.ExecuteNonQuery(sql);
                }
            }

            await c.Response.WriteAsJsonAsync(new
            {
                success = true,
                madeNewStuff
            });
        }
    }
}
