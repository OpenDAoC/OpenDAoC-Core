using System;
using DOL.Database;
using DOL.Database.Attributes;
using DOL.Events;
using DOL.GS;

namespace DOL.Database
{
    /// <summary>
    /// Stores player favourite templates
    /// </summary>
    [DataTable(TableName = "templatefavourite")]
    public class DBTemplateFavourite : DataObject
    {
        private string m_accountName;
        private string m_templateId;

        [DataElement(AllowDbNull = false, Index = true)]
        public string AccountName
        {
            get { return m_accountName; }
            set
            {
                Dirty = true;
                m_accountName = value;
            }
        }

        [DataElement(AllowDbNull = false, Index = true)]
        public string TemplateId
        {
            get { return m_templateId; }
            set
            {
                Dirty = true;
                m_templateId = value;
            }
        }

        [ScriptLoadedEvent]
        public static void OnScriptCompiled(DOLEvent e, object sender, EventArgs args)
        {
            GameServer.Database.RegisterDataObject(typeof(DBTemplateFavourite));
//            Console.WriteLine("DBTemplateFavourite DB registered!");
        }
    }
}
