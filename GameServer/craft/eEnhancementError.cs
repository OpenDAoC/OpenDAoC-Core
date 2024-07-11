using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace DOL.GS
{
    public enum eEnhancementError : int
    {
        None = 0,


        NoLongerYours = 1,
        TooPowerful = 2,
        NotTrained  = 3,


        SalvageMaterialIssue = 4,
        DoesNotHaveMaterials = 5,
        AlreadyHasProc = 6,
        ProcSpellMissing = 7,
        AlreadyEnhanced = 8,
        CanNotBeEnhanced = 9,
        ItemTooHighLevel = 10

    }
}
