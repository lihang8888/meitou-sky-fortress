using System.Numerics;
using SkyFortressLab;
using Meitou.Data.Ui;
using Meitou.Game.Ui;
using Meitou.Modding;
using Meitou.Data;
using Meitou.Data.Gameplay;
using Meitou.Simulation.Bodies;
using Meitou.Simulation;
using Meitou.Simulation.Items;
using Meitou.Simulation.Movement;
using Meitou.Simulation.Production;
using Meitou.Simulation.Construction;

static class HoldChecks
{
    static void Check(bool ok,string error)
    {
        if (!ok) throw new InvalidDataException(error);
    }

    static void StackedRestore()
    {
        // autosave1: same X/Z, Meitou restored the player 34 units above
        // the gallery before the carrier was registered.
        var pos=new Vector3(45137.336f,1125.175f,-17968.865f);
        const float yaw=-.035929613f;
        var deck=new Deck(pos,Quaternion.CreateFromAxisAngle(Vector3.UnitY,yaw));
        var at=new Vector3(11.945496f,-18,-343.39102f);
        var actual=deck.ToWorld(at with {Y=16});
        Check(Flight.ProjectedOnDeck(deck,at,actual) && !Flight.ProjectedOnDeck(deck,at,actual+Vector3.UnitX*5)
            && !Flight.ProjectedOnDeck(deck,at,actual-Vector3.UnitY*228) &&
            !Flight.ProjectedOnDeck(deck,new(420,-18,195),actual),"projection safety");
        var flight=new Flight(Console.WriteLine);
        using var w=new World(new WorldSettings{Threads=1},new OpenGroundWalkability((_,_)=>897),[flight]);
        w.Player.Faction=1;
        var actor=w.Characters.Spawn(new CharacterHot{Position=actual,Health=100,WalkSpeed=30,MaxSpeed=60},
            new CharacterCold{IsPlayer=true,Faction=1},w.Tick);
        var id=w.LastingIds.GetOrGive(actor).Value;
        w.Buildings.Add(new BuildSite{Id="hull",Owner=1,Record=ShipTown.Hull,Complete=true,
            Position=pos,Rotation=deck.Rotation,Materials=[]});
        using var data=new MemoryStream();
        using(var b=new BinaryWriter(data,System.Text.Encoding.UTF8,true))
        {
            void V(Vector3 p) { b.Write(p.X); b.Write(p.Y); b.Write(p.Z); }
            b.Write(8); b.Write(true); b.Write(id); V(pos); b.Write(yaw); b.Write(228f); b.Write(true); b.Write("");
            b.Write(1); b.Write(id); V(actual); b.Write(at.X); b.Write(at.Z); b.Write(at.Y); b.Write(false);
            b.Write(1); b.Write("hull"); b.Write(ShipTown.Hull); V(Vector3.Zero); V(Vector3.Zero); b.Write(1f);
            b.Write(2f); b.Write(2f); b.Write(true); b.Write(false); b.Write(true); b.Write(false);
            b.Write(40f); b.Write(pos.Y); b.Write(0);
        }
        data.Position=0;
        flight.Read(data);
        w.RunTick();
        Check(w.Snapshot.Extra<ShipView>()!.Roster.Single().Local==at,"gallery rider skipped");
        w.Commands.Enqueue(new PilotCommand(ActionKind.Walk,actor,new(0,-280)){CabinY=-18,Tick=w.Tick});
        for(int i=0;i<120;i++) w.RunTick();
        w.Commands.Enqueue(new PilotCommand(ActionKind.Takeoff,actor){Tick=w.Tick});
        for(int i=0;i<200;i++) w.RunTick();
        var view=w.Snapshot.Extra<ShipView>()!;
        var expected=new Deck(view.Position,deck.Rotation).ToWorld(new(0,-18,-280));
        Check(!view.Parked && view.Crew==1 && w.Characters.Cold(actor.Slot)!.Aboard!=null &&
            Vector3.Distance(w.Characters.Previous[actor.Slot].Position,expected)<1,"lost gallery rider after lift");
        Console.WriteLine("PASS projected gallery rider restored on original level, walked and stayed aboard at takeoff");
    }

    static void SideRestore(int version)
    {
        var flight=new Flight(Console.WriteLine);
        using var w=new World(new WorldSettings{Threads=1},new OpenGroundWalkability((_,_)=>900),[flight]);
        w.Player.Faction=1;
        const float yaw=.74f;
        var deck=new Deck(new(45137,1128,-17968),Quaternion.CreateFromAxisAngle(Vector3.UnitY,yaw));
        var riders=new List<(CharacterId Actor,ulong Id,Vector3 At,Vector3? Target)>();
        var sites=new List<(string Id,string Record,Vector3 P)>{("hull",ShipTown.Hull,Vector3.Zero)};
        foreach(int sign in new[]{-1,1})
        {
            float x=sign*(version==11 ? 520 : Hold.SideX);
            sites.Add(("side"+sign,Hold.Ladder,new(sign*(version==11 ? 480 : Hold.SideX),16,65)));
            void Add(Vector3 saved,Vector3 actual,bool aboard=true,Vector3? recovered=null)
            {
                var actor=w.Characters.Spawn(new CharacterHot{Position=deck.ToWorld(actual),Health=100,WalkSpeed=30,MaxSpeed=60},
                    new CharacterCold{IsPlayer=true,Faction=1},w.Tick);
                var target=version==11 && saved.Y<16 ? saved with {X=sign*Hold.SideX} : saved;
                riders.Add((actor,w.LastingIds.GetOrGive(actor).Value,saved,aboard ? recovered ?? target : null));
            }
            var mid=new Vector3(x,-16,0);
            Add(mid,Deck.Point(x,0));
            Add(new(x,-48,-65),new(x,-228,-65));
            Add(new(x,16,65),new(x,16,65));
            Add(new(x,0,25),new(x,0,25));
            Add(mid,new(x+8,16,0),false);
            Add(mid,new(x,86,0),false);
            if (version==12 && sign<0)
            {
                sites.Add(("stern",Deck.Stair,new(-249.9999f,16,-584.00183f)));
                var stuck=new Vector3(-255.47675f,-24.430624f,-653.369f);
                var tread=Deck.Point(stuck.X,stuck.Z,[-250]);
                Add(stuck,stuck,recovered:tread);
                Add(stuck,tread,recovered:tread);
                Add(stuck,tread+Vector3.UnitX*5,false);
            }
        }
        using var stream=new MemoryStream();
        using(var b=new BinaryWriter(stream,System.Text.Encoding.UTF8,true))
        {
            void V(Vector3 v) { b.Write(v.X); b.Write(v.Y); b.Write(v.Z); }
            b.Write(version); b.Write(true); b.Write(riders[0].Id); V(deck.Position); b.Write(yaw);
            b.Write(228f); b.Write(true); b.Write(""); b.Write(riders.Count);
            foreach(var r in riders)
            {
                b.Write(r.Id); V(deck.Position); b.Write(r.At.X); b.Write(r.At.Z); b.Write(r.At.Y); b.Write(false);
            }
            b.Write(sites.Count);
            foreach(var s in sites)
            {
                w.Buildings.Add(new BuildSite{Id=s.Id,Owner=1,Record=s.Record,Complete=true,
                    Position=deck.ToWorld(s.P),Rotation=deck.Rotation,Materials=[]});
                b.Write(s.Id); b.Write(s.Record); V(s.P); V(Vector3.Zero); b.Write(1f); b.Write(9f); b.Write(14f);
            }
            b.Write(true); b.Write(false); b.Write(true); b.Write(false); b.Write(40f); b.Write(deck.Position.Y);
            b.Write(0); b.Write(3); // no transit, both terraces installed
            b.Write(0); b.Write(0); b.Write(0); b.Write(true); b.Write(true); b.Write(0);
            b.Write(228f); b.Write(0);
        }
        stream.Position=0;
        flight.Read(stream);
        w.RunTick();
        void Verify(bool lifted)
        {
            var view=w.Snapshot.Extra<ShipView>()!;
            var pose=new Deck(view.Position,deck.Rotation);
            Check(view.Crew==riders.Count(r=>r.Target.HasValue) && view.Parked!=lifted,"side restore count "+view.Crew);
            foreach(int sign in new[]{-1,1})
                Check(w.Buildings.Find("side"+sign)?.Carried?.Local==Hold.Socket(sign),"socket not refitted");
            foreach(var r in riders)
            {
                Check((w.Characters.Cold(r.Actor.Slot)!.Aboard!=null)==r.Target.HasValue,"side projection guard");
                if (r.Target is not { } target) continue;
                var local=pose.ToLocal(w.Characters.Previous[r.Actor.Slot].Position);
                Check(Vector3.Distance(local,target)<.1f,"side rider "+local+" expected "+target);
            }
        }
        Verify(false);
        w.Commands.Enqueue(new PilotCommand(ActionKind.Takeoff,riders[0].Actor){Tick=w.Tick});
        for(int i=0;i<200;i++) w.RunTick();
        Verify(true);
        if (version==12) Console.WriteLine("PASS logged sunken stern rider, settled tread, sideways mismatch and takeoff");
        Console.WriteLine($"PASS v{version} both maintenance stairs, top, tread, foot, vertical projection, mismatch and lift");
    }

    static void Migrate(GameDatabase db)
    {
        var constants=GameConstants.FromDatabase(db);
        var items=new ItemFactory(db,constants);
        var ground=new OpenGroundWalkability((_,_)=>3500);
        var flight=new Flight(Console.WriteLine);
        var prod=new ProductionSystem(db,constants,BodyOptions.Default,items,null);
        using var w=new World(new WorldSettings {Threads=1},ground,[prod,flight]);
        w.Player.Faction=1;
        var deck=new Deck(new(1000,3690,1000),Quaternion.Identity);
        var pos=new Vector3(240,-16,581);
        var actor=w.Characters.Spawn(new CharacterHot{Position=deck.ToWorld(pos),Health=100,WalkSpeed=30},
            new CharacterCold{IsPlayer=true,Faction=1},w.Tick);
        var saved=w.LastingIds.GetOrGive(actor).Value;
        using var stream=new MemoryStream();
        using(var b=new BinaryWriter(stream,System.Text.Encoding.UTF8,true))
        {
            void Write(Vector3 p) { b.Write(p.X); b.Write(p.Y); b.Write(p.Z); }
            b.Write(6); b.Write(true); b.Write(saved); Write(deck.Position); b.Write(0f); b.Write(190f);
            b.Write(false); b.Write(""); b.Write(1); b.Write(saved); Write(new(1000,3500,1000));
            b.Write(pos.X); b.Write(pos.Z); b.Write(pos.Y); b.Write(false);
            b.Write(4);
            for(int i=0;i<4;i++)
            {
                string key="old"+i;
                var at=new Vector3(i*100-180,16,70);
                var s=new BuildSite { Id=key,Record=ShipTown.Engine,Owner=1,Complete=true,Materials=[],
                    Position=deck.ToWorld(at)+(i==3 ? Vector3.UnitX*600 : Vector3.Zero),Rotation=Quaternion.Identity };
                w.Buildings.Add(s);
                prod.Ensure(w,s)!.Inputs[0].Count=i+1;
                b.Write(key); b.Write(s.Record); Write(at); Write(Vector3.Zero); b.Write(1f); b.Write(40f); b.Write(40f);
            }
            b.Write(false); b.Write(false); b.Write(true); b.Write(false); b.Write(40f); b.Write(3690f); b.Write(0);
        }
        stream.Position=0;
        flight.Read(stream);
        w.RunTick();
        var engines=w.Buildings.All.Where(s=>s.Carried?.Carrier==Hold.Id).ToArray();
        Check(engines.Length==3 && engines[0].Position!=engines[1].Position &&
            w.Buildings.Find("old2")?.Carried?.Carrier==Hold.Id && w.Buildings.Find("old3")?.Carried==null &&
            w.Machines.Find("old1")!.Inputs[0].Count==2,"legacy machinery refit");
        Check(w.Snapshot.Extra<ShipView>()!.Roster.Single().Local==new Vector3(240,16,550),"old bow validation");
        Console.WriteLine("PASS v6 bow rider, three occupied engine slots, fuel retained and mismatched site excluded");
    }

    internal static void Crew(GameDatabase db)
    {
        StackedRestore();
        SideRestore(11);
        SideRestore(12);
        Migrate(db);
        var constants=GameConstants.FromDatabase(db);
        var items=new ItemFactory(db,constants);
        var ground=new OpenGroundWalkability((_,_)=>3500);
        var flight=new Flight(Console.WriteLine);
        using var path=new PathService(ground,true);
        using var movement=new MovementSystem(path);
        var prod=new ProductionSystem(db,constants,BodyOptions.Default,items,null);
        var cons=new ConstructionSystem(db,constants,BodyOptions.Default,items,[],"player");
        using var w=new World(new WorldSettings {Threads=1},ground,[movement,cons,prod,flight]);
        w.Player.Faction=1;
        w.Research.Set(db,["5359-gamedata.base"]);
        var home=new Vector3(1000,3500,1000);
        var c=new CharacterCold {IsPlayer=true,Faction=1,Name="Mechanic",Inventory=new Inventory(20,20)};
        var id=w.Characters.Spawn(new CharacterHot {Position=home+Vector3.UnitY*206,WalkSpeed=30,MaxSpeed=60,Health=100},c,w.Tick);
        FlightChecks.Legacy(w,flight,id,home);
        var deck=new Deck(home+Vector3.UnitY*190,Quaternion.Identity);
        foreach(var record in new[]{ShipTown.Engine,ShipTown.Battery,ShipTown.Pump,Hold.Door,Hold.Ladder})
        {
            Check(w.Research.IsUnlocked(record),"locked "+record);
            var node=(record==Hold.Ladder ? Hold.Ladders : Hold.Seats).First(n=>n.NodeType==Hold.Node(record));
            w.Commands.Enqueue(new PlaceBuildings([new(record,deck.ToWorld(node.Position),deck.Rotation,
                BoundsSize:new(80,40,80))]){Tick=w.Tick});
        }
        w.RunTick();
        var all=w.Buildings.All.ToDictionary(x=>x.Record);
        Check(all.Count==5 && all[ShipTown.Engine].Carried?.Carrier==Hold.Id,"lower plans");
        var engine=all[ShipTown.Engine];
        var pump=all[ShipTown.Pump];
        foreach(var site in all.Values)
        {
            foreach(var m in site.Materials) m.Delivered=m.Required;
            site.Progress=site.Target-.001f;
        }
        w.Buildings.Touch();
        Vector3 Here()=>w.Snapshot.Extra<ShipView>()!.Roster.Single().Local;
        void Work(BuildSite site)
        {
            w.Commands.Enqueue(new BuildOrder([id],site.Id){Tick=w.Tick});
            for(int i=0;i<3600 && !site.Complete;i++) w.RunTick();
            Check(site.Complete && Math.Abs(Here().Y-site.Carried!.Local.Y)<1,"failed build "+site.Record+" "+Here());
            w.RunTick();
        }
        Work(engine);
        Work(pump);
        Work(all[ShipTown.Battery]);
        Work(all[Hold.Door]);
        Work(all[Hold.Ladder]);
        Check(w.Snapshot.Extra<ShipView>()!.Links==(Access.PortDoor|Access.PortLadder),"built links missing");
        Console.WriteLine("PASS native builder enters empty hold, installs three machines, hatch and side ladder");
        void Walk(Vector3 target)
        {
            w.Commands.Enqueue(new PilotCommand(ActionKind.Walk,id,new(target.X,target.Z)){Tick=w.Tick,CabinY=Hold.Below(target) ? target.Y : null});
            for(int i=0;i<3200 && Vector3.DistanceSquared(Here(),target)>1;i++) w.RunTick();
            Check(Vector3.DistanceSquared(Here(),target)<=1,"walk failed "+Here()+" to "+target);
        }
        {
            var host=new UiHost();
            var bridge=new Bridge(cmd=>w.Commands.Enqueue(cmd),()=>w.Tick);
            using var registration=host.Register(bridge);
            void Observe(bool suspend=false, bool follow=true)
            {
                bridge.Sync(w.Snapshot,follow ? [] : [id],deck);
                bridge.ObserveSection(follow ? id : null,suspend);
            }
            void Peek()
            {
                var controls=host.Arrange(UiMode.Meitou,1280,720,new UiBindings(),
                    new Dictionary<string,UiRect>{{UiSlots.Overlay,new(0,0,1280,720)}});
                Check(host.Dispatch(controls.Single(c=>c.Argument=="section")),"section click");
                Observe();
            }
            Walk(new(-230,-48,620));
            Observe();
            Check(bridge.Cutaway,"no section at bow landing");
            Peek();
            Check(!bridge.Cutaway,"manual return at entrance");
            Peek();
            Check(bridge.Cutaway,"manual peek overruled");
            Peek();
            Check(!bridge.Cutaway,"manual return overruled");
            var floor=w.Snapshot.CarrierFloors.First(f=>f.Carrier==Deck.Id);
            var ship=new Deck(floor.Position,floor.Rotation);
            Vector3 goal=new(-230,-48,582);
            var dir=Vector3.Transform(Vector3.Normalize(new Vector3(0,-.7f,-1)),ship.Rotation);
            List<SimCommand> orders=[];
            var request=new UiPickContext(default,ship.ToWorld(goal)-dir*380,dir,UiPickPurpose.Target,
                [id],false,w.Snapshot,_=>false,w.Tick,orders.Add);
            Check(Preview.Press(request) && orders.Single() is PilotCommand { CabinY:not null } p &&
                Vector3.DistanceSquared(p.Destination,goal)<.01f,"bow press in deck view");
            w.Commands.Enqueue(orders[0]);
            for(int i=0;i<400 && Vector3.DistanceSquared(Here(),goal)>1;i++) w.RunTick();
            Check(Vector3.DistanceSquared(Here(),goal)<=1,"walk through bow "+Here());
            Observe(true);
            Check(!bridge.Cutaway,"interrupted build or modal");
            Observe();
            Check(bridge.Cutaway && bridge.Camera.Level==-48,"no auto section with native follow");
            bridge.LocateShip(ship,ship.ToWorld(goal)+Vector3.UnitY*300,ship.ToWorld(goal),id,false);
            Check(bridge.StepShipFloor(1,0,0),"floor up from automatic hold");
            Observe();
            Check(!bridge.Cutaway && bridge.Camera.Level==16,"automatic section cancelled peek");
            Peek();
            Check(bridge.Cutaway && bridge.StepShipFloor(1,0,0) && !bridge.Cutaway &&
                bridge.StepShipFloor(-1,0,0) && bridge.Cutaway,"floor buttons and helm out of sync");
            Console.WriteLine("PASS followed crew, helm toggle and native floor steps share one manual peek");
            void Trip(Vector3 target,bool expectLower,int changes)
            {
                List<SimCommand> list=[];
                var ray=Vector3.Normalize(new Vector3(.16f,-1,.13f));
                var click=new UiPickContext(default,ship.ToWorld(target)-ray*350,ray,UiPickPurpose.Target,
                    [id],false,w.Snapshot,_=>false,w.Tick,list.Add);
                Check(Preview.Press(click,0,null,null,bridge.Cutaway) && list.Single() is PilotCommand order &&
                    Vector3.DistanceSquared(order.Destination,target)<.01f,"wrong landing pick "+target);
                w.Commands.Enqueue(list.Single());
                int switched=0;
                for(int i=0;i<3000;i++)
                {
                    var before=bridge.Cutaway;
                    w.RunTick();
                    Observe();
                    if (bridge.Cutaway!=before) switched++;
                    if (Vector3.DistanceSquared(Here(),target)<.01f) break;
                }
                Check(Vector3.DistanceSquared(Here(),target)<.01f && bridge.Cutaway==expectLower &&
                    switched==changes,"landing "+target+" ended "+Here()+" cut="+bridge.Cutaway+" changes="+switched);
            }
            var bow=new Vector3(-230,-48,620);
            Trip(bow,false,1);
            Check(bridge.Camera.Level==16,"no auto return");
            Trip(new(-80,16,560),false,0);
            Trip(new(-230,-48,668),false,0);
            Trip(bow,true,1);
            Trip(goal,true,0);
            Trip(new(-390,-48,-641),false,1);
            Trip(new(-390,-48,-671),false,0);
            Trip(new(-390,-48,-733),false,0);
            Trip(new(-390,-48,-761),false,0);
            Trip(new(-390,-48,-675),true,1);
            Trip(new(-390,-48,-560),true,0);
            Trip(new(-Hold.SideX,-48,-65),false,1);
            Trip(new(-Hold.SideX,16,65),false,0);
            Trip(new(-Hold.SideX,-48,-65),true,1);
            Trip(new(-420,-48,-65),true,0);
            Console.WriteLine("PASS automatic entry and exit at bow, stern and side landings, no flicker or switch en route to guns");
            Observe(follow:false);
            Check(bridge.Cutaway,"single selection fallback");
            Console.WriteLine("PASS right click through bow, walk inside, follow across threshold after peek, exit and single selection");
        }
        var mtr=w.Machines.Find(engine.Id)!;
        var water=w.Machines.Find(pump.Id)!.Output!;
        mtr.PowerOn=false;
        var fuel=items.Create("1514-gamedata.base")!;
        Check(c.Inventory.Add(fuel),"fuel inventory");
        void Fill()
        {
            var token=InventoryItemToken.Of(InventoryItemView.Of(c.Inventory.Items.IndexOf(fuel),fuel));
            w.Commands.Enqueue(new PutInMachine(id,token,engine.Id,0){Tick=w.Tick});
            w.RunTick();
        }
        void Water()
        {
            w.Commands.Enqueue(new TakeFromMachine(id,pump.Id,-2,Count:1){Tick=w.Tick});
            w.RunTick();
        }
        Walk(new(-160,16,55));
        Fill();
        Check(mtr.Inputs[0].Count==0,"fuel through ceiling");
        Walk(new(-160,16,-245));
        water.Count=2;
        Water();
        Check(water.Count==2,"water through ceiling");
        w.Commands.Enqueue(new PilotCommand(ActionKind.Takeoff,id){Tick=w.Tick});
        w.RunTick();
        w.Commands.Enqueue(new PilotCommand(ActionKind.Go,id,new(18000,5000)){Tick=w.Tick});
        Walk(new(-68,Hold.GalleryY,-55));
        Fill();
        Check(mtr.Inputs[0].Count==0,"fuel through wrong gallery console");
        Walk(new(-160,-48,5));
        Fill();
        Check(mtr.Inputs[0].Count==1,"fill at skid");
        var slot=mtr.Inputs[0];
        Check(slot.Recipe.Capacity==20 && slot.Recipe.Item==ShipTown.FuelItem && slot.Rate==1,"turbine recipe");
        slot.Count=19;
        fuel=items.Create(ShipTown.FuelItem)!;
        Check(c.Inventory.Add(fuel),"second stack");
        fuel.Quantity=3;
        Fill();
        Check(slot.Count==20 && slot.FillRoom==0 && fuel.Quantity==2,$"bulk fuel transfer overflow count={slot.Count} room={slot.FillRoom} held={fuel.Quantity} bag={c.Inventory.Items.Count}");
        Fill();
        Check(slot.Count==20 && fuel.Quantity==2,"full motor accepted fuel");
        c.Inventory.Remove(fuel);
        slot.Count=1;
        Console.WriteLine("PASS native stack transfer 19+3 accepts one, rejects refills and closes auto-haul room");
        Walk(new(-160,-48,-295));
        Water();
        Check(water.Count==1 && w.Snapshot.Extra<ShipView>()!.Underway,"moving water pickup");
        Console.WriteLine("PASS native engine input and water output in flight, both rejected upstairs");
        using var saved=new MemoryStream();
        flight.Write(saved);
        saved.Position=0;
        var load=new Flight(Console.WriteLine);
        using var copy=new World(new WorldSettings{Threads=1},ground,[load]);
        copy.Player.Faction=1;
        var actor=copy.Characters.Spawn(w.Characters.Previous[id.Slot],new CharacterCold{IsPlayer=true,Faction=1},copy.Tick);
        copy.LastingIds.GetOrGive(actor);
        foreach(var site in all.Values) copy.Buildings.Add(new BuildSite{Id=site.Id,Owner=1,Record=site.Record,Complete=true,
            Position=site.Position,Rotation=site.Rotation,Materials=[]});
        load.Read(saved);
        copy.RunTick();
        Check(copy.Snapshot.Extra<ShipView>() is {Sites:5,Crew:1} view && view.Roster.Single().Local==Here() &&
            view.Links==(Access.PortDoor|Access.PortLadder),"hold reload");
        Console.WriteLine("PASS moving hold save, restored rider, machinery seats and optional links");
        var hatch=all[Hold.Door];
        Walk(new(-390,-48,-760));
        w.Commands.Enqueue(new ConfirmDismantle(hatch.Id){Tick=w.Tick});
        w.RunTick();
        Check(w.Buildings.Find(hatch.Id)?.Complete==true,"last exit removed");
        var start=new Vector3(-350,16,60);
        Walk(start);
        w.Commands.Enqueue(new ConfirmDismantle(hatch.Id){Tick=w.Tick});
        w.RunTick();
        Check(w.Buildings.Find(hatch.Id)==null && w.Snapshot.Extra<ShipView>()!.Links==Access.PortLadder,"hatch removal");
        Console.WriteLine("PASS refused last occupied tail exit removal, allowed after crew return");
        var pose=w.Snapshot.CarrierFloors[0];
        var store=cons.PlaceSites(w,[new("2940-gamedata.base",new Deck(pose.Position,pose.Rotation).ToWorld(new(-400,16,60)),
            pose.Rotation,BoundsSize:new(40,20,40))],complete:true).Single()!;
        w.RunTick();
        var inventory=w.Machines.Find(store.Id)!.Storage!;
        Check(inventory.Add(items.Create("1514-gamedata.base")!),"storage setup");
        void RunTrip(bool fetchWater)
        {
            w.Commands.Enqueue(new ServiceOrder(id,fetchWater){Tick=w.Tick});
            bool below=false;
            for(int t=0;t<3200;t++)
            {
                w.RunTick();
                var socket=(fetchWater ? pump : engine).Carried!.Local;
                if (Hold.OnGallery(socket,Here())) below=true;
                if (below && Vector3.DistanceSquared(Here(),start)<1) return;
            }
            Check(false,"service trip "+fetchWater+" "+Here());
        }
        RunTrip(false);
        Check(mtr.Inputs[0].Count==2 && inventory.Items.Count==0,"store to engine");
        RunTrip(true);
        Check(water.Count==0,"pump return trip");
        Console.WriteLine("PASS separate gallery consoles reject the wrong engine, deliver actual fuel and collect water upstairs");
        pose=w.Snapshot.CarrierFloors[0];
        var tap=cons.PlaceSites(w,[new(ShipTown.Tap,new Deck(pose.Position,pose.Rotation).ToWorld(new(-260,16,60)),
            pose.Rotation,BoundsSize:new(11,16,10))],complete:true).Single()!;
        w.RunTick();
        var reserve=w.Machines.Find(tap.Id)!.Output!;
        reserve.Count=2;
        water.Count=4;
        int carried=c.Inventory.All().Where(i=>i.Record==ShipTown.WaterItem).Sum(i=>i.Quantity);
        w.Commands.Enqueue(new ServiceOrder(id,true){Tick=w.Tick});
        for(int t=0;t<480;t++)
        {
            w.RunTick();
            Check(Here().Y>=15,"went below for water with tap");
            if (reserve.Count<2 && Vector3.DistanceSquared(Here(),start)<1) break;
        }
        Check(reserve.Count==1 && water.Count==4 && Vector3.DistanceSquared(Here(),start)<1 &&
            c.Inventory.All().Where(i=>i.Record==ShipTown.WaterItem).Sum(i=>i.Quantity)==carried+1,"faucet service "+Here());
        Console.WriteLine("PASS underway crew uses deck tap, keeps hold reserve and returns with real water");

        var generators=new List<Machine>{mtr};
        var testTank=new ShipTown(null);
        Check(testTank.Deposit(1999)==1999 && testTank.Deposit(4)==1 && testTank.Deposit(1)==0 &&
            testTank.Room==0,"depot overflow");
        Check(mtr.Inputs[0].Recipe.Capacity==ShipTown.Buffer,"motor buffer "+mtr.Inputs[0].Recipe.Capacity);
        Console.WriteLine("PASS oil tank caps deposits at 2000 and local buffer fits native slots");
        pose=w.Snapshot.CarrierFloors[0];
        var flightDeck=new Deck(pose.Position,pose.Rotation);
        foreach(var p in Hold.Seats.Where(n=>n.NodeType==Hold.Node(ShipTown.Engine)).Select(n=>n.Position))
        {
            if (Vector3.Distance(p,engine.Carried!.Local)<1) continue;
            var gen=cons.PlaceSites(w,[new(ShipTown.Engine,flightDeck.ToWorld(p),pose.Rotation,BoundsSize:new(80,40,80))],complete:true).Single()!;
            generators.Add(prod.Ensure(w,gen)!);
        }
        foreach(var gen in generators) { gen.PowerOn=true; gen.Inputs[0].Count=5; }
        for(int i=0;i<45;i++) w.RunTick();
        ShipView Now()=>w.Snapshot.Extra<ShipView>()!;
        Check(generators.Count==4 && Now().Running.Length==4 && Now().Supply==20000,"four engine supply "+Now().Supply);
        foreach(var motor in generators)
        {
            motor.PowerOn=false;
            w.RunTick();
            Check(Now().Supply==15000 && !Now().Running.Contains(motor.Site),"shutdown affected wrong unit");
            motor.PowerOn=true;
        }
        Console.WriteLine("PASS four independent engine inventories, 20000 peak and 15000 with any one unit offline");
        var controls=new UiHost();
        var panel=new Bridge(cmd=>w.Commands.Enqueue(cmd),()=>w.Tick);
        using var reg=controls.Register(panel);
        panel.Sync(w.Snapshot,[id],flightDeck);
        panel.ObservePlant(mtr.Site);
        IReadOnlyList<UiControl> EnergyPanel()=>controls.Arrange(UiMode.Meitou,1280,720,new UiBindings(),
            new Dictionary<string,UiRect>{{UiSlots.Overlay,new(0,0,1280,720)}});
        void ClickPower(string cmd)
        {
            Check(controls.Dispatch(EnergyPanel().Single(a=>a.Argument==cmd)),"energy control "+cmd);
            w.RunTick();
            panel.Sync(w.Snapshot,[id],flightDeck);
        }
        Check(EnergyPanel().Count(a=>a.Argument?.StartsWith("motor:")==true)==4 &&
            EnergyPanel().Any(a=>a.Caption=="> 左外轮机"),"wrong engine focus");
        ClickPower("deck");
        panel.ObservePlant(mtr.Site);
        Check(EnergyPanel().All(a=>a.Argument!="feed"),"reopened dismissed panel");
        ClickPower("energy");
        ClickPower("feed");
        ClickPower("valve:"+mtr.Site);
        ClickPower("motor:"+generators[1].Site);
        ClickPower("aux");
        Check(!Now().Energy.Auxiliary && !Now().Energy.Feed && !generators[1].PowerOn &&
            Now().Energy.Motors[0] is {Valve:false},"wrong source state");
        Console.WriteLine("PASS engine selection highlights correct motor, dismiss, separate fuel and power switches");

        int[] oldFuel=[500,398,20,20];
        for(int i=0;i<4;i++)
        {
            var gen=generators[i];
            gen.PowerOn=false;
            gen.Inputs[0].Count=oldFuel[i];
            gen.Inputs[0].Level=.5f;
        }
        w.RunTick();
        Check(generators.All(m=>m.Inputs[0] is {Count:20,Level:.5f,FillRoom:0,Recipe.Capacity:20}) &&
            Now().Energy.Motors.All(m=>m is {Fuel:20,Burning:true}) && Now().Energy.Oil==0,"legacy turbine fuel limit");
        for(int i=0;i<4;i++) generators[i].PowerOn=i!=1;
        Console.WriteLine("PASS old 500/398/20/20 fuel trimmed to 20 each with feed closed, burning levels and depot intact");
        var cell=w.Machines.Find(all[ShipTown.Battery].Id)!;
        foreach(var gen in generators) { gen.Inputs[0].Count=0; gen.Inputs[0].Level=0; }
        cell.Charge=cell.Store*.25f;
        ClickPower("bank");
        Check(Now().Energy.Mode==BankMode.Reserve && Now().Shortfall>0 && cell.Charge==cell.Store*.25f,"reserve leaked");
        ClickPower("bank");
        cell.Charge=cell.Store*.5f;
        w.RunTick();
        Check(Now().Shortfall>0 && cell.Charge==cell.Store*.5f,"charge-only leaked");
        ClickPower("bank");
        Check(Now().Energy.Mode==BankMode.Off && cell.Charge==cell.Store*.5f,"isolation");
        ClickPower("bank");
        Check(Now().Shortfall==0 && cell.Charge<cell.Store*.5f,"bank release");
        Console.WriteLine("PASS bank protects last quarter, charge-only, isolated and release to load");

        var bundle=items.Create("1514-gamedata.base")!;
        bundle.Quantity=7;
        Check(c.Inventory.Add(bundle),"fuel stack");
        ClickPower("deposit");
        for(int t=0;t<3200 && Now().Energy.Oil==0;t++) w.RunTick();
        Check(Now().Energy.Oil==7 && Hold.OnGallery(new(-160,-48,-245),Here()) &&
            !c.Inventory.All().Any(i=>i.Record=="1514-gamedata.base") && generators.All(m=>m.Inputs[0].Count==0),
            "depot conservation or gallery "+Here()+" oil "+Now().Energy.Oil);
        for(int t=0;t<3200 && Vector3.DistanceSquared(Here(),start)>1;t++) w.RunTick();
        Check(inventory.Add(items.Create("1514-gamedata.base")!),"depot warehouse");
        ClickPower("deposit");
        for(int t=0;t<3200 && Now().Energy.Oil==7;t++) w.RunTick();
        Check(Now().Energy.Oil==8 && inventory.Items.Count==0,"warehouse deposit");
        Console.WriteLine("PASS underway carrier fuel delivery from crew and deck warehouse, closed main holds real stock");
        // The synthetic v8 payload has no cargo. Remove the hatch salvage first.
        foreach(var g in w.GroundItems.All.ToArray()) w.GroundItems.Take(g.Id);
        w.RunTick();
        using var buffer=new MemoryStream();
        flight.Write(buffer);
        var v8=buffer.ToArray()[..^(30+sizeof(float))]; // v13 adds the preferred flight height.
        v8[0]=8;
        var old=new Flight(Console.WriteLine);
        using var previous=new MemoryStream(v8);
        old.Read(previous);
        Check(previous.Position==v8.Length,"legacy save alignment");
        using var legacy=new World(new WorldSettings{Threads=1},ground,[old]);
        legacy.Player.Faction=1;
        var prior=legacy.Characters.Spawn(w.Characters.Previous[id.Slot],new CharacterCold{IsPlayer=true,Faction=1},legacy.Tick);
        legacy.LastingIds.GetOrGive(prior);
        legacy.RunTick();
        Check(legacy.Snapshot.Extra<ShipView>()?.Energy is {Oil:0,Feed:true,Auxiliary:true,Mode:BankMode.Auto},"legacy grid");
        Console.WriteLine("PASS v8 flight upgrades with empty oil tank and original automatic grid defaults");
        buffer.Position=0;
        var restored=new Flight(Console.WriteLine);
        restored.Read(buffer);
        using var replay=new World(new WorldSettings{Threads=1},ground,[restored]);
        replay.Player.Faction=1;
        var mechanic=replay.Characters.Spawn(w.Characters.Previous[id.Slot],new CharacterCold{IsPlayer=true,Faction=1},replay.Tick);
        replay.LastingIds.GetOrGive(mechanic);
        foreach(var site in w.Buildings.All)
            replay.Buildings.Add(new BuildSite{Id=site.Id,Owner=1,Record=site.Record,Complete=true,
                Position=site.Position,Rotation=site.Rotation,Materials=[]});
        replay.RunTick();
        Check(replay.Snapshot.Extra<ShipView>()?.Energy is {Oil:8,Feed:false,Auxiliary:false},"depot reload");
        using var roundtrip=new MemoryStream();
        restored.Write(roundtrip);
        Check(buffer.ToArray().TakeLast(26).SequenceEqual(roundtrip.ToArray().TakeLast(26)),"energy trailer lost");
        ClickPower("feed");
        Check(Now().Energy.Oil==0 && mtr.Inputs[0].Count==0 && generators[1].Inputs[0].Count==0 &&
            generators.Skip(2).All(m=>m.Inputs[0].Count+(m.Inputs[0].Level>0 ? 1 : 0)==4),"fuel split");
        ClickPower("feed");
        for(int t=0;t<45;t++) w.RunTick();
        Check(Now().Supply==10000,"closed main killed running engines");
        var stored=items.Create("1514-gamedata.base")!;
        Check(inventory.Add(stored),"storage salvage setup");
        w.Commands.Enqueue(new ConfirmDismantle(store.Id){Tick=w.Tick});
        for(int t=0;t<90;t++) w.RunTick();
        var salvagePose=w.Snapshot.CarrierFloors[0];
        var spill=w.GroundItems.All.Single(g=>g.Item.Record==stored.Record);
        Check(flight.LooseCount==w.GroundItems.All.Count && flight.LooseCount>1 &&
            Vector3.Distance(new Deck(salvagePose.Position,salvagePose.Rotation).ToLocal(spill.Position),new(-400,16,60))<25,
            "storage dropped through hull "+spill.Position+" at "+salvagePose.Position+" cargo="+flight.LooseCount);
        Console.WriteLine("PASS dismantled moving storage returns both cargo and materials on deck");
        Console.WriteLine("PASS fuel stock and valve persistence, balanced split skips stopped and isolated motors, local burn after cutoff");
    }

    internal static void Routes()
    {
        var g=new DeckRoutes();
        var path=new Queue<Vector3>();
        foreach(int side in new[]{-1,1})
        {
            var top=new Vector3(side*400,16,60);
            var fuel=new Vector3(side*160,-48,5);
            var tail=new Vector3(side*390,-48,-760);
            var via=Hold.Flag(Hold.Ladder,side);
            var door=Hold.Flag(Hold.Door,side);
            g.Rebuild([]);
            Check(!g.Route(fuel,tail,0,path),"tail connected without hatch");
            Check(g.Route(top,fuel,0,path) && path.Any(p=>p.Z>600) && path.Last()==fuel,"empty ship access");
            Check(g.Route(fuel,top,0,path) && path.Any(p=>p.Z>600),"empty ship return");
            g.Rebuild([],via|door);
            g.Block(new(side*160,-48,55),Quaternion.Identity,new(44,42));
            Check(g.Route(top,fuel,0,path) && path.Any(p=>Math.Abs(p.X)==Hold.SideX && p.Y<0) && path.All(p=>p.Z<=90),"side shortcut");
            Check(g.Route(fuel,tail,0,path) && path.Any(p=>p.Y==Hold.GalleryY) && path.All(p=>p.Y<0),"aft passage");
            Check(g.Route(tail,top,0,path),"tail via hold");
            Check(g.Route(new(side*160,16,55),fuel,0,path) && path.Count>40,"jump through ceiling");
            Check(g.Route(top,new(side*160,16,55),0,path) && path.Last()==new Vector3(side*160,16,55),"lower blocked roof");
            var deck=new Deck(new(30000,3850,6000),Quaternion.CreateFromAxisAngle(Vector3.UnitY,1));
            bool Visible(Vector3 point,Vector3 toEye,Access links)
            {
                var eye=deck.ToWorld(point+toEye);
                var dir=Vector3.Normalize(deck.ToWorld(point)-eye);
                return Hold.Pick(deck,eye,dir,links,false,out var hit,out _) && Vector3.Distance(hit,point)<.05f;
            }
            var bow=new Vector3(side*230,-48,580);
            var aft=new Vector3(side*390,-48,-585);
            var flank=new Vector3(side*480,-48,-65);
            Check(Visible(bow,new(0,150,300),0) && !Visible(bow,new(0,300,100),0) &&
                !Visible(bow,new(side*320,100,250),0) && !Visible(fuel,new(0,300,0),via|door),"roof or jamb");
            Check(Visible(aft,new(0,150,-300),door) && !Visible(aft,new(0,150,-300),via),"aft hatch");
            Check(Visible(flank,new(side*300,150,0),via) && !Visible(flank,new(side*300,150,0),door),"side door");
            Check(!Hold.Landing(new(side*390,-48,-650),via) && !Hold.Landing(new(side*Hold.SideX,-48,-65),door) &&
                !Hold.Landing(new(side*230,16,570),Access.All),"sealed or upper landing");
            var outside=new Vector3(side*390,-48,-719);
            Check(!Hold.Landing(outside,via|door) && Visible(outside,Vector3.UnitY*200,door) &&
                !Hold.Pick(deck,deck.ToWorld(outside)+Vector3.UnitY*200,-Vector3.UnitY,via|door,true,out _,out _),
                "exterior stern span should not switch or accept picks from the hold");
            foreach(var p in new[]{fuel,new(side*Hold.SideX,-16,0),new(side*390,-48,-670),
                new(side*230,-48,620),new(side*390,-48,-650),new(side*Hold.SideX,-48,-65)})
            {
                var ray=Vector3.Normalize(new Vector3(.22f,-1,.15f));
                var origin=deck.ToWorld(p)-ray*400;
                Check(Hold.Pick(deck,origin,ray,via|door,true,out var at,out _) && Vector3.Distance(p,at)<.01f,"hold pick "+p);
            }
        }
        g.Rebuild([],Access.All);
        var nodes=Hold.Seats.Where(n=>n.NodeType!=Hold.Node(Hold.Door)).ToArray();
        Check(nodes.Length==8,"equipment count");
        foreach(var seat in nodes) g.Block(seat.Position,Quaternion.Identity,new(44,40));
        foreach(var seat in nodes)
        {
            var p=seat.Position;
            var panel=Hold.Panel(p);
            var console=Hold.Console(p);
            Check(g.Route(new(0,Hold.GalleryY,310),console,0,path) && path.All(v=>v.Y==Hold.GalleryY),"gallery disconnected "+console);
            Check(g.Route(console,panel,0,path) && path.Last()==panel && path.Any(v=>v.Y is >-47 and <-19),"pit disconnected "+panel);
            var ship=new Deck(new(33500,3840,6010),Quaternion.CreateFromAxisAngle(Vector3.UnitY,1.3f));
            var eye=ship.ToWorld(console+new Vector3(0,145,12));
            Check(Hold.Pick(ship,eye,-Vector3.UnitY,Access.All,true,out var marker,out _) && marker==console,"console click "+console);
            var previous=console;
            foreach(var v in path)
            {
                Check(Math.Abs(previous.Y-v.Y)<=5.01f,"pit shortcut "+previous+" -> "+v);
                previous=v;
            }
            Check(g.Route(panel,console,0,path),"pit exit "+panel);
        }
        foreach(int side in new[]{-1,1})
        {
            var deck=new Deck(new(30000,3850,6000),Quaternion.CreateFromAxisAngle(Vector3.UnitY,1));
            foreach(var v in new Vector3[]{new(0,-18,0),new(side*230,-33,445),new(side*230,-33,-415),
                new(side*330,-33,-65),new(side*50,-33,215),new(side*50,-33,-20),new(side*50,-33,-295)})
            {
                var dir=Vector3.Normalize(new Vector3(.03f,-1,-.05f));
                Check(Hold.Pick(deck,deck.ToWorld(v)-dir*200,dir,Access.All,true,out var got,out _) &&
                    Vector3.Distance(got,v)<.05f,"stair pick "+v+" got "+got);
            }
        }
        Check(Hold.RefitWalk(new(0,-48,0))==new Vector3(0,-18,0) && Hold.RefitWalk(new(160,16,55))==new Vector3(160,16,55) &&
            Hold.Below(Hold.RefitWalk(new(142,-48,-120))) && Hold.RefitWalk(new(160,-48,5))==new Vector3(160,-48,5),"flat refit");
        for(int j=0;j<960;j++)
            Check(Enumerable.Range(0,8).Count(i=>Rig.SparkAge(j/10f,i)<.75f)<=1,"overlapping arcs");
        Check(Rig.Spark(new(24,-18,53),.14f,3,out var mote) && mote.Translation.Y>Hold.GalleryY &&
            !Rig.Spark(new(24,-18,53),.93f,3,out _),"spark lifetime");
        Console.WriteLine("PASS gallery desk press, single electrical fault and short falling sparks");
        Console.WriteLine("PASS full machinery room, eight ring consoles and pit returns, stair picks and old deck refit");
        Console.WriteLine("PASS angled walk rays through both bow, side and stern openings, blocked by sealed doors, lintel, jamb and deck");
        Console.WriteLine("PASS empty double deck, both side shortcuts, aft hatches, floor isolation and rotated picking");
    }
}
