// SPDX-License-Identifier: GPL-3.0-or-later
using System.Diagnostics;
using System.Numerics;
using Meitou.Content;
using Meitou.Data;
using Meitou.Data.World;
using Meitou.Simulation;
using Meitou.Simulation.Locks;
using Meitou.Simulation.Navigation;

namespace SkyFortressLab;

// A single private Meitou nav zone, in ship coordinates. The hull never
// moves in this space. Only a new layout needs another bake. No writes to
// the live terrain, ground navmesh, world level or the game's mesh cache.
internal sealed class CabinNavigation(GameInstall install,GameDatabase db,Action<string>? log)
{
    internal sealed record Site(string Id,string Record,Vector3 At,Quaternion Turn,bool House,string? Parent,int Floor,Vector2 Half=default)
    {
        public bool Structural=>House || Record==Deck.Stair;
        public bool Blocks(Vector3 a,Vector3 b)
        {
            // Clip each path segment, including long straight runs, to the
            // new fixture in its own frame. Never block the floor above it.
            var inv=Quaternion.Conjugate(Turn);
            var start=Vector3.Transform(a-At,inv);
            var delta=Vector3.Transform(b-a,inv);
            float low=0,high=1;
            bool Axis(float v,float d,float radius)
            {
                if (Math.Abs(d)<.0001f) return Math.Abs(v)<=radius;
                float u=(-radius-v)/d,w=(radius-v)/d;
                low=Math.Max(low,Math.Min(u,w));
                high=Math.Min(high,Math.Max(u,w));
                return low<=high;
            }
            return Axis(start.Y,delta.Y,12) && Axis(start.X,delta.X,Half.X+4) && Axis(start.Z,delta.Z,Half.Y+4);
        }
    }
    internal sealed record Room(string Id,InteriorVolume Volume,FloorSurfaces? Floors)
    {
        // Bounds are in the private navigation zone. Allow for roof
        // overhang; the actual triangle query decides whether a ray hits.
        internal readonly Vector2 BoundsMin=Volume.Footprint.Aggregate(
            new Vector2(float.PositiveInfinity),Vector2.Min)-new Vector2(50);
        internal readonly Vector2 BoundsMax=Volume.Footprint.Aggregate(
            new Vector2(float.NegativeInfinity),Vector2.Max)+new Vector2(50);
        // A landing can extend well past the room mask. Only admit an
        // exterior point if the building actually supports the feet there.
        public bool Supports(Vector3 p)=>Volume.Contains(p,12) ||
            Volume.SurfaceUnder(p+Vector3.UnitY*2) is { } surface && Math.Abs(surface.Item2-p.Y)<=2;
    }
    sealed record Result(NavmeshWalkability Walk,Room[] Rooms,Site[] Sites,int Polygons,int Terraces);
    internal static readonly Vector3 Offset=new(2000,5984,2000);
    static readonly ZoneCoordinate Zone=WorldLayout.ZoneOf(Offset.X,Offset.Z);
    Task<(Result Map,long Started,long Finished)>? building;
    Site[]? pending;
    Site[] layout=[];
    Result? map,previous;
    Site[]? baking;
    int bakingMask,quietPolls,waitingPolls;
    // An obsolete worker may still be finishing. A restored map is usable
    // immediately and must not suppress rescue or work recovery.
    bool AwaitingBake=>baking!=null && bakingMask==terraces &&
        ReferenceEquals(baking,layout);
    internal int ReuseCount {get;private set;}
    public Room[] Rooms=>map?.Rooms ?? [];
    internal bool Busy=>pending!=null || AwaitingBake;
    public bool Ready=>map!=null;
    float[] stairs=[];
    int terraces;
    Site[] barriers=[],houses=[];
    long queued;
    internal int BakeCount {get;private set;}
    static bool Same(Result? result,Site[] sites,int mask)=>
        result!=null && result.Terraces==mask && result.Sites.AsSpan().SequenceEqual(sites);

    void Use(Result ready)
    {
        EndRoutes();
        if (map!=null && !ReferenceEquals(map,ready)) previous=map;
        else if (ReferenceEquals(previous,ready)) previous=null;
        map=ready;
        houses=Array.FindAll(ready.Sites,s=>s.House);
        barriers=[];
        pending=null;
        waitingPolls=quietPolls=0;
    }

    public void Request(Site[] sites,int mask=0)
    {
        if (terraces==mask && layout.AsSpan().SequenceEqual(sites)) return;
        EndRoutes();
        terraces=mask;
        layout=sites;
        quietPolls=0;
        stairs=[..sites.Where(s=>s.Record==Deck.Stair).Select(s=>s.At.X)];
        // Only one previous layout, owned by this world. Local pose, floor,
        // parent, mesh ID, exact extents, order and terrace mask must match.
        var cached=Same(map,sites,mask) ? map : Same(previous,sites,mask) ? previous : null;
        if (cached!=null)
        {
            Use(cached);
            ReuseCount++;
            return;
        }
        if (map!=null && (map.Terraces!=mask ||
            !sites.Where(s=>s.House).SequenceEqual(houses) ||
            map.Sites.Any(s=>s.Record==Deck.Stair && !sites.Contains(s))))
        {
            previous=map;
            map=null;
            houses=[];
        }
        barriers=map==null ? [] : [..sites.Except(map.Sites).Where(s=>!s.Structural)];
        if (!sites.Any(s=>s.House))
        {
            pending=null;
            waitingPolls=0;
            return;
        }
        if (baking!=null && bakingMask==mask && baking.AsSpan().SequenceEqual(sites))
        {
            layout=baking;
            pending=null;
            waitingPolls=0;
            return;
        }
        pending=sites;
        // Start immediately when there is no usable floor. While furnishing
        // an existing floor the new barriers already protect every route.
        if (map==null) Start();
    }
    void Start()
    {
        if (building!=null || pending==null) return;
        var batch=pending;
        int mask=terraces;
        baking=batch;
        bakingMask=mask;
        waitingPolls=quietPolls=0;
        pending=null;
        BakeCount++;
        queued=Stopwatch.GetTimestamp();
        building=Task.Run(()=>
        {
            long started=Stopwatch.GetTimestamp();
            var result=Bake(batch,mask);
            return (result,started,Stopwatch.GetTimestamp());
        });
        log?.Invoke($"cabin navigation building batch={BakeCount} sites={batch.Length} retained={map!=null} newObstacles={barriers.Length}");
    }
    public bool Poll()
    {
        if (pending!=null)
        {
            quietPolls++;
            waitingPolls++;
        }
        bool failed=false;
        if (building is {IsCompleted:true} done)
        {
            bool wanted=AwaitingBake;
            building=null;
            baking=null;
            if (done.IsCompletedSuccessfully && wanted)
            {
                var (ready,start,end)=done.Result;
                long now=Stopwatch.GetTimestamp();
                Use(ready);
                static double Ms(long a,long b)=>Stopwatch.GetElapsedTime(a,b).TotalMilliseconds;
                log?.Invoke($"cabin navigation ready rooms={Rooms.Length} polygons={map!.Polygons} ms={Ms(queued,now):F0} queueMs={Ms(queued,start):F1} bakeMs={Ms(start,end):F1} pollWaitMs={Ms(end,now):F1}");
                return true;
            }
            if (done.Exception!=null)
            {
                log?.Invoke($"cabin navigation failed: {done.Exception.GetBaseException()}");
                failed=wanted;
            }
        }
        if (pending!=null && (map==null || quietPolls>=3 || waitingPolls>=9)) Start();
        return failed;
    }

    // Load only the suspect house's collision, without waiting for the
    // asynchronous navigation build. The worker owns a separate reader.
    InteriorCollisions? recoveryShapes,bakeShapes;
    internal InteriorVolume? RecoveryVolume(Site site)
    {
        if (db.Find(site.Record) is not { } record) return null;
        try
        {
            return InteriorVolume.For(db,record,site.Id,Offset+site.At,site.Turn,
                recoveryShapes??=new InteriorCollisions(install));
        }
        catch(Exception ex)
        {
            log?.Invoke($"passenger floor unavailable house={site.Id} error={ex.Message}");
            return null;
        }
    }

    Result Bake(Site[] sites,int mask)
    {
        // Only one worker at a time, never shared with simulation recovery.
        var collisions=bakeShapes??=new InteriorCollisions(install);
        var rooms=new List<Room>();
        using var nav=new NavSystem(install,db,new WorldLevelData(),(_,_)=>3500,
            new NavBuildSettings {Threads=2},new NavMeshCache(Path.Combine(Path.GetTempPath(),"SkyFortressLab","nav-v1")));
        // Upper deck, centre gangway and the four sloped gun approaches.
        List<NavBox> boxes=[];
        void Slab(float x,float y,float z,float width,float length,float angle=0)
        {
            var q=Quaternion.CreateFromAxisAngle(Vector3.UnitX,angle);
            boxes.Add(new(Offset+new Vector3(x,y,z)-Vector3.Transform(Vector3.UnitY*4,q),q,new(width/2,4,length/2),true));
        }
        foreach(var area in Deck.Main)
        {
            var c=(area.Min+area.Max)*.5f;
            var size=area.Max-area.Min;
            Slab(c.X,16,c.Y,size.X,size.Y);
        }
        Slab(0,16,638,36,84);
        Slab(0,-48,-774,820,72);
        foreach(var bay in Deck.SternBays(sites.Where(s=>s.Record==Deck.Stair).Select(s=>s.At.X)))
        {
            var c=(bay.Min+bay.Max)*.5f;
            var size=bay.Max-bay.Min;
            Slab(c.X,-48,c.Y,size.X,size.Y);
        }
        float slope=MathF.Atan2(64,90);
        foreach(int side in new[]{-1,1})
        {
            if ((mask&Deck.Side(side))!=0)
            {
                Slab(side*690,100,0,100,380);
                var q=Quaternion.CreateFromAxisAngle(Vector3.UnitZ,side*MathF.Atan2(84,110));
                boxes.Add(new(Offset+new Vector3(side*585,58,0)-Vector3.Transform(Vector3.UnitY*4,q),q,new(70,4,18),true));
            }
            Slab(side*81,16,615,38,46);
            var turn=Quaternion.CreateFromAxisAngle(Vector3.UnitZ,-side*MathF.Atan2(64,100));
            boxes.Add(new(Offset+new Vector3(side*150,-16,620)-Vector3.Transform(Vector3.UnitY*4,turn),turn,new(60,4,16),true));
            Slab(side*228,-48,620,56,32);
            Slab(side*230,-48,666,52,56);
            Slab(side*230,-48,-838,52,56);
        }
        foreach(var stair in sites.Where(s=>s.Record==Deck.Stair))
        {
            Slab(stair.At.X,16,-619,38,58);
            Slab(stair.At.X,-16,-693,38,111,-slope);
            // The lower apron touches the last few treads. The two
            // stringers stop the mesh joining the flat lane sideways.
            foreach(int sign in new[]{-1,1})
                boxes.Add(new(Offset+new Vector3(stair.At.X+sign*20,-10,-693),
                    Quaternion.Identity,new(1.5f,43,45),false));
        }
        nav.AddRuntimeShape(new("ship",Offset,boxes));
        foreach(var s in sites)
        {
            if (s.Record==Deck.Stair) continue;
            var at=Offset+s.At;
            if (db.Find(s.Record) is not { } record) continue;
            if (s.House && InteriorVolume.For(db,record,s.Id,at,s.Turn,collisions) is { } volume)
                rooms.Add(new(s.Id,volume,FloorSurfaces.For(db,record,s.Id,at,s.Turn,volume.Node,collisions)));
            nav.AddRuntimeBuilding(new(Zone,s.Id,s.Record,at,s.Turn,null,at.Y)
                {Key=s.Id,PlayerOwned=true,Contained=s.Parent!=null,ContainerId=s.Parent,OwnFloor=s.Parent!=null ? s.Floor : null});
        }
        var result=nav.LoadZone(Zone).GetAwaiter().GetResult();
        if (result.Polygons==0) throw new InvalidDataException("Empty cabin navigation mesh");
        return new(nav.Walkability,rooms.ToArray(),sites,result.Polygons,mask);
    }

    public static bool Pick(Room[] rooms,Deck deck,Vector3 origin,Vector3 ray,int floor,
        out Vector3 point,out float distance,IReadOnlyDictionary<string,int>? shown=null)
    {
        var p=deck.ToLocal(origin)+Offset;
        var d=Vector3.Transform(ray,Quaternion.Conjugate(deck.Rotation));
        distance=float.PositiveInfinity;
        point=default;
        foreach(var room in rooms)
        {
            int level=shown!=null && shown.TryGetValue(room.Id,out int visible) ? visible : floor;
            // InteriorVolume clips move hits at the room boundary. Use the
            // same collision floors before clipping, including the porch.
            var hit=room.Floors?.FloorMoveHit(p,d,level,distance) ?? room.Volume.FloorMoveHit(p,d,level,distance);
            if (hit is { } h && h.Item1<distance && room.Supports(h.Item2))
            {
                var at=h.Item2-Offset;
                if (at.Y>=Deck.Height(at.X,at.Z)-8) { distance=h.Item1; point=at; }
            }

            // Some steep outside steps are omitted from FloorMoveHit.
            // A raw face hit alone could be a wall or the foundation.
            if (room.Floors?.FirstHit(p,d,level,distance) is not { } t || t>=distance) continue;
            var face=p+d*t;
            var step=face-Offset;
            if (!Deck.Inside(step.X,step.Z) || step.Y<Deck.Height(step.X,step.Z) ||
                room.Volume.HighestFloorUpTo(face.X,face.Z,level,true) is not { } y ||
                Math.Abs(face.Y-y)>.5f || !room.Supports(face)) continue;
            point=step;
            distance=t;
        }
        return float.IsFinite(distance);
    }

    static bool Locked(Fixture door)=>!door.DoorBroken && (door.WantsLock || door.Lock?.EffectivelyLocked==true);
    public bool SyncLocks(World world)
    {
        if (map==null) return false;
        var doors=map.Walk.Doors;
        int old=doors.Version;
        foreach(var room in map.Rooms)
            doors.Set(room.Id,world.Fixtures.OfBuilding(room.Id).Any(f=>f.Kind==FixtureKind.Door && Locked(f)));
        if (old==doors.Version) return false;
        EndRoutes();
        return true;
    }

    public bool Supported(Vector3 local)
    {
        var point=local+Offset;
        foreach(var room in Rooms) if (room.Supports(point)) return true;
        return false;
    }

    // Keep a group on the same floor. Follow the slope under each offset
    // and regroup at the clicked point if an offset runs off the landing.
    public static Vector3 Formation(Room[] rooms,Vector3 centre,Vector2 goal)
    {
        var p=Offset+new Vector3(goal.X,centre.Y,goal.Y);
        foreach(var room in rooms)
        {
            if (!room.Supports(centre+Offset)) continue;
            if (room.Volume.SurfaceUnder(p+Vector3.UnitY*16) is { } surface &&
                Math.Abs(surface.Item2-p.Y)<=16 && surface.Item2-Offset.Y>=Deck.Height(goal.X,goal.Y)-1)
                return new(goal.X,surface.Item2-Offset.Y,goal.Y);
        }
        return centre;
    }

    public bool UsesMesh(Vector3 local)=>!Hold.Below(local) && (!Deck.Inside(local.X,local.Z,stairs,terraces) || Math.Abs(local.Y-Deck.Height(local.X,local.Z,stairs))>3 ||
        Supported(local) || map?.Walk.InteriorNear(local+Offset,10)!=null);

    // A solid machine centre may be off the mesh. Only accept an alternate
    // endpoint on its own floor, with the native interaction test satisfied.
    internal bool Approach(Vector3 from,Vector3 to,Queue<Vector3> steps,string parent,int floor,
        float reach,Func<Vector3,bool> accepts)
    {
        steps.Clear();
        var room=Rooms.FirstOrDefault(r=>r.Id==parent);
        if (room==null || reach<=0) return false;
        bool Valid(Vector3 p)=>Math.Abs(p.Y-to.Y)<2 && Vector3.DistanceSquared(p,to)<=reach*reach &&
            room.Volume.SurfaceUnder(Offset+p+Vector3.UnitY*4) is { } surface &&
            surface.Item1==floor && Math.Abs(surface.Item2-Offset.Y-to.Y)<2 && Math.Abs(surface.Item2-Offset.Y-p.Y)<2 && accepts(p);
        if (Valid(from)) return true;
        float angle=MathF.Atan2(from.Z-to.Z,from.X-to.X);
        ReadOnlySpan<float> fractions=[.75f,.45f,.96f];
        foreach(float fraction in fractions)
        for(int i=0;i<8;i++)
        {
            float a=angle+(i%2==0 ? i/2 : -(i+1)/2)*MathF.PI/4;
            var p=to+new Vector3(MathF.Cos(a),0,MathF.Sin(a))*(reach*fraction);
            if (Valid(p) && Route(from,p,steps) && steps.Count>0 && Valid(Endpoint(steps,from))) return true;
        }
        steps.Clear();
        return false;
    }

    internal static Vector3 Endpoint(Queue<Vector3> steps,Vector3 fallback)
    {
        foreach(var p in steps) fallback=p;
        return fallback;
    }

    // Exact local endpoints only, for one crew pass. Share the geometry,
    // never the consumable queues, working ranges or interactions.
    readonly Dictionary<(Vector3,Vector3),int> routes=new();
    readonly Vector3[]?[] buffers=new Vector3[64][];
    readonly int[] lengths=new int[64];
    bool batching;
    int lockVersion;
    internal void BeginRoutes()
    {
        routes.Clear();
        batching=map!=null;
        lockVersion=map?.Walk.Doors.Version ?? 0;
    }
    internal void EndRoutes()
    {
        batching=false;
        routes.Clear();
    }
    public bool Route(Vector3 from,Vector3 to,Queue<Vector3> steps)
    {
        if (!batching || from==to || map==null || map.Walk.Doors.Version!=lockVersion)
            return ComputeRoute(from,to,steps);
        var key=(from,to);
        if (routes.TryGetValue(key,out int i))
        {
            steps.Clear();
            for(int n=0;n<lengths[i];n++) steps.Enqueue(buffers[i]![n]);
            return lengths[i]>=0;
        }
        bool found=ComputeRoute(from,to,steps);
        i=routes.Count;
        if (i<buffers.Length && steps.Count<=256)
        {
            if (steps.Count>0)
            {
                if (buffers[i]==null || buffers[i]!.Length<steps.Count)
                    buffers[i]=new Vector3[Math.Max(16,steps.Count)];
                steps.CopyTo(buffers[i]!,0);
            }
            lengths[i]=found ? steps.Count : -1;
            routes.Add(key,i);
        }
        return found;
    }

    bool ComputeRoute(Vector3 from,Vector3 to,Queue<Vector3> steps)
    {
        steps.Clear();
        if (from==to) return true;
        if (map==null) return false;
        var path=map.Walk.FindPath(Offset+from,Offset+to);
        if (!path.Found || path.Unreachable || path.Points.Count==0 ||
            Vector3.DistanceSquared(path.Points[^1],Offset+to)>25*25) return false;
        foreach(var point in path.Points)
        {
            var local=point-Offset;
            // The funnel simplifies in XZ. A straight run from the room
            // approach to the stern can omit the entire flat landing.
            bool down=from.Z>local.Z;
            if (!Cross(down ? Deck.SternTop : Deck.SternFoot,local) ||
                !Cross(down ? Deck.SternFoot : Deck.SternTop,local) ||
                !Append(local))
            {
                steps.Clear();
                return false;
            }
        }
        return true;

        bool OnStair(Vector3 p)
        {
            foreach(float x in stairs) if (Deck.OnSternStair(p,x)) return true;
            return false;
        }
        bool Cross(float z,Vector3 end)
        {
            if (z<=Math.Min(from.Z,end.Z) || z>=Math.Max(from.Z,end.Z)) return true;
            var joint=Vector3.Lerp(from,end,(z-from.Z)/(end.Z-from.Z)) with {Z=z,Y=Deck.Height(z)};
            if (OnStair(joint)) return Append(joint);
            if (z==Deck.SternFoot && Deck.FitStairFoot(ref joint,
                from.Z<z ? from : end,from.Z<z ? end : from,stairs)) return Append(joint);
            // The whole flat apron also crosses the foot line. Only
            // changes of level have to pass through a stair lane.
            return Math.Abs(from.Y+48)<2 && Math.Abs(end.Y+48)<2;
        }
        bool Append(Vector3 local)
        {
            if (local.Z is >=Deck.SternFoot and <=Deck.SternTop && OnStair(local))
                local.Y=Deck.Height(local.Z);
            if ((!Deck.Inside(local.X,local.Z,stairs,terraces) && !Supported(local)) || local.Y<Deck.Height(local.X,local.Z,stairs)-10)
                return false;
            foreach(var site in barriers)
                if (site.Blocks(from,local)) return false;
            if (Vector3.DistanceSquared(local,from)>.01f) steps.Enqueue(local);
            from=local;
            return true;
        }
    }

    // Meitou uses the closed leaf's spot, in the building's own coordinates.
    // Approach an unlocked door, start its native animation and wait for it.
    public bool WaitAtDoor(World w,Vector3 at,Vector3 next)
    {
        if (map==null) return false;
        foreach(var s in houses)
        {
            foreach(var f in w.Fixtures.OfBuilding(s.Id))
            {
                if (f.Kind!=FixtureKind.Door || f.DoorBroken || f.OpenAmount>=.9f ||
                    map.Walk.DoorGeometry?.Spot(s.Record,f.DoorIndex) is not { } spot) continue;
                var inv=Quaternion.Conjugate(s.Turn);
                var p=Vector3.Transform(at-s.At,inv)-spot.Centre;
                var q=Vector3.Transform(next-s.At,inv)-spot.Centre;
                var a=Vector3.Dot(p,spot.Normal);
                var b=Vector3.Dot(q,spot.Normal);
                if (Math.Abs(a)>32 || a*b>0 && Math.Abs(b)>=Math.Abs(a) ||
                    Math.Abs(p.Y+spot.HalfHeight)>22 ||
                    Math.Abs(p.X*spot.Normal.Z-p.Z*spot.Normal.X)>spot.HalfWidth+8) continue;
                if (Locked(f)) return true;
                FixtureRegistry.OpenDoor(f);
                if (Math.Abs(a)<12) return true;
            }
        }
        return false;
    }
}
