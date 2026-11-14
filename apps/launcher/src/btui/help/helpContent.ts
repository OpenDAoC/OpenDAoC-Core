// Content for the /help guide. Commands named here must exist on the server;
// `opens` marks commands that only open a BTUI window, so the guide can offer
// an "Open" button for them.

export interface HelpCommand {
  command: string;
  description: string;
  opens?: boolean;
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
    command: { command: "/btmap", description: "Open the map", opens: true },
  },
  {
    title: "Track your quests",
    body: "Keep your current objectives on screen while you play.",
    command: {
      command: "/questsview",
      description: "Open the quest tracker",
      opens: true,
    },
  },
  {
    title: "Find a group",
    body: "Open the BT menu for groups, the group finder and every Blackthorn window.",
    command: { command: "/bto", description: "Open the BT menu", opens: true },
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
        opens: true,
      },
      {
        command: "/questsview",
        description: "Quest objectives overlay",
        opens: true,
      },
      { command: "/items", description: "Item database", opens: true },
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
        opens: true,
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
    image: HELP_IMAGES.rvr,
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
      "Mark enemy groups for your realm with /mark and share realm points with your other characters through /rpshare.",
    ],
    commands: [
      {
        command: "/mark",
        description: "Report your target's group to your realm",
      },
      {
        command: "/rpshare",
        description: "Share realm points with another character",
      },
      { command: "/realmtask", description: "Current realm bonuses" },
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
      { command: "/craft", description: "Crafting window", opens: true },
      { command: "/enhance", description: "Enhancing window", opens: true },
      { command: "/template", description: "Template builder", opens: true },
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
      { command: "/items", description: "Item database", opens: true },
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
      "Need a group? Flag yourself with /lfgflag, or bring companion bots along with /bot.",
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
      { command: "/bot", description: "Companion bots that group with you" },
    ],
  },
  {
    id: "hardcore",
    title: "Hardcore",
    tagline: "One life, no second chances",
    image: HELP_IMAGES.hardcore,
    body: [
      "Want real danger? Turn on hardcore with /hardcore on before your character earns any realm points.",
      "From then on, dying deletes the character. Choose your fights carefully.",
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
      "Flag yourself with /lfgflag, post a listing with /lfgpost, or bring companion bots with /bot. The BT menu (/bto) has the group finder.",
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
        opens: true,
      },
      {
        command: "/btmap",
        description: "Map, quests and named monsters",
        opens: true,
      },
      { command: "/character", description: "Character & Bags", opens: true },
      { command: "/bagpack", description: "Inventory and bags", opens: true },
      { command: "/craft", description: "Crafting", opens: true },
      { command: "/enhance", description: "Enhancing", opens: true },
      { command: "/template", description: "Template builder", opens: true },
      { command: "/items", description: "Item database", opens: true },
      {
        command: "/questsview",
        description: "Quest objectives overlay",
        opens: true,
      },
      {
        command: "/wiki",
        description: "Search the Blackthorn wiki",
        opens: true,
      },
      { command: "/settings", description: "In-game settings", opens: true },
      { command: "/keys", description: "Key bindings", opens: true },
      {
        command: "/cmd",
        description: "Command center: search and run any command",
        opens: true,
      },
    ],
  },
  {
    title: "Groups and social",
    commands: [
      { command: "/grp", description: "Group window", opens: true },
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
      { command: "/tome list", description: "Your unlocked and missing zone tomes" },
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
      { command: "/bugs", description: "Report a bug", opens: true },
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

export const RULES: { title: string; body: string }[] = [
  {
    title: "One character at a time",
    body: "No buffbotting or dual-logging: play one character at a time.",
  },
  {
    title: "Respect other players",
    body: "No toxic behaviour, harassment or excessive vulgarity. Respect the community of every realm.",
  },
  {
    title: "Play fair",
    body: "Do not exploit bugs or use third-party tools for an advantage. Found a bug? Report it with /bugs.",
  },
  {
    title: "Need a GM?",
    body: "Use /appeal in game, or contact the team through the official website and Discord.",
  },
];
