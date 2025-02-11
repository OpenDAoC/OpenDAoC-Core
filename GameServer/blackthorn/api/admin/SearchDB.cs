using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Mail;
using System.Reflection;
using System.Threading.Tasks;
using BlackthornLauncher;
using DOL.Database;
using log4net;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace DOL.GS
{
    public class SearchDB
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        public static async Task Handle(HttpContext c)
        {
            using var reader = new StreamReader(c.Request.Body);
            var body = await reader.ReadToEndAsync();
            

            await c.Response.WriteAsJsonAsync(new
            {
                success = false,
            });
        }
    }
    public class SearchDBDto
    {
        public string table
        {
            get;
            set;
        }
        public string column
        {
            get;
            set;
        }
        public string value
        {
            get;
            set;
        }
    }
}
