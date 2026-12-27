// SPDX-License-Identifier: GPL-3.0-or-later
using System.Numerics;
using HarmonyLib;
using Meitou.Data.World;
using Meitou.Game.Rendering.Objects;
using Meitou.Simulation;
using Meitou.Simulation.Perception;

namespace SkyFortressLab;

internal static class ShipLighting
{
    // ModMeshHost retains the moving mesh for shadow and pose continuity,
    // but submits its lamps separately, even on a hidden carrier.
    [ThreadStatic] internal static bool HideDeckLamps;
    static bool ShowLamp()=>!HideDeckLamps;

    public static void Install(Harmony harmony)
    {
        harmony.Patch(AccessTools.Method(typeof(SightMap),"CollectCarriedLights"),
            postfix:new HarmonyMethod(typeof(ShipLighting),nameof(Collect)));
        var host=typeof(Meitou.Modding.ModMeshes).Assembly.GetType("Meitou.Modding.ModMeshHost",true)!;
        harmony.Patch(AccessTools.Method(host,"Light"),prefix:new HarmonyMethod(typeof(ShipLighting),nameof(ShowLamp)));
        harmony.Patch(AccessTools.Method(typeof(WorldObjectRenderer),"LoadedInteriors"),
            postfix:new HarmonyMethod(typeof(ShipLighting),nameof(VisibleRoofs)));
    }

    // The seasonal garland pass walks the loaded interior list rather than
    // the visible meshes. A hidden roof must not leave a string in midair.
    static void VisibleRoofs(WorldObjectRenderer __instance,ref IEnumerable<InteriorVolume> __result)
    {
        if (__instance.HiddenCarrierSites is {Count:>0} hidden)
            __result=__result.Where(room=>!hidden.Contains(room.PlacementId));
    }

    internal static readonly Vector3 Bulb=new(0,19,-1);
    internal static WorldLight Desk(string id,Matrix4x4 pose)
    {
        string key="gun-desk/"+id;
        return new WorldLight(Vector3.Transform(Bulb,pose),new(1,.71f,.38f),1.35f,54,
            WorldLightType.Point,-Vector3.UnitY,0,0,1,WorldLightEffect.None,
            WorldLightRule.Night,false,0,key,"sky",key,true);
    }

    // These mobile lamps are sampled alongside native carried lights, before
    // the worker jobs calculate illumination. Room and range rules still apply.
    static void Collect(World world,List<(int,WorldLight,Vector3)> ____carried)
        =>world.SystemOf<Flight>()?.AddDeskLights(world,____carried);
}

public sealed partial class Flight
{
    internal void AddDeskLights(World world,List<(int,WorldLight,Vector3)> lights)
    {
        if (!active || !helm.Lights || town.PoweredGuns.Length==0) return;
        foreach(var id in crew.Keys)
        {
            if (!world.Characters.TryResolveNext(id,out int slot) ||
                world.Characters.Cold(slot) is not {Gunning:{ } key,Operating:true} ||
                town.GunPower(key)<.9999f ||
                world.Buildings.Find(key) is not {Complete:true,Destroyed:false,Carried:{ } at} site ||
                at.Carrier!=Deck.Id || !BallTurret.IsGun(site.Record) ||
                world.Machines.Find(key) is not {PowerOn:true,Broken:false}) continue;
            var light=ShipLighting.Desk(key,Matrix4x4.CreateFromQuaternion(at.Turn)*
                Matrix4x4.CreateTranslation(at.Local)*helm.Pose.Transform);
            lights.Add((slot,light,light.Position));
        }
    }
}
