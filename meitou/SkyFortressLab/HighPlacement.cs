// SPDX-License-Identifier: GPL-3.0-or-later
using System.Numerics;
using Meitou.Game.Building;
using Meitou.Game.Host;
using Meitou.Simulation.Carriers;
using Meitou.Simulation.Construction;

namespace SkyFortressLab;

internal sealed partial class ShipTown
{
    internal bool CrossesPiece(string id,HighDeck.Piece piece)
    {
        if (!sites.TryGetValue(id,out var f) || f.Site.Container!=null || HighDeck.TypeOf(f.Record)!=null ||
            Math.Abs(f.Pose.Local.Y-piece.Centre.Y)>2) return false;
        // A rotated footprint and a square tile have four separating axes.
        // Testing just the furniture axes incorrectly includes the empty
        // corners of the tile's bounding box in furniture space.
        var inv=Quaternion.Conjugate(f.Pose.Turn);
        float c=Math.Abs(1-2*inv.Y*inv.Y),s=Math.Abs(2*inv.Y*inv.W);
        const float halfTile=15,epsilon=.1f;
        float extentX=halfTile+c*f.Half.X+s*f.Half.Y;
        float extentZ=halfTile+s*f.Half.X+c*f.Half.Y;
        float r=halfTile*(c+s);
        foreach(var tile in piece.Tiles())
        {
            var delta=tile-f.Pose.Local;
            if (Math.Abs(delta.X)>=extentX-epsilon || Math.Abs(delta.Z)>=extentZ-epsilon) continue;
            var d=Vector3.Abs(Vector3.Transform(delta,inv));
            if (d.X<f.Half.X+r-epsilon && d.Z<f.Half.Y+r-epsilon) return true;
        }
        return false;
    }
}

internal static partial class DeckPlacement
{
    // This filter is only used by the local UI. Simulation and saving keep
    // all floors, including those temporarily hidden by the player.
    internal static int Roof=HighDeck.Top;
    internal static bool HiddenHigh(float y)=>y>Roof+1 && y>=99;
    static HighDeck high=HighDeck.Empty;

    // BuildQueue is client-local until Confirm. Reuse the projection while
    // the cursor moves. Undo, moving a ghost or removing a parent invalidates it.
    static HighDeck? projected,source;
    static readonly List<HighDeck.Piece> pending=[];
    static HighDeck Project(Deck deck,IReadOnlyList<QueuedGhost> queue)
    {
        bool changed=source!=high;
        int count=0;
        foreach(var g in queue)
        {
            if (HighDeck.TypeOf(g.Building.Id) is not { } k) continue;
            var p=HighDeck.Piece.Pose("",k,deck.ToLocal(g.Position),Quaternion.Conjugate(deck.Rotation)*g.Rotation,false);
            if (count==pending.Count) { pending.Add(p); changed=true; }
            else if (pending[count]!=p) { pending[count]=p; changed=true; }
            count++;
        }
        if (count<pending.Count) { pending.RemoveRange(count,pending.Count-count);changed=true; }
        if (changed)
        {
            source=high;
            var accepted=high.Pieces.ToList();
            foreach(var p in pending)
                if (high.CanAppend(p,accepted)) accepted.Add(p);
            projected=count==0 ? high : new([..accepted],[],high.Mask,preview:true);
        }
        return projected!;
    }

    static void HighSurface(ref PlacementQuery? __result)
    {
        if (__result is {Snapped:true} q && HighDeck.TypeOf(q.Building.Id)!=null)
            __result=q with {Surface=q.Position.Y};
    }

    static bool HighNodes(object __instance,int nodeType,Vector2 centre,float radius,
        List<SnapTarget> ____nodeTargets,List<QueuedGhost> ___BuildQueue)
    {
        if (!HighDeck.Types.Any(k=>k.Node==nodeType)) return true;
        var player=Player.GetValue(__instance);
        if (player==null || Session.GetValue(player) is not ClientSession session) return false;
        var snapshot=session.CurrentSnapshot;
        if (snapshot.Extra<ShipView>()?.Sky is not { } sky ||
            snapshot.CarrierFloors.FirstOrDefault(f=>f.Carrier==Deck.Id) is not {Closed:false} main ||
            Vector2.Distance(centre,new(main.Position.X,main.Position.Z))>radius+HighDeck.SearchRadius ||
            Picking.GetValue(player) is { } pick && Hidden.GetValue(pick) is Func<CarrierId,bool> hide && hide(Deck.Id)) return false;
        high=sky;
        var deck=new Deck(main.Position,main.Rotation);
        var projected=Project(deck,___BuildQueue);
        void Add(FloorNode n)
        {
            if (n.NodeType!=nodeType || HiddenHigh(n.Position.Y)) return;
            if (nodeType==SpanKit.First && pin?.Mode==__instance &&
                (n.Position!=pin.Start.At || MathF.Cos(n.Yaw-HighDeck.Yaw(pin.Start.Dir))<.999f)) return;
            var q=Quaternion.Normalize(deck.Rotation*Quaternion.CreateFromAxisAngle(Vector3.UnitY,n.Yaw));
            ____nodeTargets.Add(new(GhostSnap.CarrierNode,deck.ToWorld(n.Position),q));
        }
        foreach(var n in projected.Roots) Add(n);
        foreach(var level in projected.Levels) foreach(var n in level.Nodes) Add(n);
        return false;
    }

    static string? CheckHigh(PlacementQuery q,HighDeck.Kind k,BuildingSnapshot? hull)
    {
        if (hull==null || !q.Snapped || q.On!=null)
            return k.Root ? "请对准主甲板两舷的蓝点。" : "请对准梯顶或平台边缘的蓝点，可连续铺设蓝图。";
        var deck=new Deck(hull.Position,hull.Rotation);
        var local=deck.ToLocal(q.Position);
        var turn=Quaternion.Conjugate(deck.Rotation)*q.Rotation;
        var p=HighDeck.Piece.Pose("",k,local,turn,false);
        if (!p.FitsFrame())
            return "整块高架都要在飞艇外框内，请换一侧挂点或更小的构件。";
        if (Vector3.DistanceSquared(local,p.At)>.1f || !Project(deck,q.Queued).Allows(p))
            return "请对准可用的梯顶或平台边缘挂点。";
        if (HiddenHigh(p.Centre.Y)) return "请先显示目标层。";
        foreach(var g in q.Queued)
            if (HighDeck.TypeOf(g.Building.Id) is { } other &&
                p.Overlaps(HighDeck.Piece.Pose("",other,deck.ToLocal(g.Position),Quaternion.Conjugate(deck.Rotation)*g.Rotation,false)))
                return "此处已有高架蓝图。";
        return null;
    }

    static string? CheckCamp(PlacementQuery q,Deck deck,Vector3 local)
    {
        if (q.Building.HasInterior && !HighDeck.Canopy(q.Building.Name)) return "封闭房屋请建在主甲板，高架可用帐篷和露天家具。";
        if (HiddenHigh(local.Y)) return "请先显示这一层。";
        if (PlacementCheck.Hull(q) is {Length:>0} hull)
        {
            // Follow the edges at sub-cell intervals, including a seam
            // between separate buildings. A small eave may project past it.
            for(int i=0;i<hull.Length;i++)
            {
                var a=hull[i];
                var b=hull[(i+1)%hull.Length];
                int steps=Math.Clamp((int)MathF.Ceiling(Vector2.Distance(a,b)/10),1,128);
                for(int j=0;j<steps;j++)
                {
                    var pos=Vector2.Lerp(a,b,(float)j/steps);
                    var point=deck.ToLocal(new(pos.X,q.Position.Y,pos.Y));
                    if (!HighDeck.InFrame(point,.1f)) return "建筑底面超出飞艇外框。";
                    if (!high.Built.Any(p=>p.Flat(point,2))) return "建筑底面超出高架，请先扩建。";
                    if (!high.Built.Any(p=>p.Flat(Vector3.Lerp(local,point,.5f),2))) return "请先补齐建筑下方的空隙。";
                }
            }
        }
        return null;
    }
}
