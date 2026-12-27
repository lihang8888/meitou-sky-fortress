// SPDX-License-Identifier: GPL-3.0-or-later
using System.Numerics;
using System.Reflection;
using Meitou.Data.Gameplay.Ai;
using Meitou.Simulation;
using Meitou.Simulation.Movement;
using Meitou.Simulation.Ai;
using Meitou.Simulation.Items;
using Meitou.Simulation.Kidnap;
using Meitou.Simulation.Player;
using Meitou.Simulation.Production;

namespace SkyFortressLab;

// Meitou 0.51 issues a plain Walk for TownDutyKind.Food. OnDeck consumes
// carrier velocity instead of executing that walk. Keep the native duty in
// charge of inventory whenever one exists. For a ship outside a town, use
// the same dietary, arrival and transfer routines against ship stores only.
internal static class CrewFood
{
    delegate bool Arrival(World w,ref CharacterHot hot,string id);
    const BindingFlags Hidden=BindingFlags.Static|BindingFlags.NonPublic;
    static T Feed<T>(string name) where T:Delegate=>typeof(FeedSystem).GetMethod(name,Hidden)!.CreateDelegate<T>();
    static T Duty<T>(string name) where T:Delegate=>typeof(TownDutySystem).GetMethod(name,Hidden)!.CreateDelegate<T>();
    internal static readonly Func<World,int,CharacterCold,float> Desire=Feed<Func<World,int,CharacterCold,float>>("EatDesire");
    static readonly Func<Inventory,bool,Meitou.Data.Gameplay.Bodies.RaceData,bool> Edible=
        Duty<Func<Inventory,bool,Meitou.Data.Gameplay.Bodies.RaceData,bool>>("HasFood");
    static readonly Arrival AtStore=Duty<Arrival>("AtStore");
    static readonly Func<Inventory,CharacterCold,Inventory,int> Take=Duty<Func<Inventory,CharacterCold,Inventory,int>>("GrabFood");
    static readonly Action<World,int> Eat=Feed<Action<World,int>>("EatNow");
    static readonly Func<World,int,string,Inventory,bool> Bite=Feed<Func<World,int,string,Inventory,bool>>("EatFromStore");

    internal static bool Available(Inventory? store,CharacterCold c)=>store is {Items.Count:>0} &&
        c.Race is { } race && Edible(store,c.Medical?.HasStatsObject==false,race);

    internal static bool Near(World w,CharacterHot hot,string id)=>AtStore(w,ref hot,id);

    internal static bool Serve(World w,int slot,CharacterCold c,string id,Inventory store)
    {
        if (c.Inventory==null || !Near(w,w.Characters.Next[slot],id) || !Available(store,c) ||
            Desire(w,slot,c)<=0) return false;
        if (Take(store,c,c.Inventory)>0) Eat(w,slot);
        else if (!Bite(w,slot,id,store)) return false;
        w.Machines.Touch();
        return true;
    }
}

internal sealed partial class ShipTown
{
    public string? FindMeal(World w,CharacterCold c,Vector3 from,string? skip)
    {
        float best=float.MaxValue;
        string? result=null;
        foreach(var (id,f) in sites)
        {
            if (id==skip || !f.Standing || f.Inactive || f.Site.Owner!=c.Faction || f.Site.Dismantling ||
                f.Pose.Carrier!=Deck.Id || Vector3.DistanceSquared(from,f.Pose.Local)>=best ||
                w.Machines.Find(id) is not {Storage:{ } bag} m ||
                !(m.Data.IsStorage || m.Data.IsStorageBuilding) || !CrewFood.Available(bag,c)) continue;
            result=id;
            best=Vector3.DistanceSquared(from,f.Pose.Local);
        }
        return result;
    }
}

public sealed partial class Flight
{
    // ReleaseAid handles unreachable ground fights first. For any retained
    // guard approach, only borrow locomotion when unattended and hungry.
    // FeedSystem can still veto meals during direct threats.
    internal static bool GuardMeal(RunningTask? task,long tick,float hunger)=>
        hunger<1.6f && task is {Source:TaskSource.Goal,Task:CharacterTask.GoTo,
            Row:TaskType.ProtectAllies or TaskType.ProtectOwnSquad or TaskType.ProtectAlliesStayInTown}
        && tick-task.Tick>=90;

    bool Meal(World w,Rider r,CharacterCold c)
    {
        int slot=r.Id.Slot;
        if (r.ManualWalk || r.Disembark || r.Errand!=null || !c.IsPlayer || c.ModHold!=null ||
            c.Running?.Source is TaskSource.Order or TaskSource.Reaction || !c.Carrying.IsNone ||
            c.PickingUpItem!=null || c.FetchItem!=null || c.DoorJob!=null ||
            c.Medical is not {Dead:false,Incapacitated:false,Fed:<=0,Hunger:<2.5f} med ||
            c.Inventory==null || c.Race==null || !w.Characters.Next[slot].Alive)
            return false;

        bool guard=GuardMeal(c.Running,w.Tick,med.Hunger);
        if (c.InCombat && !guard) return false;
        if (guard && (!c.FollowOrder.IsNone || CrewFood.Desire(w,slot,c)<=0)) return false;
        string? target=null;
        if (w.SystemOf<TownDutySystem>() is { } duties)
            foreach(var duty in duties.Duties)
                if (duty.Member==r.Id)
                {
                    if (duty.Kind!=TownDutyKind.Food || !town.Has(duty.Target)) return false;
                    target=duty.Target;
                    break;
                }
        bool native=target!=null;
        if (!native)
        {
            if (r.NativeMeal || (!guard && c.Running is {Source:not TaskSource.Job}) || !c.FollowOrder.IsNone ||
                med.Hunger>=2.25f || (!med.HasStatsObject && (SquadAiRules.For(w,c)&SquadAi.Feed)==0))
                return false;
            if (r.MealSite==null)
            {
                if (w.Tick<r.NextMeal) return false;
                r.NextMeal=w.Tick+90;
                if (!guard && CrewFood.Desire(w,slot,c)<=0) return false;
                target=town.FindMeal(w,c,r.Local,r.Avoid);
                if (target==null) return false;
            }
            else target=r.MealSite;
            if (w.Machines.Find(target)?.Storage is not { } store ||
                w.Buildings.Find(target) is not {Complete:true,Destroyed:false,Dismantling:false,Hibernated:false} site ||
                site.Owner!=c.Faction || !town.Has(target) || !CrewFood.Available(store,c))
            {
                r.NextMeal=w.Tick+1;
                return false;
            }
            if (CrewFood.Near(w,w.Characters.Next[slot],target))
            {
                bool served=CrewFood.Serve(w,slot,c,target,store);
                log?.Invoke($"tick={w.Tick} meal crew={r.Id} store={target} taken={served} hunger={med.Hunger:F3} fed={med.Fed:F3}");
                r.NextMeal=w.Tick+90;
                return false;
            }
        }
        if (target==null || !town.SiteTarget(w,target,false,out var point,out float reach)) return false;
        if (r.MealSite!=target || native!=r.NativeMeal)
        {
            if (!native && c.Running?.Source==TaskSource.Job)
                TaskStart.End(w,slot,TaskEnd.Replaced);
            r.Aim(point,target,reach);
            r.MealSite=target;
            r.NativeMeal=native;
            log?.Invoke($"tick={w.Tick} meal route crew={r.Id} store={target} native={native} guard={guard} hunger={med.Hunger:F3}");
        }
        return true;
    }
}
