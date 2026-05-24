using System;
using System.Collections.Generic;
using DOL.Database;
using DOL.GS.Commands.Structured;
using DOL.GS.PacketHandler;
using DOL.Language;

namespace DOL.GS.Commands
{
    [Cmd("&item",
         ePrivLevel.GM,
         "GMCommands.Item.Description",
         "GMCommands.Item.Information",
         "GMCommands.Item.Usage.Blank",
         "GMCommands.Item.Usage.Info",
         "GMCommands.Item.Usage.Create",
         "GMCommands.Item.Usage.Count",
         "GMCommands.Item.Usage.MaxCount",
         "GMCommands.Item.Usage.PackSize",
         "GMCommands.Item.Usage.Model",
         "GMCommands.Item.Usage.Extension",
         "GMCommands.Item.Usage.Color",
         "GMCommands.Item.Usage.Effect",
         "GMCommands.Item.Usage.Name",
         "/item description <Description> <slot> - set the description of this item",
         "GMCommands.Item.Usage.CrafterName",
         "GMCommands.Item.Usage.Type",
         "GMCommands.Item.Usage.Object",
         "GMCommands.Item.Usage.Hand",
         "GMCommands.Item.Usage.DamageType",
         "GMCommands.Item.Usage.Emblem",
         "GMCommands.Item.Usage.Price",
         "GMCommands.Item.Usage.Condition",
         "GMCommands.Item.Usage.Quality",
         "GMCommands.Item.Usage.Durability",
         "GMCommands.Item.Usage.isPickable",
         "GMCommands.Item.Usage.IsNotLosingDUR",
         "GMCommands.Item.Usage.IsIndestructible",
         "GMCommands.Item.Usage.isDropable",
         "GMCommands.Item.Usage.IsTradable",
         "GMCommands.Item.Usage.IsStackable",
         "GMCommands.Item.Usage.CanDropAsLoot",
         "GMCommands.Item.Usage.Bonus",
         "GMCommands.Item.Usage.mBonus",
         "GMCommands.Item.Usage.Weight",
         "GMCommands.Item.Usage.DPS_AF",
         "GMCommands.Item.Usage.SPD_ABS",
         "GMCommands.Item.Usage.Material",
         "GMCommands.Item.Usage.Spell",
         "GMCommands.Item.Usage.Spell1",
         "GMCommands.Item.Usage.Proc",
         "GMCommands.Item.Usage.Proc1",
         "/item procchance <chance>",
         "GMCommands.Item.Usage.Poison",
         "GMCommands.Item.Usage.Realm",
         "/item classtype <ClassType> <slot> - Set this items ClassType",
         "/item packageid <PackageID> <slot> - Set this items PackageID",
         "/item levelrequired <level> <slot> - Set the required level needed to use spells and procs on this item",
         "/item bonuslevel <level> <slot> - Set the level required for item bonuses to effect player",
         "/item flags <flags> <slot> - Set the flags for this item",
         "/item classes <csv_allowed_classes> <slot> - Set and replace the Allowed Classes field (0 for everybody)",
         "/item salvageid <SalvageYield ID> <slot> - Set the SalvageYieldID for this item",
         "/item salvageinfo <SalvageYield ID> <slot> - Show the salvage yield for this item",
         "/item update <slot> - Changes to this item will also be made to the DbItemTemplate and can be saved in the DB.",
         "/item save <TemplateID> [slot #]' - Create a new template or save an existing one",
         "/item addunique <id_nb> <slot> - save item as an unique one",
         "/item saveunique <id_nb> <slot> - update a unique item",
         "GMCommands.Item.Usage.FindID",
         "GMCommands.Item.Usage.FindName",
         "/item load <id_nb> - Load an item from the DB and replace or add item to the DbItemTemplate cache",
         "/item loadpackage <packageid> | **all** - Load all the items in a package from the DB and replace or add to the DbItemTemplate cache. **all** is loading all items [! SLOW !]",
         "/item loadspells - Read each item spell from the database and update the global spell list")]
    public class ItemCommandHandler : StructuredCommandHandler
    {
        private static readonly Logging.Logger Log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        private const int MaxFindNameMenuLines = 20;
        private const int FindNameHeaderLines = 3;
        private const int FindNameNavigationLines = 1;
        private const int FindNameItemsPerPage = MaxFindNameMenuLines - FindNameHeaderLines - FindNameNavigationLines;
        private static readonly CommandSpec ItemCommand = BuildItemCommand();

        protected override CommandSpec Command => ItemCommand;

        private static CommandSpec BuildItemCommand()
        {
            return CommandBuilder.Command("&item", ePrivLevel.GM, "GMCommands.Item.Description", root =>
            {
                root.Subcommand("blank", c => c.Syntax("/item blank").Description("GMCommands.Item.Usage.Blank").Handler(ctx => ((ItemCommandHandler)ctx.Owner).HandleBlank(ctx)));
                root.Subcommand("info", c => c.Syntax("/item info <templateId>").Description("GMCommands.Item.Usage.Info").Arg("templateId").Handler(ctx => ((ItemCommandHandler)ctx.Owner).HandleInfo(ctx)));
                root.Subcommand("create", c => c.Syntax("/item create <templateId> [count]").Description("GMCommands.Item.Usage.Create").Arg("templateId").OptionalArg("count", CommandArgumentKind.Int).Handler(ctx => ((ItemCommandHandler)ctx.Owner).HandleCreate(ctx)));
                root.Subcommand("count", c => c.Syntax("/item count <count> [slot]").Description("GMCommands.Item.Usage.Count").IntArg("count").OptionalArg("slot", CommandArgumentKind.Int).Handler(ctx => ((ItemCommandHandler)ctx.Owner).HandleCount(ctx)));
                root.Subcommand("maxcount", c => c.Syntax("/item maxcount <count> [slot]").Description("GMCommands.Item.Usage.MaxCount").IntArg("count").OptionalArg("slot", CommandArgumentKind.Int).Handler(ctx => ((ItemCommandHandler)ctx.Owner).HandleMaxcount(ctx)));
                root.Subcommand("packsize", c => c.Syntax("/item packsize <size> [slot]").Description("GMCommands.Item.Usage.PackSize").IntArg("size").OptionalArg("slot", CommandArgumentKind.Int).Handler(ctx => ((ItemCommandHandler)ctx.Owner).HandlePacksize(ctx)));
                root.Subcommand("model", c => c.Syntax("/item model <model> [slot]").Description("GMCommands.Item.Usage.Model").UIntArg("model").OptionalArg("slot", CommandArgumentKind.Int).Handler(ctx => ((ItemCommandHandler)ctx.Owner).HandleModel(ctx)));
                root.Subcommand("extension", c => c.Syntax("/item extension <extension> [slot]").Description("GMCommands.Item.Usage.Extension").UIntArg("extension").OptionalArg("slot", CommandArgumentKind.Int).Handler(ctx => ((ItemCommandHandler)ctx.Owner).HandleExtension(ctx)));
                root.Subcommand("color", c => c.Syntax("/item color <color> [slot]").Description("GMCommands.Item.Usage.Color").UIntArg("color").OptionalArg("slot", CommandArgumentKind.Int).Handler(ctx => ((ItemCommandHandler)ctx.Owner).HandleColor(ctx)));
                root.Subcommand("effect", c => c.Syntax("/item effect <effect> [slot]").Description("GMCommands.Item.Usage.Effect").UIntArg("effect").OptionalArg("slot", CommandArgumentKind.Int).Handler(ctx => ((ItemCommandHandler)ctx.Owner).HandleEffect(ctx)));
                root.Subcommand("name", c => c.Syntax("/item name <name> [slot]").Description("GMCommands.Item.Usage.Name").RemainingText("nameAndOptionalSlot").Handler(ctx => ((ItemCommandHandler)ctx.Owner).HandleName(ctx)));
                root.Subcommand("description", c => c.Syntax("/item description <description> [slot]").Description("/item description <Description> <slot> - set the description of this item").RemainingText("descriptionAndOptionalSlot").Handler(ctx => ((ItemCommandHandler)ctx.Owner).HandleDescription(ctx)));
                root.Subcommand("craftername", c => c.Syntax("/item craftername <name> [slot]").Description("GMCommands.Item.Usage.CrafterName").RemainingText("crafterNameAndOptionalSlot").Handler(ctx => ((ItemCommandHandler)ctx.Owner).HandleCraftername(ctx)));
                root.Subcommand("type", c => c.Syntax("/item type <type> [slot]").Description("GMCommands.Item.Usage.Type").IntArg("type").OptionalArg("slot", CommandArgumentKind.Int).Handler(ctx => ((ItemCommandHandler)ctx.Owner).HandleType(ctx)));
                root.Subcommand("object", c => c.Syntax("/item object <objectType> [slot]").Description("GMCommands.Item.Usage.Object").IntArg("objectType").OptionalArg("slot", CommandArgumentKind.Int).Handler(ctx => ((ItemCommandHandler)ctx.Owner).HandleObject(ctx)));
                root.Subcommand("hand", c => c.Syntax("/item hand <hand> [slot]").Description("GMCommands.Item.Usage.Hand").IntArg("hand").OptionalArg("slot", CommandArgumentKind.Int).Handler(ctx => ((ItemCommandHandler)ctx.Owner).HandleHand(ctx)));
                root.Subcommand("damagetype", c => c.Syntax("/item damagetype <damageType> [slot]").Description("GMCommands.Item.Usage.DamageType").IntArg("damageType").OptionalArg("slot", CommandArgumentKind.Int).Handler(ctx => ((ItemCommandHandler)ctx.Owner).HandleDamagetype(ctx)));
                root.Subcommand("emblem", c => c.Syntax("/item emblem <emblem> [slot]").Description("GMCommands.Item.Usage.Emblem").IntArg("emblem").OptionalArg("slot", CommandArgumentKind.Int).Handler(ctx => ((ItemCommandHandler)ctx.Owner).HandleEmblem(ctx)));
                root.Subcommand("level", c => c.Syntax("/item level <level> [slot]").IntArg("level").OptionalArg("slot", CommandArgumentKind.Int).Handler(ctx => ((ItemCommandHandler)ctx.Owner).HandleLevel(ctx)));
                root.Subcommand("price", c => c.Syntax("/item price <price> [slot]").Description("GMCommands.Item.Usage.Price").IntArg("price").OptionalArg("slot", CommandArgumentKind.Int).Handler(ctx => ((ItemCommandHandler)ctx.Owner).HandlePrice(ctx)));
                root.Subcommand("condition", c => c.Syntax("/item condition <condition> [slot]").Description("GMCommands.Item.Usage.Condition").IntArg("condition").OptionalArg("slot", CommandArgumentKind.Int).Handler(ctx => ((ItemCommandHandler)ctx.Owner).HandleCondition(ctx)));
                root.Subcommand("quality", c => c.Syntax("/item quality <quality> [slot]").Description("GMCommands.Item.Usage.Quality").IntArg("quality").OptionalArg("slot", CommandArgumentKind.Int).Handler(ctx => ((ItemCommandHandler)ctx.Owner).HandleQuality(ctx)));
                root.Subcommand("durability", c => c.Syntax("/item durability <durability> [slot]").Description("GMCommands.Item.Usage.Durability").IntArg("durability").OptionalArg("slot", CommandArgumentKind.Int).Handler(ctx => ((ItemCommandHandler)ctx.Owner).HandleDurability(ctx)));
                root.Subcommand("bonus", c => c.Syntax("/item bonus <slot> <bonusType> <bonusValue> [itemSlot]").Description("GMCommands.Item.Usage.Bonus").RemainingText("bonusArguments").Handler(ctx => ((ItemCommandHandler)ctx.Owner).HandleBonus(ctx)));
                root.Subcommand("mbonus", c => c.Syntax("/item mbonus <bonusType> <bonusValue> [slot]").Description("GMCommands.Item.Usage.mBonus").RemainingText("bonusArguments").Handler(ctx => ((ItemCommandHandler)ctx.Owner).HandleMbonus(ctx)));
                root.Subcommand("weight", c => c.Syntax("/item weight <weight> [slot]").Description("GMCommands.Item.Usage.Weight").IntArg("weight").OptionalArg("slot", CommandArgumentKind.Int).Handler(ctx => ((ItemCommandHandler)ctx.Owner).HandleWeight(ctx)));
                root.Subcommand("dps_af", c => c.Syntax("/item dps_af <value> [slot]").Description("GMCommands.Item.Usage.DPS_AF").IntArg("value").OptionalArg("slot", CommandArgumentKind.Int).Handler(ctx => ((ItemCommandHandler)ctx.Owner).HandleAf(ctx)));
                root.Subcommand("dps", c => c.Syntax("/item dps <value> [slot]").Alias("af").IntArg("value").OptionalArg("slot", CommandArgumentKind.Int).Handler(ctx => ((ItemCommandHandler)ctx.Owner).HandleAf(ctx)));
                root.Subcommand("spd_abs", c => c.Syntax("/item spd_abs <value> [slot]").Description("GMCommands.Item.Usage.SPD_ABS").IntArg("value").OptionalArg("slot", CommandArgumentKind.Int).Handler(ctx => ((ItemCommandHandler)ctx.Owner).HandleAbs(ctx)));
                root.Subcommand("spd", c => c.Syntax("/item spd <value> [slot]").Alias("abs").IntArg("value").OptionalArg("slot", CommandArgumentKind.Int).Handler(ctx => ((ItemCommandHandler)ctx.Owner).HandleAbs(ctx)));
                root.Subcommand("isdropable", c => c.Syntax("/item isdropable <true|false> [slot]").Description("GMCommands.Item.Usage.isDropable").Arg("value").OptionalArg("slot", CommandArgumentKind.Int).Handler(ctx => ((ItemCommandHandler)ctx.Owner).HandleIsdropable(ctx)));
                root.Subcommand("ispickable", c => c.Syntax("/item ispickable <true|false> [slot]").Description("GMCommands.Item.Usage.isPickable").Arg("value").OptionalArg("slot", CommandArgumentKind.Int).Handler(ctx => ((ItemCommandHandler)ctx.Owner).HandleIspickable(ctx)));
                root.Subcommand("isnotlosingdur", c => c.Syntax("/item isnotlosingdur <true|false> [slot]").Description("GMCommands.Item.Usage.IsNotLosingDUR").Arg("value").OptionalArg("slot", CommandArgumentKind.Int).Handler(ctx => ((ItemCommandHandler)ctx.Owner).HandleIsnotlosingdur(ctx)));
                root.Subcommand("isindestructible", c => c.Syntax("/item isindestructible <true|false> [slot]").Description("GMCommands.Item.Usage.IsIndestructible").Arg("value").OptionalArg("slot", CommandArgumentKind.Int).Handler(ctx => ((ItemCommandHandler)ctx.Owner).HandleIsindestructible(ctx)));
                root.Subcommand("istradable", c => c.Syntax("/item istradable <true|false> [slot]").Description("GMCommands.Item.Usage.IsTradable").Arg("value").OptionalArg("slot", CommandArgumentKind.Int).Handler(ctx => ((ItemCommandHandler)ctx.Owner).HandleIstradable(ctx)));
                root.Subcommand("candropasloot", c => c.Syntax("/item candropasloot <true|false> [slot]").Description("GMCommands.Item.Usage.CanDropAsLoot").Arg("value").OptionalArg("slot", CommandArgumentKind.Int).Handler(ctx => ((ItemCommandHandler)ctx.Owner).HandleCandropasloot(ctx)));
                root.Subcommand("spell", c => c.Syntax("/item spell <spellId> [slot]").Description("GMCommands.Item.Usage.Spell").IntArg("spellId").OptionalArg("slot", CommandArgumentKind.Int).Handler(ctx => ((ItemCommandHandler)ctx.Owner).HandleSpell(ctx)));
                root.Subcommand("spell1", c => c.Syntax("/item spell1 <spellId> [slot]").Description("GMCommands.Item.Usage.Spell1").IntArg("spellId").OptionalArg("slot", CommandArgumentKind.Int).Handler(ctx => ((ItemCommandHandler)ctx.Owner).HandleSpell1(ctx)));
                root.Subcommand("proc", c => c.Syntax("/item proc <spellId> [slot]").Description("GMCommands.Item.Usage.Proc").IntArg("spellId").OptionalArg("slot", CommandArgumentKind.Int).Handler(ctx => ((ItemCommandHandler)ctx.Owner).HandleProc(ctx)));
                root.Subcommand("proc1", c => c.Syntax("/item proc1 <spellId> [slot]").Description("GMCommands.Item.Usage.Proc1").IntArg("spellId").OptionalArg("slot", CommandArgumentKind.Int).Handler(ctx => ((ItemCommandHandler)ctx.Owner).HandleProc1(ctx)));
                root.Subcommand("procchance", c => c.Syntax("/item procchance <chance> [slot]").Description("/item procchance <chance>").IntArg("chance").OptionalArg("slot", CommandArgumentKind.Int).Handler(ctx => ((ItemCommandHandler)ctx.Owner).HandleProcchance(ctx)));
                root.Subcommand("poison", c => c.Syntax("/item poison <spellId> [slot]").Description("GMCommands.Item.Usage.Poison").IntArg("spellId").OptionalArg("slot", CommandArgumentKind.Int).Handler(ctx => ((ItemCommandHandler)ctx.Owner).HandlePoison(ctx)));
                root.Subcommand("realm", c => c.Syntax("/item realm <realm> [slot]").Description("GMCommands.Item.Usage.Realm").IntArg("realm").OptionalArg("slot", CommandArgumentKind.Int).Handler(ctx => ((ItemCommandHandler)ctx.Owner).HandleRealm(ctx)));
                root.Subcommand("classtype", c => c.Syntax("/item classtype <classType> [slot]").Description("/item classtype <ClassType> <slot> - Set this items ClassType").Arg("classType").OptionalArg("slot", CommandArgumentKind.Int).Handler(ctx => ((ItemCommandHandler)ctx.Owner).HandleClasstype(ctx)));
                root.Subcommand("packageid", c => c.Syntax("/item packageid <packageId> [slot]").Description("/item packageid <PackageID> <slot> - Set this items PackageID").Arg("packageId").OptionalArg("slot", CommandArgumentKind.Int).Handler(ctx => ((ItemCommandHandler)ctx.Owner).HandlePackageid(ctx)));
                root.Subcommand("levelrequired", c => c.Syntax("/item levelrequired <level> [slot]").Description("/item levelrequired <level> <slot> - Set the required level needed to use spells and procs on this item").IntArg("level").OptionalArg("slot", CommandArgumentKind.Int).Handler(ctx => ((ItemCommandHandler)ctx.Owner).HandleLevelrequired(ctx)));
                root.Subcommand("bonuslevel", c => c.Syntax("/item bonuslevel <level> [slot]").Description("/item bonuslevel <level> <slot> - Set the level required for item bonuses to effect player").IntArg("level").OptionalArg("slot", CommandArgumentKind.Int).Handler(ctx => ((ItemCommandHandler)ctx.Owner).HandleBonuslevel(ctx)));
                root.Subcommand("flags", c => c.Syntax("/item flags <flags> [slot]").Description("/item flags <flags> <slot> - Set the flags for this item").IntArg("flags").OptionalArg("slot", CommandArgumentKind.Int).Handler(ctx => ((ItemCommandHandler)ctx.Owner).HandleFlags(ctx)));
                root.Subcommand("classes", c => c.Syntax("/item classes <csv_allowed_classes> [slot]").Description("/item classes <csv_allowed_classes> <slot> - Set and replace the Allowed Classes field (0 for everybody)").Arg("csvAllowedClasses").OptionalArg("slot", CommandArgumentKind.Int).Handler(ctx => ((ItemCommandHandler)ctx.Owner).HandleClasses(ctx)));
                root.Subcommand("salvageid", c => c.Syntax("/item salvageid <salvageYieldId> [slot]").Description("/item salvageid <SalvageYield ID> <slot> - Set the SalvageYieldID for this item").IntArg("salvageYieldId").OptionalArg("slot", CommandArgumentKind.Int).Handler(ctx => ((ItemCommandHandler)ctx.Owner).HandleSalvageid(ctx)));
                root.Subcommand("salvageinfo", c => c.Syntax("/item salvageinfo [slot]").Description("/item salvageinfo <SalvageYield ID> <slot> - Show the salvage yield for this item").OptionalArg("slot", CommandArgumentKind.Int).Handler(ctx => ((ItemCommandHandler)ctx.Owner).HandleSalvageinfo(ctx)));
                root.Subcommand("update", c => c.Syntax("/item update [slot]").Alias("updatetemplate").Description("/item update <slot> - Changes to this item will also be made to the DbItemTemplate and can be saved in the DB.").OptionalArg("slot", CommandArgumentKind.Int).Handler(ctx => ((ItemCommandHandler)ctx.Owner).HandleUpdatetemplate(ctx)));
                root.Subcommand("save", c => c.Syntax("/item save [templateId] [slot]").Description("/item save <TemplateID> [slot #]' - Create a new template or save an existing one").OptionalArg("templateId").OptionalArg("slot", CommandArgumentKind.Int).Handler(ctx => ((ItemCommandHandler)ctx.Owner).HandleAddunique(ctx)));
                root.Subcommand("addunique", c => c.Syntax("/item addunique <id_nb> [slot]").Description("/item addunique <id_nb> <slot> - save item as an unique one").Arg("idNb").OptionalArg("slot", CommandArgumentKind.Int).Handler(ctx => ((ItemCommandHandler)ctx.Owner).HandleAddunique(ctx)));
                root.Subcommand("saveunique", c => c.Syntax("/item saveunique [id_nb] [slot]").Description("/item saveunique <id_nb> <slot> - update a unique item").OptionalArg("idNb").OptionalArg("slot", CommandArgumentKind.Int).Handler(ctx => ((ItemCommandHandler)ctx.Owner).HandleSaveunique(ctx)));
                root.Subcommand("findid", c => c.Syntax("/item findid <idPart>").Description("GMCommands.Item.Usage.FindID").RemainingText("idPart").Handler(ctx => ((ItemCommandHandler)ctx.Owner).HandleFindid(ctx)));
                root.Subcommand("findname", c => c.Syntax("/item findname <namePart>").Description("GMCommands.Item.Usage.FindName").RemainingText("namePart").Handler(ctx => ((ItemCommandHandler)ctx.Owner).HandleFindname(ctx)));
                root.Subcommand("load", c => c.Syntax("/item load <id_nb>").Description("/item load <id_nb> - Load an item from the DB and replace or add item to the DbItemTemplate cache").Arg("idNb").Handler(ctx => ((ItemCommandHandler)ctx.Owner).HandleLoad(ctx)));
                root.Subcommand("reloadall", c => c.Syntax("/item reloadall").Handler(ctx => ((ItemCommandHandler)ctx.Owner).HandleReloadall(ctx)));
                root.Subcommand("loadpackage", c => c.Syntax("/item loadpackage <packageid|**all**>").Description("/item loadpackage <packageid> | **all** - Load all the items in a package from the DB and replace or add to the DbItemTemplate cache. **all** is loading all items [! SLOW !]").Arg("packageId").Handler(ctx => ((ItemCommandHandler)ctx.Owner).HandleLoadpackage(ctx)));
                root.Subcommand("loadspells", c => c.Syntax("/item loadspells [slot]").Description("/item loadspells - Read each item spell from the database and update the global spell list").OptionalArg("slot", CommandArgumentKind.Int).Handler(ctx => ((ItemCommandHandler)ctx.Owner).HandleLoadspells(ctx)));
            });
        }

        private void HandleBlank(CommandContext context)
        {
            GameClient client = context.Client;
            string[] args = context.RawArgs;

            try
            {

                DbItemTemplate newTemplate = new DbItemTemplate
                {
                    Name = "(blank item)",
                    Id_nb = DbInventoryItem.BLANK_ITEM
                };
                GameInventoryItem item = new GameInventoryItem(newTemplate);
                if (client.Player.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, item))
                {
                    client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "GMCommands.Item.Blank.ItemCreated"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    InventoryLogging.LogInventoryAction(client.Player, client.Player, eInventoryActionType.Other, item.Template, item.Count);
                }
                else
                {
                    client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "GMCommands.Item.Blank.CreationError"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }
                return;

            }
            catch
            {
                DisplaySyntax(client);
            }
        }

        private void HandleClasses(CommandContext context)
        {
            GameClient client = context.Client;
            string[] args = context.RawArgs;

            try
            {

                int slot = (int)eInventorySlot.LastBackpack;

                if (args.Length >= 4)
                {
                    slot = Convert.ToInt32(args[3]);
                }

                DbInventoryItem item = client.Player.Inventory.GetItem((eInventorySlot)slot);

                if (item == null)
                {
                    client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "GMCommands.Item.Count.NoItemInSlot", slot), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }

                item.AllowedClasses = args[2].Trim();
                return;

            }
            catch
            {
                DisplaySyntax(client);
            }
        }

        private void HandleCreate(CommandContext context)
        {
            GameClient client = context.Client;
            string[] args = context.RawArgs;

            try
            {

                DbItemTemplate template = GameServer.Database.FindObjectByKey<DbItemTemplate>(args[2]);
                if (template == null)
                {
                    client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "GMCommands.Item.Create.NotFound", args[2]), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }
                else
                {
                    int count = 1;
                    if (args.Length >= 4)
                    {
                        try
                        {
                            count = Convert.ToInt32(args[3]);
                            if (count < 1)
                                count = 1;
                        }
                        catch (Exception)
                        {
                        }
                    }

                    DbInventoryItem item = GameInventoryItem.Create(template);
                    if (item.IsStackable)
                    {
                        item.Count = count;
                    }
                    if (client.Player.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, item))
                    {
                        client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "GMCommands.Item.Create.Created", item.Level, item.GetName(0, false), count), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        InventoryLogging.LogInventoryAction(client.Player, client.Player, eInventoryActionType.Other, item.Template, item.Count);
                    }
                }
                return;

            }
            catch
            {
                DisplaySyntax(client);
            }
        }

        private void HandleCount(CommandContext context)
        {
            GameClient client = context.Client;
            string[] args = context.RawArgs;

            try
            {

                int slot = (int)eInventorySlot.LastBackpack;

                if (args.Length >= 4)
                {
                    slot = Convert.ToInt32(args[3]);
                }

                DbInventoryItem item = client.Player.Inventory.GetItem((eInventorySlot)slot);

                if (item == null)
                {
                    client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "GMCommands.Item.Count.NoItemInSlot", slot), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }
                if (!item.IsStackable)
                {
                    client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "GMCommands.Item.Count.NotStackable", item.GetName(0, true)), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }
                if (Convert.ToInt32(args[2]) < 1)
                {
                    item.Count = 1;
                }
                else
                {
                    item.Count = Convert.ToInt32(args[2]);
                }

                client.Out.SendInventoryItemsUpdate(new DbInventoryItem[] { item });
                client.Player.UpdateEncumbrance();
                return;

            }
            catch
            {
                DisplaySyntax(client);
            }
        }

        private void HandleMaxcount(CommandContext context)
        {
            GameClient client = context.Client;
            string[] args = context.RawArgs;

            try
            {

                int slot = (int)eInventorySlot.LastBackpack;

                if (args.Length >= 4)
                {
                    slot = Convert.ToInt32(args[3]);
                }

                DbInventoryItem item = client.Player.Inventory.GetItem((eInventorySlot)slot);

                if (item == null)
                {
                    client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "GMCommands.Item.Count.NoItemInSlot", slot), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }
                item.MaxCount = Convert.ToInt32(args[2]);
                if (item.MaxCount < 1)
                    item.MaxCount = 1;
                return;

            }
            catch
            {
                DisplaySyntax(client);
            }
        }

        private void HandlePacksize(CommandContext context)
        {
            GameClient client = context.Client;
            string[] args = context.RawArgs;

            try
            {

                int slot = (int)eInventorySlot.LastBackpack;

                if (args.Length >= 4)
                {
                    slot = Convert.ToInt32(args[3]);
                }

                DbInventoryItem item = client.Player.Inventory.GetItem((eInventorySlot)slot);

                if (item == null)
                {
                    client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "GMCommands.Item.Count.NoItemInSlot", slot), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }
                item.PackSize = Convert.ToInt32(args[2]);
                if (item.PackSize < 1)
                    item.PackSize = 1;
                return;

            }
            catch
            {
                DisplaySyntax(client);
            }
        }

        private void HandleInfo(CommandContext context)
        {
            GameClient client = context.Client;
            string[] args = context.RawArgs;

            try
            {

                DbItemTemplate obj = GameServer.Database.FindObjectByKey<DbItemTemplate>(args[2]);
                if (obj == null)
                {
                    client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "GMCommands.Item.Info.ItemTemplateUnknown", args[2]), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }
                GameInventoryItem invItem = GameInventoryItem.Create(obj);
                var objectInfo = new List<string>();
                invItem.WriteTechnicalInfo(objectInfo, client);
                client.Out.SendCustomTextWindow(LanguageMgr.GetTranslation(client.Account.Language, "GMCommands.Item.Info.Informations", obj.Id_nb), objectInfo);
                return;

            }
            catch
            {
                DisplaySyntax(client);
            }
        }

        private void HandleModel(CommandContext context)
        {
            GameClient client = context.Client;
            string[] args = context.RawArgs;

            try
            {

                int slot = (int)eInventorySlot.LastBackpack;
                if (args.Length >= 4)
                {
                    try
                    {
                        slot = Convert.ToInt32(args[3]);
                    }
                    catch
                    {
                        slot = (int)eInventorySlot.LastBackpack;
                    }
                }
                DbInventoryItem item = client.Player.Inventory.GetItem((eInventorySlot)slot);
                if (item == null)
                {
                    client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "GMCommands.Item.Count.NoItemInSlot", slot), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }
                item.Model = Convert.ToUInt16(args[2]);
                client.Out.SendInventoryItemsUpdate(new DbInventoryItem[] { item });
                if (item.SlotPosition < (int)eInventorySlot.FirstBackpack)
                    client.Player.UpdateEquipmentAppearance();
                return;

            }
            catch
            {
                DisplaySyntax(client);
            }
        }

        private void HandleExtension(CommandContext context)
        {
            GameClient client = context.Client;
            string[] args = context.RawArgs;

            try
            {

                int slot = (int)eInventorySlot.LastBackpack;
                if (args.Length >= 4)
                {
                    try
                    {
                        slot = Convert.ToInt32(args[3]);
                    }
                    catch
                    {
                        slot = (int)eInventorySlot.LastBackpack;
                    }
                }
                DbInventoryItem item = client.Player.Inventory.GetItem((eInventorySlot)slot);
                if (item == null)
                {
                    client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "GMCommands.Item.Count.NoItemInSlot", slot), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }
                item.Extension = Convert.ToByte(args[2]);

                if (item.Template is DbItemUnique || (item.Template is DbItemTemplate && (item.Template as DbItemTemplate).AllowUpdate))
                {
                    item.Template.Extension = item.Extension;
                }

                client.Out.SendInventoryItemsUpdate(new DbInventoryItem[] { item });
                if (item.SlotPosition < (int)eInventorySlot.FirstBackpack)
                    client.Player.UpdateEquipmentAppearance();
                return;

            }
            catch
            {
                DisplaySyntax(client);
            }
        }

        private void HandleColor(CommandContext context)
        {
            GameClient client = context.Client;
            string[] args = context.RawArgs;

            try
            {

                int slot = (int)eInventorySlot.LastBackpack;
                if (args.Length >= 4)
                {
                    try
                    {
                        slot = Convert.ToInt32(args[3]);
                    }
                    catch
                    {
                        slot = (int)eInventorySlot.LastBackpack;
                    }
                }
                DbInventoryItem item = client.Player.Inventory.GetItem((eInventorySlot)slot);
                if (item == null)
                {
                    client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "GMCommands.Item.Count.NoItemInSlot", slot), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }
                item.Color = Convert.ToUInt16(args[2]);

                if (item.Template is DbItemUnique || (item.Template is DbItemTemplate && (item.Template as DbItemTemplate).AllowUpdate))
                {
                    item.Template.Color = item.Color;
                }

                client.Out.SendInventoryItemsUpdate(new DbInventoryItem[] { item });
                if (item.SlotPosition < (int)eInventorySlot.FirstBackpack)
                    client.Player.UpdateEquipmentAppearance();
                return;

            }
            catch
            {
                DisplaySyntax(client);
            }
        }

        private void HandleEffect(CommandContext context)
        {
            GameClient client = context.Client;
            string[] args = context.RawArgs;

            try
            {

                int slot = (int)eInventorySlot.LastBackpack;
                if (args.Length >= 4)
                {
                    try
                    {
                        slot = Convert.ToInt32(args[3]);
                    }
                    catch
                    {
                        slot = (int)eInventorySlot.LastBackpack;
                    }
                }
                DbInventoryItem item = client.Player.Inventory.GetItem((eInventorySlot)slot);
                if (item == null)
                {
                    client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "GMCommands.Item.Count.NoItemInSlot", slot), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }
                item.Effect = Convert.ToUInt16(args[2]);
                client.Out.SendInventoryItemsUpdate(new DbInventoryItem[] { item });
                if (item.SlotPosition < (int)eInventorySlot.FirstBackpack)
                    client.Player.UpdateEquipmentAppearance();
                return;

            }
            catch
            {
                DisplaySyntax(client);
            }
        }

        private void HandleType(CommandContext context)
        {
            GameClient client = context.Client;
            string[] args = context.RawArgs;

            try
            {

                int slot = (int)eInventorySlot.LastBackpack;
                if (args.Length >= 4)
                {
                    try
                    {
                        slot = Convert.ToInt32(args[3]);
                    }
                    catch
                    {
                        slot = (int)eInventorySlot.LastBackpack;
                    }
                }
                DbInventoryItem item = client.Player.Inventory.GetItem((eInventorySlot)slot);
                if (item == null)
                {
                    client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "GMCommands.Item.Count.NoItemInSlot", slot), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }
                item.Item_Type = Convert.ToInt32(args[2]);
                client.Out.SendInventoryItemsUpdate(new DbInventoryItem[] { item });
                return;

            }
            catch
            {
                DisplaySyntax(client);
            }
        }

        private void HandleObject(CommandContext context)
        {
            GameClient client = context.Client;
            string[] args = context.RawArgs;

            try
            {

                int slot = (int)eInventorySlot.LastBackpack;
                if (args.Length >= 4)
                {
                    try
                    {
                        slot = Convert.ToInt32(args[3]);
                    }
                    catch
                    {
                        slot = (int)eInventorySlot.LastBackpack;
                    }
                }
                DbInventoryItem item = client.Player.Inventory.GetItem((eInventorySlot)slot);
                if (item == null)
                {
                    client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "GMCommands.Item.Count.NoItemInSlot", slot), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }
                item.Object_Type = Convert.ToInt32(args[2]);
                client.Out.SendInventoryItemsUpdate(new DbInventoryItem[] { item });
                return;

            }
            catch
            {
                DisplaySyntax(client);
            }
        }

        private void HandleHand(CommandContext context)
        {
            GameClient client = context.Client;
            string[] args = context.RawArgs;

            try
            {

                int slot = (int)eInventorySlot.LastBackpack;
                if (args.Length >= 4)
                {
                    try
                    {
                        slot = Convert.ToInt32(args[3]);
                    }
                    catch
                    {
                        slot = (int)eInventorySlot.LastBackpack;
                    }
                }
                DbInventoryItem item = client.Player.Inventory.GetItem((eInventorySlot)slot);
                if (item == null)
                {
                    client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "GMCommands.Item.Count.NoItemInSlot", slot), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }
                item.Hand = Convert.ToInt32(args[2]);
                client.Out.SendInventoryItemsUpdate(new DbInventoryItem[] { item });
                return;

            }
            catch
            {
                DisplaySyntax(client);
            }
        }

        private void HandleDamagetype(CommandContext context)
        {
            GameClient client = context.Client;
            string[] args = context.RawArgs;

            try
            {

                int slot = (int)eInventorySlot.LastBackpack;
                if (args.Length >= 4)
                {
                    try
                    {
                        slot = Convert.ToInt32(args[3]);
                    }
                    catch
                    {
                        slot = (int)eInventorySlot.LastBackpack;
                    }
                }
                DbInventoryItem item = client.Player.Inventory.GetItem((eInventorySlot)slot);
                if (item == null)
                {
                    client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "GMCommands.Item.Count.NoItemInSlot", slot), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }
                item.Type_Damage = Convert.ToInt32(args[2]);
                client.Out.SendInventoryItemsUpdate(new DbInventoryItem[] { item });
                return;

            }
            catch
            {
                DisplaySyntax(client);
            }
        }

        private void HandleName(CommandContext context)
        {
            GameClient client = context.Client;
            string[] args = context.RawArgs;

            try
            {

                string name = args[2];
                int slot = (int)eInventorySlot.LastBackpack;

                if (int.TryParse(args[args.Length - 1], out slot))
                {
                    name = string.Join(" ", args, 2, args.Length - 3);
                }
                else
                {
                    name = string.Join(" ", args, 2, args.Length - 2);
                    slot = (int)eInventorySlot.LastBackpack;
                }

                DbInventoryItem item = client.Player.Inventory.GetItem((eInventorySlot)slot);
                if (item == null)
                {
                    client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "GMCommands.Item.Count.NoItemInSlot", slot), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }

                item.Name = name;
                client.Out.SendInventoryItemsUpdate(new DbInventoryItem[] { item });
                return;

            }
            catch
            {
                DisplaySyntax(client);
            }
        }

        private void HandleDescription(CommandContext context)
        {
            GameClient client = context.Client;
            string[] args = context.RawArgs;

            try
            {

                string desc = args[2];
                int slot = (int)eInventorySlot.LastBackpack;

                if (int.TryParse(args[args.Length - 1], out slot))
                {
                    desc = string.Join(" ", args, 2, args.Length - 3);
                }
                else
                {
                    desc = string.Join(" ", args, 2, args.Length - 2);
                    slot = (int)eInventorySlot.LastBackpack;
                }

                DbInventoryItem item = client.Player.Inventory.GetItem((eInventorySlot)slot);
                if (item == null)
                {
                    client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "GMCommands.Item.Count.NoItemInSlot", slot), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }

                item.Description = desc;
                client.Out.SendInventoryItemsUpdate(new DbInventoryItem[] { item });
                return;

            }
            catch
            {
                DisplaySyntax(client);
            }
        }

        private void HandleCraftername(CommandContext context)
        {
            GameClient client = context.Client;
            string[] args = context.RawArgs;

            try
            {

                int slot = (int)eInventorySlot.LastBackpack;
                if (args.Length >= 4)
                {
                    try
                    {
                        slot = Convert.ToInt32(args[3]);
                    }
                    catch
                    {
                        slot = (int)eInventorySlot.LastBackpack;
                    }
                }
                DbInventoryItem item = client.Player.Inventory.GetItem((eInventorySlot)slot);
                if (item == null)
                {
                    client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "GMCommands.Item.Count.NoItemInSlot", slot), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }
                item.IsCrafted = true;
                item.Creator = args[2];
                client.Out.SendInventoryItemsUpdate(new DbInventoryItem[] { item });
                return;

            }
            catch
            {
                DisplaySyntax(client);
            }
        }

        private void HandleEmblem(CommandContext context)
        {
            GameClient client = context.Client;
            string[] args = context.RawArgs;

            try
            {

                int slot = (int)eInventorySlot.LastBackpack;
                if (args.Length >= 4)
                {
                    try
                    {
                        slot = Convert.ToInt32(args[3]);
                    }
                    catch
                    {
                        slot = (int)eInventorySlot.LastBackpack;
                    }
                }
                DbInventoryItem item = client.Player.Inventory.GetItem((eInventorySlot)slot);
                if (item == null)
                {
                    client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "GMCommands.Item.Count.NoItemInSlot", slot), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }
                item.Emblem = Convert.ToInt32(args[2]);

                if (item.Template is DbItemUnique || (item.Template is DbItemTemplate && (item.Template as DbItemTemplate).AllowUpdate))
                {
                    item.Template.Emblem = item.Emblem;
                }

                client.Out.SendInventoryItemsUpdate(new DbInventoryItem[] { item });
                if (item.SlotPosition < (int)eInventorySlot.FirstBackpack)
                    client.Player.UpdateEquipmentAppearance();
                return;

            }
            catch
            {
                DisplaySyntax(client);
            }
        }

        private void HandleLevel(CommandContext context)
        {
            GameClient client = context.Client;
            string[] args = context.RawArgs;

            try
            {

                int slot = (int)eInventorySlot.LastBackpack;
                if (args.Length >= 4)
                {
                    try
                    {
                        slot = Convert.ToInt32(args[3]);
                    }
                    catch
                    {
                        slot = (int)eInventorySlot.LastBackpack;
                    }
                }
                DbInventoryItem item = client.Player.Inventory.GetItem((eInventorySlot)slot);
                if (item == null)
                {
                    client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "GMCommands.Item.Count.NoItemInSlot", slot), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }
                item.Level = Convert.ToUInt16(args[2]);
                client.Out.SendInventoryItemsUpdate(new DbInventoryItem[] { item });
                return;

            }
            catch
            {
                DisplaySyntax(client);
            }
        }

        private void HandlePrice(CommandContext context)
        {
            GameClient client = context.Client;
            string[] args = context.RawArgs;

            try
            {

                int slot = (int)eInventorySlot.LastBackpack;
                if (args.Length >= 7)
                {
                    try
                    {
                        slot = Convert.ToInt32(args[6]);
                    }
                    catch
                    {
                        slot = (int)eInventorySlot.LastBackpack;
                    }
                }
                DbInventoryItem item = client.Player.Inventory.GetItem((eInventorySlot)slot);
                if (item == null)
                {
                    client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "GMCommands.Item.Count.NoItemInSlot", slot), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }
                item.Price = Money.GetMoney(0, (int)(Convert.ToInt16(args[2]) % 1000), (int)(Convert.ToInt16(args[3]) % 1000), (int)(Convert.ToByte(args[4]) % 100), (int)(Convert.ToByte(args[5]) % 100));
                client.Out.SendInventoryItemsUpdate(new DbInventoryItem[] { item });
                return;

            }
            catch
            {
                DisplaySyntax(client);
            }
        }

        private void HandleCondition(CommandContext context)
        {
            GameClient client = context.Client;
            string[] args = context.RawArgs;

            try
            {

                int slot = (int)eInventorySlot.LastBackpack;
                if (args.Length >= 5)
                {
                    try
                    {
                        slot = Convert.ToInt32(args[4]);
                    }
                    catch
                    {
                        slot = (int)eInventorySlot.LastBackpack;
                    }
                }
                DbInventoryItem item = client.Player.Inventory.GetItem((eInventorySlot)slot);
                if (item == null)
                {
                    client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "GMCommands.Item.Count.NoItemInSlot", slot), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }

                UpdateAllowed(item, client);
                int con = Convert.ToInt32(args[2]);
                int maxcon = Convert.ToInt32(args[3]);
                item.Condition = con;
                item.MaxCondition = maxcon;
                if (item.Template is DbItemUnique || (item.Template is DbItemTemplate && (item.Template as DbItemTemplate).AllowUpdate))
                {
                    item.Template.Condition = item.Condition;
                }
                client.Out.SendInventoryItemsUpdate(new DbInventoryItem[] { item });
                return;

            }
            catch
            {
                DisplaySyntax(client);
            }
        }

        private void HandleDurability(CommandContext context)
        {
            GameClient client = context.Client;
            string[] args = context.RawArgs;

            try
            {

                int slot = (int)eInventorySlot.LastBackpack;
                if (args.Length >= 5)
                {
                    try
                    {
                        slot = Convert.ToInt32(args[4]);
                    }
                    catch
                    {
                        slot = (int)eInventorySlot.LastBackpack;
                    }
                }
                DbInventoryItem item = client.Player.Inventory.GetItem((eInventorySlot)slot);
                if (item == null)
                {
                    client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "GMCommands.Item.Count.NoItemInSlot", slot), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }

                UpdateAllowed(item, client);
                int Dur = Convert.ToInt32(args[2]);
                int MaxDur = Convert.ToInt32(args[3]);
                item.Durability = Dur;
                if (item.Template is DbItemUnique || (item.Template is DbItemTemplate && (item.Template as DbItemTemplate).AllowUpdate))
                {
                    item.Template.Durability = item.Durability;
                }
                item.MaxDurability = MaxDur;
                client.Out.SendInventoryItemsUpdate(new DbInventoryItem[] { item });
                return;

            }
            catch
            {
                DisplaySyntax(client);
            }
        }

        private void HandleQuality(CommandContext context)
        {
            GameClient client = context.Client;
            string[] args = context.RawArgs;

            try
            {

                int slot = (int)eInventorySlot.LastBackpack;
                if (args.Length >= 4)
                {
                    try
                    {
                        slot = Convert.ToInt32(args[3]);
                    }
                    catch
                    {
                        slot = (int)eInventorySlot.LastBackpack;
                    }
                }
                DbInventoryItem item = client.Player.Inventory.GetItem((eInventorySlot)slot);
                if (item == null)
                {
                    client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "GMCommands.Item.Count.NoItemInSlot", slot), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }
                int Qua = Convert.ToInt32(args[2]);
                item.Quality = Qua;
                client.Out.SendInventoryItemsUpdate(new DbInventoryItem[] { item });
                return;

            }
            catch
            {
                DisplaySyntax(client);
            }
        }

        private void HandleBonus(CommandContext context)
        {
            GameClient client = context.Client;
            string[] args = context.RawArgs;

            try
            {

                int slot = (int)eInventorySlot.LastBackpack;
                if (args.Length >= 4)
                {
                    try
                    {
                        slot = Convert.ToInt32(args[3]);
                    }
                    catch
                    {
                        slot = (int)eInventorySlot.LastBackpack;
                    }
                }
                DbInventoryItem item = client.Player.Inventory.GetItem((eInventorySlot)slot);
                if (item == null)
                {
                    client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "GMCommands.Item.Count.NoItemInSlot", slot), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }
                int Bonus = Convert.ToInt32(args[2]);
                item.Bonus = Bonus;
                client.Out.SendInventoryItemsUpdate(new DbInventoryItem[] { item });
                return;

            }
            catch
            {
                DisplaySyntax(client);
            }
        }

        private void HandleMbonus(CommandContext context)
        {
            GameClient client = context.Client;
            string[] args = context.RawArgs;

            try
            {

                int slot = (int)eInventorySlot.LastBackpack;
                int num = 0;
                int bonusType = 0;
                int bonusValue = 0;
                if (args.Length >= 6)
                {
                    try
                    {
                        slot = Convert.ToInt32(args[5]);
                    }
                    catch
                    {
                        slot = (int)eInventorySlot.LastBackpack;
                    }
                }
                DbInventoryItem item = client.Player.Inventory.GetItem((eInventorySlot)slot);
                if (item == null)
                {
                    client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "GMCommands.Item.Count.NoItemInSlot", slot), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }
                try
                {
                    num = Convert.ToInt32(args[2]);
                }
                catch
                {
                    client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "GMCommands.Item.mBonus.NonSetBonusNumber"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }
                try
                {
                    bonusType = Convert.ToInt32(args[3]);
                    if (bonusType < 0 || bonusType >= (int)eProperty.MaxProperty)
                    {
                        client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "GMCommands.Item.mBonus.TypeShouldBeInRange", (int)(eProperty.MaxProperty - 1)), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        return;
                    }
                }
                catch
                {
                    client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "GMCommands.Item.mBonus.NonSetBonusType"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }
                try
                {
                    bonusValue = Convert.ToInt32(args[4]);
                    switch (num)
                    {
                        case 0:
                        {
                            item.ExtraBonus = bonusValue;
                            item.ExtraBonusType = bonusType;
                            break;
                        }
                        case 1:
                        {
                            item.Bonus1 = bonusValue;
                            item.Bonus1Type = bonusType;
                            break;
                        }
                        case 2:
                        {
                            item.Bonus2 = bonusValue;
                            item.Bonus2Type = bonusType;
                            break;
                        }
                        case 3:
                        {
                            item.Bonus3 = bonusValue;
                            item.Bonus3Type = bonusType;
                            break;
                        }
                        case 4:
                        {
                            item.Bonus4 = bonusValue;
                            item.Bonus4Type = bonusType;
                            break;
                        }
                        case 5:
                        {
                            item.Bonus5 = bonusValue;
                            item.Bonus5Type = bonusType;
                            break;
                        }
                        case 6:
                        {
                            item.Bonus6 = bonusValue;
                            item.Bonus6Type = bonusType;
                            break;
                        }
                        case 7:
                        {
                            item.Bonus7 = bonusValue;
                            item.Bonus7Type = bonusType;
                            break;
                        }
                        case 8:
                        {
                            item.Bonus8 = bonusValue;
                            item.Bonus8Type = bonusType;
                            break;
                        }
                        case 9:
                        {
                            item.Bonus9 = bonusValue;
                            item.Bonus9Type = bonusType;
                            break;
                        }
                        case 10:
                        {
                            item.Bonus10 = bonusValue;
                            item.Bonus10Type = bonusType;
                            break;
                        }
                        default:
                        client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "GMCommands.Item.mBonus.UnknownBonusNumber", num), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        break;
                    }
                    if (item.SlotPosition < (int)eInventorySlot.FirstBackpack)
                    {
                        client.Out.SendCharStatsUpdate();
                        client.Out.SendCharResistsUpdate();
                    }
                }
                catch
                {
                    client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "GMCommands.Item.mBonus.NotSetBonusValue"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }
                return;

            }
            catch
            {
                DisplaySyntax(client);
            }
        }

        private void HandleWeight(CommandContext context)
        {
            GameClient client = context.Client;
            string[] args = context.RawArgs;

            try
            {

                int slot = (int)eInventorySlot.LastBackpack;
                if (args.Length >= 4)
                {
                    try
                    {
                        slot = Convert.ToInt32(args[3]);
                    }
                    catch
                    {
                        slot = (int)eInventorySlot.LastBackpack;
                    }
                }
                DbInventoryItem item = client.Player.Inventory.GetItem((eInventorySlot)slot);
                if (item == null)
                {
                    client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "GMCommands.Item.Count.NoItemInSlot", slot), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }
                item.Weight = Convert.ToInt32(args[2]);
                client.Out.SendInventoryItemsUpdate(new DbInventoryItem[] { item });
                return;

            }
            catch
            {
                DisplaySyntax(client);
            }
        }

        private void HandleAf(CommandContext context)
        {
            GameClient client = context.Client;
            string[] args = context.RawArgs;

            try
            {

                int slot = (int)eInventorySlot.LastBackpack;
                if (args.Length >= 4)
                {
                    try
                    {
                        slot = Convert.ToInt32(args[3]);
                    }
                    catch
                    {
                        slot = (int)eInventorySlot.LastBackpack;
                    }
                }
                DbInventoryItem item = client.Player.Inventory.GetItem((eInventorySlot)slot);
                if (item == null)
                {
                    client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "GMCommands.Item.Count.NoItemInSlot", slot), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }
                item.DPS_AF = Convert.ToByte(args[2]);
                client.Out.SendInventoryItemsUpdate(new DbInventoryItem[] { item });
                return;

            }
            catch
            {
                DisplaySyntax(client);
            }
        }

        private void HandleAbs(CommandContext context)
        {
            GameClient client = context.Client;
            string[] args = context.RawArgs;

            try
            {

                int slot = (int)eInventorySlot.LastBackpack;
                if (args.Length >= 4)
                {
                    try
                    {
                        slot = Convert.ToInt32(args[3]);
                    }
                    catch
                    {
                        slot = (int)eInventorySlot.LastBackpack;
                    }
                }
                DbInventoryItem item = client.Player.Inventory.GetItem((eInventorySlot)slot);
                if (item == null)
                {
                    client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "GMCommands.Item.Count.NoItemInSlot", slot), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }
                item.SPD_ABS = Convert.ToByte(args[2]);
                client.Out.SendInventoryItemsUpdate(new DbInventoryItem[] { item });
                return;

            }
            catch
            {
                DisplaySyntax(client);
            }
        }

        private void HandleIsdropable(CommandContext context)
        {
            GameClient client = context.Client;
            string[] args = context.RawArgs;

            try
            {

                int slot = (int)eInventorySlot.LastBackpack;
                if (args.Length >= 4)
                {
                    try
                    {
                        slot = Convert.ToInt32(args[3]);
                    }
                    catch
                    {
                        slot = (int)eInventorySlot.LastBackpack;
                    }
                }
                DbInventoryItem item = client.Player.Inventory.GetItem((eInventorySlot)slot);
                if (item == null)
                {
                    client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "GMCommands.Item.Count.NoItemInSlot", slot), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }
                item.IsDropable = Convert.ToBoolean(args[2]);
                return;

            }
            catch
            {
                DisplaySyntax(client);
            }
        }

        private void HandleIspickable(CommandContext context)
        {
            GameClient client = context.Client;
            string[] args = context.RawArgs;

            try
            {

                int slot = (int)eInventorySlot.LastBackpack;
                if (args.Length >= 4)
                {
                    try
                    {
                        slot = Convert.ToInt32(args[3]);
                    }
                    catch
                    {
                        slot = (int)eInventorySlot.LastBackpack;
                    }
                }
                DbInventoryItem item = client.Player.Inventory.GetItem((eInventorySlot)slot);
                if (item == null)
                {
                    client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "GMCommands.Item.Count.NoItemInSlot", slot), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }
                item.IsPickable = Convert.ToBoolean(args[2]);
                return;

            }
            catch
            {
                DisplaySyntax(client);
            }
        }

        private void HandleIsnotlosingdur(CommandContext context)
        {
            GameClient client = context.Client;
            string[] args = context.RawArgs;

            try
            {

                int slot = (int)eInventorySlot.LastBackpack;
                if (args.Length >= 4)
                {
                    try
                    {
                        slot = Convert.ToInt32(args[3]);
                    }
                    catch
                    {
                        slot = (int)eInventorySlot.LastBackpack;
                    }
                }
                DbInventoryItem item = client.Player.Inventory.GetItem((eInventorySlot)slot);
                if (item == null)
                {
                    client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "GMCommands.Item.Count.NoItemInSlot", slot), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }
                item.IsNotLosingDur = Convert.ToBoolean(args[2]);
                return;

            }
            catch
            {
                DisplaySyntax(client);
            }
        }

        private void HandleIsindestructible(CommandContext context)
        {
            GameClient client = context.Client;
            string[] args = context.RawArgs;

            try
            {

                int slot = (int)eInventorySlot.LastBackpack;
                if (args.Length >= 4)
                {
                    try
                    {
                        slot = Convert.ToInt32(args[3]);
                    }
                    catch
                    {
                        slot = (int)eInventorySlot.LastBackpack;
                    }
                }
                DbInventoryItem item = client.Player.Inventory.GetItem((eInventorySlot)slot);
                if (item == null)
                {
                    client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "GMCommands.Item.Count.NoItemInSlot", slot), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }
                item.IsIndestructible = Convert.ToBoolean(args[2]);
                return;

            }
            catch
            {
                DisplaySyntax(client);
            }
        }

        private void HandleIstradable(CommandContext context)
        {
            GameClient client = context.Client;
            string[] args = context.RawArgs;

            try
            {

                int slot = (int)eInventorySlot.LastBackpack;
                if (args.Length >= 4)
                {
                    try
                    {
                        slot = Convert.ToInt32(args[3]);
                    }
                    catch
                    {
                        slot = (int)eInventorySlot.LastBackpack;
                    }
                }
                DbInventoryItem item = client.Player.Inventory.GetItem((eInventorySlot)slot);
                if (item == null)
                {
                    client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "GMCommands.Item.Count.NoItemInSlot", slot), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }
                item.IsTradable = Convert.ToBoolean(args[2]);
                return;

            }
            catch
            {
                DisplaySyntax(client);
            }
        }

        private void HandleCandropasloot(CommandContext context)
        {
            GameClient client = context.Client;
            string[] args = context.RawArgs;

            try
            {

                int slot = (int)eInventorySlot.LastBackpack;
                if (args.Length >= 4)
                {
                    try
                    {
                        slot = Convert.ToInt32(args[3]);
                    }
                    catch
                    {
                        slot = (int)eInventorySlot.LastBackpack;
                    }
                }
                DbInventoryItem item = client.Player.Inventory.GetItem((eInventorySlot)slot);
                if (item == null)
                {
                    client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "GMCommands.Item.Count.NoItemInSlot", slot), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }
                item.CanDropAsLoot = Convert.ToBoolean(args[2]);
                return;

            }
            catch
            {
                DisplaySyntax(client);
            }
        }

        private void HandleSpell(CommandContext context)
        {
            GameClient client = context.Client;
            string[] args = context.RawArgs;

            try
            {

                int slot = (int)eInventorySlot.LastBackpack;
                if (args.Length >= 6)
                {
                    try
                    {
                        slot = Convert.ToInt32(args[5]);
                    }
                    catch
                    {
                        slot = (int)eInventorySlot.LastBackpack;
                    }
                }
                DbInventoryItem item = client.Player.Inventory.GetItem((eInventorySlot)slot);
                if (item == null)
                {
                    client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "GMCommands.Item.Count.NoItemInSlot", slot), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }
                int Charges = Convert.ToInt32(args[2]);
                int MaxCharges = Convert.ToInt32(args[3]);
                int SpellID = Convert.ToInt32(args[4]);
                item.Charges = Charges;
                item.MaxCharges = MaxCharges;
                if (item.Template is DbItemUnique || (item.Template is DbItemTemplate && (item.Template as DbItemTemplate).AllowUpdate))
                {
                    item.Template.Charges = item.Charges;
                    item.Template.MaxCharges = item.MaxCharges;
                }
                item.SpellID = SpellID;
                client.Out.SendInventoryItemsUpdate(new DbInventoryItem[] { item });
                return;

            }
            catch
            {
                DisplaySyntax(client);
            }
        }

        private void HandleSpell1(CommandContext context)
        {
            GameClient client = context.Client;
            string[] args = context.RawArgs;

            try
            {

                int slot = (int)eInventorySlot.LastBackpack;
                if (args.Length >= 6)
                {
                    try
                    {
                        slot = Convert.ToInt32(args[5]);
                    }
                    catch
                    {
                        slot = (int)eInventorySlot.LastBackpack;
                    }
                }
                DbInventoryItem item = client.Player.Inventory.GetItem((eInventorySlot)slot);
                if (item == null)
                {
                    client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "GMCommands.Item.Count.NoItemInSlot", slot), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }
                int Charges = Convert.ToInt32(args[2]);
                int MaxCharges = Convert.ToInt32(args[3]);
                int SpellID1 = Convert.ToInt32(args[4]);
                item.Charges1 = Charges;
                item.MaxCharges1 = MaxCharges;
                if (item.Template is DbItemUnique || (item.Template is DbItemTemplate && (item.Template as DbItemTemplate).AllowUpdate))
                {
                    item.Template.Charges1 = item.Charges1;
                    item.Template.MaxCharges1 = item.MaxCharges1;
                }
                item.SpellID1 = SpellID1;
                client.Out.SendInventoryItemsUpdate(new DbInventoryItem[] { item });
                return;

            }
            catch
            {
                DisplaySyntax(client);
            }
        }

        private void HandleProc(CommandContext context)
        {
            GameClient client = context.Client;
            string[] args = context.RawArgs;

            try
            {

                int slot = (int)eInventorySlot.LastBackpack;
                if (args.Length >= 4)
                {
                    try
                    {
                        slot = Convert.ToInt32(args[3]);
                    }
                    catch
                    {
                        slot = (int)eInventorySlot.LastBackpack;
                    }
                }
                DbInventoryItem item = client.Player.Inventory.GetItem((eInventorySlot)slot);
                if (item == null)
                {
                    client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "GMCommands.Item.Count.NoItemInSlot", slot), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }
                item.ProcSpellID = Convert.ToInt32(args[2]);
                client.Out.SendInventoryItemsUpdate(new DbInventoryItem[] { item });
                return;

            }
            catch
            {
                DisplaySyntax(client);
            }
        }

        private void HandleProc1(CommandContext context)
        {
            GameClient client = context.Client;
            string[] args = context.RawArgs;

            try
            {

                int slot = (int)eInventorySlot.LastBackpack;
                if (args.Length >= 4)
                {
                    try
                    {
                        slot = Convert.ToInt32(args[3]);
                    }
                    catch
                    {
                        slot = (int)eInventorySlot.LastBackpack;
                    }
                }
                DbInventoryItem item = client.Player.Inventory.GetItem((eInventorySlot)slot);
                if (item == null)
                {
                    client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "GMCommands.Item.Count.NoItemInSlot", slot), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }
                item.ProcSpellID1 = Convert.ToInt32(args[2]);
                client.Out.SendInventoryItemsUpdate(new DbInventoryItem[] { item });
                return;

            }
            catch
            {
                DisplaySyntax(client);
            }
        }

        private void HandleProcchance(CommandContext context)
        {
            GameClient client = context.Client;
            string[] args = context.RawArgs;

            try
            {

                int slot = (int)eInventorySlot.LastBackpack;
                if (args.Length >= 4)
                {
                    try
                    {
                        slot = Convert.ToInt32(args[3]);
                    }
                    catch
                    {
                        slot = (int)eInventorySlot.LastBackpack;
                    }
                }
                DbInventoryItem item = client.Player.Inventory.GetItem((eInventorySlot)slot);
                if (item == null)
                {
                    client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "GMCommands.Item.Count.NoItemInSlot", slot), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }
                item.ProcChance = Convert.ToByte(args[2]);
                client.Out.SendInventoryItemsUpdate(new DbInventoryItem[] { item });
                return;

            }
            catch
            {
                DisplaySyntax(client);
            }
        }

        private void HandlePoison(CommandContext context)
        {
            GameClient client = context.Client;
            string[] args = context.RawArgs;

            try
            {

                int slot = (int)eInventorySlot.LastBackpack;
                if (args.Length >= 6)
                {
                    try
                    {
                        slot = Convert.ToInt32(args[5]);
                    }
                    catch
                    {
                        slot = (int)eInventorySlot.LastBackpack;
                    }
                }
                DbInventoryItem item = client.Player.Inventory.GetItem((eInventorySlot)slot);
                if (item == null)
                {
                    client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "GMCommands.Item.Count.NoItemInSlot", slot), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }
                int Charges = Convert.ToInt32(args[2]);
                int MaxCharges = Convert.ToInt32(args[3]);
                int SpellID = Convert.ToInt32(args[4]);
                item.PoisonCharges = Charges;
                item.PoisonMaxCharges = MaxCharges;
                if (item.Template is DbItemUnique || (item.Template is DbItemTemplate && (item.Template as DbItemTemplate).AllowUpdate))
                {
                    item.Template.PoisonCharges = item.PoisonCharges;
                    item.Template.PoisonMaxCharges = item.PoisonMaxCharges;
                }
                item.PoisonSpellID = SpellID;
                client.Out.SendInventoryItemsUpdate(new DbInventoryItem[] { item });
                return;

            }
            catch
            {
                DisplaySyntax(client);
            }
        }

        private void HandleRealm(CommandContext context)
        {
            GameClient client = context.Client;
            string[] args = context.RawArgs;

            try
            {

                int slot = (int)eInventorySlot.LastBackpack;
                if (args.Length >= 4)
                {
                    try
                    {
                        slot = Convert.ToInt32(args[3]);
                    }
                    catch
                    {
                        slot = (int)eInventorySlot.LastBackpack;
                    }
                }
                DbInventoryItem item = client.Player.Inventory.GetItem((eInventorySlot)slot);
                if (item == null)
                {
                    client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "GMCommands.Item.Count.NoItemInSlot", slot), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }
                item.Realm = int.Parse(args[2]);
                return;

            }
            catch
            {
                DisplaySyntax(client);
            }
        }

        private void HandleLevelrequired(CommandContext context)
        {
            GameClient client = context.Client;
            string[] args = context.RawArgs;

            try
            {

                int slot = (int)eInventorySlot.LastBackpack;
                if (args.Length >= 4)
                {
                    try
                    {
                        slot = Convert.ToInt32(args[3]);
                    }
                    catch
                    {
                        slot = (int)eInventorySlot.LastBackpack;
                    }
                }
                DbInventoryItem item = client.Player.Inventory.GetItem((eInventorySlot)slot);
                if (item == null)
                {
                    client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "GMCommands.Item.Count.NoItemInSlot", slot), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }
                int setting = Convert.ToInt32(args[2]);
                item.LevelRequirement = setting;
                client.Out.SendInventoryItemsUpdate(new DbInventoryItem[] { item });
                return;

            }
            catch
            {
                DisplaySyntax(client);
            }
        }

        private void HandleBonuslevel(CommandContext context)
        {
            GameClient client = context.Client;
            string[] args = context.RawArgs;

            try
            {

                int slot = (int)eInventorySlot.LastBackpack;
                if (args.Length >= 4)
                {
                    try
                    {
                        slot = Convert.ToInt32(args[3]);
                    }
                    catch
                    {
                        slot = (int)eInventorySlot.LastBackpack;
                    }
                }
                DbInventoryItem item = client.Player.Inventory.GetItem((eInventorySlot)slot);
                if (item == null)
                {
                    client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "GMCommands.Item.Count.NoItemInSlot", slot), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }
                int setting = Convert.ToInt32(args[2]);
                item.BonusLevel = setting;
                client.Out.SendInventoryItemsUpdate(new DbInventoryItem[] { item });
                return;

            }
            catch
            {
                DisplaySyntax(client);
            }
        }

        private void HandleClasstype(CommandContext context)
        {
            GameClient client = context.Client;
            string[] args = context.RawArgs;

            try
            {

                string classType = args[2];
                int slot = (int)eInventorySlot.LastBackpack;

                if (int.TryParse(args[args.Length - 1], out slot) == false)
                {
                    slot = (int)eInventorySlot.LastBackpack;
                }

                DbInventoryItem item = client.Player.Inventory.GetItem((eInventorySlot)slot);
                if (item == null)
                {
                    client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "GMCommands.Item.Count.NoItemInSlot", slot), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }

                item.ClassType = classType;
                client.Out.SendInventoryItemsUpdate(new DbInventoryItem[] { item });
                return;

            }
            catch
            {
                DisplaySyntax(client);
            }
        }

        private void HandlePackageid(CommandContext context)
        {
            GameClient client = context.Client;
            string[] args = context.RawArgs;

            try
            {

                string packageID = args[2];
                int slot = (int)eInventorySlot.LastBackpack;

                if (int.TryParse(args[args.Length - 1], out slot) == false)
                {
                    slot = (int)eInventorySlot.LastBackpack;
                }

                DbInventoryItem item = client.Player.Inventory.GetItem((eInventorySlot)slot);
                if (item == null)
                {
                    client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "GMCommands.Item.Count.NoItemInSlot", slot), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }

                item.PackageID = packageID;
                client.Out.SendInventoryItemsUpdate(new DbInventoryItem[] { item });
                return;

            }
            catch
            {
                DisplaySyntax(client);
            }
        }

        private void HandleFlags(CommandContext context)
        {
            GameClient client = context.Client;
            string[] args = context.RawArgs;

            try
            {

                int flags = Convert.ToInt32(args[2]);
                int slot = (int)eInventorySlot.LastBackpack;

                if (args.Length == 4)
                {
                    slot = Convert.ToInt32(args[3]);
                }

                DbInventoryItem item = client.Player.Inventory.GetItem((eInventorySlot)slot);
                if (item == null)
                {
                    client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "GMCommands.Item.Count.NoItemInSlot", slot), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }

                item.Flags = flags;
                client.Out.SendInventoryItemsUpdate(new DbInventoryItem[] { item });
                return;

            }
            catch
            {
                DisplaySyntax(client);
            }
        }

        private void HandleSalvageid(CommandContext context)
        {
            GameClient client = context.Client;
            string[] args = context.RawArgs;

            try
            {

                int salvageID = Convert.ToInt32(args[2]);
                int slot = (int)eInventorySlot.LastBackpack;

                if (args.Length == 4)
                {
                    slot = Convert.ToInt32(args[3]);
                }

                DbInventoryItem item = client.Player.Inventory.GetItem((eInventorySlot)slot);
                if (item == null)
                {
                    client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "GMCommands.Item.Count.NoItemInSlot", slot), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }

                item.SalvageYieldID = salvageID;
                client.Out.SendInventoryItemsUpdate(new DbInventoryItem[] { item });
                return;

            }
            catch
            {
                DisplaySyntax(client);
            }
        }

        private void HandleSalvageinfo(CommandContext context)
        {
            GameClient client = context.Client;
            string[] args = context.RawArgs;

            try
            {

                int slot = (int)eInventorySlot.LastBackpack;

                if (args.Length == 3)
                {
                    slot = Convert.ToInt32(args[2]);
                }

                DbInventoryItem item = client.Player.Inventory.GetItem((eInventorySlot)slot);
                if (item == null)
                {
                    client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "GMCommands.Item.Count.NoItemInSlot", slot), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }

                List<string> list = new List<string>();

                DbSalvageYield salvageYield = null;
                bool calculated = true;
                var whereClause = WhereClause.Empty;

                int salvageLevel = CraftingMgr.GetItemCraftLevel(item) / 100;
                if (salvageLevel > 9) salvageLevel = 9; // max 9

                if (item.SalvageYieldID == 0)
                {
                    whereClause = DB.Column("ObjectType").IsEqualTo(item.Object_Type).And(DB.Column("SalvageLevel").IsEqualTo(salvageLevel));
                }
                else
                {
                    whereClause = DB.Column("ID").IsEqualTo(item.SalvageYieldID);
                    calculated = false;
                }

                if (ServerProperties.Properties.USE_SALVAGE_PER_REALM)
                {
                    whereClause = whereClause.And(DB.Column("Realm").IsEqualTo((int)eRealm.None).Or(DB.Column("Realm").IsEqualTo(item.Realm)));
                }

                salvageYield = DOLDB<DbSalvageYield>.SelectObject(whereClause);

                DbSalvageYield yield = null;

                if (salvageYield != null)
                {
                    yield = salvageYield.Clone() as DbSalvageYield;
                }

                if (yield == null || yield.PackageID == DbSalvageYield.LEGACY_SALVAGE_ID)
                {
                    if (calculated == false)
                    {
                        list.Add("SalvageYield ID " + item.SalvageYieldID + " specified but not found!");
                    }
                    else if (ServerProperties.Properties.USE_NEW_SALVAGE)
                    {
                        list.Add("Calculated Values (USE_NEW_SALVAGE = True)");
                    }
                    else
                    {
                        list.Add("Calculated Values (USE_NEW_SALVAGE = False)");
                    }
                }
                else
                {
                    list.Add("Using SalvageYield ID: " + yield.ID);
                }

                list.Add(" ");

                DbItemTemplate material = GameServer.Database.FindObjectByKey<DbItemTemplate>(yield.MaterialId_nb);
                string materialName = yield.MaterialId_nb;

                if (material != null)
                {
                    materialName = material.Name + " (" + materialName + ")";
                }
                else
                {
                    materialName = "Not Found! (" + materialName + ")";
                }

                if (calculated == false)
                {
                    if (yield != null)
                    {
                        list.Add("SalvageYield ID: " + yield.ID);
                        list.Add("       Material: " + materialName);
                        list.Add("          Count: " + yield.Count);
                        list.Add("          Realm: " + (yield.Realm == 0 ? "Any" : GlobalConstants.RealmToName((eRealm)yield.Realm)));
                        list.Add("      PackageID: " + yield.PackageID);
                    }
                }
                else
                {
                    list.Add("SalvageYield ID: " + yield.ID);
                    list.Add("     ObjectType: " + yield.ObjectType);
                    list.Add("   SalvageLevel: " + yield.SalvageLevel);
                    list.Add("       Material: " + materialName);
                    list.Add("          Count: " + Salvage.GetMaterialYield(client.Player, item, yield, material));
                    list.Add("          Realm: " + (yield.Realm == 0 ? "Any" : GlobalConstants.RealmToName((eRealm)yield.Realm)));
                    list.Add("      PackageID: " + yield.PackageID);
                }

                client.Out.SendCustomTextWindow("Salvage info for " + item.Name, list);
                return;

            }
            catch
            {
                DisplaySyntax(client);
            }
        }

        private void HandleUpdatetemplate(CommandContext context)
        {
            GameClient client = context.Client;
            string[] args = context.RawArgs;

            try
            {

                int slot = (int)eInventorySlot.LastBackpack;
                if (args.Length == 3)
                {
                    slot = Convert.ToInt32(args[2]);
                }

                DbInventoryItem item = client.Player.Inventory.GetItem((eInventorySlot)slot);
                if (item == null)
                {
                    client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "GMCommands.Item.Count.NoItemInSlot", slot), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }

                UpdateAllowed(item, client);
                return;

            }
            catch
            {
                DisplaySyntax(client);
            }
        }

        private void HandleSaveunique(CommandContext context)
        {
            GameClient client = context.Client;
            string[] args = context.RawArgs;

            try
            {
                {
                    int slot = (int)eInventorySlot.LastBackpack;
                    string idnb = string.Empty;
                    if (args.Length >= 4)
                    {
                        try
                        {
                            slot = Convert.ToInt32(args[3]);
                        }
                        catch
                        {
                            slot = (int)eInventorySlot.LastBackpack;
                        }
                        if (slot > (int)eInventorySlot.LastBackpack)
                        {
                            slot = (int)eInventorySlot.LastBackpack;
                        }
                        if (slot < 0)
                        {
                            slot = 0;
                        }

                        idnb = args[2];
                    }
                    else if (args.Length >= 3)
                    {
                        idnb = args[2];
                    }
                    else if (args.Length < 2)
                    {
                        DisplaySyntax(client);
                        return;
                    }

                    DbInventoryItem item = client.Player.Inventory.GetItem((eInventorySlot)slot);
                    if (item == null)
                    {
                        client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "GMCommands.Item.Count.NoItemInSlot", slot), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        return;
                    }

                    if (item.Template is DbItemUnique)
                    {
                        DbItemUnique itemUnique = item.Template as DbItemUnique;
                        Log.Debug("update ItemUnique " + item.Template.Id_nb);
                        GameServer.Database.SaveObject(itemUnique);
                        client.Out.SendMessage(string.Format("ItemUnique {0} updated!", itemUnique.Id_nb), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    }
                    else
                    {
                        DisplayMessage(client, "This is not an ItemUnique.  To create a new ItemUnique use addunique");
                        return;
                    }
                }
                return;
            }
            catch
            {
                DisplaySyntax(client);
            }
        }

        private void HandleAddunique(CommandContext context)
        {
            GameClient client = context.Client;
            string[] args = context.RawArgs;

            try
            {
                {
                    int slot = (int)eInventorySlot.LastBackpack;
                    string idnb = string.Empty;
                    if (args.Length >= 4)
                    {
                        try
                        {
                            slot = Convert.ToInt32(args[3]);
                        }
                        catch
                        {
                            slot = (int)eInventorySlot.LastBackpack;
                        }
                        if (slot > (int)eInventorySlot.LastBackpack)
                        {
                            slot = (int)eInventorySlot.LastBackpack;
                        }
                        if (slot < 0)
                        {
                            slot = 0;
                        }

                        idnb = args[2];
                    }
                    else if (args.Length >= 3)
                    {
                        idnb = args[2];
                    }
                    else if (args.Length < 2)
                    {
                        DisplaySyntax(client);
                        return;
                    }

                    DbInventoryItem item = client.Player.Inventory.GetItem((eInventorySlot)slot);
                    if (item == null)
                    {
                        client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "GMCommands.Item.Count.NoItemInSlot", slot), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        return;
                    }

                    // if a blank item was created then AllowAdd will be false here
                    if (idnb == string.Empty && (item.AllowAdd == false || item.Id_nb == DbInventoryItem.BLANK_ITEM || args[1].ToLower() == "addunique"))
                    {
                        DisplayMessage(client, "You need to provide a new id_nb for this item.");
                        return;
                    }
                    else if (idnb == string.Empty)
                    {
                        if (args[1].ToLower() == "save" && item.Template is DbItemUnique)
                        {
                            DisplayMessage(client, "You need to provide a new id_nb to save this ItemUnique as an DbItemTemplate.  Use saveunique to save this ItemUnique.");
                            return;
                        }

                        idnb = item.Id_nb;
                    }

                    DbItemTemplate temp = null;
                    if (args[1].ToLower() == "save")
                    {
                        // if the item is allready in the database
                        temp = GameServer.Database.FindObjectByKey<DbItemTemplate>(idnb);
                    }

                    // save the new item
                    if (temp == null)
                    {
                        if (args[1].ToLower() == "save")
                        {
                            try
                            {
                                client.Player.Inventory.RemoveItem(item);
                                DbItemTemplate itemTemplate = new DbItemTemplate(item.Template)
                                {
                                    Id_nb = idnb
                                };
                                GameServer.Database.AddObject(itemTemplate);
                                Log.Debug("Added New Item Template: " + itemTemplate.Id_nb);
                                DisplayMessage(client, "Added New Item Template: " + itemTemplate.Id_nb);
                                GameInventoryItem newItem = GameInventoryItem.Create(itemTemplate);
                                if (client.Player.Inventory.AddItem((eInventorySlot)slot, newItem))
                                    InventoryLogging.LogInventoryAction(client.Player, client.Player, eInventoryActionType.Other, newItem.Template, newItem.Count);
                            }
                            catch (Exception ex)
                            {
                                DisplayMessage(client, "Error adding template: " + ex.Message);
                                return;
                            }
                        }
                        else //addunique
                        {
                            try
                            {
                                client.Player.Inventory.RemoveItem(item);
                                DbItemUnique unique = new DbItemUnique(item.Template)
                                {
                                    Id_nb = idnb
                                };
                                Log.Debug("Added New ItemUnique: " + unique.Id_nb + " (" + unique.ObjectId + ")");
                                DisplayMessage(client, "Added New ItemUnique: " + unique.Id_nb + " (" + unique.ObjectId + ")");
                                GameInventoryItem newItem = GameInventoryItem.Create(unique);
                                if (client.Player.Inventory.AddItem((eInventorySlot)slot, newItem))
                                    InventoryLogging.LogInventoryAction(client.Player, client.Player, eInventoryActionType.Other, newItem.Template, newItem.Count);
                            }
                            catch (Exception ex)
                            {
                                DisplayMessage(client, "Error adding unique: " + ex.Message);
                                return;
                            }
                        }
                    }
                    else // update the item
                    {
                        item.Template.Dirty = true;
                        GameServer.Database.SaveObject(item.Template);
                        GameServer.Database.UpdateInCache<DbItemTemplate>(item.Template.Id_nb);
                        DisplayMessage(client, "Updated Inventory Item: " + item.Id_nb);

                        if (item.Template is DbItemTemplate && (item.Template as DbItemTemplate).AllowUpdate)
                        {
                            Log.Debug("Updated DbItemTemplate: " + item.Template.Id_nb);
                            DisplayMessage(client, "++ Source DbItemTemplate Updated!");
                        }
                    }

                }
                return;
            }
            catch
            {
                DisplaySyntax(client);
            }
        }

        private void HandleFindid(CommandContext context)
        {
            GameClient client = context.Client;
            string[] args = context.RawArgs;

            try
            {

                string name = string.Join(" ", args, 2, args.Length - 2);
                if (name != string.Empty)
                {
                    var items = DOLDB<DbItemTemplate>.SelectObjects(DB.Column("id_nb").IsLike($"%{name}%"));
                    DisplayMessage(client, LanguageMgr.GetTranslation(client.Account.Language, "GMCommands.Item.FindID.MatchingIDsForX", name, items.Count), new object[] { });
                    foreach (DbItemTemplate item in items)
                    {
                        DisplayMessage(client, item.Id_nb + " (" + item.Name + ")", new object[] { });
                    }
                }
                return;

            }
            catch
            {
                DisplaySyntax(client);
            }
        }

        private void HandleFindname(CommandContext context)
        {
            GameClient client = context.Client;
            string[] args = context.RawArgs;

            try
            {

                string name = string.Join(" ", args, 2, args.Length - 2);
                if (name != string.Empty)
                {
                    var items = DOLDB<DbItemTemplate>.SelectObjects(DB.Column("name").IsLike($"%{name}%"));

                    if (client.Player is BTPlayer btPlayer)
                    {
                        ShowFindNameMenu(btPlayer, items, name, 0);
                    }
                    else
                    {
                        DisplayMessage(client, LanguageMgr.GetTranslation(client.Account.Language, "GMCommands.Item.FindName.MatchingNamesForX", name, items.Count), new object[] { });
                        foreach (DbItemTemplate item in items)
                        {
                            DisplayMessage(client, item.Name + "  (" + item.Id_nb + ")", new object[] { });
                        }
                    }
                }
                return;

            }
            catch
            {
                DisplaySyntax(client);
            }
        }

        private void HandleLoad(CommandContext context)
        {
            GameClient client = context.Client;
            string[] args = context.RawArgs;

            try
            {

                if (GameServer.Database.UpdateInCache<DbItemTemplate>(args[2]))
                {
                    Log.DebugFormat("Item {0} updated or added to DbItemTemplate cache.", args[2]);
                    DisplayMessage(client, "Item {0} updated or added to DbItemTemplate cache.", args[2]);
                }
                else
                {
                    Log.DebugFormat("Item {0} not found.", args[2]);
                    DisplayMessage(client, "Item {0} not found.", args[2]);
                }
                return;

            }
            catch
            {
                DisplaySyntax(client);
            }
        }

        private void HandleReloadall(CommandContext context)
        {
            GameClient client = context.Client;
            string[] args = context.RawArgs;

            try
            {

                var allItems = DOLDB<DbItemTemplate>.SelectAllObjects();

                if (allItems != null)
                {
                    int count = 0;

                    foreach (DbItemTemplate item in allItems)
                    {
                        if (GameServer.Database.UpdateInCache<DbItemTemplate>(item.Id_nb))
                        {
                            count++;
                        }
                    }
                    Log.DebugFormat("{0} items updated or added to the DbItemTemplate cache.", count);
                    DisplayMessage(client, "{0} items updated or added to the DbItemTemplate cache.", count);
                }
                return;

            }
            catch
            {
                DisplaySyntax(client);
            }
        }

        private void HandleLoadpackage(CommandContext context)
        {
            GameClient client = context.Client;
            string[] args = context.RawArgs;

            try
            {

                if (args[2] != string.Empty)
                {
                    if (args[2] == "**all**") args[2] = String.Empty;

                    var packageItems = DOLDB<DbItemTemplate>.SelectObjects(DB.Column("PackageID").IsEqualTo(args[2]));

                    if (packageItems != null)
                    {
                        int count = 0;

                        foreach (DbItemTemplate item in packageItems)
                        {
                            if (GameServer.Database.UpdateInCache<DbItemTemplate>(item.Id_nb))
                            {
                                count++;
                            }
                        }

                        Log.DebugFormat("{0} items updated or added to the DbItemTemplate cache.", count);
                        DisplayMessage(client, "{0} items updated or added to the DbItemTemplate cache.", count);
                    }
                    else
                    {
                        DisplayMessage(client, "No items found for package {0}.", args[2]);
                    }
                }
                return;

            }
            catch
            {
                DisplaySyntax(client);
            }
        }

        private void HandleLoadspells(CommandContext context)
        {
            GameClient client = context.Client;
            string[] args = context.RawArgs;

            try
            {

                int slot = (int)eInventorySlot.LastBackpack;
                if (args.Length >= 4)
                {
                    try
                    {
                        slot = Convert.ToInt32(args[3]);
                    }
                    catch
                    {
                        slot = (int)eInventorySlot.LastBackpack;
                    }
                }
                DbInventoryItem item = client.Player.Inventory.GetItem((eInventorySlot)slot);
                if (item == null)
                {
                    client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "GMCommands.Item.Count.NoItemInSlot", slot), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }

                LoadSpell(client, item.SpellID);
                LoadSpell(client, item.SpellID1);
                LoadSpell(client, item.ProcSpellID);
                LoadSpell(client, item.ProcSpellID1);
                return;

            }
            catch
            {
                DisplaySyntax(client);
            }
        }


        private void ShowFindNameMenu(BTPlayer player, IList<DbItemTemplate> items, string searchTerm, int page)
        {
            if (player == null || items == null)
            {
                return;
            }

            int totalPages = Math.Max(1, (items.Count + FindNameItemsPerPage - 1) / FindNameItemsPerPage);
            if (page < 0)
            {
                page = 0;
            }
            else if (page >= totalPages)
            {
                page = totalPages - 1;
            }

            int startIndex = page * FindNameItemsPerPage;
            int itemCount = Math.Min(FindNameItemsPerPage, items.Count - startIndex);

            Dictionary<string, BTDialogMenu> actions = new();
            List<string> lines = new()
            {
                $"Item search for '{searchTerm}'",
                $"{items.Count} matches | Page {page + 1}/{totalPages}",
                " "
            };

            for (int index = 0; index < itemCount; index++)
            {
                DbItemTemplate item = items[startIndex + index];
                string clickLabel = $"give {index + 1}";
                DbItemTemplate selectedItem = item;
                actions[clickLabel] = new BTDialogMenu
                {
                    Action = (BTPlayer currentPlayer, BTDialogMenu previousMenu) => GiveItemTemplate(currentPlayer, selectedItem)
                };

                lines.Add($"{item.Name} | {item.Id_nb} | Lv {item.Level} | [{clickLabel}]");
            }

            if (totalPages > 1)
            {
                List<string> navigation = new();

                if (page > 0)
                {
                    const string previousLabel = "prev";
                    actions[previousLabel] = new BTDialogMenu
                    {
                        Action = (BTPlayer currentPlayer, BTDialogMenu previousMenu) => ShowFindNameMenu(currentPlayer, items, searchTerm, page - 1)
                    };
                    navigation.Add($"[{previousLabel}]");
                }

                if (page < totalPages - 1)
                {
                    const string nextLabel = "next";
                    actions[nextLabel] = new BTDialogMenu
                    {
                        Action = (BTPlayer currentPlayer, BTDialogMenu previousMenu) => ShowFindNameMenu(currentPlayer, items, searchTerm, page + 1)
                    };
                    navigation.Add($"[{nextLabel}]");
                }

                if (navigation.Count > 0)
                {
                    lines.Add(string.Join(" ", navigation));
                }
            }

            player.TargetObject = player;
            //   Console.WriteLine($"{lines.Count} line s");
            player.Out.SendMessage(string.Join("\n", lines), eChatType.CT_System, eChatLoc.CL_PopupWindow);
            player.TempProperties.SetProperty("currentmenu", actions);
        }

        private void GiveItemTemplate(BTPlayer player, DbItemTemplate template)
        {
            if (player == null || template == null)
            {
                return;
            }

            DbInventoryItem item = GameInventoryItem.Create(template);
            if (player.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, item))
            {
                player.Out.SendMessage($"Gave {item.Name} ({item.Id_nb}) level {item.Level}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                InventoryLogging.LogInventoryAction(player, player, eInventoryActionType.Other, item.Template, item.Count);
                return;
            }

            player.Out.SendMessage("Could not add that item to your inventory.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }

        private void UpdateAllowed(DbInventoryItem item, GameClient client)
        {
            if (item.Template is DbItemUnique)
            {
                DisplayMessage(client, "This command is only applicable for items based on an DbItemTemplate");
                return;
            }
            else
            {
                (item.Template as DbItemTemplate).AllowUpdate = true;
                client.Out.SendMessage("** When this item is saved all changes will also be made to the source DbItemTemplate: " + item.Template.Id_nb, eChatType.CT_Staff, eChatLoc.CL_SystemWindow);
                DisplayMessage(client, "** When this item is saved all changes will also be made to the source DbItemTemplate: " + item.Template.Id_nb);
            }
        }

        private void LoadSpell(GameClient client, int spellID)
        {
            if (spellID != 0)
            {
                if (SkillBase.UpdateSpell(spellID))
                {
                    Log.DebugFormat("Spell ID {0} added / updated in the global spell list", spellID);
                    DisplayMessage(client, "Spell ID {0} added / updated in the global spell list", spellID);
                }
            }
        }
    }
}