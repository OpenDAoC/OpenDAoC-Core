/*
 * DAWN OF LIGHT - The first free open source DAoC server emulator
 * 
 * This program is free software; you can redistribute it and/or
 * modify it under the terms of the GNU General Public License
 * as published by the Free Software Foundation; either version 2
 * of the License, or (at your option) any later version.
 * 
 * This program is distributed in the hope that it will be useful,
 * but WITHOUT ANY WARRANTY; without even the implied warranty of
 * MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
 * GNU General Public License for more details.
 * 
 * You should have received a copy of the GNU General Public License
 * along with this program; if not, write to the Free Software
 * Foundation, Inc., 59 Temple Place - Suite 330, Boston, MA  02111-1307, USA.
 *
 */
using System;
using System.IO;
using NUnit.Framework;
using DOL.Logging;

namespace DOL.Tests.Unit.Gameserver
{
    /// <summary>
    /// Global test fixture to initialize logging for all tests
    /// </summary>
    [SetUpFixture]
    public class TestLoggingInitializer
    {
        [OneTimeSetUp]
        public void InitializeLogging()
        {
            try
            {
                // Initialize the DOL logging system with Console logger
                // This doesn't require a configuration file
                LoggerManager.InitializeWithExplicitLibrary(null, LogLibrary.Console);
                
                Console.WriteLine("DOL Logging system initialized successfully with Console logger");
                
                // Create a test logger to verify initialization
                var testLogger = LoggerManager.Create(typeof(TestLoggingInitializer));
                testLogger.Info("Logging initialized for unit tests");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error initializing logging: {ex.Message}");
                Console.WriteLine(ex.StackTrace);
                
                // If we get an 'already initialized' exception, that's actually fine
                if (ex.Message.Contains("already been initialized"))
                {
                    Console.WriteLine("Logging was already initialized, continuing...");
                }
                else
                {
                    // For other errors, try to initialize with a null logger as a last resort
                    try
                    {
                        LoggerManager.InitializeWithExplicitLibrary(null, LogLibrary.None);
                        Console.WriteLine("Fallback to null logger successful");
                    }
                    catch
                    {
                        Console.WriteLine("Failed to initialize even basic logging");
                    }
                }
            }
        }
    }
}
