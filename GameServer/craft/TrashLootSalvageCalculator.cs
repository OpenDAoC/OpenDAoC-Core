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
 * 
 * The following changes to item extensions are needed in the database
 * for this calculator to work
 * 
 * ALBION DATABASE ARMOR CHANGES
Cloth       Extension 0	Quilted	
Cloth2	    Extension 1 Double Stiched	
Leather     Extension 0	Roman
Leather     Extension 1	Cymric
Leather     Extension 2	Siluric
Leather     Extension 3	Padded Leather	
Studded     Extension 0	Studded	
Studded     Extension 1	Boned	
Studded     Extension 2	Lamellar	
Studded     Extension 3	Reinforced Lamellar	
Chain1      Extension 0	Chain ::Chain 2 not in use for Albion::
Chain3      Extension 2	Mail	
Chain4	    Extension 3 Improved Mail	
Plate1	    Extension 0 Plate	
Plate2	    Extension 1 Scaled Plate	
Plate3	    Extension 2 Fluted Plate	
Plate4	    Extension 3 Full Plate	
 * HIBERNIA DATABASE ARMOR CHANGES
Cloth       Extension 0	Woven	
Cloth2      Extension 1	Thick Woven	
Leather1    Extension 0	Brea	
Leather2	Extension 1	Constaic	
Leather3	Extension 2	Cruaigh	
Leather4	Extension 3	Padded Cruaigh	
Reinforced1	Extension 0	Tacuil	
Reinforced2	Extension 1	Nadurtha	
Reinforced3	Extension 2	Cailiocht	
Reinforced4	Extension 3	Heavy Cailiocht	
Scale1	    Extension 0	Cruanach	
Scale2	    Extension 1	Daingean	
Scale3	    Extension 2	Osnadurtha	
Scale4	    Extension 3	Improved Osnadurtha	
Plate2	    Extension 1	Scaled Plate	
Plate3	    Extension 2	Fluted Plate	
Plate4	    Extension 3	Full Plate	
 * MIDGARD DATABASE CHANGES
Cloth	    Extension 0	Padded	
Cloth2	    Extension 1	Thick Padded	
Leather1	Extension 0	Mjuklaedar	
Leather2	Extension 1	Svarlaedar	
Leather3	Extension 2	Starklaedar	
Leather4	Extension 3	Padded Starklaedar	
Studded1	Extension 0	Stelskodd	
Studded2	Extension 1	Svarskodd	
Studded3	Extension 2	Starkaskodd	
Studded4	Extension 3	Heavy Starkaskodd	
Chain1	    Extension 0	Pansarkedja	
Chain2	    Extension 1	Svarkedja	
Chain3	    Extension 2	Starkakedja	
Chain4	    Extension 3	Heavy Starkakedja	
Plate2	    Extension 1	Scaled Plate	
Plate3	    Extension 2	Fluted Plate	
Plate4	    Extension 3	Full Plate	

 * 
Update originsmyisam.itemtemplate set Extension = 1 where Id_nb like "%double_stitched%";
Update originsmyisam.itemtemplate set Extension = 0 where Id_nb like "%double_stitched_quilted_boots";
Update originsmyisam.itemtemplate set Extension = 1 where Id_nb like "%cymric%";
Update originsmyisam.itemtemplate set Extension = 1 where Id_nb like "%boned%";
Update originsmyisam.itemtemplate set Extension = 1 where Id_nb like "%scaled_plate%";
Update originsmyisam.itemtemplate set Extension = 1 where Id_nb like "%thick_woven%";
Update originsmyisam.itemtemplate set Extension = 1 where Id_nb like "%constaic%";
Update originsmyisam.itemtemplate set Extension = 1 where Id_nb like "%nadurtha%";
Update databasename.itemtemplate set Extension = 1 where Id_nb like "%daingean%";
Update databasename.itemtemplate set Extension = 1 where Id_nb like "%thick_padded%";
Update databasename.itemtemplate set Extension = 1 where Id_nb like "%svarlaedar%";
Update databasename.itemtemplate set Extension = 1 where Id_nb like "%svarskodd%";
Update databasename.itemtemplate set Extension = 1 where Id_nb like "%svarkedja%";
Update databasename.itemtemplate set Extension = 1 where Id_nb like "%spiked_circlet%";

Update databasename.itemtemplate set Extension = 2 where Id_nb like "%siluric%";
Update databasename.itemtemplate set Extension = 2 where Id_nb like "%lamellar%";
Update databasename.itemtemplate set Extension = 2 where Id_nb like "%mail%";
Update databasename.itemtemplate set Extension = 2 where Id_nb like "%fluted_plate%";
Update databasename.itemtemplate set Extension = 2 where Id_nb like "%cruaigh%";
Update databasename.itemtemplate set Extension = 2 where Id_nb like "%cailiocht%";
Update databasename.itemtemplate set Extension = 2 where Id_nb like "%osnadurtha%";
Update databasename.itemtemplate set Extension = 2 where Id_nb like "%starklaedar%";
Update databasename.itemtemplate set Extension = 2 where Id_nb like "%starkaskodd%";
Update databasename.itemtemplate set Extension = 2 where Id_nb like "%starkakedja%";

Update databasename.itemtemplate set Extension = 3 where Id_nb like "%padded_leather%";
Update databasename.itemtemplate set Extension = 3 where Id_nb like "%reinforced_lamellar%";
Update databasename.itemtemplate set Extension = 3 where Id_nb like "%improved_mail%";
Update databasename.itemtemplate set Extension = 3 where Id_nb like "%full_plate%";
Update databasename.itemtemplate set Extension = 3 where Id_nb like "%padded_cruaigh%";
Update databasename.itemtemplate set Extension = 3 where Id_nb like "%heavy_cailiocht%";
Update databasename.itemtemplate set Extension = 3 where Id_nb like "%improved_osnadurtha%";
Update databasename.itemtemplate set Extension = 3 where Id_nb like "%padded_starklaedar%";
Update databasename.itemtemplate set Extension = 3 where Id_nb like "%heavy_starkaskodd%";
Update databasename.itemtemplate set Extension = 3 where Id_nb like "%heavy_starkakedja%";
Update databasename.itemtemplate set Extension = 3 where Id_nb like "%superior_war_circlet%";

 */


using System.Text.RegularExpressions;

using DOL.Database;
using DOL.GS.API;
using System.Collections.Generic;
using DOL.GS.ServerProperties;
using System.Linq;

namespace DOL.GS.SalvageCalc
{
    public class TrashLootSalvageCalculator
    {
        public (int, int) dogs = new(0, 1);

        public List<(int, int, int, string, int, string)> salvageData = new() 
        {
            (1, 1, 8, "woolen_cloth_squares", 9, "Item_Template"),
(1, 2, 8, "woolen_cloth_squares", 9, "Item_Template"),
(1, 3, 8, "woolen_cloth_squares", 9, "Item_Template"),
(1, 1, 14, "rowan_wooden_boards", 12, "staff_Item_Template"),
(1, 2, 14, "rowan_wooden_boards", 12, "staff_Item_Template"),
(1, 3, 14, "rowan_wooden_boards", 12, "staff_Item_Template"),
(1, 1, 7, "rawhide_leather_squares", 9, "Item_Template"),
(1, 2, 7, "rawhide_leather_squares", 9, "Item_Template"),
(1, 3, 7, "rawhide_leather_squares", 9, "Item_Template"),
(1, 1, 6, "bronze_metal_bars", 2, "Item_Template"),
(1, 2, 6, "bronze_metal_bars", 2, "Item_Template"),
(1, 3, 6, "copper_metal_bars", 2, "Item_Template"),
(2, 1, 8, "woolen_cloth_squares", 9, "Item_Template"),
(2, 2, 8, "woolen_cloth_squares", 9, "Item_Template"),
(2, 3, 8, "woolen_cloth_squares", 9, "Item_Template"),
(2, 1, 14, "rowan_wooden_boards", 12, "staff_Item_Template"),
(2, 2, 14, "rowan_wooden_boards", 12, "staff_Item_Template"),
(2, 3, 14, "rowan_wooden_boards", 12, "staff_Item_Template"),
(2, 1, 7, "rawhide_leather_squares", 9, "Item_Template"),
(2, 2, 7, "rawhide_leather_squares", 9, "Item_Template"),
(2, 3, 7, "rawhide_leather_squares", 9, "Item_Template"),
(2, 1, 6, "bronze_metal_bars", 2, "Item_Template"),
(2, 2, 6, "bronze_metal_bars", 2, "Item_Template"),
(2, 3, 6, "copper_metal_bars", 2, "Item_Template"),
(3, 1, 8, "woolen_cloth_squares", 9, "Item_Template"),
(3, 2, 8, "woolen_cloth_squares", 9, "Item_Template"),
(3, 3, 8, "woolen_cloth_squares", 9, "Item_Template"),
(3, 1, 14, "rowan_wooden_boards", 12, "staff_Item_Template"),
(3, 2, 14, "rowan_wooden_boards", 12, "staff_Item_Template"),
(3, 3, 14, "rowan_wooden_boards", 12, "staff_Item_Template"),
(3, 1, 7, "rawhide_leather_squares", 9, "Item_Template"),
(3, 2, 7, "rawhide_leather_squares", 9, "Item_Template"),
(3, 3, 7, "rawhide_leather_squares", 9, "Item_Template"),
(3, 1, 6, "bronze_metal_bars", 2, "Item_Template"),
(3, 2, 6, "bronze_metal_bars", 2, "Item_Template"),
(3, 3, 6, "copper_metal_bars", 2, "Item_Template"),
(4, 1, 8, "woolen_cloth_squares", 9, "Item_Template"),
(4, 2, 8, "woolen_cloth_squares", 9, "Item_Template"),
(4, 3, 8, "woolen_cloth_squares", 9, "Item_Template"),
(4, 1, 14, "rowan_wooden_boards", 12, "staff_Item_Template"),
(4, 2, 14, "rowan_wooden_boards", 12, "staff_Item_Template"),
(4, 3, 14, "rowan_wooden_boards", 12, "staff_Item_Template"),
(4, 1, 7, "rawhide_leather_squares", 9, "Item_Template"),
(4, 2, 7, "rawhide_leather_squares", 9, "Item_Template"),
(4, 3, 7, "rawhide_leather_squares", 9, "Item_Template"),
(4, 1, 6, "bronze_metal_bars", 2, "Item_Template"),
(4, 2, 6, "bronze_metal_bars", 2, "Item_Template"),
(4, 3, 6, "copper_metal_bars", 2, "Item_Template"),
(5, 1, 8, "woolen_cloth_squares", 9, "Item_Template"),
(5, 2, 8, "woolen_cloth_squares", 9, "Item_Template"),
(5, 3, 8, "woolen_cloth_squares", 9, "Item_Template"),
(5, 1, 14, "rowan_wooden_boards", 12, "staff_Item_Template"),
(5, 2, 14, "rowan_wooden_boards", 12, "staff_Item_Template"),
(5, 3, 14, "rowan_wooden_boards", 12, "staff_Item_Template"),
(5, 1, 7, "rawhide_leather_squares", 9, "Item_Template"),
(5, 2, 7, "rawhide_leather_squares", 9, "Item_Template"),
(5, 3, 7, "rawhide_leather_squares", 9, "Item_Template"),
(5, 1, 6, "bronze_metal_bars", 2, "Item_Template"),
(5, 2, 6, "bronze_metal_bars", 2, "Item_Template"),
(5, 3, 6, "copper_metal_bars", 2, "Item_Template"),
(6, 1, 8, "woolen_cloth_squares", 9, "Item_Template"),
(6, 2, 8, "woolen_cloth_squares", 9, "Item_Template"),
(6, 3, 8, "woolen_cloth_squares", 9, "Item_Template"),
(6, 1, 14, "rowan_wooden_boards", 12, "staff_Item_Template"),
(6, 2, 14, "rowan_wooden_boards", 12, "staff_Item_Template"),
(6, 3, 14, "rowan_wooden_boards", 12, "staff_Item_Template"),
(6, 1, 7, "rawhide_leather_squares", 9, "Item_Template"),
(6, 2, 7, "rawhide_leather_squares", 9, "Item_Template"),
(6, 3, 7, "rawhide_leather_squares", 9, "Item_Template"),
(6, 1, 6, "bronze_metal_bars", 2, "Item_Template"),
(6, 2, 6, "bronze_metal_bars", 2, "Item_Template"),
(6, 3, 6, "copper_metal_bars", 2, "Item_Template"),
(7, 1, 8, "woolen_cloth_squares", 9, "Item_Template"),
(7, 2, 8, "woolen_cloth_squares", 9, "Item_Template"),
(7, 3, 8, "woolen_cloth_squares", 9, "Item_Template"),
(7, 1, 14, "rowan_wooden_boards", 12, "staff_Item_Template"),
(7, 2, 14, "rowan_wooden_boards", 12, "staff_Item_Template"),
(7, 3, 14, "rowan_wooden_boards", 12, "staff_Item_Template"),
(7, 1, 7, "rawhide_leather_squares", 9, "Item_Template"),
(7, 2, 7, "rawhide_leather_squares", 9, "Item_Template"),
(7, 3, 7, "rawhide_leather_squares", 9, "Item_Template"),
(7, 1, 6, "bronze_metal_bars", 2, "Item_Template"),
(7, 2, 6, "bronze_metal_bars", 2, "Item_Template"),
(7, 3, 6, "copper_metal_bars", 2, "Item_Template"),
(8, 1, 8, "woolen_cloth_squares", 9, "Item_Template"),
(8, 2, 8, "woolen_cloth_squares", 9, "Item_Template"),
(8, 3, 8, "woolen_cloth_squares", 9, "Item_Template"),
(8, 1, 14, "rowan_wooden_boards", 12, "staff_Item_Template"),
(8, 2, 14, "rowan_wooden_boards", 12, "staff_Item_Template"),
(8, 3, 14, "rowan_wooden_boards", 12, "staff_Item_Template"),
(8, 1, 7, "rawhide_leather_squares", 9, "Item_Template"),
(8, 2, 7, "rawhide_leather_squares", 9, "Item_Template"),
(8, 3, 7, "rawhide_leather_squares", 9, "Item_Template"),
(8, 1, 6, "bronze_metal_bars", 2, "Item_Template"),
(8, 2, 6, "bronze_metal_bars", 2, "Item_Template"),
(8, 3, 6, "copper_metal_bars", 2, "Item_Template"),
(9, 1, 8, "woolen_cloth_squares", 9, "Item_Template"),
(9, 2, 8, "woolen_cloth_squares", 9, "Item_Template"),
(9, 3, 8, "woolen_cloth_squares", 9, "Item_Template"),
(9, 1, 14, "rowan_wooden_boards", 12, "staff_Item_Template"),
(9, 2, 14, "rowan_wooden_boards", 12, "staff_Item_Template"),
(9, 3, 14, "rowan_wooden_boards", 12, "staff_Item_Template"),
(9, 1, 7, "rawhide_leather_squares", 9, "Item_Template"),
(9, 2, 7, "rawhide_leather_squares", 9, "Item_Template"),
(9, 3, 7, "rawhide_leather_squares", 9, "Item_Template"),
(9, 1, 6, "bronze_metal_bars", 2, "Item_Template"),
(9, 2, 6, "bronze_metal_bars", 2, "Item_Template"),
(9, 3, 6, "copper_metal_bars", 2, "Item_Template"),
(10, 1, 8, "linen_cloth_squares", 9, "Item_Template"),
(10, 2, 8, "linen_cloth_squares", 9, "Item_Template"),
(10, 3, 8, "linen_cloth_squares", 9, "Item_Template"),
(10, 1, 14, "elm_wooden_boards", 12, "staff_Item_Template"),
(10, 2, 14, "elm_wooden_boards", 12, "staff_Item_Template"),
(10, 3, 14, "elm_wooden_boards", 12, "staff_Item_Template"),
(10, 1, 7, "tanned_leather_squares", 9, "Item_Template"),
(10, 2, 7, "tanned_leather_squares", 9, "Item_Template"),
(10, 3, 7, "tanned_leather_squares", 9, "Item_Template"),
(10, 1, 6, "iron_metal_bars", 2, "Item_Template"),
(10, 2, 6, "iron_metal_bars", 2, "Item_Template"),
(10, 3, 6, "ferrite_metal_bars", 2, "Item_Template"),
(11, 1, 8, "linen_cloth_squares", 9, "Item_Template"),
(11, 2, 8, "linen_cloth_squares", 9, "Item_Template"),
(11, 3, 8, "linen_cloth_squares", 9, "Item_Template"),
(11, 1, 14, "elm_wooden_boards", 12, "staff_Item_Template"),
(11, 2, 14, "elm_wooden_boards", 12, "staff_Item_Template"),
(11, 3, 14, "elm_wooden_boards", 12, "staff_Item_Template"),
(11, 1, 7, "tanned_leather_squares", 9, "Item_Template"),
(11, 2, 7, "tanned_leather_squares", 9, "Item_Template"),
(11, 3, 7, "tanned_leather_squares", 9, "Item_Template"),
(11, 1, 6, "iron_metal_bars", 2, "Item_Template"),
(11, 2, 6, "iron_metal_bars", 2, "Item_Template"),
(11, 3, 6, "ferrite_metal_bars", 2, "Item_Template"),
(12, 1, 8, "linen_cloth_squares", 9, "Item_Template"),
(12, 2, 8, "linen_cloth_squares", 9, "Item_Template"),
(12, 3, 8, "linen_cloth_squares", 9, "Item_Template"),
(12, 1, 14, "elm_wooden_boards", 12, "staff_Item_Template"),
(12, 2, 14, "elm_wooden_boards", 12, "staff_Item_Template"),
(12, 3, 14, "elm_wooden_boards", 12, "staff_Item_Template"),
(12, 1, 7, "tanned_leather_squares", 9, "Item_Template"),
(12, 2, 7, "tanned_leather_squares", 9, "Item_Template"),
(12, 3, 7, "tanned_leather_squares", 9, "Item_Template"),
(12, 1, 6, "iron_metal_bars", 2, "Item_Template"),
(12, 2, 6, "iron_metal_bars", 2, "Item_Template"),
(12, 3, 6, "ferrite_metal_bars", 2, "Item_Template"),
(13, 1, 8, "linen_cloth_squares", 9, "Item_Template"),
(13, 2, 8, "linen_cloth_squares", 9, "Item_Template"),
(13, 3, 8, "linen_cloth_squares", 9, "Item_Template"),
(13, 1, 14, "elm_wooden_boards", 12, "staff_Item_Template"),
(13, 2, 14, "elm_wooden_boards", 12, "staff_Item_Template"),
(13, 3, 14, "elm_wooden_boards", 12, "staff_Item_Template"),
(13, 1, 7, "tanned_leather_squares", 9, "Item_Template"),
(13, 2, 7, "tanned_leather_squares", 9, "Item_Template"),
(13, 3, 7, "tanned_leather_squares", 9, "Item_Template"),
(13, 1, 6, "iron_metal_bars", 2, "Item_Template"),
(13, 2, 6, "iron_metal_bars", 2, "Item_Template"),
(13, 3, 6, "ferrite_metal_bars", 2, "Item_Template"),
(14, 1, 8, "linen_cloth_squares", 9, "Item_Template"),
(14, 2, 8, "linen_cloth_squares", 9, "Item_Template"),
(14, 3, 8, "linen_cloth_squares", 9, "Item_Template"),
(14, 1, 14, "elm_wooden_boards", 12, "staff_Item_Template"),
(14, 2, 14, "elm_wooden_boards", 12, "staff_Item_Template"),
(14, 3, 14, "elm_wooden_boards", 12, "staff_Item_Template"),
(14, 1, 7, "tanned_leather_squares", 9, "Item_Template"),
(14, 2, 7, "tanned_leather_squares", 9, "Item_Template"),
(14, 3, 7, "tanned_leather_squares", 9, "Item_Template"),
(14, 1, 6, "iron_metal_bars", 2, "Item_Template"),
(14, 2, 6, "iron_metal_bars", 2, "Item_Template"),
(14, 3, 6, "ferrite_metal_bars", 2, "Item_Template"),
(15, 1, 8, "brocade_cloth_squares", 9, "Item_Template"),
(15, 2, 8, "brocade_cloth_squares", 9, "Item_Template"),
(15, 3, 8, "brocade_cloth_squares", 9, "Item_Template"),
(15, 1, 14, "oaken_wooden_boards", 12, "staff_Item_Template"),
(15, 2, 14, "oaken_wooden_boards", 12, "staff_Item_Template"),
(15, 3, 14, "oaken_wooden_boards", 12, "staff_Item_Template"),
(15, 1, 7, "cured_leather_squares", 9, "Item_Template"),
(15, 2, 7, "cured_leather_squares", 9, "Item_Template"),
(15, 3, 7, "cured_leather_squares", 9, "Item_Template"),
(15, 1, 6, "steel_metal_bars", 2, "Item_Template"),
(15, 2, 6, "steel_metal_bars", 2, "Item_Template"),
(15, 3, 6, "quartz_metal_bars", 2, "Item_Template"),
(16, 1, 8, "brocade_cloth_squares", 9, "Item_Template"),
(16, 2, 8, "brocade_cloth_squares", 9, "Item_Template"),
(16, 3, 8, "brocade_cloth_squares", 9, "Item_Template"),
(16, 1, 14, "oaken_wooden_boards", 12, "staff_Item_Template"),
(16, 2, 14, "oaken_wooden_boards", 12, "staff_Item_Template"),
(16, 3, 14, "oaken_wooden_boards", 12, "staff_Item_Template"),
(16, 1, 7, "cured_leather_squares", 9, "Item_Template"),
(16, 2, 7, "cured_leather_squares", 9, "Item_Template"),
(16, 3, 7, "cured_leather_squares", 9, "Item_Template"),
(16, 1, 6, "steel_metal_bars", 2, "Item_Template"),
(16, 2, 6, "steel_metal_bars", 2, "Item_Template"),
(16, 3, 6, "quartz_metal_bars", 2, "Item_Template"),
(17, 1, 8, "brocade_cloth_squares", 9, "Item_Template"),
(17, 2, 8, "brocade_cloth_squares", 9, "Item_Template"),
(17, 3, 8, "brocade_cloth_squares", 9, "Item_Template"),
(17, 1, 14, "oaken_wooden_boards", 12, "staff_Item_Template"),
(17, 2, 14, "oaken_wooden_boards", 12, "staff_Item_Template"),
(17, 3, 14, "oaken_wooden_boards", 12, "staff_Item_Template"),
(17, 1, 7, "cured_leather_squares", 9, "Item_Template"),
(17, 2, 7, "cured_leather_squares", 9, "Item_Template"),
(17, 3, 7, "cured_leather_squares", 9, "Item_Template"),
(17, 1, 6, "steel_metal_bars", 2, "Item_Template"),
(17, 2, 6, "steel_metal_bars", 2, "Item_Template"),
(17, 3, 6, "quartz_metal_bars", 2, "Item_Template"),
(18, 1, 8, "brocade_cloth_squares", 9, "Item_Template"),
(18, 2, 8, "brocade_cloth_squares", 9, "Item_Template"),
(18, 3, 8, "brocade_cloth_squares", 9, "Item_Template"),
(18, 1, 14, "oaken_wooden_boards", 12, "staff_Item_Template"),
(18, 2, 14, "oaken_wooden_boards", 12, "staff_Item_Template"),
(18, 3, 14, "oaken_wooden_boards", 12, "staff_Item_Template"),
(18, 1, 7, "cured_leather_squares", 9, "Item_Template"),
(18, 2, 7, "cured_leather_squares", 9, "Item_Template"),
(18, 3, 7, "cured_leather_squares", 9, "Item_Template"),
(18, 1, 6, "steel_metal_bars", 2, "Item_Template"),
(18, 2, 6, "steel_metal_bars", 2, "Item_Template"),
(18, 3, 6, "quartz_metal_bars", 2, "Item_Template"),
(19, 1, 8, "brocade_cloth_squares", 9, "Item_Template"),
(19, 2, 8, "brocade_cloth_squares", 9, "Item_Template"),
(19, 3, 8, "brocade_cloth_squares", 9, "Item_Template"),
(19, 1, 14, "oaken_wooden_boards", 12, "staff_Item_Template"),
(19, 2, 14, "oaken_wooden_boards", 12, "staff_Item_Template"),
(19, 3, 14, "oaken_wooden_boards", 12, "staff_Item_Template"),
(19, 1, 7, "cured_leather_squares", 9, "Item_Template"),
(19, 2, 7, "cured_leather_squares", 9, "Item_Template"),
(19, 3, 7, "cured_leather_squares", 9, "Item_Template"),
(19, 1, 6, "steel_metal_bars", 2, "Item_Template"),
(19, 2, 6, "steel_metal_bars", 2, "Item_Template"),
(19, 3, 6, "quartz_metal_bars", 2, "Item_Template"),
(20, 1, 8, "silk_cloth_squares", 9, "Item_Template"),
(20, 2, 8, "silk_cloth_squares", 9, "Item_Template"),
(20, 3, 8, "silk_cloth_squares", 9, "Item_Template"),
(20, 1, 14, "ironwood_wooden_boards", 12, "staff_Item_Template"),
(20, 2, 14, "ironwood_wooden_boards", 12, "staff_Item_Template"),
(20, 3, 14, "ironwood_wooden_boards", 12, "staff_Item_Template"),
(20, 1, 7, "hard_leather_squares", 9, "Item_Template"),
(20, 2, 7, "hard_leather_squares", 9, "Item_Template"),
(20, 3, 7, "hard_leather_squares", 9, "Item_Template"),
(20, 1, 6, "alloy_metal_bars", 2, "Item_Template"),
(20, 2, 6, "alloy_metal_bars", 2, "Item_Template"),
(20, 3, 6, "dolomite_metal_bars", 2, "Item_Template"),
(21, 1, 8, "silk_cloth_squares", 9, "Item_Template"),
(21, 2, 8, "silk_cloth_squares", 9, "Item_Template"),
(21, 3, 8, "silk_cloth_squares", 9, "Item_Template"),
(21, 1, 14, "ironwood_wooden_boards", 12, "staff_Item_Template"),
(21, 2, 14, "ironwood_wooden_boards", 12, "staff_Item_Template"),
(21, 3, 14, "ironwood_wooden_boards", 12, "staff_Item_Template"),
(21, 1, 7, "hard_leather_squares", 9, "Item_Template"),
(21, 2, 7, "hard_leather_squares", 9, "Item_Template"),
(21, 3, 7, "hard_leather_squares", 9, "Item_Template"),
(21, 1, 6, "alloy_metal_bars", 2, "Item_Template"),
(21, 2, 6, "alloy_metal_bars", 2, "Item_Template"),
(21, 3, 6, "dolomite_metal_bars", 2, "Item_Template"),
(22, 1, 8, "silk_cloth_squares", 9, "Item_Template"),
(22, 2, 8, "silk_cloth_squares", 9, "Item_Template"),
(22, 3, 8, "silk_cloth_squares", 9, "Item_Template"),
(22, 1, 14, "ironwood_wooden_boards", 12, "staff_Item_Template"),
(22, 2, 14, "ironwood_wooden_boards", 12, "staff_Item_Template"),
(22, 3, 14, "ironwood_wooden_boards", 12, "staff_Item_Template"),
(22, 1, 7, "hard_leather_squares", 9, "Item_Template"),
(22, 2, 7, "hard_leather_squares", 9, "Item_Template"),
(22, 3, 7, "hard_leather_squares", 9, "Item_Template"),
(22, 1, 6, "alloy_metal_bars", 2, "Item_Template"),
(22, 2, 6, "alloy_metal_bars", 2, "Item_Template"),
(22, 3, 6, "dolomite_metal_bars", 2, "Item_Template"),
(23, 1, 8, "silk_cloth_squares", 9, "Item_Template"),
(23, 2, 8, "silk_cloth_squares", 9, "Item_Template"),
(23, 3, 8, "silk_cloth_squares", 9, "Item_Template"),
(23, 1, 14, "ironwood_wooden_boards", 12, "staff_Item_Template"),
(23, 2, 14, "ironwood_wooden_boards", 12, "staff_Item_Template"),
(23, 3, 14, "ironwood_wooden_boards", 12, "staff_Item_Template"),
(23, 1, 7, "hard_leather_squares", 9, "Item_Template"),
(23, 2, 7, "hard_leather_squares", 9, "Item_Template"),
(23, 3, 7, "hard_leather_squares", 9, "Item_Template"),
(23, 1, 6, "alloy_metal_bars", 2, "Item_Template"),
(23, 2, 6, "alloy_metal_bars", 2, "Item_Template"),
(23, 3, 6, "dolomite_metal_bars", 2, "Item_Template"),
(24, 1, 8, "silk_cloth_squares", 9, "Item_Template"),
(24, 2, 8, "silk_cloth_squares", 9, "Item_Template"),
(24, 3, 8, "silk_cloth_squares", 9, "Item_Template"),
(24, 1, 14, "ironwood_wooden_boards", 12, "staff_Item_Template"),
(24, 2, 14, "ironwood_wooden_boards", 12, "staff_Item_Template"),
(24, 3, 14, "ironwood_wooden_boards", 12, "staff_Item_Template"),
(24, 1, 7, "hard_leather_squares", 9, "Item_Template"),
(24, 2, 7, "hard_leather_squares", 9, "Item_Template"),
(24, 3, 7, "hard_leather_squares", 9, "Item_Template"),
(24, 1, 6, "alloy_metal_bars", 2, "Item_Template"),
(24, 2, 6, "alloy_metal_bars", 2, "Item_Template"),
(24, 3, 6, "dolomite_metal_bars", 2, "Item_Template"),
(25, 1, 8, "gossamer_cloth_squares", 9, "Item_Template"),
(25, 2, 8, "gossamer_cloth_squares", 9, "Item_Template"),
(25, 3, 8, "gossamer_cloth_squares", 9, "Item_Template"),
(25, 1, 14, "heartwood_wooden_boards", 12, "staff_Item_Template"),
(25, 2, 14, "heartwood_wooden_boards", 12, "staff_Item_Template"),
(25, 3, 14, "heartwood_wooden_boards", 12, "staff_Item_Template"),
(25, 1, 7, "rigid_leather_squares", 9, "Item_Template"),
(25, 2, 7, "rigid_leather_squares", 9, "Item_Template"),
(25, 3, 7, "rigid_leather_squares", 9, "Item_Template"),
(25, 1, 6, "fine_alloy_metal_bars", 2, "Item_Template"),
(25, 2, 6, "fine_alloy_metal_bars", 2, "Item_Template"),
(25, 3, 6, "cobalt_metal_bars", 2, "Item_Template"),
(26, 1, 8, "gossamer_cloth_squares", 9, "Item_Template"),
(26, 2, 8, "gossamer_cloth_squares", 9, "Item_Template"),
(26, 3, 8, "gossamer_cloth_squares", 9, "Item_Template"),
(26, 1, 14, "heartwood_wooden_boards", 12, "staff_Item_Template"),
(26, 2, 14, "heartwood_wooden_boards", 12, "staff_Item_Template"),
(26, 3, 14, "heartwood_wooden_boards", 12, "staff_Item_Template"),
(26, 1, 7, "rigid_leather_squares", 9, "Item_Template"),
(26, 2, 7, "rigid_leather_squares", 9, "Item_Template"),
(26, 3, 7, "rigid_leather_squares", 9, "Item_Template"),
(26, 1, 6, "fine_alloy_metal_bars", 2, "Item_Template"),
(26, 2, 6, "fine_alloy_metal_bars", 2, "Item_Template"),
(26, 3, 6, "cobalt_metal_bars", 2, "Item_Template"),
(27, 1, 8, "gossamer_cloth_squares", 9, "Item_Template"),
(27, 2, 8, "gossamer_cloth_squares", 9, "Item_Template"),
(27, 3, 8, "gossamer_cloth_squares", 9, "Item_Template"),
(27, 1, 14, "heartwood_wooden_boards", 12, "staff_Item_Template"),
(27, 2, 14, "heartwood_wooden_boards", 12, "staff_Item_Template"),
(27, 3, 14, "heartwood_wooden_boards", 12, "staff_Item_Template"),
(27, 1, 7, "rigid_leather_squares", 9, "Item_Template"),
(27, 2, 7, "rigid_leather_squares", 9, "Item_Template"),
(27, 3, 7, "rigid_leather_squares", 9, "Item_Template"),
(27, 1, 6, "fine_alloy_metal_bars", 2, "Item_Template"),
(27, 2, 6, "fine_alloy_metal_bars", 2, "Item_Template"),
(27, 3, 6, "cobalt_metal_bars", 2, "Item_Template"),
(28, 1, 8, "gossamer_cloth_squares", 9, "Item_Template"),
(28, 2, 8, "gossamer_cloth_squares", 9, "Item_Template"),
(28, 3, 8, "gossamer_cloth_squares", 9, "Item_Template"),
(28, 1, 14, "heartwood_wooden_boards", 12, "staff_Item_Template"),
(28, 2, 14, "heartwood_wooden_boards", 12, "staff_Item_Template"),
(28, 3, 14, "heartwood_wooden_boards", 12, "staff_Item_Template"),
(28, 1, 7, "rigid_leather_squares", 9, "Item_Template"),
(28, 2, 7, "rigid_leather_squares", 9, "Item_Template"),
(28, 3, 7, "rigid_leather_squares", 9, "Item_Template"),
(28, 1, 6, "fine_alloy_metal_bars", 2, "Item_Template"),
(28, 2, 6, "fine_alloy_metal_bars", 2, "Item_Template"),
(28, 3, 6, "cobalt_metal_bars", 2, "Item_Template"),
(29, 1, 8, "gossamer_cloth_squares", 9, "Item_Template"),
(29, 2, 8, "gossamer_cloth_squares", 9, "Item_Template"),
(29, 3, 8, "gossamer_cloth_squares", 9, "Item_Template"),
(29, 1, 14, "heartwood_wooden_boards", 12, "staff_Item_Template"),
(29, 2, 14, "heartwood_wooden_boards", 12, "staff_Item_Template"),
(29, 3, 14, "heartwood_wooden_boards", 12, "staff_Item_Template"),
(29, 1, 7, "rigid_leather_squares", 9, "Item_Template"),
(29, 2, 7, "rigid_leather_squares", 9, "Item_Template"),
(29, 3, 7, "rigid_leather_squares", 9, "Item_Template"),
(29, 1, 6, "fine_alloy_metal_bars", 2, "Item_Template"),
(29, 2, 6, "fine_alloy_metal_bars", 2, "Item_Template"),
(29, 3, 6, "cobalt_metal_bars", 2, "Item_Template"),
(30, 1, 8, "sylvan_cloth_squares", 9, "Item_Template"),
(30, 2, 8, "sylvan_cloth_squares", 9, "Item_Template"),
(30, 3, 8, "sylvan_cloth_squares", 9, "Item_Template"),
(30, 1, 14, "runewood_wooden_boards", 12, "staff_Item_Template"),
(30, 2, 14, "runewood_wooden_boards", 12, "staff_Item_Template"),
(30, 3, 14, "runewood_wooden_boards", 12, "staff_Item_Template"),
(30, 1, 7, "embossed_leather_squares", 9, "Item_Template"),
(30, 2, 7, "embossed_leather_squares", 9, "Item_Template"),
(30, 3, 7, "embossed_leather_squares", 9, "Item_Template"),
(30, 1, 6, "mithril_metal_bars", 2, "Item_Template"),
(30, 2, 6, "mithril_metal_bars", 2, "Item_Template"),
(30, 3, 6, "carbide_metal_bars", 2, "Item_Template"),
(31, 1, 8, "sylvan_cloth_squares", 9, "Item_Template"),
(31, 2, 8, "sylvan_cloth_squares", 9, "Item_Template"),
(31, 3, 8, "sylvan_cloth_squares", 9, "Item_Template"),
(31, 1, 14, "runewood_wooden_boards", 12, "staff_Item_Template"),
(31, 2, 14, "runewood_wooden_boards", 12, "staff_Item_Template"),
(31, 3, 14, "runewood_wooden_boards", 12, "staff_Item_Template"),
(31, 1, 7, "embossed_leather_squares", 9, "Item_Template"),
(31, 2, 7, "embossed_leather_squares", 9, "Item_Template"),
(31, 3, 7, "embossed_leather_squares", 9, "Item_Template"),
(31, 1, 6, "mithril_metal_bars", 2, "Item_Template"),
(31, 2, 6, "mithril_metal_bars", 2, "Item_Template"),
(31, 3, 6, "carbide_metal_bars", 2, "Item_Template"),
(32, 1, 8, "sylvan_cloth_squares", 9, "Item_Template"),
(32, 2, 8, "sylvan_cloth_squares", 9, "Item_Template"),
(32, 3, 8, "sylvan_cloth_squares", 9, "Item_Template"),
(32, 1, 14, "runewood_wooden_boards", 12, "staff_Item_Template"),
(32, 2, 14, "runewood_wooden_boards", 12, "staff_Item_Template"),
(32, 3, 14, "runewood_wooden_boards", 12, "staff_Item_Template"),
(32, 1, 7, "embossed_leather_squares", 9, "Item_Template"),
(32, 2, 7, "embossed_leather_squares", 9, "Item_Template"),
(32, 3, 7, "embossed_leather_squares", 9, "Item_Template"),
(32, 1, 6, "mithril_metal_bars", 2, "Item_Template"),
(32, 2, 6, "mithril_metal_bars", 2, "Item_Template"),
(32, 3, 6, "carbide_metal_bars", 2, "Item_Template"),
(33, 1, 8, "sylvan_cloth_squares", 9, "Item_Template"),
(33, 2, 8, "sylvan_cloth_squares", 9, "Item_Template"),
(33, 3, 8, "sylvan_cloth_squares", 9, "Item_Template"),
(33, 1, 14, "runewood_wooden_boards", 12, "staff_Item_Template"),
(33, 2, 14, "runewood_wooden_boards", 12, "staff_Item_Template"),
(33, 3, 14, "runewood_wooden_boards", 12, "staff_Item_Template"),
(33, 1, 7, "embossed_leather_squares", 9, "Item_Template"),
(33, 2, 7, "embossed_leather_squares", 9, "Item_Template"),
(33, 3, 7, "embossed_leather_squares", 9, "Item_Template"),
(33, 1, 6, "mithril_metal_bars", 2, "Item_Template"),
(33, 2, 6, "mithril_metal_bars", 2, "Item_Template"),
(33, 3, 6, "carbide_metal_bars", 2, "Item_Template"),
(34, 1, 8, "sylvan_cloth_squares", 9, "Item_Template"),
(34, 2, 8, "sylvan_cloth_squares", 9, "Item_Template"),
(34, 3, 8, "sylvan_cloth_squares", 9, "Item_Template"),
(34, 1, 14, "runewood_wooden_boards", 12, "staff_Item_Template"),
(34, 2, 14, "runewood_wooden_boards", 12, "staff_Item_Template"),
(34, 3, 14, "runewood_wooden_boards", 12, "staff_Item_Template"),
(34, 1, 7, "embossed_leather_squares", 9, "Item_Template"),
(34, 2, 7, "embossed_leather_squares", 9, "Item_Template"),
(34, 3, 7, "embossed_leather_squares", 9, "Item_Template"),
(34, 1, 6, "mithril_metal_bars", 2, "Item_Template"),
(34, 2, 6, "mithril_metal_bars", 2, "Item_Template"),
(34, 3, 6, "carbide_metal_bars", 2, "Item_Template"),
(35, 1, 8, "seamist_cloth_squares", 9, "Item_Template"),
(35, 2, 8, "seamist_cloth_squares", 9, "Item_Template"),
(35, 3, 8, "seamist_cloth_squares", 9, "Item_Template"),
(35, 1, 14, "stonewood_wooden_boards", 12, "staff_Item_Template"),
(35, 2, 14, "stonewood_wooden_boards", 12, "staff_Item_Template"),
(35, 3, 14, "stonewood_wooden_boards", 12, "staff_Item_Template"),
(35, 1, 7, "imbued_leather_squares", 9, "Item_Template"),
(35, 2, 7, "imbued_leather_squares", 9, "Item_Template"),
(35, 3, 7, "imbued_leather_squares", 9, "Item_Template"),
(35, 1, 6, "adamantium_metal_bars", 2, "Item_Template"),
(35, 2, 6, "adamantium_metal_bars", 2, "Item_Template"),
(35, 3, 6, "sapphire_metal_bars", 2, "Item_Template"),
(36, 1, 8, "seamist_cloth_squares", 9, "Item_Template"),
(36, 2, 8, "seamist_cloth_squares", 9, "Item_Template"),
(36, 3, 8, "seamist_cloth_squares", 9, "Item_Template"),
(36, 1, 14, "stonewood_wooden_boards", 12, "staff_Item_Template"),
(36, 2, 14, "stonewood_wooden_boards", 12, "staff_Item_Template"),
(36, 3, 14, "stonewood_wooden_boards", 12, "staff_Item_Template"),
(36, 1, 7, "imbued_leather_squares", 9, "Item_Template"),
(36, 2, 7, "imbued_leather_squares", 9, "Item_Template"),
(36, 3, 7, "imbued_leather_squares", 9, "Item_Template"),
(36, 1, 6, "adamantium_metal_bars", 2, "Item_Template"),
(36, 2, 6, "adamantium_metal_bars", 2, "Item_Template"),
(36, 3, 6, "sapphire_metal_bars", 2, "Item_Template"),
(37, 1, 8, "seamist_cloth_squares", 9, "Item_Template"),
(37, 2, 8, "seamist_cloth_squares", 9, "Item_Template"),
(37, 3, 8, "seamist_cloth_squares", 9, "Item_Template"),
(37, 1, 14, "stonewood_wooden_boards", 12, "staff_Item_Template"),
(37, 2, 14, "stonewood_wooden_boards", 12, "staff_Item_Template"),
(37, 3, 14, "stonewood_wooden_boards", 12, "staff_Item_Template"),
(37, 1, 7, "imbued_leather_squares", 9, "Item_Template"),
(37, 2, 7, "imbued_leather_squares", 9, "Item_Template"),
(37, 3, 7, "imbued_leather_squares", 9, "Item_Template"),
(37, 1, 6, "adamantium_metal_bars", 2, "Item_Template"),
(37, 2, 6, "adamantium_metal_bars", 2, "Item_Template"),
(37, 3, 6, "sapphire_metal_bars", 2, "Item_Template"),
(38, 1, 8, "seamist_cloth_squares", 9, "Item_Template"),
(38, 2, 8, "seamist_cloth_squares", 9, "Item_Template"),
(38, 3, 8, "seamist_cloth_squares", 9, "Item_Template"),
(38, 1, 14, "stonewood_wooden_boards", 12, "staff_Item_Template"),
(38, 2, 14, "stonewood_wooden_boards", 12, "staff_Item_Template"),
(38, 3, 14, "stonewood_wooden_boards", 12, "staff_Item_Template"),
(38, 1, 7, "imbued_leather_squares", 9, "Item_Template"),
(38, 2, 7, "imbued_leather_squares", 9, "Item_Template"),
(38, 3, 7, "imbued_leather_squares", 9, "Item_Template"),
(38, 1, 6, "adamantium_metal_bars", 2, "Item_Template"),
(38, 2, 6, "adamantium_metal_bars", 2, "Item_Template"),
(38, 3, 6, "sapphire_metal_bars", 2, "Item_Template"),
(39, 1, 8, "seamist_cloth_squares", 9, "Item_Template"),
(39, 2, 8, "seamist_cloth_squares", 9, "Item_Template"),
(39, 3, 8, "seamist_cloth_squares", 9, "Item_Template"),
(39, 1, 14, "stonewood_wooden_boards", 12, "staff_Item_Template"),
(39, 2, 14, "stonewood_wooden_boards", 12, "staff_Item_Template"),
(39, 3, 14, "stonewood_wooden_boards", 12, "staff_Item_Template"),
(39, 1, 7, "imbued_leather_squares", 9, "Item_Template"),
(39, 2, 7, "imbued_leather_squares", 9, "Item_Template"),
(39, 3, 7, "imbued_leather_squares", 9, "Item_Template"),
(39, 1, 6, "adamantium_metal_bars", 2, "Item_Template"),
(39, 2, 6, "adamantium_metal_bars", 2, "Item_Template"),
(39, 3, 6, "sapphire_metal_bars", 2, "Item_Template"),
(40, 1, 8, "nightshade_cloth_squares", 9, "Item_Template"),
(40, 2, 8, "nightshade_cloth_squares", 9, "Item_Template"),
(40, 3, 8, "nightshade_cloth_squares", 9, "Item_Template"),
(40, 1, 14, "ebonwood_wooden_boards", 6, "staff_Item_Template"),
(40, 2, 14, "ebonwood_wooden_boards", 6, "staff_Item_Template"),
(40, 3, 14, "ebonwood_wooden_boards", 6, "staff_Item_Template"),
(40, 1, 7, "runed_leather_squares", 9, "Item_Template"),
(40, 2, 7, "runed_leather_squares", 9, "Item_Template"),
(40, 3, 7, "runed_leather_squares", 9, "Item_Template"),
(40, 1, 6, "asterite_metal_bars", 2, "Item_Template"),
(40, 2, 6, "asterite_metal_bars", 2, "Item_Template"),
(40, 3, 6, "diamond_metal_bars", 2, "Item_Template"),
(41, 1, 8, "nightshade_cloth_squares", 9, "Item_Template"),
(41, 2, 8, "nightshade_cloth_squares", 9, "Item_Template"),
(41, 3, 8, "nightshade_cloth_squares", 9, "Item_Template"),
(41, 1, 14, "ebonwood_wooden_boards", 6, "staff_Item_Template"),
(41, 2, 14, "ebonwood_wooden_boards", 6, "staff_Item_Template"),
(41, 3, 14, "ebonwood_wooden_boards", 6, "staff_Item_Template"),
(41, 1, 7, "runed_leather_squares", 9, "Item_Template"),
(41, 2, 7, "runed_leather_squares", 9, "Item_Template"),
(41, 3, 7, "runed_leather_squares", 9, "Item_Template"),
(41, 1, 6, "asterite_metal_bars", 2, "Item_Template"),
(41, 2, 6, "asterite_metal_bars", 2, "Item_Template"),
(41, 3, 6, "diamond_metal_bars", 2, "Item_Template"),
(42, 1, 8, "nightshade_cloth_squares", 9, "Item_Template"),
(42, 2, 8, "nightshade_cloth_squares", 9, "Item_Template"),
(42, 3, 8, "nightshade_cloth_squares", 9, "Item_Template"),
(42, 1, 14, "ebonwood_wooden_boards", 6, "staff_Item_Template"),
(42, 2, 14, "ebonwood_wooden_boards", 6, "staff_Item_Template"),
(42, 3, 14, "ebonwood_wooden_boards", 6, "staff_Item_Template"),
(42, 1, 7, "runed_leather_squares", 9, "Item_Template"),
(42, 2, 7, "runed_leather_squares", 9, "Item_Template"),
(42, 3, 7, "runed_leather_squares", 9, "Item_Template"),
(42, 1, 6, "asterite_metal_bars", 2, "Item_Template"),
(42, 2, 6, "asterite_metal_bars", 2, "Item_Template"),
(42, 3, 6, "diamond_metal_bars", 2, "Item_Template"),
(43, 1, 8, "nightshade_cloth_squares", 9, "Item_Template"),
(43, 2, 8, "nightshade_cloth_squares", 9, "Item_Template"),
(43, 3, 8, "nightshade_cloth_squares", 9, "Item_Template"),
(43, 1, 14, "ebonwood_wooden_boards", 6, "staff_Item_Template"),
(43, 2, 14, "ebonwood_wooden_boards", 6, "staff_Item_Template"),
(43, 3, 14, "ebonwood_wooden_boards", 6, "staff_Item_Template"),
(43, 1, 7, "runed_leather_squares", 9, "Item_Template"),
(43, 2, 7, "runed_leather_squares", 9, "Item_Template"),
(43, 3, 7, "runed_leather_squares", 9, "Item_Template"),
(43, 1, 6, "asterite_metal_bars", 2, "Item_Template"),
(43, 2, 6, "asterite_metal_bars", 2, "Item_Template"),
(43, 3, 6, "diamond_metal_bars", 2, "Item_Template"),
(44, 1, 8, "nightshade_cloth_squares", 9, "Item_Template"),
(44, 2, 8, "nightshade_cloth_squares", 9, "Item_Template"),
(44, 3, 8, "nightshade_cloth_squares", 9, "Item_Template"),
(44, 1, 14, "ebonwood_wooden_boards", 6, "staff_Item_Template"),
(44, 2, 14, "ebonwood_wooden_boards", 6, "staff_Item_Template"),
(44, 3, 14, "ebonwood_wooden_boards", 6, "staff_Item_Template"),
(44, 1, 7, "runed_leather_squares", 9, "Item_Template"),
(44, 2, 7, "runed_leather_squares", 9, "Item_Template"),
(44, 3, 7, "runed_leather_squares", 9, "Item_Template"),
(44, 1, 6, "asterite_metal_bars", 2, "Item_Template"),
(44, 2, 6, "asterite_metal_bars", 2, "Item_Template"),
(44, 3, 6, "diamond_metal_bars", 2, "Item_Template"),
(45, 1, 8, "wyvernskin_cloth_squares", 9, "Item_Template"),
(45, 2, 8, "wyvernskin_cloth_squares", 9, "Item_Template"),
(45, 3, 8, "wyvernskin_cloth_squares", 9, "Item_Template"),
(45, 1, 14, "dyrwood_wooden_boards", 6, "staff_Item_Template"),
(45, 2, 14, "dyrwood_wooden_boards", 6, "staff_Item_Template"),
(45, 3, 14, "dyrwood_wooden_boards", 6, "staff_Item_Template"),
(45, 1, 7, "eldritch_leather_squares", 9, "Item_Template"),
(45, 2, 7, "eldritch_leather_squares", 9, "Item_Template"),
(45, 3, 7, "eldritch_leather_squares", 9, "Item_Template"),
(45, 1, 6, "netherium_metal_bars", 2, "Item_Template"),
(45, 2, 6, "netherium_metal_bars", 2, "Item_Template"),
(45, 3, 6, "netherite_metal_bars", 2, "Item_Template"),
(46, 1, 8, "wyvernskin_cloth_squares", 9, "Item_Template"),
(46, 2, 8, "wyvernskin_cloth_squares", 9, "Item_Template"),
(46, 3, 8, "wyvernskin_cloth_squares", 9, "Item_Template"),
(46, 1, 14, "dyrwood_wooden_boards", 6, "staff_Item_Template"),
(46, 2, 14, "dyrwood_wooden_boards", 6, "staff_Item_Template"),
(46, 3, 14, "dyrwood_wooden_boards", 6, "staff_Item_Template"),
(46, 1, 7, "eldritch_leather_squares", 9, "Item_Template"),
(46, 2, 7, "eldritch_leather_squares", 9, "Item_Template"),
(46, 3, 7, "eldritch_leather_squares", 9, "Item_Template"),
(46, 1, 6, "netherium_metal_bars", 2, "Item_Template"),
(46, 2, 6, "netherium_metal_bars", 2, "Item_Template"),
(46, 3, 6, "netherite_metal_bars", 2, "Item_Template"),
(47, 1, 8, "wyvernskin_cloth_squares", 9, "Item_Template"),
(47, 2, 8, "wyvernskin_cloth_squares", 9, "Item_Template"),
(47, 3, 8, "wyvernskin_cloth_squares", 9, "Item_Template"),
(47, 1, 14, "dyrwood_wooden_boards", 6, "staff_Item_Template"),
(47, 2, 14, "dyrwood_wooden_boards", 6, "staff_Item_Template"),
(47, 3, 14, "dyrwood_wooden_boards", 6, "staff_Item_Template"),
(47, 1, 7, "eldritch_leather_squares", 9, "Item_Template"),
(47, 2, 7, "eldritch_leather_squares", 9, "Item_Template"),
(47, 3, 7, "eldritch_leather_squares", 9, "Item_Template"),
(47, 1, 6, "netherium_metal_bars", 2, "Item_Template"),
(47, 2, 6, "netherium_metal_bars", 2, "Item_Template"),
(47, 3, 6, "netherite_metal_bars", 2, "Item_Template"),
(48, 1, 8, "wyvernskin_cloth_squares", 9, "Item_Template"),
(48, 2, 8, "wyvernskin_cloth_squares", 9, "Item_Template"),
(48, 3, 8, "wyvernskin_cloth_squares", 9, "Item_Template"),
(48, 1, 14, "dyrwood_wooden_boards", 6, "staff_Item_Template"),
(48, 2, 14, "dyrwood_wooden_boards", 6, "staff_Item_Template"),
(48, 3, 14, "dyrwood_wooden_boards", 6, "staff_Item_Template"),
(48, 1, 7, "eldritch_leather_squares", 9, "Item_Template"),
(48, 2, 7, "eldritch_leather_squares", 9, "Item_Template"),
(48, 3, 7, "eldritch_leather_squares", 9, "Item_Template"),
(48, 1, 6, "netherium_metal_bars", 2, "Item_Template"),
(48, 2, 6, "netherium_metal_bars", 2, "Item_Template"),
(48, 3, 6, "netherite_metal_bars", 2, "Item_Template"),
(49, 1, 8, "silksteel_cloth_squares", 9, "Item_Template"),
(49, 2, 8, "silksteel_cloth_squares", 9, "Item_Template"),
(49, 3, 8, "silksteel_cloth_squares", 9, "Item_Template"),
(49, 1, 14, "duskwood_wooden_boards", 6, "staff_Item_Template"),
(49, 2, 14, "duskwood_wooden_boards", 6, "staff_Item_Template"),
(49, 3, 14, "duskwood_wooden_boards", 6, "staff_Item_Template"),
(49, 1, 7, "tempered_leather_squares", 9, "Item_Template"),
(49, 2, 7, "tempered_leather_squares", 9, "Item_Template"),
(49, 3, 7, "tempered_leather_squares", 9, "Item_Template"),
(49, 1, 6, "arcanium_metal_bars", 2, "Item_Template"),
(49, 2, 6, "arcanium_metal_bars", 2, "Item_Template"),
(49, 3, 6, "arcanite_metal_bars", 2, "Item_Template"),
(50, 1, 8, "silksteel_cloth_squares", 9, "Item_Template"),
(50, 2, 8, "silksteel_cloth_squares", 9, "Item_Template"),
(50, 3, 8, "silksteel_cloth_squares", 9, "Item_Template"),
(50, 1, 14, "duskwood_wooden_boards", 6, "staff_Item_Template"),
(50, 2, 14, "duskwood_wooden_boards", 6, "staff_Item_Template"),
(50, 3, 14, "duskwood_wooden_boards", 6, "staff_Item_Template"),
(50, 1, 7, "tempered_leather_squares", 9, "Item_Template"),
(50, 2, 7, "tempered_leather_squares", 9, "Item_Template"),
(50, 3, 7, "tempered_leather_squares", 9, "Item_Template"),
(50, 1, 6, "arcanium_metal_bars", 2, "Item_Template"),
(50, 2, 6, "arcanium_metal_bars", 2, "Item_Template"),
(50, 3, 6, "arcanite_metal_bars", 2, "Item_Template"),
(51, 1, 8, "silksteel_cloth_squares", 9, "Item_Template"),
(51, 2, 8, "silksteel_cloth_squares", 9, "Item_Template"),
(51, 3, 8, "silksteel_cloth_squares", 9, "Item_Template"),
(51, 1, 14, "duskwood_wooden_boards", 6, "staff_Item_Template"),
(51, 2, 14, "duskwood_wooden_boards", 6, "staff_Item_Template"),
(51, 3, 14, "duskwood_wooden_boards", 6, "staff_Item_Template"),
(51, 1, 7, "tempered_leather_squares", 9, "Item_Template"),
(51, 2, 7, "tempered_leather_squares", 9, "Item_Template"),
(51, 3, 7, "tempered_leather_squares", 9, "Item_Template"),
(51, 1, 6, "arcanium_metal_bars", 2, "Item_Template"),
(51, 2, 6, "arcanium_metal_bars", 2, "Item_Template"),
(51, 3, 6, "arcanite_metal_bars", 2, "Item_Template"),


        };

        public static eCraftingSkill GetCraftSkillForLoot(InventoryItem item)
        {
            switch (item.Bonus)
            {
                case 1:
                    return eCraftingSkill.ClothWorking;
                case 2:
                    return eCraftingSkill.LeatherCrafting;
                case 3:
                    return eCraftingSkill.WoodWorking;
                case 4:
                    return eCraftingSkill.MetalWorking;
            }
            return eCraftingSkill.BasicCrafting;
        }
        public SalvageReturn GetSalvage(GamePlayer Player, InventoryItem Item)
        {
            SalvageReturn Yield = new SalvageReturn();

            //Set some default return values for the returning fuction
            Yield.ID = string.Empty;
            Yield.Count = 0;

            int ObjectType = Item.Object_Type;
            string Description = Item.Description;
            int ItemType = Item.Item_Type;
            int Extension = (int)Item.SalvageExtension;


            /*  Use Extension 0 - 3 for crafted armor
             *  Extension 0 = Lower Class
             *  Extension 1 = Middle Class
             *  Extension 2 = Upper Class
             *  Extension 3 = High Class        
            */

            //Determine Item Level
            //For weapons (DPS - 1.2) / .3 = level.
            //For cloth, AF = level. 
            //For other armors, AF/2 = level.

            eCraftingSkill craftSkill = GetCraftSkillForLoot(Item);
            int secondarySkill = Player.GetCraftingSkillValue(craftSkill);
            Player.Say($"For trashloot we're basing it on {secondarySkill} skill");
            double itemLevelToBaseOn = secondarySkill / 20;
            if (itemLevelToBaseOn < 1)
                itemLevelToBaseOn = 1;

            if (itemLevelToBaseOn > 51)
                itemLevelToBaseOn = 51;


            var item = salvageData.Where(A => A.Item3 == (int)craftSkill && A.Item1 == itemLevelToBaseOn).FirstOrDefault();
            if (item.Item1 == 0)
            {
                Player.Say($"Item1 is 0 for itemLevelToBaseOn:{itemLevelToBaseOn}");
                return new SalvageReturn()
                {
                    Count = 0,
                };
            }
            int tier = (int)(secondarySkill / 100);
            return new SalvageReturn()
            {
                Count = item.Item5,
                ID = item.Item4,
                Skill = secondarySkill,
                Level = Item.Level,
                Material = item.Item4,
                MSRP = 100,
                Tier = tier
            };
        }
        //Not in use
        private int CalculateLoss(GamePlayer player, int SubSkill, int ItemSkill, int SubTier)
        {
            //TODO
            return 0;
        }
    }
}



