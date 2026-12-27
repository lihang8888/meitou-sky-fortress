// SPDX-License-Identifier: GPL-3.0-or-later
using System.Numerics;
using Meitou.Simulation.Carriers;

namespace SkyFortressLab;

// Every foundation is built at the inner end, on a completed walk surface.
// Its origin stays there even after the new floor becomes usable.
internal sealed partial class HighDeck
{
    internal sealed record Kind(int Node,string Model,string Name,int Width,int Length,int Run=0,int Rise=0)
    {
        public string Id=>$"{Node}-SkyFortressLab.mod";
        public bool Root=>Node is 100400 or 100428;
        public bool Bare=>Length==0;
        public bool Octagon=>Node==100408;
    }
    internal static readonly Kind[] Types=[
        new(100428,"SkyClimb","气囊登梯",60,0,100,84),
        new(100402,"SkyCamp","高架小平台",60,60),
        new(100404,"SkyLane","高架长平台",60,120),
        new(100406,"SkyMarket","高架大平台",120,120),
        new(100408,"SkyLookout","高架八角台",120,120),
        new(100410,"SkySpan","高架短栈桥",30,60),
        new(100412,"SkyLongSpan","高架长栈桥",30,120),
        new(100430,"SkyFlight","高架楼梯",60,0,60,40),
        new(100432,"SkyStairway","高架长梯",60,0,120,80),
        new(100418,"SkyBroad","高架宽平台",120,60)
    ];
    // Saved sites retain their original landing, floor and model.
    internal static readonly Kind[] Legacy=[
        new(100400,"SkyAscent","气囊登梯（旧式带平台）",60,60,100,84),
        new(100414,"SkySteps","高架楼梯（旧式带平台）",60,60,60,40),
        new(100416,"SkyTallSteps","高架长梯（旧式带平台）",60,60,120,80)
    ];
    static readonly Dictionary<string,Kind> kinds=Types.Concat(Legacy).ToDictionary(k=>k.Id);
    internal static Kind? TypeOf(string id)=>kinds.GetValueOrDefault(id);
    internal static bool Canopy(string? name)=>name!=null &&
        (name.Contains("帐篷") || name.Contains("帳篷") || name.Contains("tent",StringComparison.OrdinalIgnoreCase));
    internal const int Inset=5,Top=300;
    static readonly Vector3[] axes=[Vector3.UnitX,-Vector3.UnitX,Vector3.UnitZ,-Vector3.UnitZ];
    internal static float Yaw(Vector3 dir)=>MathF.Atan2(dir.X,dir.Z);
    internal static Vector3 Round(Vector3 p)=>new(MathF.Round(p.X),MathF.Round(p.Y),MathF.Round(p.Z));
    internal sealed record Piece(string Id,Kind Kind,Vector3 At,Vector3 Dir,bool Complete)
    {
        internal static Piece Pose(string id,Kind k,Vector3 p,Quaternion q,bool built)=>
            new(id,k,Round(p),Round(Vector3.Transform(Vector3.UnitZ,q)),built);
        internal Vector3 Side=>new(Dir.Z,0,-Dir.X);
        internal Vector3 Foot=>At+Dir*Inset;
        internal Vector3 Lip=>Foot+Dir*Kind.Run+Vector3.UnitY*Kind.Rise;
        internal Vector3 Centre=>Lip+Dir*(Kind.Length/2);
        // The 3 m tile centre serves bridges. Both ends of its edge
        // serve wider pieces, including the two flush offsets on a 6 m face.
        internal IEnumerable<(Vector3 At,Vector3 Dir,bool Narrow)> Sockets()
        {
            if (Kind.Bare)
            {
                yield return (Lip-Dir*Inset,Dir,false);
                yield return (Lip-Dir*Inset,Dir,true);
                yield break;
            }
            foreach(var tile in Tiles())
            foreach(var dir in axes)
            {
                if (Flat(tile+dir*20)) continue;
                var edge=tile+dir*(15-Inset);
                var side=new Vector3(dir.Z,0,-dir.X)*15;
                yield return (edge,dir,true);
                yield return (edge-side,dir,false);
                yield return (edge+side,dir,false);
            }
        }
        internal bool Joins(Piece child)
        {
            if (child.At.Y!=Centre.Y || child.Kind.Root) return false;
            if (Kind.Bare) return child.Foot==Lip && child.Dir==Dir;
            return Flat(child.At,.1f) && !Flat(child.Foot+child.Dir*2) &&
                Sockets().Any(s=>s.At==child.At && s.Dir==child.Dir && s.Narrow==(child.Kind.Width==30));
        }
        internal bool Flat(Vector3 p,float margin=0)
        {
            if (Kind.Bare) return false;
            var v=Vector3.Abs(p-Centre);
            float x=Math.Abs(Vector3.Dot(v,Side)),z=Math.Abs(Vector3.Dot(v,Dir));
            return v.Y<2 && x<=Kind.Width*.5f+margin && z<=Kind.Length*.5f+margin &&
                (!Kind.Octagon || x+z<=90+margin);
        }
        internal bool Ramp(Vector3 p,float margin=0)
        {
            if (Kind.Run==0) return false;
            var d=p-Foot;
            float z=Vector3.Dot(d,Dir);
            return z>=-margin && z<=Kind.Run+margin && Math.Abs(Vector3.Dot(d,Side))<=15+margin &&
                Math.Abs(d.Y-z*Kind.Rise/Kind.Run)<2;
        }
        internal bool Holds(Vector3 p)=>Flat(p,.1f) || Ramp(p,.1f);
        internal IEnumerable<Vector3> Tiles()
        {
            for(int x=15-Kind.Width/2;x<Kind.Width/2;x+=30)
            for(int z=15;z<Kind.Length;z+=30)
            {
                var p=Lip+Dir*z+Side*x;
                if (!Kind.Octagon || Math.Abs(x)!=45 || z is >15 and <105) yield return p;
            }
        }
        // Volumes occupied by the deck and by a stair plus headroom.
        internal IEnumerable<(Vector3 C,Vector3 H)> Boxes()
        {
            if (!Kind.Bare) yield return (Centre,FlatHalf);
            if (Kind.Run!=0) yield return ((Foot+Lip)*.5f,StepHalf);
        }
        internal bool Overlaps(Piece b)
        {
            static bool Intersect(Vector3 a,Vector3 half,Vector3 c,Vector3 other)
            {
                var gap=Vector3.Abs(a-c)-half-other;
                return gap.X<0 && gap.Y<0 && gap.Z<0;
            }
            if (Vector3.DistanceSquared(Centre,b.Centre)>360*360) return false;
            var a=FlatHalf;
            var h=b.FlatHalf;
            if (!Kind.Bare && !b.Kind.Bare && Intersect(Centre,a,b.Centre,h)) return true;
            if (!b.Kind.Bare && Kind.Run!=0 && Intersect((Foot+Lip)*.5f,StepHalf,b.Centre,h)) return true;
            if (b.Kind.Run==0) return false;
            var mid=(b.Foot+b.Lip)*.5f;
            return !Kind.Bare && Intersect(Centre,a,mid,b.StepHalf) ||
                Kind.Run!=0 && Intersect((Foot+Lip)*.5f,StepHalf,mid,b.StepHalf);
        }
        Vector3 FlatHalf=>Vector3.Abs(Side)*(Kind.Width/2)+Vector3.Abs(Dir)*(Kind.Length/2)+Vector3.UnitY*18;
        Vector3 StepHalf=>Vector3.Abs(Side)*15+Vector3.Abs(Dir)*(Kind.Run/2)+Vector3.UnitY*(18+Kind.Rise*.5f);
        internal bool Clear(int terraces)
        {
            if (Centre.Y>Top || (!Kind.Root && At.Y<100) || !axes.Contains(Dir)) return false;
            foreach(var (c,h) in Boxes())
            {
                float x=Math.Abs(c.X),z=Math.Abs(c.Z);
                if (x+h.X>810 || z+h.Z>570 || x+h.X>720 && z+h.Z>190) return false;
                if (x+h.X>530 && z-h.Z<190 && (terraces&Deck.Side(c.X))!=0 && c.Y-h.Y<120) return false;
                // Keep the side hatch unobstructed at the ascent's foot.
                if (Kind.Root && Math.Abs(At.Z-65)<35) return false;
            }
            return true;
        }
    }

    internal readonly Piece[] Pieces;
    internal readonly Piece[] Built;
    internal readonly FloorNode[] Roots;
    internal readonly (int Height,FloorArea[] Areas,FloorNode[] Nodes)[] Levels;
    internal readonly List<(Vector3 At,float Yaw,int Variant)> Rails=[];
    internal readonly List<(Vector3 At,float Yaw)> Patches=[];
    internal readonly record struct Obstacle(Vector3 At,Quaternion Turn,Vector2 Half);
    internal readonly Obstacle[] Obstacles;
    internal static readonly HighDeck Empty=new([],[],0);
    internal readonly FloorNode[] MainNodes;
    internal readonly int Mask;
    // The worker stands on the actual stair lip even though the mount
    // origin sits half a metre behind it. Recompute only on layout changes.
    internal readonly Dictionary<string,Vector3> WorkSpots=new();
    // Blueprints contribute sockets only. Floors, rail openings, boarding
    // and support legs are derived from completed geometry exclusively.
    internal HighDeck(Piece[] pieces,Obstacle[] obstacles,int terraces,bool preview=false)
    {
        Pieces=pieces;
        Mask=terraces;
        Built=[..pieces.Where(p=>p.Complete)];
        Obstacles=obstacles;
        if (!preview) foreach(var p in Built)
        {
            if (p.Kind.Bare) continue;
            uint seed=2166136261;
            foreach(char c in p.Id) seed=unchecked((seed^c)*16777619);
            Patches.Add((p.Centre+p.Dir*((int)(seed%31)-15)+p.Side*((int)(seed%15)-7),Yaw(p.Dir)+(seed%5-2f)*.21f));
        }
        List<FloorNode> roots=[];
        foreach(int sign in new[]{-1,1})
        foreach(int z in new[]{-120,0,120})
        {
            var dir=Vector3.UnitX*sign;
            var p=new Piece("",Types[0],new(sign*525,16,z),dir,false);
            if (p.Clear(terraces) && !pieces.Any(p.Overlaps)) roots.Add(new(p.Kind.Node,p.At,Yaw(dir)));
        }
        Roots=[..roots];
        MainNodes=[..Deck.UpperNodes,..Roots];
        List<(int,FloorArea[],FloorNode[])> levels=[];
        foreach(var group in pieces.GroupBy(p=>(int)p.Centre.Y))
        {
            var tiles=group.Where(p=>p.Complete).SelectMany(p=>p.Tiles()).ToHashSet();
            List<FloorArea> areas=[];
            List<FloorNode> nodes=[];
            var seen=new HashSet<(Vector3,Vector3,int)>();
            if (!preview) foreach(var tile in tiles)
            {
                var xz=new Vector2(tile.X,tile.Z);
                areas.Add(new(xz-new Vector2(15),xz+new Vector2(15)));
                foreach(var dir in axes)
                {
                    if (tiles.Contains(tile+dir*30)) continue;
                    var edge=tile+dir*15;
                    bool passage=Built.Any(p=>p.Kind.Run>0 &&
                        ((p.Dir==dir && Vector3.DistanceSquared(p.Foot,edge)<=225) ||
                        (p.Dir==-dir && Vector3.DistanceSquared(p.Lip,edge)<=225)));
                    if (passage || group.Any(p=>p.Complete && p.Kind.Octagon && p.Flat(edge+dir*5))) continue;
                    Rails.Add((edge,Yaw(dir),Math.Abs((int)(tile.X*11+tile.Z*7+tile.Y)/10)%3));
                }
            }
            foreach(var p in group)
            foreach(var (at,dir,narrow) in p.Sockets())
            foreach(var k in Types)
            {
                if (k.Root || narrow!=(k.Width==30) || !seen.Add((at,dir,k.Node))) continue;
                var next=new Piece("",k,at,dir,false);
                if (next.Clear(terraces) && !pieces.Any(next.Overlaps)) nodes.Add(new(k.Node,at,Yaw(dir)));
            }
            levels.Add((group.Key,[..areas],[..nodes]));
        }
        Levels=[..levels];
        if (!preview)
        {
            foreach(var child in pieces)
            {
                if (child.Kind.Root) WorkSpots[child.Id]=child.At;
                else if (Array.Find(Built,p=>p!=child && p.Joins(child)) is { } parent)
                    WorkSpots[child.Id]=parent.Kind.Bare ? child.Foot : child.At;
            }
            InitPaths();
            InitSupports();
        }
    }

    internal bool Allows(Piece p)
    {
        var nodes=p.Kind.Root ? Roots : Levels.FirstOrDefault(l=>l.Height==p.At.Y).Nodes;
        return nodes!=null && nodes.Any(n=>n.NodeType==p.Kind.Node && n.Position==p.At &&
            MathF.Cos(n.Yaw-Yaw(p.Dir))>.999f);
    }

    internal bool CanAppend(Piece p,List<Piece> accepted)=>
        p.Clear(Mask) && !accepted.Any(p.Overlaps) &&
        (p.Kind.Root ? Allows(p) : accepted.Any(parent=>parent.Joins(p)));


    internal bool Supports(Vector3 p)
    {
        foreach(var piece in Built) if (piece.Holds(p)) return true;
        return false;
    }
    internal bool Upper(Vector3 p)=>Built.Length!=0 && p.Y>16.01f && Supports(p);
    internal IEnumerable<CarrierFloor> Floors(Deck d)
    {
        foreach(var (y,areas,nodes) in Levels)
            if (areas.Length>0) yield return new(Deck.Id,d.Position,d.Rotation,y,areas){Nodes=nodes};
    }
    internal bool Pick(Deck deck,Vector3 origin,Vector3 ray,float max,out Vector3 at,out float hit)
    {
        var o=deck.ToLocal(origin);
        var d=Vector3.Transform(ray,Quaternion.Conjugate(deck.Rotation));
        hit=max; at=default;
        foreach(var p in Built)
        {
            if (DeckPlacement.HiddenHigh(p.Centre.Y)) continue;
            if (d.Y<-.00001f)
            {
                float t=(p.Centre.Y-o.Y)/d.Y;
                if (t>0 && t<hit && p.Flat(o+d*t)) { at=o+d*t; hit=t; }
            }
            if (p.Kind.Run==0) continue;
            var n=Vector3.UnitY-p.Dir*((float)p.Kind.Rise/p.Kind.Run);
            float den=Vector3.Dot(d,n);
            if (den>=-.00001f) continue;
            float u=Vector3.Dot(p.Foot-o,n)/den;
            if (u>0 && u<hit && p.Ramp(o+d*u)) { at=o+d*u; hit=u; }
        }
        return hit<max;
    }
}
