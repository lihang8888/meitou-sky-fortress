// SPDX-License-Identifier: GPL-3.0-or-later
using System.Numerics;
using HarmonyLib;
using Meitou.Simulation;
using Meitou.Simulation.Weather;

namespace SkyFortressLab;

public sealed partial class Flight : IShelterSource
{
    // Weather asks about world coordinates, even when the nearest zone
    // belongs to a settlement far beneath the ship. Never shelter that zone.
    public Shelter ShelterAt(World world,in ShelterAsk ask)
    {
        if (!active) return Shelter.None;
        var p=helm.Pose.ToLocal(ask.Position);
        if (Math.Abs(p.X)>1100 || Math.Abs(p.Z)>1100 || p.Y is < -60 or >1200) return Shelter.None;
        if (Hold.Interior(p)) return Shelter.Enclosed;
        if (Cabins==null || p.Y<14) return Shelter.None;
        var feet=p+CabinNavigation.Offset;
        foreach(var room in Cabins.Rooms)
            if (room.Volume.Contains(feet,2) && room.Volume.Covered(feet,int.MaxValue))
                return Shelter.Enclosed;
        return Shelter.None;
    }

    // Underfoot exposure is separate from falling rain. The deck shields
    // bare feet from acidic soil and water, including on an exposed roof.
    internal static void InstallGroundGuard(Harmony harmony)=>
        harmony.Patch(AccessTools.Method(typeof(WeatherSystem),"AcidUnderfoot"),
            prefix:new HarmonyMethod(typeof(Flight),nameof(TouchesGround)));

    static bool TouchesGround(World world,int i,CharacterCold cold)
    {
        if (cold.Aboard?.Carrier!=Deck.Id || world.SystemOf<Flight>() is not {active:true} ship) return true;
        return !ship.crew.TryGetValue(world.Characters.IdOf(i),out var rider) ||
            rider.Place!=cold.Aboard || rider.Crossing!=0;
    }
}
