// kiki-seed: All keeps client and server LoS tour
// env: server-los-3d
// description: Moves the authorized online observer and compares 100 pairs per supported keep
using System;
using System.IO;
using System.Globalization;
using System.Collections.Generic;
using System.Security.Cryptography;
using DOL.GS;
using DOL.AI.Brain;
using Kiki;

// Explicit administrative client diagnostic; never used for gameplay decisions.
public sealed class KeepParityTourSeed : Seed
{
    public const string InputOverride = "C:/Temp/keep-parity-input-path.txt";
    public const string Progress = "C:/Temp/keep-parity-progress.txt";
    public const string CancelFile = "C:/Temp/keep-parity-cancel.flag";
    public const string ProxyManifest = "C:/Temp/keep-parity-proxies.csv";
    // Capture this opt-in at tour construction. Without it results are settled-only,
    // not native-readiness verified, and every CSV row records native_ready=False.
    public const string NativeRequiredFlag = "C:/Temp/keep-parity-native-required.flag";
    public const string NativeAcknowledgement = "C:/Temp/keep-parity-native-ready.txt";
    // Native LoS can return clear before an NPC has a visual handle. The pilot's
    // two-second wait was insufficient for 200 creates; this is a settling
    // allowance, not proof of visual readiness. The manifest supports passive audits.
    private const int ProxySettleMilliseconds = 8000;
    private const string ActiveKey = "los-keep-tour-active-controls";
    public override void Run(SeedContext s)
    {
        // Kiki requires a character record, but this offline character is never launched.
        s.Character("Wizard", 50).At(new Location(239, 651329, 346416, 4706)).PrivLevel(3);
        var p = FindObserver();
        string input = Input();
        if (p == null || !File.Exists(input)) { s.Log("Pending: online Empty and input CSV required: " + input); return; }
        s.Log(Start(p, input));
    }
    public override void Actions(SeedActions a)
    {
        a.Add("Tour status", p => Control("status"));
        a.Add("Cancel tour and return", p => Control("cancel"));
        a.Add("Resume tour", p => Control("resume"));
    }
    private static string Input() => Path.GetFullPath(File.Exists(InputOverride) ? File.ReadAllText(InputOverride).Trim() : "C:/Temp/keep-parity-samples.csv");
    private static GamePlayer FindObserver()
    {
        foreach (var p in ClientService.Instance.GetPlayers()) if (string.Equals(p.Name,"Empty",StringComparison.OrdinalIgnoreCase)) return p;
        return null;
    }
    private static string Control(string command)
    {
        var p=FindObserver(); if(p==null)return "Empty is not online; restoration remains pending until reconnected.";
        var action=p.TempProperties.GetProperty<Func<string,string>>(ActiveKey,null);
        return action==null?"No tour registered.":action(command);
    }
    public static string Start(GamePlayer p, string input)
    {
        if(!string.Equals(p.Name,"Empty",StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("This authorized tour is bound to Empty.");
        input=Path.GetFullPath(input);
        string key="los-keep-tour:"+input;
        var existing=p.TempProperties.GetProperty<Func<string,string>>(key,null);
        if(existing!=null)return existing("status");
        var active=p.TempProperties.GetProperty<Func<string,string>>(ActiveKey,null);
        if(active!=null && active("busy")=="true")throw new InvalidOperationException("Another tour or restoration is active.");
        var run=new Tour(p,input);
        Func<string,string> control=run.Control;
        p.TempProperties.SetProperty(key,control);
        p.TempProperties.SetProperty(ActiveKey,control);
        run.Begin();
        return run.Control("status");
    }
    private sealed class Row
    {
        public int Keep,Zone,Region,Index,SX,SY,SZ,TX,TY,TZ,OX,OY,OZ;
        public GameNPC Source,Target;
        public string Csv => string.Join(",",Keep,Zone,Region,Index,SX,SY,SZ,TX,TY,TZ);
    }
    private sealed class Tour
    {
        private readonly object _gate=new object();
        private readonly GamePlayer _player;
        private readonly List<List<Row>> _groups=new List<List<Row>>();
        private readonly List<GameNPC> _proxies=new List<GameNPC>();
        private readonly HashSet<uint> _pairs=new HashSet<uint>();
        private readonly string _input,_output;
        private readonly int _x,_y,_z; private readonly ushort _region,_heading;
        private readonly GameObject _target;
        private readonly bool _debug;
        private readonly bool _requireNative;
        private bool _nativeReady;
        private string _batchHash="";
        private long _nativeDeadline;
        private readonly DateTime _started=DateTime.UtcNow;
        private StreamWriter _writer;
        private ClientLosProbe.Session _session;
        private ECSGameTimer _timer;
        private int _group,_row,_phase,_completed,_matches,_mismatches,_unknown;
        private long _deadline,_teleportTick,_unavailable;
        private bool _busy,_restoring,_finished,_restoreSent,_restored;
        private string _reason="Prepared";
        private Row Current => _group<_groups.Count && _row<_groups[_group].Count ? _groups[_group][_row] : null;
        public Tour(GamePlayer player,string input)
        {
            _player=player;_input=input;
            _output=Path.Combine(Path.GetDirectoryName(input),Path.GetFileNameWithoutExtension(input).Replace("-samples","")+"-results.csv");
            if(File.Exists(_output))throw new InvalidOperationException("Results already exist; choose a fresh input filename: "+_output);
            if(player.Client==null||player.Client.ClientState!=GameClient.eClientState.Playing||player.Client.Account.PrivLevel<3)
                throw new InvalidOperationException("Connected admin observer required.");
            if(File.Exists(CancelFile))throw new InvalidOperationException("Remove the prior cancellation flag before starting.");
            _x=player.X;_y=player.Y;_z=player.Z;_region=player.CurrentRegionID;_heading=player.Heading;_target=player.TargetObject;
            _debug=player.TempProperties.GetProperty<bool>(GamePlayer.DEBUG_MODE_PROPERTY,false);
            _requireNative=File.Exists(NativeRequiredFlag);
            Read(input);
            _writer=new StreamWriter(new FileStream(_output,FileMode.CreateNew,FileAccess.Write,FileShare.Read));_writer.AutoFlush=true;
            _writer.WriteLine("keep_id,zone,region,index,source_x,source_y,source_z,target_x,target_y,target_z,source_id,target_id,server_los,client_los,status,elapsed_ms,observer_x,observer_y,observer_z,model,size,eye_height,utc,detail,native_ready,batch_sha256");
        }
        private void Read(string input)
        {
            string[] lines=File.ReadAllLines(input);if(lines.Length<2)throw new InvalidDataException("Empty sample CSV");
            var columns=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);var headers=lines[0].TrimStart('\uFEFF').Split(',');
            for(int i=0;i<headers.Length;i++)columns.Add(headers[i].Trim(),i);
            var groups=new Dictionary<int,List<Row>>();var indices=new HashSet<string>();
            for(int line=1;line<lines.Length;line++)
            {
                if(string.IsNullOrWhiteSpace(lines[line]))continue;
                string[] c=lines[line].Split(',');
                Func<string,int> value=name=>int.Parse(c[columns[name]],CultureInfo.InvariantCulture);
                Row r=new Row { Keep=value("keep_id"),Zone=value("zone"),Region=value("region"),Index=value("index"),SX=value("source_x"),SY=value("source_y"),SZ=value("source_z"),TX=value("target_x"),TY=value("target_y"),TZ=value("target_z") };
                r.OX=columns.ContainsKey("observer_x")?value("observer_x"):(r.SX+r.TX)/2;
                r.OY=columns.ContainsKey("observer_y")?value("observer_y"):(r.SY+r.TY)/2;
                r.OZ=columns.ContainsKey("observer_z")?value("observer_z"):Math.Max(r.SZ,r.TZ)+10;
                if(r.Region<0||r.Region>65535||r.SX<0||r.SY<0||r.TX<0||r.TY<0||r.SZ<0||r.TZ<0||r.SZ>65535||r.TZ>65535||r.OZ<0||r.OZ>65535)
                    throw new InvalidDataException("Unrepresentable sample coordinates");
                if(!indices.Add(r.Keep+":"+r.Index))throw new InvalidDataException("Duplicate keep/index");
                if(!groups.TryGetValue(r.Keep,out var rows)){rows=new List<Row>();groups.Add(r.Keep,rows);_groups.Add(rows);}
                if(rows.Count>=100)throw new InvalidDataException("More than 100 samples for one keep");
                if(rows.Count>0 && (rows[0].Region!=r.Region||rows[0].Zone!=r.Zone||rows[0].OX!=r.OX||rows[0].OY!=r.OY||rows[0].OZ!=r.OZ))
                    throw new InvalidDataException("One keep group must share region, zone and observer coordinates");
                if(!Near(r.SX,r.SY,r.SZ,r.OX,r.OY,r.OZ,2500,1500)||!Near(r.TX,r.TY,r.TZ,r.OX,r.OY,r.OZ,2500,1500))
                    throw new InvalidDataException("Endpoint outside observer visibility guard");
                rows.Add(r);
            }
            if(_groups.Count==0)throw new InvalidDataException("No samples");
        }
        public void Begin()
        {
            lock(_gate)
            {
                try { _session=ClientLosProbe.Begin(_player);ImportHistoricalPairs();_busy=true;_reason="Running";_player.TempProperties.SetProperty(GamePlayer.DEBUG_MODE_PROPERTY,true);_player.Out.SendDebugMode(true);_timer=new ECSGameTimer(_player,Tick,100);WriteProgress(); }
                catch(Exception e){_reason="StartFailed: "+e.Message;Cleanup();_writer.Dispose();_finished=true;WriteProgress();throw;}
            }
        }
        private void ImportHistoricalPairs()
        {
            // Cold diagnostic reflection only. Begin reserves the player's single
            // active session before we copy pairs retained across previous tours.
            var flags=System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic;
            var field=typeof(ClientLosProbe).GetField("_players",flags);
            if(field==null)throw new InvalidOperationException("Client probe history API changed");
            object table=field.GetValue(null);
            object[] arguments={_player,null};
            var lookup=table.GetType().GetMethod("TryGetValue");
            if(lookup==null || !(bool)lookup.Invoke(table,arguments) || arguments[1]==null)
                throw new InvalidOperationException("Cannot read the active client's probe history");
            object state=arguments[1];
            var gate=state.GetType().GetField("Gate").GetValue(state) as System.Threading.Lock;
            if(gate==null)throw new InvalidOperationException("Client probe history lock changed");
            // A System.Threading.Lock must use its own lock protocol, not Monitor
            // on an object-typed reference (which would not synchronize requests).
            lock(gate)
            {
                var history=state.GetType().GetField("UsedPairs").GetValue(state) as HashSet<uint>;
                if(history==null)throw new InvalidOperationException("Client probe pair history changed");
                foreach(uint pair in history)_pairs.Add(pair);
            }
        }
        public string Control(string command)
        {
            lock(_gate)
            {
                if(command=="busy")return _busy||_restoring?"true":"false";
                if(command=="cancel" && _busy)Restore("Cancelled");
                if(command=="resume")
                {
                    if(_busy||_restoring)return "Already running or returning: "+Status();
                    if(!_restored||_group>=_groups.Count)return "Cannot resume: "+Status();
                    if(File.Exists(CancelFile))return "Remove cancellation flag before resuming.";
                    _writer=new StreamWriter(new FileStream(_output,FileMode.Append,FileAccess.Write,FileShare.Read));_writer.AutoFlush=true;
                    _finished=false;_restored=false;_phase=0;Begin();
                }
                return Status();
            }
        }
        private string Status()=>_reason+"; groups="+_group+"/"+_groups.Count+"; row="+_row+"; completed="+_completed+"; matches="+_matches+"; mismatches="+_mismatches+"; inconclusive="+_unknown+"; restored="+_restored+"; results="+_output;
        private static bool Near(int x,int y,int z,int tx,int ty,int tz,int horizontal,int vertical)
        { long dx=(long)x-tx,dy=(long)y-ty;return dx*dx+dy*dy<=(long)horizontal*horizontal&&Math.Abs((long)z-tz)<=vertical; }
        private bool Playing()=>_player.Client!=null&&_player.Client.ClientState==GameClient.eClientState.Playing&&_player.ObjectState==GameObject.eObjectState.Active;
        private bool Ready(Row r)=>Playing()&&_player.CurrentRegionID==r.Region&&_player.CurrentZone?.ID==r.Zone&&_player.LastPositionUpdatePacketReceivedTime>_teleportTick+500&&Near(_player.X,_player.Y,_player.Z,r.OX,r.OY,r.OZ,64,96);
        private int Tick(ECSGameTimer timer)
        {
            lock(_gate)
            {
                try
                {
                    if(_restoring)return RestoreTick();
                    if(_finished)return 0;
                    if(File.Exists(CancelFile)){Restore("Cancelled by flag");return 100;}
                    if(!Playing())
                    {
                        if(_unavailable==0)_unavailable=Environment.TickCount64;
                        if(Environment.TickCount64-_unavailable>60000){Restore("Failed: observer unavailable");return 100;}
                        return 250;
                    }
                    _unavailable=0;
                    if(_group>=_groups.Count){Restore("Complete");return 100;}
                    Row r=Current;
                    if(_phase==0)
                    {
                        _nativeReady=false;_batchHash="";
                        _teleportTick=GameLoop.GameLoopTime;_deadline=Environment.TickCount64+60000;
                        if(!_player.MoveTo((ushort)r.Region,r.OX,r.OY,r.OZ,_heading))throw new InvalidOperationException("Observer teleport failed");
                        _phase=1;WriteProgress();return 8000;
                    }
                    if(_phase==1)
                    {
                        if(!Ready(r)){if(Environment.TickCount64>_deadline)throw new InvalidOperationException("ObserverNotReady");return 250;}
                        _nativeDeadline=Environment.TickCount64+60000;
                        _nativeReady=false;
                        for(int i=_row;i<_groups[_group].Count;i++)
                        {
                            Row sample=_groups[_group][i];sample.Source=Spawn(sample,sample.SX,sample.SY,sample.SZ,"source");sample.Target=Spawn(sample,sample.TX,sample.TY,sample.TZ,"target");
                            uint pair=((uint)sample.Source.ObjectID<<16)|sample.Target.ObjectID;
                            int retries=0;
                            while(!_pairs.Add(pair))
                            {
                                if(++retries>64)throw new InvalidOperationException("Unable to allocate an unused object ID pair");
                                // Retain rejected targets until group cleanup so the allocator cannot immediately reuse them.
                                sample.Target=Spawn(sample,sample.TX,sample.TY,sample.TZ,"target retry");
                                pair=((uint)sample.Source.ObjectID<<16)|sample.Target.ObjectID;
                            }
                            _player.Out.SendNPCCreate(sample.Source);_player.Out.SendNPCCreate(sample.Target);
                        }
                        WriteProxyManifest();
                        _phase=2;return ProxySettleMilliseconds;
                    }
                    if(!Ready(r))throw new InvalidOperationException("ObserverMovedOrUnloaded");
                    if(_phase==2)
                    {
                        if(_requireNative&&!_nativeReady)
                        {
                            string acknowledgement=File.Exists(NativeAcknowledgement)?File.ReadAllText(NativeAcknowledgement).Trim():"";
                            if(!string.Equals(acknowledgement,_batchHash,StringComparison.OrdinalIgnoreCase))
                            {
                                if(Environment.TickCount64>_nativeDeadline)throw new InvalidOperationException("NativeVisualsNotReady");
                                return 250;
                            }
                            _nativeReady=true;
                        }
                        _session.Request(r.Source,r.Target,5000);_phase=3;return 60;
                    }
                    var result=_session.Poll();if(result==null)return 60;
                    if(result.Status==ClientLosProbe.ProbeStatus.Completed){_completed++;if(result.Matches==true)_matches++;else _mismatches++;}else _unknown++;
                    Record(r,result.Status.ToString(),result.ServerHasLineOfSight.ToString(),result.ClientHasLineOfSight.HasValue?result.ClientHasLineOfSight.Value.ToString():"",result.ElapsedMilliseconds,"");
                    _row++;_phase=2;
                    if(_row==_groups[_group].Count){DeleteProxies();_group++;_row=0;_phase=0;}
                    WriteProgress();return 60;
                }
                catch(Exception e){Restore("Failed: "+e.Message);return 100;}
            }
        }
        private GameNPC Spawn(Row r,int x,int y,int z,string label)
        {
            if(_proxies.Count>=1024)throw new InvalidOperationException("Per-keep proxy retention limit reached while avoiding historical IDs");
            var n=new GameNPC { Name="Keep parity "+label,Model=920,Size=50,Level=50,CurrentRegionID=(ushort)r.Region,X=x,Y=y,Z=z,Flags=GameNPC.eFlags.PEACE|GameNPC.eFlags.FLYING };
            n.SetOwnBrain(new BlankBrain());if(!n.AddToWorld())throw new InvalidOperationException("Proxy AddToWorld failed");_proxies.Add(n);return n;
        }
        private void WriteProxyManifest()
        {
            // Publish a complete unique batch atomically. The native watcher must
            // acknowledge this exact SHA256, never a stale batch or partial file.
            string batchId=Guid.NewGuid().ToString("N");
            string temporary=ProxyManifest+"."+batchId+".tmp";
            using(var writer=new StreamWriter(new FileStream(temporary,FileMode.CreateNew,FileAccess.Write,FileShare.Read)))
            {
                writer.WriteLine("runid,batch_id,keep_id,index,source_id,target_id,region,zone,source_x,source_y,source_z,target_x,target_y,target_z,model,size,nominal_eye,settle_ms,utc");
                for(int i=_row;i<_groups[_group].Count;i++)
                {
                    Row r=_groups[_group][i];
                    writer.WriteLine("\""+_input.Replace("\"","\"\"")+"\","+batchId+","+r.Keep+","+r.Index+","+r.Source.ObjectID+","+r.Target.ObjectID+","+r.Region+","+r.Zone+","+
                        r.Source.X+","+r.Source.Y+","+r.Source.Z+","+r.Target.X+","+r.Target.Y+","+r.Target.Z+",920,50,60,"+ProxySettleMilliseconds+","+DateTime.UtcNow.ToString("O"));
                }
            }
            _batchHash=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(temporary)));
            _nativeReady=false;
            File.Move(temporary,ProxyManifest,true);
        }
        private void Record(Row r,string status,string server,string client,long elapsed,string detail)
        {
            if(r==null)return;
            _writer.WriteLine(r.Csv+","+(r.Source==null?0:r.Source.ObjectID)+","+(r.Target==null?0:r.Target.ObjectID)+","+server+","+client+","+status+","+elapsed+","+_player.X+","+_player.Y+","+_player.Z+",920,50,60,"+DateTime.UtcNow.ToString("O")+",\""+detail.Replace("\"","\"\"")+"\","+_nativeReady+","+_batchHash);
        }
        private void Restore(string reason)
        {
            if(_restoring||_finished)return;
            if(reason!="Complete"&&Current!=null){_unknown++;try{Record(Current,"Aborted","","",0,reason);}catch(Exception e){reason+="; output failure: "+e.Message;}}
            _reason=reason;_busy=false;_restoring=true;_restoreSent=false;Cleanup();WriteProgress();
        }
        private int RestoreTick()
        {
            if(!Playing()){WriteProgress();return 500;}
            if(!_restoreSent)
            {
                _player.TempProperties.SetProperty(GamePlayer.DEBUG_MODE_PROPERTY,_debug);_player.Out.SendDebugMode(_debug);
                if(!_player.MoveTo(_region,_x,_y,_z,_heading)){WriteProgress();return 500;}
                _restoreSent=true;_deadline=Environment.TickCount64+30000;_teleportTick=GameLoop.GameLoopTime;return 1000;
            }
            if(_player.CurrentRegionID!=_region||!Near(_player.X,_player.Y,_player.Z,_x,_y,_z,64,96))
            {if(Environment.TickCount64>_deadline){_restoreSent=false;WriteProgress();}return 500;}
            if(_target!=null&&_target.ObjectState==GameObject.eObjectState.Active&&ReferenceEquals(_target.CurrentRegion,_player.CurrentRegion))_player.TargetObject=_target;
            else _player.TargetObject=null;
            _restored=true;_restoring=false;_finished=true;_writer.Dispose();WriteProgress();return 0;
        }
        private void Cleanup(){try{_session?.Dispose();}finally{_session=null;DeleteProxies();}}
        private void DeleteProxies(){foreach(var n in _proxies){try{n.Delete();}catch(Exception e){_reason+="; proxy cleanup failed: "+e.Message;}}_proxies.Clear();}
        private void WriteProgress()
        {
            try { File.WriteAllText(Progress,DateTime.UtcNow.ToString("O")+"\n"+Status()+"\ninput="+_input+"\nstarted="+_started.ToString("O")+"\nrestore="+_region+","+_x+","+_y+","+_z+","+_heading+"\n"); } catch(IOException e) { _reason="Progress write failed: "+e.Message+"; "+_reason; }
        }
    }
}
