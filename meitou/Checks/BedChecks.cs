// SPDX-License-Identifier: GPL-3.0-or-later
using System.Numerics;
using Meitou.Data;
using Meitou.Data.Fcs;
using Meitou.Content;
using Meitou.Data.Gameplay;
using Meitou.Data.Gameplay.Bodies;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Ai;
using Meitou.Data.Gameplay.Ai;
using Meitou.Simulation.Carrying;
using Meitou.Simulation.Construction;
using Meitou.Simulation.Items;
using Meitou.Simulation.FirstAid;
using Meitou.Simulation.Locks;
using Meitou.Simulation.Movement;
using Meitou.Simulation.Population;
using Meitou.Simulation.Production;
using SkyFortressLab;

static class BedChecks
{
    sealed class NextInput:ITickSystem
    {
        public Action? Run;
        public void Inputs(World w,IReadOnlyList<SimCommand> commands) { Run?.Invoke(); Run=null; }
    }

    static void Check(bool ok,string why)
    {
        if (!ok) throw new Exception(why);
    }

    public static void Run(GameDatabase db,GameInstall install)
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
        var pop=new PopulationData {Db=db,Factions=[],Sites=[]};
        var carry=new CarrySystem(constants,BodyOptions.Default);
        var beds=new BedSystem(pop){Carry=carry};
        var input=new NextInput();
        var aid=new FirstAidSystem(constants,BodyOptions.Default,items,new FirstAidSettings());
        using var w=new World(new WorldSettings {Threads=1},ground,
            [input,movement,cons,prod,new LockSystem(constants,BodyOptions.Default),carry,beds,aid,flight]);
        w.Player.Faction=1;
        w.Research.CompleteAll(db);
        void Tick(int count=1) { for(int i=0;i<count;i++) w.RunTick(); }
        var hull=cons.PlaceSites(w,[new(ShipTown.Hull,new(1000,3500,1000),Quaternion.Identity)],complete:true).Single()!;
        Tick();
        Deck Pose()=>new(hull.Position,hull.Rotation);
        var house=cons.PlaceSites(w,[new("4078-D-TwoStorey.mod",Pose().ToWorld(new(0,16,0)),Pose().Rotation)],complete:true).Single()!;
        Tick();
        w.Fixtures.RegisterPlayerBuilding(w,pop,house);
        Fixture Bed(float x)
        {
            var bed=cons.PlaceSites(w,[new("3460-otto.mod",Pose().ToWorld(new(x,x<0 ? 31 : 109.83f,0)),Pose().Rotation,x<0 ? 0 : 1,house.Id,new(12,8,20))],complete:true).Single()!;
            Tick();
            w.Fixtures.RegisterPlayerBuilding(w,pop,bed);
            return w.Fixtures.OfBuilding(bed.Id).Single(d=>d.Kind==FixtureKind.Bed);
        }
        var first=Bed(-34);
        var second=Bed(34);
        for(int k=0;nav.Busy && k<3000;k++) { Thread.Sleep(10); Tick(); }
        var race=RaceData.From(db.OfType(FcsRecordType.Race).First(x=>x.BaseName=="Greenlander"),db);
        void Order(ActionKind action,CharacterId id,Vector2 goal=default)
        {
            w.Commands.Enqueue(new PilotCommand(action,id,goal){Tick=w.Tick});
            Tick();
        }
        Order(ActionKind.Ramp,CharacterId.None);
        Tick(120);
        var foot=w.Snapshot.Extra<ShipView>()!.Foot;
        CharacterId Person()=>w.Characters.Spawn(new CharacterHot {Position=foot,MaxSpeed=75,WalkSpeed=30,Health=100},
            new CharacterCold {IsPlayer=true,Faction=1,Name="Worker",Inventory=new Inventory(20,20),Race=race,Stats=new CharacterStats(),Medical=MedicalState.Create(race,40)},w.Tick);
        var id=Person();
        var body=Person();
        var actor=w.Characters.Cold(id.Slot)!;
        var patient=w.Characters.Cold(body.Slot)!;
        patient.Medical!.KnockOut(3600,[]);
        Check(patient.Medical.Incapacitated,"patient awake");
        w.Commands.Enqueue(new PickUpOrder([id],body){Tick=w.Tick});
        Tick(160);
        Check(actor.Carrying==body && patient.CarriedBy==id,"native lift at ramp");
        Vector3 Local(CharacterId who)=>Pose().ToLocal(w.Characters.Previous[who.Slot].Position);
        Order(ActionKind.Walk,id,new(0,420));
        Tick(4);
        w.Commands.Enqueue(new PutDownOrder([id]){Tick=w.Tick});
        Tick();
        Check(patient.CarriedBy==id,"premature release mid-ramp");
        Tick(160);
        Check(patient.CarriedBy.IsNone && patient.Aboard==null && actor.Aboard==null &&
            Vector3.Distance(foot,w.Characters.Previous[body.Slot].Position)<6,"shore landing");
        w.Commands.Enqueue(new PickUpOrder([id],body){Tick=w.Tick});
        Tick(160);
        Order(ActionKind.Walk,id,new(0,420));
        Tick(72);
        Check(actor.Carrying==body && Local(id).Y<0,"interruption setup");
        input.Run=()=>carry.LetGo(w,id.Slot);
        Tick(150);
        Check(patient.CarriedBy.IsNone && patient.Aboard!=null &&
            Vector3.Distance(Local(body),ShipView.Gate)<1,"interrupted carry at deck end");
        w.Commands.Enqueue(new PickUpOrder([id],body){Tick=w.Tick});
        Tick(240);
        Order(ActionKind.Walk,id,new(0,420));
        Tick(440);
        Check(actor.Aboard!=null && actor.Carrying==body && patient.Aboard==null,"carried boarding");
        var door=w.Fixtures.OfBuilding(house.Id).Single(d=>d.Kind==FixtureKind.Door);
        void Rescue()=>TaskStart.Start(w,id.Slot,new TaskRequest(CharacterTask.GoTo,
            TaskType.FindBedAndPutIn,TaskSource.Job){Site=first.Id});
        var routeFrom=new Vector3(0,16,420);
        var routeTo=new Vector3(0,31,0);
        var pathA=new Queue<Vector3>();
        var pathB=new Queue<Vector3>();
        nav.BeginRoutes();
        Check(nav.Route(routeFrom,routeTo,pathA) && pathA.Count>0,"unlocked bed route");
        var expected=pathA.ToArray();
        pathA.Dequeue();
        Check(nav.Route(routeFrom,routeTo,pathB) && pathB.SequenceEqual(expected),"shared a mutable route");
        door.Lock!.Locked=true;
        Check(nav.SyncLocks(w) && !nav.Route(routeFrom,routeTo,pathB) && pathB.Count==0,"stale cached route through lock");
        nav.EndRoutes();
        door.Lock.Locked=false;
        nav.SyncLocks(w);
        door.Lock.Locked=true;
        Tick(3);
        input.Run=Rescue;
        Tick(240);
        Check(actor.Carrying==body && beds.Trips.Count==0 && actor.Running==null &&
            flight.DefersWork(id,first.Id,TaskSource.Job,TaskType.FindBedAndPutIn),"automatic retry without a reachable bed");
        w.Commands.Enqueue(new PutInBedOrder([id],first.Id){Tick=w.Tick});
        Tick(410);
        Check(beds.Trips.Single() is {Fixed:true} trip && trip.Bed==first.Id,"manual bed replaced");
        door.Lock.Locked=false;
        Tick(800);
        Check(patient.InWhat==first.Id,"manual bed after unlock");
        w.Commands.Enqueue(new UseBedOrder([id],second.Id){Tick=w.Tick});
        Tick(770);
        Check(actor.InWhat==second.Id,"upstairs sleep before native movement");
        var goal=new Vector3(0,31,0);
        w.Commands.Enqueue(new MoveOrder([id],Pose().ToWorld(goal)){Tick=w.Tick});
        Tick(600);
        Check(actor.InWhat==null && actor.OperateClip==null && Vector3.Distance(Local(id),goal)<3,"first wake move lost");
        w.Commands.Enqueue(new PickUpOrder([id],body){Tick=w.Tick});
        Tick(320);
        Check(actor.Carrying==body,"pickup before flight");
        Order(ActionKind.Walk,id,new(0,420));
        Tick(440);
        Console.WriteLine("PASS safe ramp release, carry interruption, bounded rescue, manual bed and first native wake order");
        var mobile=Person();
        Order(ActionKind.Walk,mobile,new(150,420));
        Tick(530);
        Check(w.Characters.Cold(mobile.Slot)!.Aboard!=null,"mobile patient boarding");
        Order(ActionKind.Takeoff,id);
        Order(ActionKind.Go,id,new(4400,3000));
        w.Commands.Enqueue(new PutInBedOrder([id],first.Id){Tick=w.Tick});
        Tick(960);
        Check(patient.Aboard!=null && patient.InWhat==first.Id && actor.Carrying.IsNone,
            $"lay in failed {Local(id)} {actor.Running} trips={beds.Trips.Count} held={patient.InWhat}");
        Order(ActionKind.Go,id,new(22000,30000));
        Tick(280);
        var before=w.Snapshot;
        var start=Pose();
        Tick();
        var current=w.Snapshot;
        var end=Pose();
        const float alpha=.35f;
        var draw=new Deck(Vector3.Lerp(start.Position,end.Position,alpha),Quaternion.Slerp(start.Rotation,end.Rotation,alpha));
        ShipMotion.Prepare(before,current,alpha,draw);
        ShipMotion.Observe(current.Extra<ShipView>());
        var sleeper=current.Characters.Single(c=>c.Id==body);
        var target=draw.ToWorld(Local(body));
        var stale=target+new Vector3(12,3.5f,9);
        var feet=stale;
        ShipMotion.TagFeet(sleeper,ref feet);
        Check(sleeper.InBed && sleeper.Down && Vector3.Distance(start.Position,end.Position)>.1f &&
            ShipMotion.Align(current,sleeper,ref stale,target.Y+3) &&
            Vector3.Distance(stale,target+Vector3.UnitY*.5f)<.02f && Vector3.Distance(feet,target)<.02f,"moving KO bed and tag");
        ShipMotion.Prepare(before,current,alpha,null);
        ShipMotion.Observe(null);
        ShipMotion.TakeVerticalCorrection();
        ShipMotion.TakeTags();
        var at=Local(body);
        Order(ActionKind.Walk,body,new(0,420));
        Order(ActionKind.Walk,id,new(0,420));
        Tick(620);
        Check(patient.InWhat==first.Id && Vector3.Distance(Local(body),at)<.1f && Local(id).Z>400,"KO bed drift or wake");
        w.Commands.Enqueue(new UseBedOrder([id],second.Id){Tick=w.Tick});
        Tick(45);
        Check(beds.Trips.Any(t=>t.Character==id),"missing sleep approach");
        Order(ActionKind.Walk,id,new(0,420));
        Tick(170);
        Check(actor.InWhat==null && beds.Trips.Count==0 && Local(id).Z>400,"sleep cancellation");
        w.Commands.Enqueue(new UseBedOrder([id],second.Id){Tick=w.Tick});
        Tick(770);
        Check(actor.InWhat==second.Id && actor.OperateClip!=null && Local(id).Y>90,$"sleep failed {Local(id)} {actor.Running}");
        Order(ActionKind.Walk,id,new(0,420));
        Tick(640);
        Check(actor.InWhat==null && actor.OperateClip==null && second.Occupants.Count==0 &&
            Local(id).Z>400 && patient.InWhat==first.Id,"wake or bed lease");
        var wound=patient.Medical.Parts[2];
        wound.Flesh=66.95f;
        var kit=items.Create(db.OfType(FcsRecordType.Item).First(x=>x.BaseName=="Standard first aid kit").StringId)!;
        Check(actor.Inventory!.Add(kit),"load medic kit");
        w.Commands.Enqueue(new TreatOrder([id],body){Tick=w.Tick});
        Tick(55);
        Check(Local(id).Z<390 && wound.Bandage==0,$"medic approach {Local(id)} {actor.Running} target={actor.TreatTarget}");
        Order(ActionKind.Walk,id,new(0,420));
        input.Run=()=>Check(TaskStart.Start(w,id.Slot,new TaskRequest(CharacterTask.Treat,TaskType.JobMedic,TaskSource.Job){Target=body})
            ==StartResult.Ordered,"medic job stole explicit walk");
        Tick(180);
        Check(Local(id).Z>400 && actor.TreatTarget.IsNone && wound.Bandage==0,"abort medical approach");
        door.Lock.Locked=true;
        Tick(3);
        input.Run=()=>TaskStart.Start(w,id.Slot,new TaskRequest(CharacterTask.Treat,TaskType.JobMedic,TaskSource.Job){Target=body});
        Tick(240);
        Check(wound.Bandage==0 && actor.Running is {Task:CharacterTask.Treat},"locked cabin medic");
        door.Lock.Locked=false;
        Tick(1000);
        Check(wound.Bandage>30 && patient.InWhat==first.Id && patient.Medical.Incapacitated &&
            Vector3.Distance(Local(id),Local(body))<29,$"medical job at KO bed {Local(id)} {Local(body)} {actor.Running} {wound.Bandage}");
        Console.WriteLine("PASS medical order cancellation, locked door, native JobMedic bandages KO sleeper on moving ship");
        Order(ActionKind.Walk,id,new(0,420));
        Tick(640);
        w.Commands.Enqueue(new PickUpOrder([id],body){Tick=w.Tick});
        Tick(640);
        Check(actor.Carrying==body && patient.CarriedBy==id,$"retrieve injured from cabin {Local(id)} {actor.Running} target={actor.CarryTarget}");
        w.Commands.Enqueue(new PutDownOrder([id]){Tick=w.Tick});
        Tick(180);
        Check(patient.Aboard!=null && patient.CarriedBy.IsNone && patient.InWhat==null && patient.OperateClip==null && Local(body).Y>20,"put down on cabin floor");
        Console.WriteLine("PASS moving bed pose and tag");
        Console.WriteLine("PASS native lift, carried boarding, moving cabin bed, KO stays, cancelled trip, upstairs sleep, wake, retrieval and release");

        Order(ActionKind.Walk,id,new(0,420));
        Tick(600);
        Check(Local(id).Z>400 && patient.Medical.Incapacitated,"separate carrier from casualty");
        input.Run=()=>TaskStart.Start(w,id.Slot,new TaskRequest(CharacterTask.PickUp,TaskType.FindAndRescue,TaskSource.Job){Target=body});
        Tick(760);
        Check(actor.Carrying==body && patient.CarriedBy==id,$"rescue job lift {actor.Running} {Local(id)} {Local(body)}");
        input.Run=Rescue;
        Tick(400);
        Check(patient.InWhat==first.Id && actor.Carrying.IsNone,"rescue job handoff to bed");
        Console.WriteLine("PASS distant FindAndRescue pickup and FindBedAndPutIn handoff on moving ship");
        w.Commands.Enqueue(new PickUpOrder([id],body){Tick=w.Tick});
        Tick(200);
        Order(ActionKind.Walk,id,new(0,420));
        Tick(550);
        var outside=cons.PlaceSites(w,[new("3460-otto.mod",Pose().ToWorld(new(-200,16,420)),Pose().Rotation)],complete:true).Single()!;
        Tick();
        w.Fixtures.RegisterPlayerBuilding(w,pop,outside);
        for(int k=0;nav.Busy && k<3000;k++) { Thread.Sleep(10); Tick(); }
        door.Lock.Locked=true;
        Tick(3);
        input.Run=Rescue;
        Tick(680);
        Check(patient.InWhat==w.Fixtures.OfBuilding(outside.Id).Single(f=>f.Kind==FixtureKind.Bed).Id &&
            actor.Carrying.IsNone,"automatic reroute to spare bed");
        Console.WriteLine("PASS automatic rescue skips two locked beds for a reachable one");
        door.Lock.Locked=false;
        Tick(5);
        w.Commands.Enqueue(new FollowOrder([id],mobile){Tick=w.Tick});
        Tick(400);
        Check(Vector3.Distance(Local(id),Local(mobile))<70,"follow shipmate");
        Order(ActionKind.Walk,id,new(-200,420));
        Tick(400);
        var other=w.Characters.Cold(mobile.Slot)!;
        var hurt=other.Medical!.Parts[2];
        hurt.Flesh=70;
        w.Commands.Enqueue(new TreatOrder([id],mobile){Tick=w.Tick});
        Tick(24);
        w.Commands.Enqueue(new UseBedOrder([mobile],second.Id){Tick=w.Tick});
        Tick(1250);
        Check(other.InWhat==second.Id && hurt.Bandage>29 && Local(id).Y>90,
            $"moving patient to upstairs bed {Local(mobile)} medic {Local(id)} {actor.Running} {hurt.Bandage}");
        Console.WriteLine("PASS follow, cancel and retarget first aid while patient goes upstairs to bed");
    }
}
