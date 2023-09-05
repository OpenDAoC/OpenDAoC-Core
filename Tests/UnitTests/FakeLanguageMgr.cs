using DOL.Language;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Tests.UnitTests
{
    public  class FakeLanguageMgr : LanguageMgr
    {
        public override bool TryGetTranslationImpl(out string translation, ref string language, string translationId, ref object[] args)
        {
            language = "EN";
            translation = "Not implemented";
            return true;
        }
    }
}
