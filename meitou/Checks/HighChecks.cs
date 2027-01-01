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

    static void Frame()
    {
        Check(HighDeck.Bow+HighDeck.Stern==2*HighDeck.OuterEdge && HighDeck.OuterEdge>=794 &&
            HighDeck.Bow>=720 && HighDeck.Stern>=866,"square does not enclose hull and gas bags");
        var path=new Queue<Vector3>();
        foreach(int side in new[]{-1,1})
        foreach(int end in new[]{-1,1})
        {
            var across=Vector3.UnitX*side;
            var along=Vector3.UnitZ*end;
            int limit=end>0 ? HighDeck.Bow : HighDeck.Stern;
            HighDeck.Piece P(int k,int x,int z,Vector3 dir,int y=140)=>
                new($"{k}.{x}.{z}",HighDeck.Types[k],new(x*side,y,z*end),dir,true);
            var a=P(3,660,-35,along);
            var b=P(3,660,85,along);
            var left=P(9,715,30,across);
            var right=P(9,715,150,across);
            var sky=new HighDeck([a,b,left],[],0);
            Check(sky.Allows(right) && sky.CanAppend(right,[a,b,left]),"missing second wide socket");
            var half=P(1,715,120,across);
            var fill=P(1,715,180,across);
            var partial=new HighDeck([a,b,left,half],[],0);
            Check(partial.Allows(fill) && !partial.Allows(right),"fill next to small or overlap");
            var corner=P(3,750,limit-125,along,300);
            var approach=P(3,750,limit-245,along,300);
            var near=new HighDeck([approach],[],0);
            Check(corner.Clear(0) && near.Allows(corner) && near.CanAppend(corner,[approach]),"corner not buildable");
            Check(!(corner with {At=corner.At+across}).Clear(0) &&
                !(corner with {At=corner.At+along}).Clear(0),"platform escapes frame");
            var full=new HighDeck([approach,corner],[],0);
            var p=corner.Centre+along*54+across*54;
            var pose=new Deck(new(900,3500,-530),Quaternion.CreateFromAxisAngle(Vector3.UnitY,.93f));
            Check(full.Upper(p) && full.Pick(pose,pose.ToWorld(p)+Vector3.UnitY*50,-Vector3.UnitY,100,out var picked,out _) &&
                Vector3.Distance(p,picked)<.1f && full.Path(approach.Centre,p,0,path),"corner selection or route");
            Check(!full.Upper(p+across*10) && !full.Upper(p+along*10),"walk beyond edge");
            Check(HighDeck.SearchRadius>new Vector2(HighDeck.OuterEdge,limit).Length(),"node query radius");
            using var data=new MemoryStream();
            using(var writer=new BinaryWriter(data,System.Text.Encoding.UTF8,true))
            {
                writer.Write(2);
                foreach(var (id,record,at) in new[]{("panel",corner.Kind.Id,corner.At),("seat","5359-furniture_otto.mod",p)})
                {
                    writer.Write(id); writer.Write(record);
                    foreach(float v in new[]{at.X,at.Y,at.Z,0,0,0,1,8,8}) writer.Write(v);
                }
            }
            data.Position=0;
            using var reader=new BinaryReader(data);
            new ShipTown(null).Read(reader);
            Check(HighDeck.SavedPosition(p) && !HighDeck.SavedPosition(p+along*10),"corner save validation");
        }
        // One uninterrupted 12 m strip right against the ship's beam.
        // The last 6 m are filled with the wide platform facing forward.
        foreach(int sign in new[]{-1,1})
        {
            List<HighDeck.Piece> row=[];
            for(int edge=-HighDeck.Stern;edge<HighDeck.Bow;edge+=120)
            {
                int kind=edge+120<=HighDeck.Bow ? 3 : 9;
                var panel=new HighDeck.Piece("row"+edge,HighDeck.Types[kind],
                    new(sign*750,140,edge-HighDeck.Inset),Vector3.UnitZ,true);
                Check(panel.Clear(0) && (row.Count==0 || row[^1].Joins(panel)) &&
                    !row.Any(panel.Overlaps),"seam at "+edge);
                row.Add(panel);
            }
            var strip=new HighDeck([..row],[],0);
            Check(strip.Path(new(sign*805,140,-865),new(sign*805,140,745),0,path),"outer edge end to end");
        }
        Console.WriteLine("PASS all four high camp corners, flush wide and split infill, overlap, outer edges, path, pick and save");
    }

    static void SpanVariants()
    {
        Check(SpanKit.All.Select(k=>k.Id).Distinct().Count()==40,"span IDs");
        foreach(var axis in new[]{Vector3.UnitX,-Vector3.UnitX,Vector3.UnitZ,-Vector3.UnitZ})
        foreach(var kind in SpanKit.All)
        {
            var at=new Vector3(0,140,0);
            var link=new HighDeck.Piece("span",kind,at-axis*5,axis,true);
            var first=new HighDeck.Piece("a",HighDeck.Types[12],at-axis*35,axis,true);
            var last=new HighDeck.Piece("b",HighDeck.Types[12],link.Lip-axis*5,axis,true);
            var sky=new HighDeck([first,last],[],0);
            Check(sky.Allows(link) && SpanKit.Suggest(sky,link)==kind && SpanKit.Aim(link,link.Lip,SpanKit.All[0])==kind,
                "bad span fit "+kind);
            var route=new Queue<Vector3>();
            Check(!sky.Path(first.Centre,last.Centre,0,route),"unbuilt bridge crossed");
            var built=new HighDeck([first,last,link],[],0);
            var mid=(link.Foot+link.Lip)*.5f;
            Check(built.Supports(mid) && !built.Supports(mid+link.Side*16) && built.Path(first.Centre,last.Centre,0,route) &&
                route.Contains(link.Lip) && built.Path(last.Centre,first.Centre,0,route) &&
                !built.Rails.Any(r=>r.At==link.Lip || r.At==link.Foot),"span open ends "+kind);
            var eye=new Vector3(kind.Shift*.5f,30,5+kind.Run*.5f);
            Check(DeckSelection.Hit(kind.Id,eye,-Vector3.UnitY,true)>0 &&
                DeckSelection.Hit(kind.Id,eye+Vector3.UnitX*17,-Vector3.UnitY,true)==null &&
                DeckSelection.Hit(kind.Id,eye+Vector3.UnitX*14,-Vector3.UnitY,true)<21,"span rail picking "+kind);
            Check(link.Overlaps(link) && !link.Overlaps(link with {At=link.At+link.Side*30}) &&
                link.Overlaps(link with {At=link.At+link.Side*29}),"skew clearance "+kind);
            Check(!link.Clear(3) || link.Clear(0),"terrace mask");
        }
        var edge=new HighDeck.Piece("edge",SpanKit.All[4],new(780,140,0),Vector3.UnitZ,true);
        Check(!edge.FitsFrame(),"shifted end outside square");
        Console.WriteLine("PASS all 40 span shapes x 4 bearings: auto fit, aim, guard, clearance, routes and rail picking");
    }

    static void JoinsAndTurns()
    {
        var x=Vector3.UnitX;
        var z=Vector3.UnitZ;
        HighDeck.Piece P(int k,int a,int y,int b,Vector3 dir)=>
            new($"{k}.{a}.{y}.{b}",HighDeck.Types[k],new(a,y,b),dir,true);
        Queue<Vector3> route=new();
        HighDeck.Piece[] row=[P(0,525,16,-120,x),P(1,625,100,-120,x),P(7,660,100,-95,z),
            P(3,660,140,-35,z),P(3,660,140,85,z),P(9,715,140,30,x),P(9,660,140,205,z)];
        foreach(int offset in new[]{210,150})
        {
            var part=P(9,715,140,offset,x);
            // Keep the existing small panel only when it does not overlap the extension.
            HighDeck.Piece[] before=offset==210 ? [..row,P(1,715,140,120,x)] : row;
            var site=new HighDeck([..before,part with {Complete=false}],[],0);
            var done=new HighDeck([..before,part],[],0);
            var undo=new HighDeck(before,[],0);
            Check(undo.Allows(part) && site.Rails.SequenceEqual(undo.Rails),"blueprint changed perimeter");
            for(int i=-45;i<=45;i+=30)
            {
                var join=new Vector3(720,140,offset+i);
                Check(site.Rails.Any(r=>r.At==join) && !done.Rails.Any(r=>r.At==join) &&
                    done.Rails.Any(r=>r.At==join+x*60) && done.Path(join-x*20,join+x*40,0,route),"wide seam "+join);
            }
            Check(done.Rails.Select(r=>r.Key).Distinct().Count()==done.Rails.Count,"duplicate rail identity");
        }
        var a=P(1,625,140,0,x);
        var b=P(1,685,140,15,x);
        var staggered=new HighDeck([a,b],[],0);
        Check(staggered.Rails.Count(r=>r.At.X==690 && r.Scale==.5f)==2 &&
            staggered.Path(a.Centre,b.Centre,0,route) && staggered.Path(b.Centre,a.Centre,0,route),"half-tile seam");
        foreach(int sign in new[]{1,-1})
        foreach(int h in new[]{40,80})
        {
            var dir=sign*x;
            int run=h*3/2,level=100+h;
            var start=P(1,595,100,0,x);
            var up=P(h==40?7:8,630,100,25,z);
            var corner=P(12,630,level,25+run,z);
            var down=P(h==40?10:11,630+sign*10,level,45+run,dir);
            var end=P(1,630+sign*(10+run),100,45+run,dir);
            var sky=new HighDeck([start,up,corner,end],[],0);
            Check(sky.Allows(down) && !sky.Path(start.Centre,end.Centre,0,route),"turn preview");
            sky=new([start,up,corner,end,down],[],0);
            Check(sky.Path(start.Centre,end.Centre,0,route) && route.Contains(down.Lip) &&
                sky.Path(end.Centre,start.Centre,0,route) && route.Contains(down.Foot) &&
                !sky.Rails.Any(r=>r.At==down.Foot || r.At==down.Lip || r.At==up.Lip) &&
                !sky.Levels.Single(l=>l.Height==100).Nodes.Any(n=>n.NodeType is 100438 or 100440) &&
                down.Overlaps(down) && !down.Clear(3) && down.Clear(0),"descent "+down);
            Check(DeckSelection.Hit(down.Kind.Id,new(0,100,5+run/2),-Vector3.UnitY,true)>100,"select down stair");
        }
        Console.WriteLine("PASS wide rail replacement, staggered seams, left/right turns and both descents back to existing floor");
    }

    static void FurnishedCamp()
    {
        // Two workers left among a tight ring of floor cushions after construction.
        HighDeck.Piece P(int kind,int x,int y,int z,bool right=false)=>
            new("part"+x+"_"+z,HighDeck.Types[kind],new(x,y,z),right ? Vector3.UnitX : Vector3.UnitZ,true);
        HighDeck.Piece[] pieces=[P(0,525,16,-120,true),P(1,625,100,-120,true),P(7,660,100,-95),
            P(3,660,140,-35),P(3,660,140,85),P(9,660,140,205)];
        var obstacles=new List<HighDeck.Obstacle>();
        void Furniture(string record,int x,int z)
        {
            if (HighDeck.BlocksWalk(record)) obstacles.Add(new(new(x,140,z),Quaternion.Identity,new(8)));
        }
        Furniture("3460-otto.mod",642,176);
        Furniture("other-mod",663,207);
        for(int x=635;x<710;x+=15)
        for(int z=190;z<=250;z+=15) Furniture("5359-furniture_otto.mod",x,z);
        Furniture("16851-gamedata.base",665,222);
        var camp=new HighDeck(pieces,[..obstacles],0);
        Check(camp.Obstacles.Length==2,"camp solid furniture");
        Queue<Vector3> path=new();
        foreach(var from in new Vector3[]{new(670,140,230),new(684,140,218)})
        {
            Check(camp.Path(from,new(692,140,236),27,path),"camp work point");
            Check(camp.Path(from,new(525,16,-120),0,path) && path.Contains(new(660,140,-30)) &&
                path.All(p=>p.Y!=140 || Math.Abs(p.X-642)>10 || Math.Abs(p.Z-176)>10),"camp exit past bed");
        }
        Console.WriteLine("PASS furnished high camp seating, solid bed, exit by both stairs");
    }

    public static void Run(GameDatabase db,Meitou.Content.GameInstall install)
    {
        Span();
        Frame();
        FurnishedCamp();
        JoinsAndTurns();
        SpanVariants();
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
            // Native placement on a rotated hull. The second 12 m panel
            // crosses the former z=190 cutoff. Undo the wide ghost and fill
            // the very same span with two small panels, without confirming.
            foreach(int sign in new[]{-1,1})
            {
                void Project(int k,int x,int z,int y=100)
                {
                    var at=new Vector3(sign*x,y,z);
                    var plan=Snap(HighDeck.Types[k],at);
                    Check(Vector3.Distance(plan.Position,deck.ToWorld(at))<.1f,"side queue "+at);
                    ghosts.Add(new QueuedGhost(construction.Data(plan.Record)!,plan.Position,plan.Rotation,0,null,null,false));
                }
                Project(0,525,0,16);
                Project(1,625,0);
                foreach(int height in new[]{40,80})
                {
                    int run=height*3/2;
                    Project(height==40 ? 7 : 8,660,25);
                    Project(12,660,25+run,100+height);
                    Project(height==40 ? 10 : 11,650,45+run,100+height);
                    Project(12,650-run,45+run);
                    ghosts.RemoveRange(2,4);
                }
                Project(3,660,25);
                Project(3,660,145);
                Project(9,715,90);
                Project(9,715,210);
                ghosts.RemoveAt(ghosts.Count-1);
                Project(1,715,180);
                Project(1,715,240);
                ghosts.Clear();
            }
            Console.WriteLine("PASS rotated native queue both sides, two large floors, wide extensions, undo and split fill");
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
            foreach(var k in HighDeck.Types.Skip(1).Where(k=>k.Rise>=0)) Snap(k,new(660,100,25));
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
            Check(flight.MayRemove(world,root) && flight.MayRemove(world,floor) && flight.MayRemove(world,stairs),"neighbours locked removal");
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
            Service("Menu",Activator.CreateInstance(menu,[HighDeck.Catalog.Select(k=>construction.Data(k.Id)!).ToArray()])!);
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
            Console.WriteLine("PASS all high camp ghost types, upper levels, bidirectional steps, rotated hit, independent demolition");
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
            void Remove(BuildSite site)
            {
                world.Commands.Enqueue(new ConfirmDismantle(site.Id){Tick=world.Tick});
                Tick(4);
                Check(world.Buildings.Find(site.Id)==null && !View().Sky.Pieces.Any(p=>p.Id==site.Id),
                    "local dismantle failed "+site.Record);
            }
            var keptSeat=Fixture("5359-furniture_otto.mod",new(677,140,178));
            Tick(4);
            Remove(stairs);
            Check(world.Buildings.Find(upper.Id)==upper && world.Buildings.Find(keptSeat.Id)==keptSeat &&
                View().Sky.Supports(at) && !View().Sky.Path(at,new(525,16,0),0,route) &&
                View().Sky.Rails.Any(r=>r.At==new Vector3(645,140,150)) &&
                View().Sky.Rails.Any(r=>r.At==new Vector3(645,100,90)) &&
                Vector3.Distance(View().Roster.Single().Local,at)<1,"isolated upper floor or rail");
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
                Check(restored.Snapshot.Extra<ShipView>() is {Crew:1,Sky.Built.Length:5} rebuilt && rebuilt.Sky.Supports(at) &&
                    !rebuilt.Sky.Path(at,new(525,16,0),0,route) &&
                    Vector3.Distance(rebuilt.Roster.Single().Local,at)<.1f,"high save restoration");
            }
            stairs=Add(7,new(660,100,85));
            Walk(new(0,16,40));
            Remove(floor);
            Check(world.Buildings.Find(stairs.Id)==stairs && world.Buildings.Find(keptSeat.Id)==keptSeat &&
                !View().Sky.Path(at,new(525,16,0),0,route),"lower panel removal cascaded");
            floor=Add(1,new(660,100,25));
            Remove(root);
            Check(View().Sky.Gates.Length==0 && View().Sky.Built.Length==5 && View().Sky.Supports(at),"root teardown cascaded");
            root=Add(0,new(525,16,0));
            Check(View().Sky.Path(at,new(525,16,0),0,route),"replacement root disconnected");
            Remove(stairs);
            var reverse=Snap(HighDeck.Types[10],new(660,140,155));
            world.Commands.Enqueue(new PlaceBuildings([reverse]){Tick=world.Tick});
            Tick(4);
            var repair=world.Buildings.All.Single(b=>b.Record==reverse.Record && !b.Complete);
            Check(View().Sky.WorkSpots[repair.Id].Y==100,"repair work point stranded on upper floor");
            foreach(var m in repair.Materials) m.Delivered=m.Required;
            repair.Progress=repair.Target-.001f;
            world.Buildings.Touch();
            orders.Actor=who;
            world.Commands.Enqueue(new BuildOrder([who],repair.Id){Tick=world.Tick});
            for(int t=0;t<3000 && !repair.Complete;t++) Tick();
            Tick(4);
            orders.Actor=null;
            Check(repair.Complete && View().Sky.Path(at,new(525,16,0),0,route) &&
                world.Buildings.Find(keptSeat.Id)==keptSeat,"reverse repair failed "+View().Roster.Single());
            Walk(at);
            Walk(new(0,16,40));
            Console.WriteLine("PASS middle stair, floor and gate removed independently, isolated occupied upper save, reverse repair from below");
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
                !flight.CampReady(apron) && flight.MayRemove(world,plan),"unfinished upper floor opened");
            var outer=Snap(HighDeck.Types[1],new(660,180,325));
            Check(Vector3.Distance(outer.Position,next.Position)<.1f,"no socket on confirmed blueprint");
            world.Commands.Enqueue(new PlaceBuildings([outer]){Tick=world.Tick});
            Tick(3);
            var last=world.Buildings.All.Single(s=>s.Record==landing.Record && !s.Complete && s!=apron);
            Check(last.Carried!=null && !flight.CampReady(last) && flight.MayRemove(world,apron),"outer site not attached");
            Check(Select(new(660,180,360))==last.Id,"unfinished panel not selectable");
            world.Commands.Enqueue(new CancelSite(apron.Id){Tick=world.Tick});
            Tick(2);
            Check(world.Buildings.Find(apron.Id)==null && world.Buildings.Find(last.Id)==last &&
                world.Buildings.Find(plan.Id)==plan && !flight.CampReady(last),"cancel affected neighbour plans");
            world.Commands.Enqueue(new PlaceBuildings([landing]){Tick=world.Tick});
            Tick(3);
            apron=world.Buildings.All.Single(s=>s.Record==landing.Record && !s.Complete && s!=last);
            Console.WriteLine("PASS cancelled and replaced only the middle blueprint");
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
            Check(!View().Sky.Rails.Any(r=>r.At==new Vector3(645,180,330)) &&
                View().Sky.Rails.Any(r=>r.At==new Vector3(645,180,390)),"finished rail not moved");
            Walk(new(660,180,360));
            Walk(new(0,16,40));
            var endId=Select(new(660,180,360));
            Check(endId==last.Id,"finished panel not selectable");
            world.Commands.Enqueue(new ConfirmDismantle(endId!){Tick=world.Tick});
            Tick(4);
            Check(View().Sky.Rails.Any(r=>r.At==new Vector3(645,180,330)) &&
                !View().Sky.Rails.Any(r=>r.At==new Vector3(645,180,390)),"dismantled rail not restored");
            Check(world.Buildings.Find(last.Id)==null && Select(new(660,180,360))==null,"dismantled panel still present");
            Console.WriteLine("PASS queued, unfinished and finished panel selection, native dismantle removes selected site");
            var bend=Queue(12,new(645,180,325));
            var descend=Queue(11,new(635,180,345));
            var exit=Queue(12,new(515,100,345));
            queue.Clear();
            world.Commands.Enqueue(new PlaceBuildings([bend,descend,exit]){Tick=world.Tick});
            Tick(4);
            var jobs=world.Buildings.All.Where(s=>!s.Complete && HighDeck.TypeOf(s.Record)!=null).ToArray();
            Check(jobs.Length==3,"descending queue incomplete");
            foreach(var job in jobs)
            {
                foreach(var m in job.Materials) m.Delivered=m.Required;
                job.Progress=job.Target-.001f;
            }
            var destination=jobs.Single(s=>Vector3.Distance(s.Position,exit.Position)<.1f);
            world.Buildings.Touch();
            orders.Actor=who;
            world.Commands.Enqueue(new BuildOrder([who],destination.Id){Tick=world.Tick});
            for(int t=0;t<3000 && !destination.Complete;t++) Tick();
            Tick(4);
            orders.Actor=null;
            Check(jobs.All(s=>s.Complete) && View().Sky.Supports(new(495,100,345)) &&
                Select(new(570,140,345))==jobs.Single(s=>s.Record==descend.Record).Id,"descending construction or selection");
            DeckPlacement.Roof=100;
            Check(Select(new(570,140,345))==null && Select(new(495,100,345))==destination.Id,"hidden descending stair");
            DeckPlacement.Roof=HighDeck.Top;
            Walk(new(495,100,345));
            Walk(new(0,16,40));
            Console.WriteLine("PASS engineer turned, built 8m down and back onto a landing, selected slope and walked both ways");
            var downSite=jobs.Single(s=>s.Record==descend.Record);
            var bendSite=jobs.Single(s=>s!=downSite && s!=destination);
            Check(flight.MayRemove(world,downSite) && flight.MayRemove(world,bendSite),"descending branch locked");
            foreach(var part in new[]{destination,downSite,bendSite})
            {
                var materials=world.GroundItems.All.Where(g=>flight.Carries(g.Id)).ToArray();
                world.Commands.Enqueue(new ConfirmDismantle(part.Id){Tick=world.Tick});
                Tick(4);
                Check(world.Buildings.Find(part.Id)==null && !View().Sky.Pieces.Any(p=>p.Id==part.Id),
                    "blocked return dismantle "+part.Record);
                Check(materials.All(g=>ReferenceEquals(world.GroundItems.Find(g.Id)?.Item,g.Item)) &&
                    world.GroundItems.All.Where(g=>flight.Carries(g.Id)).All(g=>{
                        var p=deck.ToLocal(g.Position);
                        return View().Sky.Upper(p) || (Math.Abs(p.Y-16)<.1f && Deck.Inside(p.X,p.Z));
                    }),"lost or floating dismantle refund "+part.Record);
            }
            Check(View().Sky.Rails.Any(r=>r.At==new Vector3(645,180,330)),"turn teardown did not restore edge");
            Console.WriteLine("PASS descending landing, long stair and corner dismantled in reverse, original rail restored");
            // Replay the three specific rejected dismantles on the 0.22.21 hull.
            var actualGate=Add(0,new(525,16,-120));
            var actualFloor=Add(1,new(625,100,-120));
            var actualStair=Add(7,new(660,100,-95));
            var actualTop=Add(3,new(660,140,-35));
            var access=new Vector3(525,16,-120);
            var topPoint=new Vector3(660,140,30);
            Check(View().Sky.Path(access,topPoint,0,route),"logged layout initially disconnected");
            Remove(actualFloor);
            Check(world.Buildings.Find(actualGate.Id)==actualGate && world.Buildings.Find(actualStair.Id)==actualStair &&
                world.Buildings.Find(actualTop.Id)==actualTop && !View().Sky.Path(access,topPoint,0,route),"logged floor");
            Remove(actualStair);
            Remove(actualGate);
            Check(View().Sky.Supports(topPoint) && world.Buildings.Find(actualTop.Id)==actualTop,"lost independent upper");
            actualGate=Add(0,access);
            var turnPad=Add(12,new(625,100,-120));
            var offsetStair=Add(7,new(645,100,-110));
            var socket=new Vector3(645,140,-50);
            Check(!View().Sky.Path(access,topPoint,0,route),"walked across an empty 1.5m gap");
            var modeType=mode.GetType();
            foreach(var field in new[]{"_undoStack","_redoStack","_ghostBoxes"})
            {
                var member=modeType.GetField(field,Any)!;
                member.SetValue(mode,Activator.CreateInstance(member.FieldType));
            }
            modeType.GetField("Active",Any)!.SetValue(mode,true);
            modeType.GetField("Services",Any)!.SetValue(mode,host);
            var click=modeType.GetMethod("BuildClick",Any)!;
            void Pin()
            {
                var anchor=Snap(SpanKit.All[0],socket);
                Check(Vector3.Distance(deck.ToLocal(anchor.Position),socket)<.1f,"missed stair socket");
                Check(click.Invoke(mode,null) is true && queue.Count==0,"first click placed a site");
            }
            void Aim(Vector3 local,HighDeck.Kind expected)
            {
                var point=deck.ToWorld(local);
                var ray=(point+Vector3.UnitY*400,-Vector3.UnitY);
                modeType.GetMethod("PlaceGhost",Any)!.Invoke(mode,[host,construction.Data(SpanKit.First+"-SkyFortressLab.mod")!,ray,point with {Y=3500}]);
                var g=(ITuple)modeType.GetField("Ghost",Any)!.GetValue(mode)!;
                Check(g[2] is PlacementFailure.None && g[8] is true && g[0] is Vector3 a &&
                    Vector3.Distance(deck.ToLocal(a),socket)<.1f && g[3] is BuildingBuildData data && data.Id==expected.Id,
                    $"span preview {expected.Name} got {((BuildingBuildData)g[3]!).Name} at {g[0]} result {g[2]}");
            }
            Pin();
            Aim(new(660,140,-30),SpanKit.All[2]);
            Check(modeType.GetMethod("BuildDiscard",Any)!.Invoke(mode,null) is true && queue.Count==0,"cancel bridge pin");
            Pin();
            Aim(socket,SpanKit.All[0]);
            Check(click.Invoke(mode,null) is true && queue.Count==1,"native span queue count");
            var link=queue.Single();
            var middle=new Vector3(645,140,-37.5f);
            var spanRay=(deck.ToWorld(middle)+Vector3.UnitY*300,-Vector3.UnitY);
            Check((int)findQueued.Invoke(mode,[spanRay])! == 0,"short bridge blueprint pick");
            queue.Clear();
            modeType.GetField("Active",Any)!.SetValue(mode,false);
            var spanPlan=new PlannedBuilding(link.Building.Id,link.Position,link.Rotation,BoundsSize:new(8,1,8));
            world.Commands.Enqueue(new PlaceBuildings([spanPlan]){Tick=world.Tick});
            Tick(3);
            var spanSite=world.Buildings.All.Single(s=>s.Record==link.Building.Id);
            Check(!spanSite.Complete && !View().Sky.Supports(middle) && Select(middle)==spanSite.Id,"span ghost supplied floor or failed pick");
            foreach(var m in spanSite.Materials) m.Delivered=m.Required;
            spanSite.Progress=spanSite.Target-.001f;
            world.Buildings.Touch();
            orders.Actor=who;
            world.Commands.Enqueue(new BuildOrder([who],spanSite.Id){Tick=world.Tick});
            for(int t=0;t<3000 && !spanSite.Complete;t++) Tick();
            Tick(4);
            orders.Actor=null;
            Check(spanSite.Complete && View().Sky.Path(access,topPoint,0,route) &&
                !View().Sky.Rails.Any(r=>r.At==new Vector3(645,140,-30)),"short gap did not join");
            Walk(topPoint);
            Walk(new(0,16,40));
            Check(Select(middle)==spanSite.Id,"short bridge taken by stair or floor");
            Remove(spanSite);
            Check(!View().Sky.Path(access,topPoint,0,route) && View().Sky.Rails.Any(r=>r.At==new Vector3(645,140,-30)) &&
                world.Buildings.Find(actualTop.Id)==actualTop && world.Buildings.Find(offsetStair.Id)==offsetStair,"bridge teardown affected sides");
            Remove(offsetStair);
            Remove(turnPad);
            Console.WriteLine("PASS saved 1.5m gap, native two clicks, skew preview, cancel, engineer, both directions, single dismantle and guard");
            actualFloor=Add(1,new(625,100,-120));
            actualStair=Add(7,new(660,100,-95));
            Check(View().Sky.Path(access,topPoint,0,route),"could not rebuild under saved floor");
            Remove(actualTop);
            Check(world.Buildings.Find(actualStair.Id)==actualStair && world.Buildings.Find(actualFloor.Id)==actualFloor &&
                world.Buildings.Find(actualGate.Id)==actualGate,"upper removal affected lower levels");
            Remove(actualGate);
            Remove(actualStair);
            Remove(actualFloor);
            Console.WriteLine("PASS logged deck positions: floor first, then stair and ascent, rebuilt beneath original top, upper first");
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
            // Saved wide panel and rotated cushion, translated together by
            // (-30,0,-30) onto this camp's free edge. The cushion stops 2.13
            // units short of x=690. The old two-axis test made it overlap.
            const string pillow="5359-furniture_otto.mod";
            float yaw=2*MathF.Atan2(-.93048048f,-.36634141f);
            var seat=Fixture(pillow,new(676.563f,140,192.981f),yaw);
            Tick(4);
            var wide=Add(9,new(685,140,180));
            Check(seat.Carried!=null && Select(new(730,140,185))==wide.Id,"select wide camp edge");
            Console.WriteLine($"Removal test {construction.Data(pillow)!.Name} seat={seat.Carried!.Local} wide={wide.Carried!.Local}");
            world.Commands.Enqueue(new ConfirmDismantle(wide.Id){Tick=world.Tick});
            Tick(4);
            Check(world.Buildings.Find(wide.Id)==null && world.Buildings.Find(seat.Id)==seat &&
                View().Sky.Rails.Any(r=>r.At==new Vector3(690,140,195)),"rotated neighbour prevented dismantling");
            wide=Add(9,new(685,140,180));
            var across=Fixture(pillow,new(683,140,171),yaw);
            Tick(4);
            Check(across.Carried!=null && !flight.MayRemove(world,wide),"furniture over seam was ignored");
            world.Commands.Enqueue(new ConfirmDismantle(wide.Id){Tick=world.Tick});
            Tick(4);
            Check(world.Buildings.Find(wide.Id)==wide,"removed under shared furniture");
            world.Commands.Enqueue(new ConfirmDismantle(across.Id){Tick=world.Tick});
            Tick(4);
            Check(world.Buildings.Find(across.Id)==null && flight.MayRemove(world,wide),"removed furniture still blocking");
            Console.WriteLine("PASS native wide floor dismantle next to rotated seat, rail restored, real overhang still protected");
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
