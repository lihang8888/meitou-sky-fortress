// SPDX-License-Identifier: GPL-3.0-or-later
using System.Numerics;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Meitou.Data.Ogre;
using Meitou.Data.World;
using Meitou.Modding;
using Meitou.Simulation;

namespace SkyFortressLab;

// Give the renderer its own cache entry for deck-house shells. Keep the
// placement, source asset, material resolver and land variant untouched.
internal static class DeckFoundations
{
    const string Prefix="SkyFortressDeck/";
    internal const float Bottom=-1;
    static volatile string[] houses=[];
    internal static void Observe(WorldSnapshot snapshot)=>houses=snapshot.Extra<ShipView>()?.Houses ?? [];

    internal static void Install(Harmony harmony)
    {
        var game=typeof(ModMeshes).Assembly;
        var streamer=game.GetType("Meitou.Game.Rendering.Objects.ObjectStreamer",true)!;
        var sync=game.GetType("Meitou.Game.Host.WorldSync.BuildingSync",true)!;
        harmony.Patch(AccessTools.Method(typeof(OgreMeshReader),"ReadFile",[typeof(string),typeof(bool)]),
            postfix:new HarmonyMethod(typeof(DeckFoundations),nameof(TrimLoaded)));
        harmony.Patch(AccessTools.Method(typeof(AssetLocator),"Find",[typeof(string),typeof(string).MakeByRefType()]),
            prefix:new HarmonyMethod(typeof(DeckFoundations),nameof(Locate)));
        harmony.Patch(AccessTools.Method(sync,"DiffBuildings"),
            prefix:new HarmonyMethod(typeof(DeckFoundations),nameof(Observe)));
        // Install the matching material key before enabling clipped meshes.
        var renderer=game.GetType("Meitou.Game.Rendering.Objects.WorldObjectRenderer",true)!;
        harmony.Patch(AccessTools.Method(renderer,"Resolve"),
            transpiler:new HarmonyMethod(typeof(DeckFoundations),nameof(SeparateMaterials)));
        harmony.Patch(AccessTools.Method(streamer,"Make"),
            transpiler:new HarmonyMethod(typeof(DeckFoundations),nameof(Separate)));
    }

    internal static string Key(PlacedMesh p)=>p.IsBottomFloor && !p.Interior && p.DoorIndex<0 &&
        houses.Contains(p.PlacementId) ? Prefix+p.MeshPath : p.MeshPath;

    static IEnumerable<CodeInstruction> Separate(IEnumerable<CodeInstruction> code)
    {
        var read=AccessTools.PropertyGetter(typeof(PlacedMesh),nameof(PlacedMesh.MeshPath));
        foreach(var op in code)
        {
            if (op.Calls(read))
            {
                op.opcode=OpCodes.Call;
                op.operand=AccessTools.Method(typeof(DeckFoundations),nameof(Key));
            }
            yield return op;
        }
    }

    // Resolve can run much later than Make, after a berth change. Use the
    // actual mesh key, never the current ship roster. A fully clipped ramp
    // has zero parts, so its material array cannot serve the land mesh.
    // Keep the original placement path for texture and material lookup.
    static string MaterialKey(string original,string meshKey)=>
        meshKey.StartsWith(Prefix,StringComparison.Ordinal) ? meshKey : original;

    static IEnumerable<CodeInstruction> SeparateMaterials(IEnumerable<CodeInstruction> code,
        System.Reflection.MethodBase original)
    {
        var mesh=AccessTools.Field(original.GetParameters()[0].ParameterType,"Mesh");
        var key=AccessTools.Field(mesh.FieldType,"Key");
        var path=AccessTools.PropertyGetter(typeof(PlacedMesh),nameof(PlacedMesh.MeshPath));
        var select=AccessTools.Method(typeof(DeckFoundations),nameof(MaterialKey));
        int matches=0;
        foreach(var op in code)
        {
            yield return op;
            if (!op.Calls(path)) continue;
            matches++;
            yield return new(OpCodes.Ldarg_1);
            yield return new(OpCodes.Ldfld,mesh);
            yield return new(OpCodes.Ldfld,key);
            yield return new(OpCodes.Call,select);
        }
        if (matches!=1) throw new InvalidOperationException("Unexpected renderer material cache layout");
    }

    // The decoder passes the resolved path directly to ReadFile. Mark a
    // distinct string instance, never the shared path or the worker thread.
    // Other jobs can load the same file simultaneously for ground buildings.
    static readonly ConditionalWeakTable<string,object> deckReads=new();
    static readonly object marker=new();
    static bool Locate(AssetLocator __instance,string name,ref string how,ref string? __result)
    {
        if (!name.StartsWith(Prefix,StringComparison.Ordinal)) return true;
        var original=__instance.Find(name[Prefix.Length..],out how);
        if (original==null) return false;
        __result=new string(original.AsSpan());
        deckReads.Add(__result,marker);
        return false;
    }

    // The decoder owns fresh buffers here, before welding and LOD creation.
    // The top of a stair and its buried skirt can be in the same submesh.
    internal static void Trim(OgreMesh mesh)
    {
        if (mesh.Bounds is { Min.Y: >=Bottom } || mesh.SkeletallyAnimated || mesh.Poses.Count!=0 || mesh.BoneAssignments.Count!=0 ||
            mesh.SubMeshes.Any(s=>s.BoneAssignments.Count!=0 || s.Operation!=OgreOperationType.TriangleList)) return;
        var cuts=new Dictionary<OgreVertexData,Section>();
        var indices=new List<OgreIndexBuffer>();
        bool changed=false;
        foreach(var part in mesh.SubMeshes)
        {
            var data=part.UseSharedVertices ? mesh.SharedVertexData : part.VertexData;
            if (data==null || part.Indices.Indices.Length%3!=0) return;
            if (!cuts.TryGetValue(data,out var cut))
            {
                if (data.Find(OgreVertexSemantic.Position,0) is not {Type:OgreVertexElementType.Float3} ||
                    data.ReadPositions() is not { } points) return;
                cuts[data]=cut=new Section(points);
            }
            indices.Add(cut.Clip(part.Indices));
            changed|=cut.Changed;
        }
        if (!changed) return;

        // Shared submeshes must agree on vertex numbers. Old LOD indices
        // cannot address the clipped streams, so let Meitou regenerate them.
        Vector3 min=new(float.PositiveInfinity),max=new(float.NegativeInfinity);
        float radius=0;
        foreach(var (data,cut) in cuts)
        {
            cut.Rebuild(data);
            foreach(var p in data.ReadPositions() ?? [])
            {
                min=Vector3.Min(min,p);
                max=Vector3.Max(max,p);
                radius=Math.Max(radius,p.LengthSquared());
            }
        }
        for(int i=0;i<indices.Count;i++) mesh.SubMeshes[i].Indices=indices[i];
        mesh.Lod=null;
        mesh.Bounds=radius>0 ? new(min,max,MathF.Sqrt(radius)) : new(Vector3.Zero,Vector3.Zero,0);
    }

    // Intersect each triangle with y >= Bottom, keeping the original winding.
    // Never fill the cut with a horizontal face. Share a cut only across an
    // indexed edge, as coincident positions may have different UVs or normals.
    sealed class Section(Vector3[] points)
    {
        readonly Dictionary<(uint,uint),uint> edges=new();
        readonly List<(uint A,uint B,float T)> vertices=[];
        public bool Changed { get; private set; }

        uint Vertex(uint a,uint b)
        {
            if (a>b) (a,b)=(b,a);
            if (edges.TryGetValue((a,b),out uint id)) return id;
            id=(uint)vertices.Count;
            vertices.Add((a,b,a==b ? 0 : (Bottom-points[a].Y)/(points[b].Y-points[a].Y)));
            return edges[(a,b)]=id;
        }

        public OgreIndexBuffer Clip(OgreIndexBuffer source)
        {
            var input=source.Indices;
            var output=new List<uint>(input.Length);
            Span<uint> polygon=stackalloc uint[4];
            for(int i=0;i<input.Length;i+=3)
            {
                int n=0;
                uint a=input[i+2];
                for(int j=0;j<3;j++)
                {
                    uint b=input[i+j];
                    float y=points[a].Y,z=points[b].Y;
                    if (y<Bottom && z>Bottom || y>Bottom && z<Bottom) polygon[n++]=Vertex(a,b);
                    if (z>=Bottom) polygon[n++]=Vertex(b,b);
                    else Changed=true;
                    a=b;
                }
                for(int j=2;j<n;j++)
                {
                    output.Add(polygon[0]);
                    output.Add(polygon[j-1]);
                    output.Add(polygon[j]);
                }
            }
            return new(source.Is32Bit || vertices.Count>ushort.MaxValue,output.ToArray());
        }

        public void Rebuild(OgreVertexData data)
        {
            data.VertexCount=(uint)vertices.Count;
            foreach(var (stream,buffer) in data.Buffers.ToArray())
            {
                int stride=buffer.VertexSize;
                var bytes=new byte[vertices.Count*stride];
                var elements=data.Elements.Where(e=>e.Source==stream).ToArray();
                for(int i=0;i<vertices.Count;i++)
                {
                    var (a,b,t)=vertices[i];
                    var dst=bytes.AsSpan(i*stride,stride);
                    var left=buffer.Data.AsSpan((int)a*stride,stride);
                    var right=buffer.Data.AsSpan((int)b*stride,stride);
                    (t<=.5f ? left : right).CopyTo(dst);
                    if (a==b) continue;
                    foreach(var e in elements)
                    {
                        int offset=e.Offset;
                        if (e.Type is OgreVertexElementType.Colour or OgreVertexElementType.ColourArgb or OgreVertexElementType.ColourAbgr)
                        {
                            for(int k=offset;k<offset+4;k++) dst[k]=(byte)MathF.Round(float.Lerp(left[k],right[k],t));
                            continue;
                        }
                        if (e.Type is <OgreVertexElementType.Float1 or >OgreVertexElementType.Float4) continue;
                        int count=1+(int)e.Type-(int)OgreVertexElementType.Float1;
                        for(int k=0;k<count;k++,offset+=4)
                        {
                            float value=e.Semantic==OgreVertexSemantic.Position && k==1 ? Bottom :
                                float.Lerp(BitConverter.ToSingle(left[offset..]),BitConverter.ToSingle(right[offset..]),t);
                            BitConverter.TryWriteBytes(dst[offset..],value);
                        }
                    }
                }
                data.Buffers[stream]=new(buffer.VertexSize,bytes);
            }
        }
    }

    static void TrimLoaded(OgreMesh __result,string path)
    {
        if (deckReads.TryGetValue(path,out _)) Trim(__result);
    }
}
