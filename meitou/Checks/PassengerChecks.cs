// SPDX-License-Identifier: GPL-3.0-or-later
using System.Numerics;
using Meitou.Content;
using Meitou.Data.Gameplay.Ai;
using Meitou.Simulation.Ai;
using Meitou.Simulation.Movement;
using Meitou.Data;
using Meitou.Data.Gameplay;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Construction;
using Meitou.Simulation.Items;
using SkyFortressLab;

static class PassengerChecks
{
    static void Check(bool ok,string reason) { if (!ok) throw new Exception(reason); }

    sealed class Relocate : ITickSystem
    {
        public CharacterId Actor=CharacterId.None;
        public void SlowWorld(World w)
        {
            if (!Actor.IsNone) w.Characters.Next[Actor.Slot].Position.Y=1571.6414f;
        }
    }

    public static void Run(GameDatabase db,GameInstall install)
    {
        var constants=GameConstants.FromDatabase(db);
        var cons=new ConstructionSystem(db,constants,BodyOptions.Default,new ItemFactory(db,constants),[],"player");
        var flight=new Flight(Console.WriteLine){Cabins=new(install,db,Console.WriteLine)};
        const float yaw=2.6226778f;
        var deck=new Deck(new(-82147.914f,2471.6414f,-39788.008f),Quaternion.CreateFromAxisAngle(Vector3.UnitY,yaw));
        var relocate=new Relocate();
        using var w=new World(new WorldSettings{Threads=1},new OpenGroundWalkability((_,_)=>deck.Position.Y-900),[cons,relocate,flight]);
        w.Player.Faction=1;
        var saved=new List<(CharacterId Actor,ulong Id,Vector3 Local)>();
        CharacterId Add(Vector3 point,Vector3 actual,bool register=true)
        {
            var id=w.Characters.Spawn(new CharacterHot{Position=deck.ToWorld(actual),Health=100,WalkSpeed=30,MaxSpeed=60},
                new CharacterCold{IsPlayer=true,Faction=1},w.Tick);
            if (register) saved.Add((id,w.LastingIds.GetOrGive(id).Value,point));
            return id;
        }
        var a=new Vector3(-138.32106f,21.808596f,-524.44385f);
        var b=new Vector3(-188.27849f,21.808596f,-520.36426f);
        var upper=a with {Y=87.79444f};
        var one=Add(a,upper);
        var two=Add(b,b with {Y=upper.Y});
        var reverse=Add(upper,a);
        var onDeck=Add(new(0,16,100),new(0,16,100));
        var carried=Add(new(15,16,100),new(15,16,100));
        var dropped=Add(new(30,16,100),new(30,16,100));
        Add(a,upper+Vector3.UnitX*5);
        Add(a,a with {Y=-900});
        Add(a,upper+Vector3.UnitY*22);
        Add(a+Vector3.UnitY*8,upper);
        Add(new(0,16,400),new(0,88,400));
        var stranger=Add(a,upper,false);
        using var stream=new MemoryStream();
        using(var writer=new BinaryWriter(stream,System.Text.Encoding.UTF8,true))
        {
            void V(Vector3 v) { writer.Write(v.X);writer.Write(v.Y);writer.Write(v.Z); }
            writer.Write(12);writer.Write(true);writer.Write(saved[0].Id);V(deck.Position);writer.Write(yaw);
            writer.Write(900f);writer.Write(false);writer.Write("");writer.Write(saved.Count);
            foreach(var r in saved)
            {
                writer.Write(r.Id);V(deck.Position);writer.Write(r.Local.X);writer.Write(r.Local.Z);
                writer.Write(r.Local.Y);writer.Write(false);
            }
            writer.Write(2);
            void Site(string id,string record,Vector3 local,Quaternion turn,Vector2 half)
            {
                w.Buildings.Add(new BuildSite{Id=id,Owner=1,Record=record,Complete=true,
                    Position=deck.ToWorld(local),Rotation=deck.Rotation*turn,Materials=[]});
                writer.Write(id);writer.Write(record);V(local);V(new(turn.X,turn.Y,turn.Z));
                writer.Write(turn.W);writer.Write(half.X);writer.Write(half.Y);
            }
            Site("ship",ShipTown.Hull,default,Quaternion.Identity,new(2));
            Site("central","4028-TwoStorey.mod",new(-2.6801605f,15.843993f,-482.10596f),
                new(0,.0053593814f,0,.9999857f),new(243.02524f,145.64236f));
            writer.Write(false);writer.Write(false);writer.Write(true);writer.Write(true);
            writer.Write(150f);writer.Write(deck.Position.Y);writer.Write(0);writer.Write(0);
            writer.Write(0);writer.Write(0);writer.Write(0);writer.Write(true);writer.Write(true);writer.Write(0);
            writer.Write(600f);writer.Write(0);
        }
        stream.Position=0;
        flight.Read(stream);
        w.RunTick();
        CharacterCold Cold(CharacterId id)=>w.Characters.Cold(id.Slot)!;
        void Verify(CharacterId id,Vector3 point)
        {
            var view=w.Snapshot.Extra<ShipView>()!;
            var pose=new Deck(view.Position,Quaternion.CreateFromAxisAngle(Vector3.UnitY,view.Yaw));
            var actual=w.Snapshot.Characters.First(c=>c.Id==id).Position;
            Check(Cold(id).Aboard!=null && Vector3.Distance(pose.ToWorld(point),actual)<.04f,
                $"rider {id} expected {point} got {pose.ToLocal(actual)}");
        }
        Check(w.Snapshot.Extra<ShipView>()!.Crew==6 && Cold(stranger).Aboard==null,"invalid room restore count");
        Verify(one,a);Verify(two,b);Verify(reverse,upper);
        Console.WriteLine("PASS v12 longhouse logged elevations in both directions and invalid projections");
        w.Commands.Enqueue(new PilotCommand(ActionKind.Speed,CharacterId.None,new(150,0)){Tick=w.Tick});
        for(int i=0;i<500;i++) w.RunTick();
        Cold(one).Aboard=Cold(onDeck).Aboard=Cold(carried).Aboard=Cold(dropped).Aboard=null;
        Cold(carried).CarriedBy=two;
        relocate.Actor=dropped;
        w.RunTick();
        Verify(one,a);Verify(onDeck,new(0,16,100));
        Check(Cold(carried).Aboard==null && Cold(dropped).Aboard==null && Cold(stranger).Aboard==null &&
            w.Snapshot.Extra<ShipView>()!.Crew==4,"adopted a carried, ground or unrelated character");
        Console.WriteLine("PASS recover lost deck and house bindings at speed, leave ground and carried characters alone");

        var pos=w.Snapshot.Characters.First(c=>c.Id==onDeck).Position;
        CharacterId SpawnNpc(Vector3 at)=>w.Characters.Spawn(
            new CharacterHot{Position=at,Health=100,WalkSpeed=30,MaxSpeed=60},new CharacterCold{Faction=2},w.Tick);
        var ground=SpawnNpc(pos with {Y=1571.6414f});
        w.RunTick();
        (int,float,float) ally=(7,1,1);
        bool fighting=true;
        Check(!DeckDefence.Scan(w,one.Slot,TaskType.ProtectOwnSquad,ref ally) && ally==(-1,0,0) &&
            !DeckDefence.Food(w,one.Slot,ref fighting) && !fighting &&
            DeckDefence.Scan(w,stranger.Slot,TaskType.ProtectAllies,ref ally) &&
            DeckDefence.Scan(w,one.Slot,TaskType.Bodyguard,ref ally),"incorrect combat isolation");
        Check(flight.Screened(w,onDeck,ground) && flight.Screened(w,ground,onDeck) &&
            !flight.Screened(w,one,onDeck) && !flight.Screened(w,stranger,ground),
            "deck masking must be reciprocal and scoped");
        var query=new Meitou.Simulation.Combat.EngageAsk(w.Tick,ground,onDeck,
            Meitou.Simulation.Combat.EngageKind.Start,false,false);
        Check(!flight.Allows(w,query) && flight.Allows(w,query with {Picked=true}),"automatic vs explicit engagement");
        var sense=HarmonyLib.AccessTools.Method(typeof(Meitou.Simulation.Aggro.AggroSystem),"SenseOne");
        var aggro=sense.DeclaringType!;
        var instance=System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(aggro);
        HarmonyLib.AccessTools.Method(aggro,"Force").Invoke(instance,[w,ground.Slot,onDeck.Slot]);
        var scanType=sense.GetParameters()[0].ParameterType.GetElementType()!;
        var scan=Activator.CreateInstance(scanType)!;
        HarmonyLib.AccessTools.Field(scanType,"World").SetValue(scan,w);
        HarmonyLib.AccessTools.Field(scanType,"Cold").SetValue(scan,Cold(ground));
        HarmonyLib.AccessTools.Field(scanType,"Self").SetValue(scan,ground.Slot);
        object[] inputs=[scan,onDeck.Slot,Cold(onDeck),true,true];
        Check(!(bool)sense.Invoke(null,inputs)! && !(bool)inputs[3] && !(bool)inputs[4],"native sensing through deck");
        Console.WriteLine("PASS real SenseOne, auto engage, manual command and reciprocal hull cover");
        var aid=new RunningTask(CharacterTask.Attack,TaskType.AttackAttackersOf,TaskSource.Goal,0,ground,null,w.Tick);
        Check(Flight.AutomaticAid(aid) && !Flight.AutomaticAid(aid with {Source=TaskSource.Order}) &&
            !Flight.AutomaticAid(aid with {Source=TaskSource.Reaction}),"manual or reactive combat cancelled");
        Cold(one).Running=aid;
        w.RunTick();
        Check(Cold(one).Running!=aid,"stale pursuit of ground target");
        var boarded=SpawnNpc(w.Snapshot.Characters.First(c=>c.Id==onDeck).Position);
        w.RunTick();w.RunTick();
        Check(DeckDefence.Scan(w,one.Slot,TaskType.ProtectAllies,ref ally) &&
            DeckDefence.Food(w,one.Slot,ref fighting),"ignored boarding fight");
        var pick=(1f,ground);
        DeckDefence.FilterPick(w,one.Slot,TaskType.ProtectAllies,true,ref pick);
        Check(pick.Item2.IsNone,"picked ground enemy during boarding");
        pick=(1f,boarded);
        DeckDefence.FilterPick(w,one.Slot,TaskType.ProtectAllies,true,ref pick);
        Check(pick.Item2==boarded,"ignored boarder");
        Check(!flight.Screened(w,one,boarded) && !flight.Screened(w,boarded,onDeck),"masked a boarder");
        var defend=aid with {Target=boarded};
        Cold(one).Running=defend;
        w.RunTick();
        Check(Cold(one).Running==defend,"released onboard defence");
        var order=aid with {Source=TaskSource.Order};
        Cold(one).Running=order;
        w.RunTick();
        Check(Cold(one).Running==order,"released player order");
        Console.WriteLine("PASS isolated deck work and meals, release ground pursuit, allow boarders, orders and reactions");
    }
}
