using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using DOL.GS;
using DOL.GS.Commands;

namespace Blackthorn.UnitTests;

public sealed class LauncherCommandAliasTests
{
    [Fact]
    [Trait("Category", "Unit")]
    public void LauncherCommands_DeclareDirectBtPrefixedAliases()
    {
        AssertCommand<BugWindowCommandHandler>("&bugs", ePrivLevel.Player, "&btbugs");
        AssertCommand<charWindowCommandHandler>("&cheagar", ePrivLevel.Player, "&btcheagar", "&btchar");
        AssertCommand<CommandCenterWindowCommandHandler>("&cmd", ePrivLevel.Player, "&btcmd");
        AssertCommand<CraftWindowCommandHandler>("&craft", ePrivLevel.Player, "&btcraft");
        AssertCommand<customiseWindowCommandHandler>("&customise", ePrivLevel.Player, "&btcustomise", "&btcustomize", "&customize");
        AssertCommand<GroupWindowCommandHandler>("&grp", ePrivLevel.Player, "&btgrp");
        AssertCommand<InventoryWindowCommandHandler>("&bagpack", ePrivLevel.Player, "&inventory", "&invent", "&bags", "&btbagpack", "&btinventory", "&btinvent", "&btbags", "&bag");
        AssertCommand<ItemWindowCommandHandler>("&items", ePrivLevel.Player, "&btitems");
        AssertCommand<LFGroupWindowCommandHandler>("&lfgroup", ePrivLevel.Admin, "&btlfgroup");
        AssertCommand<QuestLogWindowCommandHandler>("&questsview", ePrivLevel.Player, "&btquestsview", "&qv", "&questview");
        AssertCommand<RealmHonorWindowCommandHandler>("&realmhonor", ePrivLevel.Player, "&btrealmhonor");
        AssertCommand<RWWindowCommandHandler>("&rw", ePrivLevel.Admin, "&btrw", "&btrealmwar");
        AssertCommand<KeepReforgeWindowCommandHandler>("&reforge", ePrivLevel.Player, "&btreforge");
        AssertCommand<BTMacrosWindowCommandHandler>("&sequence", ePrivLevel.Admin, "&btsequence");
        CmdAttribute templateCommand = AssertCommand<templateCommandHandler>("&template", ePrivLevel.Player, "&bttemplate");
        Assert.Contains("bttemplate", templateCommand.Usage);

        AssertCommand<BTChatWindowCommandHandler>("&btchat", ePrivLevel.Player);
        AssertCommand<BTMenuCommandHandler>("&bte", ePrivLevel.Player);
        AssertCommand<BTMiniMenuCommandHandler>("&bto", ePrivLevel.Player, "&btm");
        AssertCommand<BTMapWindowCommandHandler>("&btmap", ePrivLevel.Player);

        Assert.Null(typeof(CraftWindowCommandHandler).Assembly.GetType("DOL.GS.Commands.BTJournalWindowCommandHandler", throwOnError: false));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void GetCommands_MatchesUsageCommandsForSuggestions()
    {
        FieldInfo commandsField = typeof(ScriptMgr).GetField("m_gameCommands", BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new InvalidOperationException("ScriptMgr.m_gameCommands field was not found.");
        object? originalCommands = commandsField.GetValue(null);

        ScriptMgr.GameCommand templateCommand = new()
        {
            m_cmd = "&template",
            m_lvl = (uint)ePrivLevel.Player,
            m_desc = "template.",
            Usage = new[] { "template", "bttemplate" }
        };

        ScriptMgr.GameCommand adminCommand = new()
        {
            m_cmd = "&adminonly",
            m_lvl = (uint)ePrivLevel.Admin,
            m_desc = "admin.",
            Usage = new[] { "btadminonly" }
        };

        Dictionary<string, ScriptMgr.GameCommand> commands = new(StringComparer.InvariantCultureIgnoreCase)
        {
            [templateCommand.m_cmd] = templateCommand,
            [adminCommand.m_cmd] = adminCommand
        };

        try
        {
            commandsField.SetValue(null, commands);

            ScriptMgr.GameCommand command = Assert.Single(ScriptMgr.GetCommands("bt", (uint)ePrivLevel.Player));
            Assert.Same(templateCommand, command);
            Assert.Equal("/bttemplate", ScriptMgr.GetCommandDisplayName(command, "bt"));
            Assert.Equal("/template", ScriptMgr.GetCommandDisplayName(command, "template"));
        }
        finally
        {
            commandsField.SetValue(null, originalCommands);
        }
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void GetCommands_MatchesAnyCommandTokenInsideUsageText()
    {
        FieldInfo commandsField = typeof(ScriptMgr).GetField("m_gameCommands", BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new InvalidOperationException("ScriptMgr.m_gameCommands field was not found.");
        object? originalCommands = commandsField.GetValue(null);

        ScriptMgr.GameCommand inventoryCommand = new()
        {
            m_cmd = "&bagpack",
            m_lvl = (uint)ePrivLevel.Player,
            m_desc = "inventory.",
            Usage = new[] { "/bagpack, /inventory, /btinventory" }
        };

        Dictionary<string, ScriptMgr.GameCommand> commands = new(StringComparer.InvariantCultureIgnoreCase)
        {
            [inventoryCommand.m_cmd] = inventoryCommand
        };

        try
        {
            commandsField.SetValue(null, commands);

            ScriptMgr.GameCommand command = Assert.Single(ScriptMgr.GetCommands("btinv", (uint)ePrivLevel.Player));
            Assert.Same(inventoryCommand, command);
            Assert.Equal("/btinventory", ScriptMgr.GetCommandDisplayName(command, "btinv"));
        }
        finally
        {
            commandsField.SetValue(null, originalCommands);
        }
    }

    private static CmdAttribute AssertCommand<TCommandHandler>(string command, ePrivLevel _, params string[] aliases)
    {
        CmdAttribute attribute = typeof(TCommandHandler).GetCustomAttributes<CmdAttribute>()
            .SingleOrDefault(attribute => string.Equals(attribute.Cmd, command, StringComparison.Ordinal))
            ?? throw new InvalidOperationException($"{typeof(TCommandHandler).Name} is missing CmdAttribute.");

        Assert.Equal(command, attribute.Cmd);
        Assert.Equal(aliases, attribute.Aliases ?? Array.Empty<string>());
        return attribute;
    }
}
