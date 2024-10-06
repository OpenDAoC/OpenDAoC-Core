using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace DOL.GS
{
    public class BlackthornUtils
    {
        public static bool IsTest
        {
            get
            {
                return true;
            }
        }

        public static bool Debug { get; internal set; }
    }
}
