-- Update free item models to the highest-level crafted visual match.
-- Free items are realm 0, so this script matches crafted visuals by slot/type data rather than free-item realm.
-- Selection rule: same Object_Type + Item_Type, same Type_Damage when a crafted match exists,
-- then highest crafted item Level, then a small name-preference pass for ambiguous ties, then CraftingLevel.

-- Free Chain Arms -> arcanium improved mail sleeves (realm 1, level 51, crafting 1100)
UPDATE itemtemplate SET Model = 183 WHERE Id_nb = 'free_chain_arms';

-- Free Chain Boots -> arcanium improved mail boots (realm 1, level 51, crafting 1065)
UPDATE itemtemplate SET Model = 185 WHERE Id_nb = 'free_chain_boots';

-- Free Chain Gloves -> arcanium improved mail gloves (realm 1, level 51, crafting 1035)
UPDATE itemtemplate SET Model = 184 WHERE Id_nb = 'free_chain_gloves';

-- Free Chain Helm -> arcanium improved mail coif (realm 1, level 51, crafting 1050)
UPDATE itemtemplate SET Model = 63 WHERE Id_nb = 'free_chain_helm';

-- Free Chain Legs -> arcanium improved mail leggings (realm 1, level 51, crafting 1085)
UPDATE itemtemplate SET Model = 182 WHERE Id_nb = 'free_chain_legs';

-- Free Chain Vest -> arcanium improved mail hauberk (realm 1, level 51, crafting 1115)
UPDATE itemtemplate SET Model = 181 WHERE Id_nb = 'free_chain_vest';

-- Free Cloth Arms -> silksteel double stitched quilted sleeves (realm 1, level 51, crafting 1100)
UPDATE itemtemplate SET Model = 141 WHERE Id_nb = 'free_cloth_arms';

-- Free Cloth Boots -> silksteel double stitched quilted boots (realm 1, level 51, crafting 1065)
UPDATE itemtemplate SET Model = 143 WHERE Id_nb = 'free_cloth_boots';

-- Free Cloth Gloves -> silksteel double stitched quilted gloves (realm 1, level 51, crafting 1035)
UPDATE itemtemplate SET Model = 142 WHERE Id_nb = 'free_cloth_gloves';

-- Free Cloth Helm -> silksteel double stitched quilted cap (realm 1, level 51, crafting 1050)
UPDATE itemtemplate SET Model = 823 WHERE Id_nb = 'free_cloth_helm';

-- Free Cloth Legs -> silksteel double stitched quilted pants (realm 1, level 51, crafting 1085)
UPDATE itemtemplate SET Model = 140 WHERE Id_nb = 'free_cloth_legs';

-- Free Cloth Vest -> silksteel double stitched quilted vest (realm 1, level 51, crafting 1115)
UPDATE itemtemplate SET Model = 139 WHERE Id_nb = 'free_cloth_vest';

-- Free Crush Alb -> arcanium fortified hammer (realm 1, level 51, crafting 1030)
UPDATE itemtemplate SET Model = 461 WHERE Id_nb = 'free_crush_alb';

-- Free Crush Hib -> arcanite fortified hammer (realm 3, level 51, crafting 1030)
UPDATE itemtemplate SET Model = 12 WHERE Id_nb = 'free_crush_hib';

-- Free Crush Mid -> arcanium fortified pick hammer (realm 2, level 51, crafting 1030)
UPDATE itemtemplate SET Model = 641 WHERE Id_nb = 'free_crush_mid';

-- Free Crush Polearm -> arcanium fortified lucerne hammer (realm 1, level 51, crafting 1030)
UPDATE itemtemplate SET Model = 70 WHERE Id_nb = 'free_crush_polearm';

-- Free Harp -> duskwood harp (realm 1, level 51, crafting 1025)
UPDATE itemtemplate SET Model = 3688 WHERE Id_nb = 'free_harp';

-- Free Large Shield -> duskwood exceptional large round shield (realm 1, level 51, crafting 995)
UPDATE itemtemplate SET Model = 1077 WHERE Id_nb = 'free_large_shield';

-- Free Leather Arms -> tempered padded leather sleeves (realm 1, level 51, crafting 1100)
UPDATE itemtemplate SET Model = 136 WHERE Id_nb = 'free_leather_arms';

-- Free Leather Boots -> tempered padded leather boots (realm 1, level 51, crafting 1065)
UPDATE itemtemplate SET Model = 138 WHERE Id_nb = 'free_leather_boots';

-- Free Leather Gloves -> tempered padded leather gloves (realm 1, level 51, crafting 1035)
UPDATE itemtemplate SET Model = 137 WHERE Id_nb = 'free_leather_gloves';

-- Free Leather Helm -> tempered padded leather helm (realm 1, level 51, crafting 1050)
UPDATE itemtemplate SET Model = 62 WHERE Id_nb = 'free_leather_helm';

-- Free Leather Legs -> tempered padded leather leggings (realm 1, level 51, crafting 1085)
UPDATE itemtemplate SET Model = 135 WHERE Id_nb = 'free_leather_legs';

-- Free Leather Vest -> tempered padded leather jerkin (realm 1, level 51, crafting 1115)
UPDATE itemtemplate SET Model = 134 WHERE Id_nb = 'free_leather_vest';

-- Free Long Bow -> duskwood fortified long bow (realm 1, level 51, crafting 1030)
UPDATE itemtemplate SET Model = 570 WHERE Id_nb = 'free_long_bow';

-- Free Medium Shield -> duskwood exceptional heater shield (realm 1, level 51, crafting 995)
UPDATE itemtemplate SET Model = 1050 WHERE Id_nb = 'free_medium_shield';

-- Free Plate Arms -> arcanium full plate vambraces (realm 1, level 51, crafting 1100)
UPDATE itemtemplate SET Model = 88 WHERE Id_nb = 'free_plate_arms';

-- Free Plate Boots -> arcanium full plate boots (realm 1, level 51, crafting 1065)
UPDATE itemtemplate SET Model = 90 WHERE Id_nb = 'free_plate_boots';

-- Free Plate Gloves -> arcanium full plate gauntlets (realm 1, level 51, crafting 1035)
UPDATE itemtemplate SET Model = 89 WHERE Id_nb = 'free_plate_gloves';

-- Free Plate Helm -> arcanium full plate helm (realm 1, level 51, crafting 1050)
UPDATE itemtemplate SET Model = 93 WHERE Id_nb = 'free_plate_helm';

-- Free Plate Legs -> arcanium full plate greaves (realm 1, level 51, crafting 1085)
UPDATE itemtemplate SET Model = 87 WHERE Id_nb = 'free_plate_legs';

-- Free Plate Vest -> arcanium full plate breastplate (realm 1, level 51, crafting 1115)
UPDATE itemtemplate SET Model = 86 WHERE Id_nb = 'free_plate_vest';

-- Free Recurved Bow -> duskwood fortified recurve bow (realm 3, level 51, crafting 1030)
UPDATE itemtemplate SET Model = 570 WHERE Id_nb = 'free_recurved_bow';

-- Free Scythe -> arcanite fortified war scythe (realm 3, level 51, crafting 1030)
UPDATE itemtemplate SET Model = 932 WHERE Id_nb = 'free_scythe';

-- Free Short Bow -> duskwood fortified short bow (realm 3, level 51, crafting 1030)
UPDATE itemtemplate SET Model = 471 WHERE Id_nb = 'free_short_bow';

-- Free Slash Alb -> arcanium fortified short sword (realm 1, level 51, crafting 1030)
UPDATE itemtemplate SET Model = 445 WHERE Id_nb = 'free_slash_alb';

-- Free Slash Claw -> arcanium fortified moon claw (realm 2, level 51, crafting 1030)
UPDATE itemtemplate SET Model = 981 WHERE Id_nb = 'free_slash_claw';

-- Free Slash Flail -> tempered fortified whip (realm 1, level 51, crafting 1030)
UPDATE itemtemplate SET Model = 867 WHERE Id_nb = 'free_slash_flail';

-- Free Slash hib -> arcanite exceptional short sword (realm 3, level 51, crafting 1020)
UPDATE itemtemplate SET Model = 3 WHERE Id_nb = 'free_slash_hib';

-- Free Slash Mid -> arcanium fortified long sword (realm 2, level 51, crafting 1030)
UPDATE itemtemplate SET Model = 446 WHERE Id_nb = 'free_slash_mid';

-- Free Slash Polearm -> arcanium exceptional bardiche (realm 1, level 51, crafting 1020)
UPDATE itemtemplate SET Model = 648 WHERE Id_nb = 'free_slash_polearm';

-- Free Slash Spear -> arcanium fortified hooked spear (realm 2, level 51, crafting 1030)
UPDATE itemtemplate SET Model = 642 WHERE Id_nb = 'free_slash_spear';

-- Free Small Shield -> duskwood exceptional buckler (realm 1, level 51, crafting 995)
UPDATE itemtemplate SET Model = 1041 WHERE Id_nb = 'free_small_shield';

-- Free Studded Arms -> arcanium reinforced lamellar sleeves (realm 1, level 51, crafting 1100)
UPDATE itemtemplate SET Model = 53 WHERE Id_nb = 'free_studded_arms';

-- Free Studded Boots -> arcanium reinforced lamellar boots (realm 1, level 51, crafting 1065)
UPDATE itemtemplate SET Model = 54 WHERE Id_nb = 'free_studded_boots';

-- Free Studded Gloves -> arcanium reinforced lamellar gauntlets (realm 1, level 51, crafting 1035)
UPDATE itemtemplate SET Model = 80 WHERE Id_nb = 'free_studded_gloves';

-- Free Studded Helm -> arcanium reinforced lamellar helm (realm 1, level 51, crafting 1050)
UPDATE itemtemplate SET Model = 824 WHERE Id_nb = 'free_studded_helm';

-- Free Studded Legs -> arcanium reinforced lamellar leggings (realm 1, level 51, crafting 1085)
UPDATE itemtemplate SET Model = 52 WHERE Id_nb = 'free_studded_legs';

-- Free Studded Vest -> arcanium reinforced lamellar vest (realm 1, level 51, crafting 1115)
UPDATE itemtemplate SET Model = 51 WHERE Id_nb = 'free_studded_vest';

-- Free Thrust Alb -> arcanium fortified stiletto (realm 1, level 51, crafting 1030)
UPDATE itemtemplate SET Model = 456 WHERE Id_nb = 'free_thrust_alb';

-- Free Thrust Claw -> arcanium fortified fang greave (realm 2, level 51, crafting 1030)
UPDATE itemtemplate SET Model = 964 WHERE Id_nb = 'free_thrust_claw';

-- Free Thrust Hib -> arcanite fortified stiletto (realm 3, level 51, crafting 1030)
UPDATE itemtemplate SET Model = 71 WHERE Id_nb = 'free_thrust_hib';

-- Free Thrust Polearm -> arcanium fortified partisan (realm 1, level 51, crafting 1030)
UPDATE itemtemplate SET Model = 661 WHERE Id_nb = 'free_thrust_polearm';

-- Free TwoHanded Axe -> arcanium fortified battle axe (realm 2, level 51, crafting 1050)
UPDATE itemtemplate SET Model = 9 WHERE Id_nb = 'free_twohanded_axe';

-- Free TwoHanded Crush Alb -> arcanium fortified great hammer (realm 1, level 51, crafting 1030)
UPDATE itemtemplate SET Model = 462 WHERE Id_nb = 'free_twohanded_crush_alb';

-- Free TwoHanded Crush Hib -> arcanite fortified great hammer (realm 3, level 51, crafting 1030)
UPDATE itemtemplate SET Model = 576 WHERE Id_nb = 'free_twohanded_crush_hib';

-- Free TwoHanded Hammer -> arcanium fortified great hammer (realm 2, level 51, crafting 1050)
UPDATE itemtemplate SET Model = 17 WHERE Id_nb = 'free_twohanded_hammer';

-- Free TwoHanded Slash Alb -> arcanium fortified great sword (realm 1, level 51, crafting 1030)
UPDATE itemtemplate SET Model = 448 WHERE Id_nb = 'free_twohanded_slash_alb';

-- Free TwoHanded Slash Hib -> arcanite fortified great sword (realm 3, level 51, crafting 1030)
UPDATE itemtemplate SET Model = 572 WHERE Id_nb = 'free_twohanded_slash_hib';

-- Free TwoHanded Sword -> arcanium fortified great sword (realm 2, level 51, crafting 1050)
UPDATE itemtemplate SET Model = 6 WHERE Id_nb = 'free_twohanded_sword';

-- Already matched the chosen crafted model; no UPDATE needed:
-- free_composite_bow already uses model 564 from duskwood fortified composite bow.
-- free_crossbow already uses model 226 from duskwood fortified crossbow.
-- free_crush_flail already uses model 861 from arcanium weighted flail.
-- free_staff already uses model 442 from duskwood heavy shod quarterstaff.
-- free_thrust_spear already uses model 657 from arcanium fortified battle spear.

-- No confident crafted match found; left unchanged:
-- free_axe (Free Axe): no crafted match using the strict slot/type rules.
-- free_mauler_left_wrap (Free Mauler Left Wrap): no crafted match using the strict slot/type rules.
-- free_mauler_right_wrap (Free Mauler Right Wrap): no crafted match using the strict slot/type rules.
-- free_mauler_staff (Free Mauler Staff): no crafted match using the strict slot/type rules.
-- free_thrust_flail (Free Thrust Flail): no crafted match using the strict slot/type rules.
