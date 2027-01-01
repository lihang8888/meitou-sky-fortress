// SPDX-License-Identifier: GPL-3.0-or-later
using System.Numerics;
using Meitou.Modding;
using Meitou.Data.World;
using Meitou.Simulation;
using Meitou.Simulation.Carriers;
using Meitou.Simulation.Combat;
using Meitou.Simulation.Construction;
using Meitou.Simulation.Production;

namespace SkyFortressLab;

internal sealed partial class ShipTown(Action<string>? log)
{
    sealed record Mounted(BuildSite Site, CarriedSite Pose, Vector2 Half, bool Gun,bool House)
    {
        public bool Shelter,Standing,Visible,WalkThrough,Inactive=Site.Destroyed || Site.Hibernated;
        public bool Structural=>HighDeck.TypeOf(Record)!=null || House || Record is Deck.Stair or Hold.Ladder or Hold.Door or Hull;
        public CabinNavigation.Site Obstacle()=>new(Site.Id,Record,Pose.Local,Pose.Turn,House,Site.Container,Site.Floor,Half);
        public string Record=Site.Record;
        public FarmClimate? Climate;
        public Machine? Machine;
        public Quaternion LastTurn,WorldTurn;
    }
    sealed record Saved(string Id,string Record,Vector3 Local,Quaternion Turn,Vector2 Half);
    readonly Dictionary<string,Mounted> sites = new(StringComparer.Ordinal);
    readonly List<Saved> loading = [];
    readonly HashSet<BuildSite> known = new(ReferenceEqualityComparer.Instance);
    long revision=-1;
    public string Id {get;private set;}="legacy";
    public Vector3 Centre {get;private set;}
    readonly List<string> removed = [];
    public readonly DeckRoutes Routes = new();
    public int[] OpenWindows {get;private set;}=new int[Deck.Rows];
    internal HighDeck Sky {get;private set;}=HighDeck.Empty;
    public int Terraces {get;private set;}
    public bool HasOutboardSite(int mask)=>sites.Values.Any(f=>Math.Abs(f.Pose.Local.X)>530 && (Deck.Side(f.Pose.Local.X)&mask)!=0);
    public void SetTerraces(int mask)
    {
        if (mask is <0 or >3) throw new InvalidDataException("Invalid terrace mask");
        Terraces=mask;
        Refresh();
    }
    public int Count => sites.Count;
    public string[] GunSites=[];
    public string[] Houses=[];
    public int Guns => GunSites.Length;
    public int Facilities => sites.Values.Count(x=>x.Site.Record!=Hull && !x.Site.Destroyed);
    public int Unfinished => sites.Values.Count(x=>!x.Site.Complete && !x.Site.Destroyed);
    public bool Has(string? id) => id!=null && sites.ContainsKey(id);
    bool dirty,structural,windowsDirty;
    readonly List<CabinNavigation.Site> additions=[];
    CabinNavigation.Site[]? changed;
    public void Refresh() => structural=dirty=true;
    void Changed(Mounted f,bool added)
    {
        if (f.Record==Deck.Grate) { windowsDirty=true; return; }
        if (f.WalkThrough && !f.Structural) return;
        dirty=true;
        if (f.Structural) structural=true;
        else if (added) additions.Add(f.Obstacle());
    }
    public bool KeepRoute(int version,Vector3 start,Queue<Vector3> steps)
    {
        if (changed==null || version<0 || version!=Routes.Version-1 || steps.Count==0) return false;
        if (changed.Length==0) return true;
        foreach(var next in steps)
        {
            foreach(var site in changed) if (site.Blocks(start,next)) return false;
            start=next;
        }
        return true;
    }
    public const string Hull="100005-SkyFortressLab.mod", Winch="100007-SkyFortressLab.mod",
        Engine="100009-SkyFortressLab.mod", Battery="100012-SkyFortressLab.mod", Pump="100014-SkyFortressLab.mod";
    public void MountHull(World w,BuildSite s) => Attach(w,s,Vector3.Zero,Quaternion.Identity,new(2));
    public bool HasHull=>sites.Values.Any(x=>x.Site.Record==Hull);

    public static string? Refuse(PlacementAsk p)
    {
        if (Rig.Fittings.ContainsValue(p.Building.Id)) return "飞艇内置构件。";
        if (p.Building.Id is Rig.Hub or Rig.Blades) return "旋翼已内置于飞艇。";
        if (HighDeck.TypeOf(p.Building.Id)!=null && p.Carrier!=Deck.Id) return "请选择船侧或高架边缘的蓝点。";
        if (p.Building.Id==Deck.Grate && p.Carrier!=Deck.Id) return "请选择主甲板的格栅挂点。";
        if (p.Building.Id==Deck.Stair && p.Carrier!=Deck.Id) return "请选择主甲板尾缘的楼梯挂点。";
        if (p.Carrier==Hold.Id)
            return Hold.Equipment(p.Building.Id) || p.Building.Id==Hold.Door ? null : "机舱只允许安装舰载设备和尾舱门。";
        if (Hold.Equipment(p.Building.Id) || p.Building.Id==Hold.Door) return "请切到机舱，选择对应的蓝色机座。";
        if (p.Building.Id==Hold.Ladder && p.Carrier!=Deck.Id) return "请选择主甲板两舷中部的蓝点。";
        if (p.Building.Id is Tap or OilInlet && p.Carrier!=Deck.Id) return "请在本船甲板或船上房屋内安装终端。";
        if (p.Building.Id==Winch) return "舷梯已内置于船首。";
        if (BallTurret.IsGun(p.Building.Id) && p.Carrier!=Deck.Id) return "请在飞艇主甲板或下层炮台平台安装。";
        if (p.Carrier != Deck.Id)
            return null;
        if (p.Building.Id==Hull) return "请在地面建造船体。";
        // The house supplies its own door and interior fixtures.
        if (p.WallPiece || p.Building.IsWallGate || p.Building.IsDoor)
            return "甲板暂不支持墙和独立的门。";
        return null;
    }

    // The carrier floors are a moving territory, not a radius on the
    // world map. Snapshot existing site identities before moving at all:
    // flying over a player's roof must never adopt that building.
    public void IndexWorld(World w)
    {
        known.Clear();
        foreach(var site in w.Buildings.All) known.Add(site);
        revision=w.Buildings.Revision;
    }

    static Vector2 Extent(BuildSite site,IReadOnlyList<SimCommand> commands)
    {
        foreach(var input in commands)
        {
            if (input is not PlaceBuildings {Seat:0} batch) continue;
            foreach(var plan in batch.Plans)
            {
                if (plan.Record!=site.Record || Vector3.DistanceSquared(plan.Position,site.Position)>.25f) continue;
                var half=new Vector2(plan.BoundsSize.X,plan.BoundsSize.Z)*.5f;
                if (float.IsFinite(half.LengthSquared()) && half.X>0 && half.Y>0)
                    return Vector2.Clamp(half,new(2),new(300));
            }
        }
        return new(8);
    }

    public void ClaimNewSites(World w,Deck deck,IReadOnlyList<SimCommand> commands)
    {
        if (revision==w.Buildings.Revision) return;
        // ConstructionSystem has settled the plans before the End anchor.
        // This also catches sites created without a PlaceBuildings command.
        foreach(var s in w.Buildings.All)
        {
            if (known.Contains(s) || s.Owner!=w.Player.Faction || s.Carried!=null || s.LevelPlacement!=null ||
                s.TownBuilt || s.Destroyed || s.Hibernated || s.Record is Hull or Winch or Rig.Hub or Rig.Blades ||
                s.Container is { } parent && !Has(parent) || sites.ContainsKey(s.Id)) continue;
            var at=deck.ToLocal(s.Position);
            var turn=Quaternion.Normalize(Quaternion.Conjugate(deck.Rotation)*s.Rotation);
            if (!Hold.Ours(w.CarrierSpaces.OpenAt(s.Position)?.Carrier) &&
                !(s.Container is { } room && sites.TryGetValue(room,out var host) && host.House) &&
                !(HighDeck.TypeOf(s.Record) is { } k && Sky.Allows(HighDeck.Piece.Pose("",k,at,turn,false)))) continue;
            Attach(w,s,at,turn,Extent(s,commands));
        }
        IndexWorld(w);
    }

    void Attach(World w,BuildSite s,Vector3 at,Quaternion turn,Vector2 half)
    {
        if (s.Record==Hull) Id=s.Id;
        s.Carried=new CarriedSite(Hold.Interior(at) ? Hold.Id : Deck.Id,at,turn);
        s.Stowed=true;
        if (!s.InNoTown || s.Town!=0) ConstructionSystem.LeaveTown(w,s);
        var prod=w.Systems.OfType<ProductionSystem>().FirstOrDefault();
        var data=prod?.Data(s.Record);
        if (data?.IsSeat==true) s.Public=false;
        var building=w.SystemOf<ConstructionSystem>()?.Data(s.Record);
        bool gun=building?.HasGunTurret==true;
        if (s.Complete) prod?.Ensure(w,s);
        // Farm beds and hanging lights occupy placement space without
        // changing the walk surface of their floor or the storey above.
        bool pass=building?.CeilingPlacement==true || data is {Farm:not null,InteriorFurniture:true};
        machineRevision=-1;
        sites.Add(s.Id,new(s,s.Carried,half,gun,building?.HasInterior==true && s.Record!=Hull)
            {WalkThrough=pass,Record=s.Record,Shelter=HighDeck.Canopy(building?.Name)});
        // A move only changes the spatial version. Evict the construction
        // render batch when ownership of the geometry passes to the mod.
        w.Buildings.Changed();
        Changed(sites[s.Id],true);
        if (loading.Count==0 || Flight.Verbose)
            log?.Invoke($"tick={w.Tick} town={Id} mount {s.Id} {s.Record} local={at} half={half} turn={turn} parent={s.Container} gun={gun}");
    }

    public void Prepare(World w)
    {
        ResolveMachines(w);
        // Only the ship's workbenches need ordinary work-range checks.
        // Register doors on the carrier before LockSystem runs. Turrets
        // and chairs retain Meitou's dedicated stowed-site reach rules.
        foreach (var (id,f) in sites)
        {
            if (f.House || f.Site.Container!=null) f.Site.Stowed=true;
            if (f.Site.Record==Hull || f.House || f.Machine is not { } m || f.Gun || m.Data.IsSeat) continue;
            // 0.59 retires carried, non-stowed fixtures during lock sync.
            // Beds and cages own occupants even when the visual is unhidden
            // at berth. Keep their fixture identities during simulation.
            f.Site.Stowed=m.Data.Function is TownBuildings.BedFunction or TownBuildings.SkeletonBedFunction or TownBuildings.CageFunction;
        }
    }

    static readonly Func<MachineRegistry,long>? MachineRevision=RegistryCounter();
    static Func<MachineRegistry,long>? RegistryCounter()
    {
        var getter=typeof(MachineRegistry).GetProperty("Revision",System.Reflection.BindingFlags.Instance|
            System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Public)?.GetMethod;
        return getter?.ReturnType==typeof(long) && getter.GetParameters().Length==0
            ? getter.CreateDelegate<Func<MachineRegistry,long>>() : null;
    }
    MachineRegistry? registry;
    long machineRevision=-1,siteRevision=-1,nextAudit;

    // Registry membership changes on add/remove/replacement, not movement
    // or power use. Always resolve again if the host lacks the membership counter.
    void ResolveMachines(World w)
    {
        long current=MachineRevision?.Invoke(w.Machines) ?? -1;
        if (current>=0 && machineRevision==current && ReferenceEquals(registry,w.Machines)) return;
        registry=w.Machines;
        machineRevision=current;
        foreach(var (id,f) in sites) f.Machine=w.Machines.Find(id);
    }

    void UpdateStatus(World w,Mounted f)
    {
        var s=f.Site;
        bool standing=s.Complete && !s.Destroyed && !s.Hibernated;
        // Plans reserve the same footprint as the finished furniture.
        // Only structures create a new floor or connection upon completion.
        bool inactive=s.Destroyed || s.Hibernated;
        if (f.Record!=s.Record || inactive!=f.Inactive)
        {
            Changed(f,false);
            f.Inactive=inactive;
            f.Climate=null;
            f.Record=s.Record;
            f.WalkThrough=w.SystemOf<ConstructionSystem>()?.Data(s.Record)?.CeilingPlacement==true ||
                w.SystemOf<ProductionSystem>()?.Data(s.Record) is {Farm:not null,InteriorFurniture:true};
            Changed(f,!inactive);
        }
        if (standing!=f.Standing)
        {
            f.Standing=standing;
            if (f.Structural || f.Record==Deck.Grate) Changed(f,standing);
        }
    }

    public void Move(World w,Deck deck,bool parked,CabinNavigation? cabins)=>
        Move(w,deck,parked,cabins,deck.Transform);

    internal void Move(World w,Deck deck,bool parked,CabinNavigation? cabins,in Matrix4x4 transform)
    {
        Centre=deck.Position;
        fertility.Clear();
        var combat=w.SystemOf<CombatSystem>();
        // BuildingRegistry.Move only changes spatial state. Revalidate IDs on
        // structural edits and periodically; still observe direct edits to
        // ownership and gameplay status on this very step.
        bool audit=w.Tick>=nextAudit;
        if (audit) { nextAudit=w.Tick+120; machineRevision=-1; }
        bool checkSites=audit || siteRevision!=w.Buildings.Revision;
        siteRevision=w.Buildings.Revision;
        ResolveMachines(w);
        removed.Clear();
        foreach (var (id,f) in sites)
        {
            var s=f.Site;
            if (s.Carried!=f.Pose || checkSites && !ReferenceEquals(w.Buildings.Find(id),s))
            {
                removed.Add(id);
                continue;
            }
            if (s.Record!=f.Record || f.Inactive!=(s.Destroyed || s.Hibernated) ||
                f.Standing!=(s.Complete && !f.Inactive)) UpdateStatus(w,f);
            bool standing=f.Standing;
            // At berth the client owns room cutaways, floor picking and
            // door animations. Drop the static overlay before moving.
            bool visible=cabins!=null && parked && standing && (f.House || s.Container!=null);
            s.Stowed=!visible;
            if (visible!=f.Visible) { f.Visible=visible; w.Buildings.Changed(); }
            var pos=Vector3.Transform(f.Pose.Local,transform);
            if (f.LastTurn!=deck.Rotation)
            {
                f.LastTurn=deck.Rotation;
                f.WorldTurn=Quaternion.Normalize(deck.Rotation*f.Pose.Turn);
            }
            var rot=f.WorldTurn;
            if (s.Position!=pos || s.Rotation!=rot)
            {
                w.Buildings.Move(s,pos,rot);
                w.Fixtures.RelocateBuilding(s);
            }
            if (f.Machine is { } m)
            {
                if (m.Position!=pos) m.MoveTo(pos);
                if (standing && m.Farm!=null && s.Owner==w.Player.Faction) RefreshFarm(w,f,m);
                else f.Climate=null;
            }
            if (f.Gun && combat!=null)
            {
                var look=Vector3.Transform(Vector3.UnitZ,rot);
                combat.MoveTurret(id,pos,MathF.Atan2(look.X,look.Z));
            }
        }
        if (retiring.Count!=0)
            foreach(var id in retiring.Keys.Where(x=>w.Machines.Find(x)==null).ToArray()) retiring.Remove(id);
        foreach (string id in removed) if (sites.Remove(id,out var gone))
        {
            if (w.Machines.Find(id)!=null) retiring[id]=gone;
            Changed(gone,false);
        }
        if (windowsDirty) UpdateOpenings();
        if (cabins!=null)
        {
            if (cabins.Poll())
            {
                dirty=true;
                w.Post($"飞艇 · {cabins.Rooms.Length} 座房屋的室内路线已更新。");
            }
            if (cabins.SyncLocks(w)) Refresh();
        }
        if (!dirty) return;
        changed=structural ? null : additions.ToArray();
        additions.Clear();
        structural=false;
        var parts=sites.Values.Where(f=>!f.Inactive && HighDeck.TypeOf(f.Record)!=null)
            .Select(f=>HighDeck.Piece.Pose(f.Site.Id,HighDeck.TypeOf(f.Record)!,f.Pose.Local,f.Pose.Turn,f.Standing)).ToArray();
        var previous=Sky;
        Sky=parts.Length==0 && Terraces==0 ? HighDeck.Empty : new(parts,
            [..sites.Values.Where(f=>!f.Inactive && !f.WalkThrough && f.Site.Container==null &&
                f.Pose.Local.Y>=99 && HighDeck.TypeOf(f.Record)==null && f.Site.Record!=Hull &&
                !f.Shelter && HighDeck.BlocksWalk(f.Record))
            .Select(f=>new HighDeck.Obstacle(f.Pose.Local,f.Pose.Turn,f.Half))],Terraces);
        if (!previous.Pieces.AsSpan().SequenceEqual(parts))
        {
            log?.Invoke($"tick={w.Tick} high deck built={Sky.Built.Length}/{parts.Length} rails={previous.Rails.Count}->{Sky.Rails.Count} levels={Sky.Levels.Length}");
            if (previous.Pieces.Length!=0)
                foreach(var p in parts)
                    if (!previous.Pieces.Contains(p))
                        log?.Invoke($"tick={w.Tick} high deck {p.Id} {p.Kind.Model} at={p.At} dir={p.Dir} complete={p.Complete}");
        }
        bool Aerial(Mounted f)=>HighDeck.TypeOf(f.Record)!=null ||
            f.Site.Container==null && f.Pose.Local.Y>=99 && Sky.Upper(f.Pose.Local);
        cabins?.Request([..sites.Values.Where(f=>!Aerial(f) && !f.WalkThrough && !f.Inactive && (f.Standing || !f.Structural) &&
            f.Pose.Carrier==Deck.Id && f.Record is not (Hull or Hold.Ladder or Deck.Grate))
            .Select(f=>f.Obstacle())],Terraces);
        // A reactivated walk mesh may have been idle through a lock change.
        // Never retain a path that was checked against the old lock state.
        if (cabins?.SyncLocks(w)==true) changed=null;
        Houses=[..sites.Values.Where(f=>f.House && f.Standing && f.Pose.Carrier==Deck.Id).Select(f=>f.Site.Id)];
        GunSites=[..sites.Values.Where(f=>f.Gun).Select(f=>f.Site.Id)];
        Access access=0;
        foreach(var f in sites.Values)
            if (f.Standing) access|=Hold.Flag(f.Site.Record,f.Pose.Local.X);
        Routes.Rebuild([..sites.Values.Where(f=>f.Standing && f.Site.Record==Deck.Stair).Select(f=>f.Pose.Local.X)],access,Terraces);
        foreach (var f in sites.Values)
        {
            if (Aerial(f) || f.Inactive || f.WalkThrough || f.Site.Record is Hull or Deck.Grate or Deck.Stair or Hold.Door or Hold.Ladder || f.Site.Container!=null) continue;
            // Build clearance is wider than the actual gun desk. Keep
            // the rear operator space and both routes off the plinth open.
            var half=f.Pose.Carrier==Hold.Id ? new Vector2(44,40) : f.Gun ? Vector2.Min(f.Half,new(8,5)) : f.Half;
            Routes.Block(f.Pose.Local,f.Pose.Turn,half);
        }
        dirty=false;
    }

    internal DeckArmour.Plate[] ArmourSkin {get;private set;}=DeckArmour.Solid;
    void UpdateOpenings()
    {
        windowsDirty=false;
        var openings=new int[Deck.Rows];
        foreach(var f in sites.Values)
        {
            if (!f.Standing || f.Site.Record!=Deck.Grate || f.Pose.Carrier!=Deck.Id) continue;
            int slot=Deck.WindowAt(f.Pose.Local);
            if (slot>=0) openings[slot/Deck.Columns]|=1<<(slot%Deck.Columns);
        }
        if (!OpenWindows.AsSpan().SequenceEqual(openings))
        {
            OpenWindows=openings;
            ArmourSkin=DeckArmour.Skin(openings);
        }
    }

    // The deck grid blocks the whole construction box, including flat
    // ground beside the steps. The baked mesh knows its actual outline.
    public bool NearHouse(Vector3 local)
    {
        if (Hold.Below(local)) return false;
        foreach(var site in sites.Values)
        {
            if (!site.House || !site.Standing) continue;
            var p=Vector3.Transform(local-site.Pose.Local,Quaternion.Conjugate(site.Pose.Turn));
            if (p.Y>=-10 && Math.Abs(p.X)<=site.Half.X+10 && Math.Abs(p.Z)<=site.Half.Y+10) return true;
        }
        return false;
    }

    public bool Target(World w,CharacterCold c,Deck deck,Vector3 local, out string? id,out Vector3 point,out float reach)
    {
        var doorId=c.DoorWalk ?? c.DoorJob?.Door;
        if (doorId!=null && w.Fixtures.Find(doorId) is { } door && Has(door.Building) &&
            w.Fixtures.DoorSpotOf(door) is { } leaf)
        {
            var world=deck.ToWorld(local);
            var work=Meitou.Simulation.Locks.LockSystem.WorkSpot(w,door,new(world.X,world.Z));
            point=deck.ToLocal(new(work.At.X,leaf.Foot,work.At.Y));
            reach=work.Reach;
            id=doorId;
            return true;
        }
        id=c.FetchSite ?? c.HaulSite ?? c.BuildSite ?? c.OperateSite ?? c.Running?.Site;
        return SiteTarget(w,id,c.BuildSite==id,out point,out reach);
    }

    // The centre of a large machine need not be walkable. Use its rotated
    // placement footprint, bounded so decorative wings don't grant remote use.
    internal static bool InReach(Vector3 relative,Vector2 half,float reach)
    {
        if (reach<=0) return false;
        var gap=Vector2.Max(Vector2.Zero,Vector2.Abs(new(relative.X,relative.Z))-Vector2.Clamp(half,Vector2.Zero,new(16)));
        return gap.LengthSquared()+relative.Y*relative.Y<=reach*reach;
    }

    internal bool InReach(BuildSite site,Vector3 relative,float reach)=>
        sites.TryGetValue(site.Id,out var item) && item.Site==site && InReach(relative,item.Half,reach);

    public bool SiteTarget(World w,string? id,bool building,out Vector3 point,out float reach)
    {
        point=default;
        reach=0;
        if (id==null || !sites.TryGetValue(id,out var item)) return false;
        if (HighDeck.TypeOf(item.Record)!=null)
        {
            if (!Sky.WorkSpots.TryGetValue(id,out point)) return false;
            reach=10;
            return true;
        }
        point=item.Site.Container!=null || item.Pose.Carrier==Hold.Id || Sky.Upper(item.Pose.Local) ? item.Pose.Local : Deck.Point(item.Pose.Local.X,item.Pose.Local.Z,Routes.Stairs);
        if (CeilingFloor(w,item.Site) is { } y) point.Y=y;
        if (item.Pose.Carrier==Hold.Id && Hold.Equipment(item.Site.Record))
        {
            // Construction needs the skid. Work and supply can use the
            // dedicated console on the transverse gallery.
            point=building || !item.Site.Complete ? Hold.Panel(point) : Hold.Console(point);
            reach=5;
            return true;
        }
        var machine=w.Machines.Find(id);
        float use = building ? 32 : Math.Max(6,machine?.Data.UseRange ?? 18);
        reach=MathF.Max(use,Math.Min(item.Half.X,item.Half.Y)+19);
        return true;
    }

    // A hanging lamp has its saved origin at the ceiling. The work
    // position and the engineer's height check belong to its floor below.
    internal static float? CeilingFloor(World w,BuildSite site)
    {
        if (site.Container is not { } parent || site.Carried is not { } pose || pose.Carrier!=Deck.Id ||
            w.SystemOf<ConstructionSystem>()?.Data(site.Record)?.CeilingPlacement!=true) return null;
        var room=w.SystemOf<Flight>()?.Cabins?.Rooms.FirstOrDefault(r=>r.Id==parent);
        var p=pose.Local+CabinNavigation.Offset;
        return room?.Volume.HighestFloorUpTo(p.X,p.Z,site.Floor)-CabinNavigation.Offset.Y;
    }

    public void Write(BinaryWriter b)
    {
        b.Write(sites.Count);
        foreach (var (id,f) in sites)
        {
            b.Write(id); b.Write(f.Site.Record);
            var p=f.Pose.Local; var q=f.Pose.Turn;
            b.Write(p.X); b.Write(p.Y); b.Write(p.Z);
            b.Write(q.X); b.Write(q.Y); b.Write(q.Z); b.Write(q.W);
            b.Write(f.Half.X); b.Write(f.Half.Y);
        }
    }

    public void Read(BinaryReader b)
    {
        int count=b.ReadInt32();
        if ((uint)count>100000) throw new InvalidDataException("Invalid deck site count");
        for (int i=0;i<count;i++)
        {
            var entry=new Saved(b.ReadString(),b.ReadString(),new(b.ReadSingle(),b.ReadSingle(),b.ReadSingle()),
                new(b.ReadSingle(),b.ReadSingle(),b.ReadSingle(),b.ReadSingle()),new(b.ReadSingle(),b.ReadSingle()));
            // Far camp corners exceed the old sphere. Other sites keep
            // their existing validation, including tall buildings on deck.
            if (!((HighDeck.SavedPosition(entry.Local) || entry.Local.LengthSquared()<1000000) && MathF.Abs(entry.Turn.LengthSquared()-1)<0.01f &&
                entry.Half.X>0 && entry.Half.Y>0 && entry.Half.LengthSquared()<200000))
                throw new InvalidDataException("Invalid saved deck site");
            loading.Add(entry);
        }
    }

    internal bool HasLadder(float side)=>sites.Values.Any(f=>f.Record==Hold.Ladder && f.Site.Complete &&
        !f.Inactive && Vector3.DistanceSquared(f.Pose.Local,Hold.Socket(side))<1);

    // Early routes could descend on the flat landing. Require a matching
    // saved stair first, then its verified, finished live counterpart.
    static bool SternPassenger(Vector3 p,float x)=>p.Y is >=-49 and <=17 &&
        Deck.OnSternStair(p,x) && !Hold.Below(p) && Math.Abs(p.Y-Deck.Height(p.Z))>1;
    public bool OccupiesHigh(Vector3 p)=>sites.Values.Any(f=>f.Site.Complete && !f.Inactive &&
        HighDeck.TypeOf(f.Record) is { } k && HighDeck.Piece.Pose(f.Site.Id,k,f.Pose.Local,f.Pose.Turn,true).Holds(p));
    public bool SavedHigh(Vector3 p)=>loading.Any(f=>HighDeck.TypeOf(f.Record) is { } k &&
        HighDeck.Piece.Pose(f.Id,k,f.Local,f.Turn,true).Holds(p));
    public bool SavedStern(Vector3 p)=>loading.Any(f=>f.Record==Deck.Stair && SternPassenger(p,f.Local.X));
    public bool RestoreStern(Vector3 p)=>sites.Values.Any(f=>f.Record==Deck.Stair && f.Site.Complete &&
        !f.Inactive && f.Pose.Carrier==Deck.Id && SternPassenger(p,f.Pose.Local.X));

    public bool SavedOverhang(Vector3 position)=>loading.Any(f=>
    {
        if (f.Record==Hull) return false;
        var p=Vector3.Transform(position-f.Local,Quaternion.Conjugate(f.Turn));
        return Math.Abs(p.X)<f.Half.X+40 && Math.Abs(p.Z)<f.Half.Y+40 && p.Y>=-10;
    });

    public void Restore(World w,Deck deck)
    {
        var taken=new HashSet<Vector3>();
        foreach(var entry in loading)
            if (Hold.Interior(entry.Local)) taken.Add(entry.Local);
        foreach (var f in loading)
        {
            var s=w.Buildings.Find(f.Id);
            if (s==null || s.Record!=f.Record || s.Owner!=w.Player.Faction || s.LevelPlacement!=null ||
                s.Carried!=null || s.TownBuilt || !(Vector3.DistanceSquared(s.Position,deck.ToWorld(f.Local))<4))
            {
                log?.Invoke($"skipped unverified deck site {f.Id}");
                continue;
            }
            var at=w.SystemOf<ConstructionSystem>()?.Data(s.Record)?.HasGunTurret==true
                ? Deck.RefitGun(f.Local,s.Record==BallTurret.Wing) : f.Local;
            if (s.Record==Hold.Ladder && Vector3.DistanceSquared(at,new(MathF.CopySign(480,at.X),16,65))<1)
                at=Hold.Socket(at.X);
            if (s.Record==Deck.Grate && Deck.WindowAt(at) is int slot && slot>=0)
                at=Deck.Windows[slot].Position;
            var turn=f.Turn;
            var half=f.Half;
            if (Hold.Equipment(s.Record) && at.Y>=15 && s.Container==null)
            {
                var seats=Hold.Seats.Where(n=>n.NodeType==Hold.Node(s.Record) &&
                    !taken.Any(a=>Vector3.DistanceSquared(a,n.Position)<4)).OrderBy(n=>Vector3.DistanceSquared(n.Position,at));
                foreach(var seat in seats)
                {
                    log?.Invoke($"hold refit {s.Id} from={at} to={seat.Position}");
                    at=seat.Position;
                    taken.Add(at);
                    turn=Quaternion.Identity;
                    half=new(40);
                    break;
                }
            }
            Attach(w,s,at,turn,half);
        }
        if (loading.Count>0) log?.Invoke($"tick={w.Tick} town={Id} restored sites={sites.Count} saved={loading.Count}");
        loading.Clear();
    }
}
