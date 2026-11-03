// kiki-seed: Heavy chat profiling
// env: chat-hotlinks
// description: 100 messages/sec; 512 immutable references; bounded 45 second runs
using System;
using DOL.GS;
using DOL.GS.PacketHandler;
using Kiki;
using Newtonsoft.Json.Linq;
public class HeavyChatProfileSeed : Seed
{
    private static string[] Messages;
    private static string[] Plain;
    private static string[] Prepare()
    {
        if (Messages != null) return Messages;
        var zone=WorldMgr.GetZone(15);
        if(zone==null || zone.Description!="Hadrian's Wall")throw new SeedException("Expected loaded zone 15.");
        var links=new string[512];
        for(int i=0;i<links.Length;i++) links[i]=(string)ChatLinkService.Create(new JObject { ["kind"]="location", ["label"]="Hadrian's Wall " + (30000+i) + ", 18167",
            ["location"]=new JObject { ["zoneId"]=15,["zoneName"]=zone.Description,["regionId"]=zone.ZoneRegion.ID,["x"]=30000+i,["y"]=18167,["z"]=0 } })["text"];
        var result=new string[512];Plain=new string[512];
        for(int i=0;i<result.Length;i++) {
            result[i]="Profile whisper "+i+": meet at "+links[i]+" then travel to "+links[(i+1)%links.Length]+". Heavy incoming chat exercises wrapping, history overwrite, tint and reference validation.";
            Plain[i]="Profile whisper "+i+": meet at Hadrian's Wall "+(30000+i)+", 18167 then travel to Hadrian's Wall "+(30000+(i+1)%512)+", 18167. Heavy incoming chat exercises wrapping, history overwrite, tint and reference validation.";
        }
        return Messages=result;
    }
    public override void Run(SeedContext s)
    {
        Prepare();
        s.Character("Skald",50).At(Location.Capital(eRealm.Midgard)).AutoSpec().GeneratedGear();
        s.Log("Prepared 512 prebuilt link messages. Actions send 100 messages/sec for 45 seconds to this character only.");
    }
    private static string Begin(GamePlayer player,bool linked)
    {
        var existing=player.TempProperties.GetProperty<ECSGameTimer>("CHAT_PROFILE_TIMER");existing?.Stop();
        var linkedMessages=Prepare();var messages=linked?linkedMessages:Plain;
        int sent=0;var deadline=DateTime.UtcNow.AddSeconds(45);
        var timer=new ECSGameTimer(player);
        timer.Callback=t=>{
            if(player.ObjectState!=GameObject.eObjectState.Active||DateTime.UtcNow>=deadline){player.TempProperties.SetProperty("CHAT_PROFILE_SENT",sent);return 0;}
            for(int n=0;n<10;n++){player.Out.SendMessage(messages[sent%messages.Length],eChatType.CT_Send,eChatLoc.CL_ChatWindow);sent++;}
            player.TempProperties.SetProperty("CHAT_PROFILE_SENT",sent);
            return 100;
        };
        player.TempProperties.SetProperty("CHAT_PROFILE_TIMER",timer);timer.Start(100);
        return "Started "+(linked?"linked":"plain")+" chat: 10 prebuilt packets per 100ms for 45 seconds.";
    }
    public override void Actions(SeedActions a)
    {
        a.Add("Single hover link", p=>{
            var zone=WorldMgr.GetZone(15);
            var link=ChatLinkService.Create(new JObject { ["kind"]="location", ["label"]="Hadrian's Wall 30000, 18167",
                ["location"]=new JObject { ["zoneId"]=15,["zoneName"]=zone.Description,["regionId"]=zone.ZoneRegion.ID,["x"]=30000,["y"]=18167,["z"]=0 } });
            p.Out.SendMessage("Hover test "+(string)link["text"],eChatType.CT_Send,eChatLoc.CL_ChatWindow);
            return "Sent one short location link.";
        });
        a.Add("Heavy linked chat",p=>Begin(p,true));
        a.Add("Heavy plain chat",p=>Begin(p,false));
        a.Add("Stop traffic",p=>{p.TempProperties.GetProperty<ECSGameTimer>("CHAT_PROFILE_TIMER")?.Stop();return "Sent "+p.TempProperties.GetProperty<int>("CHAT_PROFILE_SENT")+" packets.";});
    }
}
