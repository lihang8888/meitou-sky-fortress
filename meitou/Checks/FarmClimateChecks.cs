// SPDX-License-Identifier: GPL-3.0-or-later
using System.Numerics;
using Meitou.Content;
using Meitou.Data;
using Meitou.Data.Gameplay;
using Meitou.Data.Gameplay.Construction;
using Meitou.Data.World;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Construction;
using Meitou.Simulation.Items;
using Meitou.Simulation.Movement;
using Meitou.Simulation.Production;
using SkyFortressLab;

static class FarmClimateChecks
{
    static void Check(bool ok,string why)
    {
        if (!ok) throw new InvalidDataException(why);
    }

    public static void Run(GameDatabase db,GameInstall install)
    {
        var constants=GameConstants.FromDatabase(db);
        var items=new ItemFactory(db,constants);
        var map=BiomeMap.Create(db,WeatherAreas.Load(install));
        var field=new ResourceField(db,map);
        var prod=new ProductionSystem(db,constants,BodyOptions.Default,items,map);
        var cons=new ConstructionSystem(db,constants,BodyOptions.Default,items,[],"player");
        using var w=new World(new WorldSettings {Threads=1},new OpenGroundWalkability((_,_)=>0),[cons,prod]);
        w.Player.Faction=1;
        w.Research.CompleteAll(db);
        const string wheat="40561-small_changes_otto.mod",soil="40548-small_changes_otto.mod";
        var east=new Deck(new(140035,384,63488),Quaternion.Identity);
        var green=new Deck(new(-31842,384,-37743),Quaternion.Identity);
        var town=new ShipTown(Console.WriteLine);
        BuildSite Make(string record,Vector3 point,string? parent=null)=>
            cons.PlaceSites(w,[new(record,point,Quaternion.Identity,parent==null ? 0 : 1,parent)],complete:true).Single()!;
        Machine Device(BuildSite s)
        {
            prod.Ensure(w,s);
            return w.Machines.Find(s.Id)!;
        }
        var land=Device(Make(wheat,east.Position+new Vector3(0,-384,0)));
        var hull=Make(ShipTown.Hull,east.Position);
        town.MountHull(w,hull);
        town.IndexWorld(w);
        w.CarrierSpaces.SetFloors(Deck.Id.Owner,[east.Floor(false)]);
        var a=Make(wheat,east.ToWorld(new(-120,16,0)));
        var b=Make(wheat,east.ToWorld(new(120,16,0)));
        var c=Make(soil,east.ToWorld(new(0,16,200)));
        var house=Make("4078-D-TwoStorey.mod",east.ToWorld(new(0,16,-240)));
        var roof=Make(wheat,east.ToWorld(new(0,110,-240)),house.Id);
        roof.Outside=true;
        town.ClaimNewSites(w,east,[]);
        var left=Device(a);
        var right=Device(b);
        var fieldCrop=Device(c);
        var covered=Device(roof);
        void Move(Deck d)=>town.Move(w,d,false,null);
        Move(east);
        Check(a.Carried!=null && b.Carried!=null && c.Carried!=null && roof.Carried!=null && land.CropMatch==0 &&
            left.CropMatch==0 && covered.CropMatch==1 && fieldCrop.Yield==0,"initial ship climate");
        var harvest=HarmonyLib.AccessTools.Method(typeof(ProductionSystem),"PlantYield");
        int Pick(Machine m)=>(int)harvest.Invoke(null,[w,m,100f])!;
        Check(Pick(left)==0 && Pick(covered)==2,"native wheat harvest before flight");
        var state=left.Farm!;
        state.Growth=.73f;
        state.HarvestProgress=.21f;
        left.Inputs[0].Level=.43f;
        left.Output!.Count=2;
        float oldRate=left.WaterRate;
        Move(green);
        var fresh=Device(Make(wheat,left.Position));
        Check(left.CropMatch==1 && left.CropMatch==fresh.CropMatch && left.Yield==fresh.Yield &&
            left.WaterRate==fresh.WaterRate && Math.Abs(left.WaterRate/oldRate-.6f)<.0001f &&
            fieldCrop.Yield==1 && land.CropMatch==0 && covered.CropMatch==1 && roof.Outside,"native farm comparison");
        Check(Pick(left)==2 && Pick(covered)==2,"native wheat harvest after crossing");
        Console.WriteLine("PASS East to Okran's Pride matches fresh wheat, water x0.6, land unchanged");
        Move(green with {Position=green.Position with {Y=3000}});
        Check(fieldCrop.Yield==0 && left.Yield==1,"height-only flight");
        Move(green);
        Check(fieldCrop.Yield==1,"fertility on descent");
        // Locate a live boundary. Rotate the ship in place to exchange zones.
        var crop=left.Data.Farm!;
        float x=green.Position.X,z=green.Position.Z;
        float Match(float xx)=>field.CropMatch(crop,xx,z,false);
        while (x<140000 && Match(x-120)==Match(x+120)) x+=40;
        Check(x<140000,"missing biome boundary");
        var border=new Deck(new(x,384,z),Quaternion.Identity);
        Move(border);
        float first=left.CropMatch,second=right.CropMatch;
        Check(first!=second && first==Match(x-120) && second==Match(x+120),"individual plots at border");
        Move(border with {Rotation=new Quaternion(0,1,0,0)});
        Check(left.CropMatch==second && right.CropMatch==first,"turn across boundary");
        Move(east);
        Check(left.CropMatch==0 && covered.CropMatch==1 && left.WaterRate==oldRate &&
            ReferenceEquals(left.Farm,state) && state.Growth==.73f && state.HarvestProgress==.21f &&
            left.Inputs[0].Level==.43f && left.Output.Count==2,"return without reset");
        Check(Pick(left)==0 && Pick(covered)==2,"native wheat harvest on return");
        Console.WriteLine("PASS native PlantYield at skill 100, exposed wheat 0 to 2 to 0, roof stays 2");
        Console.WriteLine("PASS altitude and rotation across biomes, open roof, return trip, growth and inventory");
        // A replacement machine may reuse the same ID and leave Count unchanged.
        var old=left.Position;
        var count=w.Machines.Count;
        var remove=HarmonyLib.AccessTools.Method(typeof(MachineRegistry),"Remove",[typeof(string)]);
        Check((bool)remove.Invoke(w.Machines,[a.Id])!,"cannot remove old machine");
        var next=Device(a);
        Check(!ReferenceEquals(left,next) && w.Machines.Count==count,"replacement setup");
        Move(green);
        Check(next.Position==a.Position && next.Position!=old && left.Position==old && next.CropMatch==1,
            "stale machine reference after replacement");
        var final=a.Position;
        Check(w.Buildings.Remove(a),"remove aboard site");
        Move(east);
        Check(!town.Has(a.Id) && a.Position==final && next.Position==final,"retired site followed hull");
        Console.WriteLine("PASS machine replacement at same ID, unchanged count, removed site leaves carrier");
    }
}
