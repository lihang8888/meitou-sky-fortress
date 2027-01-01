// SPDX-License-Identifier: GPL-3.0-or-later
using System.Numerics;
using Meitou.Simulation;

namespace SkyFortressLab;

internal readonly record struct CrewInfo(CharacterId Id,Vector3 Local,bool Assigned,bool Crossing,bool Blocked,int Queued,Vector3 Goal,string? Bed=null);

// Published to parallel render jobs. Never change an index once published.
// Slot lookup is fast, but a recycled slot must also match the generation.
internal sealed class CrewIndex(CharacterId[] ids)
{
    readonly Dictionary<int,int> slots=Build(ids);
    internal CharacterId[] Ids=>ids;
    static Dictionary<int,int> Build(CharacterId[] people)
    {
        var map=new Dictionary<int,int>(people.Length);
        for(int i=0;i<people.Length;i++) map.Add(people[i].Slot,i);
        return map;
    }
    internal int Find(CharacterId id)=>slots.TryGetValue(id.Slot,out int i) && ids[i]==id ? i : -1;
    internal static int Find(CrewIndex? index,CrewInfo[] roster,CharacterId id)
    {
        if (index!=null) return index.Find(id);
        for(int i=0;i<roster.Length;i++) if (roster[i].Id==id) return i;
        return -1;
    }
}

public sealed record ShipView(Vector3 Position,float Yaw,float Speed,float Cruise,float Altitude,float Clearance,
    int Vertical, bool Parked,bool Landing,bool Building,bool Station,bool Ramp,bool Lights,bool Follow,
    float Extension,float Fold,int Crew,int Sites,int Guns,Vector3? Goal,Vector3 Foot,Vector3[] Anchors,float Moor,
    bool Underway,float Supply,float Demand,float Charge,float Capacity,int Water,string[] Running)
{
    internal float FixedY {get;init;}
    internal float FlightHeight {get;init;}
    internal bool LockedAltitude=>!Parked && !Landing && !Follow;
    internal string HeightLabel=>$"{(Parked ? "系泊" : Landing ? "降落" : Follow ? "离地" : "海拔")} {(LockedAltitude ? FixedY : Altitude)/10:0.#}m";
    internal Vector3[] Intakes {get;init;}=[];
    internal EnergyView Energy {get;init;}=new();
    internal int Taps {get;init;}
    internal int LiveTaps {get;init;}
    internal int WaterUsers {get;init;}
    internal int[] OpenWindows {get;init;}=[];
    internal HighDeck Sky {get;init;}=HighDeck.Empty;
    internal int Terraces {get;init;}
    internal Access Links {get;init;}
    internal float[] Stairs {get;init;}=[];
    internal CabinNavigation.Room[] Rooms {get;init;}=[];
    public string TownId {get;init;}="";
    public bool Editing {get;init;}
    internal CrewIndex? Index {get;init;}
    internal CrewInfo[] Roster {get;init;}=[];
    internal int Approaching {get;init;}
    internal int Unfinished {get;init;}
    internal bool Routing {get;init;}
    internal bool Charging {get;init;}
    internal float TurnDemand {get;init;}
    internal float TickSeconds {get;init;}
    internal float Flow {get;init;}
    internal float Shortfall {get;init;}
    internal string[] Houses {get;init;}=[];
    internal BarrelDrive[] Barrels {get;init;}=[];
    internal float Spin(string site,double tick)
    {
        foreach(var barrel in Barrels)
            if (barrel.Site==site) return barrel.At(tick,TickSeconds).Angle;
        return 0;
    }
    internal string[] GunSites {get;init;}=[];
    internal string[] PoweredGuns {get;init;}=[];
    public CharacterId[] Riders {get;init;}=[];
    // Fixed bow headstock sits ahead of the bumper and between the two gun stairwells.
    internal const int MaxLadder=900;
    public static readonly Vector3 Gate=new(0,16,680);
    public static readonly Vector3[] Legs=(from z in new[]{-440,440} from x in new[]{-460,460}
        select new Vector3(x,-44,z)).ToArray();
}

public sealed partial class Flight
{
    Vector3? landing;
    bool SafeFoot(World w,out Vector3 foot)
    {
        var pose=helm.Pose;
        foot=default;
        bool Stand(Vector3 at,out float y)
        {
            float ground=w.Walkability.TerrainHeight(at.X,at.Z);
            return w.Walkability.TryStand(at.X,at.Z,ground,out y) && MathF.Abs(y-ground)<8;
        }
        if (landing is { } saved)
        {
            foot=saved;
            return Stand(saved,out float h) && MathF.Abs(h-saved.Y)<3;
        }
        if (!helm.Landed) return false;
        // Prefer a comfortable slope. All three contact pads must have support.
        int probes=0,noStand=0,overreach=0,uneven=0,blocked=0;
        // Extend farther on descending ground. Keep the same centreline,
        // allow up to 54 degrees, never bridge through a ridge.
        for(int iReach=0;iReach<=48;iReach++)
        {
            int reach=iReach<=20 ? 220+(iReach%2==0 ? -1 : 1)*((iReach+1)/2)*10 : 320+(iReach-20)*12;
            probes++;
            var local=ShipView.Gate+Vector3.UnitZ*reach;
            var point=pose.ToWorld(local);
            if (!Stand(point,out float y)) {noStand++;continue;}
            float drop=point.Y-y;
            if (drop<10 || drop>reach*1.376f || drop*drop+reach*reach>ShipView.MaxLadder*ShipView.MaxLadder) {overreach++;continue;}
            if (!Stand(pose.ToWorld(local+Vector3.UnitX*15),out var l) ||
                !Stand(pose.ToWorld(local-Vector3.UnitX*15),out var r) ||
                Math.Max(Math.Abs(y-l),Math.Abs(y-r))>6) {uneven++;continue;}
            bool clear=true;
            int steps=Math.Max(16,reach/12);
            for (int i=1;i<steps;i++)
            {
                var p=pose.ToWorld(ShipView.Gate+new Vector3(0,-drop,reach)*(i/(float)steps));
                if (!(w.Walkability.TerrainHeight(p.X,p.Z)<p.Y-1)) { clear=false; break; }
            }
            if (!clear) {blocked++;continue;}
            foot=point with {Y=y};
            landing=foot;
            return true;
        }
        log?.Invoke($"tick={w.Tick} ramp rejected at={pose.Position} probes={probes} stand={noStand} reach={overreach} sides={uneven} obstruction={blocked}");
        return false;
    }

    Vector3[] Intakes(World w)
    {
        if (town.PumpMask==0 || helm.Moor<=0) return [];
        var ends=new Vector3[2];
        for(int i=0;i<2;i++)
        {
            if ((town.PumpMask&(1<<i))==0) continue;
            var outlet=Rig.IntakeRoot(i);
            var tip=outlet+new Vector3(i==0 ? -8 : 8,0,-5);
            var p=helm.Pose.ToWorld(tip);
            float floor=w.Walkability.TerrainHeight(p.X,p.Z)-helm.Position.Y;
            if (float.IsFinite(floor) && floor<outlet.Y-5) ends[i]=tip with {Y=floor};
        }
        return ends;
    }

    Vector3[] Moorings(World w)
    {
        if (helm.Moor<=0) return [];
        var pose=helm.Pose;
        var ends=new Vector3[ShipView.Legs.Length];
        for (int i=0;i<ends.Length;i++)
        {
            var origin=ShipView.Legs[i];
            ends[i]=origin;
            var outward=new Vector3(MathF.CopySign(.72f,origin.X),0,MathF.CopySign(.69f,origin.Z));
            for(int j=0;j<2;j++)
            {
                var end=origin+outward*(j==0 ? 180 : 95);
                var p=pose.ToWorld(end);
                float y=w.Walkability.TerrainHeight(p.X,p.Z);
                if (!(p.Y-y is >8 and <900)) continue;
                ends[i]=end with {Y=y-pose.Position.Y};
                break;
            }
        }
        return ends;
    }

    CrewIndex? rosterIndex;
    CrewInfo[] SampleCrew()
    {
        var sample=new CrewInfo[crew.Count];
        var ids=rosterIndex?.Ids;
        bool same=ids?.Length==sample.Length;
        int i=0;
        foreach(var r in crew.Values)
        {
            if (same && ids![i]!=r.Id) same=false;
            sample[i++]=new(r.Id,r.Local,r.Work!=null,r.Crossing!=0,r.Blocked,r.Stops.Count,r.Goal,r.Sleeping?.Bed);
        }
        if (!same) rosterIndex=new(Array.ConvertAll(sample,r=>r.Id));
        return sample;
    }

    public object Publish(World w)
    {
        if (!active) return null!;
        Vector3? goal=helm.Target is { } g ? new(g.X,w.Walkability.TerrainHeight(g.X,g.Y),g.Y) : null;
        var roster=SampleCrew();
        return new ShipView(helm.Position,helm.Yaw,helm.Speed,helm.Cruise,helm.Altitude,
            helm.Position.Y-helm.GroundLevel-132.3f,Math.Sign(helm.Vertical),helm.Landed,helm.Landing,helm.Building,
            helm.Station,helm.Ramp,helm.Lights,helm.Follow,helm.Extension,helm.Fold,crew.Count,town.Count,
            town.Guns,goal,landing ?? helm.Pose.ToWorld(ShipView.Gate),Moorings(w),helm.Moor,
            !helm.Landed && (helm.Moving || helm.Vertical!=0 || helm.Moor>0 || helm.Fold>0 || helm.Extension>0),
            town.Generated,town.Load,town.Charge,town.Capacity,town.Water,town.Running)
        {
            FixedY=helm.FixedY,FlightHeight=helm.FlightHeight,
            Intakes=Intakes(w),Energy=town.Energy,Taps=town.TapCount,LiveTaps=town.LiveTaps,WaterUsers=town.Consumers,
            Sky=town.Sky,Terraces=town.Terraces,OpenWindows=town.OpenWindows,Links=town.Routes.Links,Stairs=town.Routes.Stairs,Rooms=Cabins?.Rooms ?? [],Riders=rosterIndex!.Ids,TownId=town.Id,Editing=helm.Editing,
            Roster=roster,Index=rosterIndex,
            TickSeconds=w.TickSeconds,TurnDemand=helm.TurnDemand,Houses=town.Houses,GunSites=town.GunSites,Barrels=PublishBarrels(),Flow=town.StorageFlow,Shortfall=town.Shortfall,PoweredGuns=town.PoweredGuns,
            Charging=town.Charging,Approaching=incoming.Count,Unfinished=town.Unfinished,Routing=Cabins?.Busy==true
        };
    }
}
