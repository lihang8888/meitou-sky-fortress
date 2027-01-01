// SPDX-License-Identifier: GPL-3.0-or-later
using System.Numerics;
using Meitou.Data;
using Meitou.Data.Gameplay;
using Meitou.Data.Gameplay.Combat;
using Meitou.Data.Gameplay.Bodies;
using Meitou.Data.Fcs;
using Meitou.Simulation.Combat;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Items;
using Meitou.Simulation.Construction;
using Meitou.Simulation.Movement;
using Meitou.Simulation.Production;
using SkyFortressLab;
using Meitou.Data.Ui;
using Meitou.Game.Ui;
using Meitou.Modding;
using Meitou.Game.Host.Input;

// Exercise the production job dispatcher even in a headless world without
// a full player AI. Re-offer the assigned job immediately after manual input.
sealed class GuardReassign(ProductionSystem production) : ITickSystem
{
    public CharacterId Who=CharacterId.None;
    readonly System.Reflection.MethodInfo give=HarmonyLib.AccessTools.Method(typeof(ProductionSystem),"StartJob");
    public void Schedule(World w)
    {
        if (Who.IsNone || w.Characters.Cold(Who.Slot) is not {Jobs.Count:>0,OperateSite:null}) return;
        give.Invoke(production,[w,Who.Slot,0]);
    }
}

static class BaseChecks
{
    static void Check(bool ok,string why)
    {
        if (!ok) throw new Exception(why);
    }
    public static void Run(GameDatabase db)
    {
        Check(db.Find("42159-gamedata.base")!=null,"missing stair material");
        var ball=new TurretCatalog(db).Get(BallTurret.Id) ?? throw new Exception("missing belly turret");
        Check(ball.Parts.Count==2 && ball.Parts[0].Id==BallTurret.Ring && ball.Parts[0].Offset.Y==-BallTurret.Drop &&
            ball.Parts[0].Yaw && !ball.Parts[1].Yaw && ball.Parts[1].Parent==0 && ball.Gun.BarrelZ==BallTurret.Barrel,"ball joints");
        float[] joints=[0,0];
        var pivot=new Vector3(0,-BallTurret.Drop,0);
        var orient=typeof(TurretRig).GetMethod(nameof(TurretRig.Turn),
            [typeof(IReadOnlyList<TurretPart>),typeof(float[]),
             typeof(Vector3),typeof(Quaternion),typeof(float),typeof(Vector3),typeof(float)]);
        if (orient!=null)
        {
            var rotation=Quaternion.CreateFromYawPitchRoll(.4f,.5f,.1f);
            var origin=new Vector3(201,300,40);
            var rotatedAim=origin+Vector3.Transform(pivot+new Vector3(0,-150,0),rotation);
            float[] pose=[0,0];
            for(int k=0;k<40;k++) orient.Invoke(null,[ball.Parts,pose,origin,rotation,1f,rotatedAim,.1f]);
            Check(Math.Abs(pose[1]-MathF.PI/2)<.001f,"mounted quaternion traverse");
        }
        for(int i=-100;i<=40;i++)
        {
            var point=pivot+new Vector3(0,-200,Math.Clamp(-i,-40,40));
            float error=TurretRig.Turn(ball.Parts,joints,Vector3.Zero,0,1,point,.04f);
            if(i< -40) continue;
            var barrel=TurretRig.Barrel(ball,joints,Vector3.Zero,0);
            Check(error<1 && MathF.Abs(joints[0])<.001f && Vector3.Dot(barrel.Forward,Vector3.Normalize(point-barrel.Muzzle))>.99999f,
                $"ball lost crossing target {i} {error} {barrel}");
        }
        Check(joints[1]>MathF.PI/2 && TurretRig.Turn(ball.Parts,joints,Vector3.Zero,0,1,Vector3.Zero,.1f)>1,"upper hemisphere");
        foreach(float azimuth in new[]{0,.9f,2.1f,MathF.PI,-1.4f})
        {
            // 2.5 metres below the joint, target crosses by 0.2 m per
            // tick. Each step can require more than 4 degrees of travel.
            var rot=Quaternion.CreateFromAxisAngle(Vector3.UnitY,azimuth);
            float[] pose=[0,0];
            for(int i=-60;i<=20;i++)
            {
                Vector3 point=pivot+Vector3.Transform(new Vector3(0,0,-2*Math.Max(-20,i)),rot)-25*Vector3.UnitY;
                float error=TurretRig.Turn(ball.Parts,pose,Vector3.Zero,azimuth,1,point,.09f);
                if(i< -20) continue;
                var shot=TurretRig.Barrel(ball,pose,Vector3.Zero,azimuth);
                Check(error<=1 && Vector3.Dot(shot.Forward,Vector3.Normalize(point-shot.Muzzle))>.9999f,"ball low pass "+i);
            }
            Check(TurretRig.Turn(ball.Parts,pose,Vector3.Zero,azimuth,1,pivot+new Vector3(0,-25,0),.01f)>1,
                "rate-limited turret would fire before settling");
        }
        Console.WriteLine("PASS fast low crossing on five headings, hold fire when slew rate is insufficient");
        Console.WriteLine("PASS ball continuous depression through nadir, no yaw flip, hull excluded");
        var constants=GameConstants.FromDatabase(db);
        var items=new ItemFactory(db,constants);
        var ground=new OpenGroundWalkability((_,_)=>3500);
        var hitLines=new List<string>();
        var flight=new Flight(line=>{ if(line.Contains(" ship hit ")) hitLines.Add(line); Console.WriteLine(line); });
        using var path=new PathService(ground,true);
        using var movement=new MovementSystem(path);
        var production=new ProductionSystem(db,constants,BodyOptions.Default,items,null);
        var construction=new ConstructionSystem(db,constants,BodyOptions.Default,items,[],"player");
        var combatDb=CombatDatabase.From(db);
        var combat=new CombatSystem(combatDb.Techniques,combatDb.Constants,constants,BodyOptions.Default,new AnimationLengths())
            { TurretGuns=new TurretCatalog(db) };
        var race=RaceData.From(db.OfType(FcsRecordType.Race).First(x=>x.BaseName=="Greenlander"),db);
        var duty=new GuardReassign(production);
        using var w=new World(new WorldSettings { Threads=1 },ground,[movement,construction,production,combat,flight,duty]);
        w.Player.Faction=1;
        w.Research.Set(db,["5359-gamedata.base"]);
        foreach(var id in new[]{100005,100009,100012,100014,100110,100115,100120,100160,100162})
            Check(w.Research.IsUnlocked(id+"-SkyFortressLab.mod"),"not unlocked "+id);
        Check(!w.Research.IsUnlocked(ShipTown.Winch),"obsolete winch unlocked");
        w.Research.CompleteAll(db);
        Check(!w.Research.IsUnlocked(ShipTown.Winch),"obsolete winch after research");
        CharacterId Person(float x) => w.Characters.Spawn(
            new CharacterHot { Position=new(x,3500,1000), WalkSpeed=30, MaxSpeed=60, Health=100 },
            new CharacterCold { IsPlayer=true, Faction=1, Name="Worker" },w.Tick);
        var a=Person(1000);
        var b=Person(1020);
        // A fresh world's id prefix depends on the first allocation's game
        // time. Allocate on tick zero like the in-memory reload fixture.
        w.LastingIds.GetOrGive(a);
        w.LastingIds.GetOrGive(b);
        var worker=w.Characters.Cold(a.Slot)!;
        var gunner=w.Characters.Cold(b.Slot)!;
        gunner.Race=race;
        gunner.Stats=new CharacterStats();
        gunner.Medical=MedicalState.Create(race,40);
        void Tick(int count=1) { for(int i=0;i<count;i++) w.RunTick(); }
        void Order(ActionKind action,float value=0,CharacterId? who=null,float z=0)
        {
            w.Commands.Enqueue(new PilotCommand(action,who??a,new(value,z)) { Tick=w.Tick });
            Tick();
        }
        Deck Ship()
        {
            var f=w.Snapshot.CarrierFloors.First();
            return new(f.Position,f.Rotation);
        }
        Vector3 Local(CharacterId id)=>Ship().ToLocal(w.Characters.Previous[id.Slot].Position);
        var gate=new Bridge(_=>throw new Exception("unready board command"),()=>w.Tick);
        bool DashboardShown()
        {
            gate.Sync(w.Snapshot,[a],w.Snapshot.CarrierFloors.Count==0 ? null : Ship());
            return gate.Layout("gate","plate","controls","send",1280).Visible;
        }
        Order(ActionKind.Board);
        Check(!DashboardShown(),"boarding before hull");
        Check(worker.Aboard==null && w.Buildings.All.Count==0 && w.Snapshot.CarrierFloors.Count==0,"created free ship");
        var basePlan=new PlannedBuilding(ShipTown.Hull,new(1000,3500,1000),Quaternion.Identity,BoundsSize:new(100,30,100));
        var built=construction.PlaceSites(w,[basePlan],complete:false).Single()!;
        Order(ActionKind.Board);
        Check(worker.Aboard==null && !built.Complete && built.Materials.Sum(x=>x.Required)==10 &&
            w.Buildings.Towns.Count==0,"ground hull cost, town or unfinished boarding");
        Check(!DashboardShown(),"boarding unfinished hull");
        foreach(var m in built.Materials) m.Delivered=m.Required;
        built.Progress=built.Target-.001f;
        w.Buildings.Touch();
        w.Commands.Enqueue(new BuildOrder([a],built.Id){Tick=w.Tick});
        for(int i=0;i<240 && !built.Complete;i++) Tick();
        Check(built.Complete,"engineer did not finish hull");
        Check(worker.Aboard==null && w.Snapshot.Extra<ShipView>() is {Crew:0,Parked:true} &&
            built.Stowed && w.Snapshot.Buildings.Single(s=>s.Id==built.Id) is {Stowed:true,Carrier:not null} &&
            w.Snapshot.CarrierFloors.Count==4,"ground ghost or late commissioning");
        Check(DashboardShown() && gate.Layout("gate","plate","controls","send",1280).Children.All(x=>x.Argument!="Board"),"instant board button");
        var emptyHost=new UiHost();
        using (emptyHost.Register(gate))
        {
            bool G()=>emptyHost.KeyInputTaken(new(UiKeyInputKind.Down,Key.G,[],w.Snapshot,()=>w.Tick,_=>throw new Exception("G sent board")));
            Check(G() && gate.Drive && G() && !gate.Drive && worker.Aboard==null,"G on empty ship");
        }
        using(var emptySave=new MemoryStream())
        {
            flight.Write(emptySave);
            emptySave.Position=0;
            var unloaded=new Flight(Console.WriteLine);
            using var reloaded=new World(new WorldSettings {Threads=1},ground,[unloaded]);
            reloaded.Player.Faction=w.Player.Faction;
            reloaded.Buildings.Add(new BuildSite {Id=built.Id,Record=built.Record,Position=built.Position,Rotation=built.Rotation,
                InNoTown=true,Materials=[],Owner=built.Owner,Complete=true});
            unloaded.Read(emptySave);
            reloaded.RunTick();
            Check(reloaded.Snapshot.Extra<ShipView>() is {Crew:0,Parked:true} restored &&
                restored.Position==built.Position && reloaded.Buildings.All.Single().Stowed,"unoccupied reload");
        }
        Console.WriteLine("PASS automatic empty hull, no visible ground site, empty reload, G only switches modes");
        Order(ActionKind.Board);
        Check(worker.Aboard==null,"boarded with no gangway");
        Order(ActionKind.Ramp);
        Tick(110);
        void ClickDeck(Vector2 goal,params CharacterId[] team)=>DeckPress(goal,false,team);
        void DeckPress(Vector2 goal,bool shift,params CharacterId[] team)
        {
            var point=Ship().ToWorld(Deck.Point(goal.X,goal.Y));
            var commands=new List<SimCommand>();
            UiPickContext Click(bool obscured)=>new(default,point+Vector3.UnitY*300,-Vector3.UnitY,
                UiPickPurpose.Target,team,shift,w.Snapshot,_=>obscured,w.Tick,commands.Add);
            Preview.Press(Click(true));
            Check(commands.Count==0 && Preview.Press(Click(false)) && commands.Count==team.Length,"deck press ignored");
            foreach(var cmd in commands) w.Commands.Enqueue(cmd);
            Tick();
        }
        ClickDeck(new(-70,80),a,b);
        Tick(40);
        w.Commands.Enqueue(new StopCommand([a]) {Tick=w.Tick});
        w.Commands.Enqueue(new MoveOrder([b],new(1140,3500,1100)) {Tick=w.Tick});
        Tick(500);
        Check(worker.Aboard==null && gunner.Aboard==null && Local(a).Z<200 && Local(b).X>100,$"boarding overrode new order {Local(a)} {Local(b)}");
        ClickDeck(new(80,20),a,b);
        Tick(120);
        Check(worker.Aboard==null && gunner.Aboard==null && Local(a).Z>10 && Local(a).Z<700,
            "missed ground walk "+Local(a)+" "+worker.OrderQueue.Front?.Row);
        ClickDeck(new(180,150),a,b);
        DeckPress(new(40,10),true,a,b);
        bool via=false;
        for(int i=0;i<3000;i++)
        {
            Tick();
            via|=worker.Aboard!=null && Vector3.Distance(Local(a),new(180,16,150))<2;
        }
        Check(via,"ground approach lost original destination");
        Check(Vector3.Distance(Local(a),new(40,16,10))<.5f &&
            Vector3.Distance(Local(b),new(26,16,-4))<.5f,"missed formation "+Local(a)+" "+Local(b));
        byte originalSpeed=worker.RunSpeed;
        worker.RunSpeed=SpeedMode.Free;
        ClickDeck(new(270,10),a);
        Tick(30);
        Check(Local(a).X>=98 && Local(a).X<106,$"run speed lost {Local(a)}");
        worker.RunSpeed=SpeedMode.Walk;
        float previousX=Local(a).X;
        Tick(30);
        Check(Math.Abs(Local(a).X-previousX-30)<.5f,"walk mode ignored");
        DeckPress(new(-230,130),true,a);
        Check(w.Snapshot.Extra<ShipView>()!.Roster.Single(x=>x.Id==a).Queued==1,"shift replaced active leg");
        w.Commands.Enqueue(new StopCommand([a]){Tick=w.Tick});
        Tick();
        var stopped=Local(a);
        Tick(280);
        Check(Vector3.Distance(stopped,Local(a))<.01f && w.Snapshot.Extra<ShipView>()!.Roster.Single(x=>x.Id==a).Queued==0,"stop kept queue");
        worker.RunSpeed=originalSpeed;
        ClickDeck(new(100,100),a);
        DeckPress(new(-160,250),true,a);
        ClickDeck(new(130,80),a);
        Tick(480);
        Check(Vector3.Distance(Local(a),new(130,16,80))<.5f,"replacement retained old queue");
        Console.WriteLine("PASS shift route from shore through gangway, formation, stop and replacement");
        Console.WriteLine("PASS live deck run/walk switch at 60 and 30 units/s");
        ClickDeck(Vector2.Zero,a);
        Tick(210);
        Console.WriteLine("PASS deck press, manual stop, replacement move, ground route, gangway and retargeted formation");
        (int,float,float) ally=(7,1,1);
        Check(worker.Aboard!=null && DeckDefence.Scan(w,a.Slot,Meitou.Data.Gameplay.Ai.TaskType.ProtectAllies,ref ally),
            "grounded gangway blocked assistance");
        Order(ActionKind.Ramp);
        Tick(110);
        Check(!DeckDefence.Scan(w,a.Slot,Meitou.Data.Gameplay.Ai.TaskType.ProtectAllies,ref ally) && ally==(-1,0,0),
            "closed gangway allowed ground assistance");
        Console.WriteLine("PASS grounded and retracted gangway assistance switch");
        Check(built.Carried!=null && built.InNoTown && w.Buildings.Towns.Count==0,"base created a town");
        Console.WriteLine("PASS paid hull only, no debug spawn, no town on construction or boarding");
        Check(worker.Aboard!=null && gunner.Aboard!=null,"crew board");
        Order(ActionKind.Build);
        var host=new UiHost();
        var events=new List<SimCommand>();
        var bridge=new Bridge(events.Add,()=>w.Tick);
        using var registration=host.Register(bridge);
        bridge.Sync(w.Snapshot,[a],Ship());
        Check(bridge.Camera.Bounds(Ship().Position)==null,"opening a parked save forced the camera");
        foreach(var ui in new[]{UiMode.Meitou,UiMode.Faithful})
        {
            var controls=host.Arrange(ui,1280,720,new UiBindings(),
                new Dictionary<string,UiRect>{{UiSlots.Overlay,new(0,0,1280,720)}});
            Check(!controls.Any(x=>x.Argument=="mode") && controls.Any(x=>x.Argument=="Build"),"build mode interlock");
        }
        IReadOnlyList<UiControl> Panel(int width)=>host.Arrange(UiMode.Meitou,width,720,new UiBindings(),
            new Dictionary<string,UiRect>{{UiSlots.Overlay,new(0,0,width,720)}});
        void CheckDashboard(int width,params string[] commands)
        {
            var rows=Panel(width);
            foreach(string cmd in commands) Check(rows.Count(c=>c.Argument==cmd)==1,$"missing/duplicate control {cmd}");
            // Transparent gauge buttons cover their own non-pickable readouts.
            var cells=rows.Where(c=>!string.IsNullOrEmpty(c.Argument)).Select(c=>c.Bounds).ToArray();
            foreach(var c in rows.Where(c=>!string.IsNullOrEmpty(c.Caption)))
                Check(c.Bounds.X>=0 && c.Bounds.X+c.Bounds.Width<=width,"caption clipping");
            for(int i=0;i<cells.Length;i++)
            {
                var a=cells[i];
                Check(a.X>=0 && a.Y>=0 && a.X+a.Width<=width && a.Y+a.Height<(commands.Contains("feed") ? 380 : 280),"panel clipping");
                foreach(var b in cells.Skip(i+1))
                    Check(a.X+a.Width<=b.X || b.X+b.Width<=a.X || a.Y+a.Height<=b.Y || b.Y+b.Height<=a.Y,"overlap");
            }
        }
        int[] widths=[540,640,869,870,939,940,959,960,1069,1070,1280,1920];
        foreach(int width in widths)
        {
            CheckDashboard(width,"Build","Stop","Ramp","more","camera","focus","section","grid","speeds","heights","Rise 50","Rise -50");
            Check(!Panel(width).Any(c=>c.Argument is "Board" or "Turn 15" or "manual" or "Rescue" or "flight"),"too many basic controls");
        }
        Click("section");
        Check(bridge.Cutaway && bridge.Camera.Level==-48,"collapsed hold button");
        foreach(int width in widths)
        {
            var panel=Panel(width);
            var section=panel.Single(c=>c.Argument=="section");
            Check(section.Caption=="机舱 -1" && section.Bounds.Width>=48 && !panel.Any(c=>c.Argument=="flight"),
                "hold button label or size "+width);
        }
        Click("section");
        Check(!bridge.Cutaway && bridge.Camera.Level==16 && Panel(1280).Single(c=>c.Argument=="section").Caption=="甲板",
            "collapsed deck return");
        Console.WriteLine("PASS collapsed hold toggle, return label and button size at 12 viewport widths");
        Click("heights");
        Check(KeyPress(Key.Escape) && !Panel(1280).Any(c=>c.Argument=="Alt 550"),"selector Escape");
        Click("speeds");
        foreach(int width in widths) CheckDashboard(width,"section","Cruise 20","Cruise 40","Cruise 75","Cruise 110","Cruise 150");
        Click("Cruise 40");
        Check(events.Single() is PilotCommand {Action:ActionKind.Cruise,Goal.X:40},"speed selector");
        events.Clear();
        Click("heights");
        foreach(int width in widths) CheckDashboard(width,"section","Alt 550","height","set");
        Click("Alt 550");
        Check(events.Single() is PilotCommand {Action:ActionKind.Alt,Goal.X:550},"height selector");
        events.Clear();
        Click("Rise -50");
        Check(events.Single() is PilotCommand {Action:ActionKind.Rise,Goal.X:-50},"height trim");
        events.Clear();
        var gauge=Panel(1280).Single(c=>c.Argument=="heights");
        Check(host.Wheel(gauge,new(gauge.Bounds.X+2,gauge.Bounds.Y+2),.5f) && events.Count==0,"fractional wheel");
        Check(host.Wheel(gauge,new(gauge.Bounds.X+2,gauge.Bounds.Y+2),1.5f) &&
            events.Single() is PilotCommand {Action:ActionKind.Rise,Goal.X:100},"altimeter wheel");
        events.Clear();
        Check(host.Wheel(gauge,new(gauge.Bounds.X+2,gauge.Bounds.Y+2),-1) &&
            events.Single() is PilotCommand {Action:ActionKind.Rise,Goal.X:-50},"wheel down");
        events.Clear();
        var speedGauge=Panel(1280).Single(c=>c.Argument=="speeds");
        Check(!host.Wheel(speedGauge,new(speedGauge.Bounds.X+2,speedGauge.Bounds.Y+2),1) && events.Count==0,"wheel leaked");
        Console.WriteLine("PASS instrument selectors, trim and native height gauge wheel");
        Click("more");
        foreach(int width in widths) CheckDashboard(width,"Build","Board","Leave","Stop","Ramp","inspect","rally","halt","Repath");
        Check(!KeyPress(Key.J) && host.KeyInputTaken(new(UiKeyInputKind.Down,Key.G,[],w.Snapshot,()=>w.Tick,events.Add){Shift=true}) && bridge.Cutaway && bridge.Camera.Level==-48,"hold shortcut");
        Click("section");
        Check(!bridge.Cutaway && bridge.Camera.Level==16,"deck return");
        Click("systems");
        foreach(int width in widths) CheckDashboard(width,"section","refuel","water","Rescue","energyPanel");
        Click("grid");
        foreach(int width in widths) CheckDashboard(width,"energy","feed","bank","aux","Station","refuel","deposit");
        Click("deposit");
        Check(events.Single() is ServiceOrder { Depot:true,Water:false } trip && trip.Who==a,"depot assignment");
        events.Clear();
        Console.WriteLine("PASS energy panel bounds and deposit order for selected crew at 12 widths");
        Click("deck");
        Click("rally");
        Check(events.Single() is PilotCommand {Action:ActionKind.Walk,Goal.Y:400} rally && rally.Who==a,"rally wrong passenger");
        Click("halt");
        Check(events.Last() is StopCommand stoppedCrew && stoppedCrew.Characters.SequenceEqual([a]),"stop wrong passenger");
        Click("inspect");
        Check(Vector2.Distance(bridge.Camera.Offset,new(Local(a).X,Local(a).Z))<.5f,"focus selection");
        Click("view");
        Click("focus");
        Click("free");
        foreach(int width in widths) CheckDashboard(width,"Build","focus","followCam","tail","layer","lock","autoCam");
        Click("systems");
        foreach(int width in widths) CheckDashboard(width,"Build","Lights","Station","Status","Rescue");
        events.Clear();
        Click("Rescue");
        Check(events.Count==0,"accidental all crew rescue");
        Click("deck");
        Click("systems");
        Click("Rescue");
        Check(events.Count==0,"rescue still armed after tab switch");
        Click("Rescue");
        Check(events.Single() is PilotCommand {Action:ActionKind.Rescue},"rescue confirm");
        events.Clear();
        Click("flight");
        foreach(int width in widths) CheckDashboard(width,"Cruise 40","Rise 50","Build","set","height");
        Click("more");
        Console.WriteLine("PASS HUD registration in both modes");
        Check(!w.Snapshot.CarrierFloors.First().Closed && w.Snapshot.CarrierFloors.Last().Nodes.Count==12,"open deck");
        PlannedBuilding Plan(string id,float x,float z,float size) =>
            new(id,Ship().ToWorld(new(x,16,z)),Ship().Rotation,BoundsSize:new(size,20,size));
        const string dummy="898-gamedata.base",gun="2881-gamedata.base",store="2940-gamedata.base";
        w.Commands.Enqueue(new PlaceBuildings([Plan(dummy,120,0,14),new PlannedBuilding(gun,Ship().ToWorld(Deck.Guns[1].Position),Ship().Rotation,BoundsSize:new(16,20,16)),Plan(store,60,0,40)]) { Tick=w.Tick });
        Tick();
        BuildSite Site(string record)=>w.Buildings.All.Single(x=>x.Record==record);
        Check(w.Buildings.All.Count==4 && w.Buildings.Towns.Count==0,"placement or town leak");
        var trainer=Site(dummy);
        var turret=Site(gun);
        Check(trainer.Carried!=null && turret.Carried!=null && Site(store).Carried!=null,"plans not mounted");
        // Supply test materials in the fixture only. The mod never completes a site itself.
        foreach(var s in new[]{trainer,turret,Site(store)})
        {
            foreach(var m in s.Materials) m.Delivered=m.Required;
            if (s!=trainer) { s.Complete=true; s.Progress=s.Target; production.Ensure(w,s); }
        }
        // Same horizontal point, but separated by the entire deck height.
        var below=w.Characters.Spawn(new CharacterHot { Position=trainer.Position with {Y=3500},
            WalkSpeed=30,MaxSpeed=60,Health=100 },new CharacterCold { IsPlayer=true,Faction=1 },w.Tick);
        var weather=new Meitou.Simulation.Weather.WeatherSystem(constants);
        var acid=HarmonyLib.AccessTools.Method(weather.GetType(),"AcidUnderfoot");
        bool Injured(CharacterId who)
        {
            var medical=MedicalState.Create(race,40);
            float total=medical.Parts.Sum(p=>p.Flesh-p.Stun);
            acid.Invoke(weather,[w,who.Slot,w.Characters.Cold(who.Slot),medical,race,
                new WeatherHere(default,0,10,0,0,0),true,1f,new List<(int,int)>()]);
            var after=medical.Parts.Sum(p=>p.Flesh-p.Stun);
            Console.WriteLine($"acid worker {who} aboard={w.Characters.Cold(who.Slot)?.Aboard!=null} before={total} after={after}");
            return after<total;
        }
        Check(!Injured(a) && Injured(below),"acid ground crossed the deck or failed on land");
        Console.WriteLine("PASS native acid underfoot injures barefoot worker below, spares deck crew");
        var before=trainer.Progress;
        w.Commands.Enqueue(new BuildOrder([below],trainer.Id){Tick=w.Tick});
        Tick(40);
        Check(trainer.Progress==before && w.Characters.Cold(below.Slot)!.Aboard==null,
            "worker built from under the deck");
        w.Commands.Enqueue(new StopCommand([below]){Tick=w.Tick});
        Tick();
        Console.WriteLine("PASS construction denied directly underneath a stocked deck site");
        Order(ActionKind.Speed,30);
        Order(ActionKind.Turn,80);
        Order(ActionKind.Alt,280);
        w.Commands.Enqueue(new BuildOrder([a],trainer.Id){Tick=w.Tick});
        w.Commands.Enqueue(new UseTurretOrder([b],turret.Id){Tick=w.Tick});
        bool detour=false;
        for(int i=0;i<1250;i++)
        {
            Tick();
            var p=Local(a);
            if (p.X>=40 && p.X<=80 && MathF.Abs(p.Z)>20) detour=true;
            Check(MathF.Abs(p.Y-16)<.01f && MathF.Abs(Local(b).Y-Deck.Height(Local(b).X,Local(b).Z))<1.1f,"crew drift");
            Check(Vector3.Distance(turret.Position,Ship().ToWorld(Deck.Guns[1].Position))<.01f,"turret drift");
        }
        Console.WriteLine($"fixture: builder={worker.BuildSite} progress={trainer.Progress}/{trainer.Target} gun={gunner.OperateSite} gunning={gunner.Operating} loc={Local(b)}");
        bridge.Sync(w.Snapshot,[a],Ship());
        UiMapInput Press(MouseButton button)=>new(UiMapInputKind.Press,new(new(0,0,700,700),new(0,0,700,700),0,1),
            w.Snapshot,()=>w.Tick,events.Add){Point=new(350,350),Button=button};
        Check(bridge.Drive && !bridge.Manual,"departure did not select navigation");
        var crewFrame=w.Snapshot.Characters.First(s=>s.Id==a);
        var flightFrame=w.Snapshot.Extra<ShipView>()!;
        bool full=false;
        ArmourChecks.Run(w,combat,Ship());
        var testHit=new CombatHit {Tick=w.Tick,Victim=a,Attacker=b,Source=CombatHitSource.Projectile,
            Damage=new HitDamage {Pierce=12},Part=1,VictimPosition=crewFrame.Position};
        var observe=HarmonyLib.AccessTools.Method(typeof(World),"ObserveCombatHit");
        observe.Invoke(w,[testHit]);
        Check(hitLines.Count==1 && hitLines[0].Contains($"victim={a}") && hitLines[0].Contains($"attacker={b}") &&
            hitLines[0].Contains("source=Projectile") && hitLines[0].Contains("pierce=12") && hitLines[0].Contains("part=1"),
            "ship observer "+string.Join(" ",hitLines));
        observe.Invoke(w,[testHit with {Victim=CharacterId.None}]);
        Check(hitLines.Count==1,"logged non-crew hit");
        Console.WriteLine("PASS world combat hit observer reports only ship victims with attacker, weapon state, height and damage");
        var oldFrame=w.PreviousSnapshot;
        var shipDraw=Preview.DrawPose(oldFrame,w.Snapshot,.25f)!.Value;
        ShipMotion.Prepare(oldFrame,w.Snapshot,.25f,shipDraw);
        var fromLocal=oldFrame.Extra<ShipView>()!.Roster.First(r=>r.Id==a).Local;
        var toLocal=flightFrame.Roster.First(r=>r.Id==a).Local;
        var wanted=shipDraw.ToWorld(Vector3.Lerp(fromLocal,toLocal,.25f)) with {Y=911};
        var misplaced=wanted+new Vector3(12,0,-13);
        Check(ShipMotion.Align(w.Snapshot,crewFrame,ref misplaced) && Vector3.Distance(misplaced,wanted)<.02f,
            "ship relative render alignment");
        float actualY=shipDraw.ToWorld(Vector3.Lerp(fromLocal,toLocal,.25f)).Y;
        var stale=misplaced with {Y=actualY+3.04f+.6f};
        Check(ShipMotion.Align(w.Snapshot,crewFrame,ref stale,actualY+3.04f) &&
            Math.Abs(stale.Y-actualY-.6f)<.005f && Math.Abs(ShipMotion.TakeVerticalCorrection()-30.4f)<.11f,
            "wrong height or stripped stance");
        ShipMotion.Observe(flightFrame);
        var tagType=typeof(ModMeshes).Assembly.GetType("Meitou.Game.Ui.StealthView",true)!;
        var tagView=System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(tagType);
        var tagMethod=HarmonyLib.AccessTools.Method(tagType,"TagAnchor");
        var behind=wanted with {X=wanted.X-10,Y=actualY+3};
        var head=(Vector3)tagMethod.Invoke(tagView,[crewFrame,behind])!;
        Check(Vector3.Distance(head,wanted with {Y=actualY+crewFrame.TagHeight})<.02f &&
            ShipMotion.TakeTags().Item1>0,"tag fell behind crew");
        var oldFeet=behind;
        ShipMotion.TagFeet(oldFrame.Characters.First(c=>c.Id==a),ref oldFeet);
        Check(oldFeet==behind,"modified a different snapshot's tag");
        Console.WriteLine("PASS native overhead anchor uses rendered hull pose and preserves tag height");
        Check(!ShipMotion.Align(oldFrame,crewFrame,ref misplaced),"other snapshot corrected");
        ShipMotion.Prepare(oldFrame,w.Snapshot,.25f,null);
        Check(!ShipMotion.Align(w.Snapshot,crewFrame,ref misplaced),"absent hull corrected");
        Console.WriteLine("PASS deck render corrects stale XYZ and preserves native stance, unmatched snapshots and absent hull");
        ShipMotion.Observe(flightFrame);
        ShipMotion.Animate(crewFrame,ref full);
        Check(full,"sparse crew animation");
        ShipMotion.Observe(flightFrame with {Underway=false});
        full=false;
        ShipMotion.Animate(crewFrame,ref full);
        Check(!full,"full rate while parked");
        Console.WriteLine("PASS full animation cadence during flight, original cadence at rest");
        Click("mode");
        bridge.Sync(w.Snapshot,[a],Ship());
        Check(!bridge.Drive && !host.MapInput(Press(MouseButton.Right)) && events.Count==0,"hijacked team map");
        Check(host.KeyInputTaken(new(UiKeyInputKind.Down,Key.G,[],w.Snapshot,()=>w.Tick,events.Add)) && bridge.Drive,"toggle G");
        Check(host.MapInput(Press(MouseButton.Right)) && events.Single() is PilotCommand {Action:ActionKind.Go},"map waypoint");
        Check(!host.MapInput(Press(MouseButton.Left)),"left press");
        Check(host.Dispatch(Panel(1280).Single(x=>x.Argument=="mode")) && !bridge.Drive,"restore team controls");
        Check(host.MapMarkers(new UiMapContext(w.Snapshot,0),_=>true).Count==1,"ship marker");
        Console.WriteLine("PASS G, right click map, ship marker, team controls");
        bool KeyPress(Key key)=>host.KeyInputTaken(new(UiKeyInputKind.Down,key,[],w.Snapshot,()=>w.Tick,events.Add));
        void Click(string arg)=>Check(host.Dispatch(Panel(1280).Single(x=>x.Argument==arg)),arg);
        events.Clear();
        bridge.Sync(w.Snapshot,[],Ship());
        Click("mode");
        Check(bridge.Drive && !bridge.Manual && !KeyPress(Key.W) && !KeyPress(Key.Q),"keyboard hijacked");
        var view=new Meitou.Game.Rendering.Frame.WorldCamera {Yaw=.5f,Pitch=.6f,Distance=500};
        bridge.ApplyView(view);
        Check(view.Target==Ship().Position+Vector3.UnitY*16 && view.Distance==1900 && view.Yaw==.5f,"free orbit follow");
        var next=new Deck(Ship().Position+new Vector3(100,35,60),Quaternion.CreateFromAxisAngle(Vector3.UnitY,1));
        bridge.Sync(w.Snapshot,[],next);
        view.Distance=400;
        view.Yaw=.9f;
        bridge.ApplyView(view);
        Check(view.Target==next.Position+Vector3.UnitY*16 && view.Distance==1520 && view.Yaw==.9f,"follow zoom");
        Click("aim");
        var target=Panel(1280).Single(c=>c.Argument=="pick");
        Check(target.Bounds.Contains(640,350) && !target.Bounds.Contains(640,10) && host.Dispatch(target),"click surface");
        Check(bridge.ResolvePending(_=>new Vector3(100,3500,250)) &&
            events.Single() is PilotCommand {Action:ActionKind.Go,Goal:{X:100,Y:250}},"no-selection navigation");
        Check(!bridge.ResolvePending(_=>Vector3.One) && !Panel(1280).Any(c=>c.Argument=="pick"),"double waypoint");
        Click("aim");
        Check(KeyPress(Key.Escape) && bridge.Drive && !Panel(1280).Any(c=>c.Argument=="pick"),"cancel aim");
        Click("camera");
        bridge.ApplyView(view);
        Check(Math.Abs(MathF.IEEERemainder(view.Yaw-1-MathF.PI,MathF.Tau))<.01f,"tail yaw");
        Click("camera");
        Click("more");
        for(int i=0;i<3;i++) bridge.Camera.Bounds(view.Target);
        view.Target=Vector3.One;
        bridge.ApplyView(view);
        Check(view.Target==Vector3.One,"free lens");
        Click("flight");
        Click("Turn 15");
        int afterPress=events.Count;
        bridge.Repeat(.2,true);
        Check(events.Count==afterPress,"wheel tap repeated");
        bridge.Repeat(.25,true);
        bridge.Repeat(.4,false);
        bridge.Repeat(.4,true);
        Check(events.Count==afterPress+1 && events.Last() is PilotCommand {Action:ActionKind.Turn,Goal.X:3},"held wheel");
        Click("manual");
        Check(events.Last() is DirectControl {Enabled:true},"missing direct helm signal");
        foreach(var key in new[]{Key.W,Key.A,Key.S,Key.D,Key.Q,Key.E})
            Check(!host.KeyInputTaken(new(UiKeyInputKind.Down,key,[],w.Snapshot,()=>w.Tick,events.Add){Alt=true}),
                "alt movement intercepted");
        Check(bridge.Manual && KeyPress(Key.W) && events.Last() is PilotCommand { Action:ActionKind.Throttle },"manual throttle");
        foreach(int width in widths)
            CheckDashboard(width,"mode","aim","manual","Stop","camera","focus","section","Cruise 40","Rise 50","set","Turn 15");
        Check(KeyPress(Key.Escape) && !Panel(1280).Any(c=>c.Argument=="manual") && bridge.Drive,"Esc did not collapse");
        Console.WriteLine("PASS dashboard four pages, 540-1920px, crew actions and guarded rescue");
        Click("mode");
        Check(!bridge.Drive && !bridge.Manual && !KeyPress(Key.W) && events.Last() is DirectControl {Enabled:false},"manual exit");
        Console.WriteLine("PASS direct drive entered and released, Alt movement and lift keys ignored");
        Console.WriteLine("PASS click drive, no-selection waypoint, camera follow/zoom/tail/free, opt-in keys and exit");
        CameraChecks.Run();
        if (Environment.GetEnvironmentVariable("SKY_HUD_PREVIEW") is {Length:>0} output)
        {
            bridge.Sync(w.Snapshot,[a,b],Ship());
            var captures=new Dictionary<string,object>();
            void Capture(string page)
            {
                foreach(int width in widths)
                    captures[page+width]=Panel(width).Select(c=>new {c.Argument,c.Properties,c.Caption,c.Background,c.TextColour,c.TextScale,c.Bounds}).ToArray();
            }
            Capture("bar");
            Click("speeds");
            Capture("speed");
            Click("heights");
            Capture("alt");
            Click("heights");
            Click("more");
            Capture("deck");
            Click("view");
            Capture("view");
            Click("systems");
            Capture("systems");
            Click("mode");
            Click("more");
            Capture("flight");
            File.WriteAllText(output,System.Text.Json.JsonSerializer.Serialize(captures,new System.Text.Json.JsonSerializerOptions {IncludeFields=true}));
        }
        Check(detour,"walk through storage");
        Check(trainer.Progress>0,"no native building progress");
        Check(gunner.OperateSite==turret.Id && gunner.Operating && Local(b).Y< -47,"gun not manned");
        trainer.Progress=trainer.Target;
        trainer.Complete=true;
        production.Ensure(w,trainer);
        Order(ActionKind.Walk,0);
        w.Commands.Enqueue(new OperateOrder([a],trainer.Id){Tick=w.Tick});
        Tick(260);
        Check(worker.OperateSite==trainer.Id && worker.Operating,"native training failed");
        Check(MathF.Abs(Ship().Position.Y-3780)<1,"altitude");
        Order(ActionKind.Cruise,150);
        Order(ActionKind.Alt,1050);
        using (var save=new MemoryStream())
        {
            flight.Write(save);
            var restored=new Flight(Console.WriteLine);
            var prod=new ProductionSystem(db,constants,BodyOptions.Default,items,null);
            var cons=new ConstructionSystem(db,constants,BodyOptions.Default,items,[],"player");
            using var copy=new World(new WorldSettings {Threads=1},ground,[cons,prod,restored]);
            copy.Player.Faction=1;
            foreach (var id in new[]{a,b})
            {
                var rider=copy.Characters.Spawn(new CharacterHot { Position=w.Characters.Previous[id.Slot].Position, WalkSpeed=30, MaxSpeed=60, Health=100 },
                    new CharacterCold { IsPlayer=true, Faction=1 },copy.Tick);
                Check(copy.LastingIds.GetOrGive(rider)==w.Characters.Cold(id.Slot)!.LastingId,"crew saved id");
            }
            foreach (var s in w.Buildings.All)
                copy.Buildings.Add(new BuildSite { Id=s.Id,Record=s.Record,Position=s.Position,Rotation=s.Rotation,
                    InNoTown=true, Materials=[],Owner=1,Complete=true,CustomName=s.CustomName });
            save.Position=0;
            restored.Read(save);
            copy.RunTick();
            Check(copy.Buildings.All.Count==4 && copy.Buildings.All.All(s=>s.Carried?.Carrier==Deck.Id && s.Stowed),"lost mounted building");
            Check(copy.Characters.Cold(0)!.Aboard!=null && copy.Characters.Cold(1)!.Aboard!=null,"lost crew");
            Check(copy.Snapshot.Extra<ShipView>() is {Cruise:150,Altitude:1050},"extended flight settings lost");
            Console.WriteLine("PASS simulated reload: two riders, four native buildings, 105m and fastest cruise");
        }
        Order(ActionKind.Cruise,40);
        Order(ActionKind.Alt,280);
        Order(ActionKind.Go,2000,z:2200);
        Tick(3800);
        Check(Vector2.Distance(new(Ship().Position.X,Ship().Position.Z),new(2000,2200))<6,"navigation");
        Order(ActionKind.Land);
        Tick(260);
        Check(MathF.Abs(Ship().Position.Y-3655)<1,"landing");
        Console.WriteLine($"gun active={gunner.Gunning} post={combat.TurretOf(turret.Id)}");
        Order(ActionKind.Alt,80);
        Order(ActionKind.Speed,5);
        // This berth now deploys the wind arms automatically. Wait for
        // retraction and actual motion before measuring a moving shot.
        for(int i=0;i<160 && w.Snapshot.Extra<ShipView>()!.Speed<=0;i++) Tick();
        Check(w.Snapshot.Extra<ShipView>() is {Speed:>0,Station:false,Fold:0,Moor:0},"departure after wind retraction");
        var aim=Ship().ToWorld(new(-240,-48,1014)) with { Y=3500 };
        var enemy=w.Characters.Spawn(new CharacterHot { Position=aim, Health=100 },
            new CharacterCold { Race=race, Faction=2, Name="Target", Stats=new CharacterStats(), Medical=MedicalState.Create(race,40) },w.Tick);
        Tick(3);
        var under=turret.Position-Vector3.Transform(Vector3.UnitZ*5,Ship().Rotation);
        var close=w.Characters.Spawn(new CharacterHot {Position=under with {Y=3500},Health=100},
            new CharacterCold {Race=race,Faction=2,Name="Below",Stats=new CharacterStats(),Medical=MedicalState.Create(race,40)},w.Tick);
        Tick(2);
        var post=combat.TurretOf(turret.Id)!.Value;
        foreach(float dz in new[]{2,0,-2})
        {
            var offset=new Vector3(0,-300,dz);
            Check(TurretFormulas.Arc(Vector3.UnitZ,offset)==(dz>0 ? 1 : .1f),"native turret arc changed");
            Check(TurretFormulas.Arc(DeckGunnery.Sight(Vector3.UnitZ),offset)==1,"ship arc lost crossing target");
        }
        Check(TurretFormulas.Arc(DeckGunnery.Sight(Vector3.UnitZ),new(0,-300,-100))<1,"rear penalty removed");
        Console.WriteLine("PASS native and ship arc across nadir, rear penalty retained");
        var chosen=combat.GunTarget(w,b.Slot,post.Position,post.Yaw,1000,CharacterId.None);
        Check(chosen==close.Slot,$"ship turret chose {chosen}, expected below {close.Slot}, forward {enemy.Slot}");
        Console.WriteLine("PASS ship turret picks closer enemy below over distant forward target");
        var beforeShot=turret.Position;
        int priorShots=combat.ProjectilesFired;
        w.Commands.Enqueue(new ShootAtOrder([b],enemy){Tick=w.Tick});
        for(int i=0;i<1400 && combat.ProjectilesFired==priorShots;i++) Tick();
        Console.WriteLine($"weapon fired={combat.ProjectilesFired} gun={gunner.Gunning} row={gunner.Running?.Row} turret={combat.TurretOf(turret.Id)}");
        Check(combat.ProjectilesFired>priorShots && Vector3.Distance(beforeShot,turret.Position)>0.01f,"moving turret failed to fire");
        Console.WriteLine("PASS port inner bow turret, stair descent and moving shot");
        Order(ActionKind.Land);
        Tick(150);
        priorShots=combat.ProjectilesFired;
        w.Commands.Enqueue(new ShootAtOrder([b],close){Tick=w.Tick});
        for(int i=0;i<1600 && combat.ProjectilesFired==priorShots;i++) Tick();
        Check(combat.ProjectilesFired>priorShots && w.Snapshot.Projectiles.Any(p=>p.Shooter==b && p.Direction.Y<-.90f),"missing downward shot");
        Console.WriteLine("PASS native downward shot at enemy below deck gun");
        Order(ActionKind.Leave,who:b);
        Order(ActionKind.Leave);
        Check(worker.Aboard!=null && gunner.Aboard!=null && w.Buildings.All.Count==4,"stowed shortcut");
        Order(ActionKind.Ramp);
        Tick(110);
        Order(ActionKind.Leave,who:b);
        Order(ActionKind.Leave);
        Tick(3000);
        Check(worker.Aboard==null && gunner.Aboard==null,"ground walk after landing");
        Order(ActionKind.Board);
        Tick(1800);
        bridge.Sync(w.Snapshot,[a],Ship());
        Check(!bridge.Drive,"unexpected parked mode");
        Order(ActionKind.Takeoff);
        bridge.Sync(w.Snapshot,[a],Ship());
        Check(bridge.Drive,"explicit takeoff still in team mode");
        Tick(160);
        Check(worker.Aboard!=null && Ship().Position.Y>=3689,"takeoff");
        Order(ActionKind.Land);
        bridge.Sync(w.Snapshot,[a],Ship());
        Check(bridge.Drive,"premature landing mode");
        Tick(180);
        bridge.Sync(w.Snapshot,[a],Ship());
        Check(!bridge.Drive && !bridge.Manual,"landing still driving");
        Order(ActionKind.Ramp);
        Tick(110);
        Check(w.Snapshot.Extra<ShipView>() is {Extension:1,Fold:1,Parked:true},"gangway deployment");
        var deployed=w.Snapshot.Extra<ShipView>()!;
        events.Clear();
        bridge.Sync(w.Snapshot,[a],Ship());
        Check(!host.MapInput(Press(MouseButton.Right)),"parked team map click consumed");
        Click("mode");
        bridge.Sync(w.Snapshot,[a],Ship());
        var parkedClick=new UiPickContext(default,Ship().Position,-Vector3.UnitY,UiPickPurpose.Target,
            [a],false,w.Snapshot,_=>false,w.Tick,events.Add);
        Check(bridge.Drive && bridge.Press(parkedClick) && !bridge.ResolvePending(_=>Vector3.One) &&
            host.MapInput(Press(MouseButton.Right)) && events.Count==0,"parked waypoint queued");
        Click("aim");
        Click("pick");
        Check(!bridge.ResolvePending(_=>Vector3.One) && events.Count==0,"parked aimed launch");
        Click("mode");
        Console.WriteLine("PASS launch and berth modes, manual override, parked ground, map and aimed clicks");

        var segments=new Rig(".").Animate(Ship(),deployed,.02f);
        Check(segments.Count(p=>p.Mesh.EndsWith("Runner.mesh"))==Rig.Stages &&
            Vector3.Distance(segments.Last(p=>p.Mesh.EndsWith("Shoe.mesh")).Transform.Translation,deployed.Foot)<.01f &&
            Math.Abs(deployed.Foot.Y-3500)<.1f,"stair foot mismatch");
        var parts=new Rig(".");
        var prev=Ship().ToWorld(ShipView.Gate);
        for(int j=0;j<=100;j++)
        {
            var frame=parts.Animate(Ship(),deployed with {Extension=j/100f,Fold=j/100f},.016f);
            var arms=frame.Where(m=>m.Mesh.EndsWith("Spar.mesh")).ToArray();
            var rods=frame.Where(m=>m.Mesh.EndsWith("Piston.mesh")).ToArray();
            var jacks=frame.Where(m=>m.Mesh.EndsWith("Jack.mesh")).ToArray();
            Check(arms.Length==4 && rods.Length==8 && jacks.Length==8,"lift frame count");
            for(int n=0;n<8;n++)
            {
                var pin=Vector3.Transform(new Vector3(0,63,n%2==0 ? -15 : 15),arms[n/2].Transform);
                var axis=jacks[n].Transform;
                float length=Vector3.Distance(axis.Translation,pin);
                Check(length is >66 and <129 && Vector3.Distance(pin,rods[n].Transform.Translation)<.01f &&
                    Vector3.Distance(pin,Vector3.Transform(Vector3.UnitY*length,axis))<.01f,"detached lift cylinder");
            }
            var shoe=frame.Single(p=>p.Mesh.EndsWith("Shoe.mesh")).Transform.Translation;
            Check(frame.Count(p=>p.Mesh.EndsWith("Runner.mesh") && Math.Abs(p.Transform.GetDeterminant()-1)<.001f)==Rig.Stages &&
                Vector3.Distance(prev,shoe)<25,"gangway discontinuity at "+j);
            prev=shoe;
        }
        Console.WriteLine("PASS 101 gangway frames with rigid treads and eight connected lift cylinders");
        void ClickStair(ActionKind expected)
        {
            var point=Vector3.Lerp(Ship().ToWorld(ShipView.Gate),deployed.Foot,.6f);
            var issued=new List<SimCommand>();
            UiPickContext Pick(bool blocked)=>new(default,point+500*Vector3.UnitY,-Vector3.UnitY,UiPickPurpose.Target,
                [a],false,w.Snapshot,_=>blocked,w.Tick,issued.Add);
            Preview.Press(Pick(true));
            Check(issued.Count==0 && Preview.Press(Pick(false)) && issued.Single() is PilotCommand cmd &&
                cmd.Action==expected,"stair click "+expected);
            w.Commands.Enqueue(issued.Single());
            Tick();
        }
        ClickStair(ActionKind.Leave);
        Order(ActionKind.Go,2000,z:2600);
        Order(ActionKind.Takeoff);
        Check(w.Snapshot.Extra<ShipView>()!.Parked,"took off under passenger");
        Tick(2400);
        Check(worker.Aboard==null && Local(a).Z>ShipView.Gate.Z && Math.Abs(Local(a).X)<.1f,"bow gangway exit");
        ClickStair(ActionKind.Board);
        Tick(2400);
        Check(worker.Aboard!=null && Math.Abs(Local(a).Y-16)<.1f,"gangway reboard");
        var shore=deployed.Foot+Vector3.Transform(new Vector3(160,0,100),Ship().Rotation);
        var move=new UiPickContext(default,shore+Vector3.UnitY*500,-Vector3.UnitY,UiPickPurpose.Target,
            [a],false,w.Snapshot,_=>false,w.Tick,_=>throw new Exception("ground was captured"));
        Check(!Preview.Press(move),"ground move not passed to Meitou");
        worker.RunSpeed=SpeedMode.Free;
        w.Commands.Enqueue(new MoveOrder([a],shore){Tick=w.Tick});
        bool onRamp=false;
        for(int i=0;i<1600 && worker.Aboard!=null;i++)
        {
            Tick();
            if (Local(a).Z>ShipView.Gate.Z+20 && Local(a).Y>0)
            {
                onRamp=true;
                Check(Math.Abs(worker.Aboard!.Walk.Length()-60)<.1f,"ramp forced to walk");
            }
        }
        Tick(160);
        Check(onRamp && worker.Aboard==null && Vector3.Distance(w.Characters.Previous[a.Slot].Position,shore)<20,
            $"ground continuation failed {Local(a)} destination={shore}");
        ClickDeck(new(-90,140),a);
        Tick(1600);
        Check(worker.Aboard!=null && Vector3.Distance(Local(a),new(-90,16,140))<1,"custom shore reboard");
        Console.WriteLine("PASS ground click, running descent, native onward movement, reboard");
        Order(ActionKind.Takeoff);
        Tick(240);
        Check(w.Snapshot.Extra<ShipView>() is {Extension:0,Fold:0,Parked:false},"takeoff retraction");
        Order(ActionKind.Walk,-240,a,675);
        Tick(1600);
        Check(Vector3.Distance(Local(a),new(-240,-48,675))<1,"bow route");
        var routes=new DeckRoutes();
        bool Across()=>routes.Route(Deck.Point(100,-500),Deck.Point(240,-846),0,new());
        Check(!Across(),"unbuilt crossing");
        routes.Rebuild([-150]);
        Check(Across(),"built crossing");
        routes.Rebuild([]);
        Check(!Across(),"removed crossing");
        Order(ActionKind.Build);
        w.Commands.Enqueue(new PlaceBuildings([Plan(Deck.Stair,-150,-584,42)]){Tick=w.Tick});
        Tick();
        var stair=Site(Deck.Stair);
        Check(w.Snapshot.Extra<ShipView>()!.Stairs.Length==0,"blueprint already passable");
        Check(stair.Materials.Sum(m=>m.Required)==4,"stair materials");
        foreach(var mat in stair.Materials) mat.Delivered=mat.Required;
        stair.Progress=stair.Target-.001f;
        w.Buildings.Touch();
        Order(ActionKind.Build);
        w.Commands.Enqueue(new BuildOrder([a],stair.Id){Tick=w.Tick});
        for(int i=0;i<2000 && !stair.Complete;i++) Tick();
        Check(stair.Complete && Math.Abs(Local(a).Y-16)<.01f,"engineer failed to finish stern stair from main deck "+Local(a));
        Tick(2);
        Check(w.Snapshot.Extra<ShipView>()!.Stairs.Length==1,"missing completed stair");
        Order(ActionKind.Walk,240,a,-846);
        Tick(3000);
        Check(Vector3.Distance(Local(a),new(240,-48,-846))<1,"stern route");
        foreach(var sternGoal in new[]{new Vector2(0,-666),new(-100,-690),new(175,-678),new(0,-750)})
        {
            ClickDeck(sternGoal,a);
            Tick(600);
            Check(Vector3.Distance(Local(a),new(sternGoal.X,-48,sternGoal.Y))<1,"missed stern centre "+Local(a));
        }
        Console.WriteLine("PASS in-world walk clicks across the inner half of the stern gallery");
        Console.WriteLine("PASS gangway, interlock, upper-deck stair construction and both gun galleries");
        Order(ActionKind.Land);
        Tick(380);
        Order(ActionKind.Build);
        w.Commands.Enqueue(new PlaceBuildings([Plan(BallTurret.Id,0,-450,30)]){Tick=w.Tick});
        Tick();
        var belly=Site(BallTurret.Id);
        Check(belly.Carried!=null && belly.Materials.Any(),"ball mounting");
        foreach(var mat in belly.Materials) mat.Delivered=mat.Required;
        belly.Complete=true;
        belly.Progress=belly.Target;
        production.Ensure(w,belly);
        w.Buildings.Changed();
        Order(ActionKind.Build);
        worker.Race=race;
        worker.Stats=new CharacterStats();
        worker.Medical=MedicalState.Create(race,40);
        ClickDeck(new(0,-448),a);
        for(int i=0;i<1800 && worker.Gunning!=belly.Id;i++) Tick();
        Tick(30);
        Check(worker.Gunning==belly.Id && Math.Abs(Local(a).Y-16)<.5f,"remote turret operator "+Local(a));
        void NightLamp(bool lit)
        {
            var sight=new Meitou.Simulation.Perception.SightMap();
            var type=sight.GetType();
            HarmonyLib.AccessTools.Method(type,"Update").Invoke(sight,[w]);
            HarmonyLib.AccessTools.Property(type,"Daylight").SetValue(sight,0f);
            var at=w.Characters.Previous[a.Slot].Position;
            var light=HarmonyLib.AccessTools.Method(type,"LightOf").CreateDelegate<Func<int,Vector3,bool,float>>(sight);
            float level=light(a.Slot,at,true);
            var request=HarmonyLib.AccessTools.Method(type,"Light").CreateDelegate<Func<int,float>>(sight);
            request(a.Slot);
            HarmonyLib.AccessTools.Method(type,"SampleLights").Invoke(sight,[w,(w.Characters.HighWater+511)/512]);
            float received=request(a.Slot);
            var sampled=(System.Collections.IList)HarmonyLib.AccessTools.Field(type,"_carried").GetValue(sight)!;
            var sv=w.Snapshot.Extra<ShipView>()!;
            Console.WriteLine($"night sample={level} received={received} collected={sampled.Count} lights={sv.Lights} powered={string.Join(",",sv.PoweredGuns)}");
            Check(Math.Abs(received-level)<.01f && sampled.Count==(lit ? 1 : 0),"native illumination mismatch");
            if (lit) Check(w.Snapshot.Characters.Any(c=>c.Turret is {Angles:{Length:>=2}} gun && gun.Key==worker.Gunning),
                "mounted gun absent from render snapshot");
            Check((lit ? level>=1 : level==0) && light(a.Slot,at+Vector3.UnitY*100,true)==0,
                $"gunner light={level} expected={lit} operator={worker.Operating} gun={worker.Gunning} at={Local(a)}");
        }
        NightLamp(true);
        Order(ActionKind.Lights);
        NightLamp(false);
        Order(ActionKind.Lights);
        Order(ActionKind.Station);
        int dryShots=combat.ProjectilesFired;
        var underneath=w.Characters.Spawn(new CharacterHot { Position=belly.Position with {Y=3500},Health=100 },
            new CharacterCold {Race=race,Faction=2,Name="Belly target",Stats=new CharacterStats(),Medical=MedicalState.Create(race,40)},w.Tick);
        Tick(2);
        Tick(300);
        Check(w.Snapshot.Extra<ShipView>() is {Supply:0,Shortfall:>0} && combat.ProjectilesFired==dryShots &&
            worker.Gunning==belly.Id && !w.Snapshot.Extra<ShipView>()!.Barrels.Any(b=>b.Site==belly.Id),"unpowered turret fired, spun or lost operator");
        NightLamp(false);
        Order(ActionKind.Station);
        Tick(125);
        NightLamp(true);
        Console.WriteLine("PASS 300 ticks at zero power, turret held and operator retained");
        var mount=combat.TurretOf(belly.Id)!.Value;
        Check(combat.GunTarget(w,a.Slot,mount.Position,mount.Yaw,1200,CharacterId.None)==underneath.Slot,"ball auto target below");
        Check(!flight.Screened(w,a,underneath) && flight.Screened(w,underneath,a),"remote sight or exposed gunner");
        bool down=false;
        for(int i=0;i<1600 && !down;i++)
        {
            Tick();
            down=w.Snapshot.Projectiles.Any(p=>p.Shooter==a && p.Direction.Y<-.95f);
        }
        Tick();
        Check(down,$"belly gun stalled {combat.TurretOf(belly.Id)} {worker.Gunning} power={w.Snapshot.Extra<ShipView>()!.Supply}");
        Check(Math.Abs(MathF.IEEERemainder(w.Characters.Previous[a.Slot].Yaw-mount.Yaw,MathF.Tau))<.01f,"gunner turned off console");
        var barrelSnapshot=w.Snapshot.Extra<ShipView>()!.Barrels;
        var first=barrelSnapshot.Single(b=>b.Site==belly.Id);
        var live=first.At(w.Tick,w.TickSeconds);
        Check(live.Angle>0 && live.Velocity>0 && first.Tick<=w.Tick,"belly gun motor did not start");
        var driveTest=new BarrelDrive("test",300,0,0);
        const float dt=1f/30;
        Check(driveTest.At(300,dt)==(0f,0f) && driveTest.At(304,dt).Velocity is >0 and <1 &&
            driveTest.At(315,dt).Velocity==1,"barrel acceleration");
        var burst=driveTest.Fire(315,dt);
        Check(burst.At(315,dt)==driveTest.At(315,dt) && burst.At(332,dt).Velocity==1 &&
            burst.At(349,dt).Velocity is >0 and <1,"barrel continuity or coasting");
        var atRest=burst.At(390,dt);
        Check(atRest.Velocity<1e-5f && burst.At(500,dt)==atRest &&
            Math.Abs(MathF.IEEERemainder(burst.Fire(500,dt).Phase-atRest.Angle,MathF.Tau))<1e-5f,
            "barrel snapped on stopping or restarting");
        Console.WriteLine("PASS per-gun acceleration, sustained burst, coast, retained phase and restart");
        Console.WriteLine("PASS deck console right click, operator arrival and automatic belly shot");
        var wing=new TurretCatalog(db).Get(BallTurret.Wing)!;
        Check(wing.Gun.NumShots==6 && wing.Gun.Range==1200 && wing.Gun.ShotSpeed==1000 &&
            wing.Gun.AimSpeed==1 && wing.Damage==90 && wing.Parts[0].Offset.Y==-38,"MkII calibration");
        w.Commands.Enqueue(new StopCommand([a]){Tick=w.Tick});
        Tick(30);
        Order(ActionKind.Build);
        // Isolate the ranged trial from this fixture's earlier close enemies.
        foreach(var previousTarget in new[]{enemy,close,underneath}) w.Characters.Remove(previousTarget);
        var socket=BallTurret.Stations[0];
        w.Commands.Enqueue(new PlaceBuildings([new PlannedBuilding(BallTurret.Wing,Ship().ToWorld(socket.Position),Ship().Rotation,
            BoundsSize:new(32,16,32))]){Tick=w.Tick});
        Tick();
        var pod=Site(BallTurret.Wing);
        foreach(var mat in pod.Materials) mat.Delivered=mat.Required;
        pod.Complete=true;
        pod.Progress=pod.Target;
        production.Ensure(w,pod);
        w.Buildings.Changed();
        Order(ActionKind.Build);
        Tick(10);
        ClickDeck(new(socket.Position.X,socket.Position.Z),a);
        for(int i=0;i<2100 && worker.Gunning!=pod.Id;i++) Tick();
        Check(worker.Gunning==pod.Id,"wing station not reached "+Local(a));
        var farPoint=(pod.Position+Vector3.Transform(new Vector3(-660,0,880),Ship().Rotation)) with { Y=3500 };
        var remote=w.Characters.Spawn(new CharacterHot { Position=farPoint,Health=100 },
            new CharacterCold {Race=race,Faction=2,Name="Far",Stats=new CharacterStats(),Medical=MedicalState.Create(race,40)},w.Tick);
        Tick(2);
        var farPost=combat.TurretOf(pod.Id)!.Value;
        Check(combat.GunTarget(w,a.Slot,farPost.Position,farPost.Yaw,wing.Gun.Range,CharacterId.None)==remote.Slot,
            "automatic 110m target choice");
        var expected=Vector3.Normalize(farPoint+13*Vector3.UnitY-pod.Position+38*Vector3.UnitY);
        bool farShot=false;
        for(int i=0;i<1200 && !farShot;i++)
        {
            Tick();
            farShot=w.Snapshot.Projectiles.Any(p=>p.Shooter==a && Vector3.Dot(p.Direction,expected)>.999f);
        }
        Tick();
        NightLamp(true);
        Console.WriteLine("PASS native night illumination at both gun consoles, light switch, power loss and distance");
        Check(farShot,$"110m shot failed {worker.Gunning} {combat.TurretOf(pod.Id)}");
        var gunnerError=MathF.IEEERemainder(w.Characters.Previous[a.Slot].Yaw-farPost.Yaw,MathF.Tau);
        Check(Math.Abs(gunnerError)<.01f,$"gunner turned with wing turret {gunnerError}");
        Check(w.Snapshot.Extra<ShipView>()!.Barrels.Any(b=>b.Site==pod.Id) &&
            first==barrelSnapshot.Single(b=>b.Site==belly.Id),"wing motor missing or mutated an old snapshot");
        Console.WriteLine("PASS six-shot wing turret, fixed gunner and 110m oblique automatic shot");
        ClickDeck(new(0,380),a);
        Tick(640);
        Check(worker.Gunning==null && Vector3.Distance(Local(a),new(0,16,380))<1,
            $"gunner stuck on bow wing {Local(a)} {worker.Gunning}");
        NightLamp(false);
        Console.WriteLine("PASS click off active wing turret, turn off work lamp and climb back to main deck");
        w.Commands.Enqueue(new AddJob([a],Meitou.Data.Gameplay.Ai.TaskType.ManATurretPlayerJob,pod.Id){Tick=w.Tick});
        duty.Who=a;
        for(int i=0;i<1500 && worker.Gunning!=pod.Id;i++) Tick();
        Check(worker.Gunning==pod.Id,"guard job not started "+worker.Jobs.Count);
        ClickDeck(new(-242,605),a);
        Tick(24);
        ClickDeck(new(-232,582),a);
        Tick(20);
        ClickDeck(new(0,380),a);
        var destination=new Vector3(0,16,380);
        for(int i=0;i<640 && Vector3.Distance(Local(a),destination)>1;i++) Tick();
        Check(Vector3.Distance(Local(a),destination)<=1 && worker.Gunning==null,
            $"permanent guard reclaimed walk {Local(a)} {worker.Running} {worker.OperateSite}");
        for(int i=0;i<1000 && worker.Gunning!=pod.Id;i++) Tick();
        Check(worker.Gunning==pod.Id && worker.Jobs.Count>0,"guard duty not restored");
        Console.WriteLine("PASS permanent guard exits bow on manual walk, returns to duty after arrival");
        {
            var trial=new Flight(Console.WriteLine);
            var prod=new ProductionSystem(db,constants,BodyOptions.Default,items,null);
            var cons=new ConstructionSystem(db,constants,BodyOptions.Default,items,[],"player");
            using var lab=new World(new WorldSettings {Threads=1},ground,[cons,prod,trial]);
            lab.Player.Faction=1;
            lab.Research.Set(db,["5359-gamedata.base"]);
            var test=lab.Characters.Spawn(new CharacterHot {Position=new(1000,3500,1000),WalkSpeed=30,MaxSpeed=60,Health=100},
                new CharacterCold {IsPlayer=true,Faction=1},lab.Tick);
            string Key(int n)=>n+"-SkyFortressLab.mod";
            void Send(ActionKind a,int steps=1)
            {
                lab.Commands.Enqueue(new PilotCommand(a,test){Tick=lab.Tick});
                for(int i=0;i<steps;i++) lab.RunTick();
            }
            var hull=cons.PlaceSites(lab,[new(Key(100005),new(1000,3500,1000),Quaternion.Identity,BoundsSize:new(100,30,100))],complete:true).Single()!;
            lab.RunTick();
            Check(hull.Carried!=null && hull.Stowed && lab.Snapshot.Extra<ShipView>()!.Parked,"built hull");
            Send(ActionKind.Build);
            PlannedBuilding Unit(int n,float x)=>new(Key(n),new(1000+x,3671,1150),Quaternion.Identity,BoundsSize:new(50,20,50));
            lab.Commands.Enqueue(new PlaceBuildings([Unit(100009,-180),Unit(100012,-60),Unit(100014,60)]){Tick=lab.Tick});
            lab.RunTick();
            foreach(var site in lab.Buildings.All.Where(s=>!s.Complete))
            {
                foreach(var item in site.Materials) item.Delivered=item.Required;
                site.Complete=true; site.Progress=site.Target; prod.Ensure(lab,site);
            }
            Machine Read(int id)=>lab.Machines.Find(lab.Buildings.All.Single(s=>s.Record==Key(id)).Id)!;
            var motor=Read(100009);
            var tank=Read(100014);
            var cell=Read(100012);
            motor.PowerOn=cell.PowerOn=tank.PowerOn=true;
            cell.Charge=0;
            Send(ActionKind.Build);
            for(int i=0;i<1500;i++) lab.RunTick();
            var parked=lab.Snapshot.Extra<ShipView>()!;
            Console.WriteLine($"power={parked.Supply} charge={cell.Charge} water={tank.Output?.Count}+{tank.Output?.Progress} rain={tank.Rain} function={tank.Data.Function} rate={tank.Data.Rate} yield={tank.Yield} auto={tank.Data.Unattended}");
            Check(parked.Sites==4 && parked.Station && parked.Charging && parked.Supply==2000 && cell.Charge>0,"automatic wind generation");
            Check(tank.Output!.Count>0,"pump output");
            float stored=cell.Charge;
            for(int i=0;i<30;i++) lab.RunTick();
            float gain=cell.Charge-stored;
            Check(Math.Abs(gain-60)<.1f && cell.Store==12000,"bank charging rate "+gain);
            lab.PhysicsSpeed=3;
            stored=cell.Charge;
            for(int i=0;i<90;i++) lab.RunTick();
            Check(Math.Abs(cell.Charge-stored-3*gain)<.1f,"3x charging");
            lab.PhysicsSpeed=1;
            Console.WriteLine("PASS 60 storage per simulated second and 3x charge over 90 ticks");
            Send(ActionKind.Takeoff);
            Check(lab.Snapshot.Extra<ShipView>() is {Station:false,Charging:false,Supply:0,Fold:>0},"wind still charging while folding");
            Console.WriteLine("PASS automatic moored charging and immediate wind shutdown before ascent");
            motor.Inputs[0].Count=2;
            for(int i=0;i<249;i++) lab.RunTick();
            var air=lab.Snapshot.Extra<ShipView>()!;
            Console.WriteLine($"motor={air.Supply} fuel={motor.Inputs[0].Count}+{motor.Inputs[0].Level} usage={motor.Usage}");
            Check(air.Supply==5000 && motor.Inputs[0].Count<2,"fuel use");
            var rig=new Rig("test/mods/SkyFortressLab/buildings/SkyFortress");
            Check(ShipTown.Intake(false,default,.4f)==.4f && ShipTown.Intake(false,Meitou.Data.World.WeatherAffecting.Acid,1)==0 &&
                ShipTown.Intake(true,default,0)==1,"rain intake");
            Check(parked.Intakes.Any(p=>p.Y< -130) && air.Intakes.Length==0,"suction deployment");
            var suction=rig.Animate(new Deck(parked.Position,Quaternion.Identity),parked,.01f);
            Check(suction.Count(m=>m.Mesh.EndsWith("FBSkyHose.mesh"))==12 &&
                suction.Count(m=>m.Mesh.EndsWith("FBSkyStrainer.mesh"))==1,"pump geometry");
            var testPose=new Deck(parked.Position,Quaternion.CreateFromAxisAngle(Vector3.UnitY,.87f));
            foreach(float amount in new[]{.2f,.6f,1f})
            {
                var ends=new Vector3[]{new(-168,-227,-250),new(168,-227,-250)};
                var pipes=rig.Animate(testPose,parked with {Intakes=ends,Moor=amount},.01f);
                var hoses=pipes.Where(p=>p.Mesh.EndsWith("FBSkyHose.mesh")).ToArray();
                var filters=pipes.Where(p=>p.Mesh.EndsWith("FBSkyStrainer.mesh")).ToArray();
                for(int i=0;i<2;i++)
                {
                    var tip=testPose.ToWorld(new(i==0 ? -160 : 160,-90,-245));
                    for(int j=0;j<12;j++)
                    {
                        var pose=hoses[12*i+j].Transform;
                        Check(Vector3.Distance(tip,pose.Translation)<.01f,"intake hose gap");
                        tip=Vector3.Transform(Vector3.UnitY,pose);
                    }
                    Check(Vector3.Distance(tip,filters[i].Transform.Translation)<.01f,"strainer detached");
                }
            }
            Console.WriteLine("PASS both hose outlets, all joints and strainers during deployment, retraction, rain and acid exclusion");
            var frame=rig.Animate(new Deck(air.Position,Quaternion.Identity),air,.02f).ToArray();
            var rotors=rig.Rotors.ToArray();
            var second=rig.Animate(new Deck(air.Position,Quaternion.Identity),air,.02f);
            Check(frame.Length==second.Count && rotors.Zip(rig.Rotors).Count(pair=>pair.First!=pair.Second)==4,"moving blades");
            var moored=rig.Animate(new Deck(parked.Position,Quaternion.Identity),parked with {Extension=1,Foot=parked.Position+new Vector3(0,-155,900)},.02f);
            Check(moored.Count>frame.Length+60 && moored.All(part=>float.IsFinite(part.Transform.GetDeterminant()) &&
                Math.Abs(part.Transform.GetDeterminant())>.0001f),"anchors, gangway, propellers");
            Vector3 Rotor(float speed)
            {
                rig.Animate(new Deck(air.Position,Quaternion.Identity),air with {Speed=speed,Vertical=0,Fold=0},.01f);
                return Vector3.Normalize(Vector3.TransformNormal(Vector3.UnitZ,rig.Rotors[0]));
            }
            Check(Rotor(0).Y>.999f && Rotor(75).Z is >.60f and <.71f && Rotor(150).Z>.98f &&
                Rotor(-30).Z<-.4f,"tiltrotor axis");
            for(int step=0;step<=40;step++)
            {
                rig.Animate(new Deck(air.Position,Quaternion.Identity),air with {Fold=step/40f},.01f);
                for(int blade=1;blade<8;blade+=2)
                    Check(Math.Abs(rig.Rotors[blade].Translation.X-air.Position.X)>HighDeck.OuterEdge+127+10,
                        $"fan crosses outer camp during fold {step}");
            }
            Console.WriteLine("PASS tiltrotor hover, forward conversion, reverse and outer camp clearance");
            var moving=new Deck(air.Position,Quaternion.Identity);
            float Angle(int i)=>MathF.Atan2(rig.Rotors[i].M33,rig.Rotors[i].M32);
            foreach(int direction in new[]{-1,1})
            {
                var turn=air with {Parked=false,Fold=0,Moor=0,Station=false,TurnDemand=direction,Speed=75};
                rig.Animate(moving,turn,2);
                Check((Angle(0)-Angle(2))*direction>.75f && Angle(0)==Angle(4),"nacelle differential");
                var priorTilt=rig.Rotors.ToArray();
                rig.Animate(moving,turn,.04f);
                float Spin(int i)=>Vector3.Distance(Vector3.TransformNormal(Vector3.UnitX,rig.Rotors[i]),
                    Vector3.TransformNormal(Vector3.UnitX,priorTilt[i]));
                Check(direction*(Spin(1)-Spin(3))>.1f,"blade differential");
            }
            rig.Animate(moving,air with {TurnDemand=0},3);
            Check(Math.Abs(Angle(0)-Angle(2))<.001f,"fans failed to centre");
            Console.WriteLine("PASS signed differential pitch and blade speeds through both turns and straightening");
            var goal=air.Position+new Vector3(0,-350,800);
            var travel=air with {Goal=goal};
            IReadOnlyList<ModMesh> waypoint=[];
            float Size(float distance,float dt)
            {
                waypoint=rig.Waypoint(travel,goal+Vector3.UnitY*distance,dt)?.Parts ?? throw new Exception("marker absent");
                return Math.Abs(waypoint.Single(m=>m.Mesh.EndsWith("WaypointArrow.mesh")).Transform.M22);
            }
            float pulse=Size(1000,0), nearSize=Size(1000,1),far=Size(6000,.01f);
            Check(pulse>nearSize && far>3*nearSize && waypoint.Count==3 &&
                waypoint.Single(m=>m.Mesh.EndsWith("Cable.mesh")).Transform.M22==430 &&
                rig.Waypoint(travel with {Position=goal},goal,.1f)==null,"waypoint pulse, scale or arrival");
            Console.WriteLine("PASS distance-scaled arrow, destination pulse, ship-height plumb and arrival");
            Console.WriteLine("PASS constructed hull, native facilities, generation, fuel, water and charging");
        }
        Console.WriteLine("PASS mobile base: crew, build, turret, native training, route, navigation, landing and reboard");
    }
}
