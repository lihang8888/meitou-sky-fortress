// SPDX-License-Identifier: GPL-3.0-or-later
using System.Numerics;
using HarmonyLib;
using Meitou.Data.Gameplay.Ai;
using Meitou.Simulation;
using Meitou.Simulation.Ai;
using Meitou.Simulation.Movement;

namespace SkyFortressLab;

// ProtectScan feeds both the desire and the target stage. A plain desire
// filter cannot distinguish a gunner's ground aggro from a boarding fight.
// Do not modify combat targets, firing, self-defence, or ground NPC AI.
internal static class DeckDefence
{
    internal static void Install(Harmony harmony)
    {
        var type=typeof(AiSystem);
        harmony.Patch(AccessTools.Method(type,"ProtectPick"),
            postfix:new HarmonyMethod(typeof(DeckDefence),nameof(FilterPick)));
        harmony.Patch(AccessTools.Method(type,"ProtectScan"),
            prefix:new HarmonyMethod(typeof(DeckDefence),nameof(Scan)));
        harmony.Patch(AccessTools.Method(type,"AlliesFighting"),
            prefix:new HarmonyMethod(typeof(DeckDefence),nameof(Food)));
    }

    internal static bool Assistance(TaskType type)=>type is TaskType.ProtectAllies or
        TaskType.ProtectOwnSquad or TaskType.ProtectAlliesStayInTown;

    static Flight? Ship(World world,int slot)
    {
        if ((uint)slot>=(uint)world.Characters.HighWater ||
            world.Characters.Cold(slot) is not {IsPlayer:true,Aboard:{ } seat} || seat.Carrier!=Deck.Id)
            return null;
        var ship=world.SystemOf<Flight>();
        return ship!=null && ship.Isolated(world,slot,seat) ? ship : null;
    }

    internal static bool Scan(World world,int slot,TaskType type,ref (int,float,float) __result)
    {
        if (!Assistance(type) || Ship(world,slot) is not {DeckQuiet:true} ship) return true;
        ship.SkipAssistance();
        __result=(-1,0,0);
        return false;
    }

    // TownDuty uses the independent AlliesFighting query for eating.
    // It does not replace the native check for a direct threat to the eater.
    internal static bool Food(World world,int slot,ref bool __result)
    {
        if (Ship(world,slot) is not {DeckQuiet:true}) return true;
        __result=false;
        return false;
    }

    internal static void FilterPick(World world,int slot,TaskType type,bool attacker,ref (float,CharacterId) __result)
    {
        if (!attacker || __result.Item2.IsNone || !Assistance(type) || Ship(world,slot) is not { } ship ||
            ship.Contact(world,__result.Item2)) return;
        __result=(0,CharacterId.None);
        ship.SkipAssistance();
    }
}

public sealed partial class Flight
{
    bool isolated;
    internal bool DeckQuiet {get;private set;}
    int skippedAssists;
    internal void SkipAssistance()=>Interlocked.Increment(ref skippedAssists);

    internal bool Isolated(World w,int slot,Meitou.Simulation.Carriers.CarrierPlace place)=>
        isolated && (uint)slot<(uint)w.Characters.Previous.Length &&
        crew.TryGetValue(new(slot,w.Characters.Previous[slot].Generation),out var r) &&
        r.Place==place && !r.Disembark && r.Crossing==0;

    internal bool Contact(World w,CharacterId id)
    {
        var hot=w.Characters.Previous;
        if ((uint)id.Slot>=(uint)hot.Length || hot[id.Slot].Generation!=id.Generation || !hot[id.Slot].Alive)
            return false;
        return AtShip(hot[id.Slot].Position);
    }

    bool AtShip(Vector3 position)
    {
        var d=position-helm.Position;
        if (d.Y is < -68 or >1250 || Math.Abs(d.X)>1500 || Math.Abs(d.Z)>1500) return false;
        var p=helm.Pose.ToLocal(position);
        if (Hold.On(p,town.Routes.Links) || town.Sky.Upper(p)) return true;
        if (Deck.Inside(p.X,p.Z,town.Routes.Stairs,town.Terraces))
        {
            float h=p.Y-Deck.Height(p.X,p.Z,town.Routes.Stairs);
            if (Math.Abs(h)<=20 || h>0 && town.NearHouse(p)) return true;
        }
        return false;
    }

    // The main thread establishes one decision per tick before parallel
    // scoring. Avoid a separate scan of hundreds of attackers per helper.
    void PrepareDefence(World w)
    {
        isolated=crew.Count!=0 && !(helm.Landed && helm.Ramp && helm.Extension>=1 && landing!=null);
        DeckQuiet=false;
        if (w.Tick%900==0)
        {
            int count=Interlocked.Exchange(ref maskedPairs,0);
            if (count>0) log?.Invoke($"tick={w.Tick} deck cover blockedChecks={count}");
        }
        if (!isolated) return;
        var chars=w.Characters;
        var hot=chars.Previous;
        DeckQuiet=true;
        for(int i=0;i<chars.HighWater;i++)
        {
            ref readonly var h=ref hot[i];
            if (!h.Alive || h.Position.Y<helm.Position.Y-68 || chars.Cold(i) is not {IsPlayer:false} other ||
                !other.CarriedBy.IsNone || other.Medical?.Incapacitated==true || !AtShip(h.Position)) continue;
            DeckQuiet=false;
            break;
        }
        if (w.Tick%900==0)
        {
            int n=Interlocked.Exchange(ref skippedAssists,0);
            if (n>0) log?.Invoke($"tick={w.Tick} deck defence suppressedScans={n} quiet={DeckQuiet}");
        }
    }

    internal static bool AutomaticAid(RunningTask? t)=>t is {Source:TaskSource.Goal} &&
        (t.Task==CharacterTask.GoTo && DeckDefence.Assistance(t.Row) ||
         t.Task==CharacterTask.Attack && t.Row==TaskType.AttackAttackersOf);

    void ReleaseAid(World w,Rider r,CharacterCold c)
    {
        if (!isolated || !AutomaticAid(c.Running) || r.ManualWalk || r.Disembark || r.Crossing!=0 ||
            c.OrderQueue.Front!=null || !c.FollowOrder.IsNone || c.ModHold!=null || !c.CarriedBy.IsNone) return;
        var task=c.Running!;
        if (task.Task==CharacterTask.Attack ? task.Target.IsNone || Contact(w,task.Target) : !DeckQuiet) return;
        log?.Invoke($"tick={w.Tick} deck defence release crew={r.Id} row={task.Row} target={task.Target}");
        TaskStart.End(w,r.Id.Slot,TaskEnd.Stopped);
        DecisionSystem.Request(c);
    }
}
