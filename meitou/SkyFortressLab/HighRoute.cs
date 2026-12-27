// SPDX-License-Identifier: GPL-3.0-or-later
using System.Numerics;
using Meitou.Simulation;

namespace SkyFortressLab;

internal sealed partial class HighDeck
{
    // A surface cell has all three coordinates. Coincident floors never
    // connect just because their projections touch.
    readonly HashSet<Vector3> cells=[];
    readonly Dictionary<Vector3,List<Vector3>> links=[];
    internal Vector3[] Gates=[];
    void InitPaths()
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
