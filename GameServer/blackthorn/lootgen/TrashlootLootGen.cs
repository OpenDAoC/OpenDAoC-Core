using DOL.AI.Brain;
using System;
using System.Collections.Generic;
using System.Linq;
using DOL.Database;
using DOL.Events;
using log4net;
using System.Reflection;

namespace DOL.GS
{
    public class Trashloot
    {
        public string MobBodyType { get; set; }
        public List<(string, string)> LootTable { get; set; }
    }

    public class TrashlootLootGen : LootGeneratorBase
    {
        /// </summary>
        private static readonly ILog log = LogManager.GetLogger(
            MethodBase.GetCurrentMethod().DeclaringType
        );
        public static List<Trashloot> Table = new List<Trashloot>()
        {
            new Trashloot()
            {
                MobBodyType = "Human",
                LootTable = new List<(string, string)>()
                {
                    { ("dried dandelion", "dbe_727928") },
                    { ("forget-me-not", "dbe_567398") },
                    { ("wilted poppy", "dbe_738628") },
                    { ("four leaf clover", "dbe_384824") },
                    { ("spool of wire", "dbe_46718") },
                    { ("patch of hair", "dbe_90274") },
                    { ("tattered backpack", "dbe_286109") },
                    { ("sliced ear", "dbe_742532") },
                    { ("animal pelt", "dbe_146511") },
                    { ("small fish", "dbe_700701") },
                    { ("scroll tube", "dbe_458918") },
                    { ("wooden box", "dbe_523150") },
                    { ("charred torch", "dbe_953244") },
                    { ("used plate", "dbe_17736") },
                    { ("wooden dice", "dbe_138971") },
                    { ("empty dye pot", "dbe_397596") },
                    { ("small basket", "dbe_224264") },
                    { ("scribbled note", "dbe_853323") },
                    { ("silver coin", "dbe_562730") },
                    { ("brass coin", "dbe_402282") },
                    { ("decorated brooch", "dbe_714006") },
                    { ("fishing hooks", "dbe_721316") },
                    { ("can of bait", "dbe_499112") },
                    { ("polished mirror", "dbe_423622") },
                    { ("silver key", "dbe_329791") },
                    { ("pile of old coins", "dbe_582732") },
                    { ("golden earring", "dbe_53624") },
                    { ("silver earring", "dbe_595604") },
                    { ("amber nugget", "dbe_726872") },
                    { ("pearl", "dbe_306145") },
                    { ("moonstone", "dbe_38293") },
                },
            },
            new Trashloot()
            {
                MobBodyType = "Giant",
                LootTable = new List<(string, string)>()
                {
                    { ("dried dandelion", "dbe_727928") },
                    { ("forget-me-not", "dbe_567398") },
                    { ("wilted poppy", "dbe_738628") },
                    { ("four leaf clover", "dbe_384824") },
                    { ("worn bag", "dbe_359699") },
                    { ("fresh mushroom", "dbe_182868") },
                    { ("rabbit foot", "dbe_897150") },
                    { ("animal pelt", "dbe_146511") },
                    { ("large fish", "dbe_715777") },
                    { ("scroll tube", "dbe_458918") },
                    { ("animal figurine", "dbe_7600") },
                    { ("small basket", "dbe_224264") },
                    { ("driftwood totem", "dbe_957924") },
                    { ("decorated brooch", "dbe_714006") },
                    { ("fishing hooks", "dbe_721316") },
                    { ("can of bait", "dbe_499112") },
                    { ("drinking horn", "dbe_137081") },
                    { ("rusted animal trap", "dbe_132562") },
                    { ("amber nugget", "dbe_726872") },
                    { ("heliodor", "dbe_886044") },
                    { ("yellow tourmaline", "dbe_172037") },
                    { ("moonstone", "dbe_38293") },
                },
            },
            new Trashloot()
            {
                MobBodyType = "Undead",
                LootTable = new List<(string, string)>()
                {
                    { ("tattered rope", "dbe_242075") },
                    { ("patch of hair", "dbe_90274") },
                    { ("scrap of skin", "dbe_70333") },
                    { ("rotting human hand", "dbe_446457") },
                    { ("severed human leg", "dbe_597681") },
                    { ("chopped toe", "dbe_418908") },
                    { ("decomposing head", "dbe_60812") },
                    { ("humanoid figurine", "dbe_766361") },
                    { ("broken splinter", "dbe_71972") },
                    { ("dusty scroll", "dbe_284759") },
                    { ("bronze key", "dbe_254398") },
                    { ("polished onyx", "dbe_306537") },
                    { ("black diamond", "dbe_671225") },
                    { ("onyx", "dbe_990399") },
                    { ("obsidian", "dbe_69180") },
                    { ("blood red ruby", "dbe_862545") },
                    { ("polished onyx", "dbe_306537") },
                },
            },
            new Trashloot()
            {
                MobBodyType = "Demon",
                LootTable = new List<(string, string)>()
                {
                    { ("tattered rope", "dbe_242075") },
                    { ("scrap of cloth", "dbe_730763") },
                    { ("scrap of skin", "dbe_70333") },
                    { ("worn baldric", "dbe_175068") },
                    { ("rotting human hand", "dbe_446457") },
                    { ("severed human leg", "dbe_597681") },
                    { ("decomposing head", "dbe_60812") },
                    { ("broken splinter", "dbe_71972") },
                    { ("hardwood chest", "dbe_946325") },
                    { ("timeworn book", "dbe_744820") },
                    { ("decorated brooch", "dbe_714006") },
                    { ("golden key", "dbe_38841") },
                    { ("red spinel", "dbe_976178") },
                    { ("purple amethyst", "dbe_904050") },
                    { ("rough diamond", "dbe_191513") },
                    { ("black opal", "dbe_611321") },
                    { ("green emerald", "dbe_475545") },
                    { ("zircon", "dbe_556013") },
                    { ("kunzite", "dbe_745487") },
                    { ("cat eyes apatite", "dbe_953271") },
                    { ("polished onyx", "dbe_306537") },
                    { ("violet diamond", "dbe_36666") },
                    { ("red diamond", "dbe_639533") },
                    { ("blood red ruby", "dbe_862545") },
                    { ("green tourmaline", "dbe_815980") },
                    { ("chrysoprase", "dbe_990758") },
                    { ("black diamond", "dbe_671225") },
                    { ("topaz", "dbe_539009") },
                },
            },
            new Trashloot()
            {
                MobBodyType = "Reptile",
                LootTable = new List<(string, string)>()
                {
                    { ("wild herbs", "dbe_926292") },
                    { ("sliced tail", "dbe_123500") },
                    { ("reptile scales", "dbe_768506") },
                    { ("entangled vine", "dbe_972077") },
                    { ("twig bundle", "dbe_884259") },
                    { ("broken splinter", "dbe_71972") },
                    { ("heliodor", "dbe_886044") },
                    { ("obsidian", "dbe_69180") },
                    { ("rhodolite", "dbe_319823") },
                },
            },
            new Trashloot()
            {
                MobBodyType = "Animal",
                LootTable = new List<(string, string)>()
                {
                    { ("wild herbs", "dbe_926292") },
                    { ("patch of hair", "dbe_90274") },
                    { ("fresh mushroom", "dbe_182868") },
                    { ("scarred paw", "dbe_693103") },
                    { ("sliced tail", "dbe_123500") },
                    { ("torn ear", "dbe_589195") },
                    { ("animal pelt", "dbe_146511") },
                    { ("entangled vine", "dbe_972077") },
                    { ("broken splinter", "dbe_71972") },
                    { ("broken tusk", "dbe_258534") },
                    { ("damaged hoof", "dbe_867154") },
                },
            },
            new Trashloot()
            {
                MobBodyType = "Tree or Plant",
                LootTable = new List<(string, string)>()
                {
                    { ("wild herbs", "dbe_926292") },
                    { ("scrap of skin", "dbe_70333") },
                    { ("bark skin", "dbe_579090") },
                    { ("entangled vine", "dbe_972077") },
                    { ("twig bundle", "dbe_884259") },
                    { ("rotting branch", "dbe_142358") },
                    { ("old root", "dbe_209073") },
                    { ("rusted animal trap", "dbe_132562") },
                },
            },
            new Trashloot()
            {
                MobBodyType = "Elemental",
                LootTable = new List<(string, string)>()
                {
                    { ("scrap of cloth", "dbe_730763") },
                    { ("scrap of skin", "dbe_70333") },
                    { ("old wand", "dbe_403660") },
                    { ("heliodor", "dbe_886044") },
                    { ("turquoise", "dbe_512388") },
                    { ("azurite", "dbe_879253") },
                    { ("obsidian", "dbe_69180") },
                    { ("kornerupine", "dbe_538193") },
                    { ("alexandrite", "dbe_91643") },
                    { ("carnelian", "dbe_197031") },
                    { ("sphene", "dbe_399721") },
                },
            },
            new Trashloot()
            {
                MobBodyType = "Magical",
                LootTable = new List<(string, string)>()
                {
                    { ("scrap of cloth", "dbe_730763") },
                    { ("scrap of skin", "dbe_70333") },
                    { ("old wand", "dbe_403660") },
                    { ("humanoid figurine", "dbe_766361") },
                    { ("pile of old coins", "dbe_582732") },
                    { ("lapis lazuli", "dbe_467390") },
                    { ("purple amethyst", "dbe_904050") },
                    { ("yellow tourmaline", "dbe_172037") },
                    { ("yellow topaz", "dbe_839920") },
                    { ("onyx", "dbe_990399") },
                    { ("moonstone", "dbe_38293") },
                    { ("jade", "dbe_205448") },
                    { ("aventurine", "dbe_921833") },
                    { ("pearl", "dbe_306145") },
                    { ("peridot", "dbe_399573") },
                    { ("alexandrite", "dbe_91643") },
                    { ("carnelian", "dbe_197031") },
                    { ("sphene", "dbe_399721") },
                },
            },
            new Trashloot()
            {
                MobBodyType = "Dragon",
                LootTable = new List<(string, string)>()
                {
                    { ("scrap of cloth", "dbe_730763") },
                    { ("torn wing", "dbe_805694") },
                    { ("sliced tail", "dbe_123500") },
                    { ("reptile scales", "dbe_768506") },
                    { ("broken splinter", "dbe_71972") },
                    { ("hardwood chest", "dbe_946325") },
                    { ("pile of old coins", "dbe_582732") },
                    { ("yellow tourmaline", "dbe_172037") },
                    { ("azurite", "dbe_879253") },
                    { ("topaz", "dbe_539009") },
                    { ("jade", "dbe_205448") },
                    { ("chrysoprase", "dbe_990758") },
                    { ("malachite", "dbe_646058") },
                    { ("aventurine", "dbe_921833") },
                    { ("violet diamond", "dbe_36666") },
                    { ("red diamond", "dbe_639533") },
                    { ("cat eyes apatite", "dbe_953271") },
                    { ("peridot", "dbe_399573") },
                    { ("kornerupine", "dbe_538193") },
                    { ("rhodolite", "dbe_319823") },
                    { ("kunzite", "dbe_745487") },
                    { ("chrome diopside", "dbe_875335") },
                    { ("zircon", "dbe_556013") },
                },
            },
            new Trashloot()
            {
                MobBodyType = "Insect",
                LootTable = new List<(string, string)>()
                {
                    { ("silken thread", "dbe_389344") },
                    { ("torn wing", "dbe_805694") },
                    { ("rotting branch", "dbe_142358") },
                    { ("chitin leg tip", "dbe_957420") },
                    { ("dented carapace", "dbe_847487") },
                    { ("thick carapace", "dbe_326415") },
                },
            },
        };

        public static List<ItemTemplate> Trashloot = new List<ItemTemplate>();

        [ScriptLoadedEvent]
        public static async void OnScriptLoaded(DOLEvent e, object sender, EventArgs args)
        {
            Trashloot = GameServer.Database
                .SelectObjects<ItemTemplate>(DB.Column("PackageID").IsEqualTo("trashloot"))
                .ToList();
        }

        /// <summary>
        /// Generate loot for given mob
        /// </summary>
        /// <param name="mob"></param>
        /// <param name="killer"></param>
        /// <returns></returns>
        public override LootList GenerateLoot(GameNPC mob, GameObject killer)
        {
            LootList loot = base.GenerateLoot(mob, killer);

            if (mob.BodyType == (ushort)NpcTemplateMgr.eBodyType.None) return loot;
            try
            {
                GamePlayer player = killer as GamePlayer;
                if (killer is GameNPC && ((GameNPC)killer).Brain is IControlledBrain)
                {
                    player = ((ControlledNpcBrain)((GameNPC)killer).Brain).GetPlayerOwner();
                }

                Console.WriteLine($"there are {Trashloot.Count} Trashloot items");
                if (player == null)
                {
                    return loot;
                }

                int killedcon = (int)player.GetConLevel(mob);

                //grey con dont drop loot
                if (killedcon <= -3)
                {
                    return loot;
                }

                int chance = 20;
                if (killedcon == -2) //green
                {
                    chance = 10;
                }

                switch (killedcon)
                {
                    case -2: //green
                        chance = 20;
                        break;
                    case -1: //blue
                        chance = 25;
                        break;
                    case 0: //yellow
                        chance = 35;
                        break;
                    case 1: //orange
                        chance = 50;
                        break;
                    case 2: //red
                        chance = 75;
                        break;
                    case 3: //purp
                        chance = 100;
                        break;
                }
                if (killer.Level <= 3)
                {
                    chance += 50;
                }
                else if (killer.Level <= 5)
                {
                    chance += 20;
                }

                Console.WriteLine($"{chance} chance to drop");
                if (!Util.Chance(chance))
                    return loot;

                int itemBonus = 0;

                Trashloot trashloot = null;
                switch (mob.BodyType)
                {
                    case (ushort)NpcTemplateMgr.eBodyType.Humanoid:
                        trashloot = Table.Where(t => t.MobBodyType == "Human").FirstOrDefault();
                        break;
                    case (ushort)NpcTemplateMgr.eBodyType.Giant:
                        trashloot = Table.Where(t => t.MobBodyType == "Giant").FirstOrDefault();
                        break;
                    case (ushort)NpcTemplateMgr.eBodyType.Undead:
                        trashloot = Table.Where(t => t.MobBodyType == "Undead").FirstOrDefault();
                        break;
                    case (ushort)NpcTemplateMgr.eBodyType.Demon:
                        trashloot = Table.Where(t => t.MobBodyType == "Demon").FirstOrDefault();
                        break;
                    case (ushort)NpcTemplateMgr.eBodyType.Reptile:
                        trashloot = Table.Where(t => t.MobBodyType == "Reptile").FirstOrDefault();
                        break;
                    case (ushort)NpcTemplateMgr.eBodyType.Animal:
                        trashloot = Table.Where(t => t.MobBodyType == "Animal").FirstOrDefault();
                        break;
                    case (ushort)NpcTemplateMgr.eBodyType.Plant:
                        trashloot = Table.Where(t => t.MobBodyType == "Plant").FirstOrDefault();
                        break;
                    case (ushort)NpcTemplateMgr.eBodyType.Elemental:
                        trashloot = Table.Where(t => t.MobBodyType == "Elemental").FirstOrDefault();
                        break;
                    case (ushort)NpcTemplateMgr.eBodyType.Magical:
                        trashloot = Table.Where(t => t.MobBodyType == "Magical").FirstOrDefault();
                        break;
                    case (ushort)NpcTemplateMgr.eBodyType.Dragon:
                        trashloot = Table.Where(t => t.MobBodyType == "Dragon").FirstOrDefault();
                        break;
                    case (ushort)NpcTemplateMgr.eBodyType.Insect:
                        trashloot = Table.Where(t => t.MobBodyType == "Insect").FirstOrDefault();
                        break;
                }
                if (trashloot == null || trashloot.LootTable.Count == 0)
                {
                    player.Out.SendMessage(
                        $"{mob.BodyType.ToString()} trashloot not setup properly",
                        PacketHandler.eChatType.CT_Advise,
                        PacketHandler.eChatLoc.CL_ChatWindow
                    );
                    log.Error($"{mob.BodyType.ToString()} trashloot not setup properly");
                    return loot;
                }
                string idnb = trashloot.LootTable
                    .OrderBy(a => System.Guid.NewGuid().ToString())
                    .FirstOrDefault()
                    .Item2;

                ItemTemplate item = Trashloot.Where(A => A.Id_nb == idnb).FirstOrDefault();
                if (item == null)
                {
                    log.Error($"Trashloot item null for body type {mob.BodyType}");
                    return loot;
                }
                loot.AddFixed(item, 1);
            }
            catch
            {
                return loot;
            }

            return loot;
        }
    }
}
