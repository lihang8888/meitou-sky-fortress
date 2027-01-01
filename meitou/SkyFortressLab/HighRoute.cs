// SPDX-License-Identifier: GPL-3.0-or-later
using System.Numerics;
using Meitou.Simulation;

namespace SkyFortressLab;

internal sealed partial class HighDeck
{
    // A sitting pillow or invisible sitting spot has no solid base.
    // Their fallback placement boxes would seal a tightly furnished camp.
    internal static bool BlocksWalk(string record)=>record is not ("5359-furniture_otto.mod" or "16851-gamedata.base");

    // A surface cell has all three coordinates. Coincident floors never
    // connect just because their projections touch.
    readonly HashSet<Vector3> cells=[];
    readonly Dictionary<Vector3,List<Vector3>> links=[];
    internal Vector3[] Gates=[];
    void InitPaths(List<(Vector3 Tile,Vector3 Dir,Vector3 Side)> seams)
    {
        foreach(var p in Built)
        foreach(var tile in p.Tiles())
        for(int i=-10;i<=10;i+=10)
        for(int j=-10;j<=10;j+=10)
        {
            var c=tile+new Vector3(i,0,j);
            bool Free(Obstacle b)
            {
                var d=Vector3.Abs(Vector3.Transform(c-b.At,Quaternion.Conjugate(b.Turn)));
                return d.Y>12 || d.X>b.Half.X+2 || d.Z>b.Half.Y+2;
            }
            if (Obstacles.All(Free)) cells.Add(c);
        }
        void Join(Vector3 a,Vector3 b)
        {
            if (!links.TryGetValue(a,out var l)) links[a]=l=[];
            if (!links.TryGetValue(b,out var r)) links[b]=r=[];
            l.Add(b); r.Add(a);
        }
        // Opposite 1 m grids are staggered by 0.5 m here. Link only
        // adjacent free cells across the shared half, in both directions.
        foreach(var (tile,dir,side) in seams)
        {
            var a=tile+dir*10;
            var b=tile+dir*20+side*5;
            if (cells.Contains(a) && cells.Contains(b)) Join(a,b);
            a+=side*10;
            b+=side*10;
            if (cells.Contains(a) && cells.Contains(b)) Join(a,b);
        }
        Gates=[..Built.Where(p=>p.Kind.Root).Select(p=>p.At)];
        foreach(var p in Built)
        {
            if (p.Kind.Run==0) continue;
            if (p.Kind.Root) Join(p.At,p.Foot);
            else if (!Built.Any(prev=>prev.Kind.Bare && prev.Joins(p)) &&
                Nearest(p.At,9) is { } a) Join(a,p.Foot);
            if ((!p.Kind.Bare || Built.Any(next=>next.Flat(p.Lip+p.Dir*5))) &&
                Nearest(p.Lip+p.Dir*5,9) is { } b) Join(p.Lip,b);
            Join(p.Foot,p.Lip);
        }
    }

    // A gap can be repaired from either side. The ghost's original socket
    // may be on the isolated floor. Prefer a work surface reachable from a
    // deck gate, retaining the local option for a crew already on that floor.
    void InitWorkSpots()
    {
        HashSet<Vector3>? reachable=null;
        bool Connected(Vector3 p)
        {
            if (reachable==null)
            {
                reachable=new(Gates);
                Queue<Vector3> open=new(Gates);
                while(open.TryDequeue(out var v))
                    foreach(var next in Adjacent(v)) if (reachable.Add(next)) open.Enqueue(next);
            }
            return Ends(p,9).Any(reachable.Contains);
        }
        foreach(var part in Pieces)
        {
            if (part.Kind.Root) { WorkSpots[part.Id]=part.At; continue; }
            var parent=Array.Find(Built,p=>p!=part && p.Joins(part));
            Vector3? spot=parent==null ? null : parent.Kind.Bare ? part.Foot : part.At;
            if (!part.Complete)
            {
                foreach(var other in RepairEdges(part))
                {
                    if (spot.HasValue && Connected(spot.Value)) break;
                    spot??=other;
                    if (Connected(other)) { spot=other; break; }
                }
            }
            if (spot is { } at) WorkSpots[part.Id]=at;
        }
    }

    IEnumerable<Vector3> RepairEdges(Piece part)
    {
        if (part.Kind.Bare)
        {
            var far=part.Lip+part.Dir*Inset;
            if (Built.Any(p=>p.Flat(far)) && Nearest(far,9) is { } end) yield return end;
            else if (links.ContainsKey(part.Lip)) yield return part.Lip;
            yield break;
        }
        foreach(var tile in part.Tiles())
        foreach(var dir in axes)
        {
            var outside=tile+dir*20;
            if (part.Flat(outside)) continue;
            if (Nearest(outside,9) is { } cell && Vector3.Dot(cell-tile,dir)>=20) yield return cell;
            var edge=tile+dir*15;
            if (links.ContainsKey(edge)) yield return edge;
        }
    }

    Vector3? Nearest(Vector3 p,int reach)
    {
        float best=reach*reach+.01f;
        Vector3? closest=null;
        var x0=MathF.Round(p.X/5)*5;
        var z0=MathF.Round(p.Z/5)*5;
        for(int i=-reach/5-1;i<=reach/5+1;i++)
        for(int j=-reach/5-1;j<=reach/5+1;j++)
        {
            var q=new Vector3(x0+i*5,MathF.Round(p.Y),z0+j*5);
            float score=Vector3.DistanceSquared(q,p);
            if (score<best && cells.Contains(q)) { closest=q;best=score; }
        }
        return closest;
    }

    IEnumerable<Vector3> Adjacent(Vector3 p)
    {
        if (links.TryGetValue(p,out var list)) foreach(var item in list) yield return item;
        if (!cells.Contains(p)) yield break;
        foreach(var dir in axes) if (cells.Contains(p+dir*10)) yield return p+dir*10;
    }
    IEnumerable<Vector3> Ends(Vector3 p,int reach)
    {
        if (links.ContainsKey(p)) {yield return p;yield break;}
        foreach(var piece in Built)
            if (piece.Ramp(p,.1f))
            {
                yield return piece.Foot;
                yield return piece.Lip;
                yield break;
            }
        if (Nearest(p,reach) is { } closest) yield return closest;
    }

    internal bool Path(Vector3 from,Vector3 to,float reach,Queue<Vector3> steps)
    {
        steps.Clear();
        if (from==to) return true;
        var goals=Ends(to,10).ToArray();
        if (goals.Length==0 && reach==0) return false;
        var queue=new PriorityQueue<Vector3,float>();
        Dictionary<Vector3,(float Cost,Vector3 Previous)> came=[];
        foreach(var a in Ends(from,24))
        {
            float d=Vector3.Distance(from,a);
            queue.Enqueue(a,d+Vector3.Distance(a,to));
            came[a]=(d,a);
        }
        while(queue.TryDequeue(out var p,out float estimate))
        {
            var cost=came[p].Cost;
            var gap=Vector3.Distance(p,to);
            if (estimate>cost+gap+.01f) continue;
            bool exact=goals.Contains(p);
            if (exact || reach>0 && cells.Contains(p) && gap<=reach && Math.Abs(p.Y-to.Y)<2)
            {
                var path=new Stack<Vector3>();
                if (exact && p!=to) path.Push(to);
                while(true)
                {
                    if (p!=from) path.Push(p);
                    var prev=came[p].Previous;
                    if (p==prev) break;
                    p=prev;
                }
                foreach(var v in path) steps.Enqueue(v);
                return true;
            }
            foreach(var q in Adjacent(p))
            {
                float d=cost+Vector3.Distance(p,q);
                if (came.TryGetValue(q,out var old) && d>=old.Cost) continue;
                queue.Enqueue(q,d+Vector3.Distance(q,to));
                came[q]=(d,p);
            }
        }
        return false;
    }
}

public sealed partial class Flight
{
    bool HighRoute(World w,Rider r)
    {
        var sky=town.Sky;
        bool up=sky.Upper(r.Goal),down=sky.Upper(r.Local);
        r.RoomRoute=false;
        r.Steps.Clear();
        if (up && down && sky.Path(r.Local,r.Goal,r.Reach,r.Steps)) return true;
        var entry=new Queue<Vector3>();
        var exit=new Queue<Vector3>();
        foreach(var a in sky.Gates.OrderBy(g=>Vector3.Distance(g,r.Local)+Vector3.Distance(g,r.Goal)))
        {
            if (down && !sky.Path(r.Local,a,0,entry)) continue;
            foreach(var b in up && down ? sky.Gates : [a])
            {
                if (up && !sky.Path(b,r.Goal,r.Reach,exit)) continue;
                var from=down ? a : r.Local;
                var to=up ? b : r.Goal;
                var leg=new Rider(r.Id,r.Saved,r.Home,from);
                leg.Aim(to,up ? null : r.Work,up ? 0 : r.Reach);
                if (!up) leg.Interacting=r.Interacting;
                if (!DeckPath(w,leg,ladder:up)) continue;
                r.RoomRoute=leg.RoomRoute;
                r.Approach=leg.Approach;
                foreach(var p in entry) r.Steps.Enqueue(p);
                foreach(var p in leg.Steps) r.Steps.Enqueue(p);
                if (up) r.Steps.Enqueue(b);
                foreach(var p in exit) r.Steps.Enqueue(p);
                return true;
            }
        }
        return false;
    }
}
