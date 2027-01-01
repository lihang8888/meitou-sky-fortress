// SPDX-License-Identifier: GPL-3.0-or-later
using System.Reflection;
using System.Numerics;
using Meitou.Simulation.Production;
using HarmonyLib;
using Meitou.Simulation;
using Meitou.Simulation.Construction;
using Meitou.Simulation.Movement;

namespace SkyFortressLab;

public sealed partial class Flight
{
    // Aboard, Meitou consumes CarrierPlace.Walk instead of running its path
    // mover. Ask that mover for the same speed it would choose on land,
    // including run mode, injury, group pace and any mod cap.
    delegate float PathSpeed(MovementSystem system,World world,int slot,in CharacterHot previous,
        in CharacterHot next,CharacterCold cold);
    static readonly PathSpeed SpeedOf=typeof(MovementSystem).GetMethod("PathSpeed",
        BindingFlags.NonPublic|BindingFlags.Instance)!.CreateDelegate<PathSpeed>();

    internal bool AtRoomMachine(BuildSite site,Vector3 delta,float reach)
    {
        if (site.Container is not { } parent || site.Carried is not { } pose) return false;
        var relative=Vector3.Transform(delta,Quaternion.Conjugate(site.Rotation));
        if (!town.InReach(site,relative,reach)) return false;
        var p=CabinNavigation.Offset+pose.Local+Vector3.Transform(relative,pose.Turn);
        var room=Cabins?.Rooms.FirstOrDefault(r=>r.Id==parent);
        return room?.Volume.SurfaceUnder(p+Vector3.UnitY*4) is { } floor && floor.Item1==site.Floor &&
            Math.Abs(floor.Item2-p.Y)<4 && room.Volume.Contains(p,4);
    }

    internal static float Pace(World w,MovementSystem? movement,int slot,CharacterCold cold)
    {
        var next=w.Characters.Next[slot];
        next.Mode=cold.RunSpeed;
        float speed=movement==null ? Math.Min(next.MaxSpeed,SpeedMode.Cap(cold.ModeOverride ?? next.Mode,next.WalkSpeed)) :
            SpeedOf(movement,w,slot,w.Characters.Previous[slot],next,cold);
        return float.IsFinite(speed) ? Math.Max(0,speed) : 0;
    }
}

internal static class CrewAccess
{
    public static void Install(Harmony harmony)
    {
        Flight.InstallCamp(harmony);
        WaterSupply.Install(harmony);
        CargoHooks.Install(harmony);
        const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
        harmony.Patch(typeof(ProductionSystem).GetMethod("AtSite",flags)!,
            prefix:new HarmonyMethod(typeof(CrewAccess),nameof(WorkFloor)));
        harmony.Patch(typeof(ProductionSystem).GetMethod("Near",flags)!,
            postfix:new HarmonyMethod(typeof(CrewAccess),nameof(TradeFloor)));
        harmony.Patch(typeof(ProductionSystem).GetMethod("InTradingReach",flags)!,
            postfix:new HarmonyMethod(typeof(CrewAccess),nameof(InventoryFloor)));
        harmony.Patch(typeof(ProductionSystem).GetMethod("TradesAt",flags)!,
            postfix:new HarmonyMethod(typeof(CrewAccess),nameof(ShopFloor)));
        // SyncPlayerBuildings normally drops every door on a stowed site.
        // The ship relocates the complete fixture set on every pose change.
        harmony.Patch(typeof(Meitou.Simulation.Locks.FixtureRegistry).GetMethod("Doorless",flags)!,
            postfix:new HarmonyMethod(typeof(CrewAccess),nameof(KeepFixtures)));
        foreach(var method in new[]{"DismantleStep","DismantleAtOnce"})
            harmony.Patch(typeof(ConstructionSystem).GetMethod(method,flags)!,
                prefix:new HarmonyMethod(typeof(CrewAccess),nameof(CheckExit)));
        harmony.Patch(typeof(ConstructionSystem).GetMethod("Arrived",flags)!,
            prefix:new HarmonyMethod(typeof(CrewAccess),nameof(BuildAtPanel)));
        harmony.Patch(typeof(ConstructionSystem).GetMethod("OnSiteFloor",flags)!,
            prefix:new HarmonyMethod(typeof(CrewAccess),nameof(OnFloor)));
        harmony.Patch(typeof(ConstructionSystem).GetMethod("EngineerCandidate",flags)!,
            postfix:new HarmonyMethod(typeof(CrewAccess),nameof(Candidate)));
    }

    static bool CheckExit(World world,BuildSite site)=>
        (!site.Complete && HighDeck.TypeOf(site.Record)==null) || !DeckSite(site) || (site.Record is not (Deck.Stair or Hold.Door or Hold.Ladder) && HighDeck.TypeOf(site.Record)==null) ||
        world.SystemOf<Flight>()?.MayRemove(world,site)!=false;

    static void KeepFixtures(BuildSite site,ref bool __result)
    {
        if (DeckSite(site) && site.Record!=ShipTown.Hull) __result=true;
    }

    static bool OnShip(CharacterCold? cold)=>cold?.Aboard?.Carrier==Deck.Id;
    static bool DeckSite(BuildSite site)=>Hold.Ours(site.Carried?.Carrier);
    static bool SameLevel(BuildSite site,Vector3 at)=>Math.Abs(at.Y-site.Position.Y)<=12;
    static bool BuildAtPanel(World world,int slot,in CharacterHot n,(Vector3 At,BuildSite? Site,float Reach) goal,ref bool __result)
    {
        if (goal.Site is not { } site) return true;
        if (site.Carried?.Carrier==Deck.Id && HighDeck.TypeOf(site.Record)!=null)
        {
            __result=OnShip(world.Characters.Cold(slot)) && world.SystemOf<Flight>()?.AtCamp(site,n.Position)==true;
            return false;
        }
        if (site.Carried?.Carrier!=Hold.Id || !Hold.Equipment(site.Record)) return true;
        __result=OnShip(world.Characters.Cold(slot)) && AtPanel(site,n.Position);
        return false;
    }

    static bool AtPanel(BuildSite site,Vector3 at)
    {
        var panel=site.Position-Vector3.Transform(Vector3.UnitZ*50,site.Rotation);
        return SameLevel(site,at) && Vector3.DistanceSquared(panel,at)<=16*16;
    }

    static bool GalleryPanel(BuildSite site,Vector3 at)
    {
        if (site.Carried is not { } pose || pose.Carrier!=Hold.Id || !Hold.Equipment(site.Record)) return false;
        var local=pose.Local+Vector3.Transform(at-site.Position,Quaternion.Conjugate(site.Rotation)*pose.Turn);
        return Hold.OnGallery(pose.Local,local);
    }
    static bool CanTransfer(BuildSite site,Vector3 at)=>site.Carried?.Carrier==Hold.Id && Hold.Equipment(site.Record)
        ? GalleryPanel(site,at) || AtPanel(site,at) : SameLevel(site,at);

    static bool WorkFloor(World world,in CharacterHot n,BuildSite site,Machine m,int slot,ref bool __result)
    {
        if (!DeckSite(site)) return true;
        if (GalleryPanel(site,n.Position)) { __result=true; return false; }
        if (!SameLevel(site,n.Position)) { __result=false; return false; }
        // 0.51 rejects ordinary stowed machines outright, even at zero
        // distance. On this ship Stowed only hides the world-space model.
        // Keep seats, guns and land buildings on native rules. At berth
        // leave the normal interaction markers available as well.
        if ((site.Stowed || site.Container!=null) && site.Carried?.Carrier==Deck.Id &&
            !m.Data.IsSeat && m.Data.Function!=12 && !BallTurret.IsGun(site.Record))
        {
            __result=false;
            if (!site.Complete || site.Destroyed || site.Hibernated || site.Dismantling ||
                slot>=0 && !OnShip(world.Characters.Cold(slot))) return false;
            var delta=n.Position-site.Position;
            float reach=m.Data.UseRange;
            __result=site.Container!=null ? world.SystemOf<Flight>()?.AtRoomMachine(site,delta,reach)==true :
                reach>0 && delta.LengthSquared()<=reach*reach;
            return !__result && !site.Stowed;
        }
        if (site.Carried?.Carrier!=Hold.Id || !Hold.Equipment(site.Record)) return true;
        __result=AtPanel(site,n.Position);
        return false;
    }
    static void TradeFloor(World world,CharacterId who,BuildSite site,bool quiet,ref bool __result)
    {
        if (!__result || !DeckSite(site)) return;
        __result=world.Characters.TryResolveNext(who,out var slot) && OnShip(world.Characters.Cold(slot)) &&
            CanTransfer(site,world.Characters.Next[slot].Position);
        if (!__result && !quiet) world.Post("请走到对应机组的环廊操作台或设备旁。");
    }
    static void InventoryFloor(BuildSite site,Vector3 at,ref bool __result)
    {
        if (!DeckSite(site)) return;
        if (GalleryPanel(site,at)) __result=true;
        else if (__result && !CanTransfer(site,at)) __result=false;
    }
    static void ShopFloor(World world,string site,Vector3 trader,ref Machine? __result)
    {
        if (__result!=null && world.Buildings.Find(site) is { } s && DeckSite(s) && !CanTransfer(s,trader)) __result=null;
    }

    // Outdoor sites are normally reachable from outdoors at any height. For
    // this ship retain the native footprint/range check but require the actual
    // worker to be on the site deck, also for deliveries and dismantling.
    static bool OnFloor(World world,int slot,in CharacterHot n,BuildSite site,ref bool __result)
    {
        bool aboard=OnShip(world.Characters.Cold(slot)), deck=DeckSite(site);
        if (!aboard && !deck) return true;
        if (deck && HighDeck.TypeOf(site.Record)!=null)
        {
            __result=aboard && world.SystemOf<Flight>()?.AtCamp(site,n.Position)==true;
            return false;
        }
        float floor=site.Position.Y;
        if (deck && ShipTown.CeilingFloor(world,site) is { } y) floor+=y-site.Carried!.Local.Y;
        __result=aboard && deck && Math.Abs(n.Position.Y-floor)<=10 &&
            (Hold.Ours(world.CarrierSpaces.OpenAt(n.Position)?.Carrier) ||
             site.Container is { } room && world.Buildings.Find(room)?.Carried?.Carrier==Deck.Id);
        return false;
    }

    static void Candidate(World world,CharacterCold cold,BuildSite site,ref bool __result)
    {
        if (__result && OnShip(cold)!=DeckSite(site)) __result=false;
        if (__result && HighDeck.TypeOf(site.Record)!=null && world.SystemOf<Flight>()?.CampReady(site)!=true)
            __result=false;
    }
}
