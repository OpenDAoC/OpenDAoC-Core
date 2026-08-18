using DOL.AI.Brain;
using System;
using System.Collections.Generic;
using DOL.Database;
using DOL.Events;
using DOL.GS.API;
using DOL.GS.SalvageCalc;
using DOL.GS.Scripts;
using log4net;
using System.Reflection;
using System.IO;

namespace DOL.GS
{
    public class Trashloot
    {
        public string MobBodyType { get; set; }
        public List<(string, string)> LootTable { get; set; }
    }

    public class SalvageInfoData
    {
        public int ItemLevel
        {
            get;
            set;
        }
        public int Realm
        {
            get;
            set;
        }

        public int CraftSkillType
        {
            get;
            set;
        }

        public string MaterialName
        {
            get;
            set;
        }

        public int MaterialCount
        {
            get;
            set;
        }

        public SalvageInfoData(int lvl, int realm, int craftType, string material, int count, string baseItem)
        {
            ItemLevel = lvl;
            Realm = realm;
            CraftSkillType = craftType;
            MaterialName = material;
            MaterialCount = count;
        }
    }


    public class TrashlootLootGen : LootGeneratorBase
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);
        private const double TrashlootMaterialPriceMultiplier = 1.5;
        private const double TrashlootDropRateMultiplier = 1.0 / 3.0;
        private static readonly Dictionary<string, DbItemTemplate> TrashlootById = new Dictionary<string, DbItemTemplate>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<int, List<string>> TrashlootIdsByTier = new Dictionary<int, List<string>>();

        public static Dictionary<string, int> TrashlootTier = new Dictionary<string, int>()
        {
            { "dbe_70333", 10 },
            { "dbe_286109", 9 },
            { "dbe_897150", 8 },
            { "dbe_175068", 7 },
            { "dbe_446457", 6 },
            { "dbe_597681", 5 },
            { "dbe_805694", 4 },
            { "dbe_693103", 3 },
            { "dbe_123500", 2 },
            { "dbe_418908", 1 },
            { "dbe_589195", 10 },
            { "dbe_742532", 9 },
            { "dbe_768506", 8 },
            { "dbe_579090", 7 },
            { "dbe_146511", 6 },
            { "dbe_60812", 5 },
            { "dbe_700701", 4 },
            { "dbe_715777", 3 },
            { "dbe_727928", 10 },
            { "dbe_567398", 9 },
            { "dbe_738628", 8 },
            { "dbe_384824", 7 },
            { "dbe_242075", 6 },
            { "dbe_46718", 5 },
            { "dbe_359699", 4 },
            { "dbe_926292", 3 },
            { "dbe_90274", 2 },
            { "dbe_730763", 1 },
            { "dbe_389344", 10 },
            { "dbe_182868", 9 },
            { "dbe_972077", 10 },
            { "dbe_884259", 9 },
            { "dbe_458918", 8 },
            { "dbe_523150", 7 },
            { "dbe_953244", 6 },
            { "dbe_766361", 5 },
            { "dbe_7600", 4 },
            { "dbe_403660", 3 },
            { "dbe_17736", 2 },
            { "dbe_72430", 1 },
            { "dbe_142358", 10 },
            { "dbe_209073", 9 },
            { "dbe_71972", 8 },
            { "dbe_138971", 7 },
            { "dbe_397596", 6 },
            { "dbe_946325", 5 },
            { "dbe_224264", 4 },
            { "dbe_957924", 3 },
            { "dbe_853323", 2 },
            { "dbe_284759", 1 },
            { "dbe_744820", 10 },
            { "dbe_562730", 10 },
            { "dbe_402282", 9 },
            { "dbe_714006", 8 },
            { "dbe_721316", 7 },
            { "dbe_499112", 6 },
            { "dbe_38841", 5 },
            { "dbe_329791", 4 },
            { "dbe_254398", 3 },
            { "dbe_137081", 2 },
            { "dbe_423622", 1 },
            { "dbe_582732", 10 },
            { "dbe_53624", 9 },
            { "dbe_595604", 8 },
            { "dbe_132562", 7 },
            { "dbe_957420", 6 },
            { "dbe_258534", 5 },
            { "dbe_867154", 4 },
            { "dbe_847487", 3 },
            { "dbe_326415", 2 },
            { "dbe_976178", 1 },
            { "dbe_726872", 10 },
            { "dbe_886044", 9 },
            { "dbe_475545", 8 },
            { "dbe_512388", 7 },
            { "dbe_467390", 6 },
            { "dbe_792189", 5 },
            { "dbe_904050", 4 },
            { "dbe_191513", 3 },
            { "dbe_611321", 2 },
            { "dbe_172037", 1 },
            { "dbe_879253", 10 },
            { "dbe_539009", 9 },
            { "dbe_839920", 8 },
            { "dbe_671225", 7 },
            { "dbe_990399", 6 },
            { "dbe_69180", 5 },
            { "dbe_38293", 4 },
            { "dbe_205448", 3 },
            { "dbe_815980", 2 },
            { "dbe_990758", 1 },
            { "dbe_646058", 10 },
            { "dbe_921833", 9 },
            { "dbe_36666", 8 },
            { "dbe_639533", 7 },
            { "dbe_862545", 6 },
            { "dbe_306537", 5 },
            { "dbe_306145", 4 },
            { "dbe_953271", 3 },
            { "dbe_904567", 2 },
            { "dbe_399573", 1 },
            { "dbe_538193", 10 },
            { "dbe_91643", 9 },
            { "dbe_197031", 8 },
            { "dbe_319823", 7 },
            { "dbe_745487", 6 },
            { "dbe_875335", 5 },
            { "dbe_399721", 4 },
            { "dbe_556013", 3 },

            /*

            //leather
            { "scrap of skin", 10 },
            { "tattered backpack", 9 },
            { "rabbit foot", 8 },
            { "worn baldric", 7 },
            { "rotting human hand", 6 },
            { "severed human leg", 5 },
            { "torn wing", 4 },
            { "scarred paw", 3 },
            { "sliced tail", 2 },
            { "chopped toe", 1 },
            { "torn ear", 10 },
            { "sliced ear", 9 },
            { "reptile scales", 8 },
            { "bark skin", 7 },
            { "animal pelt", 6 },
            { "decomposing head", 5 },
            { "small fish", 4 },
            { "large fish", 3 },

            //cloth squares
            { "dried dandelion", 10 },
            { "forget-me-not", 9 },
            { "wilted poppy", 8 },
            { "four leaf clover", 7 },
            { "tattered rope", 6 },
            { "spool of wire", 5 },
            { "worn bag", 4 },  
            { "wild herbs", 3 },
            { "patch of hair", 2 },
            { "scrap of cloth", 1 },
            { "silken thread", 10 },
            { "fresh mushroom", 9 },

            //wooden
            { "entangled vine",  10 },
            { "twig bundle",  9 },
            { "scroll tube",  8 },
            { "wooden box",  7 },
            { "charred torch",  6 },
            { "humanoid figurine",  5 },
            { "animal figurine",  4 },
            { "old wand",  3 },
            { "used plate",  2 },
            { "old cask",  1 },
            { "rotting branch",  10 },
            { "old root",  9 },
            { "broken splinter",  8 },
            { "wooden dice",  7 },
            { "empty dye pot",  6 },
            { "hardwood chest",  5 },
            { "small basket",  4 },
            { "driftwood totem",  3 },
            { "scribbled note",  2 },
            { "dusty scroll",  1 },
            { "timeworn book", 10 },

            //metal
            { "silver coin", 10},
              { "brass coin", 9 },
              { "decorated brooch", 8 },
              { "fishing hooks", 7 },
              { "can of bait", 6 },
              { "golden key", 5 },
              { "silver key", 4 },
              { "bronze key", 3 },
              { "drinking horn", 2 },
              { "polished mirror", 1 },
              { "pile of old coins", 10 },
              { "golden earring", 9 },
              { "silver earring", 8 },
              { "rusted animal trap", 7 },
              { "chitin leg tip", 6 },
              { "broken tusk", 5 },
              { "damaged hoof", 4 },
              { "dented carapace", 3 },
              { "thick carapace", 2 },
              { "red spinel", 1 },
              { "amber nugget", 10 },
              { "heliodor", 9 },
              { "green emerald", 8 },
              { "turquoise", 7 },
              { "lapis lazuli", 6 },
              { "cat eyes opal", 5 },
              { "purple amethyst", 4 },
              { "rough diamond", 3 },
              { "black opal", 2 },
              { "yellow tourmaline", 1 },
              { "azurite", 10 },
              { "topaz", 9 },
              { "yellow topaz", 8 },
              { "black diamond", 7 },
              { "onyx", 6 },
              { "obsidian", 5 },
              { "moonstone", 4 },
              { "jade", 3 },
              { "green tourmaline", 2 },
              { "chrysoprase", 1 },
              { "malachite", 10 },
              { "aventurine", 9 },
              { "violet diamond", 8 },
              { "red diamond", 7 },
              { "blood red ruby", 6 },
              { "polished onyx", 5 },
              { "pearl", 4 },
              { "cat eyes apatite", 3 },
              { "water opal", 2 },
              { "peridot", 1 },
              { "kornerupine", 10 },
              { "alexandrite", 9 },
              { "carnelian", 8 },
              { "rhodolite", 7 },
              { "kunzite", 6 },
              { "chrome diopside", 5 },
              { "sphene", 4 },
              { "zircon", 3 }*/
        };

        //no longer used
        public static List<SalvageInfoData> SalvageInfo = new List<SalvageInfoData>()
        {
            new SalvageInfoData(51, 3, 6, "arcanite_metal_bars", 2, "Spell_Marked_Osnadurtha_Wreath"),
            new SalvageInfoData(51, 3, 8, "silksteel_cloth_squares", 9, "Malevolent_Darkspire_Velvet_Cap"),
            new SalvageInfoData(51, 1, 6, "arcanium_metal_bars", 2, "Sigil_Gilded_Plate_Crown"),
            new SalvageInfoData(51, 1, 7, "tempered_leather_squares", 9, "sigil_bound_jester_hat"),
            new SalvageInfoData(51, 3, 7, "tempered_leather_squares", 9, "embroidered_antlered_helm"),
            new SalvageInfoData(51, 2, 6, "arcanium_metal_bars", 2, "Arcanium_Molten_Hephaestian_Helm"),
            new SalvageInfoData(51, 2, 7, "arcanium_metal_bars", 2, "Arcanium_Forged_Circlet_of_Sutekh"),
            new SalvageInfoData(51, 1, 8, "silksteel_cloth_squares", 9, "sigil_stitched_jester_hat"),
            new SalvageInfoData(51, 2, 8, "silksteel_cloth_squares", 9, "Rune_Riddled_Padded_Circlet"),
            new SalvageInfoData(50, 3, 6, "arcanite_metal_bars", 2, "Black_Crystal_Fairy_Crown"),
            new SalvageInfoData(50, 3, 7, "tempered_leather_squares", 9, "Midnight Marauder Helm"),
            new SalvageInfoData(50, 1, 8, "silksteel_cloth_squares", 9, "Cursed_Crypt_Cap"),
            new SalvageInfoData(50, 3, 8, "silksteel_cloth_squares", 9, "Brilliant_Fulginous_Tiara"),
            new SalvageInfoData(50, 1, 7, "tempered_leather_squares", 9, "Royal_Assassins_Crown"),
            new SalvageInfoData(50, 2, 8, "silksteel_cloth_squares", 9, "Circlet_of_the_Kobold_Recluse"),
            new SalvageInfoData(50, 2, 7, "arcanium_metal_bars", 2, "Dire Ice Queen Crown"),
            new SalvageInfoData(50, 2, 6, "arcanium_metal_bars", 2, "BT_Whispering_Grove Helm576"),
            new SalvageInfoData(50, 1, 6, "arcanium_metal_bars", 2, "hollowtelamonhead"),
            new SalvageInfoData(49, 1, 7, "tempered_leather_squares", 9, "Exquisite_Atramentous_Bile_Helm"),
            new SalvageInfoData(49, 3, 6, "arcanite_metal_bars", 2, "exquisitedespoiledabysmalcoifhib"),
            new SalvageInfoData(49, 1, 8, "silksteel_cloth_squares", 9, "exquisite_silken_mindtorn_cap"),
            new SalvageInfoData(49, 3, 7, "tempered_leather_squares", 9, "Exquisite_Infernal_Torment_Helm3"),
            new SalvageInfoData(49, 1, 6, "arcanium_metal_bars", 2, "Polished Coif of Eldspar"),
            new SalvageInfoData(49, 2, 7, "tempered_leather_squares", 9, "Exquisite_Atramentous_Brigand_Helm"),
            new SalvageInfoData(49, 3, 8, "silksteel_cloth_squares", 9, "Exquisite_Arboreal_Gossamer_Cap"),
            new SalvageInfoData(49, 2, 8, "silksteel_cloth_squares", 9, "Exquisite_Tainted_Infernal_Cap"),
            new SalvageInfoData(49, 2, 6, "arcanium_metal_bars", 2, "2_Exquisite_Corrupted_Abysmal_Helm"),
            new SalvageInfoData(48, 2, 8, "wyvernskin_cloth_squares", 9, "Rotodjurs_Cap"),
            new SalvageInfoData(48, 2, 6, "netherium_metal_bars", 2, "Black_Golden-Embossed_Hood"),
            new SalvageInfoData(48, 2, 7, "netherium_metal_bars", 2, "Wulfen_Gibbous_Crown"),
            new SalvageInfoData(48, 3, 8, "wyvernskin_cloth_squares", 9, "White_Crystal_Fairy_Crown"),
            new SalvageInfoData(48, 3, 6, "petrified_strips", 2, "Mystical Moonglade Helm"),
            new SalvageInfoData(48, 1, 6, "netherium_metal_bars", 2, "Ilmenite_Laced_Chain_Coif"),
            new SalvageInfoData(48, 1, 8, "wyvernskin_cloth_squares", 9, "Granite_Seer's_Cap_of_the_Mind"),
            new SalvageInfoData(48, 1, 7, "eldritch_leather_squares", 9, "tempered_siluric_helm"),
            new SalvageInfoData(48, 3, 7, "eldritch_leather_squares", 9, "tempered_cruaigh_helm3"),
            new SalvageInfoData(47, 1, 8, "wyvernskin_cloth_squares", 9, "Superior_Gossamer_Dissident_Cap"),
            new SalvageInfoData(47, 1, 6, "netherium_metal_bars", 2, "Superior_Abyssal_Shadow_Coif"),
            new SalvageInfoData(47, 3, 6, "netherite_metal_bars", 2, "Fortifying_Spiked_Wreath"),
            new SalvageInfoData(47, 2, 7, "eldritch_leather_squares", 9, "tempered_svarlaedar_cap2"),
            new SalvageInfoData(47, 3, 8, "wyvernskin_cloth_squares", 9, "Superior_Entrancing_Shimmering_Cap"),
            new SalvageInfoData(47, 2, 6, "netherium_metal_bars", 2, "superior_forsaken_daemonforged_helm"),
            new SalvageInfoData(47, 1, 7, "eldritch_leather_squares", 9, "Superior_Demonic_Turmoil_Helm"),
            new SalvageInfoData(47, 2, 8, "wyvernskin_cloth_squares", 9, "Superior_Corrupted_Spirit-torn_Cap"),
            new SalvageInfoData(47, 3, 7, "eldritch_leather_squares", 9, "Imbued_Unseelie_Helm"),
            new SalvageInfoData(46, 3, 8, "wyvernskin_cloth_squares", 9, "wyvernskin_superior_woven_wreath3"),
            new SalvageInfoData(46, 3, 7, "eldritch_leather_squares", 9, "eldritch_padded_cruaigh_helm3"),
            new SalvageInfoData(46, 1, 7, "netherium_metal_bars", 2, "netherium_superior_sturdy_jester_hat"),
            new SalvageInfoData(46, 3, 6, "petrified_strips", 2, "petrified_superior_encrusted_ivy_wreath3"),
            new SalvageInfoData(46, 1, 8, "wyvernskin_cloth_squares", 9, "wyvernskin_superior_quilted_steeple_hat"),
            new SalvageInfoData(46, 2, 8, "wyvernskin_cloth_squares", 9, "wyvernskin_thick_padded_cap2"),
            new SalvageInfoData(46, 1, 6, "netherium_metal_bars", 2, "netherium_superior_stout_jester_hat"),
            new SalvageInfoData(46, 2, 6, "netherium_metal_bars", 2, "netherium_heavy_starkakedja_helm2"),
            new SalvageInfoData(46, 2, 7, "netherium_metal_bars", 2, "netherium_heavy_starkaskodd_helm2"),
            new SalvageInfoData(45, 1, 7, "eldritch_leather_squares", 9, "Shimmering_Helm_of_the_Ghostly_Light"),
            new SalvageInfoData(45, 2, 8, "wyvernskin_cloth_squares", 9, "silksteel_padded_cap2"),
            new SalvageInfoData(45, 1, 8, "wyvernskin_cloth_squares", 9, "Shimmering_Ancient_Ebony_Cap"),
            new SalvageInfoData(45, 2, 7, "eldritch_leather_squares", 9, "tempered_mjuklaedar_cap2"),
            new SalvageInfoData(45, 3, 6, "netherite_metal_bars", 2, "Loyalist_Scalemail_Coif"),
            new SalvageInfoData(45, 3, 8, "wyvernskin_cloth_squares", 9, "Spellbound_Cobalt_Helm_hib"),
            new SalvageInfoData(45, 2, 6, "netherium_metal_bars", 2, "Shimmering_Shrunken_Orm_Skull"),
            new SalvageInfoData(45, 3, 7, "eldritch_leather_squares", 9, "Spellbound_Cobalt_Helm_Reinforce_hib"),
            new SalvageInfoData(45, 1, 6, "netherium_metal_bars", 2, "Ircon Bound Chain Coif"),
            new SalvageInfoData(44, 1, 7, "asterite_metal_bars", 2, "Luminous_Stonecrush_Helm"),
            new SalvageInfoData(44, 2, 8, "nightshade_cloth_squares", 9, "2_SCoT_Cap"),
            new SalvageInfoData(44, 2, 6, "asterite_metal_bars", 2, "Jet_Bloodletter`s_Helm"),
            new SalvageInfoData(44, 1, 6, "asterite_metal_bars", 2, "Shimmering_Corrupt_Greatheart_Coif"),
            new SalvageInfoData(44, 3, 7, "runed_leather_squares", 9, "Shimmering_Ghostly_Truesilver_Helm"),
            new SalvageInfoData(44, 3, 6, "diamond_metal_bars", 2, "Shimmering_Silverhand_Truemail_Coif"),
            new SalvageInfoData(44, 3, 8, "nightshade_cloth_squares", 9, "Diabolical_Fomorian_Cap"),
            new SalvageInfoData(43, 3, 6, "diamond_metal_bars", 2, "netherite_osnadurtha_coif3"),
            new SalvageInfoData(43, 1, 8, "nightshade_cloth_squares", 9, "helmoftheseveredsoul"),
            new SalvageInfoData(43, 2, 6, "asterite_metal_bars", 2, "netherium_starkakedja_helm2"),
            new SalvageInfoData(43, 3, 8, "nightshade_cloth_squares", 9, "Shimmering_Odyllic_Cap"),
            new SalvageInfoData(43, 2, 7, "runed_leather_squares", 9, "eldritch_starklaedar_cap2"),
            new SalvageInfoData(43, 1, 6, "asterite_metal_bars", 2, "Chitin_Scaled_Circlet"),
            new SalvageInfoData(43, 1, 7, "asterite_metal_bars", 2, "netherium_lamellar_helm"),
            new SalvageInfoData(43, 3, 7, "runed_leather_squares", 9, "eldritch_cruaigh_helm3"),
            new SalvageInfoData(42, 3, 6, "chitin_strips", 2, "Shimmering_Reinforced_Truemail_Helm"),
            new SalvageInfoData(42, 1, 7, "runed_leather_squares", 9, "Fervent_Runed_Coral_Helm"),
            new SalvageInfoData(42, 2, 7, "runed_leather_squares", 9, "eldritch_svarlaedar_cap2"),
            new SalvageInfoData(42, 1, 6, "asterite_metal_bars", 2, "Scarlet_Coif_of_the_Covetous"),
            new SalvageInfoData(42, 3, 7, "runed_leather_squares", 9, "eldritch_constaic_helm3"),
            new SalvageInfoData(42, 3, 8, "nightshade_cloth_squares", 9, "BT_Shadowweave_Cowl660"),
            new SalvageInfoData(42, 2, 6, "asterite_metal_bars", 2, "netherium_svarkedja_helm2"),
            new SalvageInfoData(41, 1, 7, "runed_leather_squares", 9, "runed_superior_suede_woodsmans_cap"),
            new SalvageInfoData(41, 2, 6, "asterite_metal_bars", 2, "asterite_heavy_starkakedja_helm2"),
            new SalvageInfoData(41, 3, 8, "nightshade_cloth_squares", 9, "nightshade_thick_woven_cap3"),
            new SalvageInfoData(41, 1, 8, "nightshade_cloth_squares", 9, "nightshade_superior_quilted_steeple_hat"),
            new SalvageInfoData(41, 1, 6, "asterite_metal_bars", 2, "asterium_superior_stout_tarboosh"),
            new SalvageInfoData(41, 2, 8, "nightshade_cloth_squares", 9, "nightshade_superior_padded_circlet2"),
            new SalvageInfoData(41, 2, 7, "runed_leather_squares", 9, "runed_superior_suede_circlet2"),
            new SalvageInfoData(41, 3, 7, "runed_leather_squares", 9, "runed_superior_suede_antlered_helm"),
            new SalvageInfoData(41, 3, 6, "diamond_metal_bars", 2, "diamond_superior_mistletoe_spiked_wreath3"),
            new SalvageInfoData(40, 1, 6, "asterite_metal_bars", 2, "Energybender_Plate_Half-helm"),
            new SalvageInfoData(40, 3, 6, "diamond_metal_bars", 2, "netherite_cruanach_coif3"),
            new SalvageInfoData(40, 1, 7, "runed_leather_squares", 9, "Luminous_Bodystrike_Speedy_Runed_Coral_Helm"),
            new SalvageInfoData(40, 2, 6, "asterite_metal_bars", 2, "Charismatic_Hagbui_Coif"),
            new SalvageInfoData(40, 3, 7, "runed_leather_squares", 9, "eldritch_brea_helm3"),
            new SalvageInfoData(40, 2, 8, "nightshade_cloth_squares", 9, "Brilliant_Ageless_Luminary_Cap"),
            new SalvageInfoData(40, 3, 8, "nightshade_cloth_squares", 9, "Luminous_Sun-Bleached_Cap"),
            new SalvageInfoData(40, 1, 8, "nightshade_cloth_squares", 9, "Cap_of_Delusional_Power"),
            new SalvageInfoData(40, 2, 7, "asterite_metal_bars", 2, "netherium_stelskodd_helm2"),
            new SalvageInfoData(39, 1, 8, "seamist_cloth_squares", 18, "draftycap"),
            new SalvageInfoData(39, 1, 6, "adamantium_metal_bars", 5, "Protector's_Mail_Coif"),
            new SalvageInfoData(39, 3, 6, "coral_strips", 5, "BT_Tideborne_Crown589"),
            new SalvageInfoData(39, 1, 7, "imbued_leather_squares", 18, "Bounder_Fur_Helmet"),
            new SalvageInfoData(38, 3, 6, "sapphire_metal_bars", 5, "diamond_osnadurtha_coif3"),
            new SalvageInfoData(38, 1, 7, "adamantium_metal_bars", 5, "asterite_lamellar_helm"),
            new SalvageInfoData(38, 3, 8, "seamist_cloth_squares", 18, "Enslaved Spellbinder Cap"),
            new SalvageInfoData(38, 2, 7, "imbued_leather_squares", 18, "Braided_Silksteel_Helm"),
            new SalvageInfoData(38, 1, 8, "seamist_cloth_squares", 18, "helmoftheunjust"),
            new SalvageInfoData(38, 1, 6, "adamantium_metal_bars", 5, "Luminous_Seething_Death_Helm"),
            new SalvageInfoData(38, 2, 8, "seamist_cloth_squares", 18, "Lustrous_Woven_Silksteel_Cap"),
            new SalvageInfoData(38, 2, 6, "adamantium_metal_bars", 5, "asterite_starkakedja_helm2"),
            new SalvageInfoData(38, 3, 7, "imbued_leather_squares", 18, "runed_cruaigh_helm3"),
            new SalvageInfoData(37, 3, 7, "imbued_leather_squares", 18, "runed_constaic_helm3"),
            new SalvageInfoData(37, 1, 6, "adamantium_metal_bars", 5, "asterite_full_helm"),
            new SalvageInfoData(37, 3, 6, "sapphire_metal_bars", 5, "diamond_daingean_coif3"),
            new SalvageInfoData(37, 2, 8, "seamist_cloth_squares", 18, "Lustrous_Muddied_Frog_Skin_Cap"),
            new SalvageInfoData(37, 2, 7, "imbued_leather_squares", 18, "runed_svarlaedar_cap2"),
            new SalvageInfoData(37, 2, 6, "adamantium_metal_bars", 5, "asterite_svarkedja_helm2"),
            new SalvageInfoData(36, 2, 7, "adamantium_metal_bars", 5, "adamantium_superior_spiked_circlet2"),
            new SalvageInfoData(36, 1, 8, "seamist_cloth_squares", 18, "seamist_superior_quilted_jester_hat"),
            new SalvageInfoData(36, 1, 7, "imbued_leather_squares", 18, "runed_cymric_helm"),
            new SalvageInfoData(36, 3, 7, "imbued_leather_squares", 18, "imbued_superior_suede_leaf_hat"),
            new SalvageInfoData(36, 2, 6, "adamantium_metal_bars", 5, "adamantium_superior_war_circlet2"),
            new SalvageInfoData(36, 1, 6, "adamantium_metal_bars", 5, "adamantium_superior_stout_tarboosh"),
            new SalvageInfoData(36, 2, 8, "seamist_cloth_squares", 18, "seamist_superior_padded_steeple_hat"),
            new SalvageInfoData(36, 3, 8, "seamist_cloth_squares", 18, "seamist_superior_woven_leaf_hat"),
            new SalvageInfoData(36, 3, 6, "sapphire_metal_bars", 5, "sapphire_improved_osnadurtha_cap3"),
            new SalvageInfoData(35, 3, 6, "sapphire_metal_bars", 5, "Ursine_Thralls_Coif"),
            new SalvageInfoData(35, 2, 6, "adamantium_metal_bars", 5, "Brilliant_Protector's_Pansarkedja_Helm"),
            new SalvageInfoData(35, 1, 8, "seamist_cloth_squares", 18, "nightshade_cloth_cap"),
            new SalvageInfoData(35, 1, 6, "adamantium_metal_bars", 5, "asterite_chain_coif"),
            new SalvageInfoData(35, 2, 7, "adamantium_metal_bars", 5, "Brilliant_Swathe_Cutter's_Stelskodd_Helm"),
            new SalvageInfoData(35, 3, 7, "imbued_leather_squares", 18, "Lustrous_Enslaved_Knave_Helm"),
            new SalvageInfoData(35, 2, 8, "seamist_cloth_squares", 18, "2_LL_Cap"),
            new SalvageInfoData(35, 1, 7, "imbued_leather_squares", 18, "runed_roman_helm"),
            new SalvageInfoData(35, 3, 8, "seamist_cloth_squares", 18, "nightshade_woven_cap3"),
            new SalvageInfoData(34, 2, 6, "mithril_metal_bars", 5, "Exceptional_Forsaken_Avernal_Helm"),
            new SalvageInfoData(34, 1, 7, "embossed_leather_squares", 18, "Exceptional_Eternal_Brigand_Helm"),
            new SalvageInfoData(34, 3, 6, "carbide_metal_bars", 5, "BT_Ollipheists_Serpenthelm431"),
            new SalvageInfoData(34, 2, 7, "embossed_leather_squares", 18, "BT_Valkars_Gaze388"),
            new SalvageInfoData(34, 2, 8, "sylvan_cloth_squares", 18, "Exceptional_Corrupted_Soultorn_Cap"),
            new SalvageInfoData(34, 1, 6, "mithril_metal_bars", 5, "Arawnite_Coif"),
            new SalvageInfoData(34, 1, 8, "sylvan_cloth_squares", 18, "Exceptional_Shimmering_Fyr_Cap"),
            new SalvageInfoData(34, 3, 8, "sylvan_cloth_squares", 18, "Exceptional_Ethereal_Silken_Cap"),
            new SalvageInfoData(33, 2, 7, "embossed_leather_squares", 18, "imbued_starklaedar_cap2"),
            new SalvageInfoData(33, 1, 7, "mithril_metal_bars", 5, "Exceptional_Dismal_Tidings_Helm"),
            new SalvageInfoData(33, 3, 7, "embossed_leather_squares", 18, "imbued_cruaigh_helm3"),
            new SalvageInfoData(33, 1, 8, "sylvan_cloth_squares", 18, "adribard_sentinels_cap"),
            new SalvageInfoData(33, 3, 8, "sylvan_cloth_squares", 18, "Bright_Deamhan_Circlet_of_Agility"),
            new SalvageInfoData(33, 2, 6, "mithril_metal_bars", 5, "2_SFCS_Coif"),
            new SalvageInfoData(33, 3, 6, "carbide_metal_bars", 5, "sapphire_osnadurtha_coif3"),
            new SalvageInfoData(33, 1, 6, "mithril_metal_bars", 5, "Exceptional_Corrupted_Avernal_Helm"),
            new SalvageInfoData(32, 3, 6, "amber_strips", 5, "Faded_Spiderweave_Helm"),
            new SalvageInfoData(32, 2, 7, "embossed_leather_squares", 18, "imbued_svarlaedar_cap2"),
            new SalvageInfoData(32, 2, 6, "mithril_metal_bars", 5, "adamantium_svarkedja_helm2"),
            new SalvageInfoData(32, 1, 7, "mithril_metal_bars", 5, "Glowing_Honed_Lamellar_Helm"),
            new SalvageInfoData(32, 1, 6, "mithril_metal_bars", 5, "adamantium_full_helm"),
            new SalvageInfoData(32, 3, 8, "sylvan_cloth_squares", 18, "Spider_Keeper's_Cap"),
            new SalvageInfoData(32, 3, 7, "embossed_leather_squares", 18, "imbued_constaic_helm3"),
            new SalvageInfoData(31, 3, 7, "embossed_leather_squares", 18, "embossed_padded_cruaigh_helm3"),
            new SalvageInfoData(31, 3, 8, "sylvan_cloth_squares", 18, "sylvan_superior_woven_antlered_helm"),
            new SalvageInfoData(31, 1, 7, "mithril_metal_bars", 5, "mithril_superior_sturdy_tarboosh"),
            new SalvageInfoData(31, 2, 8, "sylvan_cloth_squares", 18, "sylvan_thick_padded_cap2"),
            new SalvageInfoData(31, 1, 6, "mithril_metal_bars", 5, "mithril_superior_hefty_woodsmans_cap"),
            new SalvageInfoData(31, 1, 8, "sylvan_cloth_squares", 18, "sylvan_superior_quilted_crown"),
            new SalvageInfoData(31, 2, 7, "embossed_leather_squares", 18, "embossed_padded_starklaedar_helm2"),
            new SalvageInfoData(31, 3, 6, "carbide_metal_bars", 5, "BT_Lethean_Visage983"),
            new SalvageInfoData(31, 2, 6, "mithril_metal_bars", 5, "mithril_superior_war_circlet2"),
            new SalvageInfoData(30, 1, 6, "mithril_metal_bars", 5, "Foul_Helm"),
            new SalvageInfoData(30, 1, 7, "embossed_leather_squares", 18, "imbued_roman_helm"),
            new SalvageInfoData(30, 3, 8, "sylvan_cloth_squares", 18, "Lustrous_Crude_Silk_Cap"),
            new SalvageInfoData(30, 2, 7, "mithril_metal_bars", 5, "adamantium_stelskodd_helm2"),
            new SalvageInfoData(30, 2, 8, "sylvan_cloth_squares", 18, "Grizzled_Bear_Fur_Cap"),
            new SalvageInfoData(30, 3, 7, "embossed_leather_squares", 18, "imbued_brea_helm3"),
            new SalvageInfoData(30, 3, 6, "amber_strips", 5, "coral_tacuil_helm3"),
            new SalvageInfoData(30, 1, 8, "sylvan_cloth_squares", 18, "seamist_cloth_cap"),
            new SalvageInfoData(30, 2, 6, "mithril_metal_bars", 5, "adamantium_pansarkedja_helm2"),
            new SalvageInfoData(29, 3, 6, "cobalt_metal_bars", 5, "carbide_osnadurtha_coif"),
            new SalvageInfoData(29, 1, 6, "fine_alloy_metal_bars", 5, "Foul_Helm_of_the_Fallen"),
            new SalvageInfoData(29, 1, 7, "rigid_leather_squares", 18, "Tattered_Moldy_Goblin_Helm"),
            new SalvageInfoData(29, 2, 6, "fine_alloy_metal_bars", 5, "mithril_starkakedja_helm2"),
            new SalvageInfoData(29, 2, 8, "gossamer_cloth_squares", 18, "Glowing_Energybender_Padded_Cap"),
            new SalvageInfoData(28, 2, 7, "rigid_leather_squares", 18, "embossed_starklaedar_cap2"),
            new SalvageInfoData(28, 1, 6, "fine_alloy_metal_bars", 5, "mithril_light_war_crown"),
            new SalvageInfoData(28, 1, 7, "rigid_leather_squares", 18, "embossed_suede_crown"),
            new SalvageInfoData(28, 1, 8, "gossamer_cloth_squares", 18, "sylvan_quilted_pointed_steeple_hat"),
            new SalvageInfoData(28, 3, 8, "gossamer_cloth_squares", 18, "sylvan_woven_pointed_steeple_hat"),
            new SalvageInfoData(28, 3, 7, "rigid_leather_squares", 18, "embossed_cruaigh_helm3"),
            new SalvageInfoData(28, 3, 6, "cobalt_metal_bars", 5, "BT_Shadowfire_Crown632"),
            new SalvageInfoData(28, 2, 8, "gossamer_cloth_squares", 18, "Vaporous_Crown"),
            new SalvageInfoData(28, 2, 6, "fine_alloy_metal_bars", 5, "amber_encrusted_ivy_wreath3"),
            new SalvageInfoData(27, 3, 8, "gossamer_cloth_squares", 18, "BT_Shadowveil_Cowl870"),
            new SalvageInfoData(27, 1, 6, "fine_alloy_metal_bars", 5, "mithril_full_helm2"),
            new SalvageInfoData(27, 2, 8, "gossamer_cloth_squares", 18, "Glowing_Blighted_Padded_Cap"),
            new SalvageInfoData(27, 3, 6, "cobalt_metal_bars", 5, "carbide_daingean_coif3"),
            new SalvageInfoData(27, 2, 7, "fine_alloy_metal_bars", 5, "Cave_Prowler's_Helm"),
            new SalvageInfoData(27, 1, 8, "gossamer_cloth_squares", 18, "Ifors_Headband"),
            new SalvageInfoData(27, 2, 6, "fine_alloy_metal_bars", 5, "mithril_svarkedja_helm2"),
            new SalvageInfoData(26, 3, 8, "gossamer_cloth_squares", 18, "gossamer_superior_woven_wreath3"),
            new SalvageInfoData(26, 1, 6, "fine_alloy_metal_bars", 5, "fine_alloy_superior_hefty_jester_hat"),
            new SalvageInfoData(26, 3, 6, "fossil_strips", 5, "amber_nadurtha_helm2"),
            new SalvageInfoData(26, 1, 8, "gossamer_cloth_squares", 18, "gossamer_superior_quilted_crown"),
            new SalvageInfoData(26, 2, 8, "gossamer_cloth_squares", 18, "gossamer_thick_padded_cap2"),
            new SalvageInfoData(26, 3, 7, "rigid_leather_squares", 18, "rigid_superior_suede_wreath3"),
            new SalvageInfoData(26, 1, 7, "fine_alloy_metal_bars", 5, "mithril_boned_helm"),
            new SalvageInfoData(26, 2, 7, "rigid_leather_squares", 18, "embossed_svarlaedar_helm"),
            new SalvageInfoData(26, 2, 6, "fine_alloy_metal_bars", 5, "fine_alloy_superior_war_circlet2"),
            new SalvageInfoData(25, 3, 6, "fossil_strips", 5, "BT_Gloomsteel_Visage783"),
            new SalvageInfoData(25, 3, 8, "gossamer_cloth_squares", 18, "sylvan_woven_cap2"),
            new SalvageInfoData(25, 1, 7, "fine_alloy_metal_bars", 5, "mithril_studded_helm"),
            new SalvageInfoData(25, 3, 7, "rigid_leather_squares", 18, "BT_Quillans_Gilded Crest565"),
            new SalvageInfoData(25, 1, 8, "gossamer_cloth_squares", 18, "Pain Delved Helm"),
            new SalvageInfoData(25, 2, 6, "fine_alloy_metal_bars", 5, "mithril_pansarkedja_helm2"),
            new SalvageInfoData(25, 2, 7, "fine_alloy_metal_bars", 5, "mithril_stelskodd_helm2"),
            new SalvageInfoData(25, 2, 8, "gossamer_cloth_squares", 18, "sylvan_padded_cap"),
            new SalvageInfoData(25, 1, 6, "fine_alloy_metal_bars", 5, "Ancient_Helmet"),
            new SalvageInfoData(24, 3, 6, "dolomite_metal_bars", 5, "cobalt_osnadurtha_coif"),
            new SalvageInfoData(24, 2, 6, "alloy_metal_bars", 5, "fine_alloy_starkakedja_helm2"),
            new SalvageInfoData(24, 3, 7, "hard_leather_squares", 18, "Earth_Crafted_Molded_Helm"),
            new SalvageInfoData(24, 1, 7, "hard_leather_squares", 18, "Observer's_Helm"),
            new SalvageInfoData(24, 3, 8, "silk_cloth_squares", 18, "BT_Aqua_Shockcap532"),
            new SalvageInfoData(24, 2, 8, "silk_cloth_squares", 18, "BT_Redhand_Crown17"),
            new SalvageInfoData(24, 1, 8, "silk_cloth_squares", 18, "Insurgent's_Cap"),
            new SalvageInfoData(23, 3, 8, "silk_cloth_squares", 18, "gossamer_woven_pointed_steeple_hat"),
            new SalvageInfoData(23, 2, 7, "hard_leather_squares", 18, "rigid_starklaedar_cap2"),
            new SalvageInfoData(23, 3, 7, "hard_leather_squares", 18, "rigid_cruaigh_helm"),
            new SalvageInfoData(23, 1, 6, "alloy_metal_bars", 5, "fine_alloy_fluted_helm"),
            new SalvageInfoData(23, 2, 8, "silk_cloth_squares", 18, "dbe_309178"),
            new SalvageInfoData(23, 2, 6, "alloy_metal_bars", 5, "cobalt_mistletoe_spiked_wreath3"),
            new SalvageInfoData(23, 1, 7, "hard_leather_squares", 18, "rigid_siluric_helm"),
            new SalvageInfoData(23, 3, 6, "shell_strips", 5, "BT_Venomous_Crest916"),
            new SalvageInfoData(23, 1, 8, "silk_cloth_squares", 18, "gossamer_quilted_crown"),
            new SalvageInfoData(22, 3, 6, "dolomite_metal_bars", 5, "cobalt_daingean_coif3"),
            new SalvageInfoData(22, 1, 8, "silk_cloth_squares", 18, "Insurgents_Cap"),
            new SalvageInfoData(22, 3, 8, "silk_cloth_squares", 18, "Crystalline_Shard_Cap"),
            new SalvageInfoData(22, 1, 7, "alloy_metal_bars", 5, "Shining_Hunter's_Helm"),
            new SalvageInfoData(22, 1, 6, "alloy_metal_bars", 5, "Fire-forged_Coif"),
            new SalvageInfoData(22, 2, 6, "alloy_metal_bars", 5, "fine_alloy_svarkedja_helm"),
            new SalvageInfoData(22, 2, 7, "hard_leather_squares", 18, "rigid_svarlaedar_cap2"),
            new SalvageInfoData(22, 3, 7, "hard_leather_squares", 18, "BT_Groveguard_Helm623"),
            new SalvageInfoData(21, 2, 8, "silk_cloth_squares", 18, "BT_Jordandes_Veil271"),
            new SalvageInfoData(21, 3, 6, "shell_strips", 5, "fossil_nadurtha_helm"),
            new SalvageInfoData(21, 3, 7, "hard_leather_squares", 18, "rigid_constaic_helm"),
            new SalvageInfoData(21, 1, 7, "hard_leather_squares", 18, "rigid_cymric_helm"),
            new SalvageInfoData(21, 2, 7, "alloy_metal_bars", 5, "BT_Glacial_Crest534"),
            new SalvageInfoData(21, 1, 6, "alloy_metal_bars", 5, "Dusk-Walker's_Coif"),
            new SalvageInfoData(21, 3, 8, "silk_cloth_squares", 18, "BT_Emberleaf_Crown224"),
            new SalvageInfoData(21, 2, 6, "alloy_metal_bars", 5, "Bloddarlig_Helm"),
            new SalvageInfoData(20, 3, 6, "dolomite_metal_bars", 5, "BT_Cragsteel_Crown408"),
            new SalvageInfoData(20, 1, 7, "alloy_metal_bars", 5, "Forester's_Helmet"),
            new SalvageInfoData(20, 2, 7, "hard_leather_squares", 18, "BT_Soulweave_Cowl573"),
            new SalvageInfoData(20, 3, 8, "silk_cloth_squares", 18, "BT_Crystalline_Veil718"),
            new SalvageInfoData(20, 1, 8, "silk_cloth_squares", 18, "gossamer_quilted_cap"),
            new SalvageInfoData(20, 3, 7, "hard_leather_squares", 18, "Gnawed_Leather_Helm"),
            new SalvageInfoData(20, 2, 8, "silk_cloth_squares", 18, "gossamer_padded_cap"),
            new SalvageInfoData(20, 2, 6, "alloy_metal_bars", 5, "fine_alloy_pansarkedja_helm"),
            new SalvageInfoData(20, 1, 6, "alloy_metal_bars", 5, "fine_alloy_chain_coif"),
            new SalvageInfoData(19, 3, 8, "brocade_cloth_squares", 18, "BT_Scuttleweave_Crown641"),
            new SalvageInfoData(19, 2, 6, "steel_metal_bars", 5, "alloy_starkakedja_helm"),
            new SalvageInfoData(19, 3, 6, "quartz_metal_bars", 5, "dolomite_osnadurtha_coif3"),
            new SalvageInfoData(19, 3, 7, "cured_leather_squares", 18, "BT_Hood_of Hughar28"),
            new SalvageInfoData(19, 2, 7, "steel_metal_bars", 5, "BT_Konungs_Pridehelm763"),
            new SalvageInfoData(18, 3, 6, "vine_strips", 5, "shell_cailiocht_helm3"),
            new SalvageInfoData(18, 3, 7, "cured_leather_squares", 18, "hard_suede_wreath"),
            new SalvageInfoData(18, 2, 6, "steel_metal_bars", 5, "shell_encrusted_ivy_wreath3"),
            new SalvageInfoData(18, 1, 7, "steel_metal_bars", 5, "alloy_spiked_crown"),
            new SalvageInfoData(18, 2, 8, "brocade_cloth_squares", 18, "silk_woven_wreath3"),
            new SalvageInfoData(18, 1, 8, "brocade_cloth_squares", 18, "silk_quilted_crown"),
            new SalvageInfoData(18, 3, 8, "brocade_cloth_squares", 18, "silk_woven_wreath"),
            new SalvageInfoData(18, 1, 6, "steel_metal_bars", 5, "Lion_Embossed_Full_Helm"),
            new SalvageInfoData(18, 2, 7, "cured_leather_squares", 18, "hard_suede_wreath3"),
            new SalvageInfoData(17, 2, 7, "steel_metal_bars", 5, "BT_Froststeel_Crown921"),
            new SalvageInfoData(17, 3, 6, "vine_strips", 5, "BT_Erius_Vanguard520"),
            new SalvageInfoData(17, 1, 6, "steel_metal_bars", 5, "alloy_mail_coif"),
            new SalvageInfoData(17, 2, 6, "steel_metal_bars", 5, "BT_Soulweave_Visage335"),
            new SalvageInfoData(17, 3, 8, "brocade_cloth_squares", 18, "BT_Whispering_Veil818"),
            new SalvageInfoData(17, 1, 7, "cured_leather_squares", 18, "Bright_Bladeblocker_Suede_Crown"),
            new SalvageInfoData(17, 2, 8, "brocade_cloth_squares", 18, "BT_Whispering_Veil729"),
            new SalvageInfoData(16, 1, 7, "cured_leather_squares", 18, "hard_cymric_helm"),
            new SalvageInfoData(16, 2, 8, "brocade_cloth_squares", 18, "BT_Spiderweave_Hood94"),
            new SalvageInfoData(16, 3, 7, "cured_leather_squares", 18, "hard_constaic_helm"),
            new SalvageInfoData(16, 2, 6, "steel_metal_bars", 5, "BT_Akis_Warhelm847"),
            new SalvageInfoData(16, 3, 6, "vine_strips", 5, "BT_Gurites_Vanguard271"),
            new SalvageInfoData(16, 2, 7, "steel_metal_bars", 5, "BT_Stormriders_Crest147"),
            new SalvageInfoData(16, 3, 8, "brocade_cloth_squares", 18, "BT_Oriks_Veil934"),
            new SalvageInfoData(16, 1, 6, "steel_metal_bars", 5, "Ghoul_Knight_Helm"),
            new SalvageInfoData(15, 3, 6, "vine_strips", 5, "BT_Soulcrusher_Helmet841"),
            new SalvageInfoData(15, 2, 7, "steel_metal_bars", 5, "alloy_stelskodd_helm"),
            new SalvageInfoData(15, 1, 7, "cured_leather_squares", 18, "hard_roman_leather_helm"),
            new SalvageInfoData(15, 1, 8, "brocade_cloth_squares", 18, "silk_cloth_cap"),
            new SalvageInfoData(15, 2, 8, "brocade_cloth_squares", 18, "BT_Regal_Veil297"),
            new SalvageInfoData(15, 1, 6, "steel_metal_bars", 5, "alloy_chain_coif"),
            new SalvageInfoData(15, 3, 7, "cured_leather_squares", 18, "BT_Muires_Warhelm473"),
            new SalvageInfoData(15, 2, 6, "steel_metal_bars", 5, "BT_Rathiscale_Helm312"),
            new SalvageInfoData(15, 3, 8, "brocade_cloth_squares", 18, "BT_Sheevras_Veil540"),
            new SalvageInfoData(14, 3, 8, "linen_cloth_squares", 18, "BT_Shadowweave_Crown462"),
            new SalvageInfoData(14, 3, 6, "ferrite_metal_bars", 5, "quartz_osnadurtha_coif"),
            new SalvageInfoData(14, 3, 7, "tanned_leather_squares", 18, "Noble's_Leather_Phantom_Helm"),
            new SalvageInfoData(14, 2, 7, "tanned_leather_squares", 18, "BT_Shadowbane_Cowl633"),
            new SalvageInfoData(14, 2, 6, "iron_metal_bars", 5, "steel_starkakedja_helm"),
            new SalvageInfoData(14, 2, 8, "linen_cloth_squares", 18, "BT_Bloodbane_Cowl56"),
            new SalvageInfoData(13, 1, 8, "linen_cloth_squares", 18, "brocade_quilted_crown"),
            new SalvageInfoData(13, 2, 8, "linen_cloth_squares", 18, "brocade_woven_pointed_steeple_hat3"),
            new SalvageInfoData(13, 1, 7, "tanned_leather_squares", 18, "cured_suede_crown"),
            new SalvageInfoData(13, 3, 7, "tanned_leather_squares", 18, "cured_cruaigh_helm3"),
            new SalvageInfoData(13, 2, 6, "iron_metal_bars", 5, "quartz_mistletoe_spiked_wreath3"),
            new SalvageInfoData(13, 3, 6, "ferrite_metal_bars", 5, "quartz_mistletoe_spiked_wreath"),
            new SalvageInfoData(13, 3, 8, "linen_cloth_squares", 18, "brocade_woven_wreath"),
            new SalvageInfoData(13, 2, 7, "iron_metal_bars", 5, "BT_Furyfang_Helm898"),
            new SalvageInfoData(13, 1, 6, "iron_metal_bars", 5, "steel_plated_war_crown"),
            new SalvageInfoData(12, 2, 7, "iron_metal_bars", 5, "BT_Feral_Houndhelm337"),
            new SalvageInfoData(12, 1, 6, "iron_metal_bars", 5, "steel_full_helm"),
            new SalvageInfoData(12, 3, 6, "bone_strips", 5, "BT_Roanes_Guardian637"),
            new SalvageInfoData(12, 2, 6, "iron_metal_bars", 5, "Miscreant's_Helm"),
            new SalvageInfoData(12, 3, 8, "linen_cloth_squares", 18, "BT_Whispering_Veil41"),
            new SalvageInfoData(12, 2, 8, "linen_cloth_squares", 18, "BT_Ridgefang_Cowl807"),
            new SalvageInfoData(12, 1, 7, "tanned_leather_squares", 18, "Wormskin_Helm"),
            new SalvageInfoData(11, 2, 7, "iron_metal_bars", 5, "dbe_499013"),
            new SalvageInfoData(11, 2, 6, "iron_metal_bars", 5, "Edbrottsjo_Helm"),
            new SalvageInfoData(11, 3, 8, "linen_cloth_squares", 18, "Dergan_Enchanters_Cap"),
            new SalvageInfoData(11, 1, 7, "tanned_leather_squares", 18, "cured_cymric_leather_helm"),
            new SalvageInfoData(11, 2, 8, "linen_cloth_squares", 18, "BT_Mistweave_Circlet313"),
            new SalvageInfoData(11, 3, 6, "bone_strips", 5, "BT_Sheeries_Verdant Crown274"),
            new SalvageInfoData(11, 3, 7, "tanned_leather_squares", 18, "BT_Maidens_Whisper506"),
            new SalvageInfoData(10, 1, 7, "tanned_leather_squares", 18, "cured_roman_helm"),
            new SalvageInfoData(10, 2, 7, "tanned_leather_squares", 18, "cured_mjuklaedar_helm"),
            new SalvageInfoData(10, 3, 8, "linen_cloth_squares", 18, "Old_Silk_Cap"),
            new SalvageInfoData(10, 2, 8, "linen_cloth_squares", 18, "brocade_padded_cap"),
            new SalvageInfoData(10, 3, 6, "bone_strips", 5, "Silvered_Sprite_Vine_Helm"),
            new SalvageInfoData(10, 1, 8, "linen_cloth_squares", 18, "brocade_cloth_cap"),
            new SalvageInfoData(10, 1, 6, "iron_metal_bars", 5, "steel_chain_coif"),
            new SalvageInfoData(10, 3, 7, "tanned_leather_squares", 18, "cured_brea_helm3"),
            new SalvageInfoData(10, 2, 6, "iron_metal_bars", 5, "steel_pansarkedja_helm2"),
            new SalvageInfoData(9, 2, 7, "rawhide_leather_squares", 18, "BT_Serpents_Visage345"),
            new SalvageInfoData(9, 2, 6, "bronze_metal_bars", 5, "iron_starkakedja_helm2"),
            new SalvageInfoData(9, 3, 7, "rawhide_leather_squares", 18, "BT_Mossweave_Crown634"),
            new SalvageInfoData(9, 3, 6, "leaf_strips", 5, "Blackthorn_Helm"),
            new SalvageInfoData(9, 2, 8, "woolen_cloth_squares", 18, "BT_Glimmering_Spatula346"),
            new SalvageInfoData(9, 3, 8, "woolen_cloth_squares", 18, "BT_Arcane_Veil909"),
            new SalvageInfoData(8, 2, 8, "woolen_cloth_squares", 18, "linen_padded_pointed_steeple_hat"),
            new SalvageInfoData(8, 2, 7, "bronze_metal_bars", 5, "iron_starkaskodd_helm2"),
            new SalvageInfoData(8, 3, 6, "leaf_strips", 5, "bone_cailiocht_helm"),
            new SalvageInfoData(8, 1, 7, "bronze_metal_bars", 5, "Iron_Worn_Cap_alb"),
            new SalvageInfoData(8, 2, 6, "bronze_metal_bars", 5, "iron_war_circlet"),
            new SalvageInfoData(8, 3, 8, "woolen_cloth_squares", 18, "Stinging_Nettle_Cap"),
            new SalvageInfoData(8, 3, 7, "rawhide_leather_squares", 18, "tanned_suede_wreath"),
            new SalvageInfoData(8, 1, 6, "bronze_metal_bars", 5, "iron_plated_war_crown"),
            new SalvageInfoData(8, 1, 8, "woolen_cloth_squares", 18, "linen_quilted_pointed_steeple_hat"),
            new SalvageInfoData(7, 3, 6, "copper_metal_bars", 5, "ferrite_daingean_coif3"),
            new SalvageInfoData(7, 3, 8, "woolen_cloth_squares", 18, "Sturdy_Woven_Cap"),
            new SalvageInfoData(7, 2, 6, "bronze_metal_bars", 5, "iron_svarkedja_helm2"),
            new SalvageInfoData(7, 2, 7, "rawhide_leather_squares", 18, "BT_Grendelorms_Prowler741"),
            new SalvageInfoData(7, 1, 6, "bronze_metal_bars", 5, "iron_mail_coif"),
            new SalvageInfoData(7, 2, 8, "woolen_cloth_squares", 18, "BT_Gleaming_Felinehelm14"),
            new SalvageInfoData(7, 3, 7, "rawhide_leather_squares", 18, "BT_Aquamantle915"),
            new SalvageInfoData(6, 3, 6, "leaf_strips", 5, "bone_nadurtha_helm3"),
            new SalvageInfoData(6, 2, 6, "bronze_metal_bars", 5, "bronze_starkakedja_helm"),
            new SalvageInfoData(6, 3, 7, "rawhide_leather_squares", 18, "Sturdy_Brea_Helm"),
            new SalvageInfoData(6, 3, 8, "woolen_cloth_squares", 18, "BT_Arcane_Veil936"),
            new SalvageInfoData(6, 2, 8, "woolen_cloth_squares", 18, "BT_Earthweaver_Crown665"),
            new SalvageInfoData(6, 1, 7, "rawhide_leather_squares", 18, "ch_tanned_barely_torn_cap"),
            new SalvageInfoData(6, 2, 7, "rawhide_leather_squares", 18, "BT_Aquatic_Gaze719"),
            new SalvageInfoData(5, 1, 6, "bronze_metal_bars", 5, "iron_plate_helm"),
            new SalvageInfoData(5, 2, 8, "woolen_cloth_squares", 18, "linen_padded_cap2"),
            new SalvageInfoData(5, 2, 7, "rawhide_leather_squares", 18, "BT_Dwarven_Skullcap290"),
            new SalvageInfoData(5, 1, 8, "woolen_cloth_squares", 18, "woolen_slightly_torn_cap_alb"),
            new SalvageInfoData(5, 3, 6, "copper_metal_bars", 5, "ferrite_cruanach_coif"),
            new SalvageInfoData(5, 1, 7, "rawhide_leather_squares", 18, "rawhide_siluric_leather_helm"),
            new SalvageInfoData(5, 3, 8, "woolen_cloth_squares", 18, "linen_woven_cap3"),
            new SalvageInfoData(5, 2, 6, "bronze_metal_bars", 5, "bronze_war_circlet"),
            new SalvageInfoData(5, 3, 7, "rawhide_leather_squares", 18, "rawhide_cruaigh_helm3"),
            new SalvageInfoData(4, 1, 7, "bronze_metal_bars", 5, "BT_Thornweave_Coif745"),
            new SalvageInfoData(4, 2, 7, "rawhide_leather_squares", 18, "BT_Shadowweave_Crown344"),
            new SalvageInfoData(4, 2, 8, "woolen_cloth_squares", 18, "BT_Gossamer_Leaf486"),
            new SalvageInfoData(4, 2, 6, "bronze_metal_bars", 5, "daingean_coif3"),
            new SalvageInfoData(4, 3, 6, "copper_metal_bars", 5, "daingean_coif"),
            new SalvageInfoData(4, 1, 6, "bronze_metal_bars", 5, "bronze_mail_coif"),
            new SalvageInfoData(3, 2, 7, "bronze_metal_bars", 5, "BT_Grunthorn_Helmet705"),
            new SalvageInfoData(3, 3, 7, "rawhide_leather_squares", 18, "rawhide_constaic_helm3"),
            new SalvageInfoData(3, 1, 7, "rawhide_leather_squares", 18, "rawhide_cymric_leather_helm"),
            new SalvageInfoData(3, 2, 8, "woolen_cloth_squares", 18, "dbe_603769"),
            new SalvageInfoData(3, 3, 6, "leaf_strips", 5, "nadurtha_helm"),
            new SalvageInfoData(3, 2, 6, "bronze_metal_bars", 5, "nadurtha_helm3"),
            new SalvageInfoData(3, 1, 8, "woolen_cloth_squares", 18, "Woolen_Torn_Cap_alb"),
            new SalvageInfoData(2, 3, 6, "copper_metal_bars", 5, "copper_cruanach_coif3"),
            new SalvageInfoData(2, 1, 6, "bronze_metal_bars", 5, "bronze_chain_coif"),
            new SalvageInfoData(2, 2, 8, "woolen_cloth_squares", 18, "Tattered_Woolen_Padded_Cap"),
            new SalvageInfoData(2, 2, 7, "rawhide_leather_squares", 18, "Tattered_Rawhide_Mjuklaedar_Helm"),
            new SalvageInfoData(2, 2, 6, "bronze_metal_bars", 5, "bronze_pansarkedja_helm2"),
            new SalvageInfoData(2, 1, 7, "rawhide_leather_squares", 18, "rawhide_roman_helm"),
            new SalvageInfoData(2, 3, 8, "woolen_cloth_squares", 18, "Tattered_Woolen_Cap"),
            new SalvageInfoData(2, 1, 8, "woolen_cloth_squares", 18, "TatteredWoolenQuiltedCap"),
            new SalvageInfoData(2, 3, 7, "rawhide_leather_squares", 18, "dbe_395320"),
            new SalvageInfoData(1, 2, 7, "bronze_metal_bars", 5, "BT_How_about Beastbane Helm?654"),
            new SalvageInfoData(1, 3, 8, "woolen_cloth_squares", 18, "dbe_715837"),
            new SalvageInfoData(1, 1, 8, "woolen_cloth_squares", 9, "Item_Template"),
            new SalvageInfoData(1, 2, 8, "woolen_cloth_squares", 9, "Item_Template"),
            new SalvageInfoData(1, 1, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(1, 2, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(1, 3, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(1, 1, 7, "rawhide_leather_squares", 9, "Item_Template"),
            new SalvageInfoData(1, 3, 7, "rawhide_leather_squares", 9, "Item_Template"),
            new SalvageInfoData(1, 1, 6, "bronze_metal_bars", 2, "Item_Template"),
            new SalvageInfoData(1, 2, 6, "bronze_metal_bars", 2, "Item_Template"),
            new SalvageInfoData(1, 3, 6, "copper_metal_bars", 2, "Item_Template"),
            new SalvageInfoData(2, 1, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(2, 2, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(2, 3, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(3, 3, 8, "woolen_cloth_squares", 9, "Item_Template"),
            new SalvageInfoData(3, 1, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(3, 2, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(3, 3, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(3, 1, 6, "bronze_metal_bars", 2, "Item_Template"),
            new SalvageInfoData(4, 1, 8, "woolen_cloth_squares", 9, "Item_Template"),
            new SalvageInfoData(4, 3, 8, "woolen_cloth_squares", 9, "Item_Template"),
            new SalvageInfoData(4, 1, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(4, 2, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(4, 3, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(4, 3, 7, "rawhide_leather_squares", 9, "Item_Template"),
            new SalvageInfoData(5, 1, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(5, 2, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(5, 3, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(6, 1, 8, "woolen_cloth_squares", 9, "Item_Template"),
            new SalvageInfoData(6, 1, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(6, 2, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(6, 3, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(6, 1, 6, "bronze_metal_bars", 2, "Item_Template"),
            new SalvageInfoData(7, 1, 8, "woolen_cloth_squares", 9, "Item_Template"),
            new SalvageInfoData(7, 1, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(7, 2, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(7, 3, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(7, 1, 7, "rawhide_leather_squares", 9, "Item_Template"),
            new SalvageInfoData(8, 1, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(8, 2, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(8, 3, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(9, 1, 8, "woolen_cloth_squares", 9, "Item_Template"),
            new SalvageInfoData(9, 1, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(9, 2, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(9, 3, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(9, 1, 7, "rawhide_leather_squares", 9, "Item_Template"),
            new SalvageInfoData(9, 1, 6, "bronze_metal_bars", 2, "Item_Template"),
            new SalvageInfoData(10, 1, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(10, 2, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(10, 3, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(11, 1, 8, "woolen_cloth_squares", 9, "Item_Template"),
            new SalvageInfoData(11, 1, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(11, 2, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(11, 3, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(11, 1, 6, "bronze_metal_bars", 2, "Item_Template"),
            new SalvageInfoData(12, 1, 8, "woolen_cloth_squares", 9, "Item_Template"),
            new SalvageInfoData(12, 1, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(12, 2, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(12, 3, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(12, 3, 7, "rawhide_leather_squares", 9, "Item_Template"),
            new SalvageInfoData(13, 1, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(13, 2, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(13, 3, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(14, 1, 8, "woolen_cloth_squares", 9, "Item_Template"),
            new SalvageInfoData(14, 1, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(14, 2, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(14, 3, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(14, 1, 7, "rawhide_leather_squares", 9, "Item_Template"),
            new SalvageInfoData(14, 1, 6, "bronze_metal_bars", 2, "Item_Template"),
            new SalvageInfoData(15, 1, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(15, 2, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(15, 3, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(16, 1, 8, "woolen_cloth_squares", 9, "Item_Template"),
            new SalvageInfoData(16, 1, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(16, 2, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(16, 3, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(17, 1, 8, "woolen_cloth_squares", 9, "Item_Template"),
            new SalvageInfoData(17, 1, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(17, 2, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(17, 3, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(17, 3, 7, "rawhide_leather_squares", 9, "Item_Template"),
            new SalvageInfoData(18, 1, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(18, 2, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(18, 3, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(19, 1, 8, "woolen_cloth_squares", 9, "Item_Template"),
            new SalvageInfoData(19, 2, 8, "woolen_cloth_squares", 9, "Item_Template"),
            new SalvageInfoData(19, 1, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(19, 2, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(19, 3, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(19, 1, 7, "rawhide_leather_squares", 9, "Item_Template"),
            new SalvageInfoData(19, 1, 6, "bronze_metal_bars", 2, "Item_Template"),
            new SalvageInfoData(20, 1, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(20, 2, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(20, 3, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(21, 1, 8, "woolen_cloth_squares", 9, "Item_Template"),
            new SalvageInfoData(21, 1, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(21, 2, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(21, 3, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(22, 2, 8, "woolen_cloth_squares", 9, "Item_Template"),
            new SalvageInfoData(22, 1, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(22, 2, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(22, 3, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(23, 1, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(23, 2, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(23, 3, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(24, 1, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(24, 2, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(24, 3, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(24, 2, 7, "rawhide_leather_squares", 9, "Item_Template"),
            new SalvageInfoData(24, 1, 6, "bronze_metal_bars", 2, "Item_Template"),
            new SalvageInfoData(25, 1, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(25, 2, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(25, 3, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(26, 1, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(26, 2, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(26, 3, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(27, 1, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(27, 2, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(27, 3, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(27, 1, 7, "rawhide_leather_squares", 9, "Item_Template"),
            new SalvageInfoData(27, 3, 7, "rawhide_leather_squares", 9, "Item_Template"),
            new SalvageInfoData(28, 1, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(28, 2, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(28, 3, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(29, 1, 8, "woolen_cloth_squares", 9, "Item_Template"),
            new SalvageInfoData(29, 3, 8, "woolen_cloth_squares", 9, "Item_Template"),
            new SalvageInfoData(29, 1, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(29, 2, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(29, 3, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(29, 2, 7, "rawhide_leather_squares", 9, "Item_Template"),
            new SalvageInfoData(29, 3, 7, "rawhide_leather_squares", 9, "Item_Template"),
            new SalvageInfoData(30, 1, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(30, 2, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(30, 3, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(31, 1, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(31, 2, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(31, 3, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(32, 1, 8, "woolen_cloth_squares", 9, "Item_Template"),
            new SalvageInfoData(32, 2, 8, "woolen_cloth_squares", 9, "Item_Template"),
            new SalvageInfoData(32, 1, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(32, 2, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(32, 3, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(33, 2, 8, "woolen_cloth_squares", 9, "Item_Template"),
            new SalvageInfoData(33, 1, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(33, 2, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(33, 3, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(34, 1, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(34, 2, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(34, 3, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(34, 3, 7, "rawhide_leather_squares", 9, "Item_Template"),
            new SalvageInfoData(35, 1, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(35, 2, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(35, 3, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(36, 1, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(36, 2, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(36, 3, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(37, 1, 8, "woolen_cloth_squares", 9, "Item_Template"),
            new SalvageInfoData(37, 3, 8, "woolen_cloth_squares", 9, "Item_Template"),
            new SalvageInfoData(37, 1, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(37, 2, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(37, 3, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(37, 1, 7, "rawhide_leather_squares", 9, "Item_Template"),
            new SalvageInfoData(38, 1, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(38, 2, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(38, 3, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(39, 2, 8, "woolen_cloth_squares", 9, "Item_Template"),
            new SalvageInfoData(39, 3, 8, "woolen_cloth_squares", 9, "Item_Template"),
            new SalvageInfoData(39, 1, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(39, 2, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(39, 3, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(39, 2, 7, "rawhide_leather_squares", 9, "Item_Template"),
            new SalvageInfoData(39, 3, 7, "rawhide_leather_squares", 9, "Item_Template"),
            new SalvageInfoData(39, 2, 6, "bronze_metal_bars", 2, "Item_Template"),
            new SalvageInfoData(40, 1, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(40, 2, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(40, 3, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(41, 1, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(41, 2, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(41, 3, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(42, 1, 8, "woolen_cloth_squares", 9, "Item_Template"),
            new SalvageInfoData(42, 2, 8, "woolen_cloth_squares", 9, "Item_Template"),
            new SalvageInfoData(42, 1, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(42, 2, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(42, 3, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(43, 2, 8, "woolen_cloth_squares", 9, "Item_Template"),
            new SalvageInfoData(43, 1, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(43, 2, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(43, 3, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(44, 1, 8, "woolen_cloth_squares", 9, "Item_Template"),
            new SalvageInfoData(44, 1, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(44, 2, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(44, 3, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(44, 2, 7, "rawhide_leather_squares", 9, "Item_Template"),
            new SalvageInfoData(45, 1, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(45, 2, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(45, 3, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(46, 1, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(46, 2, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(46, 3, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(47, 1, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(47, 2, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(47, 3, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(48, 1, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(48, 2, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(48, 3, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(49, 1, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(49, 2, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(49, 3, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(50, 1, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(50, 2, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(50, 3, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(51, 1, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(51, 2, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),
            new SalvageInfoData(51, 3, 14, "rowan_wooden_boards", 6, "staff_Item_Template"),

        };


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

        public static List<DbItemTemplate> Trashloot = new List<DbItemTemplate>();

        [ScriptLoadedEvent]
        public static async void OnScriptLoaded(DOLEvent e, object sender, EventArgs args)
        {
            List<DbItemTemplate> allItems = StartDbCache.GetItems();
            SyncTrashlootPrices(allItems);
            Trashloot = GetTrashlootTemplates(allItems);
            RebuildTrashlootLookups();

            string output = "";
            /*
            foreach (var kvp in TrashlootTier)
            {
                var item = Trashloot.Where(a => a.Name == kvp.Key).FirstOrDefault();
                if (item == null) continue;

                //1 = 1, 2 = 
                int level = (kvp.Value - 1) * 5;
                if (item.Level != level)
                {
                    item.Level = level;
                    GameServer.Database.SaveObject(item);
                }
                output += $"{{ \"{item.Id_nb}\", {kvp.Value} }},\n";
            }*/
            File.WriteAllText($"trashlootpls.txt", output);
        }

        public static int SyncTrashlootPrices(List<DbItemTemplate> allItems)
        {
            if (allItems == null || allItems.Count == 0)
            {
                return 0;
            }

            Dictionary<string, DbItemTemplate> itemsById = new Dictionary<string, DbItemTemplate>(StringComparer.OrdinalIgnoreCase);
            foreach (DbItemTemplate item in allItems)
            {
                if (item == null || string.IsNullOrWhiteSpace(item.Id_nb) || itemsById.ContainsKey(item.Id_nb))
                {
                    continue;
                }

                itemsById.Add(item.Id_nb, item);
            }

            int updatedCount = 0;
            foreach (DbItemTemplate trashItem in allItems)
            {
                if (!IsTrashlootTemplate(trashItem))
                {
                    continue;
                }

                if (!TrashLootSalvageCalculator.TryGetDefaultMaterialIdForLoot(trashItem.Id_nb, out string materialId))
                {
                    log.Warn($"No default salvage material found for trashloot item {trashItem.Id_nb} ({trashItem.Name})");
                    continue;
                }

                if (!itemsById.TryGetValue(materialId, out DbItemTemplate materialItem))
                {
                    log.Warn($"No material template {materialId} found while pricing trashloot item {trashItem.Id_nb} ({trashItem.Name})");
                    continue;
                }

                long newPrice = CalculateTrashlootPriceFromMaterial(materialItem);
                if (newPrice <= 0 || trashItem.Price == newPrice)
                {
                    continue;
                }

                trashItem.AllowUpdate = true;
                trashItem.Price = newPrice;
                GameServer.Database.SaveObject(trashItem);
                updatedCount++;
            }

            if (updatedCount > 0)
            {
                AppInventoryItemDtoCache.InvalidateAll();
                log.Info($"Updated {updatedCount} trashloot prices from salvage material prices.");
            }

            return updatedCount;
        }

        public static long CalculateTrashlootPriceFromMaterial(DbItemTemplate materialItem)
        {
            if (materialItem == null || materialItem.Price <= 0)
            {
                return 0;
            }

            return Math.Max(1, (long)Math.Round(materialItem.Price * TrashlootMaterialPriceMultiplier, MidpointRounding.AwayFromZero));
        }

        public static int ScaleTrashlootDropChance(int chance)
        {
            if (chance <= 0)
            {
                return 0;
            }

            return Math.Clamp((int)Math.Round(chance * TrashlootDropRateMultiplier, MidpointRounding.AwayFromZero), 1, 100);
        }

        private static List<DbItemTemplate> GetTrashlootTemplates(List<DbItemTemplate> allItems)
        {
            List<DbItemTemplate> trashloot = new List<DbItemTemplate>();
            if (allItems == null)
            {
                return trashloot;
            }

            foreach (DbItemTemplate item in allItems)
            {
                if (IsTrashlootTemplate(item))
                {
                    trashloot.Add(item);
                }
            }

            return trashloot;
        }

        private static bool IsTrashlootTemplate(DbItemTemplate item)
        {
            return item?.PackageID?.Equals("trashloot", StringComparison.OrdinalIgnoreCase) == true;
        }

        // Runtime check for whether a dropped item is salvage/material trashloot.
        // Trashloot templates all share PackageID "trashloot" and are indexed by Id_nb at script load.
        public static bool IsTrashloot(DbInventoryItem item)
        {
            return item != null && (IsTrashloot(item.Id_nb) || IsTrashlootTemplate(item.Template));
        }

        public static bool IsTrashloot(string idNb)
        {
            return !string.IsNullOrEmpty(idNb) && TrashlootById.ContainsKey(idNb);
        }

        private static void RebuildTrashlootLookups()
        {
            TrashlootById.Clear();
            TrashlootIdsByTier.Clear();

            foreach (DbItemTemplate item in Trashloot)
            {
                if (item == null || string.IsNullOrWhiteSpace(item.Id_nb) || TrashlootById.ContainsKey(item.Id_nb))
                {
                    continue;
                }

                TrashlootById.Add(item.Id_nb, item);
            }

            foreach (KeyValuePair<string, int> kvp in TrashlootTier)
            {
                if (!TrashlootById.ContainsKey(kvp.Key))
                {
                    continue;
                }

                if (!TrashlootIdsByTier.TryGetValue(kvp.Value, out List<string> itemIds))
                {
                    itemIds = new List<string>();
                    TrashlootIdsByTier.Add(kvp.Value, itemIds);
                }

                itemIds.Add(kvp.Key);
            }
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
            GamePlayer player = killer as GamePlayer;
            if (killer is GameNPC && ((GameNPC)killer).Brain is IControlledBrain)
            {
                player = ((ControlledMobBrain)((GameNPC)killer).Brain).GetPlayerOwner();
            }
            if (player == null) return loot;
            // Makes sure all the items are correctly setup, hacky, but anyway, we'll be sure everythings done properly lol
            /*
            foreach (var kvp in SalvageInfo)
            {
                var item = Trashloot.Where(a => a.Id_nb == kvp.).FirstOrDefault();
                if (item == null)
                {
                    player.Debug($"{kvp.Key} trashloot hasn't been setup properly, inform a GM in Discord");
                }
            }
            */
            try
            {
                

                if (player == null)
                {
                    return loot;
                }

                int killedcon = player.GetConLevel(mob);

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

                if (killer.Level > 35) chance = chance / 2;
                chance = ScaleTrashlootDropChance(chance);

                if (!Util.Chance(chance))
                    return loot;


                int tier = (int)(Math.Floor((double)mob.Level / 5)) + 1;
                if (tier > 10) tier = 10;

                if (!TrashlootIdsByTier.TryGetValue(tier, out List<string> tierItemIds) || tierItemIds.Count == 0)
                {
                    log.Error($"{mob.BodyType.ToString()} trashloot not setup properly");
                    return loot;
                }

                string itemId = tierItemIds[Util.Random(0, tierItemIds.Count - 1)];
                if (!TrashlootById.TryGetValue(itemId, out DbItemTemplate item))
                {
                    player.Out.SendMessage(
                        $"{mob.BodyType.ToString()} trashloot not setup properly",
                        PacketHandler.eChatType.CT_Advise,
                        PacketHandler.eChatLoc.CL_ChatWindow
                    );
                    log.Error($"{mob.BodyType.ToString()} trashloot not setup properly");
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
