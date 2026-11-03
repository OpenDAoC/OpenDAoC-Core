using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace DOL.GS
{
    public class BasePayload
    {
        public EBasePayloadType Type
        {
            get;
            set;
        }
    }
    public enum EBasePayloadType
    {
        KillMob,
        Interact,
    }
}
