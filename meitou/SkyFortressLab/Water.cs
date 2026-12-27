// SPDX-License-Identifier: GPL-3.0-or-later
using System.Numerics;
using System.Reflection;
using HarmonyLib;
using Meitou.Simulation;
using Meitou.Simulation.Construction;
using Meitou.Simulation.Production;

namespace SkyFortressLab;

internal sealed partial class ShipTown
{
    internal const string Tap="100220-SkyFortressLab.mod", WaterItem="1914-gamedata.base";
    internal const int TankSize=10;
    internal const float Radius=150;
    int storedWater;
    readonly List<OutputSlot> tanks=[];
    readonly List<(Vector3 At,OutputSlot Stock)> taps=[];
    readonly HashSet<string> supplied=new(StringComparer.Ordinal);
    public int TapCount {get;private set;}
    public int LiveTaps=>taps.Count;
    public int Consumers=>supplied.Count;
    public bool Piped(string id)=>supplied.Contains(id);

    // This is the same operation used to open a unit of water in a farm.
    // On craft benches, Bind preserves the fractional level by ingredient
    // when recipes change. A loose stack would instead block the new recipe.
    static readonly Action<World,Machine,InputSlot> OpenUnit=typeof(ProductionSystem)
        .GetMethod("TakeInput",BindingFlags.Static|BindingFlags.NonPublic)!
        .CreateDelegate<Action<World,Machine,InputSlot>>();

    static bool Ready(BuildSite s)=>s.Complete && !s.Destroyed && !s.Hibernated && !s.Dismantling;
    static bool Draw(List<OutputSlot> sources)
    {
        foreach(var source in sources)
            if (source.Count>0) { source.Count--; return true; }
        return false;
    }

    // All distances are measured in the moving ship's local space. Different
    // storeys are within reach only if the actual three-dimensional run fits.
    void Distribute(World w)
    {
        taps.Clear();
        tanks.Clear();
        supplied.Clear();
        TapCount=0;
        Water=storedWater=0;
        foreach(var (id,f) in sites)
        {
            if (f.Site.Record is not (Tap or Pump) || !Ready(f.Site) ||
                w.Machines.Find(id) is not { Output:{ } stock } m || stock.Recipe.Item!=WaterItem) continue;
            Water+=stock.Count;
            if (f.Site.Record==Pump)
            {
                storedWater+=stock.Count;
                if (!m.Broken) tanks.Add(stock);
                continue;
            }
            TapCount++;
            if (!m.Broken && m.PowerOn && m.Demand>0 && m.Power>=.9999f)
                taps.Add((f.Pose.Local,stock));
        }
        if (taps.Count==0) return;
        bool changed=false;
        foreach(var (id,f) in sites)
        {
            if (f.Pose.Carrier!=Deck.Id || !Ready(f.Site) || w.Machines.Find(id) is not {Broken:false} m ||
                m.Craft is {Queue.Count:0}) continue;
            foreach(var slot in m.Inputs)
            {
                if (!slot.Takes(WaterItem) || slot.Rate<=0 || slot.Invalid) continue;
                OutputSlot? outlet=null;
                float best=Radius*Radius;
                foreach(var tap in taps)
                {
                    float d=Vector3.DistanceSquared(f.Pose.Local,tap.At);
                    if (d>best) continue;
                    best=d;
                    outlet=tap.Stock;
                }
                if (outlet==null) continue;
                // When the whole network is dry, leave ordinary item hauling
                // available for a player who also keeps barrels on deck.
                if (slot.Count+slot.Level<=0 && !tanks.Exists(t=>t.Count>0) && !taps.Exists(t=>t.Stock.Count>0)) continue;
                supplied.Add(id);
                // Native farms discard a fraction too small for the next tick.
                float reserve=m.Farm==null ? .001f : Math.Max(.001f,w.TickSeconds*m.WaterRate);
                if (slot.Count>0 || slot.FillRoom==0 || slot.Level>reserve) continue;
                // One native unit at a time, regardless of overlapping radii.
                if (outlet.Count>0) outlet.Count--;
                else if (Draw(tanks)) storedWater--;
                else
                {
                    // A dry riser can pull from another pressurised branch.
                    var donor=taps.Find(t=>t.Stock.Count>0).Stock;
                    if (donor==null) continue;
                    donor.Count--;
                }
                slot.Count++;
                if (m.Craft!=null) OpenUnit(w,m,slot);
                Water--;
                changed=true;
            }
        }
        // Serve production before storing spare water at the faucets.
        // One unit per tap per tick keeps filling fair on a nearly dry ship.
        foreach(var tap in taps)
            if (!tap.Stock.Full && Draw(tanks))
            {
                tap.Stock.Count++;
                storedWater--;
                changed=true;
            }
        if (changed) w.Machines.Touch();
    }
}

public sealed partial class Flight
{
    internal bool Piped(string site)=>town.Piped(site);
}

internal static class WaterSupply
{
    internal static void Install(Harmony harmony)
    {
        harmony.Patch(AccessTools.Method(typeof(ProductionSystem),"NearestSource"),
            prefix:new HarmonyMethod(typeof(WaterSupply),nameof(AllowFetch)));
    }

    static bool AllowFetch(World world,BuildSite from,string record,ref string? __result)
    {
        if (record!=ShipTown.WaterItem || from.Carried?.Carrier!=Deck.Id ||
            world.SystemOf<Flight>()?.Piped(from.Id)!=true) return true;
        __result=null;
        return false;
    }
}
