// SPDX-License-Identifier: GPL-3.0-or-later
using System.Numerics;
using Meitou.Simulation;

namespace SkyFortressLab;

internal sealed partial class ShipTown
{
    // Only sites that passed the hull's ownership, record and pose checks
    // participate. Building extents are a broad phase, never proof of a floor.
    internal bool RoomSupport(CabinNavigation? cabins,Vector3 saved,Vector3? projected=null)
    {
        if (cabins==null) return false;
        foreach(var f in sites.Values)
        {
            if (!f.House || f.Inactive || !f.Site.Complete || f.Site.Dismantling || f.Pose.Carrier!=Deck.Id) continue;
            var p=Vector3.Transform(saved-f.Pose.Local,Quaternion.Conjugate(f.Pose.Turn));
            if (Math.Abs(p.X)>f.Half.X+10 || Math.Abs(p.Z)>f.Half.Y+10 || p.Y< -10) continue;
            if (cabins.RecoveryVolume(f.Obstacle()) is not { } volume) continue;
            int? Floor(Vector3 local)
            {
                var at=CabinNavigation.Offset+local;
                if (volume.SurfaceUnder(at+Vector3.UnitY*2) is not { } hit || Math.Abs(hit.Item2-at.Y)>2)
                    return null;
                return hit.Item1;
            }
            if (Floor(saved) is not { } original) continue;
            if (projected is not { } other || Floor(other) is { } current && current!=original) return true;
        }
        return false;
    }

    internal bool SupportsPassenger(CabinNavigation? cabins,Vector3 at)=>
        Hold.On(at,Routes.Links) || OccupiesHigh(at) ||
        Deck.Inside(at.X,at.Z,Routes.Stairs,Terraces) && Math.Abs(at.Y-Deck.Height(at.X,at.Z,Routes.Stairs))<2 ||
        RoomSupport(cabins,at);
}

public sealed partial class Flight
{
    static bool AboveTerrain(World w,Vector3 at)=>
        at.Y>w.Walkability.TerrainHeight(at.X,at.Z)+4;

    static bool Unassigned(CharacterCold c)=>c is {IsPlayer:true,Aboard:null,ModHold:null} &&
        c.CarriedBy.IsNone && c.InSomething==default;

    // Loading can settle feet onto another floor before carriers exist.
    // Require two actual surfaces in one verified house at the same XZ.
    bool ProjectedInRoom(World w,CharacterCold c,Deck deck,Vector3 saved,Vector3 actual)
    {
        if (!Unassigned(c)) return false;
        var expected=deck.ToWorld(saved);
        return Vector3.DistanceSquared(actual,expected with {Y=actual.Y})<=1 &&
            AboveTerrain(w,actual) && AboveTerrain(w,expected) &&
            town.RoomSupport(Cabins,saved,deck.ToLocal(actual));
    }

    // A missing binding is recoverable only while this exact rider still
    // belongs to the crew. Never search the ground for possible passengers.
    bool RestoreBinding(World w,Rider rider,CharacterCold c,int slot,Deck previous)
    {
        if (!Unassigned(c) || rider.Crossing!=0 || rider.Disembark || rider.Saved.IsNone ||
            w.LastingIds.Find(rider.Saved)!=rider.Id || !town.HasHull) return false;
        var actual=w.Characters.Next[slot].Position;
        var expected=previous.ToWorld(rider.Local);
        // The original walk can already have advanced one tick. Compare
        // against the last confirmed ship pose, before this tick's yaw and lift.
        bool nearby=Vector3.DistanceSquared(actual,expected)<=6*6 && AboveTerrain(w,actual) &&
            AboveTerrain(w,expected) && town.SupportsPassenger(Cabins,rider.Local);
        if (!nearby && !ProjectedInRoom(w,c,previous,rider.Local,actual)) return false;
        c.Aboard=rider.Place;
        log?.Invoke($"tick={w.Tick} passenger rebound {rider.Id} local={rider.Local} actual={actual} expected={expected}");
        return true;
    }
}
