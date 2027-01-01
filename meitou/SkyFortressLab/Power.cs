// SPDX-License-Identifier: GPL-3.0-or-later
using Meitou.Simulation;
using Meitou.Data.World;
using Meitou.Simulation.Production;

namespace SkyFortressLab;

internal sealed partial class ShipTown
{
    readonly List<Machine> grid=[];
    public float Generated,Load,Charge,Capacity;
    public int Water;
    internal int PumpMask {get;private set;}
    internal static float Intake(bool down,WeatherAffecting weather,float wetness)=>
        down ? 1 : weather==WeatherAffecting.Acid ? 0 : Math.Clamp(wetness,0,1);
    public bool Charging;
    public float StorageFlow,Shortfall;
    // Native batteries keep their original game-second units. On the
    // 12,000-unit ship bank, 2,000 spare power stores 60 units/second.
    internal const float BankScale=120;
    readonly Dictionary<string,float> gunSupply=[];
    public float GunPower(string id)=>gunSupply.GetValueOrDefault(id);
    public string[] PoweredGuns=[];
    readonly List<string> powered=[];
    bool outage;
    public string[] Running=[];
    readonly List<string> spinning=[];

    // The ship has a separate grid. Share only its members after PowerTick sets
    // the weather, generator availability and battery ratings. Production
    // consumes these grants and burns fuel through its usual input slots.
    public void Supply(World w, Helm helm)
    {
        ResolveMachines(w);
        var p=Centre;
        var wind=w.Weather?.At(p.X,p.Z)?.WindSpeed ?? 10;
        float station=helm.Station && helm.Fold>=1 ? 2000*Math.Clamp(wind/10,0,1) : 0;
        Feed(w);
        float other=0;
        Generated=station;
        PumpMask=0;
        grid.Clear();
        spinning.Clear();
        Load=Charge=Capacity=StorageFlow=Shortfall=0;
        gunSupply.Clear();
        powered.Clear();
        foreach(var (id,f) in sites)
        {
            if (!f.Site.Complete || f.Site.Destroyed || f.Site.Hibernated || f.Machine is not { } m) continue;
            if (f.Site.Record==Pump && m.Output!=null)
            {
                // The external catchment is always exposed, even though
                // the reservoir itself sits below the deck. Use one native
                // production channel, so rain never doubles pumping output.
                bool live=m.PowerOn && !m.Broken && !f.Site.Dismantling;
                if (live) PumpMask|=f.Pose.Local.X<0 ? 1 : 2;
                var weather=w.Weather?.At(m.Position.X,m.Position.Z);
                m.Rain=live ? Intake(helm.Landed && helm.Moor>=1,
                    weather?.Affect ?? default,weather?.Wetness ?? 0) : 0;
            }
            if (m.Data.IsGenerator)
            {
                m.Usage=0;
                if (!auxiliary && f.Site.Record!=Engine) continue;
                if (!m.PowerOn || m.Broken || m.Inputs.Any(x=>x.Count==0 && x.Level<=0)) continue;
                Generated+=Math.Max(0,m.OutputNow);
                if (f.Site.Record!=Engine) other+=Math.Max(0,m.OutputNow);
                if (f.Site.Record==Engine && m.OutputNow>0) spinning.Add(id);
            }
            else if (m.Data.IsConsumer)
            {
                m.Demand=m.PowerOn && !m.Broken && (m.Active || f.Site.Record is Tap or OilInlet) ? Math.Abs(m.Data.PowerOutput) : 0;
                Load+=m.Demand;
            }
            else if (!m.Data.IsBattery) continue;
            grid.Add(m);
        }
        if (!Running.SequenceEqual(spinning)) Running=spinning.ToArray();
        float spare=Generated-Load,paid=0;
        foreach(var b in grid)
        {
            if (!b.Data.IsBattery) continue;
            float rate=b.Rated;
            b.Granted=0;
            if (mode!=BankMode.Off && b.PowerOn && !b.Broken && rate>0)
            {
                float dt=w.TickSeconds*(sites[b.Site].Site.Record==Battery ? BankScale : 1);
                float reserve=mode==BankMode.Reserve ? b.Store*.25f : 0;
                float min=mode==BankMode.ChargeOnly ? 0 : -rate*Math.Clamp((b.Charge-reserve)/dt,0,1);
                float max=rate*Math.Clamp((b.Store-b.Charge)/dt,0,1);
                b.Granted=Math.Clamp(spare,min,max);
                spare-=b.Granted;
                b.Charge=Math.Clamp(b.Charge+b.Granted/rate*dt,0,b.Store);
                paid+=Math.Max(0,b.Granted);
            }
            StorageFlow+=b.Granted;
            b.GridDraining=b.Granted<0; b.GridCharging=b.Granted>0; b.OnGrid=true;
            Charge+=b.Charge; Capacity+=b.Store;
        }
        Charging=paid>0;
        Shortfall=Math.Max(0,-spare);
        if (outage!=(Shortfall>.001f) || w.Tick%900==0)
            log?.Invoke($"tick={w.Tick} grid generation={Generated:F1} load={Load:F1} flow={StorageFlow:F1} bank={Charge:F2}/{Capacity:F0} missing={Shortfall:F1}");
        outage=Shortfall>.001f;
        float share=Load>0 ? Math.Clamp(1+spare/Load,0,1) : 1;
        float use=Generated>station ? Math.Clamp((Load*share+paid-station)/(Generated-station),0,1) : 0;
        foreach(var m in grid)
        {
            if (m.Data.IsGenerator) m.Usage=m.OutputNow>0 ? use : 0;
            if (!m.Data.IsConsumer) continue;
            m.HasPower=m.PowerOn && !m.Broken && share>0;
            m.Power=m.HasPower ? share : 0;
            m.Granted=m.Demand*m.Power;
            if (sites[m.Site].Gun && m.Demand>0)
            {
                gunSupply[m.Site]=m.Power;
                if (m.Power>=.9999f) powered.Add(m.Site);
            }
        }
        CollectFuel(w);
        Distribute(w);
        PublishPower(station,other,storedWater);
        if (!PoweredGuns.SequenceEqual(powered)) PoweredGuns=powered.ToArray();
    }
}
