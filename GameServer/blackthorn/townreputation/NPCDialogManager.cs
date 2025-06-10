using System;
using System.Collections.Generic;

namespace Blackthorn.GS
{
    public class NPCDialogueManager
    {
        private static List<(int min, int max, List<(string dialogue, string emote)> dialogues)> albionDialogues =
            new List<(int, int, List<(string, string)>)>
            {
                (-100, -49, new List<(string, string)>
    {
        ("Your name is a shadow upon Albion’s halls.", "no"),
        ("The knights turn their backs to thee.", "no"),
        ("The hearths grow cold at thy approach.", "no"),
        ("The bards speak not of thee, nor sing thy praises.", "no"),
        ("The mists cling to thee like a curse.", "no"),
        ("The villagers look upon thee with fear and loathing.", "stench"),
        ("The court has no place for thy treachery.", "no"),
        ("The stones of Albion weep beneath thy tread.", "no"),
        ("Thy presence darkens the realm’s bright spirit.", "no"),
        ("The ravens caw in warning at thy coming.", "no"),
        ("The mead halls close their doors to thee.", "no"),
        ("The children dare not speak thy name.", "no"),
        ("The druids frown at the mere mention of thee.", "no"),
        ("The green fields grow silent when thou passest by.", "no"),
        ("The river’s song grows harsh at thy shadow.", "no"),
        ("Thou art a blemish upon this land’s honor.", "no"),
        ("The realm’s heart turns cold in thy presence.", "no"),
        ("Thy deeds are spoken of in anger and sorrow.", "no"),
        ("The old oaks refuse to bow to thee.", "no"),
        ("May the realm find healing from thy harm.", "no")
    }),
    (-50, -1, new List<(string, string)>
    {
        ("The court speaks thy name with wary lips.", "no"),
        ("The villagers eye thee with suspicion.", "no"),
        ("The knights regard thee with caution.", "no"),
        ("The hearthfire dims when thou drawest near.", "no"),
        ("The children watch thee with silent fear.", "no"),
        ("The mists seem colder where thou treadest.", "no"),
        ("Trust is a coin thou hast yet to earn.", "no"),
        ("The songs of the realm do not yet carry thy name.", "no"),
        ("The river slows its course at thy approach.", "no"),
        ("The oaks murmur, but not in greeting.", "no"),
        ("The hall grows quiet when thou enterest.", "no"),
        ("The bards sing of caution, not praise.", "no"),
        ("The druids weigh thy words carefully.", "no"),
        ("The ravens tilt their heads at thy shadow.", "no"),
        ("The realm is watchful of thy path.", "no"),
        ("The fields hold their breath when thou passest.", "no"),
        ("The stones remember thy steps, but do not rejoice.", "no"),
        ("The hearthfire burns low at thy presence.", "no"),
        ("The realm grants no trust to the unproven.", "no"),
        ("Prove thy worth, or leave this hall.", "no")
    }),
            (0, 50, new List<(string, string)>
            {
                ("Hail, traveler. Tread softly upon Albion’s soil.", "wave"),
                ("What wind brings thee to this fabled land?", "smile"),
                ("A new soul at our hearthfire.", "wave"),
                ("Mind thy steps—these stones remember.", "wave"),
                ("Stranger still, but the land is patient.", "no"),
                ("Show us the mettle within thy heart.", "brandish"),
                ("New faces draw wary eyes.", "no"),
                ("Friend or foe? Let time be judge.", "no"),
                ("The land holds breath for each newcomer.", "smile"),
                ("Mayhap there’s a spark of honor in thee.", "smile"),
                ("Who art thou, who dares these halls?", "wave"),
                ("Many seek glory, but few find it here.", "no"),
                ("Know our customs, and walk softly.", "wave"),
                ("Perhaps fate has led thee here.", "no"),
                ("In patience and courtesy lies thy path.", "no"),
                ("Prove thy valor, stranger.", "brandish"),
                ("Deeds alone win the hearts of Albion.", "smile"),
                ("Honor the land, and it shall honor thee.", "no"),
                ("These isles have tested many a soul.", "no"),
                ("May thy story find roots here.", "smile")
            }),
            (51, 100, new List<(string, string)>
            {
                ("Ah, thou returnest, with steps more sure.", "wave"),
                ("The whispers of the realm carry thy name.", "clap"),
                ("Perhaps there’s a seat for thee at our tables.", "smile"),
                ("At least thou bringest no ill-tidings.", "smile"),
                ("The first steps matter most.", "smile"),
                ("Speak, and I shall lend mine ear.", "wave"),
                ("A stranger still, yet known to us.", "wave"),
                ("The hearth is warm to those who prove true.", "wave"),
                ("Let deeds shape thy destiny.", "smile"),
                ("Mayhap thy journey weaves with ours.", "bow"),
                ("The knights watch, weighing thy worth.", "smile"),
                ("The realm’s patience is thine to earn.", "smile"),
                ("Steadily, thou findest thy way.", "smile"),
                ("The path of honor winds long and fair.", "wave"),
                ("In thee, I sense a spark yet untested.", "no"),
                ("Slow and sure, as the river carves stone.", "wave"),
                ("Actions reveal the soul.", "smile"),
                ("Let Albion’s grace guide thy steps.", "wave"),
                ("Trust is not given, but earned.", "bow"),
                ("May thy tale find a place in our legend.", "bow")
            }),
            (101, 150, new List<(string, string)>
            {
                ("No longer a stranger, thou art known to us.", "cheer"),
                ("Thy deeds echo softly in Albion’s halls.", "smile"),
                ("The realm tilts an ear to thy words.", "smile"),
                ("Trust grows as shoots in fertile soil.", "clap"),
                ("Thou art part of the song we sing.", "wave"),
                ("It gladdens my heart to see thee here.", "smile"),
                ("The stones remember thy name.", "clap"),
                ("I see promise blooming in thy steps.", "smile"),
                ("Thy path winds alongside ours.", "clap"),
                ("The circle of kinship grows with thee.", "bow"),
                ("Small deeds, yet they build great honor.", "clap"),
                ("Let courage be thy cloak and kindness thy shield.", "smile"),
                ("I see in thee a spark of chivalry.", "smile"),
                ("Hope glimmers in thy quiet strength.", "clap"),
                ("Stand tall, for thy heart is true.", "clap"),
                ("The realm grows brighter with thy presence.", "smile"),
                ("The people greet thee as one of their own.", "wave"),
                ("In thee, Albion finds another champion.", "clap"),
                ("Walk with purpose, and the land shall smile upon thee.", "wave"),
                ("May thy name be woven into Albion’s tapestry.", "cheer")
            }),
            (151, 200, new List<(string, string)>
            {
                ("Thy name is spoken with reverence in these halls.", "wave"),
                ("The realm itself bends to listen to thy voice.", "clap"),
                ("The trust of Albion is thine, hard-earned and true.", "bow"),
                ("Thy valor shines like the morning sun.", "bow"),
                ("Thy deeds have strengthened the spirit of these lands.", "military"),
                ("Thou art a steadfast ally and true friend.", "clap"),
                ("Thy word carries the weight of honor.", "bow"),
                ("We look to thee in times of need.", "cheer"),
                ("I stand with thee, shoulder to shoulder.", "cheer"),
                ("Albion’s hearth burns warmer for thy presence.", "smile"),
                ("Thy loyalty is a beacon to us all.", "clap"),
                ("A friend to many, and an ally to all.", "smile"),
                ("Thy dedication brings light to these halls.", "clap"),
                ("It is a rare soul who earns such regard.", "cheer"),
                ("Thou art a leader in spirit and in deed.", "clap"),
                ("The realm’s strength is measured in friends like thee.", "bow"),
                ("Thy courage is sung in every corner of Albion.", "clap"),
                ("I’m proud to name thee as kin in this land.", "clap"),
                ("The kingdom itself stands taller for thy works.", "bow"),
                ("Thou art counted among Albion’s finest.", "cheer")
            }),
            (201, 250, new List<(string, string)>
            {
                ("Thy name is woven into Albion’s ballads.", "cheer"),
                ("The bards sing of thy noble deeds.", "worship"),
                ("A place of honor is thine by right.", "bow"),
                ("Thy presence lifts even the heaviest hearts.", "cheer"),
                ("Thy courage inspires those who falter.", "clap"),
                ("In thee, we see Albion’s finest virtues.", "worship"),
                ("Thy labors have blessed these lands beyond measure.", "clap"),
                ("I count it an honor to call thee ally.", "blush"),
                ("Our oaths are thine to claim.", "bow"),
                ("Albion’s light shines bright in thy name.", "cheer"),
                ("A symbol of hope to all who dwell here.", "worship"),
                ("Thy deeds are etched in the stones of time.", "clap"),
                ("In thee, we find the heart of our kingdom.", "cheer"),
                ("Thy honor is a shield to the weak.", "blush"),
                ("May thy journey be ever noble and bright.", "worship"),
                ("We shall stand by thee, always.", "worship"),
                ("The realm is ever in thy debt.", "bow"),
                ("I am humbled by thy steadfast spirit.", "bow"),
                ("May fortune and honor walk beside thee.", "cheer"),
                ("Albion’s soul sings in thy presence.", "cheer")
            }),
            (251, 300, new List<(string, string)>
            {
                ("Thou art a living legend of Albion.", "worship"),
                ("Thy deeds shall echo through the ages.", "cheer"),
                ("No tale of Albion can be told without thee.", "worship"),
                ("Thou art the very heart of this realm.", "worship"),
                ("The bards’ songs rise like dawn at thy name.", "clap"),
                ("Thy legacy is etched in every stone and stream.", "worship"),
                ("Thou art the champion of every soul here.", "cheer"),
                ("Albion’s story is incomplete without thee.", "victory"),
                ("The fires of memory shall keep thy tale alive.", "blush"),
                ("May thy legend never fade from these lands.", "worship"),
                ("The knights bow low before thy glory.", "worship"),
                ("Thou hast done what others dared not dream.", "cheer"),
                ("The kingdom’s pride rests in thee.", "worship"),
                ("Thy story is written in the stars above.", "worship"),
                ("Thou art the light that guides us all.", "clap"),
                ("The realm stands unbroken because of thee.", "cheer"),
                ("Thy deeds shall be told as long as Albion endures.", "worship"),
                ("A beacon of hope for all who call this land home.", "worship"),
                ("The realm’s eternal gratitude is thine.", "cheer"),
                ("May thy name be sung for all time.", "worship")
            })
            };

        private static List<(int min, int max, List<(string dialogue, string emote)> dialogues)> midgardDialogues =
        new List<(int, int, List<(string, string)>)>
    {
            (-100, -49, new List<(string, string)>
    {
        ("Your name is spoken with venom.", "no"),
        ("The village shuns your presence.", "dismiss"),
        ("The gods turn their faces from you.", "no"),
        ("The mead hall is closed to your kind.", "no"),
        ("The ravens caw in warning at your approach.", "no"),
        ("The children hide when you pass.", "stench"),
        ("The elders speak of you with anger.", "no"),
        ("The fjords have no place for traitors.", "no"),
        ("You are a stain upon this land.", "stench"),
        ("Your deeds bring only ruin.", "no"),
        ("The spirits hiss your name in the wind.", "no"),
        ("The mead hall’s doors remain barred to you.", "no"),
        ("Your presence sours the air.", "stench"),
        ("The wolves grow restless when you near.", "no"),
        ("The rivers refuse to carry your story.", "no"),
        ("Your name is met with silence and scorn.", "no"),
        ("The gods have judged you unworthy.", "no"),
        ("You are a curse upon these lands.", "no"),
        ("The fjords will not sing of your name.", "no"),
        ("Your shadow poisons the earth you walk upon.", "no")
    }),
    (-50, -1, new List<(string, string)>
    {
        ("You walk a path of ill repute.", "no"),
        ("The village whispers in your wake.", "no"),
        ("Trust is a bridge you have burned.", "no"),
        ("The mead hall grows quiet when you enter.", "no"),
        ("The children dare not look you in the eye.", "no"),
        ("The elders frown at your name.", "no"),
        ("The fjords churn restlessly in your presence.", "no"),
        ("You have brought trouble to these lands.", "no"),
        ("Your reputation precedes you, and not in kindness.", "no"),
        ("The ravens caw, wary of your shadow.", "no"),
        ("The spirits sigh when you pass.", "no"),
        ("The mead hall doors creak but do not open.", "no"),
        ("Your steps are heavy with suspicion.", "no"),
        ("The wolves keep their distance.", "no"),
        ("The rivers run cold when you approach.", "no"),
        ("Your words are met with wary eyes.", "no"),
        ("The hearthfire grows dimmer in your presence.", "no"),
        ("The fjords remember those who betray trust.", "no"),
        ("Your name is not one of honor here.", "no"),
        ("The gods watch you with narrowed eyes.", "no")
    }),
        (0, 50, new List<(string, string)>
        {
            ("A stranger walks among us. State your purpose.", "no"),
            ("Keep your hands where I can see them.", "brandish"),
            ("The winds whisper of unknown footsteps.", "wave"),
            ("Trust is earned, not given.", "no"),
            ("Your presence is noted, outsider.", "wave"),
            ("Stay your course, and we shall see your worth.", "no"),
            ("These lands are not kind to the untested.", "brandish"),
            ("Prove yourself before seeking favor.", "no"),
            ("The gods watch, even if we do not.", "wave"),
            ("Tread carefully; the ground remembers.", "no"),
            ("We have no quarrel, but no alliance either.", "wave"),
            ("Your journey begins with caution.", "no"),
            ("The mead hall is closed to unknown faces.", "no"),
            ("Speak less, observe more.", "no"),
            ("The ravens caw at your arrival.", "wave"),
            ("Do not mistake silence for acceptance.", "no"),
            ("The fjords have swallowed bolder men.", "no"),
            ("Your saga is yet unwritten.", "wave"),
            ("Even the smallest ember can ignite a blaze.", "no"),
            ("The Norns weave, but your thread is thin.", "no")
        }),
        (51, 100, new List<(string, string)>
        {
            ("You've returned. That's something.", "wave"),
            ("The village speaks your name in passing.", "smile"),
            ("Actions speak louder than words.", "no"),
            ("You've shown restraint; that's noted.", "smile"),
            ("The mead hall door creaks open for you.", "wave"),
            ("Your shadow no longer startles the children.", "smile"),
            ("Keep walking the path; it's long.", "no"),
            ("The gods test us all; you're no exception.", "wave"),
            ("Your presence is less unsettling now.", "smile"),
            ("Trust is a slow-growing tree.", "smile"),
            ("You've earned a nod, not a feast.", "wave"),
            ("Stay your course, and you might dine with us.", "smile"),
            ("The elders watch with cautious eyes.", "no"),
            ("Your deeds are whispered, not shouted.", "smile"),
            ("You've avoided disgrace; that's commendable.", "smile"),
            ("The hearth feels warmer with your presence.", "wave"),
            ("You've taken the first step; many remain.", "smile"),
            ("The wolves no longer howl at your scent.", "smile"),
            ("Your journey is acknowledged.", "wave"),
            ("The ice thaws, slowly.", "smile")
        }),
        (101, 150, new List<(string, string)>
        {
            ("Ah, a familiar face returns.", "cheer"),
            ("Your deeds have not gone unnoticed.", "clap"),
            ("The mead hall welcomes you.", "smile"),
            ("You've earned a place by the fire.", "wave"),
            ("The children speak of your tales.", "smile"),
            ("Your name is spoken with respect.", "clap"),
            ("The gods smile upon your journey.", "cheer"),
            ("You've proven your mettle.", "clap"),
            ("The village stands stronger with you.", "smile"),
            ("Your presence brings comfort.", "smile"),
            ("The ravens caw in your favor.", "cheer"),
            ("You've walked the path with honor.", "clap"),
            ("The elders nod at your approach.", "smile"),
            ("Your saga begins to take shape.", "wave"),
            ("The hearth burns brighter with you near.", "smile"),
            ("You've become one of us.", "clap"),
            ("The fjords echo your name.", "cheer"),
            ("Your strength is our strength.", "smile"),
            ("The Norns weave favorably for you.", "smile"),
            ("You've earned your place among us.", "clap")
        }),
        (151, 200, new List<(string, string)>
        {
            ("Your legend grows with each passing day.", "cheer"),
            ("The mead hall sings of your victories.", "clap"),
            ("You've become a pillar of our community.", "smile"),
            ("The gods favor your path.", "worship"),
            ("Your strength inspires us all.", "cheer"),
            ("The elders seek your counsel.", "bow"),
            ("You've earned the trust of even the wary.", "smile"),
            ("The village thrives under your watch.", "clap"),
            ("Your name is etched in our hearts.", "smile"),
            ("The ravens follow your journey.", "cheer"),
            ("You've faced trials and emerged stronger.", "clap"),
            ("The children aspire to be like you.", "smile"),
            ("Your presence brings hope.", "cheer"),
            ("The Norns weave your tale with golden thread.", "worship"),
            ("You've become a beacon in dark times.", "clap"),
            ("The fjords whisper your name.", "smile"),
            ("Your deeds are the stuff of sagas.", "cheer"),
            ("The gods walk beside you.", "worship"),
            ("You've earned our unwavering respect.", "clap"),
            ("The village stands taller with you among us.", "smile")
        }),
        (201, 250, new List<(string, string)>
        {
            ("Your name is carved into the stones of Midgard.", "worship"),
            ("The bards sing of your heroic deeds.", "clap"),
            ("You've become a living legend.", "cheer"),
            ("The gods themselves speak of you.", "worship"),
            ("Your presence is a blessing.", "smile"),
            ("The village celebrates your every return.", "cheer"),
            ("You've achieved greatness.", "clap"),
            ("The Norns have favored your destiny.", "worship"),
            ("Your strength is unmatched.", "cheer"),
            ("The children play games in your honor.", "smile"),
            ("The fjords echo with your tales.", "clap"),
            ("You've become the stuff of myths.", "worship"),
            ("The gods watch over you with pride.", "cheer"),
            ("Your deeds will never be forgotten.", "clap"),
            ("The village owes you a debt of gratitude.", "smile"),
            ("You've brought prosperity to our lands.", "cheer"),
            ("The ravens soar at your command.", "worship"),
            ("Your legend will outlive us all.", "clap"),
            ("The mead hall raises a toast to you.", "cheer"),
            ("You've become the heart of Midgard.", "smile")
        }),
        (251, 300, new List<(string, string)>
        {
            ("You are the stuff of legends.", "worship"),
            ("The gods envy your valor.", "cheer"),
            ("Your tale is told across all realms.", "clap"),
            ("You've transcended mortality.", "worship"),
            ("The stars shine brighter in your honor.", "cheer"),
            ("The Norns have woven your saga into eternity.", "worship"),
            ("Your name is synonymous with heroism.", "clap"),
            ("The mead hall bears your name.", "cheer"),
            ("You've become a deity among mortals.", "worship"),
            ("The ravens caw your praises.", "clap"),
            ("Your deeds are etched into the fabric of time.", "worship"),
            ("The village worships your legacy.", "cheer"),
            ("You've achieved the impossible.", "clap"),
            ("The gods bow to your greatness.", "worship"),
            ("Your legend inspires generations.", "cheer"),
            ("The fjords sing your name.", "clap"),
            ("You've become the eternal flame of Midgard.", "worship"),
            ("Your story is the heartbeat of our people.", "cheer"),
            ("The world is forever changed by your actions.", "clap"),
            ("You are the pinnacle of heroism.", "worship")
        })
    };

        private static List<(int min, int max, List<(string dialogue, string emote)> dialogues)> hiberniaDialogues =
    new List<(int, int, List<(string, string)>)>
{
        (-100, -49, new List<(string, string)>
    {
        ("The forest shuns your footsteps.", "no"),
        ("The spirits turn their gaze away.", "no"),
        ("Your name is a shadow on the glens.", "no"),
        ("The druids will not speak of you.", "no"),
        ("The river refuses to carry your story.", "no"),
        ("The children hide when you pass.", "stench"),
        ("The sidhe whisper curses in the wind.", "no"),
        ("The hearthfire flickers at your presence.", "no"),
        ("Your deeds are bitter roots in this soil.", "no"),
        ("The mists curl away from your breath.", "no"),
        ("The glens grow silent when you enter.", "no"),
        ("The stones are cold beneath your feet.", "no"),
        ("The spirits of Hibernia weep at your name.", "no"),
        ("The woods hold no welcome for you.", "no"),
        ("Your path has turned to darkness.", "no"),
        ("The rivers run cold at your passing.", "no"),
        ("The druids see no honor in your ways.", "no"),
        ("The sidhe turn their faces from you.", "no"),
        ("You are a blight upon this land.", "no"),
        ("The spirits speak of you with sorrow.", "no")
    }),
    (-50, -1, new List<(string, string)>
    {
        ("The forest grows quiet at your passing.", "no"),
        ("The druids watch you with wary eyes.", "no"),
        ("The glens remember your misdeeds.", "no"),
        ("Your steps disturb the peace of the woods.", "no"),
        ("The children watch from behind the trees.", "no"),
        ("The hearthfire dims when you draw near.", "no"),
        ("Your name is spoken in caution, not praise.", "no"),
        ("The spirits whisper of your missteps.", "no"),
        ("The sidhe turn their gaze away.", "no"),
        ("The river slows at your shadow.", "no"),
        ("The glens do not forget.", "no"),
        ("The woods hold their breath around you.", "no"),
        ("The druids will not offer counsel to you.", "no"),
        ("The mists seem colder where you tread.", "no"),
        ("The forest is patient, but it sees all.", "no"),
        ("Your presence carries a weight of doubt.", "no"),
        ("The stones remember the path you choose.", "no"),
        ("The rivers murmur of your deeds.", "no"),
        ("The spirits sigh when you pass.", "no"),
        ("Trust is a seed you have yet to plant.", "no")
    }),
    (0, 50, new List<(string, string)>
    {
        ("The mists greet you, wanderer.", "wave"),
        ("Who steps softly in Hibernia’s glades?", "smile"),
        ("The glens whisper with ancient voices.", "wave"),
        ("You are a guest here, for now.", "wave"),
        ("The spirits watch your every step.", "no"),
        ("The forest tests the heart of every soul.", "brandish"),
        ("You are an outsider in these sacred lands.", "no"),
        ("Friend or foe? The woods will decide.", "no"),
        ("The stones of Hibernia remember all.", "smile"),
        ("May the spirits guide you if you prove true.", "smile"),
        ("Who comes seeking the old ways?", "wave"),
        ("The druids speak in riddles to newcomers.", "no"),
        ("The river flows slowly around you.", "wave"),
        ("Tread lightly, for the spirits do not forget.", "no"),
        ("The sidhe watch with curious eyes.", "no"),
        ("Find your path among the roots and stones.", "brandish"),
        ("Kindness is remembered, as are slights.", "smile"),
        ("The forest holds no mercy for the careless.", "no"),
        ("Your name is yet unknown to the glens.", "no"),
        ("Let your deeds earn your welcome.", "smile")
    }),
    (51, 100, new List<(string, string)>
    {
        ("The forest no longer hides from you.", "wave"),
        ("Your name is spoken in passing among the druids.", "smile"),
        ("Your steps disturb the glens less each day.", "no"),
        ("You’ve shown respect for the old ways.", "smile"),
        ("The hearthfire warms for those who try.", "wave"),
        ("The river’s song knows your name now.", "smile"),
        ("You walk the paths with care.", "no"),
        ("The spirits murmur of your presence.", "wave"),
        ("You are known to the stones, though faintly.", "smile"),
        ("Patience is a virtue here in Hibernia.", "smile"),
        ("You’ve earned a seat, if not yet a story.", "wave"),
        ("The woods no longer turn you away.", "smile"),
        ("The druids watch with quiet curiosity.", "smile"),
        ("The sidhe still whisper, but without scorn.", "smile"),
        ("Your journey has begun in earnest.", "wave"),
        ("The forest has taken note of you.", "no"),
        ("The rivers carry your name downstream.", "wave"),
        ("Trust grows slowly, like the oaks.", "smile"),
        ("Your presence is part of the forest’s song.", "bow"),
        ("The spirits do not turn their gaze away.", "bow")
    }),
    (101, 150, new List<(string, string)>
    {
        ("You are no longer a stranger to these glens.", "cheer"),
        ("The druids have spoken of your deeds.", "smile"),
        ("The forest bends its ear to your voice.", "smile"),
        ("You have earned a place at our fires.", "clap"),
        ("The spirits nod with quiet approval.", "wave"),
        ("The sidhe dance in the moonlight, and your name is there.", "smile"),
        ("The stones remember your kindness.", "clap"),
        ("Your path winds alongside ours.", "smile"),
        ("You walk with respect, and so earn respect.", "clap"),
        ("The rivers sing your name to the sea.", "bow"),
        ("The glens echo softly with your stories.", "clap"),
        ("Let your courage be your guide.", "smile"),
        ("The ancient oaks sway in your favor.", "smile"),
        ("Your journey brings hope to the hearth.", "clap"),
        ("Stand tall, for you are part of this land.", "clap"),
        ("The mists part to let you through.", "smile"),
        ("You are greeted as kin by some.", "wave"),
        ("The spirits smile upon your quiet deeds.", "clap"),
        ("May your path be ever green and fair.", "wave"),
        ("You’ve earned your place in the story of Hibernia.", "cheer")
    }),
    (151, 200, new List<(string, string)>
    {
        ("Your name is sung in the druid circles.", "wave"),
        ("The forest hums with your spirit.", "clap"),
        ("You’ve become a trusted friend to the land.", "smile"),
        ("The sidhe honor your steps.", "worship"),
        ("Your strength feeds the roots of this realm.", "cheer"),
        ("The druids seek your wisdom in council.", "bow"),
        ("The river’s flow carries your deeds far and wide.", "smile"),
        ("The glens know you as one of their own.", "clap"),
        ("You have faced the trials of the forest and stood strong.", "smile"),
        ("The children sing of your kindness.", "cheer"),
        ("The spirits gather around your fire.", "clap"),
        ("Your words bring peace, and your hands build hope.", "smile"),
        ("The sidhe bow their heads in greeting.", "cheer"),
        ("The ancient stones echo your footsteps.", "worship"),
        ("The mists part at your approach.", "clap"),
        ("The forest grows brighter with you in it.", "smile"),
        ("Your deeds are woven into the lore of Hibernia.", "cheer"),
        ("The rivers flow smoother in your presence.", "worship"),
        ("You’ve earned the trust of the wild.", "clap"),
        ("Hibernia stands taller for your spirit.", "smile")
    }),
    (201, 250, new List<(string, string)>
    {
        ("Your name is carved into the heartwood of the forest.", "worship"),
        ("The druids sing of your wisdom and strength.", "clap"),
        ("You have become a legend of these lands.", "cheer"),
        ("The sidhe smile upon your every step.", "worship"),
        ("The spirits dance in your honor.", "smile"),
        ("The children of the glens carry your stories.", "cheer"),
        ("Your deeds have become part of the forest’s breath.", "clap"),
        ("The rivers carry your name to the sea, and back again.", "worship"),
        ("You are a guardian of Hibernia’s soul.", "cheer"),
        ("The stones hum with your presence.", "smile"),
        ("The mists swirl in patterns of your legend.", "clap"),
        ("The sidhe sing your name beneath the moonlight.", "worship"),
        ("Your kindness ripples through every glade.", "cheer"),
        ("The forest itself seems to grow stronger for you.", "clap"),
        ("You are the promise of spring in winter’s heart.", "worship"),
        ("The druids gather to honor your deeds.", "cheer"),
        ("The rivers sparkle with your reflection.", "clap"),
        ("The spirits speak your name in every leaf.", "worship"),
        ("You are woven into the green tapestry of Hibernia.", "cheer"),
        ("May your story never fade from these lands.", "smile")
    }),
    (251, 300, new List<(string, string)>
    {
        ("You are a living legend of Hibernia.", "worship"),
        ("The druids sing your name to the stars.", "cheer"),
        ("Your deeds echo in the stones of time.", "clap"),
        ("The sidhe dance at your passing.", "worship"),
        ("The forest breathes your name with every breeze.", "cheer"),
        ("The spirits of the land bow in your honor.", "worship"),
        ("Your tale is told in every hearth and glade.", "clap"),
        ("You are the song of the rivers and the heart of the glens.", "cheer"),
        ("The mists part to reveal your greatness.", "worship"),
        ("The children of Hibernia dream of your courage.", "clap"),
        ("The sidhe whisper your story to the moon.", "worship"),
        ("You have become the green heart of this realm.", "cheer"),
        ("The rivers and the roots know your name.", "clap"),
        ("You are the light of Hibernia’s dawn.", "worship"),
        ("The forest grows stronger with your every breath.", "cheer"),
        ("The spirits sing of your endless kindness.", "clap"),
        ("Your legend is written in the language of leaves.", "worship"),
        ("The glens themselves stand in silent tribute.", "cheer"),
        ("You are the spirit of Hibernia made flesh.", "clap"),
        ("May your name be sung in the mists forever.", "worship")
    })
};

        public static List<(string dialogue, string emote)> GetAlbionDialogues(int reputation)
        {
            foreach (var tier in albionDialogues)
            {
                if (reputation >= tier.min && reputation <= tier.max)
                {
                    return tier.dialogues;
                }
            }
            return new List<(string, string)> { ("I know not how to greet thee.", "no") };
        }
        public static List<(string dialogue, string emote)> GetMidgardDialogues(int reputation)
        {
            foreach (var tier in midgardDialogues)
            {
                if (reputation >= tier.min && reputation <= tier.max)
                {
                    return tier.dialogues;
                }
            }
            return new List<(string, string)> { ("I know not how to greet thee.", "no") };
        }
        public static List<(string dialogue, string emote)> GetHiberniaDialogues(int reputation)
        {
            foreach (var tier in hiberniaDialogues)
            {
                if (reputation >= tier.min && reputation <= tier.max)
                {
                    return tier.dialogues;
                }
            }
            return new List<(string, string)> { ("I know not how to greet thee.", "no") };
        }
    }

}