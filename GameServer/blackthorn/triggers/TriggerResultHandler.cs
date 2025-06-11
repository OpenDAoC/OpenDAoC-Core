using DOL.GS;
using log4net;
using System;
using System.Collections.Generic;
using System.Reflection;

namespace DOL.GS
{
    /// <summary>
    /// Abstract base class for custom trigger result handlers
    /// </summary>
    public abstract class TriggerResultHandler
    {
        /// <summary>
        /// Logger instance for this class
        /// </summary>
        private static readonly ILog log = LogManager.GetLogger(MethodBase.GetCurrentMethod().DeclaringType);
        
        /// <summary>
        /// Cache of handler instances by class type
        /// </summary>
        private static readonly Dictionary<string, TriggerResultHandler> HandlerCache = new Dictionary<string, TriggerResultHandler>();
        
        /// <summary>
        /// Get or create a handler instance for the specified class type
        /// </summary>
        /// <param name="classType">The fully qualified class name</param>
        /// <returns>The handler instance or null if it couldn't be created</returns>
        public static TriggerResultHandler GetHandler(string classType)
        {
            // Check if we already have a cached instance
            if (HandlerCache.TryGetValue(classType, out TriggerResultHandler cachedHandler))
            {
                return cachedHandler;
            }
            
            // Create a new instance
            TriggerResultHandler handler = null;
            
            // Try to create from GameServerScripts assembly first
            try
            {
                // Try to create instance using the ScriptMgr
                foreach (Assembly script in ScriptMgr.GameServerScripts)
                {
                    try
                    {
                        handler = (TriggerResultHandler)script.CreateInstance(classType, false);

                        if (handler != null)
                            break;
                    }
                    catch (Exception e)
                    {
                    }
                }
            }
            catch
            {
                // Failed to create from GameServerScripts, try other assemblies
            }
            
            // If not found in GameServerScripts, try other assemblies
            if (handler == null)
            {
                foreach (Assembly asm in ScriptMgr.Scripts)
                {
                    try
                    {
                        handler = asm.CreateInstance(classType, false) as TriggerResultHandler;
                    }
                    catch
                    {
                        // Continue trying other assemblies
                    }
                    
                    if (handler != null)
                        break;
                }
            }
            
            // Cache the handler if we found one
            if (handler != null)
            {
                HandlerCache[classType] = handler;
            }
            
            return handler;
        }

        /// <summary>
        /// Handle the trigger result
        /// </summary>
        /// <param name="trigger">The trigger that fired</param>
        /// <param name="data">Additional data from the trigger result</param>
        public abstract void Handle(BTPlayer player, Trigger trigger, EventArgs args, string data);
    }
}
