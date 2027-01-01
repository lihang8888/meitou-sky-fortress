// SPDX-License-Identifier: GPL-3.0-or-later
using System.Numerics;
using HarmonyLib;
using Meitou.Data.Gameplay;
using Meitou.Data.Gameplay.Ai;
using Meitou.Simulation.Population;
using Meitou.Simulation.Ai;
using Meitou.Simulation;
using Meitou.Simulation.Carrying;
using Meitou.Simulation.Locks;
using Meitou.Simulation.Movement;

namespace SkyFortressLab;

public sealed partial class Flight
{
    void BedNote(string text)=>log?.Invoke(text);
    sealed record Rest(string Bed,Vector3 At,Vector3 Beside,string? Clip);

    internal static void InstallBeds(Harmony harmony)
    {
        harmony.Patch(AccessTools.Method(typeof(BedSystem),"Step",[typeof(World),typeof(BedTrip)]),
            prefix:new HarmonyMethod(typeof(Flight),nameof(BedWalk)));
        harmony.Patch(AccessTools.Method(typeof(CarrySystem),"Unlink",[typeof(World),typeof(int),typeof(int),typeof(bool),typeof(bool)]),
            postfix:new HarmonyMethod(typeof(Flight),nameof(PutDown)));
        harmony.Patch(AccessTools.Method(typeof(CarrySystem),"PutDown",[typeof(World),typeof(int),typeof(float)]),
            prefix:new HarmonyMethod(typeof(Flight),nameof(FinishCrossing)));
    }

    // Native BedTrip keeps the reservation, identity of the patient and all
    // admission checks. Only the walk happens in the moving carrier frame.
    static bool BedWalk(BedSystem __instance,World world,BedTrip t,ref bool __result)
    {
        if (world.SystemOf<Flight>() is not {active:true} f || !f.crew.TryGetValue(t.Character,out var r) ||
            !world.Characters.TryResolveNext(t.Character,out int slot) ||
            world.Characters.Cold(slot) is not {Medical.Incapacitated:false,Fleeing:false} c ||
            c.Aboard!=r.Place || !c.CarriedBy.IsNone || c.InSomething!=HeldState.None ||
            c.Carrying!=t.Body || r.Crossing!=0 || r.Disembark ||
            world.Fixtures.Find(t.Bed) is not {Kind:FixtureKind.Bed} bed || !f.town.Has(bed.Building)) return true;
        ref var hot=ref world.Characters.Next[slot];
        var task=(CharacterTask)hot.Task;
        if (t.Body.IsNone ? task!=CharacterTask.Sleep : task is not (CharacterTask.GoTo or CharacterTask.Idle)) return true;
        var settings=__instance.Settings;
        float reach=bed.UseRange+settings.Reach;
        var point=f.helm.Pose.ToLocal(bed.Position);
        bool auto=!t.Fixed && !t.Body.IsNone;
        if (auto && r.Trip==t && r.Work==bed.Building)
        {
            if (f.Cabins?.Busy==true || Vector3.DistanceSquared(r.TripProgress,r.Local)>=1)
            {
                r.TripProgress=r.Local;
                r.TripSince=world.Tick;
            }
            float delay=(world.Tick-r.TripSince)*world.TickSeconds;
            if (delay>=(r.Blocked ? 3 : 12) || !FixtureRegistry.IsFree(world.Characters,bed))
            {
                var rejected=r.RejectedBeds??=new(StringComparer.Ordinal);
                rejected.Add(bed.Id);
                var other=rejected.Count<8 ? f.Alternative(world,__instance,t,slot,rejected) : null;
                if (other==null)
                {
                    // Step's caller owns removal from Trips. Ending the job
                    // here would mutate that list during its own iteration.
                    r.WaitingPatient=t.Body;
                    r.RetryRescue=world.Tick+(long)Math.Ceiling(10/world.TickSeconds);
                    TaskStart.Stand(world.Characters,slot);
                    f.BedNote($"tick={world.Tick} rescue waiting crew={r.Id} body={t.Body} excluded={rejected.Count}");
                    __result=false;
                    return false;
                }
                f.BedNote($"tick={world.Tick} rescue reroute crew={r.Id} from={bed.Id} to={other.Id}");
                if (c.Running is {Row:TaskType.FindBedAndPutIn} running && running.Site==t.Bed)
                    c.Running=running with {Site=other.Id};
                bed=other;
                t.Bed=bed.Id;
                t.Tries=0;
                reach=bed.UseRange+settings.Reach;
                point=f.helm.Pose.ToLocal(bed.Position);
            }
        }
        if (r.Trip!=t || r.Work!=bed.Building || Vector3.DistanceSquared(r.Goal,point)>1)
        {
            var skipped=r.Trip==t ? r.RejectedBeds : null;
            r.Aim(point,bed.Building,reach);
            r.Trip=t;
            r.RejectedBeds=skipped;
            r.TripProgress=r.Local;
            r.TripSince=world.Tick;
            f.BedNote($"tick={world.Tick} bed approach crew={r.Id} fixture={bed.Id} body={t.Body} goal={point}");
        }
        hot.Goal=c.GoalHeightAt=new(bed.Position.X,bed.Position.Z);
        c.GoalHeight=bed.Position.Y;
        var delta=hot.Position-bed.Position;
        if (MathF.Abs(delta.Y)<=settings.FloorSlack && delta.X*delta.X+delta.Z*delta.Z<=reach*reach) return true;
        // Let vanilla retry a blocked route and abort normally. Don't mark
        // a bed unreachable while its doorway or moving deck is loading.
        if (!auto && (r.Blocked && r.Version>=0 && f.Cabins?.Busy!=true ||
            (world.Tick-r.TripSince)*world.TickSeconds>180)) return true;
        __result=true;
        return false;
    }

    // Use the game's own race, repair-bed, owner and availability
    // checks. Exclusions are private to this rescue, never faction-wide.
    delegate Fixture? SearchBed(FixtureRegistry fixtures,World world,int slot,int patient,
        FactionRelations? relations,Func<Fixture,bool> skip);
    static readonly SearchBed? searchBed=AccessTools.Method(typeof(FixtureRegistry),"FindBedInReachFor",
        [typeof(World),typeof(int),typeof(int),typeof(FactionRelations),typeof(Func<Fixture,bool>)])?.CreateDelegate<SearchBed>();

    Fixture? Alternative(World w,BedSystem beds,BedTrip t,int slot,HashSet<string> rejected)
    {
        if (!w.Characters.TryResolveNext(t.Body,out int body)) return null;
        return searchBed?.Invoke(w.Fixtures,w,slot,body,w.SystemOf<PopulationSystem>()?.Data.Relations,
            b=>!town.Has(b.Building) || rejected.Contains(b.Id) || beds.Reserved(w.Characters,b,t.Character));
    }

    bool BedOrder(World w,Rider r,CharacterCold c)
    {
        if (r.Trip!=null && w.SystemOf<BedSystem>()?.Trips.Contains(r.Trip)==true) return true;
        var key=c.InSomething==HeldState.Bed ? c.InWhat : c.Running?.Site;
        return key!=null && w.Fixtures.Find(key) is {Kind:FixtureKind.Bed} bed && town.Has(bed.Building);
    }

    void EndRest(Rider r,CharacterCold c)
    {
        if (r.Sleeping is not { } rest) return;
        r.Sleeping=null;
        if (!c.Operating && c.InSomething==HeldState.None && c.OperateClip==rest.Clip)
            c.OperateClip=null;
        r.Local=rest.Beside;
        r.Aim(r.Local);
    }

    bool Resting(World w,Rider r,CharacterCold c,Deck previous,Deck deck,float turn,in Matrix4x4 transform)
    {
        if (c.InSomething!=HeldState.Bed || c.InWhat is not { } key ||
            w.Fixtures.Find(key) is not {Kind:FixtureKind.Bed} bed || !town.Has(bed.Building))
        {
            EndRest(r,c);
            return false;
        }
        ref var hot=ref w.Characters.Next[r.Id.Slot];
        if (r.Sleeping?.Bed!=key)
        {
            // Preserve the actual assigned furniture node, including multiple
            // occupants. An old drifting sleeper may be nowhere near the bed.
            var point=deck.ToLocal(bed.Position);
            var at=previous.ToLocal(hot.Position);
            if (Vector3.DistanceSquared(at,point)>60*60) at=point;
            var beside=Vector3.DistanceSquared(r.Local,point)<=60*60 ? r.Local : point;
            r.Sleeping=new(key,at,beside,c.OperateClip);
            r.Disembark=false;
            r.Steps.Clear();
            r.Aim(at);
            log?.Invoke($"tick={w.Tick} bed occupied crew={r.Id} fixture={key} at={at}");
        }
        r.Local=r.Sleeping.At;
        hot.Position=Vector3.Transform(r.Local,transform);
        hot.Yaw+=turn;
        hot.Velocity=r.Place.Walk=Vector3.Zero;
        return true;
    }

    bool NearShore(World w,Rider r,out Vector3 foot)
    {
        foot=default;
        return helm.Landed && helm.Ramp && landing!=null && SafeFoot(w,out foot) &&
            Vector3.DistanceSquared(r.Local,helm.Pose.ToLocal(foot)) < Vector3.DistanceSquared(r.Local,ShipView.Gate);
    }

    // Delay only a voluntary set-down. CarrySystem retains the link, task
    // and cancellation semantics while the rider finishes the shorter leg.
    static bool FinishCrossing(World world,int __1)
    {
        if (world.SystemOf<Flight>() is not {active:true} f ||
            !f.crew.TryGetValue(world.Characters.IdOf(__1),out var r) || r.Crossing==0 ||
            world.Characters.Cold(__1) is not {Medical.Incapacitated:false} c || c.Aboard!=r.Place ||
            !world.Characters.TryResolveNext(c.Carrying,out int body) ||
            world.Characters.Cold(body) is not {IsPlayer:true} patient || patient.CarriedBy!=r.Id) return true;
        r.Crossing=f.NearShore(world,r,out _) ? -1 : 1;
        r.ShoreGoal=null;
        r.Disembark=false;
        if (r.Goal!=ShipView.Gate || r.Stops.Count!=0) r.Aim(ShipView.Gate);
        return false;
    }

    // The native carry link owns a body until release. Bind only a released
    // player at their verified carrier's local position, never ground bystanders.
    static void PutDown(World world,int carrier,int body)
    {
        if (world.SystemOf<Flight>() is not {active:true} f ||
            !f.crew.TryGetValue(world.Characters.IdOf(carrier),out var rescuer) ||
            world.Characters.Cold(carrier)?.Aboard!=rescuer.Place ||
            world.Characters.Cold(body) is not {IsPlayer:true,CarriedBy.IsNone:true,InSomething:HeldState.None} patient)
            return;
        var id=world.Characters.IdOf(body);
        if (rescuer.Crossing==0)
        {
            f.ReturnPatient(world,id,patient,rescuer.Local);
            return;
        }
        // Non-voluntary releases cannot wait for the carrier to walk.
        if (patient.Aboard!=null || patient.ModHold!=null) return;
        if (f.NearShore(world,rescuer,out var foot))
        {
            ref var hot=ref world.Characters.Next[body];
            hot.Position=foot;
            hot.Velocity=Vector3.Zero;
            f.BedNote($"tick={world.Tick} interrupted carry crew={id} safe=shore");
        }
        else f.ReturnPatient(world,id,patient,ShipView.Gate);
    }

    // Older saves can contain an occupied ship bed but no saved Rider:
    // picking up a patient used to end their membership permanently.
    void RestorePatients(World w)
    {
        foreach (var bed in w.Fixtures.All)
        {
            if (bed.Kind!=FixtureKind.Bed || !town.Has(bed.Building)) continue;
            foreach (var id in bed.Occupants)
            {
                if (crew.ContainsKey(id) || !w.Characters.TryResolveNext(id,out int slot) ||
                    w.Characters.Cold(slot) is not {IsPlayer:true,CarriedBy.IsNone:true,InSomething:HeldState.Bed} c ||
                    c.InWhat!=bed.Id) continue;
                ReturnPatient(w,id,c,helm.Pose.ToLocal(bed.Position));
            }
        }
    }

    void ReturnPatient(World w,CharacterId id,CharacterCold c,Vector3 local)
    {
        if (!crew.TryGetValue(id,out var r))
        {
            if (c.Aboard!=null || c.ModHold!=null) return;
            var saved=w.LastingIds.GetOrGive(id);
            if (saved.IsNone) return;
            crew.Add(id,r=new(id,saved,helm.Pose.ToWorld(local),local));
        }
        r.Sleeping=null;
        r.Crossing=0;
        r.Disembark=false;
        r.Local=local;
        r.Aim(local);
        c.Aboard=r.Place;
        ref var hot=ref w.Characters.Next[id.Slot];
        hot.Position=helm.Pose.ToWorld(local);
        hot.Velocity=r.Place.Walk=Vector3.Zero;
        log?.Invoke($"tick={w.Tick} patient aboard crew={id} local={local}");
    }
}
