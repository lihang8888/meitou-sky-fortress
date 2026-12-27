// SPDX-License-Identifier: GPL-3.0-or-later
using System.Numerics;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Meitou.Simulation;
using Meitou.Simulation.Aggro;
using Meitou.Simulation.Combat;

namespace SkyFortressLab;

internal static class DeckSight
{
    internal static void Install(Harmony h)
    {
        var aggro=typeof(AggroSystem);
        var sight=aggro.Assembly.GetType("Meitou.Simulation.Perception.SightRay",true)!;
        h.Patch(AccessTools.Method(sight,"Sees"),postfix:new HarmonyMethod(typeof(DeckSight),nameof(Perceive)));
        // Force normally inserts a seen=true contact even if the recipient
        // only got a squad alert. Keep the alarm, hostility and damage, but
        // do not reveal the operator on the far side of a solid plate.
        h.Patch(AccessTools.Method(aggro,"Force"),prefix:new HarmonyMethod(typeof(DeckSight),nameof(Reveal)));
        h.Patch(AccessTools.Method(aggro,"SenseOne"),transpiler:new HarmonyMethod(typeof(DeckSight),nameof(Gate)));
    }

    // SenseOne receives a private reference to Scan. Check before its
    // shared-squad shortcut, stealth rolls and side effects, without boxing
    // that struct or replacing the engine's own visibility and hearing.
    static IEnumerable<CodeInstruction> Gate(IEnumerable<CodeInstruction> code,ILGenerator generator,MethodBase original)
    {
        var args=original.GetParameters();
        var scan=args[0].ParameterType.GetElementType();
        if (!original.IsStatic || scan==null || original is not MethodInfo {ReturnType:var ret} ||
            ret!=typeof(bool) || args.Length!=5 || args[1].ParameterType!=typeof(int) ||
            args[2].ParameterType!=typeof(CharacterCold) || args[3].ParameterType!=typeof(bool).MakeByRefType() ||
            args[4].ParameterType!=args[3].ParameterType) throw new InvalidOperationException("Unknown SenseOne signature");
        var resume=generator.DefineLabel();
        foreach(var (name,type) in new[]{("World",typeof(World)),("Self",typeof(int)),("Cold",typeof(CharacterCold))})
        {
            var field=AccessTools.Field(scan,name);
            if (field?.FieldType!=type) throw new InvalidOperationException("Missing scan "+name);
            yield return new(OpCodes.Ldarg_0);
            yield return new(OpCodes.Ldfld,field);
        }
        yield return new(OpCodes.Ldarg_1);
        yield return new(OpCodes.Ldarg_2);
        yield return new(OpCodes.Call,AccessTools.Method(typeof(DeckSight),nameof(Masked)));
        yield return new(OpCodes.Brfalse,resume);
        yield return new(OpCodes.Ldarg_3);
        yield return new(OpCodes.Ldc_I4_0);
        yield return new(OpCodes.Stind_I1);
        yield return new(OpCodes.Ldarg_S,(byte)4);
        yield return new(OpCodes.Ldc_I4_0);
        yield return new(OpCodes.Stind_I1);
        yield return new(OpCodes.Ldc_I4_0);
        yield return new(OpCodes.Ret);
        yield return new CodeInstruction(OpCodes.Nop).WithLabels(resume);
        foreach(var op in code) yield return op;
    }

    static bool Masked(World world,int looker,CharacterCold? source,int target,CharacterCold other)
    {
        if (source==null || source.Aboard==null && other.Aboard==null) return false;
        return world.SystemOf<Flight>()?.Screened(world,looker,source,target,other)==true;
    }

    static bool Reveal(World world,int looker,int target)
    {
        var table=world.Characters;
        return (uint)looker>=(uint)table.HighWater || (uint)target>=(uint)table.HighWater ||
            table.Cold(target) is not { } other || !Masked(world,looker,table.Cold(looker),target,other);
    }

    static void Perceive(World world,int looker,int target,ref float __result)
    {
        if (__result>0 && !Reveal(world,looker,target)) __result=0;
    }
}

public sealed partial class Flight : ICombatEngageFilter
{
    int maskedPairs;

    // Cached threats and retaliation can reach automatic combat selection
    // without a fresh observation. Do not rewrite orders or faction hostility.
    public bool Allows(World world,in EngageAsk ask)=>ask.Picked ||
        !Screened(world,ask.Attacker,ask.Target);

    internal bool Screened(World w,CharacterId from,CharacterId to)
    {
        var table=w.Characters;
        var hot=table.Previous;
        return (uint)from.Slot<(uint)hot.Length && (uint)to.Slot<(uint)hot.Length &&
            hot[from.Slot].Generation==from.Generation && hot[to.Slot].Generation==to.Generation &&
            table.Cold(from.Slot) is { } a && table.Cold(to.Slot) is { } b &&
            Screened(w,from.Slot,a,to.Slot,b);
    }

    internal bool Screened(World w,int from,CharacterCold a,int to,CharacterCold b)
    {
        if (!active || a.Aboard==null && b.Aboard==null || a.Faction==b.Faction) return false;
        bool aboard=a.Aboard?.Carrier==Deck.Id;
        if (aboard==(b.Aboard?.Carrier==Deck.Id)) return false;
        var hot=w.Characters.Previous;
        if ((uint)from>=(uint)hot.Length || (uint)to>=(uint)hot.Length) return false;
        var eye=hot[from].Position;
        var target=hot[to].Position;
        // Only cross-hull pairs. A boarder or a visitor in the hold must
        // remain a real threat even without our player carrier binding.
        var outside=aboard ? target : eye;
        if (outside.Y>=helm.Position.Y+16 || AtShip(outside)) return false;
        eye.Y+=18;
        target.Y+=9;
        if (aboard && a.Gunning is { } key && w.Buildings.Find(key) is {Carried:{ } place} site &&
            place.Carrier==Deck.Id && target.Y<site.Position.Y)
        {
            // The remote sight is under the ship. This exception is
            // directional: incoming observers still see the human operator.
            if (BallTurret.IsGun(site.Record))
            {
                if (town.GunPower(key)<.9999f) return true;
                eye=site.Position-Vector3.UnitY*BallTurret.Depth(site.Record);
            }
            else eye=site.Position+Vector3.UnitY*18;
        }
        if (DeckArmour.First(helm.Pose,town.Routes.Links,eye,target-eye,1,out _,
            town.ArmourSkin,Cabins?.Rooms,any:true)<0) return false;
        Interlocked.Increment(ref maskedPairs);
        return true;
    }
}
