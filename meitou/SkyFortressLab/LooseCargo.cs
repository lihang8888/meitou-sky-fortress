// SPDX-License-Identifier: GPL-3.0-or-later
using System.Numerics;
using System.Runtime.InteropServices;
using HarmonyLib;
using Meitou.Simulation;
using Meitou.Simulation.Construction;
using Meitou.Simulation.Items;
using Meitou.Simulation.Locks;
using Meitou.Simulation.Player;
using Meitou.Simulation.Production;
using Meitou.Simulation.Saving;

namespace SkyFortressLab;

internal sealed partial class ShipTown
{
    // Production can spill a machine's inventory after its site has gone.
    readonly Dictionary<string,Mounted> retiring=[];
    internal (Vector3 At,string? Room)? DropLocation(World w,string? id,BuildSite? site=null)
    {
        if (id==null) return null;
        var f=sites.GetValueOrDefault(id) ?? retiring.GetValueOrDefault(id);
        site??=f?.Site ?? w.Buildings.Find(id);
        var pose=site?.Carried ?? f?.Pose;
        if (site==null || pose==null || !Hold.Ours(pose.Carrier)) return null;
        var at=pose.Local;
        if (site.Record==Hold.Door) return (Deck.Point(at.X,-760),null);
        if (Hold.Equipment(site.Record)) return (Hold.Console(at),null);
        // A stair socket can sit in mid-air half a metre behind the lip.
        // Return the materials to the supporting floor, not the deck below.
        if (HighDeck.TypeOf(site.Record)!=null && Array.Find(Sky.Pieces,p=>p.Id==id) is { } piece)
            return (Sky.ReclaimAt(piece,Sky),null);
        if (site.Container==null && Sky.Upper(at)) return (at,null);
        if (site.Container==null) return (Deck.Point(at.X,at.Z),null);
        if (CeilingFloor(w,site) is { } floor) at.Y=floor;
        return (at,site.Container);
    }
}

internal sealed partial class HighDeck
{
    internal Piece? RemovedSupport(Vector3 point,HighDeck remaining)
    {
        foreach(var part in Built)
        {
            if (!part.Holds(point)) continue;
            foreach(var current in remaining.Built) if (current.Id==part.Id) return null;
            return part;
        }
        return null;
    }

    // Follow the original supports back through bare stairs. More than one
    // site can disappear before the carrier publishes its next floor set.
    internal Vector3 ReclaimAt(Piece part,HighDeck remaining)
    {
        for(int i=0;i<Pieces.Length && !part.Kind.Root;i++)
        {
            var parent=Array.Find(Built,p=>p.Joins(part));
            if (parent==null) break;
            if (!parent.Kind.Bare && Array.Exists(remaining.Built,p=>p.Id==parent.Id))
                return part.At;
            part=parent;
        }
        return part.Kind.Root ? part.At : Deck.Point(MathF.CopySign(510,part.At.X),Math.Clamp(part.At.Z,-120,120));
    }
}

public sealed partial class Flight
{
    sealed record Cargo(ItemInstance Item,Vector3 Local,Quaternion Turn,string? Room);
    sealed record StoredCargo(string Record,Vector3 Local,string? Room);
    readonly Dictionary<int,Cargo> loose=[];
    readonly List<StoredCargo> loadingCargo=[];
    readonly List<GroundItemMove> cargoMoves=[];
    readonly List<int> goneCargo=[];
    internal int LooseCount=>loose.Count;
    internal bool Carries(int id)=>loose.ContainsKey(id);

    // Capture only the items actually emitted by a shipboard producer. Ground
    // litter under the hull, including identical stacks, stays in the world.
    internal sealed record Drop(Flight Flight,int Last,Vector3 At,string? Room);
    internal Drop? BeginDrop(World w,int slot,Vector3 at)
    {
        if (slot<0 || !crew.TryGetValue(w.Characters.IdOf(slot),out var r) || r.Crossing!=0) return null;
        var p=r.Local;
        var room=Cabins?.Rooms.FirstOrDefault(x=>x.Supports(p+CabinNavigation.Offset))?.Id;
        var ahead=helm.Pose.ToLocal(at) with {Y=p.Y};
        if (Vector3.DistanceSquared(ahead,p)<=24*24 && Surface(ahead,room) is { } supported) p=supported;
        return new(this,Last(w),p,room);
    }

    internal Drop? BeginDrop(World w,string? id,BuildSite? site=null)=>
        active && town.DropLocation(w,id,site) is { } p ? new(this,Last(w),p.At,p.Room) : null;

    static int Last(World w)=>w.GroundItems.All is {Count:>0} all ? all[^1].Id : -1;

    Vector3? Surface(Vector3 p,string? room)
    {
        if (room!=null)
        {
            var volume=Cabins?.Rooms.FirstOrDefault(x=>x.Id==room)?.Volume;
            var q=p+CabinNavigation.Offset;
            if (volume?.SurfaceUnder(q+Vector3.UnitY*3) is { } s && Math.Abs(s.Item2-q.Y)<=3)
                return p with {Y=s.Item2-CabinNavigation.Offset.Y};
            return null;
        }
        if (town.Sky.Upper(p)) return p;
        if (Hold.Below(p)) return Hold.On(p,town.Routes.Links) ? p with {Y=Hold.Height(p.X,p.Z)} : null;
        if (!Deck.Inside(p.X,p.Z,town.Routes.Stairs,town.Terraces)) return null;
        var floor=Deck.Point(p.X,p.Z,town.Routes.Stairs);
        return Math.Abs(p.Y-floor.Y)<6 ? floor : null;
    }

    Vector3 Scatter(Vector3 at,string? room,int index)
    {
        if (index==0 && Surface(at,room) is { } hit) return hit;
        for(int i=0;i<16;i++)
        {
            float a=(index+i)*2.399963f, radius=Math.Min(20,5+index%12)+i*2;
            var p=at+new Vector3(MathF.Cos(a),0,MathF.Sin(a))*radius;
            if (Surface(p,room) is { } point) return point;
        }
        return at;
    }

    internal void EndDrop(World w,Drop drop)
    {
        var all=w.GroundItems.All;
        var deck=helm.Pose;
        int first=all.Count;
        while(first>0 && all[first-1].Id>drop.Last) first--;
        for(int i=first;i<all.Count;i++)
        {
            var g=all[i];
            var local=Scatter(drop.At,drop.Room,i-first);
            var turn=Quaternion.Normalize(Quaternion.Conjugate(deck.Rotation)*g.Rotation);
            loose[g.Id]=new(g.Item,local,turn,drop.Room);
            w.GroundItems.Move(g.Id,deck.ToWorld(local),g.Rotation);
        }
    }

    // Only construction materials can follow a dismantled floor. Preserve
    // the original ground item, including its ID, stack and ownership.
    static bool Recoverable(Cargo c)=>c.Room==null && c.Item.Record=="42159-gamedata.base";

    void MoveLoose(World w,Deck deck,HighDeck previousCamp)
    {
        if (loose.Count==0) return;
        int recovered=0;
        cargoMoves.Clear();
        goneCargo.Clear();
        foreach(var (id,cargo) in loose)
        {
            var g=w.GroundItems.Find(id);
            if (g==null || !ReferenceEquals(g.Item,cargo.Item)) { goneCargo.Add(id); continue; }
            var p=cargo.Local;
            if (previousCamp!=town.Sky && Recoverable(cargo) && Surface(p,null)==null &&
                previousCamp.RemovedSupport(p,town.Sky) is { } lost)
            {
                p=Scatter(previousCamp.ReclaimAt(lost,town.Sky),null,recovered++);
                loose[id]=cargo with {Local=p};
            }
            if (cargo.Room!=null && !town.Has(cargo.Room))
            {
                // A demolished house no longer supports its upstairs stock.
                p=Scatter(Deck.Point(p.X,p.Z,town.Routes.Stairs),null,0);
                loose[id]=cargo with {Local=p,Room=null};
            }
            var pos=deck.ToWorld(p);
            var rot=Quaternion.Normalize(deck.Rotation*cargo.Turn);
            if (pos!=g.Position || rot!=g.Rotation) cargoMoves.Add(new(id,pos,rot));
        }
        if (recovered>0) log?.Invoke($"tick={w.Tick} high deck recovered material stacks={recovered}");
        foreach(int id in goneCargo) loose.Remove(id);
        if (cargoMoves.Count!=0) w.GroundItems.Move(CollectionsMarshal.AsSpan(cargoMoves));
    }

    void WriteLoose(BinaryWriter b)
    {
        b.Write(loose.Count);
        foreach(var c in loose.Values)
        {
            b.Write(c.Item.Record);
            b.Write(c.Local.X); b.Write(c.Local.Y); b.Write(c.Local.Z);
            b.Write(c.Room ?? "");
        }
    }

    void ReadLoose(BinaryReader b)
    {
        int count=b.ReadInt32();
        if ((uint)count>100000) throw new InvalidDataException("Invalid ship cargo count");
        for(int i=0;i<count;i++)
        {
            string record=b.ReadString();
            Vector3 p=new(b.ReadSingle(),b.ReadSingle(),b.ReadSingle());
            string room=b.ReadString();
            if (!(HighDeck.SavedPosition(p) || p.LengthSquared()<1500000)) throw new InvalidDataException("Invalid ship cargo position");
            loadingCargo.Add(new(record,p,room=="" ? null : room));
        }
    }

    void RestoreLoose(World w)
    {
        if (loadingCargo.Count==0) return;
        // Meitou assigns new ids on load. Match the native objects once, never
        // spawn replacements for items the engine already consumed or expired.
        var deck=helm.Pose;
        var byRecord=w.GroundItems.All.ToLookup(g=>g.Item.Record);
        foreach(var c in loadingCargo)
        {
            var at=deck.ToWorld(c.Local);
            var g=byRecord[c.Record].Where(x=>!loose.ContainsKey(x.Id) && Vector3.DistanceSquared(x.Position,at)<9)
                .MinBy(x=>Vector3.DistanceSquared(x.Position,at));
            if (g!=null) loose.Add(g.Id,new(g.Item,oldSide && c.Room==null ? Hold.RefitSide(c.Local) : c.Local,Quaternion.Normalize(Quaternion.Conjugate(deck.Rotation)*g.Rotation),c.Room));
        }
        log?.Invoke($"tick={w.Tick} restored loose items={loose.Count}/{loadingCargo.Count}");
        loadingCargo.Clear();
    }

    void HashLoose(ref StateHasher h)
    {
        h.Add(loose.Count);
        foreach(var (id,c) in loose)
        {
            h.Add(id); h.Add(c.Local);
            h.Add(c.Turn.X); h.Add(c.Turn.Y); h.Add(c.Turn.Z); h.Add(c.Turn.W);
            foreach(char ch in c.Room ?? "") h.Add((int)ch);
            h.Add(0);
        }
    }
}

internal static class CargoHooks
{
    public static void Install(Harmony harmony)
    {
        void Hook(Type type,string method,string before)=>harmony.Patch(AccessTools.Method(type,method),
            prefix:new HarmonyMethod(typeof(CargoHooks),before),postfix:new HarmonyMethod(typeof(CargoHooks),nameof(After)));
        var held=AccessTools.TypeByName("Meitou.Simulation.Player.HeldItems");
        Hook(held,"Ground",nameof(ByCrew));
        Hook(held,"DropHeldItem",nameof(FromBuilding));
        Hook(typeof(ConstructionSystem),"RefundTo",nameof(Refund));
        Hook(typeof(ProductionSystem),"DropAll",nameof(EmptyMachine));
        Hook(typeof(ProductionSystem),"Rebuild",nameof(Refund));
        Hook(typeof(FixtureRegistry),"Spill",nameof(Spill));
        harmony.Patch(AccessTools.Method(typeof(PickUps),"WalkedTo"),
            postfix:new HarmonyMethod(typeof(CargoHooks),nameof(CheckArrival)));
        harmony.Patch(AccessTools.GetDeclaredMethods(typeof(GroundItemSave)).Single(m=>m.Name=="Write" && m.GetParameters().Length==4),
            prefix:new HarmonyMethod(typeof(CargoHooks),nameof(SavePoses)));
    }

    // InReach already checks full height. WalkedTo is the host's alternative
    // for unreachable ground meshes and compares only horizontal coordinates.
    static void CheckArrival(CharacterCold c,ref bool __result)
    {
        if (c.Aboard?.Carrier==Deck.Id) __result=false;
    }

    // Ignore the client renderer's last drawn pose (possibly a frame behind
    // on a moving ship) for these items only. Save the simulation pose.
    static void SavePoses(World world,ref Func<int,(Vector3,Quaternion)?>? poses)
    {
        if (poses is { } draw && world.SystemOf<Flight>() is {LooseCount:>0} flight)
            poses=id=>flight.Carries(id) ? null : draw(id);
    }

    static void ByCrew(World world,int slot,Vector3 at,out Flight.Drop? __state)=>
        __state=world.SystemOf<Flight>()?.BeginDrop(world,slot,at);
    static void FromBuilding(World world,PlayerSeat seat,out Flight.Drop? __state)=>
        __state=world.SystemOf<Flight>()?.BeginDrop(world,seat.Held?.From.Site);
    static void Refund(World world,BuildSite site,out Flight.Drop? __state)=>
        __state=world.SystemOf<Flight>()?.BeginDrop(world,site.Id,site);
    static void EmptyMachine(World world,Machine m,out Flight.Drop? __state)=>
        __state=world.SystemOf<Flight>()?.BeginDrop(world,m.Site);
    static void Spill(World world,Fixture f,out Flight.Drop? __state)=>
        __state=world.SystemOf<Flight>()?.BeginDrop(world,f.Building);
    static void After(World world,Flight.Drop? __state)=>__state?.Flight.EndDrop(world,__state);
}
