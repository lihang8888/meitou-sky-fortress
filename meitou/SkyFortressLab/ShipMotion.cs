// SPDX-License-Identifier: GPL-3.0-or-later
using System.Numerics;
using HarmonyLib;
using Meitou.Modding;
using Meitou.Simulation;

namespace SkyFortressLab;

internal static class ShipMotion
{
    // The native renderer normally reserves full-rate poses for portrait
    // subjects. Use the same path for moving crew, preserving native
    // skeleton and attachment transforms.
    static volatile CharacterId[] moving=[];
    internal static void Observe(ShipView? ship)=>moving=ship is {Underway:true} ? ship.Riders : [];
    internal static void Install(Harmony harmony)
    {
        var type=typeof(ModMeshes).Assembly.GetType("Meitou.Game.Host.WorldSync.CharacterFeed",true)!;
        harmony.Patch(AccessTools.Method(type,"Drawn"),
            prefix:new HarmonyMethod(typeof(ShipMotion),nameof(Animate)));
        harmony.Patch(AccessTools.Method(type,"DrawnPlace"),
            postfix:new HarmonyMethod(typeof(ShipMotion),nameof(Place)));
    }

    internal static void InstallTags(Harmony harmony)
    {
        var type=typeof(ModMeshes).Assembly.GetType("Meitou.Game.Ui.StealthView",true)!;
        harmony.Patch(AccessTools.Method(type,"TagAnchor",[typeof(CharacterSnapshot),typeof(Vector3)]),
            prefix:new HarmonyMethod(typeof(ShipMotion),nameof(TagFeet)));
    }

    // Name tags and speech bubbles receive their own UI interpolation.
    // Replace only the input position, leaving head height, tag layout,
    // visibility and offscreen handling to the host.
    internal static void TagFeet(CharacterSnapshot c,ref Vector3 feet)
    {
        var f=frame;
        if (f==null || !c.IsPlayer || !Ordinary(c) || !moving.AsSpan().Contains(c.Id)) return;
        var people=f.Current.Characters;
        int slot=c.Id.Slot;
        if ((uint)slot>=(uint)people.Count || !ReferenceEquals(people[slot],c))
        {
            // Culled snapshots can have holes in the slot order.
            int i=0;
            while(i<people.Count && !ReferenceEquals(people[i],c)) i++;
            if (i==people.Count) return;
        }
        if (!Anchor(f,c,out var target)) return;
        Interlocked.Increment(ref tags);
        Peak(ref tagPeak,Vector3.Distance(feet,target));
        feet=target;
    }

    // Use precisely the two roster samples and the hull transform submitted
    // by Preview. CharacterFeed may run parallel jobs. Publish one immutable
    // frame and never mutate a snapshot or the simulation's position.
    sealed record Frame(WorldSnapshot Current,Deck Pose,float Alpha,CrewInfo[] Before,CrewInfo[] Now);
    static volatile Frame? frame;
    static int peakMillimetres,tags,tagPeak;
    internal static (int,float) TakeTags()=>(Interlocked.Exchange(ref tags,0),Interlocked.Exchange(ref tagPeak,0)*.1f);
    static void Peak(ref int storage,float distance)
    {
        int mm=(int)MathF.Round(Math.Abs(distance)*100);
        int peak=Volatile.Read(ref storage);
        while (mm>peak && Interlocked.CompareExchange(ref storage,mm,peak)!=peak)
            peak=Volatile.Read(ref storage);
    }
    internal static float TakeVerticalCorrection()=>Interlocked.Exchange(ref peakMillimetres,0)*.1f;
    internal static void Prepare(WorldSnapshot previous,WorldSnapshot current,float alpha,Deck? pose)
    {
        frame=pose is { } deck && current.Extra<ShipView>() is {Underway:true} ship &&
              previous.Extra<ShipView>() is { } old && ship.Roster.Length>0
            ? new(current,deck,alpha,old.Roster,ship.Roster) : null;
    }

    static bool Ordinary(CharacterSnapshot c)=>!c.Down && !c.InBed && c.Carry==null &&
        c.CarriedBy.IsNone && c.Ragdoll==null && c.Anchor==null && c.DrawnPose==null;

    internal static bool Align(WorldSnapshot current,CharacterSnapshot c,ref Vector3 at,float? nativeBaseY=null)
    {
        var f=frame;
        if (f==null || !ReferenceEquals(f.Current,current) || !c.IsPlayer || !Ordinary(c)) return false;
        if (!Anchor(f,c,out var target)) return false;
        // Keep foot and pose offsets relative to the native base.
        if (nativeBaseY is { } source)
        {
            float correction=target.Y-source;
            at.Y+=correction;
            Peak(ref peakMillimetres,correction);
        }
        at.X=target.X;
        at.Z=target.Z;
        return true;
    }

    static bool Anchor(Frame f,CharacterSnapshot c,out Vector3 target)
    {
        target=default;
        for(int i=0;i<f.Now.Length;i++)
        {
            var now=f.Now[i];
            if (now.Id!=c.Id) continue;
            if (now.Crossing) return false;
            int j=i;
            if (j>=f.Before.Length || f.Before[j].Id!=c.Id)
                for(j=0;j<f.Before.Length && f.Before[j].Id!=c.Id;j++) {}
            if (j==f.Before.Length || f.Before[j].Crossing) return false;
            var last=f.Before[j].Local;
            target=f.Pose.ToWorld(last+(now.Local-last)*f.Alpha);
            return true;
        }
        return false;
    }

    static void Place(WorldSnapshot current,CharacterSnapshot c,float __2,
        ref (Vector3,float,Quaternion?,CharacterSnapshot?,bool,float) __result)
    {
        if (__result.Item4 is { } prior && !Ordinary(prior)) return;
        if (frame==null) return;
        var source=__result.Item4 is { } old
            ? Meitou.Simulation.Session.Interp.Lerp(old.Position,c.Position,__2) : c.Position;
        Align(current,c,ref __result.Item1,source.Y);
    }

    internal static void Animate(CharacterSnapshot c,ref bool fullRate)
    {
        if (!fullRate && c.IsPlayer && moving.AsSpan().Contains(c.Id)) fullRate=true;
    }
}
