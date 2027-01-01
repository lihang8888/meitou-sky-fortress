// SPDX-License-Identifier: GPL-3.0-or-later
using System.Numerics;
using Meitou.Modding;
using Meitou.Simulation;
using Meitou.Simulation.Production;
using M=System.Numerics.Matrix4x4;

namespace SkyFortressLab;

public sealed partial class Rig
{
    internal SiteDrawCache DrawCache {get;init;}=new();
    readonly List<(string Key,string Model,M At,bool Panel)> structure=[];
    (bool Cut,bool Gallery,Access Links)? structureMode;

    // Only the fixed fittings are retained. Visibility of upper panels,
    // liquid levels, valves, animated parts and indicators are sampled live.
    void BuildStructure(bool cut,bool gallery,Access links)
    {
        structure.Clear();
        void Fit(string key,string part,M local)=>
            structure.Add(("hold/"+key,Fittings[part],local,part=="Baffle"));
        Fit("floor","HoldFloor",M.Identity);
        Fit("room","EngineRoom",M.Identity);
        if (!cut)
        {
            Fit("liner","HullLiner",M.Identity);
            Fit("services","HullServices",M.Identity);
            Fit("bow","BowApron",M.Identity);
        }
        if (gallery)
        {
            const float y=Hold.GalleryY;
            Fit("rails","GalleryRail",M.Identity);
            Fit("bowHeader","Header",T(0,-48,445));
            Fit("aftHeader","Header",T(0,-48,-415));
            for(int i=0;i<Lanterns.Length;i++)
            {
                var lamp=Lanterns[i];
                int side=Math.Sign(lamp.X);
                Fit("lamp/"+i,"CageLight",M.CreateRotationY(side<0 ? MathF.PI : 0)*M.CreateTranslation(lamp));
            }
            Fit("drums","DrumRack",T(-160,-48,-130));
            foreach(int x in new[]{-270,0,270})
                for(int z=-285;z<=315;z+=200)
                    Fit($"aisle/{x}/{z}","PipeBridge",T(x,y,z));
            foreach(int side in new[]{-1,1})
            {
                var across=M.CreateRotationY(side*MathF.PI/2);
                foreach(int z in new[]{-365,-65,155,395})
                    Fit($"cross/{side}/{z}","PipeBridge",M.CreateScale(40f/48,1,222f/200)*across*T(side*135,y,z));
                Fit($"bowStep/{side}","PitStair",T(side*230,y,415));
                Fit($"sternStep/{side}","PitStair",M.CreateRotationY(MathF.PI)*T(side*230,y,-385));
                if ((links&Hold.Flag(Hold.Ladder,side))!=0)
                    Fit($"access/{side}","PitStair",across*T(side*300,y,-65));
                else Fit($"sideStop/{side}","Bulkhead",across*T(side*299,y,-65));
                foreach(int z in new[]{215,-20,-295})
                    Fit($"steps/{side}/{z}","PitStair",across*T(side*20,y,z));
                foreach(int z in new[]{265,-245})
                {
                    var rack=T(side*160,-48,z);
                    Fit($"rack/{side}/{z}","ServiceRack",rack);
                    Fit($"feed/{side}/{z}","PitFeed",rack);
                    Fit($"lockers/{side}/{z}","Lockers",T(side*35,-48,z+25));
                }
                Fit($"cond/{side}","Condenser",T(side*223,-48,55));
                Fit($"pool/{side}","Reservoir",T(side*160,-48,-130));
                foreach(int z in new[]{375,135,-85})
                {
                    var wall=T(side*135,y,z);
                    Fit($"sill/{side}/{z}","Sill",wall);
                    Fit($"wall/{side}/{z}","Baffle",wall);
                }
            }
        }
        foreach(int side in new[]{-1,1})
        {
            if (cut) Fit("landing/"+side,"SideSpan",M.CreateScale(.28f,1,.8f)*T(side*228,-48,620));
            else Fit("bow/"+side,"FlightSteps",M.CreateRotationY(side<0 ? MathF.PI : 0)*T(side*100,16,620));
            if ((links&Hold.Flag(Hold.Door,side))==0)
                Fit("seal/"+side,"Bulkhead",T(side*390,-48,-605));
            // The exterior stern deck normally continues past the hatch.
            // In section, show only the connected lane to its exit.
            if (!cut || (links&Hold.Flag(Hold.Door,side))!=0)
            {
                float length=cut ? -605-Hold.SternPad : 41;
                Fit("aftSpan/"+side,"SideSpan",M.CreateScale(length/200,1,1.1f)*
                    M.CreateRotationY(MathF.PI/2)*T(side*390,-48,-605-length/2));
            }
            bool access=(links&Hold.Flag(Hold.Ladder,side))!=0;
            var pad=M.CreateScale(.5f,1,1)*M.CreateRotationY(side<0 ? MathF.PI : 0);
            if (!cut || access)
            {
                float end=access ? Hold.SideX-10 : 500;
                Fit("span/"+side,"SideSpan",M.CreateScale((end-300)/200,1,1)*T(side*(300+end)/2,-48,-65));
                Fit("top/"+side,"SideFoot",pad*M.CreateTranslation(Hold.Socket(side)));
            }
            if (access)
            {
                Fit("stairs/"+side,"FlightSteps",M.CreateScale(1,1,.5f)*M.CreateRotationY(MathF.PI/2)*T(side*Hold.SideX,16,50));
                Fit("foot/"+side,"SideFoot",pad*T(side*Hold.SideX,-48,-65));
            }
            else if (!cut) Fit("side/"+side,"Bulkhead",M.CreateRotationY(MathF.PI/2)*T(side*501,-48,-65));
        }
        if (cut)
            foreach(var node in Hold.Seats)
            {
                if (node.NodeType==Hold.Node(Hold.Door)) continue;
                var p=node.Position;
                var top=Hold.Console(p);
                string key=$"{p.X}/{p.Z}";
                Fit("desk/"+key,"GalleryDesk",T(top.X,top.Y,top.Z+12));
                if (node.NodeType==Hold.Node(ShipTown.Engine))
                    Fit("frame/"+key,"EngineFrame",T(p.X,p.Y,p.Z));
                // Leave the inner turbine stair landing clear.
                if (Math.Abs(p.X)>100)
                    Fit("duct/"+key,"Conduit",T(p.X,p.Y,top.Z+14));
            }
    }

    static MachineSnapshot? Tap(WorldSnapshot snapshot,string id)
    {
        var list=snapshot.Machines;
        for(int i=0;i<list.Count;i++) if (list[i].Site==id) return list[i];
        return null;
    }

    internal void DrawHold(ModMeshes output,Deck deck,ShipView s,WorldSnapshot snapshot,bool cut,Vector3 eye,Vector3 focus)
    {
        var parent=deck.Transform;
        bool gallery=cut || s.OpenWindows.AsSpan().ContainsAnyExcept(0);
        if (structureMode!=(cut,gallery,s.Links))
        {
            BuildStructure(cut,gallery,s.Links);
            structureMode=(cut,gallery,s.Links);
        }
        foreach(var (key,model,local,panel) in structure)
        {
            if (panel && (eye.Z-local.M43)*(focus.Z-local.M43)<=0) continue;
            output.DrawBuilding(key,model,local*parent);
        }
        if (gallery)
        {
            void Fit(string key,string part,M local)=>output.DrawBuilding(key,Fittings[part],local*parent);
            if (cut && s.Lights)
            for(int i=0;i<Lanterns.Length;i++)
            {
                var lamp=Lanterns[i];
                float age=SparkAge(lightTime,i);
                if (age>=.75f) continue;
                for(int n=0;n<7;n++)
                    if (Spark(lamp,age,n,out var mote)) Fit($"hold/spark/{i}/{n}","Spark",mote);
            }
            if (s.Energy.Oil>0)
                Fit("hold/oil","OilLine",T(-160,-45+23f*s.Energy.Oil/ShipTown.OilCapacity,-130));
            if (s.Energy.Water>0)
                Fit("hold/water","Waterline",T(160,-45+23*Math.Clamp(s.Energy.Water/2000f,0,1),-130));
        }
        foreach(var (offset,part) in DrawCache.Prepare(snapshot.Buildings))
        {
            var site=snapshot.Buildings[offset];
            if (!cut && site.Carrier==Deck.Id && site.Complete && !site.Destroyed && site.Record==ShipTown.Tap &&
                Tap(snapshot,site.Id) is {Output:{ } water} tap)
            {
                var mount=part.Local*parent;
                var fill=Math.Clamp(water.Count/(float)ShipTown.TankSize,0,1);
                bool pressure=tap.Power is {PowerOn:true,Granted:>=4.999f} && !tap.Broken;
                output.DrawBuilding(part.Float,Fittings["SightFloat"],T(-3.85f,4.9f+fill*7.2f,-3.13f)*mount,null,Deck.Id);
                output.DrawBuilding(part.Dial,Fittings["TapNeedle"],
                    M.CreateRotationZ(pressure && water.Count>0 ? 1.05f : 3.6f)*T(.1f,11,-3.4f)*mount,null,Deck.Id);
            }
            if (!site.Complete || site.Destroyed || !Hold.Ours(site.Carrier) || !Hold.Equipment(site.Record) ||
                cut && site.Carrier!=Hold.Id) continue;
            var at=part.Local;
            if (cut)
            {
                string bank=site.Record switch {
                    ShipTown.Battery=>"CellVault",ShipTown.Engine=>"ExhaustBank",_=>"FilterPlant"
                };
                output.DrawBuilding(part.Bank,Fittings[bank],at*parent);
            }
            if (site.Record==ShipTown.Engine)
            {
                float cycle=s.Running.Contains(site.Id) ? engine : 0;
                for(int side=-1;side<=1;side+=2)
                    output.DrawBuilding(part.Impeller(side),Fittings["Impeller"],M.CreateRotationZ(side*cycle)*T(side*18,24,-30)*at*parent);
            }
            else if (site.Record==ShipTown.Battery && s.Capacity>0)
            {
                int leds=(int)Math.Clamp(MathF.Ceiling(4*s.Charge/s.Capacity),0,4);
                for(int i=0;i<leds;i++) output.DrawBuilding(part.Led(i),Fittings["Indicator"],T(18*i-27,25,-28)*at*parent);
            }
        }
    }
}
