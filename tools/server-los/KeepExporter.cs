using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using MNL;
using OpenTK;

// Offline keep geometry only. Native branch/state evidence is under docs/research/server-los-1127/keeps.
internal sealed class KeepExporter(Assets assets, string output)
{
    internal sealed class Door
    {
        public int Number { get; set; }
        public string ClosedMesh { get; set; }
        public string OpenMesh { get; set; }
        public bool OpenSupported { get; set; }
        public bool IntactPresent { get; set; } = true;
        public bool DestroyedPresent { get; set; } = true;
        public float[] SweptBounds { get; set; }
        public string Error { get; set; }
    }
    internal sealed class Piece
    {
        public bool Supported { get; set; }
        public string Error { get; set; }
        public string IntactMesh { get; set; }
        public string DestroyedMesh { get; set; }
        public bool IntactEmpty { get; set; }
        public bool DestroyedEmpty { get; set; }
        public string ClimbMesh { get; set; }
        public bool ClimbSupported { get; set; }
        public Door[] Doors { get; set; } = [];
    }
    private sealed record Geometry(NiTriBasedGeometry Node, NiGeometryData Data, List<(int,int,int)> Triangles, int State, bool Climb, int Door);

    public bool Run()
    {
        string tiersPath = assets.Find("frontiers/frontiers.mpk/fr_tiers.csv") ?? throw new FileNotFoundException("fr_tiers.csv missing");
        string piecesPath = assets.Find("frontiers/frontiers.mpk/fr_pieces.csv") ?? throw new FileNotFoundException("fr_pieces.csv missing");
        Dictionary<int,string> names = new();
        foreach (string[] row in Rows(piecesPath).Skip(1))
        {
            if (!int.TryParse(row[0], out int id) || id <= 0) continue;
            if (row.Length < 3 || string.IsNullOrWhiteSpace(row[2]) || !names.TryAdd(id,row[2].Trim()))
                throw new InvalidDataException("Malformed or duplicate keep piece row.");
        }
        Dictionary<int,Piece> cache = new();
        var templates = new List<object>();
        var diagnostics = new List<string>();
        HashSet<int> skins = new();
        foreach (string[] row in Rows(tiersPath).Skip(1))
        {
            int skin = Number(row[0]);
            if (!skins.Add(skin) || skin < 0 || skin > 255) throw new InvalidDataException("Invalid/duplicate keep skin.");
            for (int height=0; height<5; height++)
            {
                int pieceId = Number(row.Length > height+2 ? row[height+2] : "")+1;
                names.TryGetValue(pieceId, out string name);
                if (!cache.TryGetValue(pieceId,out Piece piece))
                {
                    try { piece = ExportPiece(pieceId, name ?? throw new InvalidDataException("Missing piece mapping")); }
                    catch (Exception ex) { piece = new() { Error = ex.Message }; diagnostics.Add($"Piece {pieceId} ({name}): {ex.Message}"); }
                    cache.Add(pieceId,piece);
                }
                templates.Add(new { Skin=skin, Height=height, PieceId=pieceId, Piece=name,
                    piece.Supported,piece.Error,piece.IntactMesh,piece.DestroyedMesh,piece.IntactEmpty,piece.DestroyedEmpty,
                    piece.ClimbMesh,piece.ClimbSupported,piece.Doors });
            }
        }
        File.WriteAllText(Path.Combine(output,"keep-catalog.json"),JsonSerializer.Serialize(new {
            Version=1, Complete=true, Coordinates="keep-local-xyz-swizzle-1/32", Templates=templates,
            Policy="Actual NIF collider branches; static plus selected intact/destroyed; optional climb; exact sampled door endpoints where supported; unsupported entries fail closed. Realm independent collision.",
            SourceHashes=assets.InputHashes
        },new JsonSerializerOptions { WriteIndented=true }));
        File.WriteAllText(Path.Combine(output,"keep-export-diagnostics.json"),JsonSerializer.Serialize(new {
            TemplateCount=templates.Count,PieceCount=cache.Count,SupportedPieces=cache.Count(p=>p.Value.Supported),Errors=diagnostics
        },new JsonSerializerOptions { WriteIndented=true }));
        Console.WriteLine($"Keep catalog: {templates.Count} templates, {cache.Count} unique pieces, {cache.Count(p=>p.Value.Supported)} supported. Explicit unsupported entries: {diagnostics.Count}.");
        return true;
    }

    private Piece ExportPiece(int id,string name)
    {
        if (!Regex.IsMatch(name,@"^[a-zA-Z0-9_\-]+$")) throw new InvalidDataException("Unsafe piece filename");
        var scene=NifScenePatches.LoadKeep(assets,name);
        List<Geometry> selected=new();
        bool hasCollider=false;
        foreach (NiObject obj in NifScenePatches.Reachable(scene))
        {
            if (obj is not NiTriBasedGeometry node) continue;
            if (node.Data.Object is not NiGeometryData data) throw new InvalidDataException("Missing triangle data");
            bool collider=false,ignore=false,climb=false;int state=0,door=0;
            HashSet<NiAVObject> visited=new();
            for (NiAVObject ancestor=node;ancestor!=null;ancestor=ancestor.Parent)
            {
                if (!visited.Add(ancestor)) throw new InvalidDataException("Cyclic NIF parents");
                string n=(ancestor.Name.Value??"").ToLowerInvariant();
                ignore |= n.Contains("nopick") || n.StartsWith("bounding");
                collider |= n.StartsWith("collidee") || n=="!collidee_undamaged" || n=="!collidee_damaged" || n.Contains("blockpick") || n.StartsWith("climb") || n.StartsWith("sclimb");
                climb |= n.StartsWith("sclimb");
                if (n=="!collidee_undamaged") { if(state==2)throw new InvalidDataException("Conflicting state ancestry");state=1; }
                if (n=="!collidee_damaged") { if(state==1)throw new InvalidDataException("Conflicting state ancestry");state=2; }
                Match match=Regex.Match(n,@"^door([0-9]{3})$");
                if(match.Success) { int number=int.Parse(match.Groups[1].Value);if(door!=0&&door!=number)throw new InvalidDataException("Nested keep door IDs");door=number; }
            }
            if(ignore||!collider) continue;
            hasCollider=true;
            var triangles=Triangles(data);
            if(triangles.Count==0)continue;
            if(door!=0&&(door<1||door>9||state!=0||climb))throw new NotSupportedException("State-dependent or out-of-range keep door");
            selected.Add(new(node,data,triangles,state,climb,door));
        }
        if(!hasCollider)throw new NotSupportedException("No recognized native collision branch; no visible-mesh fallback for keeps");
        string stem=$"keep-piece-{id:D3}";
        Piece result=new() { Supported=true };
        result.IntactMesh=Write(stem+"-intact",selected.Where(g=>g.Door==0&&!g.Climb&&g.State!=2),null);
        result.DestroyedMesh=Write(stem+"-destroyed",selected.Where(g=>g.Door==0&&!g.Climb&&g.State!=1),null);
        result.IntactEmpty=result.IntactMesh==null;result.DestroyedEmpty=result.DestroyedMesh==null;
        if(selected.Any(g=>g.Climb&&g.State!=0)) result.ClimbSupported=false;
        else { result.ClimbSupported=true;result.ClimbMesh=Write(stem+"-climb",selected.Where(g=>g.Door==0&&g.Climb),null); }
        List<Door> doors=new();
        foreach(int number in selected.Where(g=>g.Door!=0).Select(g=>g.Door).Distinct().Order())
        {
            if(number!=doors.Count+1)throw new NotSupportedException("Gap in collision door numbering; native door discovery stops at first missing node");
            var doorGeometry=selected.Where(g=>g.Door==number).ToArray();
            Door door=new() { Number=number, SweptBounds=SweptBounds(doorGeometry), ClosedMesh=Write(stem+$"-door{number}-closed",doorGeometry,0) };
            if(door.ClosedMesh==null)throw new InvalidDataException("Empty closed door collision");
            try { door.OpenMesh=Write(stem+$"-door{number}-open",doorGeometry,2);door.OpenSupported=door.OpenMesh!=null; }
            catch(Exception ex) { door.Error=ex.Message; }
            doors.Add(door);
        }
        result.Doors=doors.ToArray();
        return result;
    }

    // A rotation-invariant enclosing sphere propagated through every ancestor. This covers
    // the entire animation, including intermediate hinge angles, not just its endpoint boxes.
    private static float[] SweptBounds(Geometry[] geometry)
    {
        double maximum=0;
        foreach(Geometry g in geometry)
        {
            double radius=g.Data.Vertices.Max(v=>(double)v.Length);
            for(NiAVObject n=g.Node;n!=null;n=n.Parent)
            {
                double scale=Math.Abs(n.Scale), translation=n.Translation.Length;
                for(NiTimeController c=n.Controller?.Object;c!=null;c=c.NextController?.Object)
                {
                    if(c is not NiKeyframeController k || k.Data?.Object is not NiKeyframeData d)
                        throw new NotSupportedException("Cannot bound unknown door animation controller");
                    if(d.Scales?.Values?.Length>0)
                    {
                        var keys=d.Scales.Values;
                        if(d.Scales.Interpolation==eKeyType.TBC_KEY)throw new NotSupportedException("Cannot bound TBC door scale");
                        double duration=Math.Max(1,keys[^1].Time-keys[0].Time);
                        scale=Math.Max(scale,keys.Max(v=>Math.Abs((double)v.Value))+duration*keys.Max(v=>Math.Abs((double)v.Forward)+Math.Abs((double)v.Backward)));
                    }
                    if(d.Translations?.Values?.Length>0)
                    {
                        var keys=d.Translations.Values;
                        if(d.Translations.Interpolation==eKeyType.TBC_KEY)throw new NotSupportedException("Cannot bound TBC door translation");
                        double duration=Math.Max(1,keys[^1].Time-keys[0].Time);
                        translation=Math.Max(translation,keys.Max(v=>(double)v.Value.Length)+duration*keys.Max(v=>(double)v.Forward.Length+v.Backward.Length));
                    }
                }
                // NIF rotation matrices should be orthonormal; retain a safe operator-norm
                // bound even if a source matrix contains additional stretch.
                Matrix4 r=n.Rotation;
                double row=Math.Max(Math.Abs(r.M11)+Math.Abs(r.M12)+Math.Abs(r.M13),Math.Max(Math.Abs(r.M21)+Math.Abs(r.M22)+Math.Abs(r.M23),Math.Abs(r.M31)+Math.Abs(r.M32)+Math.Abs(r.M33)));
                double col=Math.Max(Math.Abs(r.M11)+Math.Abs(r.M21)+Math.Abs(r.M31),Math.Max(Math.Abs(r.M12)+Math.Abs(r.M22)+Math.Abs(r.M32),Math.Abs(r.M13)+Math.Abs(r.M23)+Math.Abs(r.M33)));
                radius=radius*scale*Math.Max(1,Math.Sqrt(row*col))+translation;
            }
            maximum=Math.Max(maximum,radius);
        }
        float bound=(float)(maximum/32+0.01);
        if(!float.IsFinite(bound))throw new InvalidDataException("Nonfinite swept door bounds");
        return [-bound,-bound,-bound,bound,bound,bound];
    }

    private string Write(string stem,IEnumerable<Geometry> source,float? time)
    {
        Geometry[] geometry=source.ToArray();if(geometry.Length==0)return null;
        string file=stem+".obj",path=Path.Combine(output,file);
        using(var writer=new ObjWriter(path))
        {
            foreach(Geometry g in geometry)
            {
                Matrix4 matrix=Matrix4.Identity;
                for(NiAVObject n=g.Node;n!=null;n=n.Parent) matrix*=Local(n,time);
                var vertices=new Vector3[g.Data.Vertices.Length];
                for(int i=0;i<vertices.Length;i++)vertices[i]=Vector3.TransformPosition(g.Data.Vertices[i],matrix);
                writer.Write(g.Node.Name.Value??"collision",vertices,g.Triangles);
            }
        }
        _=DOL.GS.LosCollisionMesh.Load(path); // Actual runtime parser/BVH validation, never emit unreadable meshes.
        return file;
    }

    internal static Matrix4 Local(NiAVObject node,float? time)
    {
        Matrix4 rotation=node.Rotation;Vector3 translation=node.Translation;float scale=node.Scale;
        HashSet<NiTimeController> seen=new();bool sampled=false;
        for(NiTimeController controller=node.Controller?.Object;controller!=null;controller=controller.NextController?.Object)
        {
            if(!seen.Add(controller))throw new InvalidDataException("Cyclic controller chain");
            if(controller is not NiKeyframeController keyframe)throw new NotSupportedException($"Unmodeled collision controller {controller.GetType().Name}");

            if(sampled)throw new NotSupportedException("Multiple position controllers on a collision ancestor");sampled=true;
            NiKeyframeData data=keyframe.Data?.Object??throw new NotSupportedException("Missing legacy keyframe data");
            if(!float.IsFinite(controller.Frequency)||!float.IsFinite(controller.Phase)||!float.IsFinite(controller.StartTime)||!float.IsFinite(controller.StopTime)||controller.StopTime<controller.StartTime)throw new InvalidDataException("Invalid animation clock");
            if(((controller.Flags>>1)&3)!=2)throw new NotSupportedException("Only native clamped door endpoint controllers are supported");
            if(!time.HasValue && !Constant(data))throw new NotSupportedException("Time-varying collision outside a keep door");
            float t=Math.Clamp((time??0)*controller.Frequency+controller.Phase,controller.StartTime,controller.StopTime);
            translation=Sample(data.Translations,t,translation);scale=Sample(data.Scales,t,scale);
            if(data.KeyType==eKeyType.XYZ_ROTATION_KEY)
            {
                if(data.Rotations?.Length!=3)throw new InvalidDataException("Invalid Euler rotation channels");
                float x=Sample(data.Rotations[0],t,0),y=Sample(data.Rotations[1],t,0),z=Sample(data.Rotations[2],t,0);
                // Transpose of native column-vector Rx*Ry*Rz, matching NiLib's transposed matrix reader.
                rotation=Matrix4.CreateRotationZ(-z)*Matrix4.CreateRotationY(-y)*Matrix4.CreateRotationX(-x);
            }
            else if(data.QuaternionKeys?.Length>0)
            {
                QuatKey[] keys=data.QuaternionKeys;int i=KeyIndex(keys.Select(k=>k.Time).ToArray(),t);
                Vector4 q=keys[i].Value;
                if(!float.IsFinite(q.LengthSquared)||Math.Abs(q.LengthSquared-1)>0.01)throw new InvalidDataException("Invalid key quaternion");
                rotation=Matrix4.CreateFromQuaternion(new Quaternion(q.Y,q.Z,q.W,q.X));
            }
        }
        if(!float.IsFinite(scale)||!float.IsFinite(translation.X)||!float.IsFinite(translation.Y)||!float.IsFinite(translation.Z))throw new InvalidDataException("Nonfinite node transform");
        return rotation*Matrix4.CreateScale(scale)*Matrix4.CreateTranslation(translation);
    }
    private static bool Constant(NiKeyframeData d)
    {
        bool floats(KeyGroup<FloatKey> g)=>g?.Values?.Length is not >0 || g.Values.All(k=>k.Value==g.Values[0].Value&&k.Forward==0&&k.Backward==0)&&g.Interpolation!=eKeyType.TBC_KEY;
        bool vectors(KeyGroup<VecKey> g)=>g?.Values?.Length is not >0 || g.Values.All(k=>k.Value==g.Values[0].Value&&k.Forward==Vector3.Zero&&k.Backward==Vector3.Zero)&&g.Interpolation!=eKeyType.TBC_KEY;
        return floats(d.Scales)&&vectors(d.Translations)&&(d.Rotations==null||d.Rotations.All(floats))&&(d.QuaternionKeys?.Length is not >0||d.QuaternionKeys.All(k=>k.Value==d.QuaternionKeys[0].Value));
    }
    private static float Sample(KeyGroup<FloatKey> group,float time,float fallback)
    {
        if(group?.Values?.Length is not >0)return fallback;
        var keys=group.Values;
        for(int i=0;i<keys.Length-1;i++)if(time>keys[i].Time&&time<keys[i+1].Time&&keys[i].Value==keys[i+1].Value&&keys[i].Forward==0&&keys[i+1].Backward==0&&group.Interpolation!=eKeyType.TBC_KEY)return keys[i].Value;
        return keys[KeyIndex(keys.Select(k=>k.Time).ToArray(),time)].Value;
    }
    private static Vector3 Sample(KeyGroup<VecKey> group,float time,Vector3 fallback)
    {
        if(group?.Values?.Length is not >0)return fallback;
        var keys=group.Values;
        for(int i=0;i<keys.Length-1;i++)if(time>keys[i].Time&&time<keys[i+1].Time&&keys[i].Value==keys[i+1].Value&&keys[i].Forward==Vector3.Zero&&keys[i+1].Backward==Vector3.Zero&&group.Interpolation!=eKeyType.TBC_KEY)return keys[i].Value;
        return keys[KeyIndex(keys.Select(k=>k.Time).ToArray(),time)].Value;
    }
    private static int KeyIndex(float[] times,float time)
    {
        for(int i=0;i<times.Length;i++)if(!float.IsFinite(times[i])||(i>0&&times[i]<times[i-1]))throw new InvalidDataException("Invalid animation keys");
        if(time<=times[0])return 0;if(time>=times[^1])return times.Length-1;
        for(int i=0;i<times.Length;i++)if(Math.Abs(times[i]-time)<=1e-6)return i;
        throw new NotSupportedException("Door endpoint requires unimplemented between-key interpolation");
    }
    private static List<(int,int,int)> Triangles(NiGeometryData data)
    {
        var result=new List<(int,int,int)>();
        if(data is NiTriShapeData shape)
        {
            foreach(Triangle t in shape.Triangles)result.Add((t.X,t.Y,t.Z));
        }
        else if(data is NiTriStripsData strips)
        {
            foreach(ushort[] strip in strips.Points)
            {
                for(int i=2;i<strip.Length;i++)
                {
                    if(strip[i-2]!=strip[i-1]&&strip[i-1]!=strip[i]&&strip[i]!=strip[i-2])
                        result.Add((i&1)==0?(strip[i-2],strip[i-1],strip[i]):(strip[i-1],strip[i-2],strip[i]));
                }
            }
        }
        else throw new NotSupportedException($"Unsupported triangle payload {data.GetType().Name}");
        foreach(var t in result)if(t.Item1>=data.Vertices.Length||t.Item2>=data.Vertices.Length||t.Item3>=data.Vertices.Length)throw new InvalidDataException("NIF triangle index outside vertex array");
        return result;
    }
    internal static void SelfTest()
    {
        static T New<T>()=>(T)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(T));
        static void Check(bool condition,string message) { if(!condition)throw new Exception(message); }
        static void Reject<T>(Action action) where T:Exception
        { try { action(); } catch(T) { return; } throw new Exception("Expected "+typeof(T).Name); }
        var shape=New<NiTriShapeData>();shape.Vertices=new Vector3[3];shape.Triangles=[new Triangle(0,1,2)];
        Check(Triangles(shape).SequenceEqual(new[]{(0,1,2)}),"shape triangle");
        var strips=New<NiTriStripsData>();strips.Vertices=new Vector3[5];strips.Points=[[0,1,2,3],[0,0,1,2]];
        Check(Triangles(strips).SequenceEqual(new[]{(0,1,2),(2,1,3),(1,0,2)}),"strip winding and degenerate skipping");
        shape.Triangles=[new Triangle(0,1,3)];Reject<InvalidDataException>(()=>Triangles(shape));
        Reject<NotSupportedException>(()=>Triangles(New<NiGeometryData>()));
        var group=New<KeyGroup<FloatKey>>();group.Interpolation=eKeyType.QUADRATIC_KEY;
        var first=New<FloatKey>();first.Time=0;first.Value=2;
        var last=New<FloatKey>();last.Time=3;last.Value=2;
        group.Values=[first,last];
        Check(Sample(group,1,0)==2,"constant interval");
        last.Value=5;Check(Sample(group,3,0)==5,"exact endpoint");
        Reject<NotSupportedException>(()=>Sample(group,1,0));
        var data=New<NiKeyframeData>();data.Scales=group;
        Check(!Constant(data),"varying static track rejected");last.Value=2;
        Check(Constant(data),"constant static track accepted");
        Console.WriteLine("Keep exporter self-test: 9 checks passed.");
    }

    private static IEnumerable<string[]> Rows(string path)=>File.ReadLines(path).Where(l=>!string.IsNullOrWhiteSpace(l)&&!l.StartsWith(';')).Select(l=>l.Split(','));
    private static int Number(string text)
    {
        if(string.IsNullOrWhiteSpace(text))return 0; // Native blank tier cell selects piece index zero.
        if(!int.TryParse(text.Trim(),NumberStyles.Integer,CultureInfo.InvariantCulture,out int n))throw new InvalidDataException("Malformed keep table integer");
        return n;
    }
}
