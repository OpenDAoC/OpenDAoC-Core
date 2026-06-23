using System;
using System.IO;
using System.Linq;
using System.Reflection;

var asmPath = @"D:\Projects\blackthorn\blackthorn-core\Debug\lib\GameServer.dll";
var asm = Assembly.LoadFrom(asmPath);
var routeType = asm.GetTypes().FirstOrDefault(t => t.FullName == "DOL.GS.TeleportToGuildKeep");
if (routeType != null)
{
    foreach (var attr in routeType.GetCustomAttributes(false))
    {
    }
}
