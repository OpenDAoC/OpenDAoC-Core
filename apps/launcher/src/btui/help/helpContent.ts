// Content for the /help guide. Commands named here must exist on the server;
// `window` marks commands that only open a BTUI window (the window name the
// server's command sends), so the guide can offer an "Open" button that opens
// that window directly.

export interface HelpCommand {
  command: string;
  description: string;
  window?: string;
}

export interface HelpFeature {
  id: string;
  title: string;
  tagline: string;
  image: string;
  body: string[];
  commands?: HelpCommand[];
}

export interface HelpCommandGroup {
  title: string;
  commands: HelpCommand[];
}

export const HELP_IMAGES = {
  hero: "/help/hero.webp",
  explore: "/help/explore.webp",
  rvr: "/help/rvr.webp",
  thidranki: "/help/thidranki.webp",
  orbs: "/help/orbs.webp",
  siege: "/help/siege.webp",
  craft: "/help/craft.webp",
  dungeon: "/help/dungeon.webp",
  community: "/help/community.webp",
  quests: "/help/quests.webp",
  together: "/help/together.webp",
  hardcore: "/help/hardcore.webp",
} as const;

export const FIRST_STEPS: {
  title: string;
  body: string;
  command: HelpCommand;
}[] = [
  {
    title: "Find your way",
    body: "The map marks quests, named monsters and places you have discovered.",
    command: { command: "/btmap", description: "Open the map", window: "Map" },
  },
  {
    title: "Track your quests",
    body: "Keep your current objectives on screen while you play.",
    command: {
      command: "/questsview",
      description: "Open the quest tracker",
      window: "QuestLog",
    },
  },
  {
    title: "Find a group",
    body: "Open the BT menu for groups, the group finder and every Blackthorn window.",
    command: {
      command: "/bto",
      description: "Open the BT menu",
      window: "BTMenu",
    },
  },
];

export const FEATURES: HelpFeature[] = [
  {
    id: "realms",
    title: "A Classic Age",
    tagline: "Three realms, original models and terrain",
    image: HELP_IMAGES.hero,
    body: [
      "Albion, Hibernia and Midgard as they were: classic zones, classic models and the classic rules of the realm war.",
      "Blackthorn adds modern comforts around that core rather than replacing it.",
    ],
  },
  {
    id: "levelling",
    title: "Many Roads to 50",
    tagline: "Quests, exploration, hunting, tasks and RvR",
    image: HELP_IMAGES.explore,
    body: [
      "Level the way you enjoy. Town quests appear on the map once you meet the quest giver, and monster quests once you discover the monster.",
      "Hover an area of the map to see how many quests and named monsters it holds. Kill every named monster in a zone to earn its tome, which reveals that zone's items in the item database.",
    ],
    commands: [
      {
        command: "/btmap",
        description: "Map with quests and named monsters",
        window: "Map",
      },
      {
        command: "/questsview",
        description: "Quest objectives overlay",
        window: "QuestLog",
      },
      { command: "/items", description: "Item database", window: "Items" },
      {
        command: "/bestiary",
        description: "Bestiary: the monsters you have discovered",
        window: "Bestiary",
      },
    ],
  },
  {
    id: "quests",
    title: "Stories and Daily Quests",
    tagline: "Hand-made quest chains, tutorials and dailies",
    image: HELP_IMAGES.quests,
    body: [
      "Follow hand-made quest chains across the realms, and short tutorials that introduce Thidranki, downleveling and enhancing.",
      "Daily quest givers in the capitals hand out a solo quest and a group quest every day. Rumours of nearby quests reach you as you travel; turn them off with /rumor.",
    ],
    commands: [
      {
        command: "/questsview",
        description: "Quest objectives overlay",
        window: "QuestLog",
      },
      { command: "/task", description: "Your current task" },
      { command: "/rumor", description: "Turn quest rumours on or off" },
    ],
  },
  {
    id: "together",
    title: "Play Together at Any Level",
    tagline: "Downlevel and group level sync",
    image: HELP_IMAGES.together,
    body: [
      "Friends behind you in levels? Lower your level with /downlevel 20, or target a monster and use /downlevel yellow to make it con the colour you want. You still earn experience while downleveled.",
      "In a group, the leader can turn on /downlevel sync on to bring everyone to the lowest member's level. /downlevel status shows where the group stands.",
    ],
    commands: [
      { command: "/downlevel", description: "Play at a lower level" },
      { command: "/lfgpost", description: "Post and browse group listings" },
      { command: "/friend", description: "Account friends across characters" },
    ],
  },
  {
    id: "thidranki",
    title: "Thidranki",
    tagline: "Battleground for levels 10 to 35",
    image: HELP_IMAGES.thidranki,
    body: [
      "Fight for your realm early. In Thidranki everyone is bolstered to level 35, so a fresh character can hold their own.",
      "Use /ck to see who holds the keep, and /participation to see how much you have contributed.",
    ],
    commands: [
      { command: "/ck", description: "Who owns the battleground keep" },
      {
        command: "/participation",
        description: "Your progress in Thidranki and the frontier",
      },
      { command: "/rvr", description: "Join the RvR queue" },
    ],
  },
  {
    id: "orbs",
    title: "Ethereal Orbs",
    tagline: "Hunt, collect, upgrade",
    image: HELP_IMAGES.orbs,
    body: [
      "Collect orbs as you hunt and use them to upgrade.",
      "High risk, high reward: orbs in your inventory drop when you die, and killing enemy players lets you claim theirs.",
    ],
  },
  {
    id: "siege",
    title: "Siege the Keep",
    tagline: "Experience and gold for every assault",
    image: HELP_IMAGES.siege,
    body: [
      "Every keep assault pays experience and gold, so joining the realm war is never wasted time.",
      "Sieges run on supplies. Supply camps in the frontier produce them for the keep they are linked to, so capture and hold the camps near the keeps your realm wants. Supply piles spawn around a siege: carry them to a keep or camp your realm holds, and each one counts toward your participation while that keep is under siege.",
      "Supplies build siege engines, repair walls and bring keep guards back. Done with a siege engine? /siegesalvage returns 75% of the supplies put into it.",
      "Your realm's outposts in each enemy frontier are safe places to gather: you can use /buff there before you head out.",
    ],
    commands: [
      { command: "/siegeaward", description: "Your siege rewards" },
      {
        command: "/siegesalvage",
        description: "Salvage your realm's siege engine",
      },
      {
        command: "/mark",
        description: "Report your target's group to your realm",
      },
    ],
  },
  {
    id: "crafting",
    title: "Crafting and Enhancing",
    tagline: "A modern crafting window",
    image: HELP_IMAGES.craft,
    body: [
      "Craft from one window with recipes, ingredients and quality at a glance, and place craft orders for other players.",
      "Plan your armour and spellcraft with templates, then enhance finished items in your main craft: up to three enhancements per item.",
      "Break unwanted gear back into materials with /salvage, for example /salvage all Q98.",
    ],
    commands: [
      { command: "/craft", description: "Crafting window", window: "Craft" },
      {
        command: "/enhance",
        description: "Enhancing window",
        window: "Enhance",
      },
      {
        command: "/template",
        description: "Template builder",
        window: "Template",
      },
      { command: "/salvage", description: "Salvage items into materials" },
    ],
  },
  {
    id: "dungeons",
    title: "Dungeons and Named Monsters",
    tagline: "Old places, new reasons to visit",
    image: HELP_IMAGES.dungeon,
    body: [
      "Classic dungeons are full of named monsters, quests and loot worth the trip.",
      "Check /zonebonuses before you head out to see which zones pay extra today.",
    ],
    commands: [
      { command: "/zonebonuses", description: "Active zone bonuses" },
      { command: "/lfgpost", description: "Post and browse group listings" },
    ],
  },
  {
    id: "endgame",
    title: "Endgame PvE",
    tagline: "Frontier nameds, epic dungeons and raids",
    image: HELP_IMAGES.rvr,
    body: [
      "Reached 50? The named monsters of the Old Frontiers are the best hunting for a group. Each one drops its own items, and these are among the best items in the game. They also drop crafting patterns, with more and rarer patterns from the strongest.",
      "Step up to the epic dungeons: Doden's Gruva, Hall of the Corrupt and Marfach Caverns, then the Summoner's Hall and Darkness Falls lords and princes, each with its own drops.",
      "The raids at the top are Legion in Darkness Falls and your realm's dragon in the frontier: Golestandt, Gjalpinulva or Cuuldurach the Glimmer King. They drop the best items and patterns, and slaying them counts toward your realm's PvE objectives.",
      "Not sure what a monster drops? Kill every named monster in a zone to earn that zone's tome. The tome reveals the zone's items in the item database (/items), so you can see what each named drops and plan your hunts. /tome list shows which tomes you have and which are still missing.",
      "Raise your realm standing to watch the bosses with /bosscheck, and gather a raid with /lfgpost.",
    ],
    commands: [
      { command: "/items", description: "Item database", window: "Items" },
      { command: "/tome list", description: "Your zone tomes" },
      { command: "/bosscheck", description: "Which world bosses are alive" },
      { command: "/lfgpost", description: "Post and browse group listings" },
    ],
  },
  {
    id: "standing",
    title: "Realm Standing",
    tagline: "Your name means something",
    image: HELP_IMAGES.community,
    body: [
      "Serving your realm raises your standing. Higher standing opens the loyalist chat channel and more.",
      "Need a group? Flag yourself with /lfgflag, or post a listing with /lfgpost.",
    ],
    commands: [
      {
        command: "/standing",
        description: "View and manage your realm standing",
      },
      {
        command: "/loyalist",
        description: "Talk to realm-mates with standing",
      },
      {
        command: "/lfgflag",
        description: "Flag yourself as looking for a group",
      },
    ],
  },
  {
    id: "guilds",
    title: "Guilds",
    tagline: "Find a guild or run your own",
    image: HELP_IMAGES.together,
    body: [
      "Talk to the Guild Registrar in your capital. Without a guild it opens the Guild Finder: browse your realm's guilds by focus, size and the hours they play, and see which overlap with yours. You can also form a guild of your own there.",
      "In a guild, the Registrar opens your guild window instead: the roster with notes and last online, guild news and events, ranks and their rights, and your recruitment listing in the Guild Finder.",
      "Talk to your guild with /gu, and find every guild command under /gc.",
    ],
    commands: [
      { command: "/gu", description: "Guild chat" },
      { command: "/gc", description: "Guild commands" },
    ],
  },
  {
    id: "hardcore",
    title: "Hardcore",
    tagline: "Die before 50 and start again",
    image: HELP_IMAGES.hardcore,
    body: [
      "Want real danger? Turn on hardcore with /hardcore on while your character is level 1 and has no realm points.",
      "If you die before reaching 50, the character starts again at level 1 and has to level from 1 to 50 again, with the same risk. Realm points you earned are kept.",
    ],
    commands: [{ command: "/hardcore on", description: "Become hardcore" }],
  },
];

export const TIPS: { title: string; body: string; command?: string }[] = [
  {
    title: "Rested experience",
    body: "Time spent logged out builds a rested experience pool that speeds up your next session. Higher realm standing makes the pool bigger.",
    command: "/rested",
  },
  {
    title: "Swap weapon sets",
    body: "Save your current weapons to a set and swap back in one command.",
    command: "/wepset 1",
  },
  {
    title: "Loot faster",
    body: "Pick up everything that drops around you automatically.",
    command: "/autoloot on",
  },
  {
    title: "Know your numbers",
    body: "See experience per kill and a detailed combat log while you hunt.",
    command: "/xpstats on",
  },
  {
    title: "Roll for loot",
    body: "Join group loot rolls or change your roll settings from chat.",
    command: "/lootroll",
  },
  {
    title: "Link Discord",
    body: "Get a code that links your game account to the Blackthorn Discord.",
    command: "/discord",
  },
  {
    title: "Nameplate distance",
    body: "Choose how far away monster nameplates are shown.",
    command: "/nameplates 2000",
  },
  {
    title: "Stuck somewhere?",
    body: "Free yourself if the terrain traps you.",
    command: "/stuck",
  },
];

export const FAQ: { question: string; answer: string }[] = [
  {
    question: "Is Blackthorn classic DAoC?",
    answer:
      "Yes. The realms, classes, zones and models are classic. Blackthorn adds modern windows and quality-of-life features around them.",
  },
  {
    question: "Why can't I open a Blackthorn window?",
    answer:
      "Blackthorn windows need the Blackthorn Launcher. If a command says to reconnect with the launcher, log out and play from the launcher.",
  },
  {
    question: "How do I find a group?",
    answer:
      "Flag yourself with /lfgflag or post a listing with /lfgpost. The BT menu (/bto) has the group finder.",
  },
  {
    question: "My friend is a lower level. Can we still play together?",
    answer:
      "Yes. Downlevel with /downlevel, or group up and let the leader turn on /downlevel sync on.",
  },
  {
    question: "What should my group do at level 50?",
    answer:
      "Hunt named monsters in the Old Frontiers: their own drops are among the best items in the game, and they drop crafting patterns too. Earn a zone's tome to see its items in /items. Then move on to the epic dungeons, Darkness Falls and the raids against Legion and the dragons.",
  },
  {
    question: "What happens to my orbs when I die?",
    answer:
      "Ethereal orbs you carry drop when you die, and enemies who kill you can claim them. Spend them before risky fights.",
  },
  {
    question: "How do I report a bug or a player?",
    answer: "Use /bugs to report a bug, and /appeal to reach a GM in game.",
  },
];

export const COMMAND_GROUPS: HelpCommandGroup[] = [
  {
    title: "Windows",
    commands: [
      {
        command: "/bto",
        description: "The BT menu: every Blackthorn window",
        window: "BTMenu",
      },
      {
        command: "/btmap",
        description: "Map, quests and named monsters",
        window: "Map",
      },
      {
        command: "/character",
        description: "Character & Bags",
        window: "CharacterBags",
      },
      {
        command: "/bagpack",
        description: "Inventory and bags",
        window: "Inventory",
      },
      { command: "/craft", description: "Crafting", window: "Craft" },
      { command: "/enhance", description: "Enhancing", window: "Enhance" },
      {
        command: "/template",
        description: "Template builder",
        window: "Template",
      },
      { command: "/items", description: "Item database", window: "Items" },
      {
        command: "/questsview",
        description: "Quest objectives overlay",
        window: "QuestLog",
      },
      {
        command: "/wiki",
        description: "Search the Blackthorn wiki",
        window: "Wiki",
      },
      {
        command: "/settings",
        description: "In-game settings",
        window: "InGameSettings",
      },
      { command: "/keys", description: "Key bindings", window: "KeyBindings" },
      {
        command: "/cmd",
        description: "Command center: search and run any command",
        window: "CommandCenter",
      },
    ],
  },
  {
    title: "Groups and social",
    commands: [
      { command: "/grp", description: "Group window", window: "Group" },
      {
        command: "/lfgflag",
        description: "Flag yourself as looking for a group",
      },
      { command: "/bot", description: "Companion bots that group with you" },
      { command: "/lfgpost", description: "Post and browse group listings" },
      { command: "/lfg", description: "Ask for a group in your region" },
      {
        command: "/downlevel",
        description: "Play at a lower level (/downlevel sync for groups)",
      },
      { command: "/friend", description: "Account friends across characters" },
      { command: "/lootroll", description: "Group loot rolls and settings" },
      { command: "/share", description: "Share your quests with your group" },
      { command: "/online", description: "Players online now" },
      { command: "/loyalist", description: "Realm standing chat channel" },
    ],
  },
  {
    title: "Realm war",
    commands: [
      { command: "/standing", description: "Your realm standing" },
      {
        command: "/mark",
        description: "Report your target's larger group to your realm",
      },
      {
        command: "/rpshare",
        description: "Share realm points with another character",
      },
      { command: "/realmtask", description: "Current realm bonuses" },
      { command: "/contender", description: "Join the hunt or view your prey" },
      { command: "/bounty", description: "Set a bounty on an enemy player" },
      { command: "/ck", description: "Who owns the battleground keep" },
      { command: "/rvr", description: "Join the RvR queue" },
      {
        command: "/participation",
        description: "Your progress in Thidranki and the frontier",
      },
      { command: "/relics", description: "Current relic status" },
    ],
  },
  {
    title: "Adventuring",
    commands: [
      { command: "/bosscheck", description: "Which world bosses are alive" },
      { command: "/zonebonuses", description: "Active zone bonuses" },
      {
        command: "/tome list",
        description: "Your unlocked and missing zone tomes",
      },
      {
        command: "/baf",
        description: "Which nearby monsters your target could bring",
      },
      {
        command: "/cooldown",
        description: "Item reuse timers and your potions",
      },
      { command: "/task", description: "Your current task" },
      { command: "/rumor", description: "Turn quest rumours on or off" },
      { command: "/salvage", description: "Salvage items into materials" },
      { command: "/wepset", description: "Save and swap weapon sets" },
      { command: "/autoloot", description: "Pick up loot automatically" },
      { command: "/rested", description: "Your rested experience" },
      { command: "/xpstats", description: "Experience statistics" },
      { command: "/combatstats", description: "Detailed combat log" },
      { command: "/played", description: "Time played on this character" },
      { command: "/achievements", description: "Achievement progress" },
      {
        command: "/reputation",
        description: "Your reputation with every faction",
      },
    ],
  },
  {
    title: "Help and support",
    commands: [
      { command: "/bugs", description: "Report a bug", window: "Bug" },
      { command: "/servernews", description: "Server news and patch notes" },
      {
        command: "/tips",
        description: "Turn tips on or off (/tips veteran for veteran tips)",
      },
      { command: "/stuck", description: "Free yourself if you are stuck" },
      { command: "/discord", description: "Link your account to Discord" },
      { command: "/vote", description: "Current server poll" },
      { command: "/appeal", description: "Ask a GM for help" },
    ],
  },
];

// The rules as posted on the website (blackthorn-website pages/rules.tsx).
// Keep the two in step.
export const RULE_SECTIONS: {
  title: string;
  subtitle: string;
  rules: string[];
}[] = [
  {
    title: "General Conduct",
    subtitle: "These rules apply on all Blackthorn platforms.",
    rules: [
      "Use common sense. Think twice before behaving in a way that negatively impacts the community.",
      "Excessively offensive, sexual, political, anti-immersion or ideological names and speech is not allowed. We reserve the right to determine what is excessive and act accordingly.",
      "Trading real life money for in-game favors, items or accounts is not allowed. Buying or selling in-game currencies for real life money is strictly forbidden.",
    ],
  },
  {
    title: "In-Game Behaviour",
    subtitle:
      "Rules governing gameplay and interactions within the game world.",
    rules: [
      "Cheating or hacking is forbidden. This includes radar tools, speed hacks, fly hacks, auto-clickers etc.",
      "AutoHotKey (AHK) is not allowed. Players may rebind keys using other software so that one keystroke equals one input. All other scripts, key input automation, delays or mouse scripts are strictly forbidden.",
      "Dual logging is not allowed. One player may only log in one character at a time.",
      "Account sharing is allowed at your own risk — if someone else gets your account banned you may not be able to recover it.",
      "Coordinated cross-realm cooperation and abuse (such as RP farming) is not allowed.",
      "Players may freely switch realms when they are not Realm Loyal. There is a realm timer of 30 minutes on RvR activity. Avoiding these realm restrictions is forbidden.",
      "Exploiting bugged mechanics to gain unfair advantages is not allowed. If you encounter a bug please file a bug report with /bugs. Exploiting it without filing a report is a bannable offense.",
      "Griefplay, harassment or otherwise intentionally damaging other players' gameplay experience is not allowed.",
      "Abusing global chats is not allowed. Advertisement for anything unrelated to in-game elements through global chats is strictly forbidden.",
    ],
  },
  {
    title: "Blackthorn Staff",
    subtitle:
      "Guidelines regarding the Blackthorn team and your interactions with them.",
    rules: [
      "The Blackthorn team is not liable for any damages caused either directly or indirectly by interacting with the Blackthorn environment. Use our services at your own discretion.",
      "Blackthorn staff will never ask for your passwords or private details.",
      "Blackthorn staff will remain anonymous. Sharing identity details of a staff member is a bannable offense.",
      "Blackthorn is a volunteer project, please communicate respectfully.",
      "Blackthorn staff retains the right to intervene in any situation regarding our services based on their own judgments.",
      "Abuse of power or toxic community relations will not be tolerated from our staff members.",
      "Blackthorn staff retains the right to play on the server with anonymous characters. All rules apply equally to all players, including staff-owned characters.",
    ],
  },
  {
    title: "Privacy",
    subtitle: "How we handle your data.",
    rules: [
      "By using our services, you agree to the saving of your account names, logins and IPs in our database. This information will be strictly managed to prevent leaks — we take your privacy very seriously.",
    ],
  },
];
