using DOL.Database;
using DOL.Database.UniqueID;
using DOL.GS.API;
using DOL.GS.API.Routes;
using DOL.GS.PacketHandler.Client.v168;
using JWT.Builder;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Dynamic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using static System.Runtime.InteropServices.JavaScript.JSType;

namespace DOL.GS
{
    [APIRoute(APIMethod.POST, "/internal/loadtestauth", "internal auth")]
    public class InternalLoadTestCreateAccounts : InGameRouteHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        private static readonly GameLocation[] LoadTestWizardLocations =
        {
            new("Load Test Wizard Spawn 1", 239, 464635, 653207, 1652),
            new("Load Test Wizard Spawn 2", 239, 307726, 654889, 2769),
            new("Load Test Wizard Spawn 3", 239, 574920, 373045, 5178),
            new("Load Test Wizard Spawn 4", 239, 564859, 515629, 2259),
            new("Load Test Wizard Spawn 5", 239, 431551, 391305, 4576),
            new("Load Test Wizard Spawn 6", 239, 410749, 707507, 1647),
            new("Load Test Wizard Spawn 7", 239, 406183, 680329, 5048),
            new("Load Test Wizard Spawn 8", 239, 580017, 587829, 2141),
            new("Load Test Wizard Spawn 9", 239, 579207, 402490, 4978),
            new("Load Test Wizard Spawn 10", 239, 552040, 512025, 2911),
            new("Load Test Wizard Spawn 11", 239, 558376, 495141, 2568),
            new("Load Test Wizard Spawn 12", 239, 620108, 296363, 2912),
            new("Load Test Wizard Spawn 13", 239, 340787, 678258, 2856),
            new("Load Test Wizard Spawn 14", 239, 589976, 602663, 2382),
            new("Load Test Wizard Spawn 15", 239, 430179, 400681, 3866),
            new("Load Test Wizard Spawn 16", 239, 580304, 527287, 2328),
            new("Load Test Wizard Spawn 17", 239, 449768, 671341, 1930),
            new("Load Test Wizard Spawn 18", 239, 406091, 663743, 6327),
            new("Load Test Wizard Spawn 19", 239, 591605, 524568, 2068),
            new("Load Test Wizard Spawn 20", 239, 493032, 443937, 5176),
            new("Load Test Wizard Spawn 21", 239, 439849, 674799, 1900),
            new("Load Test Wizard Spawn 22", 239, 508480, 594684, 3391),
            new("Load Test Wizard Spawn 23", 239, 580637, 534942, 2180),
            new("Load Test Wizard Spawn 24", 239, 515569, 356917, 2855),
            new("Load Test Wizard Spawn 25", 239, 389121, 655488, 6123),
            new("Load Test Wizard Spawn 26", 239, 528536, 345521, 3780),
            new("Load Test Wizard Spawn 27", 239, 586658, 475244, 3035),
            new("Load Test Wizard Spawn 28", 239, 395095, 670105, 5234),
            new("Load Test Wizard Spawn 29", 239, 422287, 406691, 7106),
            new("Load Test Wizard Spawn 30", 239, 409205, 686171, 5480),
            new("Load Test Wizard Spawn 31", 239, 513696, 601981, 2170),
            new("Load Test Wizard Spawn 32", 239, 502799, 361931, 4198),
            new("Load Test Wizard Spawn 33", 239, 471262, 376415, 5400),
            new("Load Test Wizard Spawn 34", 239, 594477, 471824, 3319),
            new("Load Test Wizard Spawn 35", 239, 589631, 537576, 2745),
            new("Load Test Wizard Spawn 36", 239, 581594, 507723, 2903),
            new("Load Test Wizard Spawn 37", 239, 533033, 613597, 1904),
            new("Load Test Wizard Spawn 38", 239, 619871, 468717, 3056),
            new("Load Test Wizard Spawn 39", 239, 311131, 680788, 2696),
            new("Load Test Wizard Spawn 40", 239, 561362, 572078, 2313),
            new("Load Test Wizard Spawn 41", 239, 501795, 584944, 2338),
            new("Load Test Wizard Spawn 42", 239, 602240, 408229, 3277),
            new("Load Test Wizard Spawn 43", 239, 335460, 654435, 3263),
            new("Load Test Wizard Spawn 44", 239, 382926, 682599, 6772),
            new("Load Test Wizard Spawn 45", 239, 485487, 635229, 2045),
            new("Load Test Wizard Spawn 46", 239, 575369, 366129, 4850),
            new("Load Test Wizard Spawn 47", 239, 559157, 510918, 2541),
            new("Load Test Wizard Spawn 48", 239, 445312, 624994, 1652),
            new("Load Test Wizard Spawn 49", 239, 584364, 571767, 2559),
            new("Load Test Wizard Spawn 50", 239, 637481, 300471, 3516),
            new("Load Test Wizard Spawn 51", 239, 492222, 590259, 1800),
            new("Load Test Wizard Spawn 52", 239, 516364, 614631, 1784),
            new("Load Test Wizard Spawn 53", 239, 506420, 481148, 2759),
            new("Load Test Wizard Spawn 54", 239, 560252, 350568, 3115),
            new("Load Test Wizard Spawn 55", 239, 302668, 640621, 2720),
            new("Load Test Wizard Spawn 56", 239, 601067, 451680, 2766),
            new("Load Test Wizard Spawn 57", 239, 600277, 508969, 2136),
            new("Load Test Wizard Spawn 58", 239, 470176, 645780, 1877),
            new("Load Test Wizard Spawn 59", 239, 394705, 746394, 511),
            new("Load Test Wizard Spawn 60", 239, 590770, 356847, 6232),
            new("Load Test Wizard Spawn 61", 239, 469950, 403663, 6103),
            new("Load Test Wizard Spawn 62", 239, 472392, 631907, 1722),
            new("Load Test Wizard Spawn 63", 239, 300491, 670095, 2660),
            new("Load Test Wizard Spawn 64", 239, 517705, 383218, 7864),
            new("Load Test Wizard Spawn 65", 239, 408395, 733717, 491),
            new("Load Test Wizard Spawn 66", 239, 464829, 629497, 1571),
            new("Load Test Wizard Spawn 67", 239, 653091, 345620, 5024),
            new("Load Test Wizard Spawn 68", 239, 508215, 323348, 4464),
            new("Load Test Wizard Spawn 69", 239, 396647, 650873, 5689),
            new("Load Test Wizard Spawn 70", 239, 436743, 668528, 3167),
            new("Load Test Wizard Spawn 71", 239, 570056, 566627, 2232),
            new("Load Test Wizard Spawn 72", 239, 510034, 466518, 2464),
            new("Load Test Wizard Spawn 73", 239, 424678, 624871, 3594),
            new("Load Test Wizard Spawn 74", 239, 504920, 307770, 6825),
            new("Load Test Wizard Spawn 75", 239, 454600, 647605, 2144),
            new("Load Test Wizard Spawn 76", 239, 529579, 588456, 1790),
            new("Load Test Wizard Spawn 77", 239, 426982, 379463, 7324),
            new("Load Test Wizard Spawn 78", 239, 475109, 654814, 2067),
            new("Load Test Wizard Spawn 79", 239, 518646, 469724, 2306),
            new("Load Test Wizard Spawn 80", 239, 584806, 552187, 2824),
            new("Load Test Wizard Spawn 81", 239, 538607, 452633, 2173),
            new("Load Test Wizard Spawn 82", 239, 591333, 391080, 5252),
            new("Load Test Wizard Spawn 83", 239, 430507, 410060, 4221),
            new("Load Test Wizard Spawn 84", 239, 421905, 640683, 4430),
            new("Load Test Wizard Spawn 85", 239, 587018, 559560, 3061),
            new("Load Test Wizard Spawn 86", 239, 544612, 308443, 4697),
            new("Load Test Wizard Spawn 87", 239, 463737, 640404, 1651),
            new("Load Test Wizard Spawn 88", 239, 620111, 434600, 3143),
            new("Load Test Wizard Spawn 89", 239, 456652, 627213, 1544),
            new("Load Test Wizard Spawn 90", 239, 330287, 685035, 2704),
            new("Load Test Wizard Spawn 91", 239, 584923, 396240, 4171),
            new("Load Test Wizard Spawn 92", 239, 388183, 753121, 255),
            new("Load Test Wizard Spawn 93", 239, 339461, 667772, 2660),
            new("Load Test Wizard Spawn 94", 239, 577121, 396090, 6716),
            new("Load Test Wizard Spawn 95", 239, 420885, 660920, 4759),
            new("Load Test Wizard Spawn 96", 239, 530355, 479541, 2200),
            new("Load Test Wizard Spawn 97", 239, 582382, 518899, 2237),
            new("Load Test Wizard Spawn 98", 239, 517514, 305158, 5822),
            new("Load Test Wizard Spawn 99", 239, 465454, 620015, 1544),
            new("Load Test Wizard Spawn 100", 239, 372108, 665629, 6762),
            new("Load Test Wizard Spawn 101", 239, 529838, 641953, 2461),
            new("Load Test Wizard Spawn 102", 239, 626827, 468037, 4124),
            new("Load Test Wizard Spawn 103", 239, 456726, 658691, 1751),
            new("Load Test Wizard Spawn 104", 239, 604431, 517238, 2507),
            new("Load Test Wizard Spawn 105", 239, 568708, 463720, 3553),
            new("Load Test Wizard Spawn 106", 239, 572960, 522625, 2234),
            new("Load Test Wizard Spawn 107", 239, 350127, 662052, 5988),
            new("Load Test Wizard Spawn 108", 239, 554058, 562197, 2774),
            new("Load Test Wizard Spawn 109", 239, 331315, 644419, 2930),
            new("Load Test Wizard Spawn 110", 239, 620812, 369738, 5344),
            new("Load Test Wizard Spawn 111", 239, 629002, 309114, 4959),
            new("Load Test Wizard Spawn 112", 239, 407245, 756009, 395),
            new("Load Test Wizard Spawn 113", 239, 529169, 444653, 3202),
            new("Load Test Wizard Spawn 114", 239, 326172, 665207, 3117),
            new("Load Test Wizard Spawn 115", 239, 658798, 307531, 4212),
            new("Load Test Wizard Spawn 116", 239, 464347, 394746, 4625),
            new("Load Test Wizard Spawn 117", 239, 374416, 658576, 6486),
            new("Load Test Wizard Spawn 118", 239, 341071, 643049, 2893),
            new("Load Test Wizard Spawn 119", 239, 351452, 684413, 7493),
            new("Load Test Wizard Spawn 120", 239, 531165, 465121, 6358),
            new("Load Test Wizard Spawn 121", 239, 405039, 636366, 6643),
            new("Load Test Wizard Spawn 122", 239, 617120, 454913, 4129),
            new("Load Test Wizard Spawn 123", 239, 578429, 458990, 3109),
            new("Load Test Wizard Spawn 124", 239, 606962, 562725, 2043),
            new("Load Test Wizard Spawn 125", 239, 599486, 399418, 2723),
            new("Load Test Wizard Spawn 126", 239, 437889, 658280, 1840),
            new("Load Test Wizard Spawn 127", 239, 321696, 684635, 2741),
            new("Load Test Wizard Spawn 128", 239, 489264, 641187, 2645),
            new("Load Test Wizard Spawn 129", 239, 428589, 647989, 3247),
            new("Load Test Wizard Spawn 130", 239, 400551, 755781, 451),
            new("Load Test Wizard Spawn 131", 239, 380475, 665606, 5672),
            new("Load Test Wizard Spawn 132", 239, 534505, 602585, 4126),
            new("Load Test Wizard Spawn 133", 239, 552361, 339466, 2766),
            new("Load Test Wizard Spawn 134", 239, 370723, 686405, 5776),
            new("Load Test Wizard Spawn 135", 239, 521619, 316033, 4200),
            new("Load Test Wizard Spawn 136", 239, 583708, 408005, 4630),
            new("Load Test Wizard Spawn 137", 239, 295227, 661770, 2701),
            new("Load Test Wizard Spawn 138", 239, 500787, 451419, 2264),
            new("Load Test Wizard Spawn 139", 239, 440070, 424137, 5431),
            new("Load Test Wizard Spawn 140", 239, 577628, 472587, 3199),
            new("Load Test Wizard Spawn 141", 239, 649330, 331711, 4200),
            new("Load Test Wizard Spawn 142", 239, 573108, 411149, 4575),
            new("Load Test Wizard Spawn 143", 239, 522444, 616534, 2418),
            new("Load Test Wizard Spawn 144", 239, 432653, 416241, 5303),
            new("Load Test Wizard Spawn 145", 239, 518830, 605421, 1868),
            new("Load Test Wizard Spawn 146", 239, 627842, 445413, 3380),
            new("Load Test Wizard Spawn 147", 239, 597512, 590442, 2227),
            new("Load Test Wizard Spawn 148", 239, 434306, 385810, 4792),
            new("Load Test Wizard Spawn 149", 239, 558832, 545244, 2551),
            new("Load Test Wizard Spawn 150", 239, 592371, 451721, 4939),
            new("Load Test Wizard Spawn 151", 239, 425202, 413690, 6552),
            new("Load Test Wizard Spawn 152", 239, 555495, 323982, 3684),
            new("Load Test Wizard Spawn 153", 239, 537969, 630811, 1812),
            new("Load Test Wizard Spawn 154", 239, 522575, 638543, 1805),
            new("Load Test Wizard Spawn 155", 239, 559803, 335138, 4033),
            new("Load Test Wizard Spawn 156", 239, 635696, 310997, 3656),
            new("Load Test Wizard Spawn 157", 239, 526130, 473524, 2236),
            new("Load Test Wizard Spawn 158", 239, 385786, 741283, 277),
            new("Load Test Wizard Spawn 159", 239, 502448, 396846, 6153),
            new("Load Test Wizard Spawn 160", 239, 619210, 391421, 4291),
            new("Load Test Wizard Spawn 161", 239, 609368, 305079, 2948),
            new("Load Test Wizard Spawn 162", 239, 613103, 428236, 4699),
            new("Load Test Wizard Spawn 163", 239, 596319, 360257, 4387),
            new("Load Test Wizard Spawn 164", 239, 508412, 606524, 3044),
            new("Load Test Wizard Spawn 165", 239, 552200, 333220, 2752),
            new("Load Test Wizard Spawn 166", 239, 535119, 334466, 3290),
            new("Load Test Wizard Spawn 167", 239, 545144, 445228, 2018),
            new("Load Test Wizard Spawn 168", 239, 529093, 310892, 4128),
            new("Load Test Wizard Spawn 169", 239, 515516, 496653, 3352),
            new("Load Test Wizard Spawn 170", 239, 451157, 420147, 5105),
            new("Load Test Wizard Spawn 171", 239, 570273, 428715, 3348),
            new("Load Test Wizard Spawn 172", 239, 548583, 327165, 2330),
            new("Load Test Wizard Spawn 173", 239, 586225, 420347, 4496),
            new("Load Test Wizard Spawn 174", 239, 495562, 408264, 6864),
            new("Load Test Wizard Spawn 175", 239, 523014, 392402, 7058),
            new("Load Test Wizard Spawn 176", 239, 609751, 475752, 3796),
            new("Load Test Wizard Spawn 177", 239, 365414, 737843, 259),
            new("Load Test Wizard Spawn 178", 239, 312263, 670706, 2952),
            new("Load Test Wizard Spawn 179", 239, 520930, 590262, 2556),
            new("Load Test Wizard Spawn 180", 239, 465842, 413973, 4987),
            new("Load Test Wizard Spawn 181", 239, 623644, 422001, 3997),
            new("Load Test Wizard Spawn 182", 239, 523397, 625615, 4300),
            new("Load Test Wizard Spawn 183", 239, 519481, 459237, 1984),
            new("Load Test Wizard Spawn 184", 239, 332982, 667519, 2660),
            new("Load Test Wizard Spawn 185", 239, 497705, 626942, 1918),
            new("Load Test Wizard Spawn 186", 239, 552516, 589414, 2357),
            new("Load Test Wizard Spawn 187", 239, 433792, 617555, 3077),
            new("Load Test Wizard Spawn 188", 239, 473099, 619144, 1776),
            new("Load Test Wizard Spawn 189", 239, 532751, 414385, 6906),
            new("Load Test Wizard Spawn 190", 239, 509535, 392558, 8004),
            new("Load Test Wizard Spawn 191", 239, 573123, 546789, 2901),
            new("Load Test Wizard Spawn 192", 239, 516051, 416927, 4140),
            new("Load Test Wizard Spawn 193", 239, 569200, 531749, 2372),
            new("Load Test Wizard Spawn 194", 239, 608418, 409791, 3149),
            new("Load Test Wizard Spawn 195", 239, 565773, 581481, 2186),
            new("Load Test Wizard Spawn 196", 239, 359417, 745017, 332),
            new("Load Test Wizard Spawn 197", 239, 561010, 561307, 2355),
            new("Load Test Wizard Spawn 198", 239, 618846, 303212, 3640),
            new("Load Test Wizard Spawn 199", 239, 622867, 349131, 6100),
            new("Load Test Wizard Spawn 200", 239, 501141, 415401, 8290),
            new("Load Test Wizard Spawn 201", 239, 513958, 638406, 2416),
            new("Load Test Wizard Spawn 202", 239, 538784, 345039, 2884),
            new("Load Test Wizard Spawn 203", 239, 514947, 395805, 6711),
            new("Load Test Wizard Spawn 204", 239, 505171, 344241, 2848),
            new("Load Test Wizard Spawn 205", 239, 538971, 458862, 1511),
            new("Load Test Wizard Spawn 206", 239, 567518, 525762, 2399),
            new("Load Test Wizard Spawn 207", 239, 493142, 479205, 2661),
            new("Load Test Wizard Spawn 208", 239, 574340, 574466, 2525),
            new("Load Test Wizard Spawn 209", 239, 460703, 421615, 5858),
            new("Load Test Wizard Spawn 210", 239, 445968, 381082, 6599),
            new("Load Test Wizard Spawn 211", 239, 380182, 702157, 558),
            new("Load Test Wizard Spawn 212", 239, 355708, 720092, 411),
            new("Load Test Wizard Spawn 213", 239, 324864, 645556, 3068),
            new("Load Test Wizard Spawn 214", 239, 522291, 426492, 3896),
            new("Load Test Wizard Spawn 215", 239, 599508, 495583, 1977),
            new("Load Test Wizard Spawn 216", 239, 595657, 599755, 2051),
            new("Load Test Wizard Spawn 217", 239, 585896, 460234, 3160),
            new("Load Test Wizard Spawn 218", 239, 526420, 357189, 8320),
            new("Load Test Wizard Spawn 219", 239, 552583, 608842, 2927),
            new("Load Test Wizard Spawn 220", 239, 555035, 574217, 2218),
            new("Load Test Wizard Spawn 221", 239, 424734, 389627, 6360),
            new("Load Test Wizard Spawn 222", 239, 553589, 363747, 3419),
            new("Load Test Wizard Spawn 223", 239, 491867, 596654, 1800),
            new("Load Test Wizard Spawn 224", 239, 572027, 510770, 2192),
            new("Load Test Wizard Spawn 225", 239, 556267, 551701, 2335),
            new("Load Test Wizard Spawn 226", 239, 443897, 652602, 1591),
            new("Load Test Wizard Spawn 227", 239, 328586, 655110, 2700),
            new("Load Test Wizard Spawn 228", 239, 385823, 705132, 1637),
            new("Load Test Wizard Spawn 229", 239, 560339, 528828, 2169),
            new("Load Test Wizard Spawn 230", 239, 466463, 382804, 6014),
            new("Load Test Wizard Spawn 231", 239, 576123, 604051, 2263),
            new("Load Test Wizard Spawn 232", 239, 422444, 398873, 7068),
            new("Load Test Wizard Spawn 233", 239, 568944, 369297, 4132),
            new("Load Test Wizard Spawn 234", 239, 470649, 394021, 6488),
            new("Load Test Wizard Spawn 235", 239, 630067, 348251, 5334),
            new("Load Test Wizard Spawn 236", 239, 551483, 353771, 2756),
            new("Load Test Wizard Spawn 237", 239, 504044, 473632, 2788),
            new("Load Test Wizard Spawn 238", 239, 597529, 502926, 2443),
            new("Load Test Wizard Spawn 239", 239, 623333, 406344, 4955),
            new("Load Test Wizard Spawn 240", 239, 485773, 598549, 1622),
            new("Load Test Wizard Spawn 241", 239, 440421, 634956, 1773),
            new("Load Test Wizard Spawn 242", 239, 597998, 565406, 2334),
            new("Load Test Wizard Spawn 243", 239, 409024, 671121, 6546),
            new("Load Test Wizard Spawn 244", 239, 603003, 577489, 2528),
            new("Load Test Wizard Spawn 245", 239, 605631, 606664, 2368),
            new("Load Test Wizard Spawn 246", 239, 455859, 671511, 2223),
            new("Load Test Wizard Spawn 247", 239, 609356, 337354, 6702),
            new("Load Test Wizard Spawn 248", 239, 453023, 397300, 1789),
            new("Load Test Wizard Spawn 249", 239, 384539, 646955, 5560),
            new("Load Test Wizard Spawn 250", 239, 476344, 411411, 6611),
            new("Load Test Wizard Spawn 251", 239, 508712, 495342, 3002),
            new("Load Test Wizard Spawn 252", 239, 478946, 637456, 1800),
            new("Load Test Wizard Spawn 253", 239, 500347, 480367, 3792),
            new("Load Test Wizard Spawn 254", 239, 512027, 454195, 2958),
            new("Load Test Wizard Spawn 255", 239, 557978, 311135, 4240),
            new("Load Test Wizard Spawn 256", 239, 365544, 666093, 6006),
            new("Load Test Wizard Spawn 257", 239, 583922, 388332, 5492),
            new("Load Test Wizard Spawn 258", 239, 483417, 395832, 4516),
            new("Load Test Wizard Spawn 259", 239, 605813, 417082, 4958),
            new("Load Test Wizard Spawn 260", 239, 544805, 477944, 2606),
            new("Load Test Wizard Spawn 261", 239, 524393, 489600, 2537),
            new("Load Test Wizard Spawn 262", 239, 445755, 661075, 1629),
            new("Load Test Wizard Spawn 263", 239, 501650, 430387, 3826),
            new("Load Test Wizard Spawn 264", 239, 612328, 435847, 2862),
            new("Load Test Wizard Spawn 265", 239, 531709, 632563, 1800),
            new("Load Test Wizard Spawn 266", 239, 602457, 531637, 2963),
            new("Load Test Wizard Spawn 267", 239, 545317, 591482, 1828),
            new("Load Test Wizard Spawn 268", 239, 578468, 493909, 2552),
            new("Load Test Wizard Spawn 269", 239, 519661, 347934, 2908),
            new("Load Test Wizard Spawn 270", 239, 593005, 513749, 2456),
            new("Load Test Wizard Spawn 271", 239, 582257, 365959, 5317),
            new("Load Test Wizard Spawn 272", 239, 646251, 342203, 4717),
            new("Load Test Wizard Spawn 273", 239, 503428, 355619, 5086),
            new("Load Test Wizard Spawn 274", 239, 536264, 407523, 5691),
            new("Load Test Wizard Spawn 275", 239, 511044, 623080, 1766),
            new("Load Test Wizard Spawn 276", 239, 383227, 658190, 6878),
            new("Load Test Wizard Spawn 277", 239, 358643, 737201, 509),
            new("Load Test Wizard Spawn 278", 239, 561203, 503373, 2440),
            new("Load Test Wizard Spawn 279", 239, 582895, 605487, 2131),
            new("Load Test Wizard Spawn 280", 239, 520440, 434241, 7295),
            new("Load Test Wizard Spawn 281", 239, 558518, 341218, 4067),
            new("Load Test Wizard Spawn 282", 239, 514103, 402999, 5221),
            new("Load Test Wizard Spawn 283", 239, 655193, 293486, 4879),
            new("Load Test Wizard Spawn 284", 239, 494880, 493390, 1070),
            new("Load Test Wizard Spawn 285", 239, 471675, 663339, 1592),
            new("Load Test Wizard Spawn 286", 239, 408094, 652722, 4959),
            new("Load Test Wizard Spawn 287", 239, 592589, 545759, 2687),
            new("Load Test Wizard Spawn 288", 239, 575277, 452522, 3006),
            new("Load Test Wizard Spawn 289", 239, 465013, 428328, 7933),
            new("Load Test Wizard Spawn 290", 239, 573110, 504484, 2199),
            new("Load Test Wizard Spawn 291", 239, 393574, 734367, 405),
            new("Load Test Wizard Spawn 292", 239, 488209, 413463, 8804),
            new("Load Test Wizard Spawn 293", 239, 600961, 537849, 2701),
            new("Load Test Wizard Spawn 294", 239, 601196, 327591, 4769),
            new("Load Test Wizard Spawn 295", 239, 314891, 647611, 2912),
            new("Load Test Wizard Spawn 296", 239, 413212, 643715, 7326),
            new("Load Test Wizard Spawn 297", 239, 607747, 329718, 4200),
            new("Load Test Wizard Spawn 298", 239, 582581, 543032, 2417),
            new("Load Test Wizard Spawn 299", 239, 560839, 594953, 2523),
            new("Load Test Wizard Spawn 300", 239, 537990, 621355, 1788),
            new("Load Test Wizard Spawn 301", 239, 520877, 354003, 3940),
            new("Load Test Wizard Spawn 302", 239, 551699, 488998, 2200),
            new("Load Test Wizard Spawn 303", 239, 520262, 341713, 5663),
            new("Load Test Wizard Spawn 304", 239, 571101, 538272, 2176),
            new("Load Test Wizard Spawn 305", 239, 456478, 640543, 1595),
            new("Load Test Wizard Spawn 306", 239, 658462, 330868, 4430),
            new("Load Test Wizard Spawn 307", 239, 371634, 671849, 6023),
            new("Load Test Wizard Spawn 308", 239, 599638, 466462, 2977),
            new("Load Test Wizard Spawn 309", 239, 604576, 462630, 2869),
            new("Load Test Wizard Spawn 310", 239, 567887, 605420, 2508),
            new("Load Test Wizard Spawn 311", 239, 527039, 453215, 2200),
            new("Load Test Wizard Spawn 312", 239, 607888, 598637, 2184),
            new("Load Test Wizard Spawn 313", 239, 588590, 596692, 2380),
            new("Load Test Wizard Spawn 314", 239, 549398, 345600, 4198),
            new("Load Test Wizard Spawn 315", 239, 430187, 663719, 1696),
            new("Load Test Wizard Spawn 316", 239, 602297, 430158, 4686),
            new("Load Test Wizard Spawn 317", 239, 624392, 339722, 3924),
            new("Load Test Wizard Spawn 318", 239, 437058, 651577, 2468),
            new("Load Test Wizard Spawn 319", 239, 513508, 460497, 1556),
            new("Load Test Wizard Spawn 320", 239, 630622, 342163, 4200),
            new("Load Test Wizard Spawn 321", 239, 510444, 333265, 4413),
            new("Load Test Wizard Spawn 322", 239, 591531, 564367, 2443),
            new("Load Test Wizard Spawn 323", 239, 315706, 676699, 2720),
            new("Load Test Wizard Spawn 324", 239, 411579, 659968, 5731),
            new("Load Test Wizard Spawn 325", 239, 489340, 437803, 5126),
            new("Load Test Wizard Spawn 326", 239, 583965, 500457, 2301),
            new("Load Test Wizard Spawn 327", 239, 495566, 612179, 1800),
            new("Load Test Wizard Spawn 328", 239, 501705, 489221, 2414),
            new("Load Test Wizard Spawn 329", 239, 493181, 621878, 1938),
            new("Load Test Wizard Spawn 330", 239, 504439, 421208, 6735),
            new("Load Test Wizard Spawn 331", 239, 586057, 433025, 3020),
            new("Load Test Wizard Spawn 332", 239, 553029, 315454, 3845),
            new("Load Test Wizard Spawn 333", 239, 609867, 399785, 5092),
            new("Load Test Wizard Spawn 334", 239, 457125, 403031, 1789),
            new("Load Test Wizard Spawn 335", 239, 591197, 494172, 2302),
            new("Load Test Wizard Spawn 336", 239, 401134, 686595, 5703),
            new("Load Test Wizard Spawn 337", 239, 510469, 410094, 4164),
            new("Load Test Wizard Spawn 338", 239, 571957, 403181, 4966),
            new("Load Test Wizard Spawn 339", 239, 616787, 462947, 3167),
            new("Load Test Wizard Spawn 340", 239, 570856, 445225, 3080),
            new("Load Test Wizard Spawn 341", 239, 540457, 355043, 3906),
            new("Load Test Wizard Spawn 342", 239, 560453, 364220, 2980),
            new("Load Test Wizard Spawn 343", 239, 582750, 563941, 2346),
            new("Load Test Wizard Spawn 344", 239, 530971, 399222, 9123),
            new("Load Test Wizard Spawn 345", 239, 540574, 586992, 2596),
            new("Load Test Wizard Spawn 346", 239, 455652, 633927, 1736),
            new("Load Test Wizard Spawn 347", 239, 503050, 619967, 2158),
            new("Load Test Wizard Spawn 348", 239, 442990, 642449, 2268),
            new("Load Test Wizard Spawn 349", 239, 502832, 591320, 2070),
            new("Load Test Wizard Spawn 350", 239, 489336, 486573, 898),
            new("Load Test Wizard Spawn 351", 239, 444666, 414304, 1789),
            new("Load Test Wizard Spawn 352", 239, 543779, 607573, 2620),
            new("Load Test Wizard Spawn 353", 239, 319779, 640544, 2747),
            new("Load Test Wizard Spawn 354", 239, 296047, 679242, 2867),
            new("Load Test Wizard Spawn 355", 239, 495793, 584953, 1936),
            new("Load Test Wizard Spawn 356", 239, 623296, 397668, 4826),
            new("Load Test Wizard Spawn 357", 239, 544074, 340640, 3153),
            new("Load Test Wizard Spawn 358", 239, 536869, 314610, 2890),
            new("Load Test Wizard Spawn 359", 239, 441001, 619394, 1722),
            new("Load Test Wizard Spawn 360", 239, 387205, 674652, 6559),
            new("Load Test Wizard Spawn 361", 239, 606740, 572071, 2215),
            new("Load Test Wizard Spawn 362", 239, 524975, 598870, 1800),
            new("Load Test Wizard Spawn 363", 239, 642045, 337563, 4937),
            new("Load Test Wizard Spawn 364", 239, 596893, 414716, 5110),
            new("Load Test Wizard Spawn 365", 239, 595854, 445639, 3016),
            new("Load Test Wizard Spawn 366", 239, 342789, 660996, 2864),
            new("Load Test Wizard Spawn 367", 239, 583790, 466517, 3112),
            new("Load Test Wizard Spawn 368", 239, 580114, 429227, 3296),
            new("Load Test Wizard Spawn 369", 239, 571303, 357251, 4876),
            new("Load Test Wizard Spawn 370", 239, 438546, 625927, 2348),
            new("Load Test Wizard Spawn 371", 239, 540643, 400176, 9169),
            new("Load Test Wizard Spawn 372", 239, 511851, 347592, 6053),
            new("Load Test Wizard Spawn 373", 239, 471173, 625164, 1557),
            new("Load Test Wizard Spawn 374", 239, 463446, 646952, 1756),
            new("Load Test Wizard Spawn 375", 239, 494234, 414137, 8390),
            new("Load Test Wizard Spawn 376", 239, 510962, 381812, 7992),
            new("Load Test Wizard Spawn 377", 239, 423915, 672603, 4691),
            new("Load Test Wizard Spawn 378", 239, 413737, 666572, 8209),
            new("Load Test Wizard Spawn 379", 239, 393999, 755760, 200),
            new("Load Test Wizard Spawn 380", 239, 581803, 450747, 3050),
            new("Load Test Wizard Spawn 381", 239, 431732, 627025, 3205),
            new("Load Test Wizard Spawn 382", 239, 603573, 292537, 4607),
            new("Load Test Wizard Spawn 383", 239, 624554, 325664, 4039),
            new("Load Test Wizard Spawn 384", 239, 592223, 372221, 5577),
            new("Load Test Wizard Spawn 385", 239, 610421, 344772, 5485),
            new("Load Test Wizard Spawn 386", 239, 542816, 321510, 3756),
            new("Load Test Wizard Spawn 387", 239, 498478, 463779, 1919),
            new("Load Test Wizard Spawn 388", 239, 621809, 446383, 3611),
            new("Load Test Wizard Spawn 389", 239, 617138, 375354, 4555),
            new("Load Test Wizard Spawn 390", 239, 645604, 315123, 3905),
            new("Load Test Wizard Spawn 391", 239, 317029, 664130, 2735),
            new("Load Test Wizard Spawn 392", 239, 395176, 690100, 6813),
            new("Load Test Wizard Spawn 393", 239, 619357, 315713, 3906),
            new("Load Test Wizard Spawn 394", 239, 516908, 621123, 2091),
            new("Load Test Wizard Spawn 395", 239, 572275, 552884, 2745),
            new("Load Test Wizard Spawn 396", 239, 578323, 569613, 2440),
            new("Load Test Wizard Spawn 397", 239, 595036, 458675, 3140),
            new("Load Test Wizard Spawn 398", 239, 534804, 350455, 7235),
            new("Load Test Wizard Spawn 399", 239, 487214, 609144, 1694),
            new("Load Test Wizard Spawn 400", 239, 543573, 635792, 1805),
            new("Load Test Wizard Spawn 401", 239, 379745, 651736, 5736),
            new("Load Test Wizard Spawn 402", 239, 512325, 629893, 3829),
            new("Load Test Wizard Spawn 403", 239, 441344, 402064, 1789),
            new("Load Test Wizard Spawn 404", 239, 539152, 594019, 1800),
            new("Load Test Wizard Spawn 405", 239, 592562, 402325, 5460),
            new("Load Test Wizard Spawn 406", 239, 573450, 467745, 3045),
            new("Load Test Wizard Spawn 407", 239, 525785, 335135, 5058),
            new("Load Test Wizard Spawn 408", 239, 562097, 488461, 2175),
            new("Load Test Wizard Spawn 409", 239, 605521, 444449, 2777),
            new("Load Test Wizard Spawn 410", 239, 624146, 412800, 4775),
            new("Load Test Wizard Spawn 411", 239, 516070, 594618, 1800),
            new("Load Test Wizard Spawn 412", 239, 509576, 586623, 1891),
            new("Load Test Wizard Spawn 413", 239, 531916, 620420, 1801),
            new("Load Test Wizard Spawn 414", 239, 536636, 637340, 2032),
            new("Load Test Wizard Spawn 415", 239, 509837, 339971, 4725),
            new("Load Test Wizard Spawn 416", 239, 377228, 726010, 299),
            new("Load Test Wizard Spawn 417", 239, 437489, 378985, 6120),
            new("Load Test Wizard Spawn 418", 239, 641140, 347850, 4676),
            new("Load Test Wizard Spawn 419", 239, 589796, 410696, 4180),
            new("Load Test Wizard Spawn 420", 239, 364395, 658583, 5887),
            new("Load Test Wizard Spawn 421", 239, 510033, 474816, 2429),
            new("Load Test Wizard Spawn 422", 239, 496410, 486279, 2241),
            new("Load Test Wizard Spawn 423", 239, 412174, 677453, 7245),
            new("Load Test Wizard Spawn 424", 239, 471959, 388020, 6134),
            new("Load Test Wizard Spawn 425", 239, 617379, 400549, 4939),
            new("Load Test Wizard Spawn 426", 239, 499215, 602199, 1784),
            new("Load Test Wizard Spawn 427", 239, 589991, 590765, 2261),
            new("Load Test Wizard Spawn 428", 239, 454809, 383896, 4085),
            new("Load Test Wizard Spawn 429", 239, 389533, 667744, 6040),
            new("Load Test Wizard Spawn 430", 239, 627369, 451799, 2983),
            new("Load Test Wizard Spawn 431", 239, 446868, 634001, 1544),
            new("Load Test Wizard Spawn 432", 239, 299919, 657349, 2704),
            new("Load Test Wizard Spawn 433", 239, 406555, 744001, 742),
            new("Load Test Wizard Spawn 434", 239, 537727, 494190, 3170),
            new("Load Test Wizard Spawn 435", 239, 623958, 363349, 5101),
            new("Load Test Wizard Spawn 436", 239, 623581, 460263, 3161),
            new("Load Test Wizard Spawn 437", 239, 570945, 389285, 4024),
            new("Load Test Wizard Spawn 438", 239, 488015, 493508, 1142),
            new("Load Test Wizard Spawn 439", 239, 521307, 584152, 3333),
            new("Load Test Wizard Spawn 440", 239, 601129, 379326, 5887),
            new("Load Test Wizard Spawn 441", 239, 617377, 352692, 4280),
            new("Load Test Wizard Spawn 442", 239, 595037, 533615, 2612),
            new("Load Test Wizard Spawn 443", 239, 322236, 660632, 3151),
            new("Load Test Wizard Spawn 444", 239, 381175, 712281, 336),
            new("Load Test Wizard Spawn 445", 239, 608852, 361125, 4568),
            new("Load Test Wizard Spawn 446", 239, 394469, 662960, 5627),
            new("Load Test Wizard Spawn 447", 239, 496432, 401080, 3905),
            new("Load Test Wizard Spawn 448", 239, 319686, 669568, 2856),
            new("Load Test Wizard Spawn 449", 239, 368692, 728258, 441),
            new("Load Test Wizard Spawn 450", 239, 495728, 382239, 9393),
            new("Load Test Wizard Spawn 451", 239, 541125, 485944, 4820),
            new("Load Test Wizard Spawn 452", 239, 529704, 608358, 2657),
            new("Load Test Wizard Spawn 453", 239, 415925, 650980, 4544),
            new("Load Test Wizard Spawn 454", 239, 373663, 705398, 240),
            new("Load Test Wizard Spawn 455", 239, 376676, 685488, 6038),
            new("Load Test Wizard Spawn 456", 239, 476678, 648040, 2223),
            new("Load Test Wizard Spawn 457", 239, 598071, 609400, 3117),
            new("Load Test Wizard Spawn 458", 239, 507192, 450456, 1921),
            new("Load Test Wizard Spawn 459", 239, 356801, 678061, 7197),
            new("Load Test Wizard Spawn 460", 239, 609342, 467530, 2997),
            new("Load Test Wizard Spawn 461", 239, 465740, 662126, 2052),
            new("Load Test Wizard Spawn 462", 239, 575542, 424489, 3518),
            new("Load Test Wizard Spawn 463", 239, 381721, 730815, 647),
            new("Load Test Wizard Spawn 464", 239, 455823, 415920, 3108),
            new("Load Test Wizard Spawn 465", 239, 636958, 329702, 4851),
            new("Load Test Wizard Spawn 466", 239, 533645, 326681, 3539),
            new("Load Test Wizard Spawn 467", 239, 641000, 294742, 3136),
            new("Load Test Wizard Spawn 468", 239, 372385, 742977, 415),
            new("Load Test Wizard Spawn 469", 239, 307068, 685967, 2660),
            new("Load Test Wizard Spawn 470", 239, 523463, 408702, 4204),
            new("Load Test Wizard Spawn 471", 239, 429612, 639563, 3530),
            new("Load Test Wizard Spawn 472", 239, 561324, 535089, 2446),
            new("Load Test Wizard Spawn 473", 239, 502502, 495661, 2495),
            new("Load Test Wizard Spawn 474", 239, 466286, 669677, 2188),
            new("Load Test Wizard Spawn 475", 239, 565051, 548283, 3057),
            new("Load Test Wizard Spawn 476", 239, 505471, 461321, 1554),
            new("Load Test Wizard Spawn 477", 239, 559778, 578374, 2536),
            new("Load Test Wizard Spawn 478", 239, 546769, 492437, 2056),
            new("Load Test Wizard Spawn 479", 239, 453433, 375110, 7485),
            new("Load Test Wizard Spawn 480", 239, 450334, 651980, 2004),
            new("Load Test Wizard Spawn 481", 239, 555315, 524126, 2512),
            new("Load Test Wizard Spawn 482", 239, 525230, 463115, 2008),
            new("Load Test Wizard Spawn 483", 239, 567080, 574177, 2293),
            new("Load Test Wizard Spawn 484", 239, 519911, 332490, 4331),
            new("Load Test Wizard Spawn 485", 239, 385438, 690550, 7176),
            new("Load Test Wizard Spawn 486", 239, 481063, 621368, 2026),
            new("Load Test Wizard Spawn 487", 239, 488010, 383422, 6116),
            new("Load Test Wizard Spawn 488", 239, 361198, 715717, 355),
            new("Load Test Wizard Spawn 489", 239, 523092, 445316, 3382),
            new("Load Test Wizard Spawn 490", 239, 603606, 308886, 3194),
            new("Load Test Wizard Spawn 491", 239, 627025, 302106, 3799),
            new("Load Test Wizard Spawn 492", 239, 370236, 679755, 5558),
            new("Load Test Wizard Spawn 493", 239, 543473, 626604, 1864),
            new("Load Test Wizard Spawn 494", 239, 395316, 718294, 211),
            new("Load Test Wizard Spawn 495", 239, 623991, 429431, 3008),
            new("Load Test Wizard Spawn 496", 239, 507366, 404241, 3914),
            new("Load Test Wizard Spawn 497", 239, 597003, 552001, 1953),
            new("Load Test Wizard Spawn 498", 239, 578814, 513205, 2176),
            new("Load Test Wizard Spawn 499", 239, 554047, 580362, 2263),
            new("Load Test Wizard Spawn 500", 239, 308157, 661761, 2758),
        };

        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            if (c.Request.Headers["BTAPI_KEY"] != ServerProperties.Properties.BTAPI_KEY)
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false
                });
                return;

            }

            using var reader = new StreamReader(c.Request.Body);
            var body = await reader.ReadToEndAsync();
            // As well as a bound model
            dynamic request = JsonConvert.DeserializeObject<ExpandoObject>(body);
            string username = request.username;
            username = username.ToLower();
            string password = request.password;
            long accountsCount = request.accountsCount;
            string version = "";

            if (string.IsNullOrEmpty(username) || string.IsNullOrEmpty(password))
            {
                log.Info($"API Login Attempt - invalid fields {username}");
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "Enter a username & password",
                });
                return;

            }
            if (password.Length > 20)
            {
                log.Info($"API Login Attempt - password too long");
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "Your password is too long for the game to handle!",
                });
                return;
            }
            List<char> invalidCharacters = new List<char>()
            {
                '@', '~', '%'
            };
            char invalidPasswordChar = password.ToCharArray().Where(a => invalidCharacters.Contains(a)).FirstOrDefault();
            if (invalidPasswordChar != default(char))
            {
                log.Info($"API Login Attempt - invalid character {invalidPasswordChar}");
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = $"Your password contains an invalid character '{invalidPasswordChar}'"
                });
                return;
            }

            log.Info($"Internal load testing called for {accountsCount} accounts");
            List<string> botUsernames = new();
            //Dictionary<string, string> botCharacterNamesByAccount = new(StringComparer.OrdinalIgnoreCase);

            for (int i = 1; i <= accountsCount; i++)
            {
                string botUsername = $"{username}botv{i}";
                botUsernames.Add(botUsername);
                //botCharacterNamesByAccount[botUsername] = $"{username}m{i}";
            }

            Dictionary<string, DbAccount> existingAccounts = new(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, HashSet<string>> existingCharacterNamesByAccount = new(StringComparer.OrdinalIgnoreCase);

            if (botUsernames.Count > 0)
            {
                existingAccounts = GameServer.Database
                    .SelectObjects<DbAccount>(DB.Column("Name").IsIn(botUsernames))
                    .ToDictionary(account => account.Name, StringComparer.OrdinalIgnoreCase);

                existingCharacterNamesByAccount = GameServer.Database
                    .SelectObjects<DbCoreCharacter>(DB.Column("AccountName").IsIn(botUsernames))
                    .GroupBy(character => character.AccountName, StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(
                        group => group.Key,
                        group => group.Select(character => character.Name).ToHashSet(StringComparer.OrdinalIgnoreCase),
                        StringComparer.OrdinalIgnoreCase);
            }

            bool madeNewStuff = false;
            foreach (string botUsername in botUsernames)
            { 
                log.Info($"Checking {botUsername}");
                if (!existingAccounts.TryGetValue(botUsername, out DbAccount playerAccount))
                {
                    playerAccount = new()
                    {
                        Name = botUsername,
                        Password = LoginRequestHandler.CryptPassword(password),
                        PrivLevel = 1,
                        Realm = 1,
                        CreationDate = DateTime.Now.Subtract(new TimeSpan(50, 0, 0, 0, 0, 0)),
                        DiscordID = "BlackthornSimulator",
                        Language = "EN",
                        Dirty = true
                    };
                    madeNewStuff = true;
                    GameServer.Database.AddObject(playerAccount);
                    existingAccounts[botUsername] = playerAccount;
                }
                //Make characters that are misisng
                string botCharName = botUsername;// botCharacterNamesByAccount[botUsername];

                if (!existingCharacterNamesByAccount.ContainsKey(botUsername))
                { 
                    GameLocation spawnLocation = LoadTestWizardLocations[Util.Random(LoadTestWizardLocations.Length - 1)];
                    string sql = string.Format(
                "INSERT INTO `dolcharacters`(`HasGravestone`,`GravestoneRegion`,`Constitution`,`Dexterity`,`Strength`,`Quickness`,`Intelligence`,`Piety`,`Empathy`,`Charisma`,`BountyPoints`,`RealmPoints`,`RealmLevel`,`Experience`,`MaxEndurance`,`Health`,`Mana`,`Endurance`,`Concentration`,`AccountName`,`AccountSlot`,`CreationDate`,`LastPlayed`,`Name`,`GuildID`,`Gender`,`Race`,`Level`,`Class`,`Realm`,`CreationModel`,`CurrentModel`,`Region`,`ActiveWeaponSlot`,`Xpos`,`Ypos`,`Zpos`,`BindXpos`,`BindYpos`,`BindZpos`,`BindRegion`,`BindHeading`,`BindHouseXpos`,`BindHouseYpos`,`BindHouseZpos`,`BindHouseRegion`," +
                "`BindHouseHeading`,`DeathCount`,`ConLostAtDeath`,`Direction`,`MaxSpeed`,`Copper`,`Silver`,`Gold`,`Platinum`,`Mithril`,`SerializedCraftingSkills`,`SerializedAbilities`,`SerializedSpecs`,`SerializedRealmAbilities`,`DisabledSpells`,`DisabledAbilities`,`SerializedFriendsList`,`SerializedIgnoreList`,`IsCloakHoodUp`,`IsCloakInvisible`,`IsHelmInvisible`,`SpellQueue`,`IsLevelSecondStage`,`FlagClassName`,`Advisor`,`GuildRank`,`PlayedTime`,`DeathTime`,`RespecAmountAllSkill`,`RespecAmountSingleSkill`,`RespecAmountRealmSkill`,`RespecAmountDOL`,`RespecAmountChampionSkill`,`IsLevelRespecUsed`,`RespecBought`,`SafetyFlag`," +
                "`CraftingPrimarySkill`,`CancelStyle`,`IsAnonymous`,`CustomisationStep`,`EyeSize`,`LipSize`,`EyeColor`,`HairColor`,`FaceType`,`HairStyle`,`MoodType`,`UsedLevelCommand`,`CurrentTitleType`,`KillsAlbionPlayers`,`KillsMidgardPlayers`,`KillsHiberniaPlayers`,`KillsAlbionDeathBlows`,`KillsMidgardDeathBlows`,`KillsHiberniaDeathBlows`,`KillsAlbionSolo`,`KillsMidgardSolo`,`KillsHiberniaSolo`,`CapturedKeeps`,`CapturedTowers`,`CapturedRelics`,`KillsDragon`,`DeathsPvP`,`KillsLegion`,`KillsEpicBoss`,`GainXP`,`GainRP`,`Autoloot`,`LastFreeLeveled`,`LastFreeLevel`,`GuildNote`,`ShowXFireInfo`,`NoHelp`,`ShowGuildLogins`,`Champion`," +
                "`ChampionLevel`,`ChampionExperience`,`ML`,`MLExperience`,`MLLevel`,`MLGranted`,`RPFlag`,`IgnoreStatistics`,`NotDisplayedInHerald`,`ActiveSaddleBags`,`LastTimeRowUpdated`,`DOLCharacters_ID`,`LastLevelUp`,`PlayedTimeSinceLevel`,`ReceiveROG`,`HCFlag`,`HCCompleted`,`CharacterModes`,`isBoosted`,`HideSpecializationAPI`)" +
                " VALUES('0','0','400','377','400','385','9955','400','400','400','0','0',1,171175293372,'100','652','4488','0','100','{0}','100','2000-01-01 00:00:00','2022-06-28 01:27:34','{1}','c97275ad-136f-4b36-ba4c-7b8a2cdc1a2f','1','1',50,'7','1','12352','12352','{2}','1','{3}','{4}','{5}','{3}','{4}','{5}','{2}','0','0','0','0','0','0','0','0','0','191','84','63','257','0','0','1|1;2|1;3|1;4|1;6|1;7|1;8|1;9|1;10|1;11|1;12|1;13|1;14|1;15|1','Sprint|0;Weaponry: Staves|0;AlbArmor|1;QuickCast|0','Earth Magic|1;Cold Magic|50;Fire Magic|1','','','','','','0','0','0','1','0','0','0','0','358','0','0','0','0','0','0','0','0','1','0','0','0','0','0','0','0','0','0','0','0','0','','0','0','0','0','0','0','0','0','0','0','0','0','0','0','0','0','1','1','1','2022-06-28 00:42:57','0','','0','0','0','0','0','0','0','0','0','0','0','0','0','0','2022-06-28 05:27:34','{6}','2022-06-28 01:27:34','358','1','0','0','0','0','0');",
                botUsername,
                botCharName,
                spawnLocation.RegionID,
                spawnLocation.X,
                spawnLocation.Y,
                spawnLocation.Z,
                IdGenerator.GenerateID());
                    log.Info($"Inserted new bot accounts for {botUsername}");
                    GameServer.Database.ExecuteNonQuery(sql);
                    //characterNames.Add(botCharName);
                }
            }

            SeedMissingBotMoneyRows(existingAccounts.Values);

            await c.Response.WriteAsJsonAsync(new
            {
                success = true,
                madeNewStuff
            });
        }

        private static void SeedMissingBotMoneyRows(IEnumerable<DbAccount> accounts)
        {
            List<DbAccount> accountList = accounts
                .Where(account => account != null && !string.IsNullOrWhiteSpace(account.ObjectId))
                .ToList();

            if (accountList.Count == 0)
            {
                return;
            }

            HashSet<string> accountIdsWithMoney = GameServer.Database
                .SelectObjects<DbAccountXMoney>(
                    DB.Column("AccountID").IsIn(accountList.Select(account => account.ObjectId))
                        .And(DB.Column("Realm").IsEqualTo(1)))
                .Select(money => money.AccountId)
                .ToHashSet(StringComparer.Ordinal);

            List<DbAccountXMoney> missingMoneyRows = accountList
                .Where(account => !accountIdsWithMoney.Contains(account.ObjectId))
                .Select(account => new DbAccountXMoney
                {
                    AccountId = account.ObjectId,
                    Realm = 1
                })
                .ToList();

            if (missingMoneyRows.Count == 0)
            {
                return;
            }

            GameServer.Database.AddObject(missingMoneyRows);
            log.Info($"Seeded {missingMoneyRows.Count} load-test AccountXMoney rows");
        }
    }
}
