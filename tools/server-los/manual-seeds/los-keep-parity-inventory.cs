// kiki-seed: Keep LoS runtime inventory
// env: server-los-3d
// description: Read-only snapshot of active keep collision states
using System;
using System.IO;
using System.Text;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Globalization;
using DOL.GS;
using DOL.GS.Keeps;
using Kiki;
public sealed class KeepInventory:Seed {
 const BindingFlags Flags=BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
 static object Field(object o,string n)=>o.GetType().GetField(n,Flags).GetValue(o);
 static string N(object o)=>Convert.ToString(o,CultureInfo.InvariantCulture);
 static string Q(string s)=>"\""+(s??"").Replace("\\","\\\\").Replace("\"","\\\"").Replace("\r"," ").Replace("\n"," ")+"\"";
 public override void Run(SeedContext s){
 var snap=typeof(ServerLosDynamicCoverage).GetField("_snapshot",BindingFlags.Static|BindingFlags.NonPublic).GetValue(null);
 var zones=(IDictionary)snap.GetType().GetProperty("Zones").GetValue(snap);
 var catalog=snap.GetType().GetProperty("Catalog").GetValue(snap);
 var entries=new Dictionary<GameKeepComponent,object>();
 foreach(DictionaryEntry z in zones)foreach(var e in (Array)z.Value)entries[(GameKeepComponent)Field(e,"Component")]=e;
 var json=new StringBuilder("{\"Utc\":"+Q(DateTime.UtcNow.ToString("O"))+",\"Keeps\":[");int total=0,covered=0;
 foreach(var keep in GameServer.KeepManager.GetAllKeeps()){
 if(keep.CurrentRegion==null)continue;
 var zone=keep.CurrentZone;if(zone==null)continue;
 var components=new StringBuilder();int count=0;bool supported=true;float ground=keep.Z;
 foreach(var c in keep.KeepComponents){
 if(c.ObjectState!=GameObject.eObjectState.Active||(uint)c.ID>=32)continue;
 bool valid=false,destroyed=false,climbing=false;int height=Math.Min(4,c.Height);long doorBase=0;
 if(entries.TryGetValue(c,out var entry)){
 ground=(float)Field(entry,"_ground");doorBase=(long)Field(entry,"DoorBase");
 object[] args={catalog,null,false,false};valid=(bool)entry.GetType().GetMethod("TryTemplate",Flags).Invoke(entry,args);destroyed=(bool)args[2];climbing=(bool)args[3];
 bool razed=c.IsRaized&&(!(keep is GameKeepTower)||c.HealthPercent<25);if(razed)height=4;
 }
 supported&=valid;
 if(count++>0)components.Append(',');
 components.Append("{\"Id\":"+c.ID+",\"Skin\":"+c.Skin+",\"Height\":"+height+",\"X\":"+unchecked((sbyte)c.ComponentX)+",\"Y\":"+unchecked((sbyte)c.ComponentY)+",\"Heading\":"+c.ComponentHeading+",\"Destroyed\":"+destroyed.ToString().ToLowerInvariant()+",\"Climbing\":"+climbing.ToString().ToLowerInvariant()+",\"Supported\":"+valid.ToString().ToLowerInvariant()+",\"Doors\":[");
 bool comma=false;foreach(var door in keep.Doors.Values){long number=door.DoorId-doorBase;if(number<1||number>9)continue;if(comma)components.Append(',');comma=true;components.Append("{\"Number\":"+number+",\"Open\":"+(door.State==eDoorState.Open).ToString().ToLowerInvariant()+"}");}components.Append("]}");
 }
 if(count==0)continue;
 bool staticLoaded=File.Exists(Path.Combine(AppContext.BaseDirectory,"collision","zone"+zone.ID.ToString("D3")+".json"));supported&=staticLoaded;
 if(total++>0)json.Append(',');if(supported)covered++;
 json.Append("{\"KeepId\":"+keep.KeepID+",\"Name\":"+Q(keep.Name)+",\"RegionId\":"+keep.CurrentRegion.ID+",\"ZoneId\":"+zone.ID+",\"X\":"+keep.X+",\"Y\":"+keep.Y+",\"Heading\":"+keep.Heading+",\"GroundZ\":"+N(ground)+",\"Supported\":"+supported.ToString().ToLowerInvariant()+",\"ZoneBounds\":{\"MinX\":"+zone.XOffset+",\"MinY\":"+zone.YOffset+",\"MaxX\":"+(zone.XOffset+zone.Width)+",\"MaxY\":"+(zone.YOffset+zone.Height)+"},\"Components\":["+components+"]}");
 }
 json.Append("]}");File.WriteAllText("C:/Temp/keep-parity-inventory.json",json.ToString());s.Log("Keeps="+total+";supported="+covered+";unsupported="+(total-covered));
 s.Character("Wizard",50).At(new Location(239,651329,346416,4706)).PrivLevel(3);
 }
}
