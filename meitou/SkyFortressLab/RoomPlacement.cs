// SPDX-License-Identifier: GPL-3.0-or-later
using System.Numerics;
using Meitou.Content;
using Meitou.Data;
using Meitou.Data.World;
using Meitou.Game.Building;
using Meitou.Simulation;

namespace SkyFortressLab;

// On a moving carrier the native room picker can miss a stowed house.
// Reconstruct only its real floor and structural predicates in world space.
// The parent, room boundaries, walls and furniture still go through Evaluate.
internal sealed class RoomPlacement(GameInstall install,GameDatabase db)
{
    readonly InteriorCollisions shapes=new(install);
    readonly Dictionary<string,(string Record,Vector3 At,Quaternion Turn,CabinNavigation.Room Room)> cache=[];
    internal int Viewed;
    internal (Vector3 Hit,GhostFloor Floor)? Pick(WorldSnapshot snapshot,Vector3 eye,Vector3 ray,float limit,
        string? parent=null,int? storey=null)
    {
        if (snapshot.Extra<ShipView>() is not { } ship || ship.Houses.Length==0) return null;
        (Vector3,GhostFloor)? result=null;
        foreach(var id in ship.Houses)
        {
            if (parent!=null && id!=parent) continue;
            var site=snapshot.Buildings.FirstOrDefault(b=>b.Id==id);
            if (site==null || site.Carrier!=Deck.Id || !site.Complete || site.Destroyed) continue;
            if (!cache.TryGetValue(id,out var entry) || entry.Record!=site.Record ||
                entry.At!=site.Position || entry.Turn!=site.Rotation)
            {
                if (db.Find(site.Record) is not { } record ||
                    InteriorVolume.For(db,record,site.Id,site.Position,site.Rotation,shapes) is not { } volume) continue;
                var floors=FloorSurfaces.For(db,record,site.Id,site.Position,site.Rotation,volume.Node,shapes);
                cache[site.Id]=entry=(site.Record,site.Position,site.Rotation,new(site.Id,volume,floors));
            }
            // Match the build window's floor arrows, even when the room is
            // stowed and the per-building cutaway still shows another floor.
            int visible=storey ?? Viewed;
            var v=entry.Room.Volume;
            var hit=entry.Room.Floors?.FloorMoveHit(eye,ray,visible,limit) ?? v.FloorMoveHit(eye,ray,visible,limit);
            if (hit is not { } h || h.Item1>=limit || !entry.Room.Supports(h.Item2)) continue;
            int floor=v.FloorAt(h.Item2);
            if (floor>visible || storey.HasValue && floor!=storey) continue;
            var on=new GhostFloor(site.Id,v.Footprint,floor)
            {
                Normal=v.FloorNormal(h.Item2,visible,FloorSurfaces.RayStart),
                Structure=v.StructureCuts,Roof=v.RoofCuts,Ceiling=v.CeilingAbove(h.Item2),
                Covered=!v.KnowsCover || v.Covered(h.Item2),
                FloorY=v.KnowsCover ? (x,z)=>v.HighestFloorUpTo(x,z,floor) : null
            };
            result=(h.Item2,on);
            limit=h.Item1;
        }
        return result;
    }
}
