-- Inserts endgame loot merchants directly into mob and merchantitem.
-- Default matches the original command request: /merchants create endgame 3.
-- Merchant NPC rows are intentionally hardcoded. Source itemtemplates are cloned
-- with _i50 ids, anonymized names, and PackageID = temporary_i50 before the
-- merchantitem rows are created. Item rows are grouped by the zone name of mobs
-- associated with each item's first loottemplate list, then split into merchant
-- pages by itemtemplate.Item_Type.

SET @bt_endgame_realm := 3;
SET @bt_max_pages := 5;
SET @bt_page_size := 30;
SET @bt_prefix := CONCAT('bt_sql_endgame_r', @bt_endgame_realm, '_region240_');

DROP TEMPORARY TABLE IF EXISTS bt_endgame_all_source_items;
DROP TEMPORARY TABLE IF EXISTS bt_endgame_item_aliases;
DROP TEMPORARY TABLE IF EXISTS bt_endgame_source_items;
DROP TEMPORARY TABLE IF EXISTS bt_endgame_source_loot_lists;
DROP TEMPORARY TABLE IF EXISTS bt_endgame_candidate_mob_zones;
DROP TEMPORARY TABLE IF EXISTS bt_endgame_ranked_zone_candidates;
DROP TEMPORARY TABLE IF EXISTS bt_endgame_item_zones;
DROP TEMPORARY TABLE IF EXISTS bt_endgame_item_type_pages;
DROP TEMPORARY TABLE IF EXISTS bt_endgame_ranked_items;
DROP TEMPORARY TABLE IF EXISTS bt_endgame_merchants;

CREATE TEMPORARY TABLE bt_endgame_all_source_items AS
SELECT
    it.Id_nb AS ItemTemplateID,
    it.Name AS ItemName,
    it.Item_Type AS ItemType,
    first_lt.TemplateName AS LootListId
FROM itemtemplate it
JOIN (
    SELECT
        ItemTemplateID,
        MIN(TemplateName) AS TemplateName
    FROM loottemplate
    WHERE ItemTemplateID IS NOT NULL
      AND ItemTemplateID <> ''
      AND TemplateName IS NOT NULL
      AND TemplateName <> ''
    GROUP BY ItemTemplateID
) first_lt ON first_lt.ItemTemplateID = it.Id_nb
WHERE it.Realm = @bt_endgame_realm
  AND it.Utility > 60;

CREATE TEMPORARY TABLE bt_endgame_item_aliases (
    OriginalItemTemplateID varchar(255) NOT NULL,
    ClonedItemTemplateID varchar(255) NOT NULL,
    AliasName varchar(255) NOT NULL,
    PRIMARY KEY (OriginalItemTemplateID),
    UNIQUE KEY UX_bt_endgame_item_aliases_clone (ClonedItemTemplateID)
);

INSERT INTO bt_endgame_item_aliases (OriginalItemTemplateID, ClonedItemTemplateID, AliasName) VALUES
    ('Adremel`s Flawless Daemon Fire Spear', 'Adremel`s Flawless Daemon Fire Spear_i50', 'Nether Spear'),
    ('Ancient_Cracked_Stag_Hide', 'Ancient_Cracked_Stag_Hide_i50', 'Runestone Hide of the Veil'),
    ('Ancient_Daemon_Jerkin', 'Ancient_Daemon_Jerkin_i50', 'Hellwake Jerkin'),
    ('BT_Ancient_Defender235', 'BT_Ancient_Defender235_i50', 'Ironbound Aegis of Lostlight'),
    ('Ancient_Spore_Clusters_Cloak', 'Ancient_Spore_Clusters_Cloak_i50', 'Greenwarden Cloak of the Grove'),
    ('Anurigundas_Belt', 'Anurigundas_Belt_i50', 'Wyrdmark Belt of the Star'),
    ('Arcanite_Astral_Blade_of_Illusions', 'Arcanite_Astral_Blade_of_Illusions_i50', 'Hollow Blade of Granite'),
    ('Arcanite_Greater_Aerial_Defender', 'Arcanite_Greater_Aerial_Defender_i50', 'Deepforge Aegis'),
    ('Arcanite_Imsetys_Scythe_of_Dread', 'Arcanite_Imsetys_Scythe_of_Dread_i50', 'Gilded Scythe of Runestone'),
    ('Arcanite_Magma_Infused_Defender', 'Arcanite_Magma_Infused_Defender_i50', 'Ironroot Aegis of the Crossing'),
    ('Arcanium_Barbed_Mace_of_Conflict', 'Arcanium_Barbed_Mace_of_Conflict_i50', 'Wardened Granite Mace'),
    ('Arcanium_Hammer_of_Conflict1', 'Arcanium_Hammer_of_Conflict1_i50', 'Ironbound Obsidian Hammer'),
    ('Arcanium_Rapier_of_Conflict', 'Arcanium_Rapier_of_Conflict_i50', 'Cairn Rapier of Runestone'),
    ('Azure_Incandescent_Crown', 'Azure_Incandescent_Crown_i50', 'Blueglass Crown'),
    ('Bairees_Leg_Bone', 'Bairees_Leg_Bone_i50', 'Moonlit Waystone Mace'),
    ('Baln`s Flawless Sulfuric Slicer', 'Baln`s Flawless Sulfuric Slicer_i50', 'Coalheart Blade of the Hollow'),
    ('BT_Starlit_Bas764', 'BT_Starlit_Bas764_i50', 'Gilded Spear of Voidscar'),
    ('basalt_bow_of_bedlam3', 'basalt_bow_of_bedlam3_i50', 'Runestone Bow'),
    ('Basalt_Buckler_of_Bedlam', 'Basalt_Buckler_of_Bedlam_i50', 'Obsidian Buckler of the Cairn'),
    ('Basalt_Great_Hammer_of_chaos', 'Basalt_Great_Hammer_of_chaos_i50', 'Duskwrought Hammer of Runestone'),
    ('dbe_234705', 'dbe_234705_i50', 'Cairn Runestone Greatblade'),
    ('dbe_271154', 'dbe_271154_i50', 'Ironroot Scythe of the Eclipse'),
    ('Basalt_Hammer_of_Oblivion3', 'Basalt_Hammer_of_Oblivion3_i50', 'Wardened Hammer of Deepforge'),
    ('Basalt_Mace_of_Anarchy3', 'Basalt_Mace_of_Anarchy3_i50', 'Wildborn Granite Mace'),
    ('Basalt_Rapier_of_Chaos', 'Basalt_Rapier_of_Chaos_i50', 'Runestone Rapier'),
    ('Basalt_Shield_of_Oblivion3', 'Basalt_Shield_of_Oblivion3_i50', 'Glasslit Shield of Deepforge'),
    ('Basalt_Spear_of_Anarchy3', 'Basalt_Spear_of_Anarchy3_i50', 'Wyrd Spear of Ironroot'),
    ('Basalt_Sword_of_Bedlam3', 'Basalt_Sword_of_Bedlam3_i50', 'Sable Ironroot Sword'),
    ('Beliathans_Cleaver', 'Beliathans_Cleaver_i50', 'Ashen Waystone Cleaver'),
    ('Shimmering_Beliathans_Perforator', 'Shimmering_Beliathans_Perforator_i50', 'Wyrdmark Piercer of the Rift'),
    ('dbe_237189', 'dbe_237189_i50', 'Wildborn Namestone Hammer'),
    ('3_Black_Velvet-lined_Armguards', '3_Black_Velvet-lined_Armguards_i50', 'Vigilant Umbral Armguards'),
    ('Blackthorn_Pendant', 'Blackthorn_Pendant_i50', 'Ebon Pendant'),
    ('dbe_581450', 'dbe_581450_i50', 'Lostlight Necklace'),
    ('3_Blue_Suede_Boots', '3_Blue_Suede_Boots_i50', 'Ebon Rimebound Boots'),
    ('Boss_Staff_of_Infliction', 'Boss_Staff_of_Infliction_i50', 'Waystone Staff of the Star'),
    ('Bow_of_Monstrosities', 'Bow_of_Monstrosities_i50', 'Voidscar Bow of the Vigil'),
    ('BT_Briar_Fastener514', 'BT_Briar_Fastener514_i50', 'Greenwarden Cape of the Rift'),
    ('Brilliant_Cerulescent_Strife_Mace', 'Brilliant_Cerulescent_Strife_Mace_i50', 'Ashen Mace of Prism'),
    ('Brilliant_Dagger_of_Soulshade', 'Brilliant_Dagger_of_Soulshade_i50', 'Vigilant Silverglow Dagger'),
    ('Brilliant Dagger of the Soulshade', 'Brilliant Dagger of the Soulshade_i50', 'Sable Lucent Dagger'),
    ('Flawless_Fuliginous_Tiara', 'Flawless_Fuliginous_Tiara_i50', 'Wildborn Glimmering Tiara'),
    ('Brilliant_Hammer_of_the_Soulshade', 'Brilliant_Hammer_of_the_Soulshade_i50', 'Silverglow Hammer'),
    ('Brilliant_Oros_Sleeves_of_Balefire1', 'Brilliant_Oros_Sleeves_of_Balefire1_i50', 'Lucent Sleeves of the Star'),
    ('Brilliant_Saeors_Fiery_Sword', 'Brilliant_Saeors_Fiery_Sword_i50', 'Prism Sword'),
    ('Flawless_Smoldering_Ember', 'Flawless_Smoldering_Ember_i50', 'Silverglow Spear of the Grove'),
    ('dbe_514428', 'dbe_514428_i50', 'Prism Vambraces of the Mire'),
    ('Brimstone_Dagger_of_Bedlam', 'Brimstone_Dagger_of_Bedlam_i50', 'Sable Cinder Dagger'),
    ('Brimstone_Great_Sword_of_Chaos', 'Brimstone_Great_Sword_of_Chaos_i50', 'Duskwrought Cinder Greatblade'),
    ('Brimstone_Hammer_of_Oblivion_blunt', 'Brimstone_Hammer_of_Oblivion_blunt_i50', 'Vigilant Pyrewrought Hammer'),
    ('Brimstone_Scythe_of_Anarchy', 'Brimstone_Scythe_of_Anarchy_i50', 'Ancient Scythe of Ashen'),
    ('Brimstone_Shield_of_Chaos2', 'Brimstone_Shield_of_Chaos2_i50', 'Pyrewrought Shield of the Lantern'),
    ('Brimstone_Shield_of_Oblivion_qui', 'Brimstone_Shield_of_Oblivion_qui_i50', 'Ebon Pyrewrought Shield'),
    ('Brimstone_Short_Sword_of_Chaos', 'Brimstone_Short_Sword_of_Chaos_i50', 'Ember Shortblade'),
    ('Brimstone_Staff_of_Bedlam3', 'Brimstone_Staff_of_Bedlam3_i50', 'Sable Ashen Staff'),
    ('Brimstone_Sword_of_Anarchy', 'Brimstone_Sword_of_Anarchy_i50', 'Oathmarked Ashen Sword'),
    ('Broodmother_Fang', 'Broodmother_Fang_i50', 'Wyrd Namestone Blade'),
    ('3_Bruadar_Speal', '3_Bruadar_Speal_i50', 'Silvered Oldsong Scythe'),
    ('3_Buckler_of_Crystalline_Mist', '3_Buckler_of_Crystalline_Mist_i50', 'Veiled Oldsong Buckler'),
    ('dbe_873339', 'dbe_873339_i50', 'Briar Buckler of the Sepulcher'),
    ('BT_Caileans_Echo37', 'BT_Caileans_Echo37_i50', 'Gilded Scythe of Lostlight'),
    ('BT_Drakeskin_Armguards785', 'BT_Drakeskin_Armguards785_i50', 'Spellwake Staff'),
    ('BT_Caileans_Valor956', 'BT_Caileans_Valor956_i50', 'Palespite Rapier'),
    ('BT_Caithors_Stompers638', 'BT_Caithors_Stompers638_i50', 'Stormbound Boots of Lostlight'),
    ('BT_Minted_Mooring833', 'BT_Minted_Mooring833_i50', 'Lostlight Greatblade of the Mirror'),
    ('Cerulescent Strife Bow', 'Cerulescent Strife Bow_i50', 'Frostlit Bow'),
    ('Cinereous_Strife_Sword', 'Cinereous_Strife_Sword_i50', 'Silvered Sword of Oldsong'),
    ('BT_Cliodnas_Mace179', 'BT_Cliodnas_Mace179_i50', 'Namestone Mace'),
    ('Cloth_Cap_Hib', 'Cloth_Cap_Hib_i50', 'Wildborn Cap of Wyrdmark'),
    ('dbe_389536', 'dbe_389536_i50', 'Ashen Knife of Wyrdmark'),
    ('BT_Fang_of the Conann208', 'BT_Fang_of the Conann208_i50', 'Lostlight Wristband'),
    ('dbe_64397', 'dbe_64397_i50', 'Lostlight Boots'),
    ('dbe_528059', 'dbe_528059_i50', 'Ebon Lostlight Helm'),
    ('Cudgel_of_the_Undead', 'Cudgel_of_the_Undead_i50', 'Sable Cudgel of Lostlight'),
    ('Cuuldurach`s Corruption', 'Cuuldurach`s Corruption_i50', 'Lostlight Bow'),
    ('dbe_486264', 'dbe_486264_i50', 'Warbound Dagger of the Lantern'),
    ('Dark_Elf_Preservation_Staff', 'Dark_Elf_Preservation_Staff_i50', 'Ivory Staff of Duskwoven'),
    ('Darkened_Vine_Dirk', 'Darkened_Vine_Dirk_i50', 'Ebon Dirk of the Lantern'),
    ('Darkened_Vine_Mace', 'Darkened_Vine_Mace_i50', 'Nightveil Mace'),
    ('Dealrach_Liathghorm_Boots', 'Dealrach_Liathghorm_Boots_i50', 'Ashen Boots of Waystone'),
    ('Dealrash_Corcra_Vest', 'Dealrash_Corcra_Vest_i50', 'Silent Namestone Vest'),
    ('BT_Defenders_Pact98', 'BT_Defenders_Pact98_i50', 'Wyrdmark Armguards of the Lantern'),
    ('3_Destroyer_of_Dreams', '3_Destroyer_of_Dreams_i50', 'Ancient Greatblade of Lostlight'),
    ('Dire_Vine_Choker', 'Dire_Vine_Choker_i50', 'Greenwarden Choker'),
    ('Dirge of Sheeroe Hills', 'Dirge of Sheeroe Hills_i50', 'Oldsong Instrument'),
    ('Dommel''s_Flawless_Fiery_Gauntlets', 'Dommel''s_Flawless_Fiery_Gauntlets_i50', 'Ember Gauntlets'),
    ('Duskwood_Recurve_Bow_of_Conflict', 'Duskwood_Recurve_Bow_of_Conflict_i50', 'Moonless Bow'),
    ('Earthen_Excavator', 'Earthen_Excavator_i50', 'Silent Granite Scythe'),
    ('Easmarachs_Stinger', 'Easmarachs_Stinger_i50', 'Lostlight Blade'),
    ('Flawless_Blade_of_Power', 'Flawless_Blade_of_Power_i50', 'Lostlight Blade of the Vigil'),
    ('Erubescent_Strike_Dirk', 'Erubescent_Strike_Dirk_i50', 'Crimson Dirk of the Cairn'),
    ('Everlasting_Twilight_Sleeves', 'Everlasting_Twilight_Sleeves_i50', 'Vigilant Starbound Sleeves'),
    ('Eye_of_Fire', 'Eye_of_Fire_i50', 'Feywoven Gem of Coalheart'),
    ('dbe_614417', 'dbe_614417_i50', 'Brightfall Gem'),
    ('Fiery_Revenger', 'Fiery_Revenger_i50', 'Gilded Greatblade of Ashen'),
    ('Fine_Steel_Long_Sword_Hib', 'Fine_Steel_Long_Sword_Hib_i50', 'Ironroot Longblade of the Mirror'),
    ('dbe_797853', 'dbe_797853_i50', 'Duskwrought Sleeves of Pyrewrought'),
    ('Shimmering_Flawless_Sleeves_of_Nightfire', 'Shimmering_Flawless_Sleeves_of_Nightfire_i50', 'Umbral Sleeves of the Sepulcher'),
    ('Flawless_Spear_of_Malice', 'Flawless_Spear_of_Malice_i50', 'Ruinous Spear of the Wilds'),
    ('Forgotten_Heros_Spear', 'Forgotten_Heros_Spear_i50', 'Wyrdmark Spear'),
    ('dbe_266995', 'dbe_266995_i50', 'Wardened Necklace of Lostlight'),
    ('3_Frigid_Azure_Crusher', '3_Frigid_Azure_Crusher_i50', 'Coldstar Hammer of the Warden'),
    ('dbe_394147', 'dbe_394147_i50', 'Blueglass Cloak of the Crossing'),
    ('BT_Gargantuan_Visage592', 'BT_Gargantuan_Visage592_i50', 'Silvered Namestone Helm'),
    ('Gauntlets_of_the_Bladehand', 'Gauntlets_of_the_Bladehand_i50', 'Lostlight Gauntlets'),
    ('3_Gauntlets_of_the_Veil', '3_Gauntlets_of_the_Veil_i50', 'Vigilant Gauntlets of Lostlight'),
    ('3_Ghostly_Great_Falcata', '3_Ghostly_Great_Falcata_i50', 'Vigilant Sword of Waystone'),
    ('BT_Titanic_Footwraps115', 'BT_Titanic_Footwraps115_i50', 'Wyrdmark Cloak'),
    ('Glimmer_Spirit_Cloak', 'Glimmer_Spirit_Cloak_i50', 'Starforged Glimmering Cloak'),
    ('Glimmer_Striker_Ring', 'Glimmer_Striker_Ring_i50', 'Glimmering Ring'),
    ('3_Glimmering_Stiletto', '3_Glimmering_Stiletto_i50', 'Lucent Stiletto of the Hollow'),
    ('Gloom_Warder''s_Spear', 'Gloom_Warder''s_Spear_i50', 'Moonless Spear'),
    ('dbe_361405', 'dbe_361405_i50', 'Runed Circlet of Wyrdmark'),
    ('dbe_761285', 'dbe_761285_i50', 'Waystone Circlet'),
    ('Govannon Thorned Circlet', 'Govannon Thorned Circlet_i50', 'Wardened Wildroot Circlet'),
    ('BT_Green_Maw Wrap486', 'BT_Green_Maw Wrap486_i50', 'Greenwarden Vestment of the Wilds'),
    ('BT_Guardians_Gaze872', 'BT_Guardians_Gaze872_i50', 'Starforged Lostlight Greatblade'),
    ('BT_Arcane_Capall944', 'BT_Arcane_Capall944_i50', 'Lostlight Bracer'),
    ('dbe_353480', 'dbe_353480_i50', 'Silvered Coalheart Instrument'),
    ('Harvesting_Scythe_of_the_Eclipsed_Moon', 'Harvesting_Scythe_of_the_Eclipsed_Moon_i50', 'Mistbound Namestone Scythe'),
    ('Shimmering_Hauberk_of_Forlorn_Deeds', 'Shimmering_Hauberk_of_Forlorn_Deeds_i50', 'Namestone Hauberk of the Eclipse'),
    ('Shimmering_Hauberk_of_Forlorn_Souls1', 'Shimmering_Hauberk_of_Forlorn_Souls1_i50', 'Wildborn Spellwake Hauberk'),
    ('Hurionthexs_Belt_of_Intellect', 'Hurionthexs_Belt_of_Intellect_i50', 'Vigilant Namestone Belt'),
    ('dbe_651435', 'dbe_651435_i50', 'Vipersong Hammer of the Forge'),
    ('dbe_454690', 'dbe_454690_i50', 'Mirevenom Rapier'),
    ('Icy_Sapphire_Jewel1', 'Icy_Sapphire_Jewel1_i50', 'Wyrd Rimebound Jewel'),
    ('Inferno_Blast_Archmage_Focus_Runed_Staff', 'Inferno_Blast_Archmage_Focus_Runed_Staff_i50', 'Ashen Staff of the Wilds'),
    ('dbe_623886', 'dbe_623886_i50', 'Oldsong Necklace of the Grove'),
    ('3_shimmering_Iridescent_Sylph_Boots', '3_shimmering_Iridescent_Sylph_Boots_i50', 'Lucent Boots of the Veil'),
    ('dbe_645069', 'dbe_645069_i50', 'Ironbound Glimmering Gloves'),
    ('dbe_865872', 'dbe_865872_i50', 'Prism Hauberk'),
    ('3_Iridescent_Sylph_Warden_Gloves', '3_Iridescent_Sylph_Warden_Gloves_i50', 'Brightfall Gloves'),
    ('Jerkin_of_Demonic_Dreams', 'Jerkin_of_Demonic_Dreams_i50', 'Nether Jerkin'),
    ('3_Jerkin_of_the_Ghostly_Phantom_Soul', '3_Jerkin_of_the_Ghostly_Phantom_Soul_i50', 'Ironbound Astral Jerkin'),
    ('Jerkin_of_the_Ghostly_Soul', 'Jerkin_of_the_Ghostly_Soul_i50', 'Stormbound Aether Jerkin'),
    ('Jewel_of_the_Dread-stalker', 'Jewel_of_the_Dread-stalker_i50', 'Waystone Jewel of the Forge'),
    ('Juggernaut_Great_Falcata', 'Juggernaut_Great_Falcata_i50', 'Mistbound Sword of Wyrdmark'),
    ('Knobled_Great_Hammer', 'Knobled_Great_Hammer_i50', 'Gilded Regal Hammer'),
    ('dbe_542235', 'dbe_542235_i50', 'Waystone Hauberk'),
    ('BT_Leafy_Bind439', 'BT_Leafy_Bind439_i50', 'Runed Thornwake Club'),
    ('Legions_Flawless_Soul_Crusher', 'Legions_Flawless_Soul_Crusher_i50', 'Spellwake Hammer of the Vigil'),
    ('dbe_204072', 'dbe_204072_i50', 'Wildborn Starbound Scythe'),
    ('Luminescent_Sickle_of_the_Unicorn', 'Luminescent_Sickle_of_the_Unicorn_i50', 'Waystone Blade of the Oath'),
    ('BT_Luriquays_Bane190', 'BT_Luriquays_Bane190_i50', 'Namestone Sword'),
    ('BT_Luriquays_Echo778', 'BT_Luriquays_Echo778_i50', 'Feywoven Blade of Waystone'),
    ('BT_Luriquays_Essence570', 'BT_Luriquays_Essence570_i50', 'Wyrd Dagger of Lostlight'),
    ('BT_Luriquays_Reflection25', 'BT_Luriquays_Reflection25_i50', 'Namestone Hauberk of the Grove'),
    ('midnight vengeance falcata', 'midnight vengeance falcata_i50', 'Moonless Sword'),
    ('Mischievous_Bracer', 'Mischievous_Bracer_i50', 'Ancient Bracer of Wyrdmark'),
    ('Moonstruck_Mire_Hauberk', 'Moonstruck_Mire_Hauberk_i50', 'Oathmarked Waystone Hauberk'),
    ('Moonstruck_Mire_Jerkin', 'Moonstruck_Mire_Jerkin_i50', 'Oldsong Jerkin of the Star'),
    ('Moonstruck_Mire_Robe', 'Moonstruck_Mire_Robe_i50', 'Starforged Robe of Namestone'),
    ('Moonstruck_Mire_Vest', 'Moonstruck_Mire_Vest_i50', 'Oldsong Vest'),
    ('Netherworldy_Scale_Hauberk', 'Netherworldy_Scale_Hauberk_i50', 'Ancient Lostlight Hauberk'),
    ('BT_Nightfall_Gown532', 'BT_Nightfall_Gown532_i50', 'Umbral Staff of the Tempest'),
    ('dbe_646368', 'dbe_646368_i50', 'Palespite Spear'),
    ('dbe_777773', 'dbe_777773_i50', 'Vipersong Spear'),
    ('Noble_Arcane_Great_Sword', 'Noble_Arcane_Great_Sword_i50', 'Duskwrought Regal Greatblade'),
    ('Noble_Arcane_Rapier', 'Noble_Arcane_Rapier_i50', 'Regal Rapier of the Eclipse'),
    ('Noble_Arcane_Spear', 'Noble_Arcane_Spear_i50', 'Veiled Spear of Victory'),
    ('Noble_Arcane_Staff_of_Light', 'Noble_Arcane_Staff_of_Light_i50', 'Veiled Staff of Regal'),
    ('Noble_Arcane_Staff_of_Mana', 'Noble_Arcane_Staff_of_Mana_i50', 'Oathcrown Staff'),
    ('Noble_Arcane_War_Scythe', 'Noble_Arcane_War_Scythe_i50', 'Highborn Scythe of the Oath'),
    ('Olcasgean_Bark', 'Olcasgean_Bark_i50', 'Ancient Oldsong Cloak'),
    ('Olcasgean_Moss_Cloak', 'Olcasgean_Moss_Cloak_i50', 'Feybloom Cloak of the Forge'),
    ('dbe_103202', 'dbe_103202_i50', 'Wyrdmark Vestment'),
    ('dbe_77260', 'dbe_77260_i50', 'Namestone Spear of the Mirror'),
    ('dbe_769593', 'dbe_769593_i50', 'Ember Helm of the Veil'),
    ('dbe_755779', 'dbe_755779_i50', 'Cairn Oldsong Hauberk'),
    ('Pendant_of_Adroitness', 'Pendant_of_Adroitness_i50', 'Ancient Oldsong Pendant'),
    ('Primal_Corrupt_Warsword', 'Primal_Corrupt_Warsword_i50', 'Wardened Sword of Wyrdmark'),
    ('Primal_Great_Shard', 'Primal_Great_Shard_i50', 'Duskwrought Greatblade of Wyrdmark'),
    ('Primal_Great_Sword_of_Fire', 'Primal_Great_Sword_of_Fire_i50', 'Ashen Greatblade'),
    ('Primal_Waterwalker''s_Trident', 'Primal_Waterwalker''s_Trident_i50', 'Moonlit Wyrdmark Spear'),
    ('Prismatic_Falcata', 'Prismatic_Falcata_i50', 'Glimmering Sword'),
    ('dbe_589346', 'dbe_589346_i50', 'Ivory Silverglow Gloves'),
    ('dbe_493573', 'dbe_493573_i50', 'Glimmering Gloves of the Vigil'),
    ('Prismatic_Woven_Gloves', 'Prismatic_Woven_Gloves_i50', 'Hollow Glimmering Gloves'),
    ('Protector_of_Weary_Souls', 'Protector_of_Weary_Souls_i50', 'Glasslit Shield of Spellwake'),
    ('dbe_495191', 'dbe_495191_i50', 'Ancient Blade of Wyrdmark'),
    ('dbe_241705', 'dbe_241705_i50', 'Ironbound Deepforge Boots'),
    ('BT_Stormforged_Pubble982', 'BT_Stormforged_Pubble982_i50', 'Cairn Club of Lostlight'),
    ('dbe_523468', 'dbe_523468_i50', 'Ancient Blade of Waystone'),
    ('BT_Obsidian_Wraithveil215', 'BT_Obsidian_Wraithveil215_i50', 'Oldsong Ring of the Cairn'),
    ('dbe_146620', 'dbe_146620_i50', 'Feywoven Lucent Vest'),
    ('Rams_Folly', 'Rams_Folly_i50', 'Namestone Staff'),
    ('Ring_of_Lost_Valor', 'Ring_of_Lost_Valor_i50', 'Runed Namestone Ring'),
    ('Ring_of_Tarkaoz', 'Ring_of_Tarkaoz_i50', 'Wyrd Lostlight Ring'),
    ('Ring of Zo`arkat', 'Ring of Zo`arkat_i50', 'Wyrdmark Ring of the Barrow'),
    ('Robes_of_the_Diabolic1', 'Robes_of_the_Diabolic1_i50', 'Oathmarked Voidscar Robes'),
    ('dbe_777884', 'dbe_777884_i50', 'Highborn Sword'),
    ('Scaled_Sleeves_of_Eternal_Retribution', 'Scaled_Sleeves_of_Eternal_Retribution_i50', 'Vigilant Sleeves of Griefward'),
    ('BT_Searing_Stave511', 'BT_Searing_Stave511_i50', 'Hollow Shield of Coalheart'),
    ('3_Semi-Ethereal_Robe', '3_Semi-Ethereal_Robe_i50', 'Stormbound Robe of Waystone'),
    ('Shadow_Ring', 'Shadow_Ring_i50', 'Cairn Nightveil Ring'),
    ('shadowed_blackthorn_bow', 'shadowed_blackthorn_bow_i50', 'Moonless Bow of the Tempest'),
    ('Shadowed_Blackthorn_Stiletto', 'Shadowed_Blackthorn_Stiletto_i50', 'Duskwoven Stiletto'),
    ('Shadowed_Blackthorn_Sword', 'Shadowed_Blackthorn_Sword_i50', 'Cairn Sword of Moonless'),
    ('Shadowstrike_Ring', 'Shadowstrike_Ring_i50', 'Oathmarked Moonless Ring'),
    ('BT_Shadowveil_Mantle341', 'BT_Shadowveil_Mantle341_i50', 'Ivory Mantle of Umbral'),
    ('Shining Sheeroe Boots', 'Shining Sheeroe Boots_i50', 'Oldsong Boots'),
    ('Shield_of_Tornadic_Fury', 'Shield_of_Tornadic_Fury_i50', 'Mistbound Shield of Wyrdmark'),
    ('Shillelagh_of_Mighty_Blows', 'Shillelagh_of_Mighty_Blows_i50', 'Gilded Lostlight Shillelagh'),
    ('dbe_461124', 'dbe_461124_i50', 'Prism Rapier'),
    ('dbe_721073', 'dbe_721073_i50', 'Wyrd Lucent Cleaver'),
    ('dbe_112384', 'dbe_112384_i50', 'Feywoven Silverglow Mace'),
    ('dbe_225211', 'dbe_225211_i50', 'Lucent Sword of the Sepulcher'),
    ('dbe_816100', 'dbe_816100_i50', 'Gilded Dagger of Silverglow'),
    ('dbe_761397', 'dbe_761397_i50', 'Lucent Sword of the Forge'),
    ('dbe_587664', 'dbe_587664_i50', 'Stormbound Rapier of Prism'),
    ('dbe_159762', 'dbe_159762_i50', 'Prism Bow of the Warden'),
    ('dbe_309488', 'dbe_309488_i50', 'Wardened Brightfall Scythe'),
    ('dbe_940986', 'dbe_940986_i50', 'Wildborn Shillelagh of Silverglow'),
    ('dbe_270455', 'dbe_270455_i50', 'Gilded Shortblade of Glimmering'),
    ('dbe_727853', 'dbe_727853_i50', 'Brightfall Spear of the Crossing'),
    ('dbe_500065', 'dbe_500065_i50', 'Silvered Cleaver of Brightfall'),
    ('dbe_115863', 'dbe_115863_i50', 'Wardened Prism Blade'),
    ('Shimmering_Oros_Flawless_Stiletto_of_Night', 'Shimmering_Oros_Flawless_Stiletto_of_Night_i50', 'Lucent Stiletto of the Eclipse'),
    ('Saeor`s Flawless Searing Scythe', 'Saeor`s Flawless Searing Scythe_i50', 'Runed Prism Scythe'),
    ('BT_Hauntwood_Rod260', 'BT_Hauntwood_Rod260_i50', 'Wildborn Prism Spear'),
    ('dbe_622233', 'dbe_622233_i50', 'Wyrd Mace of Lucent'),
    ('BT_Wyrmstrike_Rapier329', 'BT_Wyrmstrike_Rapier329_i50', 'Duskwrought Mace of Brightfall'),
    ('Short_Sword_of_Eternal_Retribution', 'Short_Sword_of_Eternal_Retribution_i50', 'Oathbroken Shortblade'),
    ('alltafearann34_supgee', 'alltafearann34_supgee_i50', 'Spellwake Shroud'),
    ('Shroud_of_the_Shadow', 'Shroud_of_the_Shadow_i50', 'Umbral Shroud of the Forge'),
    ('BT_Feyweave_Jerkin635', 'BT_Feyweave_Jerkin635_i50', 'Duskwoven Leggings'),
    ('Hammer_of_Eternal_Retribution1', 'Hammer_of_Eternal_Retribution1_i50', 'Ruinous Hammer'),
    ('Smoldering_Crimson_Bow', 'Smoldering_Crimson_Bow_i50', 'Ashen Bow'),
    ('Soul_Glimmer', 'Soul_Glimmer_i50', 'Astral Blade'),
    ('BT_Soulwhisper_Vestment483', 'BT_Soulwhisper_Vestment483_i50', 'Soulweft Coif'),
    ('dbe_946214', 'dbe_946214_i50', 'Mistbound Spear of Oathbroken'),
    ('Spear_of_Victory', 'Spear_of_Victory_i50', 'Mistbound Regal Spear'),
    ('Spined_Piercer', 'Spined_Piercer_i50', 'Hollow Piercer of Lostlight'),
    ('Spraggon_Deterrent_Staff', 'Spraggon_Deterrent_Staff_i50', 'Oldsong Staff'),
    ('Staff_of_Begrudging_Fealty', 'Staff_of_Begrudging_Fealty_i50', 'Wyrdmark Staff of the Eclipse'),
    ('Stoney_Links_of_Magic', 'Stoney_Links_of_Magic_i50', 'Hollow Obsidian Necklace'),
    ('striated_blood_vine_crown', 'striated_blood_vine_crown_i50', 'Silent Crown of Bloodwake'),
    ('dbe_367342', 'dbe_367342_i50', 'Spellwake Hauberk'),
    ('dbe_886529', 'dbe_886529_i50', 'Glasslit Jerkin of Soulweft'),
    ('BT_Essenceweft_Choker426', 'BT_Essenceweft_Choker426_i50', 'Briar Shield of the Sepulcher'),
    ('dbe_909650', 'dbe_909650_i50', 'Ancient Spellwake Scythe'),
    ('dbe_2902', 'dbe_2902_i50', 'Warbound Sword'),
    ('Sword_of_Nuada', 'Sword_of_Nuada_i50', 'Lostlight Sword'),
    ('dbe_635916', 'dbe_635916_i50', 'Veiled Sword of Ruinous'),
    ('dbe_682810', 'dbe_682810_i50', 'Wyrdmark Sword of the Dream'),
    ('BT_Sylvan_Girth330', 'BT_Sylvan_Girth330_i50', 'Silent Hauberk of Thornwake'),
    ('dbe_620244', 'dbe_620244_i50', 'Wyrdmark Cap'),
    ('dbe_133600', 'dbe_133600_i50', 'Wyrdmark Leggings'),
    ('BT_Tethras_Veil388', 'BT_Tethras_Veil388_i50', 'Namestone Staff of the Dream'),
    ('Tiara_of_Eternal_Retribution2', 'Tiara_of_Eternal_Retribution2_i50', 'Runed Riftmarked Tiara'),
    ('BT_Moonshadow_Tinka249', 'BT_Moonshadow_Tinka249_i50', 'Ebon Hammer of the Vigil'),
    ('BT_Tinkas_Veil569', 'BT_Tinkas_Veil569_i50', 'Starforged Waystone Rapier'),
    ('Toad_Staff_of_Wandering', 'Toad_Staff_of_Wandering_i50', 'Ironbound Staff of Wyrdmark'),
    ('Treibh_Shaman_Deterrent_Staff', 'Treibh_Shaman_Deterrent_Staff_i50', 'Waystone Staff'),
    ('BT_Twilight_Slayers390', 'BT_Twilight_Slayers390_i50', 'Aether Sword of the Dream'),
    ('Twinkling_Tiara', 'Twinkling_Tiara_i50', 'Gilded Tiara of Glimmering'),
    ('Verdant Belt', 'Verdant Belt_i50', 'Silent Belt of Feybloom'),
    ('Verdant_Honor', 'Verdant_Honor_i50', 'Briar Greatblade'),
    ('dbe_256638', 'dbe_256638_i50', 'Wildroot Greatblade'),
    ('Verdant_Mace', 'Verdant_Mace_i50', 'Runed Mace of Thornwake'),
    ('Vest_of_Hateful_Deceit', 'Vest_of_Hateful_Deceit_i50', 'Ironbound Vest of Wyrdmark'),
    ('3_Vest_of_The_Veil_Warder', '3_Vest_of_The_Veil_Warder_i50', 'Ebon Vest of Namestone'),
    ('dbe_894112', 'dbe_894112_i50', 'Oldsong Vest II'),
    ('Vine_Wrapped_Drum', 'Vine_Wrapped_Drum_i50', 'Greenwarden Drum of the Star'),
    ('BT_Viridian_Clasp646', 'BT_Viridian_Clasp646_i50', 'Vigilant Clasp of Waystone'),
    ('BT_Volcanic_Deflector807', 'BT_Volcanic_Deflector807_i50', 'Runed Ember Sword'),
    ('BT_Soulshroud_Helm353', 'BT_Soulshroud_Helm353_i50', 'Duskwrought Shield of Thornwake'),
    ('shimmering_Warshade_Flute', 'shimmering_Warshade_Flute_i50', 'Starforged Oldsong Flute'),
    ('dbe_576038', 'dbe_576038_i50', 'Duskwoven Staff'),
    ('Welkin_Gauntlets', 'Welkin_Gauntlets_i50', 'Moonlit Gauntlets of Starbound'),
    ('Welkin_Helm', 'Welkin_Helm_i50', 'Oathmarked Helm of Soulweft'),
    ('BT_Luriquays_Whisper606', 'BT_Luriquays_Whisper606_i50', 'Ancient Staff of Lostlight'),
    ('Wintry_Effluvium_Recurve_Bow', 'Wintry_Effluvium_Recurve_Bow_i50', 'Coldstar Bow of the Oath'),
    ('dbe_511973', 'dbe_511973_i50', 'Noble Crown'),
    ('BT_Wraithskin_Tunic308', 'BT_Wraithskin_Tunic308_i50', 'Wyrdmark Tunic'),
    ('Writhing_Tether_snapper', 'Writhing_Tether_snapper_i50', 'Lostlight Cleaver of the Mirror'),
    ('Zilistiphles_Bracer', 'Zilistiphles_Bracer_i50', 'Ebon Oldsong Bracer');

CREATE TEMPORARY TABLE bt_endgame_source_items AS
SELECT
    si.ItemTemplateID,
    aliases.ClonedItemTemplateID,
    si.ItemName,
    aliases.AliasName,
    si.ItemType,
    si.LootListId
FROM bt_endgame_all_source_items si
JOIN bt_endgame_item_aliases aliases
    ON aliases.OriginalItemTemplateID = si.ItemTemplateID;

CREATE TEMPORARY TABLE bt_endgame_source_loot_lists AS
SELECT DISTINCT LootListId
FROM bt_endgame_source_items;

CREATE TEMPORARY TABLE bt_endgame_candidate_mob_zones AS
SELECT
    sl.LootListId,
    z.ZoneID,
    z.Name AS ZoneName,
    COUNT(*) AS MatchCount
FROM bt_endgame_source_loot_lists sl
JOIN mob m ON m.LootListID = sl.LootListId
JOIN zones z
    ON z.RegionID = m.Region
   AND FLOOR(m.X / 8192) >= z.OffsetX
   AND FLOOR(m.X / 8192) < z.OffsetX + z.Width
   AND FLOOR(m.Y / 8192) >= z.OffsetY
   AND FLOOR(m.Y / 8192) < z.OffsetY + z.Height
GROUP BY sl.LootListId, z.ZoneID, z.Name

UNION ALL

SELECT
    sl.LootListId,
    z.ZoneID,
    z.Name AS ZoneName,
    COUNT(*) AS MatchCount
FROM bt_endgame_source_loot_lists sl
JOIN mob m ON m.Name = sl.LootListId
JOIN zones z
    ON z.RegionID = m.Region
   AND FLOOR(m.X / 8192) >= z.OffsetX
   AND FLOOR(m.X / 8192) < z.OffsetX + z.Width
   AND FLOOR(m.Y / 8192) >= z.OffsetY
   AND FLOOR(m.Y / 8192) < z.OffsetY + z.Height
GROUP BY sl.LootListId, z.ZoneID, z.Name

UNION ALL

SELECT
    sl.LootListId,
    z.ZoneID,
    z.Name AS ZoneName,
    COUNT(*) AS MatchCount
FROM bt_endgame_source_loot_lists sl
JOIN mobxloottemplate mx ON mx.LootTemplateName = sl.LootListId
JOIN mob m ON m.Name = mx.MobName
JOIN zones z
    ON z.RegionID = m.Region
   AND FLOOR(m.X / 8192) >= z.OffsetX
   AND FLOOR(m.X / 8192) < z.OffsetX + z.Width
   AND FLOOR(m.Y / 8192) >= z.OffsetY
   AND FLOOR(m.Y / 8192) < z.OffsetY + z.Height
GROUP BY sl.LootListId, z.ZoneID, z.Name;

CREATE TEMPORARY TABLE bt_endgame_ranked_zone_candidates AS
SELECT
    totals.LootListId,
    totals.ZoneID,
    totals.ZoneName,
    totals.MatchCount,
    ROW_NUMBER() OVER (
        PARTITION BY totals.LootListId
        ORDER BY totals.MatchCount DESC, totals.ZoneName, totals.ZoneID
    ) AS ZoneRank
FROM (
    SELECT
        LootListId,
        ZoneID,
        ZoneName,
        SUM(MatchCount) AS MatchCount
    FROM bt_endgame_candidate_mob_zones
    GROUP BY LootListId, ZoneID, ZoneName
) totals;

CREATE TEMPORARY TABLE bt_endgame_item_zones AS
SELECT
    si.ItemTemplateID,
    si.ClonedItemTemplateID,
    si.ItemName,
    si.AliasName,
    si.ItemType,
    COALESCE(rz.ZoneID, 0) AS ZoneID,
    COALESCE(rz.ZoneName, 'Unmapped Loot') AS ZoneName
FROM bt_endgame_source_items si
LEFT JOIN bt_endgame_ranked_zone_candidates rz
    ON rz.LootListId = si.LootListId
   AND rz.ZoneRank = 1;

CREATE TEMPORARY TABLE bt_endgame_item_type_pages AS
SELECT
    ordered.ZoneID,
    ordered.ZoneName,
    ordered.ItemType,
    FLOOR(ordered.TypeIndex / @bt_max_pages) AS SplitIndex,
    MOD(ordered.TypeIndex, @bt_max_pages) AS PageNumber
FROM (
    SELECT
        distinct_types.ZoneID,
        distinct_types.ZoneName,
        distinct_types.ItemType,
        ROW_NUMBER() OVER (
            PARTITION BY distinct_types.ZoneID, distinct_types.ZoneName
            ORDER BY distinct_types.ItemType
        ) - 1 AS TypeIndex
    FROM (
        SELECT DISTINCT ZoneID, ZoneName, ItemType
        FROM bt_endgame_item_zones
    ) distinct_types
) ordered;

CREATE TEMPORARY TABLE bt_endgame_ranked_items AS
SELECT
    iz.ZoneID,
    iz.ZoneName,
    iz.ItemType,
    iz.ItemTemplateID,
    iz.ClonedItemTemplateID,
    iz.ItemName,
    iz.AliasName,
    itp.SplitIndex,
    itp.PageNumber,
    ROW_NUMBER() OVER (
        PARTITION BY iz.ZoneID, iz.ZoneName, iz.ItemType
        ORDER BY iz.AliasName, iz.ClonedItemTemplateID
    ) - 1 AS SlotPosition
FROM bt_endgame_item_zones iz
JOIN bt_endgame_item_type_pages itp
    ON itp.ZoneID = iz.ZoneID
   AND itp.ZoneName = iz.ZoneName
   AND itp.ItemType = iz.ItemType;

CREATE TEMPORARY TABLE bt_endgame_merchants (
    MerchantIndex int NOT NULL,
    ItemListID varchar(255) NOT NULL,
    MobId varchar(255) NOT NULL,
    ZoneID int NOT NULL,
    ZoneName varchar(255) NOT NULL,
    SplitIndex int NOT NULL,
    ExpectedItemCount int NOT NULL,
    Name varchar(255) NOT NULL,
    GuildName varchar(255) NOT NULL,
    X int NOT NULL,
    Y int NOT NULL,
    Z int NOT NULL,
    Heading smallint unsigned NOT NULL,
    Model smallint unsigned NOT NULL,
    PRIMARY KEY (MerchantIndex),
    KEY IX_bt_endgame_merchants_zone (ZoneID, ZoneName, SplitIndex)
);

INSERT INTO bt_endgame_merchants (
    MerchantIndex,
    ItemListID,
    MobId,
    ZoneID,
    ZoneName,
    SplitIndex,
    ExpectedItemCount,
    Name,
    GuildName,
    X,
    Y,
    Z,
    Heading,
    Model
) VALUES
    (0,  CONCAT(@bt_prefix, '001'), CONCAT(@bt_prefix, 'mob_001'), 205, 'Bog of Cullen',        0, 9,  'Branwen Mirekeep',    'Bog of Cullen Merchant I',       611425, 772575, 4469, 3578, 338),
    (1,  CONCAT(@bt_prefix, '002'), CONCAT(@bt_prefix, 'mob_002'), 205, 'Bog of Cullen',        1, 4,  'Eleri Reedbinder',    'Bog of Cullen Merchant II',      611545, 772575, 4469, 3578, 552),
    (2,  CONCAT(@bt_prefix, '003'), CONCAT(@bt_prefix, 'mob_003'), 212, 'Breifine',             0, 11, 'Aedhan Valehand',     'Breifine Merchant I',            611305, 772575, 4469, 3578, 748),
    (3,  CONCAT(@bt_prefix, '004'), CONCAT(@bt_prefix, 'mob_004'), 212, 'Breifine',             1, 2,  'Mairead Hillledger',  'Breifine Merchant II',           611425, 772695, 4469, 3578, 1109),
    (4,  CONCAT(@bt_prefix, '005'), CONCAT(@bt_prefix, 'mob_005'), 208, 'Cursed Forest',        0, 17, 'Morna Darkbough',     'Cursed Forest Merchant I',       611425, 772455, 4469, 3578, 719),
    (5,  CONCAT(@bt_prefix, '006'), CONCAT(@bt_prefix, 'mob_006'), 208, 'Cursed Forest',        1, 12, 'Cian Shadowcache',    'Cursed Forest Merchant II',      611545, 772695, 4469, 3578, 678),
    (6,  CONCAT(@bt_prefix, '007'), CONCAT(@bt_prefix, 'mob_007'), 208, 'Cursed Forest',        2, 2,  'Nuala Rootkeeper',    'Cursed Forest Merchant III',     611305, 772695, 4469, 3578, 1158),
    (7,  CONCAT(@bt_prefix, '008'), CONCAT(@bt_prefix, 'mob_008'), 249, 'Darkness Falls',       0, 51, 'Velan Duskscrip',     'Darkness Falls Merchant I',      611545, 772455, 4469, 3578, 5),
    (8,  CONCAT(@bt_prefix, '009'), CONCAT(@bt_prefix, 'mob_009'), 249, 'Darkness Falls',       1, 11, 'Sariel Ashledger',    'Darkness Falls Merchant II',     611305, 772455, 4469, 3578, 963),
    (9,  CONCAT(@bt_prefix, '010'), CONCAT(@bt_prefix, 'mob_010'), 246, 'Dodens Gruva',         0, 8,  'Hrolf Deepdelver',    'Dodens Gruva Merchant I',        611665, 772575, 4469, 3578, 137),
    (10, CONCAT(@bt_prefix, '011'), CONCAT(@bt_prefix, 'mob_011'), 246, 'Dodens Gruva',         1, 1,  'Astrid Veinward',     'Dodens Gruva Merchant II',       611185, 772575, 4469, 3578, 801),
    (11, CONCAT(@bt_prefix, '012'), CONCAT(@bt_prefix, 'mob_012'), 214, 'Emain Macha',          0, 3,  'Siofra Spearleaf',    'Emain Macha Merchant',           611425, 772815, 4469, 3578, 221),
    (12, CONCAT(@bt_prefix, '013'), CONCAT(@bt_prefix, 'mob_013'), 180, 'Fomor',                0, 3,  'Brennus Tidebound',   'Fomor Merchant',                 611425, 772335, 4469, 3578, 344),
    (13, CONCAT(@bt_prefix, '014'), CONCAT(@bt_prefix, 'mob_014'), 11,  'Forest Sauvage',       0, 2,  'Ysane Thornward',     'Forest Sauvage Merchant',        611665, 772695, 4469, 3578, 449),
    (14, CONCAT(@bt_prefix, '015'), CONCAT(@bt_prefix, 'mob_015'), 277, 'Hall of the Corrupt',  0, 8,  'Caldus Sinwarden',    'Hall of the Corrupt Merchant',   611185, 772695, 4469, 3578, 365),
    (15, CONCAT(@bt_prefix, '016'), CONCAT(@bt_prefix, 'mob_016'), 276, 'Marfach Caverns',      0, 11, 'Nessa Stonewhisper',  'Marfach Caverns Merchant',       611665, 772455, 4469, 3578, 184),
    (16, CONCAT(@bt_prefix, '017'), CONCAT(@bt_prefix, 'mob_017'), 115, 'Odin''s Gate',         0, 3,  'Eirik Snowward',      'Odin''s Gate Merchant',          611185, 772455, 4469, 3578, 338),
    (17, CONCAT(@bt_prefix, '018'), CONCAT(@bt_prefix, 'mob_018'), 244, 'Passage of Conflict',  0, 5,  'Maelduin Warledger',  'Passage of Conflict Merchant',   611665, 772815, 4469, 3578, 552),
    (18, CONCAT(@bt_prefix, '019'), CONCAT(@bt_prefix, 'mob_019'), 216, 'Sheeroe Hills',        0, 16, 'Caerwyn Hillweave',   'Sheeroe Hills Merchant I',       611185, 772815, 4469, 3578, 748),
    (19, CONCAT(@bt_prefix, '020'), CONCAT(@bt_prefix, 'mob_020'), 216, 'Sheeroe Hills',        1, 15, 'Oran Briarvault',     'Sheeroe Hills Merchant II',      611425, 772935, 4469, 3578, 1109),
    (20, CONCAT(@bt_prefix, '021'), CONCAT(@bt_prefix, 'mob_021'), 248, 'Summoner''s Hall',     0, 17, 'Orlaith Runeveil',    'Summoner''s Hall Merchant I',    611425, 772215, 4469, 3578, 719),
    (21, CONCAT(@bt_prefix, '022'), CONCAT(@bt_prefix, 'mob_022'), 248, 'Summoner''s Hall',     1, 5,  'Faelan Starbinder',   'Summoner''s Hall Merchant II',   611545, 772815, 4469, 3578, 678),
    (22, CONCAT(@bt_prefix, '023'), CONCAT(@bt_prefix, 'mob_023'), 190, 'Tur Suil',             0, 5,  'Fintan Spirekeeper',  'Tur Suil Merchant',              611305, 772815, 4469, 3578, 1158),
    (23, CONCAT(@bt_prefix, '024'), CONCAT(@bt_prefix, 'mob_024'), 0,   'Unmapped Loot',        0, 38, 'Arawn Lostledger',    'Unmapped Loot Merchant I',       611545, 772335, 4469, 3578, 5),
    (24, CONCAT(@bt_prefix, '025'), CONCAT(@bt_prefix, 'mob_025'), 0,   'Unmapped Loot',        1, 12, 'Etain Greycache',     'Unmapped Loot Merchant II',      611305, 772335, 4469, 3578, 963),
    (25, CONCAT(@bt_prefix, '026'), CONCAT(@bt_prefix, 'mob_026'), 0,   'Unmapped Loot',        2, 6,  'Ruairi Nullward',     'Unmapped Loot Merchant III',     611665, 772335, 4469, 3578, 137);

START TRANSACTION;

DELETE FROM mob
WHERE Mob_ID LIKE CONCAT(@bt_prefix, 'mob_%')
   OR (
        ClassType = 'DOL.GS.GameMerchant'
        AND ItemsListTemplateID LIKE CONCAT(@bt_prefix, '%')
   );

DELETE FROM merchantitem
WHERE ItemListID LIKE CONCAT(@bt_prefix, '%')
   OR MerchantItem_ID LIKE CONCAT(@bt_prefix, '%');

DELETE it
FROM itemtemplate it
JOIN bt_endgame_item_aliases aliases
    ON aliases.ClonedItemTemplateID = it.Id_nb
WHERE it.PackageID = 'temporary_i50';

INSERT INTO itemtemplate (
    Id_nb,
    TranslationId,
    Name,
    ExamineArticle,
    MessageArticle,
    Level,
    Durability,
    MaxDurability,
    IsNotLosingDur,
    `Condition`,
    MaxCondition,
    Quality,
    DPS_AF,
    SPD_ABS,
    Hand,
    Type_Damage,
    Object_Type,
    Item_Type,
    Color,
    Emblem,
    Effect,
    Weight,
    Model,
    Extension,
    Bonus,
    Bonus1,
    Bonus2,
    Bonus3,
    Bonus4,
    Bonus5,
    Bonus6,
    Bonus7,
    Bonus8,
    Bonus9,
    Bonus10,
    ExtraBonus,
    Bonus1Type,
    Bonus2Type,
    Bonus3Type,
    Bonus4Type,
    Bonus5Type,
    Bonus6Type,
    Bonus7Type,
    Bonus8Type,
    Bonus9Type,
    Bonus10Type,
    ExtraBonusType,
    CanUseEvery,
    SpellID,
    Charges,
    MaxCharges,
    SpellID1,
    Charges1,
    MaxCharges1,
    ProcChance,
    ProcSpellID,
    ProcSpellID1,
    PoisonSpellID,
    PoisonCharges,
    PoisonMaxCharges,
    IsPickable,
    IsDropable,
    CanDropAsLoot,
    IsTradable,
    IsInGame,
    Price,
    MaxCount,
    IsIndestructible,
    PackSize,
    Realm,
    AllowedClasses,
    Flags,
    BonusLevel,
    LevelRequirement,
    PackageID,
    Description,
    ClassType,
    SalvageYieldID,
    LastTimeRowUpdated,
    ItemTemplate_ID,
    SalvageExtension,
    Utility,
    GeneratedSalvage,
    DropsInGame
)
SELECT
    aliases.ClonedItemTemplateID AS Id_nb,
    it.TranslationId,
    aliases.AliasName AS Name,
    it.ExamineArticle,
    it.MessageArticle,
    it.Level,
    it.Durability,
    it.MaxDurability,
    it.IsNotLosingDur,
    it.`Condition`,
    it.MaxCondition,
    it.Quality,
    it.DPS_AF,
    it.SPD_ABS,
    it.Hand,
    it.Type_Damage,
    it.Object_Type,
    it.Item_Type,
    it.Color,
    it.Emblem,
    it.Effect,
    it.Weight,
    it.Model,
    it.Extension,
    it.Bonus,
    it.Bonus1,
    it.Bonus2,
    it.Bonus3,
    it.Bonus4,
    it.Bonus5,
    it.Bonus6,
    it.Bonus7,
    it.Bonus8,
    it.Bonus9,
    it.Bonus10,
    it.ExtraBonus,
    it.Bonus1Type,
    it.Bonus2Type,
    it.Bonus3Type,
    it.Bonus4Type,
    it.Bonus5Type,
    it.Bonus6Type,
    it.Bonus7Type,
    it.Bonus8Type,
    it.Bonus9Type,
    it.Bonus10Type,
    it.ExtraBonusType,
    it.CanUseEvery,
    it.SpellID,
    it.Charges,
    it.MaxCharges,
    it.SpellID1,
    it.Charges1,
    it.MaxCharges1,
    it.ProcChance,
    it.ProcSpellID,
    it.ProcSpellID1,
    it.PoisonSpellID,
    it.PoisonCharges,
    it.PoisonMaxCharges,
    it.IsPickable,
    it.IsDropable,
    it.CanDropAsLoot,
    it.IsTradable,
    it.IsInGame,
    it.Price,
    it.MaxCount,
    it.IsIndestructible,
    it.PackSize,
    it.Realm,
    it.AllowedClasses,
    it.Flags,
    it.BonusLevel,
    it.LevelRequirement,
    'temporary_i50' AS PackageID,
    it.Description,
    it.ClassType,
    it.SalvageYieldID,
    it.LastTimeRowUpdated,
    aliases.ClonedItemTemplateID AS ItemTemplate_ID,
    it.SalvageExtension,
    it.Utility,
    it.GeneratedSalvage,
    it.DropsInGame
FROM itemtemplate it
JOIN bt_endgame_item_aliases aliases
    ON aliases.OriginalItemTemplateID = it.Id_nb;

INSERT INTO merchantitem (
    MerchantItem_ID,
    ItemListID,
    ItemTemplateID,
    PageNumber,
    SlotPosition,
    LastTimeRowUpdated,
    Price,
    StockCount
)
SELECT
    CONCAT(
        m.ItemListID,
        '_p',
        LPAD(ri.PageNumber + 1, 2, '0'),
        '_s',
        LPAD(ri.SlotPosition + 1, 2, '0')
    ) AS MerchantItem_ID,
    m.ItemListID,
    ri.ClonedItemTemplateID,
    ri.PageNumber,
    ri.SlotPosition,
    UTC_TIMESTAMP() AS LastTimeRowUpdated,
    0 AS Price,
    1 AS StockCount
FROM bt_endgame_ranked_items ri
JOIN bt_endgame_merchants m
    ON m.ZoneID = ri.ZoneID
   AND m.ZoneName = ri.ZoneName
   AND m.SplitIndex = ri.SplitIndex
ORDER BY m.MerchantIndex, PageNumber, SlotPosition;

INSERT INTO mob (
    ClassType,
    TranslationId,
    Name,
    Suffix,
    Guild,
    ExamineArticle,
    MessageArticle,
    X,
    Y,
    Z,
    Speed,
    Heading,
    Region,
    Model,
    Size,
    Strength,
    Constitution,
    Dexterity,
    Quickness,
    Intelligence,
    Piety,
    Empathy,
    Charisma,
    Level,
    Realm,
    EquipmentTemplateID,
    ItemsListTemplateID,
    NPCTemplateID,
    Race,
    Flags,
    AggroLevel,
    AggroRange,
    MeleeDamageType,
    RespawnInterval,
    FactionID,
    BodyType,
    HouseNumber,
    Brain,
    PathID,
    MaxDistance,
    OwnerID,
    RoamingRange,
    IsCloakHoodUp,
    Gender,
    PackageID,
    VisibleWeaponSlots,
    LastTimeRowUpdated,
    Mob_ID,
    GeneratedLevel,
    LootListID,
    ExplorationChestEnabled,
    ExplorationChestTag,
    LastKilledTime
)
SELECT
    'DOL.GS.GameMerchant' AS ClassType,
    '' AS TranslationId,
    Name,
    '' AS Suffix,
    GuildName AS Guild,
    '' AS ExamineArticle,
    '' AS MessageArticle,
    X,
    Y,
    Z,
    200 AS Speed,
    Heading,
    240 AS Region,
    Model,
    50 AS Size,
    30 AS Strength,
    30 AS Constitution,
    30 AS Dexterity,
    30 AS Quickness,
    30 AS Intelligence,
    30 AS Piety,
    30 AS Empathy,
    30 AS Charisma,
    50 AS Level,
    @bt_endgame_realm AS Realm,
    '' AS EquipmentTemplateID,
    ItemListID AS ItemsListTemplateID,
    -1 AS NPCTemplateID,
    0 AS Race,
    0 AS Flags,
    0 AS AggroLevel,
    0 AS AggroRange,
    2 AS MeleeDamageType,
    -1 AS RespawnInterval,
    0 AS FactionID,
    0 AS BodyType,
    0 AS HouseNumber,
    '' AS Brain,
    '' AS PathID,
    0 AS MaxDistance,
    '' AS OwnerID,
    0 AS RoamingRange,
    0 AS IsCloakHoodUp,
    0 AS Gender,
    '' AS PackageID,
    0 AS VisibleWeaponSlots,
    UTC_TIMESTAMP() AS LastTimeRowUpdated,
    MobId AS Mob_ID,
    0 AS GeneratedLevel,
    ZoneName AS LootListID,
    0 AS ExplorationChestEnabled,
    '' AS ExplorationChestTag,
    NULL AS LastKilledTime
FROM bt_endgame_merchants
ORDER BY MerchantIndex;

COMMIT;

SELECT
    @bt_endgame_realm AS EndgameRealm,
    @bt_prefix AS GeneratedPrefix,
    (SELECT COUNT(*) FROM bt_endgame_merchants) AS HardcodedMerchantCount,
    (SELECT SUM(ExpectedItemCount) FROM bt_endgame_merchants) AS ExpectedItemCount,
    (
        SELECT COUNT(*)
        FROM bt_endgame_ranked_items ri
        JOIN bt_endgame_merchants m
            ON m.ZoneID = ri.ZoneID
           AND m.ZoneName = ri.ZoneName
           AND m.SplitIndex = ri.SplitIndex
    ) AS MatchedItemCount,
    (
        SELECT COUNT(*)
        FROM bt_endgame_ranked_items ri
        LEFT JOIN bt_endgame_merchants m
            ON m.ZoneID = ri.ZoneID
           AND m.ZoneName = ri.ZoneName
           AND m.SplitIndex = ri.SplitIndex
        WHERE m.MerchantIndex IS NULL
    ) AS UnmatchedItemCount,
    (
        SELECT COUNT(*)
        FROM bt_endgame_all_source_items si
        LEFT JOIN bt_endgame_item_aliases aliases
            ON aliases.OriginalItemTemplateID = si.ItemTemplateID
        WHERE aliases.OriginalItemTemplateID IS NULL
    ) AS UnaliasedSourceItemCount,
    (
        SELECT COUNT(*)
        FROM itemtemplate it
        JOIN bt_endgame_item_aliases aliases
            ON aliases.ClonedItemTemplateID = it.Id_nb
        WHERE it.PackageID = 'temporary_i50'
    ) AS ClonedItemTemplateCount,
    (SELECT MIN(GuildName) FROM bt_endgame_merchants) AS FirstGuildName,
    (SELECT MAX(GuildName) FROM bt_endgame_merchants) AS LastGuildName;

DROP TEMPORARY TABLE IF EXISTS bt_endgame_all_source_items;
DROP TEMPORARY TABLE IF EXISTS bt_endgame_item_aliases;
DROP TEMPORARY TABLE IF EXISTS bt_endgame_source_items;
DROP TEMPORARY TABLE IF EXISTS bt_endgame_source_loot_lists;
DROP TEMPORARY TABLE IF EXISTS bt_endgame_candidate_mob_zones;
DROP TEMPORARY TABLE IF EXISTS bt_endgame_ranked_zone_candidates;
DROP TEMPORARY TABLE IF EXISTS bt_endgame_item_zones;
DROP TEMPORARY TABLE IF EXISTS bt_endgame_item_type_pages;
DROP TEMPORARY TABLE IF EXISTS bt_endgame_ranked_items;
DROP TEMPORARY TABLE IF EXISTS bt_endgame_merchants;
