// SPDX-License-Identifier: GPL-3.0-or-later
using System.Numerics;
using System.Reflection;
using HarmonyLib;
using Meitou.Simulation;
using Meitou.Simulation.Carriers;
using Meitou.Simulation.Construction;
using Meitou.Simulation.Player;
using Meitou.Data.Gameplay.Ai;

namespace SkyFortressLab;

public sealed partial class Flight
{
    internal static void InstallCamp(Harmony harmony)
    {
        const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
        harmony.Patch(typeof(ConstructionSystem).GetMethod("Apply",flags)!,
            prefix:new HarmonyMethod(typeof(Flight),nameof(CancelCamp)));
        harmony.Patch(typeof(ConstructionSystem).GetMethod("PlaceAll",flags)!,
            prefix:new HarmonyMethod(typeof(Flight),nameof(BeginCamp)),
            postfix:new HarmonyMethod(typeof(Flight),nameof(ClaimCamp)),
            finalizer:new HarmonyMethod(typeof(Flight),nameof(EndCamp)));
        harmony.Patch(typeof(ConstructionSystem).GetMethod("OrderBuild",flags)!,
            prefix:new HarmonyMethod(typeof(Flight),nameof(BuildParents)));
    }

    // CancelSite bypasses both normal dismantling paths.
    static bool CancelCamp(World world,SimCommand command)=>
        command is not CancelSite {Seat:0} cancel ||
        world.Buildings.Find(cancel.Site) is not {Complete:false,Carried:{ } pose} site ||
        pose.Carrier!=Deck.Id || HighDeck.TypeOf(site.Record)==null ||
        world.SystemOf<Flight>()?.MayRemove(world,site)!=false;

    // Native town/road checks look for a carrier beneath each plan. Lend
    // only the validated socket centres for this synchronous placement call.
    // They never enter the snapshot, walk map or furniture placement floors.
    static bool BeginCamp(World world,ref PlaceBuildings place,out CarrierFloor[]? __state)
    {
        __state=null;
        if (place.Seat!=0 || world.Settings.Server!=null || world.SystemOf<Flight>() is not {active:true} f ||
            !place.Plans.Any(b=>HighDeck.TypeOf(b.Record)!=null)) return true;
        var d=f.helm.Pose;
        var sky=f.town.Sky;
        var accepted=sky.Pieces.ToList();
        var plans=new List<PlannedBuilding>();
        var pads=new List<CarrierFloor>();
        foreach(var plan in place.Plans)
        {
            if (HighDeck.TypeOf(plan.Record) is { } k)
            {
                var local=d.ToLocal(plan.Position);
                var q=Quaternion.Conjugate(d.Rotation)*plan.Rotation;
                var p=HighDeck.Piece.Pose("",k,local,q,false);
                if (plan.Parent!=null || !(Vector3.DistanceSquared(local,p.At)<.1f) ||
                    !(Vector3.DistanceSquared(Vector3.Transform(Vector3.UnitZ,q),p.Dir)<.001f) ||
                    !sky.CanAppend(p,accepted)) continue;
                accepted.Add(p);
                var xz=new Vector2(p.At.X,p.At.Z);
                pads.Add(new(Deck.Id,d.Position,d.Rotation,p.At.Y,[new(xz-new Vector2(.4f),xz+new Vector2(.4f))]));
            }
            plans.Add(plan);
        }
        if (plans.Count!=place.Plans.Count)
        {
            world.Post("飞艇 · 已跳过失去连接或重叠的高架蓝图。");
            place=place with {Plans=plans};
        }
        if (pads.Count==0) return plans.Count!=0;
        __state=[..world.CarrierSpaces.Floors.Where(a=>a.Carrier.Owner==Deck.Id.Owner)];
        world.CarrierSpaces.SetFloors(Deck.Id.Owner,[..__state,..pads]);
        return true;
    }

    static void ClaimCamp(World world,PlaceBuildings place,CarrierFloor[]? __state)
    {
        if (__state!=null && world.SystemOf<Flight>() is { } f)
            f.town.ClaimNewSites(world,f.helm.Pose,[place]);
    }
    static void EndCamp(World world,CarrierFloor[]? __state)
    {
        if (__state!=null) world.CarrierSpaces.SetFloors(Deck.Id.Owner,__state);
    }

    internal bool CampReady(BuildSite site)=>town.Sky.WorkSpots.ContainsKey(site.Id);
    internal bool AtCamp(BuildSite site,Vector3 position)=>
        town.Sky.WorkSpots.TryGetValue(site.Id,out var spot) &&
        Math.Abs(helm.Position.Y+spot.Y-position.Y)<=12 &&
        Vector3.DistanceSquared(helm.Pose.ToLocal(position),spot)<=15*15;

    // Confirm normally orders only the last site. Expand its chain in
    // construction order, also when the player orders a distant child later.
    static bool BuildParents(ConstructionSystem __instance,World world,IReadOnlyList<CharacterId> who,
        BuildSite? target,ref bool queued,int faction)
    {
        if (who.Count==0 || target is not {Complete:false} || target.Owner!=faction ||
            HighDeck.TypeOf(target.Record) is not {Root:false} ||
            world.SystemOf<Flight>() is not {active:true} f || world.Settings.Server!=null || f.CampReady(target)) return true;
        var deck=f.helm.Pose;
        var parts=new List<HighDeck.Piece>();
        foreach(var site in world.Buildings.All)
        {
            if (site.Owner!=faction || site.Destroyed || site.Hibernated || site.Dismantling ||
                HighDeck.TypeOf(site.Record) is not { } k) continue;
            var at=site.Carried?.Local ?? deck.ToLocal(site.Position);
            var turn=site.Carried?.Turn ?? Quaternion.Conjugate(deck.Rotation)*site.Rotation;
            if (site.Carried==null && world.CarrierSpaces.OpenAt(site.Position)?.Carrier!=Deck.Id) continue;
            parts.Add(HighDeck.Piece.Pose(site.Id,k,at,turn,site.Complete));
        }
        var child=parts.Find(p=>p.Id==target.Id);
        if (child==null) return true;
        var chain=new Stack<string>();
        while(!child.Kind.Root)
        {
            var parent=parts.Find(p=>p.Complete && p.Joins(child)) ?? parts.Find(p=>p.Joins(child));
            if (parent==null || chain.Count>=parts.Count) return false;
            if (parent.Complete) break;
            chain.Push(parent.Id);
            child=parent;
        }
        foreach(var key in chain)
        {
            foreach(var id in who)
                if (world.Characters.TryResolveNext(id,out int i))
                    PlayerOrders.Give(world,i,new OrderEntry(TaskType.Build,__instance){Site=key},queued);
            queued=true;
        }
        return true;
    }
}
