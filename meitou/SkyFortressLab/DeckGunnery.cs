// SPDX-License-Identifier: GPL-3.0-or-later
using System.Numerics;
using Meitou.Simulation;
using Meitou.Simulation.Combat;
using Meitou.Simulation.Movement;
using Meitou.Simulation.Ai;
using Meitou.Data.Gameplay.Ai;

namespace SkyFortressLab;

internal static class DeckGunnery
{
    // 0.49.1 builds a horizontal facing once per manned turret choice.
    // Change only that input before the engine weighs its candidates.
    // This leaves the current-target bonus and other mods' filters intact.
    internal static void Install(HarmonyLib.Harmony harmony,Action<string>? report=null)
    {
        void Try(string feature,Action apply)
        {
            try { apply(); }
            catch (Exception ex) when (report!=null) { report($"Deck {feature} hook unavailable: {ex}"); }
        }
        Try("turn",()=>BallTurret.Install(harmony));
        Try("walk",()=>harmony.Patch(HarmonyLib.AccessTools.Method(typeof(TaskStart),nameof(TaskStart.Start)),
            prefix:new HarmonyLib.HarmonyMethod(typeof(DeckGunnery),nameof(RespectWalk))));
        Try("power",()=>InstallPower(harmony));
        Try("facing",()=>InstallFacing(harmony));
        Try("shot",()=>
        {
            var fire=HarmonyLib.AccessTools.Method(typeof(CombatSystem),"FireTurret");
            keyField??=fire.GetParameters()[1].ParameterType.GetField("Key") ?? throw new MissingFieldException("TurretState.Key");
            harmony.Patch(fire,
                postfix:new HarmonyLib.HarmonyMethod(typeof(DeckGunnery),nameof(Shot)));
        });
    }

    static void InstallPower(HarmonyLib.Harmony harmony)
    {
        var tick=HarmonyLib.AccessTools.Method(typeof(CombatSystem),"TickTurret");
        var state=tick.GetParameters()[1].ParameterType;
        keyField=state.GetField("Key") ?? throw new MissingFieldException("TurretState.Key");
        efficiency=state.GetField("Efficiency") ?? throw new MissingFieldException("TurretState.Efficiency");
        harmony.Patch(tick,prefix:new HarmonyLib.HarmonyMethod(typeof(DeckGunnery),nameof(Powered)));
    }

    static void InstallFacing(HarmonyLib.Harmony harmony)
    {
        var choice=typeof(CombatSystem).GetNestedType("TurretChoice",System.Reflection.BindingFlags.NonPublic)!;
        var ctor=HarmonyLib.AccessTools.GetDeclaredConstructors(choice)
            .Single(c=>c.GetParameters().Any(p=>p.Name=="facing" && p.ParameterType==typeof(Vector3)));
        harmony.Patch(ctor,prefix:new HarmonyLib.HarmonyMethod(typeof(DeckGunnery),nameof(Depress)));
    }

    // A real release, independent of aim changes and how many snapshots
    // the bolt is visible for. Nothing is written to the native gun state.
    static void Shot(World world,object t)
    {
        var key=(string)keyField.GetValue(t)!;
        if (world.Buildings.Find(key) is {Carried:{ } pose} site &&
            pose.Carrier==Deck.Id && BallTurret.IsGun(site.Record))
            world.SystemOf<Flight>()?.Fired(world,key);
    }

    // PilotCommand is not in Meitou's player order queue, so a standing
    // ship job may otherwise restart in the very tick of a deck click.
    // Keep explicit player orders and emergency responses available.
    static bool RespectWalk(World world,int slot,in TaskRequest request,ref StartResult __result)
    {
        if (request.Source==TaskSource.Order || world.Characters.Cold(slot)?.Aboard?.Carrier!=Deck.Id ||
            world.SystemOf<Flight>() is not { } flight) return true;
        var id=world.Characters.IdOf(slot);
        if (request.Site is { } site)
        {
            if (!flight.DefersWork(id,site,request.Source,request.Row)) return true;
        }
        else if (request.Source!=TaskSource.Job || request.Task is not (CharacterTask.Treat or CharacterTask.PickUp) ||
            !flight.DefersContact(id,request.Target)) return true;
        __result=StartResult.Ordered;
        return false;
    }

    static System.Reflection.FieldInfo keyField=null!,efficiency=null!;
    // Retain manning, clip and joints on a brownout. Do not advance the
    // host's controller through reload, aiming or projectile emission.
    static bool Powered(World world,object t)
    {
        var key=(string)keyField.GetValue(t)!;
        if (world.Buildings.Find(key) is not {Carried:{ } pose} site || pose.Carrier!=Deck.Id) return true;
        var machine=world.Machines.Find(key);
        if (!BallTurret.IsGun(site.Record) && machine?.Data.IsConsumer!=true) return true;
        bool live=machine is {PowerOn:true,Broken:false} && world.SystemOf<Flight>()?.Grant(key)>=.9999f;
        efficiency.SetValue(t,live ? 1f : 0f);
        return live;
    }

    static void Depress(World world,CharacterCold gc,ref Vector3 facing)
    {
        if (gc.Aboard?.Carrier!=Deck.Id || gc.Gunning is not { } id ||
            world.Buildings.Find(id) is not { Carried:{ } pose } site || pose.Carrier!=Deck.Id) return;
        facing=BallTurret.IsGun(site.Record) ? -Vector3.UnitY : Sight(facing);
    }

    // Same 15 degree depression as the original ship's gun sockets.
    internal static Vector3 Sight(Vector3 forward)=>forward*.96592583f-Vector3.UnitY*.25881905f;
}

public sealed partial class Flight
{
    internal bool DefersWork(CharacterId id,string site,TaskSource source,TaskType row) =>
        crew.TryGetValue(id,out var r) && (row==TaskType.FindBedAndPutIn && source!=TaskSource.Order && !r.WaitingPatient.IsNone || town.Has(site) &&
        (r.ManualWalk || r.MealSite!=null || r.Avoid==site || r.AvoidJob==site) &&
        (source==TaskSource.Job || source!=TaskSource.Order && town.GunSites.Contains(site) &&
            row is TaskType.ManATurretPlayerJob or TaskType.UseTurret or TaskType.OperateMachinery));

    internal float Grant(string id)=>town.GunPower(id);

    // Host publication contains actual projectile directions after spread.
    // Log only first sightings, not every tick of a bolt's flight.
    HashSet<int> seenBolts=[],currentBolts=[];
    void ObserveGuns(World w)
    {
        if (log==null || crew.Count==0) return;
        // PreviousSnapshot may still refer to an older published frame.
        // Keep just the IDs seen on the previous pass, even at high speed.
        currentBolts.Clear();
        foreach(var bolt in w.Snapshot.Projectiles)
        {
            if (bolt.Stuck || !crew.ContainsKey(bolt.Shooter) ||
                w.Characters.Cold(bolt.Shooter.Slot)?.Gunning is not { } key ||
                !town.Has(key) || !currentBolts.Add(bolt.Id) || seenBolts.Contains(bolt.Id)) continue;
            var gun=w.SystemOf<CombatSystem>()?.TurretOf(key);
            log($"tick={w.Tick} ship shot gun={key} power={town.GunPower(key):F2} generation={town.Generated:F0} bank={town.Charge:F1} shooter={bolt.Shooter} origin={gun?.Position} aim={gun?.Aim} bolt={bolt.Id} direction={bolt.Direction}");
        }
        (seenBolts,currentBolts)=(currentBolts,seenBolts);
    }
}
