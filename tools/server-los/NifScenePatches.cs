using MNL;
using OpenTK;

/// <summary>Offline native supplemental scene patches (4867fc/48670a/4864f8).</summary>
internal static class NifScenePatches
{
    internal static NiAVObject LoadKeep(Assets assets, string name)
    {
        string Find(string stem) => assets.Find($"frontiers/nifs/{stem}.npk/{stem}.nif", $"frontiers/nifs/{stem}.nif");
        NiAVObject Read(string path, string stem)
        {
            using var reader = new BinaryReader(File.OpenRead(path));
            var file = new NiFile(reader, stem);
            if (!file.Loaded) throw new InvalidDataException($"Incomplete NIF decode: {stem}");
            var root = file.ObjectsByRef.Values.OfType<NiAVObject>().FirstOrDefault();
            if (root == null) throw new InvalidDataException($"Missing scene root: {stem}");
            HashSet<NiAVObject> seen = new();
            while (root.Parent != null)
            {
                if (!seen.Add(root)) throw new InvalidDataException("Cyclic NIF parents");
                root = root.Parent;
            }
            return root;
        }
        var scene = Read(Find(name) ?? throw new FileNotFoundException($"Missing keep NIF {name}"), name);
        for (int i = 0; i < 10; i++)
        {
            string stem = $"{name}_p{i:D2}";
            string path = Find(stem);
            if (path == null) break; // Native stops at the first missing numbered patch.
            Apply(scene, Read(path, stem));
        }
        return scene;
    }

    internal static IEnumerable<NiAVObject> Reachable(NiAVObject root)
    {
        HashSet<NiAVObject> seen = new();
        Stack<NiAVObject> pending = new();
        pending.Push(root);
        while (pending.Count != 0)
        {
            var node = pending.Pop();
            if (!seen.Add(node)) throw new InvalidDataException("Cyclic or shared NIF scene child");
            yield return node;
            if (node is NiNode group && group.Children != null)
                for (int i = group.Children.Length - 1; i >= 0; i--)
                    if (group.Children[i]?.Object is NiAVObject child) pending.Push(child);
        }
    }

    private static NiAVObject Find(NiAVObject root, string name) =>
        Reachable(root).FirstOrDefault(n => string.Equals(n.Name?.Value, name, StringComparison.OrdinalIgnoreCase));

    private static NiNode Path(NiAVObject root, string[] tokens)
    {
        NiAVObject current = Find(root, tokens[0]);
        for (int i = 1; i < tokens.Length && current != null; i++)
            current = (current as NiNode)?.Children?.FirstOrDefault(r =>
                string.Equals(r?.Object?.Name?.Value, tokens[i], StringComparison.OrdinalIgnoreCase))?.Object;
        return current as NiNode;
    }

    internal static void Apply(NiAVObject scene, NiAVObject patch)
    {
        // Native processes the first marker only, renaming it to the final path token.
        var marker = Reachable(patch).FirstOrDefault(n => n.Name?.Value?.StartsWith("__patch_", StringComparison.OrdinalIgnoreCase) == true);
        if (marker != null)
        {
            string[] tokens = marker.Name.Value[8..].Split(',', StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length == 0) throw new InvalidDataException("Empty supplemental NIF patch path");
            marker.Name.Value = tokens[^1];
            var target = Path(scene, tokens);
            var source = Path(patch, tokens);
            if (target != null && source != null) ReplaceChildren(target, source, false);
        }
        else
        {
            foreach (string name in new[] { "pickee", "collidee", "bounding", "visible" })
                if (Find(scene, name) is NiNode target && Find(patch, name) is NiNode source)
                    ReplaceChildren(target, source, true);
        }
    }

    private static void ReplaceChildren(NiNode target, NiNode patch, bool preserveOldTransform)
    {
        // Snapshot because reparenting detaches from patch.Children.
        var incoming = (patch.Children ?? []).ToArray();
        foreach (var reference in incoming)
        {
            var child = reference?.Object;
            if (child?.Name?.Value == null) break; // Native aborts on first null/unnamed child.
            var old = Find(target, child.Name.Value);
            if (old != null)
            {
                // Native invokes detach on target, not the found descendant's parent.
                // A deeper-name match has unproven detach semantics: fail closed.
                if (!ReferenceEquals(old.Parent, target))
                    throw new NotSupportedException("Supplemental NIF replacement matches a non-direct child");
                if (preserveOldTransform)
                {
                    child.Translation = old.Translation;
                    child.Rotation = old.Rotation;
                    // Scale deliberately remains the patch scale.
                }
                target.Children = target.Children.Where(r => !ReferenceEquals(r?.Object, old)).ToArray();
                old.Parent = null;
            }
            if (child.Parent != null)
                child.Parent.Children = child.Parent.Children.Where(r => !ReferenceEquals(r?.Object, child)).ToArray();
            target.Children = (target.Children ?? []).Append(reference).ToArray();
            child.Parent = target;
        }
    }

    internal static void SelfTest()
    {
        static T New<T>() => (T)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(T));
        static NiNode Node(string name, params NiAVObject[] children)
        {
            var node = New<NiNode>(); node.Name = New<NiString>(); node.Name.Value = name;
            node.Scale = 1; node.Rotation = Matrix4.Identity;
            var file = New<NiFile>(); file.ObjectsByRef = new();
            node.Children = new NiRef<NiAVObject>[children.Length];
            for (int i = 0; i < children.Length; i++)
            {
                file.ObjectsByRef[(uint)i] = children[i];
                var reference = new NiRef<NiAVObject>((uint)i); reference.SetRef(file);
                node.Children[i] = reference; children[i].Parent = node;
            }
            return node;
        }
        static void Check(bool value, string message) { if (!value) throw new Exception(message); }
        var old = Node("collidee", Node("old-triangle")); old.Translation = new(3,4,5);
        var target = Node("collisionswitch", old); var root = Node("root", target);
        var replacement = Node("collidee", Node("new-triangle")); replacement.Translation = new(7,8,9); replacement.Scale = 2;
        Apply(root, Node("__patch_collisionswitch", replacement));
        Check(!Reachable(root).Contains(old) && Reachable(root).Contains(replacement), "replace, not union");
        Check(replacement.Parent == target && replacement.Translation == new Vector3(7,8,9) && replacement.Scale == 2, "explicit patch transforms and parent");
        var added = Node("extra"); Apply(root, Node("__patch_collisionswitch", added));
        Check(Reachable(root).Contains(added) && Reachable(root).Contains(replacement), "unmatched child appended");
        var later = Node("collidee"); Apply(root, Node("__patch_collisionswitch", later));
        Check(!Reachable(root).Contains(replacement) && later.Parent == target, "sequential patch replacement");
        var legacyOld = Node("shape"); legacyOld.Translation = new(11,12,13); legacyOld.Rotation = Matrix4.CreateRotationZ(1); legacyOld.Scale = 4;
        var legacy = Node("root", Node("collidee", legacyOld)); var legacyNew = Node("shape"); legacyNew.Scale = 2;
        Apply(legacy, Node("patch", Node("collidee", legacyNew)));
        Check(legacyNew.Translation == legacyOld.Translation && legacyNew.Rotation == legacyOld.Rotation && legacyNew.Scale == 2, "legacy preserves translation/rotation only");
        var pathChild = Node("one"); var pathRoot = Node("root", Node("a", Node("b", pathChild)));
        var pathNew = Node("one"); Apply(pathRoot, Node("a", Node("__patch_a,b", pathNew)));
        Check(Reachable(pathRoot).Contains(pathNew) && !Reachable(pathRoot).Contains(pathChild), "comma-separated path");
        var deeper = Node("root", Node("collidee", Node("nested", Node("shape"))));
        bool rejected = false;
        try { Apply(deeper, Node("patch", Node("collidee", Node("shape")))); } catch (NotSupportedException) { rejected = true; }
        Check(rejected, "unproven descendant replacement fails closed");
        Console.WriteLine("NIF scene patch self-test: 7 checks passed.");
    }
}
