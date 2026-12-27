// SPDX-License-Identifier: GPL-3.0-or-later
using System.Numerics;
using Meitou.Data;
using Meitou.Data.Fcs;
using Meitou.Game.Building;
using Meitou.Data.Gameplay;
using Meitou.Data.Gameplay.Construction;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Construction;
using Meitou.Simulation.Items;
using Meitou.Simulation.Movement;
using Meitou.Simulation.Production;
using SkyFortressLab;

static class TownChecks
{
    static void Check(bool ok,string reason)
    {
        if (!ok) throw new Exception(reason);
    }

    public static void Run(GameDatabase db,Meitou.Content.GameInstall install)
    {
        var constants=GameConstants.FromDatabase(db);
        var items=new ItemFactory(db,constants);
        var ground=new OpenGroundWalkability((_,_)=>3500);
        var flight=new Flight(Console.WriteLine);
        var prod=new ProductionSystem(db,constants,BodyOptions.Default,items,null);
        var foreign=PlacementTown.Outpost(new(8500,1000),1000,false);
        var cons=new ConstructionSystem(db,constants,BodyOptions.Default,items,[foreign],"player");
        using var w=new World(new WorldSettings {Threads=1},ground,[cons,prod,flight]);
        w.Player.Faction=1;
        w.Research.CompleteAll(db);
        var start=new Vector3(1000,3500,1000);
        var pilot=w.Characters.Spawn(new CharacterHot {Position=start,WalkSpeed=30,MaxSpeed=60,Health=100},
            new CharacterCold {IsPlayer=true,Faction=1},w.Tick);
        void Order(ActionKind a,Vector2 goal=default)
        {
            w.Commands.Enqueue(new PilotCommand(a,pilot,goal){Tick=w.Tick});
            w.RunTick();
        }
        PlannedBuilding Plan(string record,Vector3 point)=>new(record,point,Quaternion.Identity,BoundsSize:new(30,25,30));
        var enemyPlan=Plan(ShipTown.Hull,new(8500,3500,1000));
        Check(cons.PlaceSites(w,[enemyPlan],complete:true).Single()==null,"ignored foreign town");
        var house=db.OfType(FcsRecordType.Building).First(x=>x.GetBool("creates player town") &&
            cons.Data(x.StringId) is {HasInterior:true,LinksTogether:false,IsDoor:false,IsWallGate:false}).StringId;
        var existing=cons.PlaceSites(w,[Plan(house,start)],complete:true).Single()!;
        var town=w.Buildings.Towns.Single();
        var number=town.Number;
        var at=town.Position;
        var hull=cons.PlaceSites(w,[Plan(ShipTown.Hull,start+Vector3.UnitX*150)],complete:true).Single()!;
        Check(hull.Town==number,"fixture not in town");
        w.RunTick();
        void CheckTown()
        {
            Check(w.Buildings.Towns.Count==1 && w.Buildings.FindTown(number)==town && existing.Town==number &&
                existing.Carried==null && Vector3.Distance(town.Position,at)<1,"changed existing town");
            Check(hull.Carried!=null && w.Buildings.All.Where(b=>b.Carried!=null).All(b=>b.InNoTown &&
                b.Town==0 && b.ForeignTown==Meitou.Data.Save.Hand.NoTown),"carried site linked to town");
        }
        CheckTown();
        w.Commands.Enqueue(new TerraceOrder(3){Tick=w.Tick});
        w.RunTick();
        Order(ActionKind.Takeoff);
        Order(ActionKind.Go,new(8500,1000));
        for(int i=0;i<6600;i++) w.RunTick();
        CheckTown();
        Check(Vector2.Distance(new(hull.Position.X,hull.Position.Z),new(8500,1000))<6,"foreign overflight");
        var view=w.Snapshot.Extra<ShipView>()!;
        Check(view.TownId==hull.Id && !view.Building && w.Snapshot.CarrierFloors.All(f=>!f.Closed),"not open by default");
        var deck=new Deck(hull.Position,hull.Rotation);
        var bench=Plan("898-gamedata.base",deck.ToWorld(new(110,16,0)));
        var top=Plan(ShipTown.Engine,deck.ToWorld(new(-160,-48,55)));
        var gun=Plan("2881-gamedata.base",deck.ToWorld(Deck.Guns[1].Position));
        var station=Plan("4078-D-TwoStorey.mod",deck.ToWorld(new(0,16,-315))) with
            {Rotation=deck.Rotation,BoundsSize=new(590,185,362)};
        var hits=DeckPlacementChecks.Run(w,cons,foreign,db,install,bench,top,gun,station);
        station=hits[3];
        (bench,top,gun)=(hits[0],hits[1],hits[2]);
        PlacementFailure PreviewAt(PlannedBuilding plan)
        {
            var floor=w.Snapshot.CarrierFloors.FirstOrDefault(f=>!f.Closed && f.Holds(plan.Position,8));
            var q=new PlacementQuery(cons.Data(plan.Record)!,plan.Position,plan.Rotation,0,0,[],[],
                w.Snapshot.Characters,w.Snapshot.Buildings,[foreign],"player",
                new PlacementServices {Ground=(_,_)=>3500,Footprint=_=>null,StaticAround=(_,_)=>[]})
                {Carrier=floor?.Carrier};
            return PlacementCheck.Evaluate(q);
        }
        Check(PreviewAt(enemyPlan)==PlacementFailure.TooCloseToTown,"ground preview ignored foreign town");
        foreach(var plan in new[]{bench,top,gun})
        {
            var verdict=PreviewAt(plan);
            Check(verdict==PlacementFailure.None,$"deck preview {plan.Record} {verdict}");
        }
        w.Commands.Enqueue(new PlaceBuildings([bench,gun,station,enemyPlan]){Tick=w.Tick});
        w.RunTick();
        Check(w.Buildings.All.Count(s=>s.Record==ShipTown.Hull)==1,"ground built in foreign town");
        var engine=cons.PlaceSites(w,[top],complete:true).Single()!;
        w.RunTick();
        var trainee=w.Buildings.All.Single(b=>b.Record==bench.Record);
        var turret=w.Buildings.All.Single(b=>b.Record==gun.Record);
        var shell=w.Buildings.All.Single(b=>b.Record==station.Record && b.Carried!=null);
        Check(new[]{trainee,turret,engine,shell}.All(b=>Hold.Ours(b.Carried?.Carrier) && b.Stowed),
            "blueprint, turret or direct native placement detached");
        Check(cons.PlaceSites(w,[enemyPlan],complete:true).Single()==null,"floor leaked to ground");
        CheckTown();
        var bridge=new Bridge(c=>w.Commands.Enqueue(c),()=>w.Tick);
        Order(ActionKind.Go,new(8500,4500));
        for(int i=0;i<90;i++) w.RunTick();
        bridge.Sync(w.Snapshot,[pilot],new(hull.Position,hull.Rotation));
        var held=hull.Position;
        bridge.Planner(true,held);
        for(int i=0;i<60;i++) w.RunTick();
        Check(hull.Position==held && w.Snapshot.Extra<ShipView>() is {Editing:true,Goal:not null},"planner drift");
        bridge.Planner(false,held);
        for(int i=0;i<300;i++) w.RunTick();
        var moved=new Deck(hull.Position,hull.Rotation);
        Check(Vector3.Distance(held,hull.Position)>50 && w.Snapshot.Extra<ShipView>()!.TownId==hull.Id &&
            Vector3.Distance(moved.ToLocal(trainee.Position),new(110,16,0))<.1f &&
            Vector3.Distance(moved.ToLocal(turret.Position),Deck.Guns[1].Position)<.1f &&
            Vector3.Distance(moved.ToLocal(shell.Position),deck.ToLocal(station.Position))<.1f &&
            Vector3.Distance(moved.ToLocal(engine.Position),new(-160,-48,55))<.1f,"town detached on departure");
        CheckTown();
        using var save=new MemoryStream();
        flight.Write(save);
        save.Position=0;
        var loaded=new Flight(Console.WriteLine);
        using var copy=new World(new WorldSettings {Threads=1},ground,[loaded]);
        copy.Player.Faction=1;
        foreach(var s in new[]{hull,trainee,engine,turret,shell})
            copy.Buildings.Add(new BuildSite {Id=s.Id,Record=s.Record,Owner=1,InNoTown=true,Position=s.Position,
                Rotation=s.Rotation,Complete=s.Complete,Materials=[]});
        loaded.Read(save);
        copy.RunTick();
        Check(copy.Snapshot.Extra<ShipView>() is {Sites:5} restored && restored.TownId==hull.Id &&
            copy.Buildings.All.All(b=>Hold.Ours(b.Carried?.Carrier) && b.InNoTown && b.Town==0) &&
            copy.Buildings.Find(trainee.Id)!.Complete==trainee.Complete,"ship town reload");
        Console.WriteLine("PASS ship town without manual lock, native preview, mixed ground and deck batch, direct placement, held plan and resumed voyage");
        Console.WriteLine("PASS foreign ground veto, existing player town intact, carrier overflight, deck/ground isolation");
    }
}
