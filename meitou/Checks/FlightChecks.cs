// SPDX-License-Identifier: GPL-3.0-or-later
using System.Numerics;
using Meitou.Simulation;
using Meitou.Simulation.Movement;
using Meitou.Simulation.Construction;
using SkyFortressLab;

static class FlightChecks
{
    static void Check(bool ok, string why)
    {
        if (!ok) throw new Exception(why);
    }

    sealed class GroundRequest : ITickSystem
    {
        public CharacterId Walker = CharacterId.None;
        public Vector2 Goal;
        public bool Routed;
        public void Inputs(World w, IReadOnlyList<SimCommand> commands)
        {
            if (Walker.IsNone) return;
            ref var hot = ref w.Characters.Next[Walker.Slot];
            hot.Goal = Goal;
            hot.Flags |= (ushort)MoveFlags.NeedPath;
        }
        public void Schedule(World w)
        {
            if (Walker.IsNone) return;
            Routed = !w.CarrierSpaces.ClosedAt(Goal) && w.Characters.Cold(Walker.Slot)!.Path.Length > 0;
            Walker = CharacterId.None;
        }
    }

    // Compatibility fixture for pre-0.6 test ships without a constructed hull.
    public static void Legacy(World w,Flight flight,CharacterId pilot,Vector3 home)
    {
        using var save=new MemoryStream();
        var id=w.LastingIds.GetOrGive(pilot).Value;
        using(var b=new BinaryWriter(save,System.Text.Encoding.UTF8,true))
        {
            b.Write(3); b.Write(id);
            b.Write(home.X); b.Write(home.Y+190); b.Write(home.Z); b.Write(0f); b.Write(190f);
            b.Write(false); b.Write(""); b.Write(1); b.Write(id);
            b.Write(home.X); b.Write(home.Y); b.Write(home.Z); b.Write(0f); b.Write(0f); b.Write(false); b.Write(0);
        }
        save.Position=0;
        flight.Read(save);
        w.RunTick();
    }

    public static void Run()
    {
        foreach(var side in new[]{-1,1})
        foreach(bool bow in new[]{true,false})
        {
            var post=Deck.RefitGun(new(side*240,-48,bow ? 660 : -832),true);
            Check(BallTurret.Stations.Any(node=>node.Position==post),"wing migration");
            var routes=new DeckRoutes();
            routes.Rebuild([0]);
            routes.Block(post,Quaternion.Identity,new(8,5));
            foreach(var from in new[]{post,post+new Vector3(side*17,0,bow ? -9 : 9)})
                Check(routes.Route(from,Deck.Point(0,300),0,new()),"wing egress "+from);
            foreach(bool outer in new[]{false,true})
            {
                var at=new Vector3(side*(outer ? 266 : 240),-48,bow ? (outer ? 699.5f : 693.5f) : -865.5f);
                Check(Deck.Guns.Any(node=>node.Position==Deck.RefitGun(at,false)),"legacy gun migration");
                var p=Deck.RefitRider(at);
                Check(Deck.Inside(p.X,p.Z),"legacy gunner recovery");
            }
        }
        Console.WriteLine("PASS four wing exits and twelve legacy gun slot mappings");
        var testDeck=new Deck(new(30177,1151,-7937),Quaternion.CreateFromAxisAngle(Vector3.UnitY,.57f));
        Check(Flight.PickWalk(testDeck,testDeck.ToWorld(Deck.Point(-335,-693))+Vector3.UnitY*300,-Vector3.UnitY,out _,out float flat) &&
            Math.Abs(flat-300)<.01f && Deck.Height(-335,-693)==-48,"missing flat stern under former stair");
        foreach(var local in new[]{Deck.Point(240,581),Deck.Point(-300,-693,[-300]),Deck.Point(480,578),Deck.Point(-480,-570),Deck.Point(90,570),ShipView.Gate,Deck.Point(-230,-844)})
        {
            var ray=Vector3.Normalize(new Vector3(.15f,-1,.2f));
            Check(Flight.PickWalk(testDeck,testDeck.ToWorld(local)-ray*500,ray,out var pick,out var t,[-300f]) &&
                Vector2.Distance(pick,new(local.X,local.Z))<.01f && Math.Abs(t-500)<.01f,"missed stair "+local);
        }
        var stern=new DeckRoutes();
        var sternPath=new Queue<Vector3>();
        int probes=0;
        foreach(var stairs in new float[][]{[],[-250],[-250,250],[]})
        {
            stern.Rebuild(stairs);
            var floor=testDeck.Gallery(false,stern.GalleryAreas);
            for(int x=-400;x<=400;x+=10)
            for(int z=-800;z<=-650;z+=10)
            {
                bool ramp=z> -738 && stairs.Any(cx=>Math.Abs(x-cx)<19);
                var p=new Vector3(x,ramp ? Deck.Height(z) : -48,z);
                var ray=Vector3.Transform(Vector3.Normalize(new Vector3(0,-1,.08f)),testDeck.Rotation);
                Check(Flight.PickWalk(testDeck,testDeck.ToWorld(p)-ray*180,ray,out var hit,out float distance,stairs) &&
                    Vector2.Distance(hit,new(x,z))<.01f && Math.Abs(distance-180)<.01f,"stern click "+p+" hit "+hit+" distance "+distance);
                Check(floor.Holds(testDeck.ToWorld(new(x,-48,z)),1)!=ramp,"stern floor "+p);
                probes++;
            }
            Check(stern.Route(new(-208,-48,-670),new(210,-48,-670),0,sternPath) && sternPath.Count==1,"blocked centre");
            Check(stern.Route(new(-380,-48,-700),new(380,-48,-700),0,sternPath) && sternPath.All(p=>p.Y==-48) &&
                (stairs.Length==0 || sternPath.Any(p=>p.Z<=Deck.SternFoot)),"rail shortcut");
            Check(stern.Route(new(0,16,-585),new(0,-48,-672),0,sternPath)==(stairs.Length>0),"free vertical jump");
            if (stairs.Length!=0)
                Check(stern.Route(new(0,-48,-695),Deck.Point(-233,-695,stairs),0,sternPath) &&
                    sternPath.Any(p=>p.Z<=Deck.SternFoot),"jump onto stair edge");
        }
        stern.Rebuild([-250,250],Access.StarboardDoor);
        stern.Block(new(372.78522f,16.312132f,-356.69122f),new(0,-.7050205f,0,.70918703f),new(291.18127f,185.1836f));
        Check(stern.Route(new(394,-48,-761),new(381.033f,-48,-632.807f),0,sternPath) &&
            sternPath.All(p=>p.X>=370 && p.Y==-48),"upper house forced stern hatch detour");
        Console.WriteLine($"PASS {probes} rotated stern picks and floors, zero/one/two stairs and removal");
        foreach(int sign in new[]{-1,1})
        {
            float centre=sign*249.99948f;
            var apron=new Vector3(sign*230.33228f,-48.00049f,-741.9862f);
            var tread=new Vector3(sign*236,-36.62207f,-722);
            var joint=Vector3.Lerp(apron,tread,(Deck.SternFoot-apron.Z)/(tread.Z-apron.Z))
                with {Y=-48,Z=Deck.SternFoot};
            Check(!Deck.OnSternStair(joint,centre) && !Deck.FitStairFoot(ref joint,apron,tread,[]) &&
                !Deck.FitStairFoot(ref joint,apron,tread with {Y=-48},[centre]) &&
                !Deck.FitStairFoot(ref joint,apron,tread with {X=sign*220},[centre]),"invalid stair entry");
            var wide=joint with {X=sign*228};
            Check(!Deck.FitStairFoot(ref wide,apron,tread,[centre]),"cut through stringer");
            Check(Deck.FitStairFoot(ref joint,apron,tread,[centre]) && Deck.OnSternStair(joint,centre),
                "silo route missed the stair foot");
            for(int i=0;i<=100;i++)
            {
                var point=Vector3.Lerp(joint,tread,i*.01f);
                Check(Math.Abs(point.Y-Deck.Height(point.X,point.Z,[centre]))<.01f,"floating stair junction");
            }
        }
        Console.WriteLine("PASS silo route on mirrored stair feet, removed stair, flat bay and side entry refused");
        var pad=new Vector3(28901.078f,763.2718f,-8406.116f);
        Check(Flight.AtFoot(new(28910.621f,764.09216f,-8409.346f),pad) &&
            !Flight.AtFoot(pad+Vector3.UnitY*10,pad) && !Flight.AtFoot(pad+Vector3.UnitZ*19,pad),"foot handoff");
        Console.WriteLine("PASS stair picks on rotated bow and stern, logged short arrival and wrong height rejection");
        var walkway=new DeckRoutes();
        walkway.Rebuild([],0,3);
        foreach(var p in new[]{new Vector2(528,300),new(-528,-300),new(420,625),new(-420,-625),
            new(696,160),new(-696,-160),new(589,8),new(-589,-8)})
        {
            var at=Deck.Point(p.X,p.Y);
            Check(Flight.PickWalk(testDeck,testDeck.ToWorld(at)+Vector3.UnitY*250,-Vector3.UnitY,out var hit,out _,default,3)
                && Vector2.Distance(p,hit)<.01f,"missed rim or terrace "+p);
            var steps=new Queue<Vector3>();
            Check(walkway.Route(new(0,16,0),at,0,steps) && steps.Last()==at,"missing route to "+p);
            if (Math.Abs(p.X)>530) Check(!Flight.InBounds(p),"disabled terrace walk");
        }
        Console.WriteLine("PASS four extended edges and both terrace stairs with rotated pick and route");
        var ground = new OpenGroundWalkability((_, _) => 3500);
        var flight = new Flight();
        using var path = new PathService(ground, true);
        using var movement = new MovementSystem(path);
        var probe = new GroundRequest();
        using var w = new World(new WorldSettings { Threads = 1 }, ground, [movement, probe, flight]);
        var home = new Vector3(1000, 3500, 1000);
        CharacterId Person(bool player) => w.Characters.Spawn(
            new CharacterHot { Position=player ? home+Vector3.UnitY*206 : home + Vector3.UnitX*800, WalkSpeed=30, MaxSpeed=60, Health=100 },
            new CharacterCold { IsPlayer=player, Name="Test" },w.Tick);
        var pilot = Person(true);
        var npc = Person(false);
        void Order(ActionKind action, CharacterId who, Vector2 goal = default)
        {
            w.Commands.Enqueue(new PilotCommand(action, who, goal) { Tick=w.Tick });
            w.RunTick();
        }
        Vector3 Position() => w.Characters.Previous[pilot.Slot].Position;
        Order(ActionKind.Board,npc);
        Check(w.CarrierSpaces.Floors.Count==0,"boarded NPC");
        Legacy(w,flight,pilot,home);

        Check(w.CarrierSpaces.Floors.Count==4,"boarding");
        Check(w.Snapshot.CarrierFloors.Count==4,"no deck in snapshot");
        // A regular path request to ground under the deck must remain available.
        probe.Walker = npc;
        probe.Goal = new Vector2(home.X,home.Z);
        Order(ActionKind.Fly,pilot);
        Check(probe.Routed,"ground path blocked");
        Order(ActionKind.Walk,pilot,new(130,-60));
        bool walked=false;
        for (int i=0;i<1800;i++)
        {
            w.RunTick();
            var floor=w.Snapshot.CarrierFloors.First();
            var deck=new Deck(floor.Position,floor.Rotation);
            var point=deck.ToLocal(Position());
            Check(floor.Holds(Position(),0.01f),"height drift");
            if (i>200) Check(Vector3.Distance(point,new(130,16,-60))<0.01f,"local drift");
            if (i==50) walked=point.X>1 && point.X<120;
            var target=deck.ToWorld(new(50,16,35));
            Check(Flight.PickWalk(deck,target+Vector3.UnitY*300,-Vector3.UnitY,out var p,out _) &&
                Vector2.Distance(p,new(50,35))<0.01f,"moving click");
            Check(!Flight.PickWalk(deck,deck.ToWorld(new(540,40,10)),-Vector3.UnitY,out _,out _),"outside deck");
        }
        Check(walked,"walk skipped");
        using var data=new MemoryStream();
        flight.Write(data);
        var stop=Position();
        Order(ActionKind.Stop,pilot);
        for(int i=0;i<240;i++) w.RunTick();
        var braked=Position();
        Order(ActionKind.Walk,pilot,new(535,0));
        Check(Vector3.Distance(Position(),braked)<.01f,"accepted outside goal");
        Order(ActionKind.Leave,pilot);
        Check(w.Characters.Cold(pilot.Slot)!.Aboard!=null,"in-flight leave");
        Order(ActionKind.Land,pilot);
        for(int i=0;i<180;i++) w.RunTick();
        void Extend(int mask)
        {
            w.Commands.Enqueue(new TerraceOrder(mask){Tick=w.Tick});
            w.RunTick();
        }
        Extend(2);
        Order(ActionKind.Walk,pilot,new(690,110));
        for(int i=0;i<720;i++) w.RunTick();
        var view=w.Snapshot.Extra<ShipView>()!;
        Check(Vector3.Distance(view.Roster.Single().Local,new(690,100,110))<1,"terrace arrival "+view.Roster.Single());
        Extend(0);
        Check(w.Snapshot.Extra<ShipView>()!.Terraces==2,"removed terrace under rider");
        Order(ActionKind.Walk,pilot,new(130,0));
        for(int i=0;i<720;i++) w.RunTick();
        Extend(0);
        Check(w.Snapshot.Extra<ShipView>()!.Terraces==0,"terrace not cleared after descent");
        Console.WriteLine("PASS terrace ascent, occupied refusal, return and removal");
        Order(ActionKind.Ramp,pilot);
        for(int i=0;i<110;i++) w.RunTick();
        var foot=w.Snapshot.Extra<ShipView>()!.Foot;
        Order(ActionKind.Leave,pilot);
        for(int i=0;i<3000 && w.Characters.Cold(pilot.Slot)!.Aboard!=null;i++) w.RunTick();
        Check(Vector3.Distance(foot,Position())<.1f && w.Characters.Cold(pilot.Slot)!.Aboard==null,"ground return");
        Check(w.Characters.Cold(npc.Slot)!.Aboard==null,"touched NPC");
        data.Position=0;
        var restored=new Flight();
        using var loaded = new World(new WorldSettings(),ground,[restored]);
        _ = loaded.Characters.Spawn(new CharacterHot { Position=home },new CharacterCold(),0);
        loaded.RunTick();
        var copy = loaded.Characters.Spawn(new CharacterHot { Position=stop,WalkSpeed=30 },new CharacterCold {IsPlayer=true},loaded.Tick);
        Check(loaded.LastingIds.GetOrGive(copy)==w.Characters.Cold(pilot.Slot)!.LastingId, "id restore fixture");
        // The engine loads characters and lasting ids before mod sidecars.
        restored.Read(data);
        loaded.RunTick();
        loaded.RunTick();
        Check(loaded.Snapshot.CarrierFloors.Count==4 && Vector3.Distance(loaded.Characters.Previous[copy.Slot].Position,stop)<0.01f,"restored pose");
        loaded.Commands.Enqueue(new PilotCommand(ActionKind.Leave,copy){Tick=loaded.Tick});
        loaded.RunTick();
        Check(Vector3.Distance(loaded.Characters.Previous[copy.Slot].Position,stop)<.01f,"restored in-flight leave");
        data.Position=0;
        var orphan=new Flight();
        using var mismatch=new World(new WorldSettings(),ground,[orphan]);
        mismatch.RunTick();
        var other=mismatch.Characters.Spawn(new CharacterHot {Position=home},new CharacterCold {IsPlayer=true},mismatch.Tick);
        Check(mismatch.LastingIds.GetOrGive(other)==loaded.Characters.Cold(copy.Slot)!.LastingId,"mismatch fixture");
        orphan.Read(data);
        mismatch.RunTick();
        Check(mismatch.Snapshot.CarrierFloors.Count==0 && mismatch.Characters.Cold(other.Slot)!.Aboard==null,
            "restored an unrelated pose");
        using var old=new MemoryStream();
        var upgrade=new Flight();
        using var migrated=new World(new WorldSettings(),ground,[upgrade]);
        var original=migrated.Characters.Spawn(new CharacterHot {Position=new(1000,3581,1000),WalkSpeed=30},
            new CharacterCold {IsPlayer=true},migrated.Tick);
        var identity=migrated.LastingIds.GetOrGive(original).Value;
        foreach(string key in new[]{"auto-chair","manual-chair"})
            migrated.Buildings.Add(new BuildSite { Id=key,Record="56107-Newwworld.mod",Position=new(1000,3581,1055),
                Rotation=Quaternion.Identity,InNoTown=true,Materials=[],Owner=migrated.Player.Faction,Complete=true,
                CustomName=$"Sky Fortress {identity:X16}" });
        using (var b=new BinaryWriter(old,System.Text.Encoding.UTF8,true))
        {
            b.Write(3); b.Write(identity);
            b.Write(1000f); b.Write(3565f); b.Write(1000f); b.Write(0f); b.Write(65f);
            b.Write(true); b.Write("auto-chair"); b.Write(1); b.Write(identity);
            b.Write(1000f); b.Write(3500f); b.Write(1000f); b.Write(0f); b.Write(0f); b.Write(false); b.Write(0);
        }
        old.Position=0;
        upgrade.Read(old);
        for(int i=0;i<140;i++) migrated.RunTick();
        Check(migrated.Snapshot.Extra<ShipView>() is { Parked:true, Crew:1 } &&
            Math.Abs(migrated.Characters.Previous[original.Slot].Position.Y-3671)<.1f,"v3 migration");
        Check(migrated.Buildings.Find("auto-chair")==null && migrated.Buildings.Find("manual-chair")!=null,"chair migration");
        Console.WriteLine("PASS retired saved automatic chair only");
        Console.WriteLine("PASS 0.4 parked save, rider binding and hull clearance");
        Console.WriteLine("PASS Meitou ticks: NPC veto, board, ground path, walking, 1800 flying steps, click projection, stop, bounds, leave and sidecar restore");
    }
}
