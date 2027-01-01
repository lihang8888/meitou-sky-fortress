// SPDX-License-Identifier: GPL-3.0-or-later
using System.Numerics;
using Meitou.Simulation;
using Meitou.Simulation.Production;

namespace SkyFortressLab;

internal sealed partial class ShipTown
{
    internal const string OilInlet="100282-SkyFortressLab.mod", FuelItem="1514-gamedata.base";
    int inlets,liveInlets,waitingOil;

    // One pickup per simulated second. The passive native output slot
    // persists the queue, so a save or a manual withdrawal cannot clone it.
    void CollectFuel(World w)
    {
        inlets=liveInlets=waitingOil=0;
        int period=Math.Max(1,(int)MathF.Round(1/w.TickSeconds));
        bool changed=false;
        foreach(var (id,f) in sites)
        {
            if (f.Record!=OilInlet || f.Pose.Carrier!=Deck.Id || !Ready(f.Site) ||
                f.Machine is not {Output:{ } queue} m || queue.Recipe.Item!=FuelItem) continue;
            inlets++;
            bool online=!m.Broken && m.PowerOn && m.Demand>0 && m.Power>=.9999f;
            if (online) liveInlets++;
            if (online && w.Tick%period==0)
            {
                if (w.Tick%(period*2)==0 && queue.Count>0 && Deposit(1)==1)
                {
                    queue.Count--;
                    changed=true;
                }
                // Drain only real production outputs, never a storage box,
                // generator input, cargo inventory or a second inlet.
                if (!queue.Full && Room>0 && Source(f.Pose.Local) is { } stock)
                {
                    stock.Count--;
                    queue.Count++;
                    changed=true;
                }
            }
            waitingOil+=queue.Count;
        }
        if (changed) w.Machines.Touch();
    }

    OutputSlot? Source(Vector3 at)
    {
        OutputSlot? best=null;
        foreach(var (id,f) in sites)
        {
            if (f.Record==OilInlet || f.Pose.Carrier!=Deck.Id || !Ready(f.Site) ||
                Vector3.DistanceSquared(f.Pose.Local,at)>Radius*Radius ||
                f.Machine is not {Broken:false,Closed:false,Output:{Count:>0} output} m ||
                m.Data.IsStorage || output.Recipe.Item!=FuelItem) continue;
            if (best==null || output.Count>best.Count) best=output;
        }
        return best;
    }
}
