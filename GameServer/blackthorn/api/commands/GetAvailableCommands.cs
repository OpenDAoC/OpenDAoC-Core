using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using DOL.GS.API;
using DOL.GS.API.Routes;
using DOL.Language;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace DOL.GS
{
    [APIRoute(APIMethod.GET, "/commands/available", "Get commands available to the current player")]
    public class GetAvailableCommands : InGameRouteHandler
    {
        private class ManualCommandCatalog
        {
            public ManualCommand[] commands
            {
                get;
                set;
            }
        }

        private class ManualCommand
        {
            public string command
            {
                get;
                set;
            }

            public string privilege_level
            {
                get;
                set;
            }

            public ManualSubcommand[] subcommands
            {
                get;
                set;
            }
        }

        private class ManualSubcommand
        {
            public string name
            {
                get;
                set;
            }

            public string example
            {
                get;
                set;
            }
        }

        private class ManualUsageGroup
        {
            public string Command
            {
                get;
                set;
            }

            public uint PrivLevel
            {
                get;
                set;
            }

            public string[] Keys
            {
                get;
                set;
            }

            public string[] Usage
            {
                get;
                set;
            }
        }

        private static uint GetManualPrivilegeLevel(string privilegeLevel)
        {
            return privilegeLevel?.ToLowerInvariant() switch
            {
                "admin" => (uint)ePrivLevel.Admin,
                "gm" => (uint)ePrivLevel.GM,
                _ => (uint)ePrivLevel.Player
            };
        }

        private static string GetManualCatalogPath()
        {
            string[] candidates =
            {
                Path.Combine(AppContext.BaseDirectory, "blackthorn", "commands.json"),
                Path.Combine(Directory.GetCurrentDirectory(), "GameServer", "blackthorn", "commands.json"),
                Path.Combine(Directory.GetCurrentDirectory(), "blackthorn", "commands.json"),
                Path.Combine("GameServer", "blackthorn", "commands.json")
            };

            return candidates.FirstOrDefault(File.Exists);
        }

        private static ManualUsageGroup[] LoadManualUsage(uint maxPrivLevel)
        {
            try
            {
                string path = GetManualCatalogPath();
                if (string.IsNullOrWhiteSpace(path))
                    return Array.Empty<ManualUsageGroup>();

                ManualCommandCatalog catalog = JsonConvert.DeserializeObject<ManualCommandCatalog>(File.ReadAllText(path));
                return (catalog?.commands ?? Array.Empty<ManualCommand>())
                    .Where(command => GetManualPrivilegeLevel(command.privilege_level) <= maxPrivLevel)
                    .Where(command => !string.IsNullOrWhiteSpace(command.command))
                    .Select(command =>
                    {
                        string[] examples = (command.subcommands ?? Array.Empty<ManualSubcommand>())
                            .Select(subcommand => NormalizeCommand(subcommand.example))
                            .Where(example => !string.IsNullOrWhiteSpace(example))
                            .Distinct(StringComparer.InvariantCultureIgnoreCase)
                            .ToArray();

                        string[] keys = examples
                            .Select(example => example.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.TrimStart('/'))
                            .Append(command.command)
                            .Where(key => !string.IsNullOrWhiteSpace(key))
                            .Distinct(StringComparer.InvariantCultureIgnoreCase)
                            .ToArray();

                        return new ManualUsageGroup
                        {
                            Command = examples
                                .Select(example => example.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault())
                                .FirstOrDefault(commandText => !string.IsNullOrWhiteSpace(commandText))
                                ?? NormalizeCommand(command.command),
                            PrivLevel = GetManualPrivilegeLevel(command.privilege_level),
                            Keys = keys,
                            Usage = examples
                        };
                    })
                    .Where(group => group.Usage.Length > 0)
                    .ToArray();
            }
            catch
            {
                return Array.Empty<ManualUsageGroup>();
            }
        }

        private static string TranslateIfKnown(string language, string value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return value;

            return LanguageMgr.TryGetTranslation(out string translated, language, value)
                ? translated
                : value;
        }

        private static string NormalizeCommand(string command)
        {
            if (string.IsNullOrWhiteSpace(command))
                return command;

            return command.Replace('&', '/');
        }

        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            if (Player == null)
                return;

            uint privLevel = Player.Client.Account.PrivLevel;
            string language = Player.Client.Account.Language;
            ManualUsageGroup[] manualUsage = LoadManualUsage(privLevel);
            Dictionary<string, string[]> manualUsageByKey = manualUsage
                .SelectMany(group => group.Keys.Select(key => new
                {
                    key,
                    group.Usage
                }))
                .GroupBy(entry => entry.key, StringComparer.InvariantCultureIgnoreCase)
                .ToDictionary(
                    group => group.Key,
                    group => group
                        .SelectMany(entry => entry.Usage)
                        .Distinct(StringComparer.InvariantCultureIgnoreCase)
                        .ToArray(),
                    StringComparer.InvariantCultureIgnoreCase);

            var commands = ScriptMgr.GetCommands(string.Empty, privLevel)
                .GroupBy(command => command.m_cmd, StringComparer.InvariantCultureIgnoreCase)
                .Select(group => group.First())
                .OrderBy(command => command.m_cmd)
                .Select(command => new
                {
                    command = NormalizeCommand(command.m_cmd),
                    privLevel = command.m_lvl,
                    description = TranslateIfKnown(language, command.m_desc),
                    usage = (command.Usage ?? Array.Empty<string>())
                        .Select(line => TranslateIfKnown(language, line))
                        .Select(NormalizeCommand)
                        .Concat(manualUsageByKey.TryGetValue(NormalizeCommand(command.m_cmd).TrimStart('/'), out string[] extraUsage)
                            ? extraUsage
                            : Array.Empty<string>())
                        .Distinct(StringComparer.InvariantCultureIgnoreCase)
                        .ToArray()
                })
                .ToArray();

            HashSet<string> runtimeKeys = commands
                .SelectMany(command => command.usage
                    .Select(usage => NormalizeCommand(usage).Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.TrimStart('/'))
                    .Append(NormalizeCommand(command.command).TrimStart('/')))
                .Where(key => !string.IsNullOrWhiteSpace(key))
                .ToHashSet(StringComparer.InvariantCultureIgnoreCase);

            var manualOnlyCommands = manualUsage
                .Where(group => !group.Keys.Any(runtimeKeys.Contains))
                .Select(group => new
                {
                    command = group.Command,
                    privLevel = group.PrivLevel,
                    description = $"{group.Command} command",
                    usage = group.Usage
                });

            commands = commands
                .Concat(manualOnlyCommands)
                .OrderBy(command => command.command)
                .ToArray();

            await c.Response.WriteAsJsonAsync(new
            {
                success = true,
                privLevel,
                commands
            });
        }
    }
}
