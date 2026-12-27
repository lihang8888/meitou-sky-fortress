// SPDX-License-Identifier: GPL-3.0-or-later
using System.Numerics;
using Meitou.Modding;
using Meitou.Simulation;
using Meitou.Simulation.Carriers;
using Meitou.Simulation.Ai;
using Meitou.Simulation.Construction;
using Meitou.Simulation.Player;
using Meitou.Simulation.Movement;
using Meitou.Data.Gameplay.Ai;
using Meitou.Simulation.Production;

namespace SkyFortressLab;

public enum ActionKind { Board, Walk, Fly, Stop, Leave, Status, Go=8, Heading, Turn, Speed, Throttle,
    Takeoff, Land, Alt, Rise, Build, Ramp=19, Station, Lights, Follow, Cruise, Repath, Rescue }
internal sealed record DirectControl(bool Enabled) : SimCommand;
internal sealed record PlacementSession(bool Active) : SimCommand;
internal sealed record TerraceOrder(int Mask):SimCommand;
public sealed record PilotCommand(ActionKind Action, CharacterId Who, Vector2 Goal = default) : SimCommand
{
    public bool Append {get;init;}
    public float? CabinY {get;init;}
    internal Vector3 Destination=>DestinationOn(default);
    internal Vector3 DestinationOn(ReadOnlySpan<float> stairs)=>new(Goal.X,CabinY ?? Deck.Height(Goal.X,Goal.Y,stairs),Goal.Y);
}

public sealed partial class Flight(Action<string>? log = null) : ITickSystem, IModSaveData, IStateHashed, ISnapshotSource
{
    sealed class Rider(CharacterId id,LastingId lasting,Vector3 home,Vector3 at)
    {
        public readonly CharacterId Id=id;
        public readonly LastingId Saved=lasting;
        public readonly Vector3 Home=home;
        public readonly CarrierPlace Place=new(Deck.Id);
        public readonly Queue<Vector3> Steps=new();
        public readonly Queue<Vector3> Stops=new();
        public Vector3 Local=at, Goal=at;
        public int Version=-1;
        public Errand? Errand;
        public string? Work,MealSite,Avoid,AvoidJob;
        public long NextMeal,RetryAfter;
        public long NextFoodLog,LastHit=-1;
        public bool Down;
        public int Stalled;
        public (Vector3 At,string? Work,bool Operating,string? Clip)? LastSample;
        public bool NativeMeal,Approach;
        public float Reach;
        public bool Disembark,RoomRoute,Blocked,ManualWalk;
        public Vector3? ShoreGoal;
        public int Crossing; // +1 aboard, -1 ashore
        public void Aim(Vector3 target,string? work=null,float reach=0,bool manual=false)
        {
            Errand=null;
            MealSite=null;
            NativeMeal=Approach=false;
            Stalled=0;
            ManualWalk=manual;
            Stops.Clear();
            Goal=target;
            Work=work;
            Reach=reach;
            Version=-1;
        }
    }

    readonly Dictionary<CharacterId,Rider> crew=new();
    readonly Helm helm=new();
    readonly ShipTown town=new(log);
    internal CabinNavigation? Cabins {get;init;}
    LastingId owner;
    bool active, restore;
    readonly List<CharacterId> missing=[];
    public static bool InBounds(Vector2 v,int terraces=0) => Deck.Inside(v.X,v.Y,default,terraces);

    // Movement also accepts the sloping treads between the main deck
    // and gun galleries. Construction still sees only the flat floors.
    internal static bool PickWalk(Deck deck,Vector3 origin,Vector3 ray,out Vector2 goal,out float t,ReadOnlySpan<float> stairs=default,int terraces=0)
    {
        goal=default;
        t=float.PositiveInfinity;
        if (ray.Y>=-.0001f) return false;
        var p=deck.ToLocal(origin);
        var d=Vector3.Transform(ray,Quaternion.Conjugate(deck.Rotation));
        // y = baseY + slope * (z - edge)
        foreach(var (baseY,slope,edge,sx) in WalkPlanes)
        {
            float denom=d.Y-slope*d.Z-sx*d.X;
            if (denom>=-.0001f) continue;
            float hit=(baseY+slope*(p.Z-edge)+sx*p.X-p.Y)/denom;
            if (!(hit>0 && hit<t)) continue;
            var point=p+hit*d;
            // A round trip through large world coordinates can put the
            // shared ramp hinge a fraction beyond the last deck cell.
            if (Math.Abs(point.Z-ShipView.Gate.Z)<.01f) point.Z=ShipView.Gate.Z;
            if (!Deck.Inside(point.X,point.Z,stairs,terraces) || Math.Abs(Deck.Height(point.X,point.Z,stairs)-point.Y)>.05f) continue;
            goal=new(point.X,point.Z);
            t=hit;
        }
        return float.IsFinite(t);
    }
    static readonly (float BaseY,float Slope,float Edge,float Sx)[] WalkPlanes=
        [(100,0,0,0),(16-530*84f/110,0,0,84f/110),(16-530*84f/110,0,0,-84f/110),
         (16,0,0,0),(-48,0,0,0),(80,0,0,-.64f),(80,0,0,.64f),(16,64f/90,-648,0)];

    void Report(World w,string message)
    {
        log?.Invoke($"tick={w.Tick} {message}");
        w.Post("飞艇 · "+message);
    }

    long checkedRevision=-1;
    int checkedFaction=-1;

    // Construction completes during SlowWorld. Claim the finished site before
    // publishing that tick, even if nobody is selected or aboard.
    void ActivateHull(World w)
    {
        if (active || w.Player.Faction<0 ||
            checkedRevision==w.Buildings.Revision && checkedFaction==w.Player.Faction) return;
        checkedRevision=w.Buildings.Revision;
        checkedFaction=w.Player.Faction;
        var hull=w.Buildings.All.FirstOrDefault(s=>s.Record==ShipTown.Hull && s.Owner==w.Player.Faction &&
            s.Complete && !s.Destroyed && !s.Dismantling && !s.Hibernated && s.Carried==null &&
            !s.TownBuilt && s.LevelPlacement==null && s.Parent==null);
        if (hull==null) return;
        var dir=Vector3.Transform(Vector3.UnitZ,hull.Rotation);
        if (!helm.Mount(w,hull.Position,MathF.Atan2(dir.X,dir.Z)))
        {
            checkedRevision=-1; // Terrain not ready yet.
            return;
        }
        active=true;
        town.MountHull(w,hull);
        town.IndexWorld(w);
        log?.Invoke($"tick={w.Tick} commissioned hull={hull.Id} at={helm.Position} yaw={helm.Yaw} crew=0");
    }

    void CancelWork(World w,Rider r,CharacterCold c)
    {
        if (town.Has(c.Gunning) || town.Has(c.TurretHand) || town.Has(c.OperateSite) || town.Has(c.BuildSite) || town.Has(c.Running?.Site) ||
            c.DoorWalk!=null || c.DoorJob!=null)
            PlayerOrders.Stop(w,r.Id.Slot,c);
        r.Aim(r.Local);
    }

    void Leave(World w,Rider r,CharacterCold c)
    {
        if (!helm.Landed || !helm.Ramp || helm.Extension<1 || !SafeFoot(w,out _))
        { BoardingNotice(w,"请先停泊并放好舷梯再下船。"); return; }
        CancelWork(w,r,c);
        r.Aim(ShipView.Gate,manual:true);
        r.ShoreGoal=null;
        r.Disembark=true;
    }

    void Empty(World w)
    {
        if (crew.Count!=0) return;
        helm.Order(w,ActionKind.Stop,default);
        if (town.Count>0 || helm.Ramp) return;
        owner=LastingId.None;
        active=false;
        loose.Clear();
        w.CarrierSpaces.SetFloors(Deck.Id.Owner,[]);
    }

    static void AppendStop(World w,Queue<Vector3> stops,Vector3 destination)
    {
        if (stops.Count<16) stops.Enqueue(destination);
        else w.Post("甲板路线已满，最多追加 16 个地点。");
    }

    bool ValidWalk(PilotCommand cmd,Vector3 target)=>float.IsFinite(target.LengthSquared()) &&
        (cmd.CabinY==null ? Deck.Inside(target.X,target.Z,town.Routes.Stairs,town.Terraces) :
            town.Sky.Upper(target) || Hold.On(target,town.Routes.Links) || Cabins?.Supported(target)==true);

    void Command(World w,PilotCommand cmd)
    {
        if (cmd.Seat!=0) return;
        if (cmd.Action==ActionKind.Board) { Board(w,cmd.Who);return; }
        var destination=cmd.DestinationOn(town.Routes.Stairs);
        if (cmd.Action==ActionKind.Walk && !crew.ContainsKey(cmd.Who))
        {
            if (ValidWalk(cmd,destination)) Board(w,cmd.Who,destination,cmd.Append);
            return;
        }
        if (!active) return;
        log?.Invoke($"tick={w.Tick} command={cmd.Action} selected={cmd.Who} goal={cmd.Goal} cabinY={cmd.CabinY}");
        if (cmd.Action==ActionKind.Status)
        {
            log?.Invoke($"tick={w.Tick} {helm.Status} town={town.Id} centre={town.Centre} crew={crew.Count} sites={town.Count} guns={town.Guns}");
            w.Post($"浮空基地 · 船员 {crew.Count} · 设施 {town.Facilities} · 在建 {town.Unfinished} · 炮台 {town.Guns}");
            return;
        }
        if (cmd.Action is not (ActionKind.Leave or ActionKind.Walk))
        {
            if (cmd.Action==ActionKind.Ramp && !helm.Ramp && helm.Trimming)
            { Report(w,"待系泊高度稳定后再放梯。"); return; }
            if (cmd.Action==ActionKind.Ramp && !helm.Ramp && helm.Landed && !SafeFoot(w,out _))
            { Report(w,"船首前方地面不平或坡度过大，请调整船位。"); return; }
            if (cmd.Action is ActionKind.Ramp or ActionKind.Takeoff or ActionKind.Go or ActionKind.Rescue &&
                crew.Values.Any(x=>x.Disembark || x.Crossing!=0))
            { Report(w,"请等队员离开舷梯。"); return; }
            if (cmd.Action==ActionKind.Repath) { town.Refresh(); Report(w,"正在重新计算甲板路线。"); return; }
            if (cmd.Action==ActionKind.Rescue)
            {
                foreach (var rider in crew.Values)
                {
                    if (w.Characters.Cold(rider.Id.Slot) is not { } person || person.Aboard!=rider.Place) continue;
                    CancelWork(w,rider,person);
                    rider.Local=new((rider.Id.Slot%11)*15,16,-45);
                    rider.Aim(rider.Local);
                }
                return;
            }
            helm.Order(w,cmd.Action,cmd.Goal);
            if (cmd.Action==ActionKind.Ramp) log?.Invoke($"tick={w.Tick} bow ramp={helm.Ramp} contact={landing}");
            log?.Invoke($"tick={w.Tick} {helm.Status}");
            return;
        }
        if (!crew.TryGetValue(cmd.Who,out var r) || !w.Characters.TryResolveNext(r.Id,out int slot) ||
            w.Characters.Cold(slot) is not { } c || c.Aboard!=r.Place) return;
        if (cmd.Action==ActionKind.Walk && !ValidWalk(cmd,destination)) return;
        // Preserve the active leg even when two clicks arrive in one tick,
        // before the first path exists. Only walking orders can be chained.
        if (cmd.Action==ActionKind.Walk && cmd.Append && r.Work==null && !r.Disembark && r.Crossing>=0 &&
            (r.Crossing>0 || r.Steps.Count!=0 || r.Version<0 && r.Local!=r.Goal || r.Stops.Count!=0))
        {
            AppendStop(w,r.Stops,destination);
            return;
        }
        if (r.Crossing!=0)
        {
            if (cmd.Action==ActionKind.Walk)
            {
                r.Crossing=1;
                r.ShoreGoal=null;
                r.Aim(destination,manual:true);
            }
            else if (cmd.Action==ActionKind.Leave) { r.Stops.Clear(); r.Crossing=-1; r.ShoreGoal=null; }
            return;
        }
        r.Disembark=false;
        r.ShoreGoal=null;
        switch (cmd.Action)
        {
            case ActionKind.Leave: Leave(w,r,c); break;
            case ActionKind.Walk:
                CancelWork(w,r,c);
                r.Aim(destination,manual:true);
                break;
        }
    }

    public void Inputs(World w,IReadOnlyList<SimCommand> commands)
    {
        if (w.Settings.Server!=null) return;
        if (restore) Restore(w);
        ActivateHull(w);
        if (active) town.ClaimNewSites(w,helm.Pose,commands);
        foreach (var input in commands)
        {
            if (input is DirectControl {Seat:0} direct && active) helm.Manual=direct.Enabled;
            if (input is PlacementSession {Seat:0} placement && active) helm.Editing=placement.Active;
            if (active && input is PlaceBuildings {Seat:0} batch && log!=null)
            {
                foreach(var plan in batch.Plans)
                {
                    var local=helm.Pose.ToLocal(plan.Position);
                    if (Math.Abs(local.X)>1500 || Math.Abs(local.Z)>1500) continue;
                    var floor=w.CarrierSpaces.OpenAt(plan.Position);
                    log($"tick={w.Tick} placement confirm record={plan.Record} world={plan.Position} local={local} " +
                        $"deck={(floor!=null && Hold.Ours(floor.Carrier) ? floor.Height.ToString("F1") : "none")}");
                }
            }
            if (active && input is TerraceOrder {Seat:0,Mask:>=0 and <=3} change)
            {
                int removed=town.Terraces&~change.Mask;
                bool Outboard(Vector3 p)=>Math.Abs(p.X)>530 && (Deck.Side(p.X)&removed)!=0;
                if (!helm.Landed || helm.Trimming) Report(w,"请在系泊稳定后改装露台。");
                else if (town.Sky.Pieces.Any(p=>!p.Clear(change.Mask))) Report(w,"气囊高架占用这一侧，请先拆除。");
                else if (removed!=0 && (town.HasOutboardSite(removed) || loose.Values.Any(c=>Outboard(c.Local)) ||
                    crew.Values.Any(r=>Outboard(r.Local) || Outboard(r.Goal) || r.Stops.Any(Outboard) || r.Steps.Any(Outboard)) ||
                    incoming.Values.Any(i=>i.Destination is { } p && Outboard(p) || i.Stops.Any(Outboard))))
                    Report(w,"请先清空待拆侧的建筑、蓝图、散落物品、人员和移动目标。");
                else
                {
                    town.SetTerraces(change.Mask);
                    Report(w,change.Mask switch {0=>"露台已收起。",1=>"左舷露台已展开。",2=>"右舷露台已展开。",_=>"两舷露台已展开。"});
                }
            }
            if (active && input is EnergyOrder {Seat:0} control) town.Switch(w,control);
            if (active && input is ServiceOrder {Seat:0} service) BeginService(w,service);
            if (input is PilotCommand cmd) Command(w,cmd);
            if (input is MoveOrder {Seat:0,Queued:false,Attack:false} move && helm.Landed && crew.Count!=0)
            {
                foreach(var id in w.Ordered(move,move.Characters))
                {
                    if (!crew.TryGetValue(id,out var rider) || w.Characters.Cold(id.Slot) is not { } actor ||
                        actor.Aboard!=rider.Place || actor.Medical?.Incapacitated==true) continue;
                    var dest=move.Points!=null && move.Points.TryGetValue(id,out var own) ? own : move.Target;
                    if (!float.IsFinite(dest.LengthSquared())) continue;
                    // Native room and map presses can arrive as a MoveOrder
                    // instead of a world press. An upstairs floor isn't shore.
                    var local=helm.Pose.ToLocal(dest);
                    if (Hold.On(local,town.Routes.Links) || Cabins?.Supported(local)==true)
                    {
                        PlayerOrders.Stop(w,id.Slot,actor);
                        if (rider.Crossing!=0) rider.Crossing=1;
                        rider.Disembark=false;
                        rider.ShoreGoal=null;
                        rider.Aim(local,manual:true);
                        continue;
                    }
                    if (!helm.Ramp || helm.Extension<1 || w.CarrierSpaces.OpenAt(dest)?.Carrier==Deck.Id) continue;
                    PlayerOrders.Stop(w,id.Slot,actor);
                    if (rider.Crossing!=0) rider.Crossing=-1;
                    else Leave(w,rider,actor);
                    if (rider.Disembark || rider.Crossing<0) rider.ShoreGoal=dest;
                }
            }
            if (input is StopCommand {Seat:0} stop)
                foreach (var who in w.Ordered(stop,stop.Characters))
                {
                    if (incoming.Remove(who,out var pending) && pending.Order!=null &&
                        w.Characters.TryResolveNext(who,out int index) && w.Characters.Cold(index) is { } ground &&
                        ReferenceEquals(ground.OrderQueue.Front,pending.Order))
                        PlayerOrders.Stop(w,index,ground);
                    if (crew.TryGetValue(who,out var r))
                    {
                        r.ShoreGoal=null;
                        r.Disembark=false;
                        r.Aim(r.Crossing==0 ? r.Local : ShipView.Gate);
                    }
                }
        }
        if (active)
        {
            PrepareDefence(w);
            foreach(var r in crew.Values) Serve(w,r);
            town.Prepare(w);
        }
    }

    public void Schedule(World w)
    {
        // BuildMode and ConstructionSystem both consult these floors. Their
        // openness controls placement, independent of the voluntary helm lock.
        if (active) w.CarrierSpaces.SetFloors(Deck.Id.Owner,[helm.Pose.Floor(false) with {Nodes=town.Sky.MainNodes},Hold.Floor(helm.Pose),Hold.Gallery(helm.Pose),helm.Pose.Gallery(false,town.Routes.GalleryAreas),..helm.Pose.Terraces(town.Terraces),..town.Sky.Floors(helm.Pose)]);
    }

    void RecoverWork(World w,Rider r,CharacterCold c,Vector3 before)
    {
        if (r.Work is not { } id || r.ManualWalk || r.Disembark || !town.Has(id) || Cabins?.Busy==true ||
            r.Local!=before || (!r.Blocked && r.Steps.Count==0 && r.MealSite==null))
        {
            r.Stalled=0;
            return;
        }
        // Give opening doors time. Replan once without waiting for an edit
        // to the ship. Never cancel a player's direct order or permanent jobs.
        int delay=r.Blocked ? 45 : 150;
        if (++r.Stalled==delay) r.Version=-1;
        if (r.Stalled<2*delay) return;
        bool job=c.Running?.Source==TaskSource.Job;
        if (!job && r.MealSite==null) { r.Stalled=0; return; }
        r.Avoid=id;
        r.AvoidJob=job ? c.Running?.Site : null;
        r.RetryAfter=w.Tick+300;
        if (r.MealSite!=null) r.NextMeal=w.Tick+1;
        log?.Invoke($"tick={w.Tick} defer crew={r.Id} work={id} source={c.Running?.Source} meal={r.MealSite!=null}");
        if (job || r.NativeMeal && c.Running?.Source==TaskSource.Goal)
            TaskStart.End(w,r.Id.Slot,TaskEnd.Stopped);
        r.Aim(r.Local);
        DecisionSystem.Request(c);
    }

    // Every main-deck leg uses the same policy, including the approaches
    // to high camps. A grid route can end at a nearby unoccupied cell.
    // That's fine for a formation offset, but not for a transfer or job.
    bool DeckPath(World w,Rider r,bool ladder=false)
    {
        var from=r.Local;
        var to=r.Goal;
        float limit=ladder ? 10 : to==ShipView.Gate ? 15 : r.Reach>0 ? r.Reach : 25;
        r.RoomRoute=false;
        r.Steps.Clear();
        if (from==to) return true;

        bool fine=Cabins is {Ready:true} && !(Hold.Below(from) && Hold.Below(to));
        bool required=Cabins!=null && (Cabins.UsesMesh(from) || Cabins.UsesMesh(to));
        bool near=fine && (town.NearHouse(from) || town.NearHouse(to));
        bool stern=fine && (from.Z< -596 || to.Z< -596) && !Hold.Below(from) && !Hold.Below(to);
        bool Mesh()
        {
            r.RoomRoute=true;
            return RoomPath(w,r,limit);
        }

        // Never let an exterior grid route bypass a door or project an
        // indoor target onto the deck below. Prefer actual walls and stairs
        // over placement boxes on exterior approaches as well.
        if (required || (near && r.Work==null)) return Mesh();
        if ((near || stern) && Mesh()) return true;
        r.RoomRoute=false;
        if (town.Routes.Route(from,to,r.Reach,r.Steps))
        {
            if (!fine && !ladder && to!=ShipView.Gate && r.Reach==0 || Within(r.Steps,from,to,limit)) return true;
        }
        return fine && !near && !stern && Mesh();
    }

    static bool Within(Queue<Vector3> path,Vector3 start,Vector3 goal,float limit)=>
        Vector3.DistanceSquared(path.LastOrDefault(start),goal)<=limit*limit;

    bool RoomPath(World w,Rider r,float limit)
    {
        bool ToRoom(Vector3 from,Queue<Vector3> path)
        {
            if (Cabins!.Route(from,r.Goal,path) && Within(path,from,r.Goal,limit)) return true;
            if (r.Work is not { } id || w.Buildings.Find(id) is not {Container:{ } parent} site ||
                r.Reach<=0 || Cabins.Busy) return false;
            var pose=helm.Pose;
            var hot=w.Characters.Next[r.Id.Slot];
            bool machine=site.Complete && w.Machines.Find(id)!=null;
            bool Accept(Vector3 p)
            {
                hot.Position=pose.ToWorld(p);
                return !machine || CrewFood.Near(w,hot,id);
            }
            if (!Cabins.Approach(from,r.Goal,path,parent,site.Floor,r.Reach,Accept)) return false;
            r.Approach=true;
            log?.Invoke($"tick={w.Tick} approach crew={r.Id} work={id} endpoint={(path.Count==0 ? from : path.Last())}");
            return true;
        }
        var start=Hold.Below(r.Local);
        if (!start && !Hold.Below(r.Goal)) return ToRoom(r.Local,r.Steps);
        r.Steps.Clear();
        var first=new Queue<Vector3>();
        var second=new Queue<Vector3>();
        var inside=start ? r.Local : r.Goal;
        var room=start ? r.Goal : r.Local;
        // Hand off at a flat apron, never by projecting a cabin through
        // the ceiling. Try the other end if a house blocks an approach.
        foreach(var via in town.Routes.Landings().OrderBy(v=>Vector3.DistanceSquared(room,v)+Vector3.DistanceSquared(inside,v)))
        {
            if (start ? !town.Routes.Route(inside,via,0,first) : !Cabins!.Route(room,via,first)) continue;
            var landing=first.LastOrDefault(r.Local);
            if (Vector3.DistanceSquared(landing,via)>12*12) continue;
            if (start ? !ToRoom(landing,second) :
                !town.Routes.Route(landing,inside,r.Reach,second) || !Within(second,landing,inside,limit)) continue;
            foreach(var p in first) r.Steps.Enqueue(p);
            foreach(var p in second) r.Steps.Enqueue(p);
            return true;
        }
        return false;
    }

    public void SlowWorld(World w)
    {
        if (w.Settings.Server!=null) return;
        ActivateHull(w);
        if (!active) return;
        long traceStart=FlightTrace.Clock();
        ObserveGuns(w);
        if (helm.Ramp && landing==null && !SafeFoot(w,out _))
        {
            helm.Ramp=false;
            Report(w,"船首前方没有安全落点，舷梯保持收起。");
        }
        town.ClaimNewSites(w,helm.Pose,[]);
        bool descending=helm.Landing;
        bool held=helm.TerrainHold;
        var priorPose=helm.Pose;
        float turn=helm.Advance(w);
        if (!held && helm.TerrainHold)
            log?.Invoke($"tick={w.Tick} terrain hold at={helm.Position} agl={helm.Position.Y-helm.GroundLevel} {helm.Status}");
        if (descending && !helm.Landing)
            log?.Invoke($"tick={w.Tick} descent ended parked={helm.Landed} at={helm.Position} agl={helm.Position.Y-helm.GroundLevel}");
        if (!helm.Ramp && helm.Extension<=0) landing=null;
        var deck=helm.Pose;
        long moveStart=FlightTrace.Clock();
        town.Move(w,deck,helm.Landed && helm.Vertical==0,Cabins);
        long movedAt=FlightTrace.Clock();
        MoveLoose(w,deck);
        town.Supply(w,helm);
        AdvanceBoarding(w);
        var movement=w.SystemOf<MovementSystem>();
        long crewStart=FlightTrace.Clock();
        missing.Clear();
        foreach (var r in crew.Values)
        {
            if (!w.Characters.TryResolveNext(r.Id,out int slot) ||
                w.Characters.Cold(slot) is not { } c ||
                c.Aboard!=r.Place && !RestoreBinding(w,r,c,slot,priorPose))
            { missing.Add(r.Id); continue; }
            ref var hot=ref w.Characters.Next[slot];
            if (!c.CarriedBy.IsNone)
            {
                c.Aboard=null;
                missing.Add(r.Id);
                continue;
            }
            if (r.Crossing!=0)
            {
                var foot=landing ?? helm.Pose.ToWorld(ShipView.Gate);
                if (r.Crossing<0 && !SafeFoot(w,out foot)) { r.Crossing=1; r.Aim(ShipView.Gate); }
                var end=r.Crossing>0 ? ShipView.Gate : deck.ToLocal(foot);
                float step=Pace(w,movement,slot,c)*w.TickSeconds;
                var delta=end-r.Local;
                bool done=delta.LengthSquared()<=step*step || c.Medical?.Incapacitated==true;
                r.Local=done ? end : r.Local+Vector3.Normalize(delta)*step;
                hot.Position=deck.ToWorld(r.Local);
                hot.Velocity=r.Place.Walk=done ? Vector3.Zero : Vector3.Transform(Vector3.Normalize(delta)*step/w.TickSeconds,deck.Rotation);
                if (!done) hot.Yaw=MathF.Atan2(hot.Velocity.X,hot.Velocity.Z);
                if (done)
                {
                    if (r.Crossing<0)
                    {
                        c.Aboard=null;
                        missing.Add(r.Id);
                        if (r.ShoreGoal is { } dest && c.Medical?.Incapacitated!=true)
                            w.GiveOrder(r.Id,TaskType.MoveCusOrdered,point:dest);
                        log?.Invoke($"tick={w.Tick} ashore {r.Id} onward={r.ShoreGoal}");
                    }
                    r.Crossing=0;
                    r.Disembark=false;
                    r.Version=-1;
                }
                continue;
            }
            // An old save or a removed stair can leave a rider mid-flight
            // between decks. Prefer the upper deck if the last link is gone.
            if (Hold.Below(r.Local) && !Hold.On(r.Local,town.Routes.Links))
            {
                r.Local=r.Local.Z<-600 ? Deck.Point(r.Local.X,-760) : new(MathF.CopySign(280,r.Local.X),Hold.GalleryY,-65);
                r.Aim(r.Local);
            }
            if (r.Local.Z is >Deck.SternFoot and < -630 && r.Local.Y is >-47 and <=17 &&
                MathF.Abs(r.Local.Y-Deck.Height(r.Local.Z))<2 &&
                !Deck.StairAt(r.Local.X,r.Local.Z,town.Routes.Stairs) && Math.Abs(r.Local.X)<=376 && !Hold.Below(r.Local))
            {
                r.Local=Deck.Point(r.Local.X,town.Routes.Stairs.Length==0 || r.Local.Y>=-16 ? -580 : -750);
                r.Stops.Clear();
                r.Aim(r.Local);
                log?.Invoke($"tick={w.Tick} stern stair landing {r.Id} at={r.Local}");
            }
            if (r.Avoid!=null && w.Tick>=r.RetryAfter) r.Avoid=r.AvoidJob=null;
            ReleaseAid(w,r,c);
            ObserveCondition(w,r,c);
            bool meal=Meal(w,r,c);
            if (!meal && r.MealSite!=null)
            {
                log?.Invoke($"tick={w.Tick} meal ended crew={r.Id} store={r.MealSite} native={r.NativeMeal} fed={c.Medical?.Fed:F3}");
                r.Aim(r.Local);
            }
            if (c.Medical?.Incapacitated==true || c.ModHold!=null)
            {
                r.Disembark=false;
                r.Aim(r.Local);
            }
            else if (!r.Disembark && (c.PickingUpItem ?? c.FetchItem) is { } itemId && loose.TryGetValue(itemId,out var cargo))
            {
                string cargoKey="@loose/"+itemId;
                if (r.Work!=cargoKey || r.Goal!=cargo.Local) r.Aim(cargo.Local,cargoKey,10);
                if (c.PickingUpItem!=null)
                {
                    var goal=deck.ToWorld(cargo.Local);
                    hot.Goal=new(goal.X,goal.Z);
                }
            }
            else if (!meal && !r.Disembark && town.Target(w,c,deck,r.Local,out var job,out var point,out float reach))
            {
                // A ceiling work point becomes available once its house
                // has finished loading, possibly after the job was assigned.
                if (r.Work!=job || Math.Abs(r.Goal.Y-point.Y)>10)
                {
                    if (r.ManualWalk)
                        log?.Invoke($"tick={w.Tick} walk replaced crew={r.Id} by={job} source={c.Running?.Source} row={c.Running?.Row} goal={r.Goal}");
                    r.Aim(point,job,reach);
                    log?.Invoke($"tick={w.Tick} crew={r.Id} work={job} target={point}");
                }
            }
            else if (!meal && r.Work!=null) r.Aim(r.Local);

            if (r.Version!=town.Routes.Version && !r.Blocked && town.KeepRoute(r.Version,r.Local,r.Steps))
                r.Version=town.Routes.Version;
            if (r.Version!=town.Routes.Version)
            {
                r.Version=town.Routes.Version;
                r.Approach=false;
                r.Blocked=!(town.Sky.Upper(r.Local) || town.Sky.Upper(r.Goal)
                    ? HighRoute(w,r) : DeckPath(w,r));
                if (r.Blocked && Cabins?.Busy!=true)
                {
                    r.Disembark=false;
                    log?.Invoke($"tick={w.Tick} No deck route for {r.Id} from={r.Local} to={r.Goal} work={r.Work} reach={r.Reach} mesh={r.RoomRoute}");
                    bool disconnected=town.Routes.Stairs.Length==0 && (town.Routes.Links&(Access.PortDoor|Access.StarboardDoor))==0 && (r.Local.Z<=Deck.SternEdge)!=(r.Goal.Z<=Deck.SternEdge);
                    BoardingNotice(w,disconnected ? "尾台未连通，请建造舰尾连接梯或尾舱通道。" :
                        r.RoomRoute ? "无法通往舱室，请检查门锁、门外落脚点和楼梯。" : "甲板路线受阻，请检查通道。");
                }
            }
            float dt=w.TickSeconds;
            float speed=Pace(w,movement,slot,c);
            var before=r.Local;
            float remaining=speed*dt;
            if (r.Blocked) r.Steps.Clear();
            while (remaining>0 && r.Steps.TryPeek(out var to))
            {
                if (r.RoomRoute && c.DoorWalk==null && c.DoorJob==null && Cabins!.WaitAtDoor(w,r.Local,to)) break;
                var diff=to-r.Local;
                float distance=diff.Length();
                if (distance>remaining) { r.Local+=diff*(remaining/distance); break; }
                remaining-=distance;
                r.Local=r.Steps.Dequeue();
            }
            if (!r.Blocked && !r.Approach && r.Steps.Count==0 && remaining>0 && r.Work!=null && !c.Operating && Vector3.DistanceSquared(r.Local,r.Goal)>0.01f)
            {
                // Approach the use marker from the last reachable cell. A
                // seat or gun post may be inside its own blocked footprint.
                var diff=r.Goal-r.Local;
                if (diff.Length()<=r.Reach+8)
                    r.Local+=Vector3.Normalize(diff)*Math.Min(diff.Length(),remaining);
            }
            // Segment interpolation at the lip of a stair can otherwise cut
            // through the first tread when the grid straddles the hinge.
            if (!r.RoomRoute && before!=r.Local && !town.Sky.Upper(r.Local))
            {
                if (Hold.On(r.Local,town.Routes.Links)) r.Local.Y=Hold.Height(r.Local.X,r.Local.Z);
                else if (Math.Abs(Deck.Height(r.Local.X,r.Local.Z,town.Routes.Stairs)-r.Local.Y)<8) r.Local.Y=Deck.Height(r.Local.X,r.Local.Z,town.Routes.Stairs);
            }
            if (!r.Blocked && r.Steps.Count==0 && r.Stops.TryDequeue(out var next))
            {
                r.Goal=next;
                r.Version=-1;
            }
            if (r.Disembark && !r.Blocked && r.Steps.Count==0 && Vector3.DistanceSquared(r.Local,ShipView.Gate)<=15*15)
                r.Crossing=-1;
            if (r.ManualWalk && !r.Disembark && r.Crossing==0 &&
                r.Errand==null && r.Steps.Count==0 && r.Version>=0 && (!r.Blocked || Cabins?.Busy!=true))
                r.ManualWalk=false;
            RecoverWork(w,r,c,before);
            var velocity=Vector3.Transform((r.Local-before)/dt,deck.Rotation);
            r.Place.Walk=velocity;
            hot.Position=deck.ToWorld(r.Local);
            hot.Velocity=velocity;
            hot.Yaw=velocity.LengthSquared()>0.01f ? MathF.Atan2(velocity.X,velocity.Z) : hot.Yaw+turn;
            // The host turns a manned gunner to the barrel. For a remote
            // station keep the operator facing the controls in ship space.
            if (c.Gunning is { } key && c.Operating &&
                w.Buildings.Find(key) is {Carried:{ } gun} site &&
                gun.Carrier==Deck.Id && BallTurret.IsGun(site.Record))
            {
                var look=Vector3.Transform(Vector3.UnitZ,deck.Rotation*gun.Turn);
                hot.Yaw=MathF.Atan2(look.X,look.Z);
                if (w.Tick%300==0)
                    log?.Invoke($"tick={w.Tick} gun lamp={key} crew={r.Id} switch={helm.Lights} power={town.GunPower(key):F2} sampled={c.Medical?.Light:F2}");
            }
            if (log!=null && w.Tick%150==0)
            {
                var sample=(r.Local,r.Work,c.Operating,c.OperateClip);
                if (r.LastSample!=sample || w.Tick%1500==0)
                {
                    r.LastSample=sample;
                    log($"tick={w.Tick} crew={r.Id} local={r.Local} work={r.Work} operating={c.Operating} clip={c.OperateClip} ship={deck.Position}");
                }
            }
        }
        long walkedAt=FlightTrace.Clock();
        foreach (var who in missing)
        {
            crew.Remove(who);
            log?.Invoke($"tick={w.Tick} ended carrier binding {who}");
        }
        if (missing.Count>0) Empty(w);
        Schedule(w);
        FlightTrace.Simulation(traceStart,moveStart,movedAt,crewStart,walkedAt);
    }
}
