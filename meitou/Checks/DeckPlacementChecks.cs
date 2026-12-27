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

// Exercise the installed client's actual GhostStand and FloorUnder. Isolate
// the pure pick: no client entry point, renderer, window or input device.
static class DeckPlacementChecks
{
    const BindingFlags Any=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance|BindingFlags.Static;
    static void Check(bool ok,string reason)
    {
        if (!ok) throw new Exception(reason);
    }

    internal static PlannedBuilding Furniture(World world,ConstructionSystem construction,Meitou.Data.GameDatabase db,
        Meitou.Content.GameInstall install,Deck pose,BuildSite house,Vector3 centre)
    {
        var shapes=new BuildingFootprints(install,db,null);
        var taps=new RoomPlacement(install,db);
        PlannedBuilding? ceiling=null;
        var services=new PlacementServices {Ground=(_,_)=>3500,StaticAround=(_,_)=>[],
            Footprint=shapes.Wait,PartBounds=shapes.PartBounds,
            Refuse=q=>ShipTown.Refuse(new(q.Building,q.Position,q.Yaw,null,q.Floor,q.WallPiece){Carrier=q.Carrier})};
        var parts=WorldObjectLayout.Building(db,db.Find(ShipTown.Tap)!,"test",Vector3.Zero,Quaternion.Identity,new BuildingState());
        var player=RuntimeHelpers.GetUninitializedObject(DeckPlacement.Player.FieldType);
        var mode=player.GetType().GetProperty("Build",Any)!.GetValue(player)!;
        var pointer=new WalkPointer(Console.WriteLine);
        typeof(WalkPointer).GetMethod("Bind",Any)!.Invoke(pointer,[player]);
        var session=RuntimeHelpers.GetUninitializedObject(typeof(WorldSession));
        typeof(WorldSession).GetProperty("World",Any)!.SetValue(session,world);
        DeckPlacement.Session.SetValue(player,session);
        DeckPlacement.Player.SetValue(mode,player);
        var host=RuntimeHelpers.GetUninitializedObject(DeckPlacement.Stand.GetParameters()[0].ParameterType);
        void Set(string key,object val)=>host.GetType().GetProperty(key,Any)!.SetValue(host,val);
        Set("Placement",services);
        IReadOnlyList<PlacedMesh> Pieces(string key)=>WorldObjectLayout.Building(db,db.Find(key)!,
            "preview",Vector3.Zero,Quaternion.Identity,new BuildingState());
        Set("Parts",(Func<string,IReadOnlyList<PlacedMesh>>)Pieces);
        Set("PartsAtPosition",(Func<string,Vector3,IReadOnlyList<PlacedMesh>>)((key,_)=>Pieces(key)));
        Set("Towns",(Func<IReadOnlyList<PlacementTown>>)(()=>[]));
        Set("PlayerFactionId",(Func<string>)(()=>"player"));
        mode.GetType().GetField("BuildQueue",Any)!.SetValue(mode,new List<QueuedGhost>());
        mode.GetType().GetField("Services",Any)!.SetValue(mode,host);
        var harmony=new Harmony("skyfortress.checks.taps");
        DeckPlacement.Rooms=taps;
        DeckPlacement.Install(harmony,Console.WriteLine);
        try
        {
            foreach(int level in new[]{0,1})
            {
                taps.Viewed=level;
                var eye=pose.ToWorld(centre+Vector3.UnitY*500);
                var hit=taps.Pick(world.Snapshot,eye,-Vector3.UnitY,800);
                Check(hit!=null && hit.Value.Floor.Building==house.Id && hit.Value.Floor.Floor==level,
                    "tap room pick "+level+" was "+hit?.Floor.Floor+" at "+hit?.Hit);
                var (at,on)=hit!.Value;
                var q=new PlacementQuery(construction.Data(ShipTown.Tap)!,at,pose.Rotation,PlacementCheck.YawOf(pose.Rotation),
                    level,parts,[],[],world.Snapshot.Buildings,[],"player",services){On=on};
                var verdict=PlacementCheck.Evaluate(q,out string? reason);
                Check(verdict==PlacementFailure.None,"tap floor "+level+" "+verdict+" "+reason);
                Check(PlacementCheck.Evaluate(q with {Position=at+Vector3.UnitX*800})!=PlacementFailure.None,"ignored room edges");
                Check(taps.Pick(world.Snapshot,eye,-Vector3.UnitY,100)==null,"tap through foreground");
                foreach(string record in (level==0 ?
                    new[]{"5418-lights_otto.mod","898-gamedata.base","1865-gamedata.base",ShipTown.OilInlet} :
                    new[]{"5438-new_furniture_otto.mod","14441-gamedata.base","50922-rebirth.mod","40569-small_changes_otto.mod",ShipTown.Tap}))
                {
                    var data=construction.Data(record)!;
                    bool accepted=false;
                    string? why=null;
                    foreach(float offset in new[]{0,52,-52,96,-96})
                    {
                        var from=eye+Vector3.Transform(Vector3.UnitZ*offset,pose.Rotation);
                        mode.GetType().GetMethod("PlaceGhost",Any)!.Invoke(mode,[host,data,(from,-Vector3.UnitY),from-Vector3.UnitY*800]);
                        var ghost=(ITuple)mode.GetType().GetField("Ghost",Any)!.GetValue(mode)!;
                        why=$"{record} at={ghost[0]} verdict={ghost[2]} level={ghost[7]} parent={(ghost[5] as GhostFloor)?.Building}";
                        if (ghost[5] is not GhostFloor room || room.Building!=house.Id || room.Floor!=level) continue;
                        var pos=(Vector3)ghost[0]!;
                        var rot=(Quaternion)ghost[1]!;
                        var decision=(PlacementFailure)ghost[2]!;
                        // Light Post II is unlocked by a third-party mod in the
                        // player's session. Test geometry independently of research.
                        if (decision==PlacementFailure.NotAvailable && record=="14441-gamedata.base")
                            decision=PlacementCheck.Evaluate(new PlacementQuery(data,pos,rot,PlacementCheck.YawOf(rot),level,
                                Pieces(record),[],[],world.Snapshot.Buildings,[],"player",services){On=room});
                        if (decision!=PlacementFailure.None) continue;
                        if (record is ShipTown.Tap or ShipTown.OilInlet)
                            Check(pointer.PipeGhost(world.Snapshot)==(record,pos),"range marker missing "+record);
                        else Check(pointer.PipeGhost(world.Snapshot)==null,"range marker on ordinary furniture");
                        if (record is "50922-rebirth.mod" or "5418-lights_otto.mod" or ShipTown.Tap)
                            pos=Adjust(mode,taps,new(data,pos,rot,level,(Vector2[]?)ghost[4],room.Building,!room.Covered));
                        if (data.CeilingPlacement) ceiling=new(record,pos,rot,level,room.Building,new(8,8,8));
                        accepted=true;
                        break;
                    }
                    Check(accepted,"deckhouse preview "+why);
                }
            }
            var deck=pose.ToWorld(new(-300,16,325));
            Adjust(mode,taps,new(construction.Data(ShipTown.Tap)!,deck,pose.Rotation,0,null,null));
        }
        finally { DeckPlacement.Rooms=null; harmony.UnpatchAll(harmony.Id); }
        Console.WriteLine("PASS native upper and lower previews for lamps, distillery, farm, storage, furniture and pipe terminals");
        Console.WriteLine("PASS lower and upper deckhouse water terminal ghosts, parent, walls and foreground");
        return ceiling!;
    }

    static Vector3 Adjust(object mode,RoomPlacement rooms,QueuedGhost original)
    {
        var queue=(List<QueuedGhost>)mode.GetType().GetField("BuildQueue",Any)!.GetValue(mode)!;
        var gizmo=mode.GetType().GetField("Gizmo",Any)!.GetValue(mode)!;
        var type=gizmo.GetType();
        var axis=type.GetProperty("ActiveAxis",Any)!;
        Check(!DeckPlacement.Dragging(mode),"unexpected floor lock");
        axis.SetValue(gizmo,Enum.ToObject(axis.PropertyType,1));
        Check(DeckPlacement.Dragging(mode),"floor unlocked during blueprint drag");
        axis.SetValue(gizmo,Enum.ToObject(axis.PropertyType,0));
        void Set(string key,object value)=>type.GetProperty(key,Any)!.SetValue(gizmo,value);
        object? Call(string key,params object?[] args)=>type.GetMethod(key,Any)!.Invoke(gizmo,args);
        var b=original.Building;
        string? parent=original.Parent;
        var start=original.Position;
        var first=new QueuedGhost(b,start+Vector3.UnitZ*800,original.Rotation,0,null,null);
        queue.Add(first);
        queue.Add(original);
        int old=rooms.Viewed;
        // Lose the view of the original storey while editing. The selected
        // blueprint, not the current camera, determines its supporting floor.
        rooms.Viewed=1-old;
        Set("SelectedQueuedIndex",1);
        try
        {
            var offset=(float)Call("ResolveBaseSurfaceOffset",mode,b,parent,start)!;
            Call("BeginNudge",mode,start,original.Rotation);
            type.GetField("_dragBaseSurfaceOffset",Any)!.SetValue(gizmo,offset);
            var at=start+Vector3.UnitX*2;
            var surface=(float)Call("SurfaceY",mode,b,parent,at)!;
            Check(Math.Abs(offset)<10 && Math.Abs(surface+offset-start.Y)<2,"incorrect drag height "+b.Id+" "+surface+" offset "+offset);
            Check(Math.Abs((float)Call("FurnitureSurfaceY",mode,b,at)!-surface)<.01f,"clamp used terrain");
            void Judge(Vector3 target)
            {
                Set("DragPosition",target);
                Call("JudgeDrag",mode,b,parent,original.Floor,null);
                Check(queue[1].Parent==parent && queue[1].Floor==original.Floor,"drag changed storey");
            }
            var outside=at+Vector3.UnitX*800;
            outside.Y=(float)Call("SurfaceY",mode,b,parent,outside)!+offset;
            Judge(outside);
            Check(Math.Abs(outside.Y-start.Y)<2 && type.GetProperty("DragFailure",Any)!.GetValue(gizmo) is PlacementFailure.RefusedByMod,
                "lost floor after leaving house "+b.Id);
            at.Y=surface+offset;
            Judge(at);
            var failure=type.GetProperty("DragFailure",Any)!.GetValue(gizmo);
            Check(failure is PlacementFailure.None,"drag refused "+b.Id+" "+failure+" pos="+at);
            Call("CommitQueued",mode,false);
            Check(queue[0]==first && queue[1].Position==at && queue[1].Outside==original.Outside,"wrong commit "+b.Id);
            Console.WriteLine($"PASS adjusted {b.Id} parent={parent} floor={original.Floor} height={start.Y:F1}->{at.Y:F1}");
            return queue[1].Position;
        }
        finally
        {
            type.GetField("_dragOriginGhost",Any)!.SetValue(gizmo,null);
            Set("SelectedQueuedIndex",-1);
            rooms.Viewed=old;
            queue.Clear();
        }
    }

    public static PlannedBuilding[] Run(World world,ConstructionSystem construction,PlacementTown foreign,
        Meitou.Data.GameDatabase db,Meitou.Content.GameInstall install,params PlannedBuilding[] aims)
    {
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
        var picking=DeckPlacement.Picking.GetValue(player)!;
        var under=mode.GetType().GetMethod("FloorUnder",Any)!;
        CarrierId? Under(Vector3 p)=>(CarrierId?)under.Invoke(null,[world.Snapshot,p,null]);

        var direction=Vector3.Normalize(new Vector3(.24f,-1,.19f));
        Vector3 Ground(Vector3 point)=>point+direction*((3500-point.Y)/direction.Y);
        (Vector3 Hit,GhostFloor? Room,float? Surface,ObjectSurface? Face) Pick(PlannedBuilding plan)
        {
            var ray=(plan.Position-300*direction,direction);
            return ((Vector3,GhostFloor?,float?,ObjectSurface?))method.Invoke(mode,
                [host,construction.Data(plan.Record)!,ray,Ground(plan.Position)])!;
        }
        var baseline=Pick(aims[0]);
        Check(baseline.Hit==Ground(aims[0].Position) && Under(baseline.Hit)==null,"missing ground-only regression fixture");
        Console.WriteLine($"Unpatched GhostStand: {baseline.Hit}, no carrier");
        PlacementQuery Query(PlannedBuilding plan)=>new(construction.Data(plan.Record)!,plan.Position,
            plan.Rotation,PlacementCheck.YawOf(plan.Rotation),0,Parts(plan.Record),[],world.Snapshot.Characters,
            world.Snapshot.Buildings,[foreign],"player",services){Carrier=Under(plan.Position),Surface=plan.Position.Y};
        var bench=Query(aims[0]);
        var house=Query(aims[3]);
        Check(house.Building.HasInterior && PlacementCheck.Evaluate(house)==PlacementFailure.TooCloseToBuilding
            && PlacementCheck.Evaluate(bench)==PlacementFailure.TooCloseToBuilding,"expected unpatched deck collision");
        Console.WriteLine($"Unpatched TooCloseToBuilding on house and training dummy, hull triangles={support.Triangles.Length/3}");
        var harmony=new Harmony("skyfortress.checks.buildray");
        DeckPlacement.Install(harmony,Console.WriteLine);
        try
        {
            foreach(var key in Rig.Fittings.Values.Append(Deck.Stair))
                Check(Parts(key).Single().Material?.StringId==(key==Rig.Fittings["HoldFloor"] || key==Rig.Fittings["HullLiner"] ? "716-gamedata.base" : "100119-SkyFortressLab.mod"),"missing rig material "+key);
            var station=construction.Data(BallTurret.Wing)!;
            foreach(var id in new[]{BallTurret.Id,BallTurret.Wing})
            {
                var pieces=Parts(id);
                // The first package build can precede installation of these
                // XML shapes. Repeat from the installed tree to read them.
                if (shapes.Wait(id) is { } footprint)
                {
                    Console.WriteLine($"station footprint {id} y={footprint.YMin}..{footprint.YMax}");
                    Check(footprint.YMax>=13 && footprint.YMin>=-1,"console collision includes belly or misses controls");
                }
                var receiver=pieces.Single(p=>p.MeshPath.EndsWith("BallShell.mesh",StringComparison.OrdinalIgnoreCase));
                var cradle=pieces.Single(p=>p.MeshPath.EndsWith("BallYoke.mesh"));
                Check(pieces.All(p=>p.Material?.StringId=="100119-SkyFortressLab.mod") && receiver.Joints?.Count==2 && Math.Abs(cradle.Transform.Translation.Y+BallTurret.Depth(id))<.01f,
                    $"harpoon attachment {id} {cradle.Transform.Translation} joints={receiver.Joints?.Count}");
            }
            Console.WriteLine("PASS harpoon inherits both joints and correct underside drop");
            var snap=mode.GetType().GetMethod("SnapNodeType",Any)!;
            Check((int?)snap.Invoke(null,[host,station])==BallTurret.Node &&
                (int?)snap.Invoke(null,[host,construction.Data("2881-gamedata.base")])==3,"ball node isolation");
            var floor=world.Snapshot.CarrierFloors.Single(f=>f.Carrier==Deck.Id && f.Height==16);
            var nodes=new List<SnapTarget>();
            mode.GetType().GetField("_nodeTargets",Any)!.SetValue(mode,nodes);
            mode.GetType().GetMethod("AddFloorNodes",Any)!.Invoke(mode,[BallTurret.Node,new Vector2(floor.Position.X,floor.Position.Z),1000f]);
            Check(nodes.Count==4,"station markers");
            foreach(var node in nodes)
            {
                var point=node.Position+new Vector3(3,0,2);
                var ray=(point-300*direction,direction);
                mode.GetType().GetMethod("PlaceGhost",Any)!.Invoke(mode,[host,station,ray,Ground(point)]);
                var ghost=(ITuple)mode.GetType().GetField("Ghost",Any)!.GetValue(mode)!;
                Check(ghost[2] is PlacementFailure.None && ghost[8] is true && ghost[0] is Vector3 q &&
                    Vector3.Distance(q,node.Position)<.01f,$"ball station {ghost[0]} verdict {ghost[2]}");
            }
            nodes.Clear();
            var main=construction.Data(BallTurret.Id)!;
            Check(snap.Invoke(null,[host,main])==null,"free console still snapped");
            var free=floor.Position+Vector3.Transform(new Vector3(135,16,-260),floor.Rotation);
            var aimFree=free+Vector3.Transform((Vector3)mode.GetType().GetMethod("GhostCentre",Any)!.Invoke(mode,[host,main])!,
                Quaternion.CreateFromAxisAngle(Vector3.UnitY,(float)mode.GetType().GetField("_ghostYaw",Any)!.GetValue(mode)!));
            mode.GetType().GetMethod("PlaceGhost",Any)!.Invoke(mode,[host,main,(aimFree-300*direction,direction),Ground(aimFree)]);
            var fg=(ITuple)mode.GetType().GetField("Ghost",Any)!.GetValue(mode)!;
            Check(fg[2] is PlacementFailure.None && fg[0] is Vector3 freeAt && Vector3.Distance(freeAt,free)<.1f,
                $"free station {fg[0]} expected {free} verdict {fg[2]}");
            Console.WriteLine("PASS four wing snaps and independent free deck station");
            nodes.Clear();
            var grate=construction.Data(Deck.Grate)!;
            mode.GetType().GetMethod("AddFloorNodes",Any)!.Invoke(mode,[Deck.GrateNode,new Vector2(floor.Position.X,floor.Position.Z),1000f]);
            Check(nodes.Count==195 && (int?)snap.Invoke(null,[host,grate])==Deck.GrateNode,"grate nodes "+nodes.Count);
            foreach(var node in nodes)
            {
                var ray=(node.Position-300*direction,direction);
                mode.GetType().GetMethod("PlaceGhost",Any)!.Invoke(mode,[host,grate,ray,Ground(node.Position)]);
                var ghost=(ITuple)mode.GetType().GetField("Ghost",Any)!.GetValue(mode)!;
                Check(ghost[2] is PlacementFailure.None && ghost[8] is true && ghost[0] is Vector3 q &&
                    Vector3.Distance(q,node.Position)<.01f,$"grate {ghost[0]} verdict {ghost[2]}");
            }
            Console.WriteLine("PASS 195 independent skylight snaps");
            var pose=new Deck(floor.Position,floor.Rotation);
            var first=Query(new(Deck.Grate,pose.ToWorld(new(0,16,0)),floor.Rotation)) with {Snapped=true};
            var tile=new QueuedGhost(first.Building,first.Position,first.Rotation,0,PlacementCheck.Hull(first),null)
                {Boxes=PlacementCheck.FootprintBoxes(first)};
            foreach(var offset in new[]{new Vector3(80,16,0),new(0,16,-80),new(80,16,-80)})
            {
                var neighbor=first with {Position=pose.ToWorld(offset),Queued=[tile]};
                Check(PlacementCheck.Evaluate(neighbor)==PlacementFailure.None,"cannot tile grilles "+offset);
            }
            Check(PlacementCheck.Evaluate(first with {Queued=[tile]})!=PlacementFailure.None,"duplicate grate accepted");
            Console.WriteLine("PASS adjacent grilles on both axes and diagonal, duplicate blocked");
            var carrier=first.Sites.Single(s=>s.Carrier==Deck.Id && s.Record==ShipTown.Hull);
            var rig=carrier with {Id="fixture",Record=bench.Building.Id,Position=first.Position,Rotation=first.Rotation};
            var rigQuery=bench with {Position=first.Position,Rotation=first.Rotation,Yaw=first.Yaw};
            var planned=new QueuedGhost(rigQuery.Building,first.Position,first.Rotation,0,PlacementCheck.Hull(rigQuery),null)
                {Boxes=PlacementCheck.FootprintBoxes(rigQuery)};
            var panel=rig with {Record=Deck.Grate};
            Check(PlacementCheck.Evaluate(first with {Sites=[carrier,rig]})==PlacementFailure.None &&
                PlacementCheck.Evaluate(first with {Queued=[planned]})==PlacementFailure.None &&
                PlacementCheck.Evaluate(rigQuery with {Sites=[carrier,panel]})==PlacementFailure.None &&
                PlacementCheck.Evaluate(rigQuery with {Queued=[tile]})==PlacementFailure.None,"grate blocked by deck furniture or vice versa");
            Check(PlacementCheck.Evaluate(first with {Sites=[carrier,panel]})!=PlacementFailure.None &&
                PlacementCheck.Evaluate(first with {Sites=[carrier,panel with {Complete=false}]})!=PlacementFailure.None &&
                PlacementCheck.Evaluate(first with {Snapped=false})!=PlacementFailure.None &&
                PlacementCheck.Evaluate(first with {Carrier=null})!=PlacementFailure.None &&
                PlacementCheck.Evaluate(first with {Sites=[carrier,rig with {Carrier=null}]})!=PlacementFailure.None,"invalid grille accepted");
            Console.WriteLine("PASS flush grille and fixture in either order, built/blueprint duplicates and foreign sites protected");
            var logged=new Deck(new(-45933.51f,1184.9873f,50704.223f),Quaternion.CreateFromAxisAngle(Vector3.UnitY,MathF.Atan2(67.203f,43.402f)));
            var fixture=carrier with {Position=logged.Position,Rotation=logged.Rotation};
            var batch=new List<QueuedGhost>();
            foreach(var cell in Deck.Windows)
            {
                var q=first with {Sites=[fixture],Position=logged.ToWorld(cell.Position),Rotation=logged.Rotation,
                    Yaw=PlacementCheck.YawOf(logged.Rotation),Surface=logged.Position.Y+16,Queued=batch};
                var cellResult=PlacementCheck.Evaluate(q);
                Check(cellResult==PlacementFailure.None,$"angled batch grille {cell.Position} {cellResult} after {batch.Count}");
                batch.Add(new(grate,q.Position,q.Rotation,0,PlacementCheck.Hull(q),null){Boxes=PlacementCheck.FootprintBoxes(q)});
                Check(PlacementCheck.Evaluate(q)!=PlacementFailure.None,"queued duplicate accepted "+cell.Position);
            }
            Console.WriteLine("PASS 195 contiguous queued grilles at logged ship coordinates and yaw, duplicate blocked in each cell");
            foreach(int side in new[]{-1,1})
            {
                var outer=aims[0] with {Position=pose.ToWorld(new(side*690,100,85)),Rotation=floor.Rotation};
                Check(Under(outer.Position)==Deck.Id && Vector3.Distance(Pick(outer).Hit,outer.Position)<.1f &&
                    PlacementCheck.Evaluate(Query(outer))==PlacementFailure.None,"terrace placement "+side);
            }
            Console.WriteLine("PASS both terrace construction rays and placement checks on rotated ship");
            nodes.Clear();
            var steps=construction.Data(Deck.Stair)!;
            mode.GetType().GetMethod("AddFloorNodes",Any)!.Invoke(mode,[Deck.StairNode,new Vector2(floor.Position.X,floor.Position.Z),1000f]);
            Check(nodes.Count==15 && (int?)snap.Invoke(null,[host,steps])==Deck.StairNode,"stern stair nodes");
            foreach(var node in nodes)
            {
                var point=node.Position;
                var ray=(point-300*direction,direction);
                mode.GetType().GetMethod("PlaceGhost",Any)!.Invoke(mode,[host,steps,ray,Ground(point)]);
                var ghost=(ITuple)mode.GetType().GetField("Ghost",Any)!.GetValue(mode)!;
                Check(ghost[2] is PlacementFailure.None && ghost[8] is true && ghost[0] is Vector3 q &&
                    Vector3.Distance(q,node.Position)<.01f && ghost[1] is Quaternion turn &&
                    Math.Abs(Quaternion.Dot(turn,floor.Rotation))>.99999f,$"stern stair {ghost[0]} expected {point} verdict {ghost[2]}");
            }
            nodes.Clear();
            Console.WriteLine("PASS fifteen stern stair locations");
            foreach(var record in new[]{ShipTown.Engine,ShipTown.Battery,ShipTown.Pump,Hold.Door,Hold.Ladder})
            {
                var b=construction.Data(record)!;
                var nodeType=Hold.Node(record)!.Value;
                Check((int?)snap.Invoke(null,[host,b])==nodeType,"hold node type "+record);
                DeckPlacement.Hidden.SetValue(picking,(Func<CarrierId,bool>)(c=>c==(record==Hold.Ladder ? Hold.Id : Deck.Id)));
                nodes.Clear();
                mode.GetType().GetMethod("AddFloorNodes",Any)!.Invoke(mode,[nodeType,new Vector2(floor.Position.X,floor.Position.Z),1000f]);
                Check(nodes.Count==(record==ShipTown.Engine ? 4 : 2),"hold nodes "+record);
                foreach(var node in nodes)
                {
                    var ray=(node.Position-300*direction,direction);
                    mode.GetType().GetMethod("PlaceGhost",Any)!.Invoke(mode,[host,b,ray,Ground(node.Position)]);
                    var ghost=(ITuple)mode.GetType().GetField("Ghost",Any)!.GetValue(mode)!;
                    Check(ghost[2] is PlacementFailure.None && ghost[8] is true && ghost[0] is Vector3 q &&
                        Vector3.Distance(q,node.Position)<.01f,$"hold {record} {ghost[0]} verdict {ghost[2]}");
                }
            }
            DeckPlacement.Hidden.SetValue(picking,null);
            Console.WriteLine("PASS twelve service and equipment snaps on rotated ship with deck cutaway");
            var hull=bench.Sites.Single(s=>s.Carrier==Deck.Id && s.Record==ShipTown.Hull);
            var other=hull with {Id="other",Carrier=null};
            var built=hull with {Id="facility",Record=bench.Building.Id,Position=bench.Position,Rotation=bench.Rotation};
            var queued=new QueuedGhost(bench.Building,bench.Position,bench.Rotation,0,PlacementCheck.Hull(bench),null)
                {Boxes=PlacementCheck.FootprintBoxes(bench)};
            Check(PlacementCheck.Evaluate(house)==PlacementFailure.None && PlacementCheck.Evaluate(bench)==PlacementFailure.None,
                "support blocked empty deck");
            Check(PlacementCheck.Evaluate(bench with {Sites=[hull,other]})==PlacementFailure.TooCloseToBuilding &&
                PlacementCheck.Evaluate(bench with {Carrier=null,Towns=[]})==PlacementFailure.TooCloseToBuilding &&
                PlacementCheck.Evaluate(bench with {Sites=[hull,built]})==PlacementFailure.TooCloseToBuilding &&
                PlacementCheck.Evaluate(bench with {Sites=[hull,built with {Complete=false}]})==PlacementFailure.InsideIncomplete &&
                PlacementCheck.Evaluate(bench with {Queued=[queued]})==PlacementFailure.TooCloseToBuilding,
                "ignored a real obstruction");
            Check(PlacementCheck.Evaluate(bench with {Carrier=null})==PlacementFailure.TooCloseToTown &&
                bench.Sites.Contains(hull),"changed ground rules or snapshot");
            Console.WriteLine("PASS overlap: empty deck, Stationhouse, other hull, ground, facility, incomplete site and queued ghost");
            mode.GetType().GetField("_ghostLift",Any)!.SetValue(mode,15f);
            var result=new List<PlannedBuilding>();
            foreach(var plan in aims)
            {
                bool lower=plan.Record==ShipTown.Engine;
                DeckPlacement.Hidden.SetValue(picking,(Func<CarrierId,bool>)(c=>c==(lower ? Deck.Id : Hold.Id)));
                nodes.Clear();
                if (lower) mode.GetType().GetMethod("AddFloorNodes",Any)!.Invoke(mode,[Hold.Node(plan.Record),new Vector2(floor.Position.X,floor.Position.Z),1000f]);
                var p=Pick(plan);
                Check(p.Room==null && p.Surface==p.Hit.Y && Under(p.Hit)==(lower ? Hold.Id : Deck.Id) &&
                    Vector3.Distance(p.Hit,plan.Position)<.01f,$"missed {plan.Record}: {p.Hit} expected {plan.Position}");
                if (!construction.Data(plan.Record)!.HasGunTurret)
                {
                    // Centre the cursor over the mesh so the final origin is
                    // the planned site, and check a second frame for lift drift.
                    var data=construction.Data(plan.Record)!;
                    var centre=(Vector3)mode.GetType().GetMethod("GhostCentre",Any)!.Invoke(mode,[host,data])!;
                    var aim=plan.Position+Vector3.Transform(centre,plan.Rotation);
                    mode.GetType().GetField("_ghostYaw",Any)!.SetValue(mode,PlacementCheck.YawOf(plan.Rotation));
                    var ray=(aim-300*direction,direction);
                    for(int frame=0;frame<2;frame++)
                        mode.GetType().GetMethod("PlaceGhost",Any)!.Invoke(mode,[host,data,ray,Ground(aim)]);
                    var ghost=(ITuple)mode.GetType().GetField("Ghost",Any)!.GetValue(mode)!;
                    Check(ghost[2] is PlacementFailure.None && ghost[8] is true && ghost[0] is Vector3 q &&
                        Vector3.Distance(q,p.Hit)<.01f,$"ghost {plan.Record} at {ghost[0]} verdict {ghost[2]}");
                    result.Add(plan with {Position=(Vector3)ghost[0]!,Rotation=(Quaternion)ghost[1]!});
                }
                else result.Add(plan with {Position=p.Hit});
            }
            var off=aims[0] with {Position=aims[0].Position+new Vector3(2000,0,0)};
            Check(Pick(off).Hit==Ground(off.Position),"captured ground outside deck");
            DeckPlacement.Hidden.SetValue(picking,(Func<CarrierId,bool>)(c=>c==Deck.Id));
            Check(Pick(aims[0]).Hit.Y<aims[0].Position.Y-60,"hidden deck took placement");
            DeckPlacement.Hidden.SetValue(picking,null);
            var near=aims[0].Position-direction*60;
            picking.GetType().GetProperty("SurfaceMoveHit",Any)!.SetValue(picking,
                (Func<Vector3,Vector3,float,Vector3?>)((_,_,_)=>near));
            Check(Pick(aims[0]).Hit==near,"nearer obstacle ignored");
            Console.WriteLine("PASS native GhostStand and PlaceGhost: ground regression, rotated deck previews, gallery ray, off-ship, hidden and nearer surfaces");
            return result.ToArray();
        }
        finally { harmony.UnpatchAll(harmony.Id); }
    }
}
