using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using DOL.Database;
using log4net;

namespace DOL.GS
{
    public class BlackthornNpcInventory : GameNpcInventoryTemplate
    {
        /// <summary>
        /// Defines a logger for this class.
        /// </summary>
        private static readonly ILog log = LogManager.GetLogger(MethodBase.GetCurrentMethod().DeclaringType);

        /// <summary>
        /// Holds inventory item instances already used in inventory templates
        /// </summary>
        protected static readonly Hashtable m_usedInventoryItems = new Hashtable(1024);

        /// <summary>
        /// Holds already used inventory template instances
        /// </summary>
        protected static readonly Hashtable m_usedInventoryTemplates = new Hashtable(256);

        /// <summary>
        /// Holds an empty invenotory template instance
        /// </summary>
        public static readonly GameNpcInventoryTemplate EmptyTemplate;

        /// <summary>
        /// Static constructor
        /// </summary>
        static BlackthornNpcInventory()
        {
        }

        public override ICollection<DbInventoryItem> AllItems => m_items.Values;




        /// <summary>
        /// Check if the slot is valid in the inventory
        /// </summary>
        /// <param name="slot">SlotPosition to check</param>
        /// <returns>the slot if it's valid or eInventorySlot.Invalid if not</returns>
        protected override eInventorySlot GetValidInventorySlot(eInventorySlot slot)
        {
            foreach (eInventorySlot visibleSlot in VISIBLE_SLOTS)
                if (visibleSlot == slot)
                    return slot;
            return eInventorySlot.Invalid;
        }

        #region AddNPCEquipment/RemoveNPCEquipment/CloseTemplate/CloneTemplate

        /// <summary>
        /// Adds item to template reusing inventory item instances from other templates.
        /// </summary>
        /// <param name="slot">The equipment slot</param>
        /// <param name="model">The equipment model</param>
        /// <returns>true if added</returns>
        public bool AddNPCEquipment(eInventorySlot slot, int model)
        {
            return AddNPCEquipment(slot, model, 0, 0, 0);
        }

        /// <summary>
        /// Adds item to template reusing inventory item instances from other templates.
        /// </summary>
        /// <param name="slot">The equipment slot</param>
        /// <param name="model">The equipment model</param>
        /// <param name="color">The equipment color</param>
        /// <returns>true if added</returns>
        public bool AddNPCEquipment(eInventorySlot slot, int model, int color)
        {
            return AddNPCEquipment(slot, model, color, 0, 0);
        }

        /// <summary>
        /// Adds item to template reusing inventory item instances from other templates.
        /// </summary>
        /// <param name="slot">The equipment slot</param>
        /// <param name="model">The equipment model</param>
        /// <param name="color">The equipment color</param>
        /// <param name="effect">The equipment effect</param>
        /// <returns>true if added</returns>
        public bool AddNPCEquipment(eInventorySlot slot, int model, int color, int effect)
        {
            return AddNPCEquipment(slot, model, color, effect, 0);
        }

        /// <summary>
        /// Adds item to template reusing iventory  item instances from other templates.
        /// </summary>
        /// <param name="slot">The equipment slot</param>
        /// <param name="model">The equipment model</param>
        /// <param name="color">The equipment color</param>
        /// <param name="effect">The equipment effect</param>
        /// <param name="extension">The equipment extension</param>
        /// <returns>true if added</returns>
        public bool AddNPCEquipment(eInventorySlot slot, int model, int color, int effect, int extension, int emblem = 0)
        {
            lock (LockObject)
            {
                lock (m_usedInventoryItems.SyncRoot)
                {
                    Console.WriteLine($"Now has {m_items.Count} AddNPCEquipment to {slot.ToString()}");
                    slot = GetValidInventorySlot(slot);
                    if (slot == eInventorySlot.Invalid)
                        return false;
                    //Changed to support randomization of slots - if we try to load a weapon in the same spot with a different model,
                    //let's make it random 50% chance to either overwrite the item or leave it be
                    if (m_items.ContainsKey(slot))
                    {
                        //50% chance to keep the item we have
                        if (Util.Chance(50))
                            return false;
                        //Let's remove the old item!
                        m_items.Remove(slot);
                    }
                    string itemID = string.Format("{0}:{1},{2},{3},{4}", slot, model, color, effect, extension);
                    DbInventoryItem item = null;

                    Console.WriteLine($"Now has {m_items.Count} AddNPCEquipment 2");
                    if (!m_usedInventoryItems.ContainsKey(itemID))
                    {
                        item = new GameInventoryItem();
                        item.Template = new DbItemTemplate();
                        item.Template.Id_nb = itemID;
                        item.Model = model;
                        item.Color = color;
                        item.Effect = effect;
                        item.Extension = (byte)extension;
                        item.Emblem = emblem;
                        item.SlotPosition = (int)slot;
                    }
                    else
                        return false;

                    m_items.Add(slot, item);
                    Console.WriteLine($"Now has {m_items.Count} items in inventory");
                }
            }
            return true;
        }

        /// <summary>
        /// Removes item from slot if template is not closed.
        /// </summary>
        /// <param name="slot">The slot to remove</param>
        /// <returns>true if removed</returns>
        public bool RemoveNPCEquipment(eInventorySlot slot)
        {
            lock (LockObject)
            {
                slot = GetValidInventorySlot(slot);

                if (slot == eInventorySlot.Invalid)
                    return false;

                if (m_isClosed)
                    return false;

                if (!m_items.ContainsKey(slot))
                    return false;

                m_items.Remove(slot);

                return true;
            }
        }
         
 

        #endregion

        #region LoadFromDatabase/SaveIntoDatabase 

        /// <summary>
        /// Loads the inventory template from the Database
        /// </summary>
        /// <returns>success</returns>
        public override bool LoadFromDatabase(string templateID)
        {
            
            return true;
        }
         
        /// <summary>
        /// Save the inventory template to Database
        /// </summary>
        /// <returns>success</returns>
        public override bool SaveIntoDatabase(string templateID)
        {
            return true;
        }

        #endregion

        #region methods not allowed in inventory template

        /// <summary>
        /// Overridden. Inventory template cannot be modified.
        /// </summary>
        /// <param name="slot"></param>
        /// <param name="item"></param>
        /// <returns>false</returns>
        public override bool AddItem(eInventorySlot slot, DbInventoryItem item)
        {
            return false;
        }

        /// <summary>
        /// Overridden. Inventory template cannot be modified.
        /// </summary>
        /// <param name="item">the item to remove</param>
        /// <returns>false</returns>
        public override bool RemoveItem(DbInventoryItem item)
        {
            return false;
        }

        /// <summary>
        /// Overridden. Inventory template cannot be modified.
        /// </summary>
        /// <param name="item"></param>
        /// <param name="count"></param>
        /// <returns>false</returns>
        public override bool AddCountToStack(DbInventoryItem item, int count)
        {
            return false;
        }

        /// <summary>
        /// Overridden. Inventory template cannot be modified.
        /// </summary>
        /// <param name="item">the item to remove</param>
        /// <param name="count">the count of items to be removed from the stack</param>
        /// <returns>false</returns>
        public override bool RemoveCountFromStack(DbInventoryItem item, int count)
        {
            return false;
        }

        /// <summary>
        /// Overridden. Inventory template cannot be modified.
        /// </summary>
        /// <param name="fromSlot"></param>
        /// <param name="toSlot"></param>
        /// <param name="itemCount"></param>
        /// <returns></returns>
        public override bool MoveItem(eInventorySlot fromSlot, eInventorySlot toSlot, int itemCount)
        {
            return false;
        }

        /// <summary>
        /// Overridden. Inventory template cannot be modified.
        /// </summary>
        /// <param name="fromItem">First Item</param>
        /// <param name="toItem">Second Item</param>
        /// <returns>false</returns>
        protected override bool CombineItems(DbInventoryItem fromItem, DbInventoryItem toItem)
        {
            return false;
        }

        /// <summary>
        /// Overridden. Inventory template cannot be modified.
        /// </summary>
        /// <param name="fromSlot">First SlotPosition</param>
        /// <param name="toSlot">Second SlotPosition</param>
        /// <param name="itemCount">How many items to move</param>
        /// <returns>false</returns>
        protected override bool StackItems(eInventorySlot fromSlot, eInventorySlot toSlot, int itemCount)
        {
            return false;
        }

        /// <summary>
        /// Overridden. Inventory template cannot be modified.
        /// </summary>
        /// <param name="fromSlot">First SlotPosition</param>
        /// <param name="toSlot">Second SlotPosition</param>
        /// <returns>false</returns>
        protected override bool ExchangeItems(eInventorySlot fromSlot, eInventorySlot toSlot)
        {
            return false;
        }

        /// <summary>
        /// Overridden. Inventory template cannot be modified.
        /// </summary>
        /// <param name="template">The DbItemTemplate</param>
        /// <param name="count">The count of items to add</param>
        /// <param name="minSlot">The first slot</param>
        /// <param name="maxSlot">The last slot</param>
        /// <returns>false</returns>
        public override bool AddTemplate(DbInventoryItem template, int count, eInventorySlot minSlot, eInventorySlot maxSlot)
        {
            return false;
        }

        /// <summary>
        /// Overridden. Inventory template cannot be modified.
        /// </summary>
        /// <param name="templateID">The DbItemTemplate ID</param>
        /// <param name="count">The count of items to add</param>
        /// <param name="minSlot">The first slot</param>
        /// <param name="maxSlot">The last slot</param>
        /// <returns>false</returns>
        public override bool RemoveTemplate(string templateID, int count, eInventorySlot minSlot, eInventorySlot maxSlot)
        {
            return false;
        }

        #endregion
    }
}
