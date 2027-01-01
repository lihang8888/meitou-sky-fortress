// SPDX-License-Identifier: GPL-3.0-or-later
using System.Diagnostics;
using System.Numerics;
using Meitou.Content;
using Meitou.Data;
using Meitou.Data.Fcs;
using Meitou.Data.Gameplay;
using Meitou.Data.Gameplay.Bodies;
using Meitou.Data.Gameplay.Construction;
using Meitou.Data.World;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Construction;
using Meitou.Simulation.Items;
using Meitou.Simulation.Movement;
using Meitou.Simulation.Production;
using SkyFortressLab;

static class ScaleChecks
{
    static void Require(bool ok,string reason)
    {
        if (!ok) throw new InvalidDataException(reason);
    }

    // Optional offline benchmark. Each row includes the hull. Fixtures placed
    // densely for load, not a playable layout. No camera, GPU or decisions.
    public static void Run(GameDatabase db,GameInstall install)
    {
        var map=BiomeMap.Create(db,WeatherAreas.Load(install));
        foreach(int size in new[]{50,100,200}) Case(db,map,size);
    }

    static void Case(GameDatabase db,BiomeMap map,int size)
    {
        var constants=GameConstants.FromDatabase(db);
        var items=new ItemFactory(db,constants);
        var prod=new ProductionSystem(db,constants,BodyOptions.Default,items,map);
        var cons=new ConstructionSystem(db,constants,BodyOptions.Default,items,[],"player");
        var ground=new OpenGroundWalkability((_,_)=>3500);
        using var path=new PathService(ground,true);
        using var movement=new MovementSystem(path);
        var flight=new Flight();
        using var w=new World(new WorldSettings {Threads=1},ground,[movement,cons,prod,flight]);
        w.Player.Faction=1;
        w.Research.CompleteAll(db);
        var hull=cons.PlaceSites(w,[new(ShipTown.Hull,new(1000,3500,1000),Quaternion.Identity)],complete:true).Single()!;
        var town=(ShipTown)HarmonyLib.AccessTools.Field(typeof(Flight),"town").GetValue(flight)!;
        Deck Pose()=>new(hull.Position,hull.Rotation);
        ShipView View()=>w.Snapshot.Extra<ShipView>()!;
        void Tick(int n) { for(int i=0;i<n;i++) w.RunTick(); }
        Tick(3);
        w.Commands.Enqueue(new PilotCommand(ActionKind.Ramp,CharacterId.None,default){Tick=w.Tick});
        Tick(120);
        var race=RaceData.From(db.OfType(FcsRecordType.Race).First(x=>x.BaseName=="Greenlander"),db);
        var foot=View().Foot;
        var party=new CharacterId[size];
        for(int i=0;i<size;i++)
        {
            party[i]=w.Characters.Spawn(new CharacterHot {Position=foot,MaxSpeed=75,WalkSpeed=30,Health=100},
                new CharacterCold {IsPlayer=true,Faction=1,Name="Worker",Race=race,Stats=new CharacterStats(),Medical=MedicalState.Create(race,40)},w.Tick);
            w.Commands.Enqueue(new PilotCommand(ActionKind.Walk,party[i],new(i%20*20-190,445+i/20*10)){Tick=w.Tick});
        }
        Tick(550);
        Require(View().Crew==size,"boarding "+View().Crew);
        w.Commands.Enqueue(new PilotCommand(ActionKind.Takeoff,party[0],default){Tick=w.Tick});
        Tick(1);
        w.Commands.Enqueue(new PilotCommand(ActionKind.Go,party[0],new(15000,22000)){Tick=w.Tick});
        Tick(450);
        const string wheat="40561-small_changes_otto.mod";
        foreach(int count in new[]{200,500,1000})
        {
            var pos=Pose();
            var plans=Enumerable.Range(town.Count-1,count-town.Count).Select(i=>new PlannedBuilding(
                i%4==0 ? wheat : ShipTown.Tap,pos.ToWorld(new(-429+(i%33)*26,16,-490+i/33*28)),pos.Rotation)).ToArray();
            cons.PlaceSites(w,plans,complete:true);
            Tick(10);
            Require(town.Count==count && View().Underway,$"wanted {count}, got {town.Count} underway={View().Underway}");
            void Measure(string metric,Action<int> step,int n)
            {
                var us=new double[5];
                var bytes=new long[5];
                for(int i=0;i<20;i++) step(i);
                for(int t=0;t<5;t++)
                {
                    var alloc=GC.GetAllocatedBytesForCurrentThread();
                    var start=Stopwatch.GetTimestamp();
                    for(int i=0;i<n;i++) step(i);
                    us[t]=Stopwatch.GetElapsedTime(start).TotalMicroseconds/n;
                    bytes[t]=(GC.GetAllocatedBytesForCurrentThread()-alloc)/n;
                }
                Array.Sort(us);
                Array.Sort(bytes);
                Console.WriteLine($"SCALE crew={size} sites={count} {metric} us={us[2]:F2} bytes={bytes[2]}");
            }
            Measure("tick",_=>w.RunTick(),45);
            var before=w.Snapshot;
            w.RunTick();
            var current=w.Snapshot;
            var now=Pose();
            var actors=current.Characters.Where(c=>c.IsPlayer).ToArray();
            var drawn=Preview.DrawPose(before,current,.35f)!.Value;
            var ship=View();
            Require(ship.Crew==size && actors.Length==size && ship.Underway,"lost crew");
            int aligned=0;
            Measure("draw",_=>
            {
                ShipMotion.Observe(ship);
                ShipMotion.Prepare(before,current,.35f,drawn);
                aligned=0;
                foreach(var c in actors)
                {
                    bool full=false;
                    ShipMotion.Animate(c,ref full);
                    var at=c.Position;
                    if (full && ShipMotion.Align(current,c,ref at,at.Y)) aligned++;
                    ShipMotion.TagFeet(c,ref at);
                }
            },300);
            Require(aligned==size,"alignment "+aligned);
            foreach(var r in ship.Roster)
            {
                var c=actors.Single(a=>a.Id==r.Id);
                var at=c.Position;
                Require(Vector3.Distance(at,now.ToWorld(r.Local))<.05f,"actor drift");
                ShipMotion.TagFeet(c,ref at);
                Require(Vector3.Distance(at,drawn.ToWorld(r.Local))<.05f,"tag drift");
            }
            ShipMotion.Observe(null);
            ShipMotion.Prepare(before,current,0,null);
            ShipMotion.TakeTags();
            ShipMotion.TakeVerticalCorrection();
            Measure("stable",_=>town.Move(w,now,false,null),150);
            Measure("turn",i=>town.Move(w,new(now.Position+new Vector3(i*4,i*.5f,0),
                Quaternion.CreateFromAxisAngle(Vector3.UnitY,i*.006f)),false,null),100);
            town.Move(w,now,false,null);
            foreach(var site in w.Buildings.All)
            {
                if (site.Carried is not { } p) continue;
                Require(Vector3.Distance(site.Position,now.ToWorld(p.Local))<.01f,"site drift");
                if (w.Machines.Find(site.Id) is { } m) Require(m.Position==site.Position,"machine drift");
            }
            Console.WriteLine($"PASS scale {size} riders {count} sites");
        }
    }
}
