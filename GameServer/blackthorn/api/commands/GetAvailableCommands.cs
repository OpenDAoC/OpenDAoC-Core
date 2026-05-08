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

        private static Dictionary<string, string[]> LoadManualUsage(uint maxPrivLevel)
        {
            try
            {
                string path = GetManualCatalogPath();
                if (string.IsNullOrWhiteSpace(path))
                    return new Dictionary<string, string[]>(StringComparer.InvariantCultureIgnoreCase);

                ManualCommandCatalog catalog = JsonConvert.DeserializeObject<ManualCommandCatalog>(File.ReadAllText(path));
                return (catalog?.commands ?? Array.Empty<ManualCommand>())
                    .Where(command => GetManualPrivilegeLevel(command.privilege_level) <= maxPrivLevel)
                    .Where(command => !string.IsNullOrWhiteSpace(command.command))
                    .SelectMany(command =>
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

                        return keys.Select(key => new
                        {
                            key,
                            examples
                        });
                    })
                    .GroupBy(entry => entry.key, StringComparer.InvariantCultureIgnoreCase)
                    .ToDictionary(
                        group => group.Key,
                        group => group
                            .SelectMany(entry => entry.examples)
                            .Distinct(StringComparer.InvariantCultureIgnoreCase)
                            .ToArray(),
                        StringComparer.InvariantCultureIgnoreCase);
            }
            catch
            {
                return new Dictionary<string, string[]>(StringComparer.InvariantCultureIgnoreCase);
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
            Dictionary<string, string[]> manualUsage = LoadManualUsage(privLevel);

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
                        .Concat(manualUsage.TryGetValue(NormalizeCommand(command.m_cmd).TrimStart('/'), out string[] extraUsage)
                            ? extraUsage
                            : Array.Empty<string>())
                        .Distinct(StringComparer.InvariantCultureIgnoreCase)
                        .ToArray()
                })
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
