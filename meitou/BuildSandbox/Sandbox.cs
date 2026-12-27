// SPDX-License-Identifier: GPL-3.0-or-later
using HarmonyLib;
using Meitou.Simulation.Construction;
using Meitou.Data;
using Meitou.Modding;
using Meitou.Simulation;

namespace BuildSandbox;

public sealed class Sandbox : IMod
{
    public void Initialize(ModContext context)
    {
        Install(context.Harmony);
        context.AddSystem("construction",_=>new SandboxRules(context.Data,context.Log),SystemAnchor.End);
        context.Log("Build Sandbox enabled. Two seconds per site. Use a test save. Completed research persists on save.");
    }

    public static void Install(Harmony harmony) =>
        harmony.Patch(AccessTools.Method(typeof(ConstructionSystem),"FastBuildProgress"),
            prefix:new HarmonyMethod(typeof(Sandbox),nameof(TimedWork)));

    // The engine calls this only after arrival, ability and ownership checks.
    // BuilderCounter is reset once per site per tick, then incremented per
    // builder. Keep Finish, events, experience and child updates native.
    static bool TimedWork(World world,BuildSite site,float dt,ref float __result)
    {
        if (world.Settings.Server!=null || world.SystemOf<SandboxRules>()==null ||
            !world.Player.FreeBuild || site.Owner!=world.Player.Faction) return true;
        float next=site.Progress+(site.BuilderCounter==1 ? site.Target*dt*.5f : 0);
        __result=next>=site.Target*(1-1e-5f) ? site.Target : next;
        return false;
    }
}

// Use the local player's own research catalogue and construction switch.
// No changes to building definitions, NPCs, placement rules or server games.
public sealed class SandboxRules(GameDatabase data,Action<string> log) : ITickSystem
{
    bool applied;
    public void Inputs(World world,IReadOnlyList<SimCommand> commands)
    {
        if (applied || world.Settings.Server!=null || world.Player.Faction<0) return;
        int learned=world.Research.CompleteAll(data);
        world.Player.FreeBuild=world.Player.FastBuild=true;
        applied=true;
        log($"Player {world.Player.Faction}: 2s construction, materials waived, completed {learned} research steps, level {world.Research.TechLevel}.");
        world.Post("建造调试已启用。免建材，施工两秒完工，全部研究完成。请使用单独的测试存档。");
    }
}
