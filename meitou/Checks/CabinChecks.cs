// SPDX-License-Identifier: GPL-3.0-or-later
using System.Numerics;
using Meitou.Simulation.Weather;
using Meitou.Data.Gameplay.Bodies;
using Meitou.Data.Fcs;
using Meitou.Content;
using Meitou.Data;
using Meitou.Data.Gameplay;
using Meitou.Data.Gameplay.Ai;
using Meitou.Simulation.Ai;
using Meitou.Modding;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Construction;
using Meitou.Simulation.Items;
using Meitou.Simulation.Locks;
using Meitou.Simulation.Movement;
using Meitou.Simulation.Population;
using Meitou.Simulation.Production;
using SkyFortressLab;

static class CabinChecks
{
    static void Stern(GameDatabase db,GameInstall install)
    {
        var nav=new CabinNavigation(install,db,Console.WriteLine);
        CabinNavigation.Site[] layout=[
            new("starboard","4078-D-TwoStorey.mod",new(372.78522f,16.312132f,-356.69122f),new(0,-.7050205f,0,.70918703f),true,null,0),
            new("left",Deck.Stair,new(-249.9999f,16,-584.00183f),Quaternion.Identity,false,null,0),
            new("right",Deck.Stair,new(249.99948f,16,-584.00085f),Quaternion.Identity,false,null,0),
            new("central","4028-TwoStorey.mod",new(-2.6801605f,15.843993f,-482.10596f),new(0,.0053593814f,0,.9999857f),true,null,0)
        ];
        nav.Request(layout,3);
        for(int k=0;nav.Busy && k<3000;k++) { Thread.Sleep(10); nav.Poll(); }
        Check(nav.Ready,"stern test bake failed");
        var start=new Vector3(31.716448f,16,-160.57152f);
        var end=new Vector3(-285.07077f,-48,-760.0614f);
        var path=new Queue<Vector3>();
        var stuck=new Vector3(-255.47675f,-24.430624f,-653.369f);
        var mid=Deck.Point(stuck.X,stuck.Z,[-250]);
        void Walk(Vector3 a,Vector3 target)
        {
            Check(nav.Route(a,target,path) && path.Count!=0,$"no route from {a} to {target}");
            Check(Vector3.Distance(path.Last(),target)<3,"missed stair goal "+path.Last());
            foreach(var b in path)
            {
                for(int k=1;k<=100;k++)
                {
                    var p=Vector3.Lerp(a,b,k*.01f);
                    if (p.Z is <-590 and >-752)
                        Check(Math.Abs(p.Y-Deck.Height(p.X,p.Z,[-250,250]))<1,"stern surface missed at "+p);
                }
                a=b;
            }
        }
        var oven=new Vector3(-114.846725f,21.808596f,-552.84735f);
        var inv=Quaternion.Conjugate(new(0,-.24166161f,0,.97036064f));
        bool OvenReach(Vector3 p)=>ShipTown.InReach(Vector3.Transform(p-oven,inv),new(15.813801f,14.489026f),10);
        Check(OvenReach(new(-95.90259f,21.808594f,-552.2615f)) && !OvenReach(oven+Vector3.UnitX*40),"oven edge");
        foreach(var from in new Vector3[]{new(84.639275f,16,-619.99756f),new(-4.9625244f,-48,-727.9514f),
            new(-4.179077f,-48,-707.6836f),new(134.36401f,16,-624.9214f),new(84.81839f,16,-620.0055f),
            new(6.57251f,-48,-683.27075f)})
        {
            Check(nav.Approach(from,oven,path,"central",0,33.489025f,p=>Vector3.Distance(p,oven)>14 && OvenReach(p)) &&
                path.Count>0 && Math.Abs(path.Last().Y-oven.Y)<4,"oven approach failed "+from);
        }
        Check(!nav.Approach(start,oven,path,"starboard",0,33,_=>true) && path.Count==0,"wrong room "+path.LastOrDefault());
        Check(!nav.Approach(start,oven+Vector3.UnitY*40,path,"central",0,33,_=>true) && path.Count==0,"wrong height "+path.LastOrDefault());
        Check(!nav.Approach(start,oven,path,"central",0,33,_=>false) && path.Count==0,"out of range");
        Console.WriteLine("PASS six logged starts to longhouse work ring, wrong building, floor and out of reach refused");
        var middle=new Vector3(0,-48,-683);
        Walk(new(-190,-48,-670),new(190,-48,-670));
        Walk(start,middle);
        Walk(middle,end);
        Walk(middle,start);
        Walk(new(-338,-48,-695),new(334,-48,-695));
        Console.WriteLine("PASS stern inner apron mesh, transverse, both stair detours and return to deck");
        Walk(start,end);
        Walk(end,start);
        Walk(mid,end);
        Walk(mid,new(-264.951f,16,-568.60724f));
        Console.WriteLine("PASS logged port stern crossing both ways and new orders midway, two houses and two stairs");
        var original=nav.Rooms;
        var item=new CabinNavigation.Site("rack","898-gamedata.base",new(-310,16,250),Quaternion.Identity,false,null,0,new(14));
        int initial=nav.BakeCount;
        for(int i=0;i<6;i++)
        {
            nav.Request([..layout,item with {At=new(-310+i*8,16,250)}],3);
            nav.Poll();
            Check(nav.Ready && nav.Busy && nav.BakeCount==initial,"intermediate furniture layout baked");
        }
        nav.Request([..layout],3);
        Check(!nav.Busy && ReferenceEquals(original,nav.Rooms),"undo pending edit");
        for(int i=0;i<9;i++)
        {
            nav.Request([..layout,item with {At=new(-310+i*8,16,250)}],3);
            nav.Poll();
        }
        Check(nav.BakeCount==initial+1,"continuous edits starved bake");
        CabinNavigation.Site[] final=[..layout,item with {At=new(-246,16,250)}];
        nav.Request([..layout,item],3);
        nav.Request(final,3);
        for(int k=0;nav.Busy && k<3000;k++) { Thread.Sleep(10); nav.Poll(); }
        var furnished=nav.Rooms;
        Check(!nav.Busy && nav.BakeCount==initial+1 && furnished.Length==2 &&
            !ReferenceEquals(original,furnished),"matching worker not reused");
        nav.Request([..layout],3);
        Check(ReferenceEquals(original,nav.Rooms) && !nav.Busy,"previous exact layout lost");
        Walk(start,end);
        nav.Request(final,3);
        Check(ReferenceEquals(furnished,nav.Rooms) && !nav.Busy,"redo cache miss");
        nav.Request([..layout,item with {At=final[^1].At,Floor=1}],3);
        Check(nav.Busy,"different floor reused");
        nav.Request(final,3);
        nav.Request([],0);
        Check(!nav.Ready && !nav.Busy,"removed house retained walkable map");
        nav.Request(final,3);
        Check(ReferenceEquals(furnished,nav.Rooms) && !nav.Busy,"unchanged reactivation");
        Console.WriteLine("PASS coalesced edits, bounded wait, in-flight matching and exact undo/redo of cabin layouts");
    }

    sealed class PickupTick : ITickSystem
    {
        public Action? Start,Collect;
        public void Inputs(World w,IReadOnlyList<SimCommand> commands)
        {
            Start?.Invoke();
            Start=null;
        }
        public void SlowWorld(World w)=>Collect?.Invoke();
    }
    static void Check(bool ok,string why)
    {
        if (!ok) throw new Exception(why);
    }
    public static void Run(GameDatabase db,GameInstall install)
    {
        PassengerChecks.Run(db,install);
        Stern(db,install);
        Exercise(db,install,false);
        Exercise(db,install,true);
        Exercise(db,install,true,true);
    }
    static void Exercise(GameDatabase db,GameInstall install,bool starboard,bool rebuilt=false)
    {
        var constants=GameConstants.FromDatabase(db);
        var ground=new OpenGroundWalkability((_,_)=>3500);
        var nav=new CabinNavigation(install,db,Console.WriteLine);
        var flight=new Flight(Console.WriteLine){Cabins=nav};
        var items=new ItemFactory(db,constants);
        var cons=new ConstructionSystem(db,constants,BodyOptions.Default,items,[],"player");
        var prod=new ProductionSystem(db,constants,BodyOptions.Default,items,null);
        using var path=new PathService(ground,true);
        using var movement=new MovementSystem(path);
        var pickupTick=new PickupTick();
        using var w=new World(new WorldSettings {Threads=1},ground,[movement,cons,prod,new LockSystem(constants,BodyOptions.Default),pickupTick,flight]);
        w.Player.Faction=1;
        w.Research.CompleteAll(db);
        BuildSite Make(string record,Vector3 point,Quaternion turn)=>
            cons.PlaceSites(w,[new(record,point,turn)],complete:true).Single()!;
        var hull=Make(ShipTown.Hull,new(1000,3500,1000),Quaternion.CreateFromAxisAngle(Vector3.UnitY,.5f));
        void Tick(int count=1)
        {
            for(int i=0;i<count;i++) w.RunTick();
        }
        Tick();
        Deck Pose()=>new(hull.Position,hull.Rotation);
        const string station="4078-D-TwoStorey.mod";
        BuildSite house;
        if (starboard)
        {
            // 0.8.0 and 0.8.1 player logs. Include the actual placement box: a direct
            // PlaceSites call alone only creates an eight-unit obstacle.
            var pos=Pose().ToWorld(rebuilt ? new(378.37088f,17.014402f,-355.13577f) : new(372.78522f,16.312132f,-356.69122f));
            var rot=Quaternion.Normalize(Pose().Rotation*(rebuilt ? new Quaternion(0,-.7025628f,0,.7116218f) : new Quaternion(0,-.7050205f,0,.70918703f)));
            w.Commands.Enqueue(new PlaceBuildings([new PlannedBuilding(station,pos,rot,
                BoundsSize:new(582.36254f,200,370.3672f))]){Tick=w.Tick});
            Tick();
            house=w.Buildings.All.Single(b=>b.Record==station);
            house.Progress=house.Target;
            house.Complete=true;
        }
        else house=Make(station,Pose().ToWorld(new(0,16,0)),Pose().Rotation);
        Tick();
        Check(house.Carried!=null && !house.Stowed,"no native house at berth");
        if (!starboard) RoomVisualChecks.Run(db,install,w,house.Id);
        var parts=Meitou.Data.World.WorldObjectLayout.Building(db,db.Find(house.Record)!,house.Id,Vector3.Zero,
            Quaternion.Identity,new Meitou.Data.World.BuildingState {WithInterior=true});
        Check(parts.Any(p=>p.Interior) && parts.Any(p=>p.DoorIndex==0) &&
            parts.Any(p=>p.DoorIndex<0 && !p.IsBottomFloor && p.Floor>0),"complete room layout");
        var pop=new PopulationData {Db=db,Factions=[],Sites=[]};
        var filter=typeof(FixtureRegistry).GetMethod("Doorless",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!;
        Check((bool)filter.Invoke(w.Fixtures,[pop,house])!,"stowed door not retained");
        w.Fixtures.RegisterPlayerBuilding(w,pop,house);
        var door=w.Fixtures.OfBuilding(house.Id).Single(d=>d.Kind==FixtureKind.Door);
        for(int k=0;nav.Busy && k<3000;k++) { Thread.Sleep(10); Tick(); }
        Check(nav.Ready && nav.Rooms.Length==1,"cabin mesh missing");
        if (!starboard)
        {
            // Remove the deck from the query so only actual house geometry
            // can stop a rising shot. Test the same line in both directions.
            int up=0,down=0;
            for(int x=-80;x<=80;x+=20)
            {
                var start=Pose().ToWorld(new(x,0,0));
                var beam=Vector3.UnitY*180;
                if (DeckArmour.First(Pose(),Access.None,start,beam,1,out _,[],nav.Rooms)>=0) up++;
                if (DeckArmour.First(Pose(),Access.None,start+beam,-beam,1,out _,[],nav.Rooms)>=0) down++;
            }
            Check(up>0 && down>0,$"house failed to shield up={up} down={down}");
            Console.WriteLine($"PASS house floor and roof intercept independently of deck up={up} down={down}");
        }
        var id=CharacterId.None;
        void Order(ActionKind action,Vector2 goal=default)
        {
            w.Commands.Enqueue(new PilotCommand(action,id,goal){Tick=w.Tick});
            Tick();
        }
        Order(ActionKind.Ramp);
        Tick(120);
        var foot=w.Snapshot.Extra<ShipView>()!.Foot;
        long born=w.Tick;
        id=w.Characters.Spawn(new CharacterHot {Position=foot,MaxSpeed=75,WalkSpeed=30,Health=100},
            new CharacterCold {IsPlayer=true,Faction=1,RunSpeed=SpeedMode.Free},w.Tick);
        w.LastingIds.GetOrGive(id);
        Vector3 Local()=>Pose().ToLocal(w.Characters.Previous[id.Slot].Position);
        Order(ActionKind.Walk,new(0,420));
        Tick(400);
        Check(Vector3.Distance(Local(),new(0,16,420))<1,"boarding failed "+Local());
        void Click(int floor,bool append=false)
        {
            var point=Pose().ToWorld(new(0,500,0));
            var click=new UiPickContext(default,point,-Vector3.UnitY,UiPickPurpose.Target,[id],append,w.Snapshot,_=>false,
                w.Tick,cmd=>w.Commands.Enqueue(cmd));
            Check(Preview.Press(click,floor),"missed chamber");
            Tick();
        }
        if (starboard)
        {
            void Walk(Vector3 to,bool angled=false)
            {
                var eye=Pose().ToWorld(to+new Vector3(angled ? -240 : 0,500,angled ? 120 : 0));
                var ray=Vector3.Normalize(Pose().ToWorld(to)-eye);
                PilotCommand? cmd=null;
                var click=new UiPickContext(default,eye,ray,UiPickPurpose.Target,[id],false,w.Snapshot,_=>false,
                    w.Tick,c=>{cmd=(PilotCommand)c;w.Commands.Enqueue(c);});
                Check(Preview.Press(click) && cmd?.Action==ActionKind.Walk &&
                    Vector3.Distance(cmd.Destination,to)<1,"wrong walk pick "+cmd?.Destination+" expected "+to);
                Tick(660);
                Check(Vector3.Distance(Local(),to)<5,"missed walk "+to+" ended "+Local());
            }
            if (rebuilt)
            {
                Walk(new(259.11133f,32.47f,-383.44434f));
                Walk(new(60,16,-260));
                var gallery=WalkPointerChecks.Run(w,install,db,house,Pose(),id);
                Tick(660);
                Check(door.OpenAmount>.9f && Vector3.Distance(Local(),new(373,32.47f,-357))<1,"closed house entry "+Local());
                Console.WriteLine("PASS direct walk from deck to rebuilt closed Stationhouse");
                w.Commands.Enqueue(gallery with {Tick=w.Tick});
                Tick(2200);
                Check(Vector3.Distance(Local(),gallery.Destination)<1,"right gallery arrival "+Local());
                Console.WriteLine("PASS walk from rebuilt house through bow to picked starboard gallery below");
                return;
            }
            var lampPlan=DeckPlacementChecks.Furniture(w,cons,db,install,Pose(),house,new(373,16,-357));
            Walk(new(215,16,-178));
            Walk(new(224,22,-220),true);
            Walk(new(243,31.77f,-354),true);
            Walk(new(258,31.77f,-368));
            Walk(new(373,31.77f,-357),true);
            Check(door.OpenAmount>.9f,"walk did not open door");
            Walk(new(60,16,-260));
            Check(FixtureRegistry.CloseDoor(door),"starboard close");
            Tick(120);
            Walk(new(373,31.77f,-357),true);
            Check(door.OpenAmount>.9f,"one-click entry from open deck");
            Walk(new(60,16,-260));
            Console.WriteLine("PASS Stationhouse direct deck, steps, porch, entry and exit at logged starboard pose");

            var group=new List<CharacterId>{id};
            while(group.Count<6)
            {
                var recruit=w.Characters.Spawn(new CharacterHot {Position=foot,MaxSpeed=75,WalkSpeed=30,Health=100},
                    new CharacterCold {IsPlayer=true,Faction=1,RunSpeed=SpeedMode.Free},w.Tick);
                w.LastingIds.GetOrGive(recruit);
                group.Add(recruit);
                w.Commands.Enqueue(new PilotCommand(ActionKind.Walk,recruit,new(60,-260)){Tick=w.Tick});
            }
            Tick(800);
            var target=new Vector3(243.11795f,31.77f,-354.32886f);
            var press=new UiPickContext(default,Pose().ToWorld(target+Vector3.UnitY*500),-Vector3.UnitY,
                UiPickPurpose.Target,group,false,w.Snapshot,_=>false,w.Tick,c=>w.Commands.Enqueue(c));
            Check(Preview.Press(press),"missed group porch click");
            Tick(610);
            foreach(var member in group)
            {
                var spot=Pose().ToLocal(w.Characters.Previous[member.Slot].Position);
                Check(Vector3.Distance(spot,target)<21 && Math.Abs(spot.Y-target.Y)<1,"left behind at "+spot);
            }
            Console.WriteLine("PASS six passengers walking to logged porch click");

            // Tick 69977. The station's placement box covers the ladder,
            // but its actual wall is clear of both approaches.
            var gate=new Vector3(525,16,-120);
            var root=Make(HighDeck.Legacy[0].Id,Pose().ToWorld(gate),
                Pose().Rotation*Quaternion.CreateFromAxisAngle(Vector3.UnitY,MathF.PI/2));
            Tick(3);
            Check(w.Snapshot.Extra<ShipView>()!.Sky.Gates.Contains(gate),"missing starboard ascent "+root.Id);
            Vector3[] starts=[new(508.48914f,16,-112.66583f),new(509.71777f,16,-113.211655f),gate,gate,gate,gate];
            void Send(Vector3[] goals)
            {
                for(int i=0;i<group.Count;i++)
                {
                    var p=goals[i];
                    w.Commands.Enqueue(new PilotCommand(ActionKind.Walk,group[i],new(p.X,p.Z)){CabinY=p.Y>16 ? p.Y : null,Tick=w.Tick});
                }
                Tick(550);
                for(int i=0;i<group.Count;i++)
                {
                    var spot=Pose().ToLocal(w.Characters.Previous[group[i].Slot].Position);
                    Check(Vector3.Distance(spot,goals[i])<1,$"ladder member {i} stopped at {spot} for {goals[i]}");
                }
            }
            Send(starts);
            Send([new(666.7827f,100,-108.078094f),new(646.7827f,100,-108.078094f),
                new(655,100,-115),new(665,100,-125),new(645,100,-135),new(675,100,-135)]);
            Send(starts);
            Console.WriteLine("PASS six crew climb and descend through open deck inside the Stationhouse placement box");

            // 0.17.0 log, tick 18381. The starboard stair is inside the
            // Stationhouse placement rectangle but outside its actual wall.
            var left=new Vector3(-249.9999f,16,-584.00183f);
            var right=new Vector3(249.99948f,16,-584.00085f);
            PlannedBuilding Stair(Vector3 at)=>new(Deck.Stair,Pose().ToWorld(at),Pose().Rotation,
                BoundsSize:new(44,40,147.6f));
            w.Commands.Enqueue(new PlaceBuildings([Stair(left),Stair(right)]){Tick=w.Tick});
            Tick();
            foreach(var at in new[]{left,right})
            {
                var stair=w.Buildings.All.Single(b=>b.Record==Deck.Stair && Math.Abs(b.Carried!.Local.X-at.X)<1);
                foreach(var m in stair.Materials) m.Delivered=m.Required;
                stair.Progress=stair.Target-.001f;
                w.Buildings.Touch();
                if (at==right)
                {
                    Order(ActionKind.Walk,new(left.X,left.Z));
                    Tick(90);
                    Check(Vector3.Distance(Local(),left)<1,"missed logged builder start "+Local());
                }
                w.Commands.Enqueue(new BuildOrder([id],stair.Id){Tick=w.Tick});
                if (at==right)
                {
                    Tick(12);
                    Check(Local().X>left.X+5,"builder did not start during stair bake "+Local());
                }
                for(int t=0;t<1600 && !stair.Complete;t++)
                {
                    if (nav.Busy) Thread.Sleep(5);
                    Tick();
                }
                Check(stair.Complete,"blocked stern construction "+at+" from "+Local());
                Tick();
                if (at==left) Check(nav.Ready,"stair addition discarded usable house paths");
            }
            for(int k=0;nav.Busy && k<3000;k++) { Thread.Sleep(10); Tick(); }
            Console.WriteLine("PASS left stair addition preserves house mesh and right stair job starts immediately");
            Console.WriteLine("PASS sequential stern stair construction beside logged starboard Stationhouse");
            Order(ActionKind.Walk,new(29.432137f,-573.2306f));
            Tick(300);
            Check(Vector3.Distance(Local(),new(29.432137f,16,-573.2306f))<2,"missed deck start "+Local());
            Order(ActionKind.Walk,new(228.44897f,-782.58405f));
            float minX=Local().X;
            for(int i=0;i<480;i++) { Tick(); minX=Math.Min(minX,Local().X); }
            Check(minX>0 && Vector3.Distance(Local(),new(228.44897f,-48,-782.58405f))<3,"wrong tail stair "+Local()+" minX="+minX);
            Console.WriteLine("PASS logged manual stern crossing uses right stair beside Stationhouse");

            var hatch=Make(Hold.Door,Pose().ToWorld(new(390,-48,-568)),Pose().Rotation);
            Tick(3);
            Check(hatch.Carried?.Carrier==Hold.Id && w.Snapshot.Extra<ShipView>()!.Links.HasFlag(Access.StarboardDoor),
                "stationhouse hatch not linked");
            foreach(var point in new[]{new Vector3(394,-48,-761),new(381.033f,-48,-632.807f),
                new(384,-48,-534),new(394,-48,-482),new(391,-48,-665)})
            {
                bool cut=point.Z> -610 || point.Z== -665;
                var head=Pose().ToWorld(point)+Vector3.UnitY*400;
                var click=new UiPickContext(default,head,-Vector3.UnitY,UiPickPurpose.Target,[id],false,
                    w.Snapshot,_=>false,w.Tick,w.Commands.Enqueue);
                Check(Preview.Press(click,0,null,null,cut),"missed stern click "+point);
                Tick(165);
                Check(Vector3.Distance(Local(),point)<1,"blocked at stern "+Local()+" target "+point);
            }
            Console.WriteLine("PASS exterior stern entry and exit below logged Stationhouse");
            Order(ActionKind.Walk,new(228,-782));
            Tick(240);

            // Replay the two orientations of the 27 upper-floor hemp beds
            // in the 0.17.1 batch. Complete them one by one with real orders.
            const string hemp="40569-small_changes_otto.mod";
            var beds=new List<PlannedBuilding>();
            for(int j=0;j<27;j++)
            {
                bool across=j<15;
                var p=across ? new Vector3(448-56*(j%3),110,-208-22.5f*(j/3)) :
                    new Vector3(444-22.5f*((j-15)%6),110,j<21 ? -336 : -391);
                var rotation=Quaternion.CreateFromAxisAngle(Vector3.UnitY,across ? -1.538f : .033f);
                beds.Add(new(hemp,Pose().ToWorld(p),Pose().Rotation*rotation,1,house.Id,new(27.44f,8,58.2f)));
            }
            w.Commands.Enqueue(new PlaceBuildings(beds.ToArray()){Tick=w.Tick});
            Tick();
            var plots=w.Buildings.All.Where(b=>b.Record==hemp).ToArray();
            Check(plots.Length==27 && plots.All(b=>b.Parent==house.Id),"upper hemp placement "+plots.Length);
            var mesh=nav.Rooms;
            foreach(var plot in plots)
            {
                foreach(var m in plot.Materials) m.Delivered=m.Required;
                plot.Progress=plot.Target-.001f;
                w.Buildings.Touch();
                w.Commands.Enqueue(new BuildOrder([id],plot.Id){Tick=w.Tick});
                for(int i=0;i<1800 && !plot.Complete;i++)
                {
                    Tick();
                    Check(!nav.Busy && ReferenceEquals(mesh,nav.Rooms),"hemp invalidated house routes at "+plot.Id);
                }
                Check(plot.Complete && Local().Y>100,"hemp construction stalled at "+plot.Id+" "+Local());
            }
            Console.WriteLine("PASS 27 upstairs hydroponic hemp builds without cabin route invalidation");
            int before=nav.BakeCount;
            var furniture=Enumerable.Range(0,8).Select(n=>n<4
                ? new PlannedBuilding("898-gamedata.base",Pose().ToWorld(new(286,110,45*n-385)),
                    Pose().Rotation,1,house.Id,new(14,20,14))
                : new PlannedBuilding("898-gamedata.base",Pose().ToWorld(new(-370,16,55*(n-4)-200)),
                    Pose().Rotation,BoundsSize:new(14,20,14))).ToArray();
            w.Commands.Enqueue(new PlaceBuildings(furniture){Tick=w.Tick});
            Tick();
            var fixtures=w.Buildings.All.Where(b=>b.Record=="898-gamedata.base" && !b.Complete).ToArray();
            Check(fixtures.Length==8 && fixtures.Count(b=>b.Parent==house.Id)==4 && nav.Busy && ReferenceEquals(mesh,nav.Rooms),"batch cleared cabin map");
            Check(nav.Route(new(-160,16,0),new(-220,16,0),new()) &&
                !nav.Route(new(-300,16,-200),new(-430,16,-200),new()),"temporary obstacle or clear route");
            foreach(var item in fixtures)
            {
                foreach(var m in item.Materials) m.Delivered=m.Required;
                item.Progress=item.Target-.001f;
                w.Buildings.Touch();
                w.Commands.Enqueue(new BuildOrder([id],item.Id){Tick=w.Tick});
                for(int i=0;i<1800 && !item.Complete;i++)
                {
                    if (nav.Busy) Thread.Sleep(2);
                    Tick();
                    Check(nav.Ready && nav.BakeCount<=before+1 && (nav.Busy || nav.BakeCount==before+1),"rebaked for individual furniture");
                }
                Check(item.Complete,"blocked batch site "+item.Id+" at "+Local());
            }
            Console.WriteLine("PASS four upstairs and four outside solid fixtures complete with one bake, retained rooms, blocked new footprint and live clear passage");
            w.Commands.Enqueue(new PlaceBuildings([lampPlan]){Tick=w.Tick});
            Tick();
            var lamp=w.Buildings.All.Single(b=>b.Record=="5418-lights_otto.mod");
            foreach(var m in lamp.Materials) m.Delivered=m.Required;
            lamp.Progress=lamp.Target-.001f;
            w.Buildings.Touch();
            w.Commands.Enqueue(new BuildOrder([id],lamp.Id){Tick=w.Tick});
            for(int i=0;i<2000 && !lamp.Complete;i++)
            {
                if (nav.Busy) Thread.Sleep(3);
                Tick();
            }
            Check(lamp.Complete && lamp.Parent==house.Id && Local().Y is >25 and <40 && nav.BakeCount==before+1,
                "hanging light construction "+Local()+" anchor "+Pose().ToLocal(lamp.Position));
            Console.WriteLine("PASS engineer builds hanging lamp from correct room below, never from roof or deck");
            Order(ActionKind.Walk,new(60,-260));
            var resume=new TaskRequest(CharacterTask.Operate,TaskType.OperateMachinery,TaskSource.Job){Site=plots[0].Id};
            Check(TaskStart.Start(w,id.Slot,resume)==StartResult.Ordered &&
                flight.DefersWork(id,plots[0].Id,TaskSource.Job,resume.Row) &&
                !flight.DefersWork(id,plots[0].Id,TaskSource.Order,resume.Row) &&
                !flight.DefersWork(id,"other",TaskSource.Job,resume.Row),"farm job stole manual walk");
            Tick(660);
            Check(Vector3.Distance(Local(),new(60,16,-260))<2 &&
                !flight.DefersWork(id,plots[0].Id,TaskSource.Job,resume.Row),"job did not resume after walk");
            Console.WriteLine("PASS manual walk defers ship farm jobs until arrival and keeps explicit orders");
            return;
        }
        door.Lock!.Locked=true;
        Click(0);
        Tick(320);
        Check(Local().Z>300 && door.OpenAmount==0,"walked through lock "+Local());
        door.Lock.Locked=false;
        Tick();
        Click(0);
        Click(1,true);
        bool reachedLower=false;
        for(int i=0;i<930;i++)
        {
            Tick();
            reachedLower|=Local().Y is >27 and <34 && Math.Abs(Local().Z)<2 && door.OpenAmount>.9f;
        }
        Check(reachedLower,"queued stairs skipped entry "+Local()+" open="+door.OpenAmount);
        Console.WriteLine("PASS queued room entry via automatic door then upstairs");
        var high=Local();
        Check(high.Y>90 && Math.Abs(high.Z)<5,"failed stairs "+high);
        var shelters=HarmonyLib.AccessTools.Property(typeof(World),"Shelters").GetValue(w)!;
        var query=HarmonyLib.AccessTools.Method(shelters.GetType(),"At");
        Shelter Cover(Vector3 at)=>(Shelter)query.Invoke(shelters,[w,Pose().ToWorld(at)])!;
        Check(Cover(new(0,31,0))==Shelter.Enclosed && Cover(new(0,-18,-65))==Shelter.Enclosed,
            "missing native shelter "+Cover(new(0,31,0))+" hold="+Cover(new(0,-18,-65)));
        Check(Cover(high)==Shelter.None && Cover(new(0,16,420))==Shelter.None &&
            Cover(new(0,-155,0))==Shelter.None,"shelter leaked to roof, open deck or ground");
        Console.WriteLine("PASS native weather shelter inside house and machinery level only");
        Check(FixtureRegistry.CloseDoor(door),"door did not close");
        Tick(120);
        Check(door.OpenAmount==0,"closed door still open");
        var chair=cons.PlaceSites(w,[new("898-gamedata.base",Pose().ToWorld(high+new Vector3(50,0,0)),
            Pose().Rotation,1,house.Id,new(14,20,14))],complete:true).Single()!;
        Tick();
        Check(chair.Carried?.Carrier==Deck.Id && chair.Parent==house.Id && !chair.Stowed && chair.InNoTown,
            "upstairs fixture left behind");
        for(int k=0;nav.Busy && k<3000;k++) { Thread.Sleep(10); Tick(); }
        Check(nav.Ready && Vector3.Distance(Local(),high)<.1f,"rebake moved passenger");
        var fuel=items.Create("1514-gamedata.base")!;
        var land=Pose().ToWorld(high) with {Y=3500};
        w.GroundItems.Drop(items.Create(fuel.Record)!,land,0,null);
        int groundId=w.GroundItems.All[^1].Id;
        var held=HarmonyLib.AccessTools.TypeByName("Meitou.Simulation.Player.HeldItems");
        var drop=HarmonyLib.AccessTools.Method(held,"Ground");
        // Meitou 0.53 removed the final flag. Exercise the real carrier
        // postfix against both the old and the new drop entry point.
        drop.Invoke(null,drop.GetParameters().Length==4 ? [w,fuel,land,id.Slot] : [w,fuel,land,id.Slot,true]);
        var cargoId=w.GroundItems.All[^1].Id;
        Check(flight.LooseCount>0 && Vector3.Distance(Pose().ToLocal(w.GroundItems.Find(cargoId)!.Position),high)<1,
            "manual drop missed upstairs floor");
        Order(ActionKind.Takeoff);
        Order(ActionKind.Go,new(4000,5000));
        Tick(330);
        Check(Cover(new(0,31,0))==Shelter.Enclosed && Cover(high)==Shelter.None,"weather lost while moving");
        var aboard=w.GroundItems.Find(cargoId)!;
        Check(ReferenceEquals(aboard.Item,fuel) && Vector3.Distance(Pose().ToLocal(aboard.Position),high)<1 &&
            w.GroundItems.Find(groundId)!.Position==land,"turning upstairs item drift or ground theft");
        DeckPlacementChecks.Furniture(w,cons,db,install,Pose(),house,Vector3.Zero);
        Check(house.Stowed && Vector3.Distance(Local(),high)<.05f && door.Position==house.Position,"cabin drift");
        Check(chair.Stowed && Vector3.Distance(Pose().ToLocal(chair.Position),high+new Vector3(50,0,0))<.1f,
            "upper furniture drift");
        using(var save=new MemoryStream())
        {
            flight.Write(save);
            save.Position=0;
            var loaded=new Flight(Console.WriteLine);
            using var copy=new World(new WorldSettings {Threads=1},ground,[loaded]);
            copy.Player.Faction=1;
            for(int i=0;i<born;i++) copy.RunTick();
            var rider=copy.Characters.Spawn(new CharacterHot {Position=w.Characters.Previous[id.Slot].Position,MaxSpeed=75,
                WalkSpeed=30,Health=100},new CharacterCold {IsPlayer=true,Faction=1},copy.Tick);
            Check(copy.LastingIds.GetOrGive(rider)==w.Characters.Cold(id.Slot)!.LastingId,"copy rider identity");
            foreach(var s in w.Buildings.All)
                copy.Buildings.Add(new BuildSite {Id=s.Id,Record=s.Record,Position=s.Position,Rotation=s.Rotation,Parent=s.Parent,
                    InNoTown=true,Materials=[],Owner=1,Complete=true});
            HarmonyLib.AccessTools.Method(typeof(GroundItems),"Load").Invoke(copy.GroundItems,
                [items.Create(fuel.Record)!,aboard.Position,aboard.Rotation,aboard.OwnedBy]);
            loaded.Read(save);
            copy.RunTick();
            Check(loaded.LooseCount==1 && copy.GroundItems.All.Count==1 && copy.GroundItems.All[0].Id!=cargoId,
                "cargo restore assumed runtime id or duplicated missing items");
            Console.WriteLine("PASS upstairs discard, turn, land item isolation and id-independent restore");
            Check(copy.Characters.Cold(rider.Slot)!.Aboard!=null &&
                Vector3.Distance(Pose().ToLocal(copy.Characters.Previous[rider.Slot].Position),high)<.1f,
                "reloaded rider fell through floor");
        }
        Console.WriteLine("PASS native door close, upstairs furniture, upper-floor rider reload");
        Console.WriteLine("PASS Stationhouse locked door, automatic entry, upper floor and moving door "+high);
        var aim=Pose().ToWorld(new(0,500,10));
        var clickHold=new UiPickContext(default,aim,-Vector3.UnitY,UiPickPurpose.Target,[id],false,w.Snapshot,_=>false,
            w.Tick,cmd=>w.Commands.Enqueue(cmd));
        Check(Preview.Press(clickHold,1,null,null,true),"missed hold below house");
        Tick(1850);
        Check(Vector3.Distance(Local(),new(0,Hold.GalleryY,10))<1,"house to hold "+Local());
        w.Commands.Enqueue(new PilotCommand(ActionKind.Walk,id,new(0,-30)){Tick=w.Tick,CabinY=Hold.GalleryY});
        Tick(150);
        Check(Vector3.Distance(Local(),new(0,Hold.GalleryY,-30))<1,"lower path below house "+Local());
        Click(1);
        Tick(1850);
        Check(Vector3.Distance(Local(),high)<3,"hold to upstairs "+Local());
        Console.WriteLine("PASS moving upper room via native door to machinery level and back through bow");
        Order(ActionKind.Walk,new(0,420));
        Tick(650);
        Check(Vector3.Distance(Local(),new(0,16,420))<1,"failed exit "+Local());
        Console.WriteLine("PASS cabin stairs back to moving deck");
        Order(ActionKind.Go,new(9500,10000));
        Tick(100);
        var pickupOrigin=Pose().Position;
        var walker=w.Characters.Cold(id.Slot)!;
        walker.Inventory=new Inventory(20,20);
        var pickups=HarmonyLib.AccessTools.Method(typeof(PickUps),"PickUpWorkers");
        var assembly=Activator.CreateInstance(pickups.GetParameters()[1].ParameterType,pop);
        var request=new TaskRequest(CharacterTask.GoTo,TaskType.MoveCusOrdered,TaskSource.Order)
            {Point=w.GroundItems.Find(cargoId)!.Position,Detail=cargoId};
        pickupTick.Start=()=>((ITaskHandler)new PickUps()).Start(w,id.Slot,request);
        pickupTick.Collect=()=>pickups.Invoke(null,[w,assembly]);
        Tick();
        for(int t=0;t<1600 && walker.PickingUpItem!=null;t++) Tick();
        pickupTick.Collect=null;
        Tick();
        Check(w.GroundItems.Find(cargoId)==null && walker.Inventory.All().Any(i=>i.Record==fuel.Record) &&
            Vector3.Distance(Local(),high)<18 && w.GroundItems.Find(groundId)!=null && Vector3.Distance(Pose().Position,pickupOrigin)>100,
            "upstairs pickup failed "+Local()+" target "+high+" task "+w.Characters.Previous[id.Slot].Task);
        Console.WriteLine("PASS native pickup follows loose upstairs item, transfers to inventory once");
        var store=Make("882-gamedata.base",Pose().ToWorld(new(-320,16,340)),Pose().Rotation);
        Tick();
        var pantry=w.Machines.Find(store.Id)!.Storage!;
        Check(pantry.Add(items.Create("42334-changes_otto.mod")!),"food store setup");
        var race=RaceData.From(db.OfType(FcsRecordType.Race).First(x=>x.BaseName=="Greenlander"),db);
        walker.Race=race;
        walker.Medical=MedicalState.Create(race,40);
        walker.Medical.Hunger=1.8463724f;
        Check(store.Stowed && CrewFood.Near(w,new CharacterHot{Position=store.Position},store.Id) &&
            !CrewFood.Near(w,new CharacterHot{Position=store.Position+Vector3.UnitY*15},store.Id) &&
            !CrewFood.Near(w,new CharacterHot{Position=store.Position+Vector3.UnitX*50},store.Id),"moving store arrival");
        Order(ActionKind.Walk,new(0,420));
        Tick(10);
        Check(walker.Medical.Fed==0 && pantry.Items.Count==1,"ate across floors");
        for(int t=0;t<1600 && walker.Medical.Fed==0;t++) Tick();
        Check(walker.Medical.Fed>0 && pantry.Items.Count==0 && Vector3.Distance(Local(),new(-320,16,340))<35,
            $"meal failed at {Local()} hunger={walker.Medical.Hunger} fed={walker.Medical.Fed} bag={pantry.Items.Count} running={walker.Running?.Source}");
        Console.WriteLine("PASS hungry moving crew walks from upstairs via manual order to food store and consumes a native meal");
        // Leave the pantry and let the last serving cooldown expire.
        Order(ActionKind.Walk,new(0,420));
        Tick(240);
        Check(Vector3.Distance(Local(),new(-320,16,340))>100,"guard meal did not leave pantry");
        Check(pantry.Add(items.Create("42334-changes_otto.mod")!),"guard meal setup");
        walker.Medical.Fed=0;
        walker.Medical.Hunger=1.12f;
        var guardGoal=new RunningTask(CharacterTask.GoTo,TaskType.ProtectAllies,TaskSource.Goal,0,
            CharacterId.None,null,w.Tick-120);
        Check(Flight.GuardMeal(guardGoal,w.Tick,1.12f) &&
            !Flight.GuardMeal(guardGoal with {Source=TaskSource.Order},w.Tick,.8f) &&
            !Flight.GuardMeal(guardGoal with {Task=CharacterTask.Attack},w.Tick,.8f) &&
            !Flight.GuardMeal(guardGoal with {Tick=w.Tick},w.Tick,.8f) &&
            !Flight.GuardMeal(guardGoal,w.Tick,2.0f),"guard meal priorities");
        walker.Running=guardGoal;
        for(int i=0;i<600 && walker.Medical.Fed==0;i++) Tick();
        Check(walker.Medical.Fed>0 && pantry.Items.Count==0 && walker.Running==null,
            $"guard meal failed {walker.Medical.Fed} task={walker.Running} at={Local()}");
        walker.Running=null;
        Console.WriteLine("PASS hungry crew released from stale Protect allies gets food, orders and attacks excluded");
        var upper=cons.PlaceSites(w,[new(store.Record,Pose().ToWorld(high),Pose().Rotation,1,house.Id,new(18,18,18))],
            complete:true).Single()!;
        Tick();
        for(int k=0;nav.Busy && k<3000;k++) { Thread.Sleep(10); Tick(); }
        var reserve=w.Machines.Find(upper.Id)!.Storage!;
        Check(reserve.Add(items.Create("42334-changes_otto.mod")!),"upstairs stock");
        FixtureRegistry.CloseDoor(door);
        Tick(120);
        door.Lock!.Locked=true;
        Tick();
        walker.Jobs.Add(new(TaskType.OperateMachinery,upper.Id));
        walker.Running=new(CharacterTask.Operate,TaskType.OperateMachinery,TaskSource.Job,0,CharacterId.None,upper.Id,w.Tick);
        Tick(100);
        Check(walker.Jobs.Count==1 && walker.Running==null &&
            flight.DefersWork(id,upper.Id,TaskSource.Job,TaskType.OperateMachinery) &&
            !flight.DefersWork(id,upper.Id,TaskSource.Order,TaskType.OperateMachinery) &&
            !flight.DefersWork(id,store.Id,TaskSource.Job,TaskType.OperateMachinery),
            $"blocked job recovery {walker.Running?.Source} jobs={walker.Jobs.Count} local={Local()}");
        Console.WriteLine("PASS locked room job replanned then released, permanent job, other sites and direct orders retained");
        walker.Medical.Fed=0;
        walker.Medical.Hunger=.711841f;
        Tick(400);
        Check(walker.Medical.Fed==0 && reserve.Items.Count==1 && Local().Y<25,"ate through locked door");
        door.Lock.Locked=false;
        for(int t=0;t<1800 && walker.Medical.Fed==0;t++) Tick();
        Check(walker.Medical.Fed>0 && reserve.Items.Count==0 && Local().Y>90 &&
            !flight.DefersWork(id,upper.Id,TaskSource.Job,TaskType.OperateMachinery),
            $"upstairs meal after unlock at {Local()} hunger={walker.Medical.Hunger} fed={walker.Medical.Fed} items={reserve.Items.Count}");
        Console.WriteLine("PASS airborne crew cannot eat through locked door, retries and eats upstairs after unlock");
        // 0.7.6 log position. Face the door inboard and walk to a room
        // surface that extends twenty units past the flat deck.
        var side=new Vector3(380.5f,11.606f,-310);
        nav.Request([new(house.Id,house.Record,side,Quaternion.CreateFromAxisAngle(Vector3.UnitY,-MathF.PI/2),true,null,0)],3);
        for(int k=0;nav.Busy && k<3000;k++) { Thread.Sleep(10); nav.Poll(); }
        var edge=new Deck(Vector3.Zero,Quaternion.Identity);
        for(int floor=0;floor<=1;floor++)
        {
            Check(CabinNavigation.Pick(nav.Rooms,edge,side+new Vector3(80,500,0),-Vector3.UnitY,floor,out var hit,out _) &&
                hit.X>440 && nav.Supported(hit) && nav.Route(new(0,16,0),hit,new()),"overhanging room path");
        }
        Check(nav.Route(new(0,16,0),new(-690,100,100),new()),"room mesh lacks terrace stair");
        Console.WriteLine("PASS side Stationhouse with inward entrance, both floors over deck edge");
    }
}
