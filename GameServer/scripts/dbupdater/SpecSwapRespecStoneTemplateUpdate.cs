using System;
using DOL.Database;

namespace DOL.GS.DatabaseUpdate
{
    [DatabaseUpdate]
    public class SpecSwapRespecStoneTemplateUpdate : IDatabaseUpdater
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public void Update()
        {
            EnsureStoneTemplate(
                RespecStoneService.LuminescentExeregumStoneId,
                "Luminescent Exeregum Stone",
                "A brilliant respec stone that a trainer can consume for a realm skill respec or permanently unlock a spec swap slot.");

            EnsureStoneTemplate(
                RespecStoneService.LuminescentExerpiseStoneId,
                "Luminescent Exerpise Stone",
                "A brilliant respec stone that a trainer can consume for a full skill respec or permanently unlock a spec swap slot.");
        }

        private static void EnsureStoneTemplate(string itemId, string name, string description)
        {
            DbItemTemplate existing = GameServer.Database.FindObjectByKey<DbItemTemplate>(itemId);
            if (existing != null)
                return;

            var template = new DbItemTemplate
            {
                AllowUpdate = true,
                Id_nb = itemId,
                Name = name,
                Level = 50,
                Object_Type = (int)eObjectType.Magical,
                Item_Type = (int)eInventorySlot.FirstBackpack,
                Model = 488,
                Extension = 0,
                Realm = 0,
                Price = 0,
                MaxCount = 100,
                PackSize = 1,
                IsPickable = true,
                IsDropable = true,
                IsTradable = true,
                CanDropAsLoot = true,
                Quality = 100,
                Durability = 100,
                MaxDurability = 100,
                Condition = 100,
                MaxCondition = 100,
                Weight = 1,
                PackageID = "SpecSwapRespecStone",
                ClassType = typeof(DbItemTemplate).FullName,
                Description = description
            };

            GameServer.Database.AddObject(template);
            log.InfoFormat("Added {0} item template for spec swap/respec trainer hand-in.", itemId);
        }
    }
}
