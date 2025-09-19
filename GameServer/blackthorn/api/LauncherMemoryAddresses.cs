using System.IO;
using System.Linq;
using System.Reflection;
using System.Collections.Generic;
using System.Threading.Tasks;
using BlackthornLauncher;
using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using log4net;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace DOL.GS
{
    [APIRoute(APIMethod.GET, "char-select-mempatches", "Get memory  addresses", runOnGameLoop: true)]
    public class LauncherMemoryAddresses : InGameRouteHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        { 

            List<string> charSelectCombos = new List<string>()
            {
                "0x1B2612", // thane frostalf
                "0x1B2638", //thane valkyn
                "0x1B28BE", // zerker kobold 
                "0x1B2BBA", //sm frostalf 
                "0x1B2C76", //rm rfrostalf 
                "0x1B2DE1", //hunter frostalf 
                "0x1B2EAE", // sb frostalf 
                "0x1B2F7B", // hunter frostalf 
                "0x1B3042", //bd frostalf 
                "0x1B3102", //sham frostalf


                "0x1B3B79", // champ sylvan
                "0x1B3B8C", //champ shar
                "0x1B3B9F", //champ minotaur
                "0x1B3C62", //bm luri
                "0x1B3C86", //bm mino
                "0x1B3D56", //hero sylvan
                "0x1B3D68", //hero minotaur
                "0x1B3F85", //ranger sylvan
                "0x1B3F97", //ranger shar
                "0x1B3F85", //warden sylvan
                "0x1B4059", //warden mino
                "0x1B406B", //warden shar
                "0x1B4272", //ment shar
                "0x1B43D4", //vw mino
                "0x1B4495", //ani elf
                "0x1B4524", //ns celt


                "0x1B10C7", //armsman halfogre
                "0x1B10DA", //armsman mino

                "0x1B11C5", //merc mino
                "0x1B11B2", //merc halfogre (16)

                "0x1B1496", //wiz halfogre (16)

                "0x1B1555", //therurg halfogre (16)

                //missing friar avalonian, and highlander,, cant find them

                // 
                "0x1B18EB", //inconnu minstrel
                //missing infil highlander, cant find

                
                "0x1B1B3F", //cabalist halfogre

                //missing necro, cant find them




               // "0x1B30CD" // sham dwaf, disabled for now
            };
            

            List<string> classButtons = new List<string>()
            {
                "0x1B2D60", //warlock
                "0x1B2B35", //mid mauler,
                "0x1B2A72", //valkyrie

                
                "0x1B3E4C", //HIB MAULER
                "0x1B3EF3", //vampiir
                "0x1B433E", //banshee

            //    "0x1B2309", //frostalf

            };


            System.Diagnostics.Debug.WriteLine($"charSElectcombos: {string.Join(';', charSelectCombos)}");

            System.Diagnostics.Debug.WriteLine($"classButtons: {string.Join(';', classButtons)}");

            await c.Response.WriteAsJsonAsync(new
            {
                charSelectCombos = charSelectCombos,
                classButtons =classButtons

            }); 
        }
    } 
}
