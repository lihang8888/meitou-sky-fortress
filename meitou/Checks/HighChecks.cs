// SPDX-License-Identifier: GPL-3.0-or-later
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Meitou.Data.Gameplay.Construction;
using Meitou.Game.Building;
using Meitou.Game.Host;
using Meitou.Data.World;
using Meitou.Simulation.Navigation;
using Meitou.Simulation;
using Meitou.Simulation.Carriers;
using Meitou.Simulation.Construction;
using SkyFortressLab;
using Meitou.Data;
using Meitou.Data.Gameplay;
using Meitou.Simulation.Items;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Movement;
using Meitou.Simulation.Production;
using Meitou.Modding;

// Exercise the installed client's actual GhostStand and FloorUnder. Isolate
// the pure pick: no client entry point, renderer, window or input device.
static class HighChecks
{
    const BindingFlags Any=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance|BindingFlags.Static;
    static void Check(bool ok,string reason)
    {
        if (!ok) throw new Exception(reason);
    }


    // The small construction world has no AI system to advance its order
    // queue. Use the host's own order lifecycle without issuing a new order.
    sealed class AdvanceOrders : ITickSystem
    {
        internal CharacterId? Actor;
        static readonly Type Orders=typeof(Meitou.Simulation.Player.PlayerOrders);
        static readonly MethodInfo Drop=Orders.GetMethod("DropEnded",Any)!;
        static readonly MethodInfo Start=Orders.GetMethod("StartFront",Any)!;
        public void Inputs(World w,IReadOnlyList<SimCommand> commands)
        {
            if (Actor is not { } who) return;
            var q=w.Characters.Cold(who.Slot)!.OrderQueue;
            if (q.Front==null) return;
            Drop.Invoke(null,[w,who.Slot]);
            if (q.Front is {Started:false}) Start.Invoke(null,[w,who.Slot]);
        }
    }
    static void Span()
    {
        List<HighDeck.Piece> parts=[];
        var sky=HighDeck.Empty;
        void Mount(int index,Vector3 at,Vector3 dir)
        {
            var kind=HighDeck.Types[index];
            var nodes=index==0 ? sky.Roots : sky.Levels.First(l=>l.Height==at.Y).Nodes;
            Check(nodes.Any(n=>n.Position==at && n.NodeType==kind.Node && Math.Abs(n.Yaw-HighDeck.Yaw(dir))<.001f),"span node "+at);
            parts.Add(new("mount"+parts.Count,kind,at,dir,true));
            sky=new([..parts],[],0);
        }
        foreach(int side in new[]{-1,1})
        {
            Mount(0,new(525*side,16,0),Vector3.UnitX*side);
            Mount(1,new(625*side,100,0),Vector3.UnitX*side);
            Mount(1,new(660*side,100,25),Vector3.UnitZ);
        }
        for(int i=0;i<10;i++) Mount(6,new(635-120*i,100,45),-Vector3.UnitX);
        Mount(5,new(-565,100,45),-Vector3.UnitX);
        Queue<Vector3> steps=new();
        Check(sky.Path(new(525,16,0),new(-525,16,0),0,steps) &&
            steps.Any(p=>Math.Abs(p.X)<10 && p.Y==100) && !sky.Rails.Any(r=>r.At==new Vector3(-630,100,45)),
            "continuous span path or join rail");
        Mount(7,new(660,100,85),Vector3.UnitZ);
        Mount(1,new(660,140,145),Vector3.UnitZ);
        Mount(1,new(635,140,180),-Vector3.UnitX);
        Mount(2,new(600,140,155),-Vector3.UnitZ);
        Check(sky.Struts.Count>0 && sky.Struts.All(b=>float.IsFinite(b.Pose.GetDeterminant()) &&
            b.Pose.GetDeterminant()>0 && b.Pose.Translation.Y<b.Y),"invalid support frame");
        Check(sky.Struts.Any(b=>b.Y==100 && Math.Abs(b.Pose.Translation.X)>600 &&
            Math.Abs(HighDeck.Envelope(b.Pose.Translation.X,b.Pose.Translation.Z)!.Value-b.Pose.Translation.Y-1)<.1f),
            "no envelope foot");
        var eye=new Vector3(600,400,55);
        var deck=new Deck(Vector3.Zero,Quaternion.Identity);
        Check(sky.Pick(deck,eye,-Vector3.UnitY,500,out var high,out _) && high.Y==140,"upper pick");
        DeckPlacement.Roof=100;
        Check(sky.Pick(deck,eye,-Vector3.UnitY,500,out var low,out _) && low.Y==100,"cutaway pick");
        DeckPlacement.Roof=HighDeck.Top;
        Check(sky.Path(high,low,0,steps) && steps.Contains(new(660,140,150)),"vertical shortcut");
        Console.WriteLine("PASS transverse camp span, automatic joint opening, stacked picks, no vertical shortcut");
    }

    public static void Run(GameDatabase db,Meitou.Content.GameInstall install)
    {
        Span();
        var old=new HighDeck([new("old",HighDeck.Legacy[0],new(525,16,0),Vector3.UnitX,true)],[],0);
        Check(old.Supports(new(660,100,0)) && old.Allows(new("",HighDeck.Types[1],new(660,100,25),Vector3.UnitZ,false)),
            "old landing lost its walk surface or sockets");
        var stacked=new HighDeck([..old.Built,new("top",HighDeck.Types[1],new(625,140,0),Vector3.UnitX,true)],[],0);
        Check(stacked.Struts.Count(s=>s.Y==140 && s.Pose.Translation.Y==99)==4,"missing lower deck braces");
        Console.WriteLine("PASS legacy landing and sockets, hull saddles, stacked posts and overhang frames");
        var constants=GameConstants.FromDatabase(db);
        var items=new ItemFactory(db,constants);
        var ground=new OpenGroundWalkability((_,_)=>3500);
        var flight=new Flight(Console.WriteLine);
        using var path=new PathService(ground,true);
        using var movement=new MovementSystem(path);
        var foreign=PlacementTown.Outpost(new(8500,1000),1000,false);
        var production=new ProductionSystem(db,constants,BodyOptions.Default,items,null);
        var construction=new ConstructionSystem(db,constants,BodyOptions.Default,items,[],"player");
        var orders=new AdvanceOrders();
        using var world=new World(new WorldSettings{Threads=1},ground,[movement,construction,production,orders,flight]);
        world.Player.Faction=1;
        world.Research.CompleteAll(db);
        void Tick(int ticks=1){while(ticks-->0)world.RunTick();}
        var who=world.Characters.Spawn(new CharacterHot{Position=new(1000,3500,1000),WalkSpeed=30,MaxSpeed=60,Health=100},
                new CharacterCold{IsPlayer=true,Faction=1},world.Tick);
        world.LastingIds.GetOrGive(who);
        var hull=construction.PlaceSites(world,[new(ShipTown.Hull,new(1000,3500,1000),
            Quaternion.CreateFromAxisAngle(Vector3.UnitY,.93f),BoundsSize:new(100,30,100))],complete:true).Single()!;
        Tick(3);
        var deck=new Deck(hull.Position,hull.Rotation);
        ShipView View()=>world.Snapshot.Extra<ShipView>()!;
        var method=DeckPlacement.Stand;
        var mode=RuntimeHelpers.GetUninitializedObject(method.DeclaringType!);
        var player=RuntimeHelpers.GetUninitializedObject(DeckPlacement.Player.FieldType);
        var session=RuntimeHelpers.GetUninitializedObject(typeof(WorldSession));
        typeof(WorldSession).GetProperty("World",Any)!.SetValue(session,world);
        DeckPlacement.Session.SetValue(player,session);
        DeckPlacement.Player.SetValue(mode,player);
        var host=RuntimeHelpers.GetUninitializedObject(method.GetParameters()[0].ParameterType);
        var shapes=new BuildingFootprints(install,db,null);
        // The collision reader looks under the game install. For a first build
        // without an installed hull, stand in just the horizontal deck face.
        var support=shapes.Wait(ShipTown.Hull) ?? new BuildingFootprint(
            [new(-440,-590),new(440,-590),new(440,536),new(-440,536)],15,16)
            {Triangles=[new(-440,16,-590),new(440,16,536),new(440,16,-590),
                        new(-440,16,-590),new(-440,16,536),new(440,16,536)]};
        IReadOnlyList<PlacedMesh> Parts(string record)=>WorldObjectLayout.Building(db,db.Find(record)!,
            "preview",Vector3.Zero,Quaternion.Identity,new BuildingState());
        var services=new PlacementServices {Ground=(_,_)=>3500,StaticAround=(_,_)=>[],
            Footprint=id=>id==ShipTown.Hull ? support : shapes.Wait(id),PartBounds=shapes.PartBounds,
            Refuse=q=>ShipTown.Refuse(new(q.Building,q.Position,q.Yaw,null,q.Floor,q.WallPiece){Carrier=q.Carrier})};
        void Service(string name,object value)=>host.GetType().GetProperty(name,Any)!.SetValue(host,value);
        Service("Placement",services);
        Service("Parts",(Func<string,IReadOnlyList<PlacedMesh>>)Parts);
        Service("PartsAtPosition",(Func<string,Vector3,IReadOnlyList<PlacedMesh>>)((record,_)=>Parts(record)));
        Service("Towns",(Func<IReadOnlyList<PlacementTown>>)(()=>[foreign]));
        Service("PlayerFactionId",(Func<string>)(()=>"player"));
        mode.GetType().GetField("BuildQueue",Any)!.SetValue(mode,new List<QueuedGhost>());

        var harmony=new Harmony("skyfortress.checks.camp");
        DeckPlacement.Install(harmony,Console.WriteLine);
        DeckSelection.Install(harmony);
        try
        {
            var nodes=new List<SnapTarget>();
            mode.GetType().GetField("_nodeTargets",Any)!.SetValue(mode,nodes);
            PlannedBuilding Snap(HighDeck.Kind k,Vector3 goal)
            {
                nodes.Clear();
                var data=construction.Data(k.Id)!;
                Check(data!=null && world.Research.IsUnlocked(k.Id),"locked "+k.Id);
                mode.GetType().GetMethod("AddFloorNodes",Any)!.Invoke(mode,[k.Node,new Vector2(hull.Position.X,hull.Position.Z),1400f]);
                Check(nodes.Count>0,"no mounts "+k.Name);
                var node=nodes.MinBy(n=>Vector3.DistanceSquared(n.Position,deck.ToWorld(goal)))!;
                var point=node.Position;
                var ray=(point+Vector3.UnitY*400,-Vector3.UnitY);
                mode.GetType().GetMethod("PlaceGhost",Any)!.Invoke(mode,[host,data,ray,point with {Y=3500}]);
                var ghost=(ITuple)mode.GetType().GetField("Ghost",Any)!.GetValue(mode)!;
                Check(ghost[2] is PlacementFailure.None && ghost[8] is true && ghost[0] is Vector3 q &&
                    Vector3.Distance(q,point)<.05f,$"{k.Name} target={deck.ToLocal(point)} actual={ghost[0]} failure={ghost[2]}");
                return new(k.Id,point,(Quaternion)ghost[1]!,BoundsSize:new(8,1,8));
            }
            BuildSite Add(int index,Vector3 at)
            {
                var plan=Snap(HighDeck.Types[index],at);
                Check(Vector3.Distance(plan.Position,deck.ToWorld(at))<.1f,"missing expected socket "+at);
                var site=construction.PlaceSites(world,[plan],complete:true).Single()!;
                Tick(3);
                Check(site?.Carried?.Carrier==Deck.Id && site.Stowed && View().Sky.Built.Any(b=>b.Id==site.Id),"not mounted "+plan.Record);
                return site!;
            }
            // Preview from the main deck with no published camp floors.
            var ghosts=(List<QueuedGhost>)mode.GetType().GetField("BuildQueue",Any)!.GetValue(mode)!;
            foreach(var (index,goal) in new (int,Vector3)[]{(0,new(525,16,0)),(1,new(625,100,0)),(7,new(660,100,25)),(1,new(660,140,85))})
            {
                var ghost=Snap(HighDeck.Types[index],goal);
                Check(Vector3.Distance(ghost.Position,deck.ToWorld(goal))<.1f,"first queue "+goal);
                ghosts.Add(new QueuedGhost(construction.Data(ghost.Record)!,ghost.Position,ghost.Rotation,0,null,null,false));
            }
            Check(View().Sky.Pieces.Length==0,"preview published a floor");
            ghosts.Clear();
            var root=Add(0,new(525,16,0));
            Check(!View().Sky.Supports(new(660,100,0)) && View().Sky.Levels.Single().Areas.Length==0,"stair has a phantom platform");
            Add(1,new(625,100,0));
            foreach(var k in HighDeck.Types.Skip(1)) Snap(k,new(660,100,25));
            foreach(int index in new[]{3,9})
            foreach(int x in new[]{630,660,690})
            {
                var point=new Vector3(x,100,25);
                var aligned=Snap(HighDeck.Types[index],point);
                Check(Vector3.Distance(aligned.Position,deck.ToWorld(point))<.1f,"missing flush offset "+point);
            }
            Console.WriteLine("PASS main deck to second tier as one ghost queue, left/centre/right alignment for both 12 m faces");
            var floor=Add(1,new(660,100,25));
            var stairs=Add(7,new(660,100,85));
            Add(1,new(660,140,145));
            var upper=Add(1,new(635,140,180));
            Check(!flight.MayRemove(world,root) && !flight.MayRemove(world,floor) && !flight.MayRemove(world,stairs),"orphaned child");
            var sky=View().Sky;
            var route=new Queue<Vector3>();
            var at=new Vector3(610,140,180);
            Check(sky.Path(new(525,16,0),at,0,route) && route.Contains(new(630,100,0)) &&
                route.Contains(new(660,140,150)),"high stair route "+string.Join(' ',route));
            Check(sky.Path(at,new(525,16,0),0,route),"downhill");
            Check(sky.Pick(deck,deck.ToWorld(at)+Vector3.UnitY*300,-Vector3.UnitY,500,out var hit,out _) &&
                Vector3.Distance(at,hit)<.1f,"rotated upper pick");
            var ui=player.GetType();
            var picking=DeckPlacement.Picking.GetValue(player)!;
            picking.GetType().GetProperty("GroundHidden",Any)!.SetValue(picking,true);
            ui.GetField("Width",Any)!.SetValue(player,200);
            ui.GetField("Height",Any)!.SetValue(player,200);
            var menu=host.GetType().GetProperty("Menu",Any)!.PropertyType;
            Service("Menu",Activator.CreateInstance(menu,[HighDeck.Types.Select(k=>construction.Data(k.Id)!).ToArray()])!);
            var build=ui.GetProperty("Build",Any)!.GetValue(player)!;
            build.GetType().GetField("Services",Any)!.SetValue(build,host);
            var selection=ui.GetProperty("BuildingSelection",Any)!.GetValue(player)!;
            string? Select(Vector3 point)
            {
                var aim=deck.ToWorld(point);
                var camera=Matrix4x4.CreateLookAt(aim+Vector3.UnitY*300,aim,Vector3.UnitZ);
                var projection=Matrix4x4.CreateOrthographic(100,100,1,1000);
                var pixel=new Vector2(100);
                void SetCamera()=>ui.GetField("ViewProjection",Any)!.SetValue(player,camera*projection);
                SetCamera();
                var ray=((Vector3,Vector3))ui.GetMethod("Ray",Any)!.Invoke(player,[pixel])!;
                if (ray.Item2.Y>0)
                {
                    projection=Matrix4x4.CreateOrthographic(100,100,1000,1);
                    SetCamera();
                }
                DeckSelection.Observe(View(),deck);
                var selected=selection.GetType().GetMethod("PickBuilding",Any)!.Invoke(selection,[pixel]);
                return selected?.GetType().GetProperty("SiteId",Any)!.GetValue(selected) as string;
            }
            Check(Select(new(580,58,0))==root.Id && Select(new(660,120,120))==stairs.Id &&
                Select(at)==upper.Id,"native ladder, tread or upper plate pick");
            DeckPlacement.Roof=100;
            Check(Select(at)==null && Select(new(660,100,60))==floor.Id,"hidden floor intercepted click");
            DeckPlacement.Roof=HighDeck.Top;
            Console.WriteLine("PASS native building selection from a ray through bare stairs and plate, cutaway respected");
            Console.WriteLine("PASS all high camp ghost types, upper levels, bidirectional steps, rotated hit, dependent demolition");
            world.Commands.Enqueue(new PilotCommand(ActionKind.Ramp,CharacterId.None){Tick=world.Tick});
            Tick(300);
            Tick();
            void Walk(Vector3 p)
            {
                world.Commands.Enqueue(new PilotCommand(ActionKind.Walk,who,new(p.X,p.Z)){CabinY=p.Y>16 ? p.Y : null,Tick=world.Tick});
                Tick(2000);
                Check(View().Crew==1 && Vector3.Distance(View().Roster.Single().Local,p)<1,"worker missed "+p+" at "+string.Join(' ',View().Roster));
            }
            Walk(at);
            Check(!flight.MayRemove(world,upper),"occupied platform demolition");
            using var save=new MemoryStream();
            flight.Write(save);
            save.Position=0;
            var loaded=new Flight(Console.WriteLine);
            using(var restored=new World(new WorldSettings{Threads=1},ground,[loaded]))
            {
                restored.Player.Faction=1;
                var passenger=restored.Characters.Spawn(new CharacterHot {Position=deck.ToWorld(at) with {Y=3500},
                    Health=100,WalkSpeed=30,MaxSpeed=60},new CharacterCold {IsPlayer=true,Faction=1},restored.Tick);
                Check(restored.LastingIds.GetOrGive(passenger)==world.LastingIds.GetOrGive(who),"high id mismatch");
                foreach(var s in world.Buildings.All)
                    restored.Buildings.Add(new BuildSite {Id=s.Id,Record=s.Record,Complete=true,Owner=1,Materials=[],
                        Position=s.Position,Rotation=s.Rotation,InNoTown=true});
                loaded.Read(save);
                restored.RunTick();restored.RunTick();
                Check(restored.Snapshot.Extra<ShipView>() is {Crew:1,Sky.Built.Length:6} rebuilt &&
                    Vector3.Distance(rebuilt.Roster.Single().Local,at)<.1f,"high save restoration");
            }
            Walk(new(0,16,40));
            Check(flight.MayRemove(world,upper),"empty platform removal");
            var queue=(List<QueuedGhost>)mode.GetType().GetField("BuildQueue",Any)!.GetValue(mode)!;
            PlannedBuilding Queue(int index,Vector3 goal)
            {
                var preview=Snap(HighDeck.Types[index],goal);
                Check(Vector3.Distance(deck.ToLocal(preview.Position),goal)<.1f,"queued snap "+goal+" actual "+deck.ToLocal(preview.Position));
                queue.Add(new QueuedGhost(construction.Data(preview.Record)!,preview.Position,preview.Rotation,0,null,null,false));
                return preview;
            }
            var extension=Queue(7,new(660,140,205));
            var landing=Queue(1,new(660,180,265));
            var next=Queue(1,new(660,180,325));
            var findQueued=mode.GetType().GetMethod("FindQueuedUnderRay",Any)!;
            var queuedRay=(deck.ToWorld(new(660,180,363))+Vector3.UnitY*300,-Vector3.UnitY);
            Check((int)findQueued.Invoke(mode,[queuedRay])! == 2,"queued outer panel pick");
            queue.RemoveAt(2);
            queue.RemoveAt(1);
            var undo=Snap(HighDeck.Types[1],new(660,180,325));
            Check(Vector3.Distance(undo.Position,next.Position)>1,"stale ghost after undo");
            queue.Clear();
            world.Commands.Enqueue(new PlaceBuildings([extension,landing]){Tick=world.Tick});
            Tick(3);
            var plan=world.Buildings.All.Single(s=>s.Record==extension.Record && !s.Complete);
            var apron=world.Buildings.All.Single(s=>s.Record==landing.Record && !s.Complete);
            Check(View().Sky.Pieces.Length==8 && View().Sky.Built.Length==6 &&
                !View().Sky.Supports(new(660,180,300)) && world.CarrierSpaces.OpenAt(landing.Position)==null &&
                !flight.CampReady(apron) && !flight.MayRemove(world,plan),"unfinished upper floor opened");
            var outer=Snap(HighDeck.Types[1],new(660,180,325));
            Check(Vector3.Distance(outer.Position,next.Position)<.1f,"no socket on confirmed blueprint");
            world.Commands.Enqueue(new PlaceBuildings([outer]){Tick=world.Tick});
            Tick(3);
            var last=world.Buildings.All.Single(s=>s.Record==landing.Record && !s.Complete && s!=apron);
            Check(last.Carried!=null && !flight.CampReady(last) && !flight.MayRemove(world,apron),"outer site not attached");
            Check(Select(new(660,180,360))==last.Id,"unfinished panel not selectable");
            world.Commands.Enqueue(new CancelSite(apron.Id){Tick=world.Tick});
            Tick(2);
            Check(world.Buildings.Find(apron.Id)!=null,"cancel left floating children");
            foreach(var task in new[]{plan,apron,last})
            {
                foreach(var m in task.Materials) m.Delivered=m.Required;
                task.Progress=task.Target-.001f;
            }
            world.Buildings.Touch();
            orders.Actor=who;
            world.Commands.Enqueue(new BuildOrder([who],last.Id){Tick=world.Tick});
            for(int t=0;t<3000 && !last.Complete;t++)
            {
                Tick();
                Check((!last.Complete || apron.Complete) && (!apron.Complete || plan.Complete),"built out of order");
            }
            Tick(4);
            orders.Actor=null;
            Check(last.Complete && View().Sky.Built.Length==9,"chain construction "+plan.Complete+" "+apron.Complete+" "+last.Complete+" at "+View().Roster.Single());
            Console.WriteLine("PASS queued and confirmed sockets, undo, no ghost floor, ordered three-stage construction");
            Walk(new(660,180,360));
            Walk(new(0,16,40));
            var endId=Select(new(660,180,360));
            Check(endId==last.Id,"finished panel not selectable");
            world.Commands.Enqueue(new ConfirmDismantle(endId!){Tick=world.Tick});
            Tick(4);
            Check(world.Buildings.Find(last.Id)==null && Select(new(660,180,360))==null,"dismantled panel still present");
            Console.WriteLine("PASS queued, unfinished and finished panel selection, native dismantle removes selected site");
            var tent=construction.Data("2614-Cannibals.mod")!;
            var centre=deck.ToWorld(new(660,100,64));
            var tentPlan=new PlacementQuery(tent,centre,deck.Rotation,PlacementCheck.YawOf(deck.Rotation),0,Parts(tent.Id),
                [],world.Snapshot.Characters,world.Snapshot.Buildings,[foreign],"player",services)
                {Carrier=Deck.Id,Surface=centre.Y};
            Console.WriteLine("Tent "+tent.Name+" scale="+tent.Scale+" hull="+string.Join(" ",(PlacementCheck.Hull(tentPlan) ?? []).Select(p=>deck.ToLocal(new(p.X,centre.Y,p.Y)))));
            var result=PlacementCheck.Evaluate(tentPlan,out var cause);
            Check(result==PlacementFailure.None,"tent across join: "+result+" "+cause);
            var camp=construction.PlaceSites(world,[new(tent.Id,centre,deck.Rotation,BoundsSize:new(56,52,84))],complete:true).Single()!;
            Tick(4);
            Check(camp?.Carried?.Carrier==Deck.Id,"tent fell to ground");
            var tentHit=Select(new(660,100,64));
            Check(tentHit==camp!.Id,"panel took click from tent "+tentHit+" expected "+camp.Id);
            BuildSite Fixture(string record,Vector3 pos,float yaw=0)
            {
                var r=deck.Rotation*Quaternion.CreateFromAxisAngle(Vector3.UnitY,yaw);
                return construction.PlaceSites(world,[new(record,deck.ToWorld(pos),r)],complete:true).Single()!;
            }
            var legacy=Fixture(HighDeck.Legacy[0].Id,new(525,16,-120),MathF.PI/2);
            var stern=Fixture(Deck.Stair,new(250,16,-584));
            var side=Fixture(Hold.Ladder,new(-540,16,65));
            var tap=Fixture(ShipTown.Tap,new(-80,16,240));
            Tick(4);
            Check(Select(new(660,100,-120))==legacy.Id && Select(new(580,58,-120))==legacy.Id,"legacy ascent or pad");
            Check(Select(new(660,100,-120))==legacy.Id && Select(new(580,58,-120))==legacy.Id,"legacy ascent or pad");
            foreach(var pos in new Vector3[]{new(250,-16,-693),new(540,-16,0),new(-80,20,240)})
            {
                var ray=(deck.ToWorld(pos)+Vector3.UnitY*300,-Vector3.UnitY);
                var found=DeckSelection.Nearest(world.Snapshot,deck,View().Sky,ray,null,false,false);
                var hidden=ui.GetMethod("ObscuredOwn",Any)!.Invoke(player,[ray,found?.T ?? 300f]);
                Console.WriteLine($"test {pos} hit={found?.Site.Record} hidden={hidden} native={Select(pos)}");
            }
            Check(Select(new(250,-16,-693))==stern.Id,"stern lower treads");
            Check(Select(new(-540,-16,0))==side.Id,"side ladder treads");
            Check(Select(new(-80,20,240))==tap.Id,"deck tap");
            Check(DeckSelection.Hit(HighDeck.Types[4].Id,new(55,120,119),-Vector3.UnitY,true)==null &&
                DeckSelection.Hit(HighDeck.Types[7].Id,new(0,100,87),-Vector3.UnitY,true)==null &&
                DeckSelection.Hit(HighDeck.Types[8].Id,new(-10,120,65),Vector3.Normalize(new Vector3(.125f,-1,0)),true)>0,
                "clipped corners, bare stair overhang or oblique tread pick");
            Console.WriteLine("PASS tent wins over floor, legacy ascent, stern and side treads, terminal, oblique ray and empty corners");
            Walk(at);
            void Send(ActionKind a,Vector2 v=default)
            {
                world.Commands.Enqueue(new PilotCommand(a,who,v){Tick=world.Tick});Tick(240);
            }
            Send(ActionKind.Ramp);
            Send(ActionKind.Takeoff);
            Send(ActionKind.Go,new(4400,3000));
            var moved=new Deck(hull.Position,hull.Rotation);
            Check(Vector3.Distance(deck.Position,moved.Position)>50 && Vector3.Distance(moved.ToWorld(at),
                world.Characters.Previous[who.Slot].Position)<1 && Vector3.Distance(moved.ToWorld(new(660,100,64)),
                camp!.Position)<1,"moving camp");
            Console.WriteLine("PASS engineer built third level from lower lip, cross-seam tent and moving camp");
            Console.WriteLine("PASS ground to upper camp and back, occupant protection and reading an occupied high deck save");
        }
        finally {harmony.UnpatchAll(harmony.Id);}
    }
}
