// SPDX-License-Identifier: GPL-3.0-or-later
using System.Numerics;
using System.Reflection;
using Meitou.Data;
using Meitou.Data.Gameplay;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Construction;
using Meitou.Simulation.Items;
using Meitou.Simulation.Movement;
using Meitou.Simulation.Production;
using SkyFortressLab;

static class WaterChecks
{
    static void Check(bool ok,string message)
    {
        if (!ok) throw new InvalidDataException(message);
    }
    public static void Run(GameDatabase db)
    {
        var constants=GameConstants.FromDatabase(db);
        var items=new ItemFactory(db,constants);
        var ground=new OpenGroundWalkability((_,_)=>3500);
        var flight=new Flight(Console.WriteLine);
        var prod=new ProductionSystem(db,constants,BodyOptions.Default,items,null);
        var cons=new ConstructionSystem(db,constants,BodyOptions.Default,items,[],"player");
        using var w=new World(new WorldSettings{Threads=1},ground,[cons,prod,flight]);
        w.Player.Faction=1;
        w.Research.Set(db,["5359-gamedata.base"]);
        Check(w.Research.IsUnlocked(ShipTown.Tap) && w.Research.IsUnlocked(ShipTown.OilInlet),"terminal research");
        w.Research.CompleteAll(db);
        var faucet=cons.Data(ShipTown.Tap)!;
        Check(faucet.IsInteriorFurniture && faucet.IsExteriorFurniture && !faucet.HasInterior,"indoor/outdoor faucet");
        Check(ShipTown.Refuse(new(faucet,default,0,null,0,false))!=null &&
            ShipTown.Refuse(new(faucet,default,0,"house",1,false){Carrier=Deck.Id})==null,"tap placement");
        var hull=cons.PlaceSites(w,[new(ShipTown.Hull,new(1000,3500,1000),Quaternion.Identity,BoundsSize:new(100,30,100))],complete:true).Single()!;
        void Tick(int n=1){ for(int i=0;i<n;i++) w.RunTick(); }
        Tick(120);
        BuildSite Make(string record,Vector3 at,string? room=null)
        {
            var deck=new Deck(hull.Position,hull.Rotation);
            var plan=new PlannedBuilding(record,deck.ToWorld(at),deck.Rotation,room==null ? 0 : 1,room,new(11,16,10));
            var s=cons.PlaceSites(w,[plan],complete:true).Single()!;
            Tick();
            Check(s.Carried!=null,"site not mounted "+record);
            return s;
        }
        ShipView View()=>w.Snapshot.Extra<ShipView>()!;
        Machine M(BuildSite s)=>w.Machines.Find(s.Id)!;
        void Adjust(ActionKind action,float altitude=0)
        {
            w.Commands.Enqueue(new PilotCommand(action,CharacterId.None,new(altitude,0)){Tick=w.Tick});
            Tick(500);
        }
        Adjust(ActionKind.Alt,350);
        Adjust(ActionKind.Takeoff);
        Adjust(ActionKind.Alt,650);
        using(var stream=new MemoryStream())
        {
            flight.Write(stream);
            stream.Position=0;
            var copy=new Flight();
            copy.Read(stream);
            using var restored=new World(new WorldSettings{Threads=1},ground,[copy]);
            restored.Player.Faction=1;
            var restoredHull=cons.PlaceSites(restored,[new(ShipTown.Hull,hull.Position,hull.Rotation,BoundsSize:new(100,30,100))],complete:true).Single()!;
            restored.RunTick();
            Check(restored.Snapshot.Extra<ShipView>() is {Parked:false,Altitude:650},"airborne save");
            restored.Commands.Enqueue(new PilotCommand(ActionKind.Land,CharacterId.None){Tick=restored.Tick});
            for(int i=0;i<500;i++) restored.RunTick();
            Check(restored.Snapshot.Extra<ShipView>() is {Parked:true,Altitude:350},"lost berth after airborne save");
            using var parked=new MemoryStream();
            copy.Write(parked);
            parked.Position=0;
            // Version 12 ended immediately before the new flight preference.
            var priorBytes=parked.ToArray()[..^sizeof(float)];
            priorBytes[0]=12;
            using(var previous=new MemoryStream(priorBytes))
            {
                var legacy=new Flight();
                legacy.Read(previous);
                using var legacyWorld=new World(new WorldSettings{Threads=1},ground,[legacy]);
                legacyWorld.Player.Faction=1;
                cons.PlaceSites(legacyWorld,[new(ShipTown.Hull,restoredHull.Position,restoredHull.Rotation,BoundsSize:new(100,30,100))],complete:true);
                legacyWorld.RunTick();
                Check(previous.Position==previous.Length && legacyWorld.Snapshot.Extra<ShipView>() is
                    {Parked:true,Altitude:350,FlightHeight:1200},"v12 parked upgrade");
                Console.WriteLine("PASS v12 parked upgrade retains berth and defaults to 120m flight");
            }
            var again=new Flight();
            again.Read(parked);
            using var port=new World(new WorldSettings{Threads=1},ground,[again]);
            port.Player.Faction=1;
            cons.PlaceSites(port,[new(ShipTown.Hull,restoredHull.Position,restoredHull.Rotation,BoundsSize:new(100,30,100))],complete:true);
            port.RunTick();
            Check(port.Snapshot.Extra<ShipView>() is {Parked:true,Altitude:350,FlightHeight:650},"parked save lost flight preference");
            port.Commands.Enqueue(new PilotCommand(ActionKind.Takeoff,CharacterId.None){Tick=port.Tick});
            for(int i=0;i<500;i++) port.RunTick();
            Check(port.Snapshot.Extra<ShipView>() is {Parked:false,Altitude:650} airborne &&
                Math.Abs(airborne.Clearance+132.3f-650)<.1f,"parked reload launch");
            Console.WriteLine("PASS 35m berth and 65m cruise across both airborne and parked saves");
        }
        Adjust(ActionKind.Land);
        Adjust(ActionKind.Alt,155);
        var a=Make(ShipTown.Tap,new(0,16,0));
        var b=Make(ShipTown.Tap,new(20,16,0));
        Check(M(a).Data.IsConsumer && M(a).Data.Rate==0 && M(a).Output?.Recipe.Capacity==10,"bad outlet data");
        M(a).Rain=1;
        Tick(300);
        Check(View() is {Water:0,LiveTaps:2,Demand:10} && M(a).Output!.Count==0 && M(a).Output!.Progress==0,
            $"ungrounded supply {View().Water} load={View().Demand} live={View().LiveTaps}");
        Console.WriteLine("PASS tap free research, indoor and outdoor, 5 power per outlet and zero generation");
        Check(View().OpenWindows.All(row=>row==0),"unbuilt skylights");
        var window=Deck.Windows.First(n=>n.Position.X==0 && n.Position.Z==-400);
        var grille=Make(Deck.Grate,window.Position);
        Check(View().OpenWindows[2]==1<<6,"wrong plate removed");
        var adjacent=Make(Deck.Grate,window.Position+Vector3.UnitX*80);
        var lastGrate=Make(Deck.Grate,Deck.Windows[^1].Position);
        Check(Preview.SolidRuns(View().OpenWindows).Sum(r=>r.Count)==192 && View().OpenWindows[^1]==4096,"grille row wrap");
        w.Commands.Enqueue(new ConfirmDismantle(grille.Id){Tick=w.Tick});
        Tick(3);
        Check(View().OpenWindows[2]==128 && View().OpenWindows[^1]==4096,"adjacent grilles removed");
        w.Commands.Enqueue(new ConfirmDismantle(adjacent.Id){Tick=w.Tick});
        w.Commands.Enqueue(new ConfirmDismantle(lastGrate.Id){Tick=w.Tick});
        Tick(3);
        Check(View().OpenWindows.All(row=>row==0),"grille not resealed");
        void Terrace(int mask)
        {
            w.Commands.Enqueue(new TerraceOrder(mask){Tick=w.Tick});
            Tick(3);
        }
        Terrace(3);
        Check(View().Terraces==3 && w.CarrierSpaces.Floors.Count==5,"terrace floor missing");
        var outlet=Make(ShipTown.Tap,new(690,100,60));
        Terrace(1);
        Check(View().Terraces==3,"removed occupied terrace");
        using(var buffer=new MemoryStream())
        {
            flight.Write(buffer);
            buffer.Position=0;
            var copy=new Flight();
            copy.Read(buffer);
            using var restored=new World(new WorldSettings{Threads=1},ground,[copy]);
            restored.Player.Faction=1;
            cons.PlaceSites(restored,[new(ShipTown.Hull,hull.Position,hull.Rotation,BoundsSize:new(100,30,100))],complete:true);
            restored.RunTick();
            Check(restored.Snapshot.Extra<ShipView>()?.Terraces==3 && restored.CarrierSpaces.Floors.Count==5,"terrace save mismatch");
        }
        w.Commands.Enqueue(new ConfirmDismantle(outlet.Id){Tick=w.Tick});
        Tick(3);
        Terrace(0);
        var refunds=w.GroundItems.All.Where(g=>new Deck(hull.Position,hull.Rotation).ToLocal(g.Position).X>530).ToArray();
        Check(View().Terraces==3 && refunds.Length>0 && refunds.All(g=>Math.Abs(g.Position.Y-hull.Position.Y-100)<1),
            "terrace refunds lost");
        foreach(var g in refunds) w.GroundItems.Take(g.Id);
        Tick();
        Terrace(0);
        Console.WriteLine("PASS dismantled outlet leaves recoverable materials on the terrace until collected");
        Check(View().Terraces==0 && w.CarrierSpaces.Floors.Count==4,"clear terrace not removed");
        Console.WriteLine("PASS optional terraces mount a real tap, refuse removal while occupied and retract when cleared");
        Console.WriteLine("PASS optional grate opens only its own cover and reseals on dismantle");
        var tank=Make(ShipTown.Pump,new(-160,-48,-245));
        var source=M(tank).Output!;
        source.Count=40;
        Tick(12);
        Check(M(a).Output!.Count==10 && M(b).Output!.Count==10 && source.Count==20 && View().Water==40,"buffer conservation");
        const string crop="40550-small_changes_otto.mod", stove="1944-gamedata.base";
        var far=Make(crop,new(171,16,0));
        var near=Make(crop,new(10,16,80));
        var edge=Make("52162-rebirth.mod",new(-150,16,0));
        InputSlot Input(BuildSite s)=>M(s).Inputs.Single(i=>i.Item==ShipTown.WaterItem);
        Check(Input(far).Count==0 && Input(near).Count+Input(near).Level is >0 and <=1 &&
            Input(edge).Count==1 && View().WaterUsers==2 && View().Water==38,
            $"radius or overlap: near={Input(near).Count}+{Input(near).Level} far={Input(far).Count} edge={Input(edge).Count} users={View().WaterUsers} water={View().Water}");
        Check(flight.Piped(near.Id) && !flight.Piped(far.Id),"water haul scope");
        var fetcher=new CharacterCold{IsPlayer=true,Faction=1,Inventory=new Inventory(10,10)};
        var nearest=typeof(ProductionSystem).GetMethod("NearestSource",BindingFlags.Instance|BindingFlags.NonPublic)!;
        // Meitou 0.61 adds an optional "claimed" flag after overrideReach.
        var optional=nearest.GetParameters().Skip(5).Select(p=>p.DefaultValue).ToArray();
        object? Fetch(BuildSite site)=>nearest.Invoke(prod,[w,site,ShipTown.WaterItem,fetcher,null,..optional]);
        Check(Fetch(near)==null && Fetch(far)!=null,"native water fetch filtering");
        Console.WriteLine("PASS native source finder suppresses covered water trips only");
        Tick(5);
        Check(Input(near).Level>0 && M(near).Farm!.Status!=FarmStatus.NoWater,"native crop stayed dry");
        Console.WriteLine("PASS hydroponics consume water, still exactly 15m covered, outside dry, overlap debits once");
        var house=Make("4078-D-TwoStorey.mod",new(300,16,350));
        var kitchen=Make(stove,new(280,110,350),house.Id);
        var upstairs=Make(ShipTown.Tap,new(330,110,350),house.Id);
        var cooker=M(kitchen);
        void Recipe(string item)
        {
            var key=cooker.Data.Craft!.Options.Single(o=>o.Item==item).Key;
            if (cooker.Craft!.Queue.Count>0) w.Commands.Enqueue(new CancelCraft(kitchen.Id,0){Tick=w.Tick});
            w.Commands.Enqueue(new QueueCraft(kitchen.Id,key){Tick=w.Tick});
            Tick();
            Check(cooker.Craft.Queue.FirstOrDefault()?.Option.Item==item,"recipe queue "+item);
        }
        Recipe("43956-rebirth.mod");
        var water=Input(kitchen);
        Check(water.Level==1 && water.Count==0 && View().WaterUsers==3 && upstairs.Container==house.Id,
            $"kitchen {water.Level} {water.Count} {View().WaterUsers}");
        var cactus=cooker.Inputs.Single(i=>i.Item=="42304-changes_otto.mod");
        Check(cactus.Count==0 && cactus.Level==0,"free cactus");
        cactus.Count=4;
        var job=cooker.Craft!.Queue[0];
        var craft=typeof(ProductionSystem).GetMethod("CraftStep",BindingFlags.NonPublic|BindingFlags.Instance)!;
        craft.Invoke(prod,[w,cooker,50f,1f,job.Seconds*.2f,false]);
        Check(job.Progress>0 && water.Level is >0 and <1,"native stove did not consume water "+job.Progress);
        float rest=water.Level;
        Recipe("42334-changes_otto.mod");
        Check(!flight.Piped(kitchen.Id) && cooker.Inputs.All(i=>i.Strays.All(t=>t.Item!=ShipTown.WaterItem)),"water in dry recipe");
        Recipe("43956-rebirth.mod");
        Check(Math.Abs(Input(kitchen).Level-rest)<.0001f,"fraction lost");
        Console.WriteLine("PASS upstairs faucet, native cooking, dry recipe, no stray water and preserved fractional ingredient");
        M(a).PowerOn=M(b).PowerOn=M(upstairs).PowerOn=false;
        Input(edge).Count=0;
        Tick(2);
        Check(View().LiveTaps==0 && Input(edge).Count==0 && !flight.Piped(edge.Id),"closed tap leaked");
        M(a).PowerOn=M(b).PowerOn=true;
        w.Commands.Enqueue(new PilotCommand(ActionKind.Takeoff,CharacterId.None){Tick=w.Tick});
        Tick(3);
        Check(View().Supply==0 && Input(edge).Count==0 && View().LiveTaps==0,"unpowered water");
        w.Commands.Enqueue(new PilotCommand(ActionKind.Land,CharacterId.None){Tick=w.Tick});
        Tick(420);
        Check(View().LiveTaps==2 && Input(edge).Count==1,"restore power");
        Console.WriteLine("PASS valves off, no supply in blackout, native buffer retained, resupply after mooring");
        source.Count=M(a).Output!.Count=M(b).Output!.Count=Input(edge).Count=0;
        Tick();
        Check(Input(edge).Count==0 && !flight.Piped(edge.Id),"empty supply created water or blocked ordinary hauling");
        M(a).Output!.Count=1;
        Tick();
        Check(Input(edge).Count==1 && M(a).Output!.Count==0,"last litre");
        Console.WriteLine("PASS empty network and use of last stored unit");
        var maker=Make("50922-rebirth.mod",new(-300,16,0));
        var remote=Make("43914-rebirth.mod",new(-300,16,360));
        var green=Make("43918-rebirth.mod",new(-360,16,40));
        var inlet=Make(ShipTown.OilInlet,new(-320,16,20));
        var receiver=M(inlet);
        var queue=receiver.Output!;
        Check(queue.Count==0 && queue.Recipe.Item==ShipTown.FuelItem && receiver.Data.Rate==0 &&
            receiver.Demand==5 && View().Energy.Online==1,"inlet passive buffer");
        M(maker).Output!.Count=4;
        M(remote).Output!.Count=3;
        M(green).Output!.Count=2;
        receiver.PowerOn=false;
        Tick(90);
        Check(queue.Count==0 && View().Energy.Oil==0 && M(maker).Output!.Count==4,"unpowered inlet");
        receiver.PowerOn=true;
        w.Commands.Enqueue(new EnergyOrder(Circuit.Main){Tick=w.Tick});
        Tick(90);
        Check(View().Energy is {Feed:false,Online:1,Buffered:>0,Oil:>0} &&
            queue.Count+View().Energy.Oil+M(green).Output!.Count+M(maker).Output!.Count==6,"inlet accounting");
        int stored=View().Energy.Oil,queued=queue.Count;
        w.Commands.Enqueue(new PilotCommand(ActionKind.Takeoff,CharacterId.None){Tick=w.Tick});
        Tick(120);
        Check(View().Energy.Online==0 && View().Energy.Oil==stored && queue.Count==queued,"inlet blackout");
        w.Commands.Enqueue(new PilotCommand(ActionKind.Land,CharacterId.None){Tick=w.Tick});
        Tick(660);
        Check(View().Energy.Oil==6 && queue.Count==0 && M(remote).Output!.Count==3,"fuel moved twice or from outside");
        Console.WriteLine("PASS powered fuel inlet, two distilleries, 15m limit, independent feed valve, outage and exact inventory");
        var depot=(ShipTown)typeof(Flight).GetField("town",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(flight)!;
        depot.Deposit(depot.Room-1);
        M(maker).Output!.Count=4;
        queue.Count=3;
        Tick(120);
        Check(View().Energy.Oil==ShipTown.OilCapacity && M(maker).Output!.Count+queue.Count==6,
            "last depot slot lost fuel");
        int unchanged=queue.Count;
        Tick(90);
        Check(queue.Count==unchanged,"full depot still drained producers");
        Console.WriteLine("PASS full oil depot leaves fuel at the maker and in the inlet without loss");
        int last=w.GroundItems.All[^1].Id;
        M(upstairs).Output!.Count=3;
        w.Commands.Enqueue(new ConfirmDismantle(upstairs.Id){Tick=w.Tick});
        Tick(6);
        var salvage=w.GroundItems.All.Where(g=>g.Id>last).ToArray();
        Check(salvage.Any(g=>g.Item.Record!=ShipTown.WaterItem) &&
            salvage.Where(g=>g.Item.Record==ShipTown.WaterItem).Sum(g=>g.Item.Quantity)==3 &&
            salvage.All(g=>Math.Abs(g.Position.Y-hull.Position.Y-110)<1 && flight.Carries(g.Id)),
            "upstairs stock or refund missed floor "+string.Join(",",salvage.Select(g=>g.Item.Record+" x"+g.Item.Quantity+" at "+g.Position)));
        w.Commands.Enqueue(new ConfirmDismantle(house.Id){Tick=w.Tick});
        Tick(6);
        Check(salvage.All(g=>Math.Abs(w.GroundItems.Find(g.Id)!.Position.Y-hull.Position.Y-16)<1),
            "orphan cargo after house removal");
        Console.WriteLine("PASS upstairs outlet stock and materials remain on floor then settle on deck after demolition");
    }
}
