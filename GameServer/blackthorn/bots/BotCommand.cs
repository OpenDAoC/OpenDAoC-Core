using System;
using System.Collections.Generic;
using System.Linq;
using DOL.Database;
using DOL.GS.Bots;
using DOL.GS.PacketHandler;

namespace DOL.GS.Commands
{
    [Cmd(
        "&bot",
        ePrivLevel.Player,
        "Companion bots that group with you and run Time Trials.",
        "/bot list - your bots and who is summoned",
        "/bot classes - classes your bots can be",
        "/bot create <class> [tank|healer|caster|melee|archer] [name]",
        "/bot summon <name|all> - bring a bot into your group",
        "/bot party <class> <class> ... - create (if needed) and summon a bot of each class",
        "/bot dismiss <name|all>",
        "/bot delete <name>",
        "/bot role <name> <tank|healer|caster|melee|archer>",
        "/bot follow|stay|passive [name] - stance for one bot, or all",
        "/bot trialmode [on|off] - bots pull Time Trial monsters on their own (off: you lead)",
        "/bot debug - where each bot is and what its last path request did")]
    public class BotCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            GamePlayer player = client?.Player;
            if (player == null || player is FakePlayer)
                return;

            if (args.Length < 2)
            {
                DisplaySyntax(client);
                return;
            }

            string sub = args[1].ToLowerInvariant();
            switch (sub)
            {
                case "list":
                    List(player);
                    break;
                case "classes":
                    Message(player, "Bot classes: " + string.Join(", ", BotRoles.Playable(player.Realm)));
                    break;
                case "create":
                    Create(player, args);
                    break;
                case "summon":
                    Summon(player, Arg(args, 2));
                    break;
                case "party":
                    Party(player, args.Skip(2).ToArray());
                    break;
                case "dismiss":
                    Dismiss(player, Arg(args, 2));
                    break;
                case "delete":
                    BotManager.TryDelete(player, Arg(args, 2) ?? string.Empty, out string deleted);
                    Message(player, deleted);
                    break;
                case "role":
                    SetRole(player, Arg(args, 2), Arg(args, 3));
                    break;
                case "follow":
                case "stay":
                case "passive":
                    SetStance(player, Enum.Parse<BotStance>(sub, true), Arg(args, 2));
                    break;
                case "debug":
                    foreach (BotPlayer bot in BotManager.GetSummoned(player))
                    {
                        Message(player, $"{bot.Name} at ({bot.X},{bot.Y},{bot.Z}) zone {bot.CurrentZone?.ID}, {bot.Role}, {bot.HealthPercent}% hp, {bot.ManaPercent}% mana; {bot.Brain.SpellSummary}; path: {bot.Brain.LastPathInfo}");
                        Message(player, $"{bot.Name} weapons: active {bot.ActiveWeaponSlot}; "
                            + $"right {bot.Inventory.GetItem(eInventorySlot.RightHandWeapon)?.Name ?? "-"}, left {bot.Inventory.GetItem(eInventorySlot.LeftHandWeapon)?.Name ?? "-"}, "
                            + $"two-hand {bot.Inventory.GetItem(eInventorySlot.TwoHandWeapon)?.Name ?? "-"}, ranged {bot.Inventory.GetItem(eInventorySlot.DistanceWeapon)?.Name ?? "-"}; "
                            + $"{bot.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack).Count(item => item.Object_Type >= (int) eObjectType._FirstWeapon && item.Object_Type <= (int) eObjectType._LastWeapon)} spare weapons");
                        if (bot.Role == BotRole.Archer)
                            Message(player, $"{bot.Name} archery: {bot.Brain.LastShotInfo}");
                    }
                    break;
                case "trialmode":
                    TrialMode(player, Arg(args, 2));
                    break;
                default:
                    DisplaySyntax(client);
                    break;
            }
        }

        private static void List(GamePlayer player)
        {
            List<DBBotProfile> saved = BotManager.GetSaved(player);
            if (saved.Count == 0)
            {
                Message(player, "You have no bots. Create one with /bot create <class>, or a whole group with /bot party <class> <class> ...");
                return;
            }

            IReadOnlyList<BotPlayer> summoned = BotManager.GetSummoned(player);
            foreach (DBBotProfile profile in saved)
            {
                BotPlayer bot = summoned.FirstOrDefault(b => b.Profile.BotProfileId == profile.BotProfileId);
                string state = bot == null ? "resting" : bot.IsAlive ? $"with you ({bot.Stance}, {bot.HealthPercent}% health)" : "dead";
                Message(player, $"{profile.Name} - {(eCharacterClass) profile.ClassId} {profile.Role}: {state}");
            }
            Message(player, $"Time Trial mode is {(BotTrialMode.IsEnabled(player) ? "on" : "off")}.");
        }

        private static void Create(GamePlayer player, string[] args)
        {
            if (!TryParseClass(player, Arg(args, 2), out eCharacterClass characterClass))
                return;

            BotRole? role = null;
            string name = null;
            for (int i = 3; i < args.Length; i++)
            {
                if (Enum.TryParse(args[i], true, out BotRole parsed) && !int.TryParse(args[i], out _))
                    role = parsed;
                else
                    name = args[i];
            }

            bool created = BotManager.TryCreate(player, characterClass, role, name, out DBBotProfile profile, out string message);
            Message(player, created ? $"{message} Summon it with /bot summon {profile.Name}" : message);
        }

        private static void Summon(GamePlayer player, string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                Message(player, "Summon which bot? /bot summon <name|all>");
                return;
            }

            IEnumerable<DBBotProfile> profiles = name.Equals("all", StringComparison.OrdinalIgnoreCase)
                ? BotManager.GetSaved(player).Where(profile => BotManager.FindSummoned(player, profile.Name) == null)
                : new[] { BotManager.FindSaved(player, name) };

            bool any = false;
            foreach (DBBotProfile profile in profiles)
            {
                if (profile == null)
                {
                    Message(player, $"You have no bot named {name}.");
                    return;
                }

                any = true;
                bool ok = BotManager.TrySummon(player, profile, out string message);
                Message(player, message);
                if (!ok)
                    break;
            }

            if (!any)
                Message(player, "All your bots are already with you.");
        }

        private static void Party(GamePlayer player, string[] classNames)
        {
            if (classNames.Length == 0)
            {
                Message(player, "Usage: /bot party <class> <class> ... e.g. /bot party armsman cleric wizard");
                return;
            }

            foreach (string className in classNames)
            {
                if (!TryParseClass(player, className, out eCharacterClass characterClass))
                    return;

                // Reuse a resting bot of that class before creating another.
                DBBotProfile profile = BotManager.GetSaved(player).FirstOrDefault(saved => saved.ClassId == (int) characterClass
                    && BotManager.FindSummoned(player, saved.Name) == null);
                if (profile == null && !BotManager.TryCreate(player, characterClass, null, null, out profile, out string createMessage))
                {
                    Message(player, createMessage);
                    return;
                }

                bool ok = BotManager.TrySummon(player, profile, out string message);
                Message(player, message);
                if (!ok)
                    return;
            }
        }

        private static void Dismiss(GamePlayer player, string name)
        {
            if (player.CurrentRegion is TimeTrialInstance)
            {
                Message(player, "Your bots stay with you until the Time Trial is over.");
                return;
            }

            if (string.IsNullOrEmpty(name) || name.Equals("all", StringComparison.OrdinalIgnoreCase))
            {
                foreach (BotPlayer each in BotManager.GetSummoned(player))
                    BotManager.Dismiss(each, keepActive: false);
                Message(player, "Your bots head off to rest.");
                return;
            }

            BotPlayer bot = BotManager.FindSummoned(player, name);
            if (bot == null)
            {
                Message(player, $"{name} is not with you.");
                return;
            }

            BotManager.Dismiss(bot, keepActive: false);
            Message(player, $"{bot.Name} heads off to rest.");
        }

        private static void SetRole(GamePlayer player, string name, string roleName)
        {
            DBBotProfile profile = name == null ? null : BotManager.FindSaved(player, name);
            if (profile == null || !Enum.TryParse(roleName, true, out BotRole role) || int.TryParse(roleName, out _))
            {
                Message(player, "Usage: /bot role <name> <tank|healer|caster|melee>");
                return;
            }

            profile.Role = role.ToString();
            GameServer.Database.SaveObject(profile);
            BotPlayer bot = BotManager.FindSummoned(player, profile.Name);
            if (bot != null)
                bot.Role = role;
            Message(player, $"{profile.Name} will play as a {role}.");
        }

        private static void SetStance(GamePlayer player, BotStance stance, string name)
        {
            IEnumerable<BotPlayer> bots = string.IsNullOrEmpty(name)
                ? BotManager.GetSummoned(player)
                : new[] { BotManager.FindSummoned(player, name) }.Where(bot => bot != null);

            int count = 0;
            foreach (BotPlayer bot in bots)
            {
                bot.Stance = stance;
                if (stance == BotStance.Passive)
                    bot.attackComponent.StopAttack();
                count++;
            }

            Message(player, count == 0 ? "No such bot is with you." : $"{count} bot(s) set to {stance}.");
        }

        private static void TrialMode(GamePlayer player, string value)
        {
            bool enabled = value == null ? !BotTrialMode.IsEnabled(player) : value.Equals("on", StringComparison.OrdinalIgnoreCase);
            BotTrialMode.SetEnabled(player, enabled);
            Message(player, enabled
                ? "Time Trial mode on: in a trial your bots go after the remaining monsters whenever the group is idle."
                : "Time Trial mode off: your bots only follow and assist you.");
        }

        private static bool TryParseClass(GamePlayer player, string text, out eCharacterClass characterClass)
        {
            if (text != null && Enum.TryParse(text, true, out characterClass) && !int.TryParse(text, out _)
                && BotRoles.Playable(player.Realm).Contains(characterClass))
                return true;

            characterClass = eCharacterClass.Unknown;
            Message(player, $"Unknown class '{text}'. Your realm's classes: {string.Join(", ", BotRoles.Playable(player.Realm))}.");
            return false;
        }

        private static string Arg(string[] args, int index) => args.Length > index ? args[index] : null;

        private static void Message(GamePlayer player, string text)
        {
            player.Out.SendMessage(text, eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }
    }
}
