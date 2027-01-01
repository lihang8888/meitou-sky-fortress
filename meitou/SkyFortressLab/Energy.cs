// SPDX-License-Identifier: GPL-3.0-or-later
using Meitou.Simulation;
using Meitou.Simulation.Production;

namespace SkyFortressLab;

internal enum Circuit { Main, Valve, Motor, Auxiliary, Bank }
internal enum BankMode { Auto, Reserve, ChargeOnly, Off }
internal sealed record EnergyOrder(Circuit Circuit,string? Site=null):SimCommand;
internal readonly record struct MotorView(string Site,bool On,bool Valve,int Fuel,bool Burning,bool Broken,float Output);
internal sealed record EnergyView(int Oil=0,bool Feed=true,bool Auxiliary=true,BankMode Mode=BankMode.Auto,
    float Wind=0,float Other=0,int Water=0)
{
    internal int Pumps,Online,Buffered;
    internal MotorView?[] Motors {get;init;}=new MotorView?[4];
}

internal sealed partial class ShipTown
{
    internal const int OilCapacity=2000,Buffer=20;
    int oil,closed,next;
    bool feed=true,auxiliary=true;
    BankMode mode;
    internal EnergyView Energy {get;private set;}=new();
    internal int Room=>OilCapacity-oil;
    internal int Deposit(int amount)
    {
        int moved=Math.Clamp(amount,0,Room);
        oil+=moved;
        return moved;
    }
    static int Slot(Mounted f)
    {
        float x=f.Pose.Local.X;
        return (x>0 ? 2 : 0)+(Math.Abs(x)<100 ? 1 : 0);
    }

    internal void Switch(World w,EnergyOrder order)
    {
        switch(order.Circuit)
        {
            case Circuit.Main: feed=!feed; break;
            case Circuit.Auxiliary: auxiliary=!auxiliary; break;
            case Circuit.Bank: mode=(BankMode)(((int)mode+1)%4); break;
            case Circuit.Valve:
            case Circuit.Motor:
                if (order.Site is not { } id || !sites.TryGetValue(id,out var f) ||
                    f.Site is not {Record:Engine,Complete:true,Destroyed:false,Hibernated:false,Dismantling:false} ||
                    w.Machines.Find(id) is not { } m) return;
                if (order.Circuit==Circuit.Valve) closed^=1<<Slot(f);
                else { m.PowerOn=!m.PowerOn; w.Machines.Touch(); }
                break;
        }
    }

    readonly Machine?[] motors=new Machine?[4];
    // Keep the in-progress unit (Level) separate from whole fuel items.
    internal static int FuelLimit(InputSlot input)=>Math.Min(Buffer,input.Recipe.Capacity);
    void Feed(World w)
    {
        Array.Clear(motors);
        foreach(var (id,f) in sites)
            if (f.Site is {Record:Engine,Complete:true,Destroyed:false,Hibernated:false,Dismantling:false} &&
                f.Machine is { Inputs.Length:>0 } m)
            {
                var slot=m.Inputs[0];
                int limit=FuelLimit(slot);
                if (slot.Count>limit)
                {
                    log?.Invoke($"tick={w.Tick} capped turbine fuel site={id} old={slot.Count} limit={limit}");
                    slot.Count=limit;
                    w.Machines.Touch();
                }
                motors[Slot(f)]=m;
            }
        if (!feed || oil==0) return;
        int before=oil;
        for (int idle=0;idle<4 && oil>0;)
        {
            int i=next;
            next=(next+1)%4;
            idle++;
            if ((closed&(1<<i))!=0 || motors[i] is not {PowerOn:true,Broken:false} m) continue;
            var input=m.Inputs[0];
            if (input.Count>=FuelLimit(input)) continue;
            input.Count++;
            oil--;
            idle=0;
        }
        if (before!=oil) w.Machines.Touch();
    }

    void PublishPower(float wind,float other,int water)
    {
        var state=new EnergyView(oil,feed,auxiliary,mode,wind,other,water)
            {Pumps=inlets,Online=liveInlets,Buffered=waitingOil};
        for(int i=0;i<4;i++)
        {
            if (motors[i] is not { } m) continue;
            var input=m.Inputs[0];
            state.Motors[i]=new(m.Site,m.PowerOn,(closed&(1<<i))==0,input.Count,input.Level>0,
                m.Broken,spinning.Contains(m.Site) ? m.OutputNow : 0);
        }
        Energy=state;
    }

    internal void WriteEnergy(BinaryWriter b)
    {
        b.Write(oil); b.Write(closed); b.Write(next); b.Write(feed); b.Write(auxiliary); b.Write((int)mode);
    }
    internal void ReadEnergy(BinaryReader b)
    {
        oil=b.ReadInt32(); closed=b.ReadInt32(); next=b.ReadInt32();
        feed=b.ReadBoolean(); auxiliary=b.ReadBoolean(); mode=(BankMode)b.ReadInt32();
        if ((uint)oil>OilCapacity || (uint)closed>15 || (uint)next>3 || !Enum.IsDefined(mode))
            throw new InvalidDataException("Invalid ship energy controls");
    }
    internal void HashEnergy(ref StateHasher h)
    {
        h.Add(oil); h.Add(closed); h.Add(next); h.Add(feed); h.Add(auxiliary); h.Add((int)mode);
    }
}
