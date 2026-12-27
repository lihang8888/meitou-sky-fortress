// SPDX-License-Identifier: GPL-3.0-or-later
using System.Numerics;
using Meitou.Simulation.Carriers;

namespace SkyFortressLab;

// A grid in ship space. Only placement/removal invalidates routes; turning
// and translating the ship does not move any grid cell relative to a worker.
internal sealed class DeckRoutes
{
    const int W=153, H=175, Step=10, Sheet=W*H, N=2*Sheet;
    readonly int[] blocked = new int[N];
    int obstacle;
    readonly int[] parent = new int[N], cost = new int[N];
    readonly PriorityQueue<int,int> open = new();
    public int Version { get; private set; }
    public void Clear() { Array.Clear(blocked); obstacle=0; Version++; }

    public Access Links { get; private set; }
    readonly Vector3[] points=Enumerable.Range(0,N).Select(i=>{
        float x=(i%W-W/2)*Step,z=(i%Sheet/W-H/2)*Step;
        return i<Sheet ? Deck.Point(x,z) : new Vector3(x,Hold.Height(x,z),z);
    }).ToArray();
    Vector3 Point(int i)=>points[i];
    public float[] Stairs { get; private set; }=[];
    int terraces;
    public FloorArea[] GalleryAreas {get;private set;}=Deck.GalleryAreas([]);
    public void Rebuild(float[] stairs,Access links=0,int terraces=0)
    {
        this.terraces=terraces;
        Clear();
        Links=links;
        if (Stairs.AsSpan().SequenceEqual(stairs)) return;
        Stairs=stairs;
        GalleryAreas=Deck.GalleryAreas(stairs);
        for(int z=-730;z<=-650;z+=Step)
        for(int x=-410;x<=410;x+=Step)
            points[Cell(new(x,0,z),0)]=Deck.Point(x,z,stairs);
    }
    bool Valid(int i)
    {
        var p=Point(i);
        return i<Sheet ? Deck.Inside(p.X,p.Z,Stairs,terraces) : Hold.Inside(p.X,p.Z,Links);
    }
    static int Cell(Vector3 p,int layer) => layer+Math.Clamp((int)MathF.Round(p.X/Step)+W/2,0,W-1) +
        W*Math.Clamp((int)MathF.Round(p.Z/Step)+H/2,0,H-1);
    int Cell(Vector3 p)
    {
        if (Hold.Below(p))
        {
            var lower=Cell(p,Sheet);
            return Point(lower).Z<=Deck.SternEdge ? lower+W : lower;
        }
        int cell=Cell(p,0);
        // A 10-unit grid can round a point on the edge of a stair to
        // the flat deck beside it. Keep both endpoints on their own side.
        if (p.Z is >Deck.SternFoot and <=Deck.SternEdge && Point(cell).Z>Deck.SternFoot)
            foreach(float x in Stairs)
                if (Deck.OnSternStair(p,x) && !Deck.OnSternStair(Point(cell),x))
                    return cell+Math.Sign(x-Point(cell).X);
        return cell;
    }
    // Only these seams join the two grids. In particular, there is no
    // vertical edge at coincident X/Z coordinates.
    int Seam(int i)
    {
        var p=Point(i);
        float x=Math.Abs(p.X);
        if (i<Sheet)
        {
            if (p.Z==610 && x is >=210 and <=250) return i+Sheet-W;
            if (p.Z==-650 && x is >=370 and <=400) return i+Sheet+W;
            if (x==Hold.SideX && p.Z==60) return i+Sheet-W;
        }
        else
        {
            if (p.Z==600 && x is >=210 and <=250) return i-Sheet+W;
            if (p.Z==-640 && x is >=370 and <=400) return i-Sheet-W;
            if (x==Hold.SideX && p.Z==50) return i-Sheet+W;
        }
        return -1;
    }

    public IEnumerable<Vector3> Landings()
    {
        foreach(int side in new[]{-1,1})
        {
            if ((Links&Hold.Flag(Hold.Door,side))!=0) yield return new(side*390,-48,-670);
            yield return new(side*80,16,570);
            if ((Links&Hold.Flag(Hold.Ladder,side))!=0) yield return new(side*460,16,60);
        }
        foreach(float x in Stairs) yield return new(x,16,-570);
    }

    public void Block(Vector3 at, Quaternion turn, Vector2 half)
    {
        int id=++obstacle;
        var inv = Quaternion.Conjugate(turn);
        float r = half.Length()+Step;
        int layer=Hold.Below(at) ? Sheet : 0;
        int low=Cell(at-new Vector3(r),layer), high=Cell(at+new Vector3(r),layer);
        for (int z=low/W;z<=high/W;z++)
        for (int x=low%W;x<=high%W;x++)
        {
            int i=z*W+x;
            var p=Vector3.Transform(Point(i)-at,inv);
            // The upper and lower exterior floors share a grid. A wide
            // house footprint above the hatch must not close the apron.
            if (layer==0 && Math.Abs(p.Y)>32) continue;
            if (MathF.Abs(p.X)<=half.X+4 && MathF.Abs(p.Z)<=half.Y+4) blocked[i]=blocked[i]==0 ? id : -1;
        }
    }

    public bool Route(Vector3 from, Vector3 to, float reach, Queue<Vector3> path)
    {
        path.Clear();
        if (from==to) return true;
        int start=Cell(from), dest=Cell(to);
        // No obstacles between the endpoints: preserve exact short moves.
        int spans=(int)MathF.Ceiling(Vector3.Distance(from,to)/4);
        bool clear=from.Y==to.Y && start/Sheet==dest/Sheet;
        bool Closed(int k,int previous) => !Valid(k) || (blocked[k]!=0 &&
            !(blocked[start]>0 && blocked[previous]==blocked[start] && blocked[k]==blocked[start]));
        for (int i=1;clear && i<=spans;i++)
        {
            int k=Cell(Vector3.Lerp(from,to,(float)i/spans),start/Sheet*Sheet);
            if (k!=start && (blocked[k]!=0 || !Valid(k) || Point(k).Y!=from.Y)) { clear=false; break; }
        }
        if (clear && blocked[dest]==0 && Valid(dest)) { path.Enqueue(to); return true; }

        // A click inside a hull (or a formation offset rounded over the
        // edge) has no exact free cell. Choose a reachable cell near that
        // point, preferring the approach side. Never substitute the exit
        // or a job's required reach with an arbitrary stopping point.
        bool approach=reach==0 && to!=ShipView.Gate && (blocked[dest]!=0 || !Valid(dest));
        int best=-1;
        float score=float.PositiveInfinity;
        int Priority(int g,float gap)=>g+(int)(gap*(approach ? 5 : 1));
        bool Finish(int index,bool exact)
        {
            var steps = new Stack<Vector3>();
            if (exact) steps.Push(to);
            for (int k=index;k!=start;k=parent[k]) steps.Push(Point(k));
            foreach (var step in steps) path.Enqueue(step);
            return true;
        }
        Array.Fill(cost,int.MaxValue);
        open.Clear();
        cost[start]=0;
        open.Enqueue(start,0);
        while (open.TryDequeue(out int i,out int priority))
        {
            var distance=Vector3.Distance(Point(i),to);
            if (priority!=Priority(cost[i],distance) && i!=start) continue;
            if (best>=0 && priority>=score) break;
            if (i==dest && blocked[i]==0 && Valid(i)) return Finish(i,true);
            if (reach>0 && distance<=reach && Valid(i) && i/Sheet==dest/Sheet && Math.Abs(Point(i).Y-to.Y)<8 && blocked[i]==0) return Finish(i,false);
            if (approach && i/Sheet==dest/Sheet && Math.Abs(Point(i).Y-to.Y)<8 && blocked[i]==0 && Valid(i))
            {
                float value=5*distance+cost[i];
                if (value<score) { best=i; score=value; }
            }
            int seam=Seam(i);
            if (seam>=0 && !Closed(seam,i) && cost[seam]>cost[i]+10)
            {
                cost[seam]=cost[i]+10;
                parent[seam]=i;
                open.Enqueue(seam,Priority(cost[seam],Vector3.Distance(Point(seam),to)));
            }
            for (int z=-1;z<=1;z++)
            for (int x=-1;x<=1;x++)
            {
                if ((x==0 && z==0) || (uint)(i%W+x)>=W || (uint)(i%Sheet/W+z)>=H) continue;
                int next=i+x+z*W;
                if (MathF.Abs(Point(next).Y-Point(i).Y)>8) continue;
                // Do not hop across a stringer beside the last tread just
                // because its height is within a normal grid step.
                if (x!=0 && i<Sheet && Point(i).Z is >Deck.SternFoot and <=Deck.SternEdge &&
                    Point(next).Z is >Deck.SternFoot and <=Deck.SternEdge &&
                    (Point(i).Y==-48)!=(Point(next).Y==-48)) continue;
                if (Closed(next,i) || (x*z!=0 && (Closed(i+x,i) || Closed(i+z*W,i)))) continue;
                int g=cost[i]+(x*z==0 ? 10 : 14);
                if (cost[next]<=g) continue;
                parent[next]=i;
                cost[next]=g;
                open.Enqueue(next,Priority(g,Vector3.Distance(Point(next),to)));
            }
        }
        return best>=0 && Finish(best,false);
    }
}
