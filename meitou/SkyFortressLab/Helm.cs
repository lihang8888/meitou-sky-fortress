// SPDX-License-Identifier: GPL-3.0-or-later
using System.Numerics;
using Meitou.Simulation;

namespace SkyFortressLab;

// Distances and speeds are simulation units. AGL is measured at the hull origin.
internal sealed partial class Helm
{
    const float Edge = Meitou.Data.World.WorldLayout.HalfWorldSize-1000;
    internal const float Dock = 155;
    internal const float DefaultFlight=1200;
    internal float BerthHeight=Dock, FlightHeight=DefaultFlight;
    internal const float MaxBerth=600;
    public bool Trimming=>Landed && Math.Abs(Position.Y-GroundLevel-Altitude)>.05f;
    internal const float MaxAltitude=9990, MaxCruise=150, MaxThrottle=180;
    public Vector3 Position;
    public float Yaw, Altitude = DefaultFlight;
    float heading, throttle, speed;
    Vector2? target;
    public bool Building, Landed, Editing, Manual;
    internal float TurnDemand=>Math.Clamp(yawRate/TurnLimit(speed),-1,1);
    bool descending;
    public bool Station, Ramp, Lights=true, Follow=true;
    public float Cruise=40, Extension, Moor, Fold, Vertical, FixedY;
    public float Speed => speed;
    public float Throttle => throttle;
    public Vector2? Target => target;
    public bool Landing => descending;
    public bool Reverse => speed<0;
    public float GroundLevel {get; private set;}
    public Deck Pose => new(Position,Quaternion.CreateFromAxisAngle(Vector3.UnitY,Yaw));
    public bool Moving => !Building && (speed != 0 || throttle != 0 || target != null || Yaw != heading || descending);
    public string Status => $"heading={Yaw*180/MathF.PI:F0} speed={speed:F0}/{throttle:F0} alt={Altitude:F0} flight={FlightHeight:F0} berth={BerthHeight:F0} follow={Follow} " +
        (Building ? "BUILD" : Landed ? "PARKED" : descending ? "LANDING" : target != null ? "NAV" : "FLIGHT");

    public void Hash(ref StateHasher h)
    {
        h.Add(Station); h.Add(Ramp); h.Add(Lights); h.Add(Follow); h.Add(FixedY);
        h.Add(Cruise); h.Add(Extension); h.Add(Fold);
        h.Add(velocity.X); h.Add(velocity.Y); h.Add(backing); h.Add(yawRate); h.Add(liftRate); h.Add(Moor);
        h.Add(Position); h.Add(Yaw); h.Add(Altitude); h.Add(BerthHeight); h.Add(FlightHeight); h.Add(heading); h.Add(speed); h.Add(throttle);
        h.Add(filteredGround); h.Add(previewTime); h.Add(leadFloor); h.Add(retainedFloor); h.Add(leadGround); h.Add(terrainSpeed);
        h.Add(Manual); h.Add(Editing); h.Add(Building); h.Add(Landed); h.Add(descending); h.Add(target.HasValue);
        if (target is { } p) { h.Add(p.X); h.Add(p.Y); }
    }

    public void Reset(Vector3 at,float turn,float height,bool landed = false)
    {
        Halt();
        FixedY = at.Y;
        Position = at;
        heading = Yaw = turn;
        Altitude = height;
        FlightHeight=landed ? DefaultFlight : Math.Clamp(height,Dock,MaxAltitude);
        GroundLevel=at.Y-height;
        ResetTerrain(GroundLevel);
        BerthHeight=landed ? Math.Clamp(height,Dock,MaxBerth) : Dock;
        Landed = landed;
        Moor=Fold=0;
        Station=false;
        Manual = Editing = Building = descending = false;
        throttle = speed = 0;
        target = null;
    }

    public bool Mount(World w,Vector3 site,float yaw)
    {
        var ground=Ground(w,site);
        float y=Highest(w,site,yaw)+Dock;
        if (!float.IsFinite(y+ground) || y-ground>900) return false;
        Reset(site with {Y=y},yaw,y-ground,true);
        BerthHeight=Dock;
        GroundLevel=ground;
        return true;
    }

    void Depart(World w)
    {
        float ground=Ground(w,Position);
        if (Landed || descending)
        {
            Altitude=FlightHeight;
            FixedY=ground+Altitude;
            ResetTerrain(ground);
        }
        Station=Building=descending=Landed=false;
    }

    internal const string LaunchFirst="飞艇正在系泊，请先点击「升空」，再指定航点。";

    public void Order(World w,ActionKind action,Vector2 arg)
    {
        if (!float.IsFinite(arg.LengthSquared())) return;
        switch (action)
        {
            case ActionKind.Lights: Lights=!Lights; return;
            case ActionKind.Follow:
                FixedY=Position.Y;
                if (!Landed) Altitude=Math.Clamp(Position.Y-Ground(w,Position),Dock,MaxAltitude);
                Follow=!Follow;
                ResetTerrain(Ground(w,Position));
                return;
            case ActionKind.Station:
                if (Landed && Moor>=1) Station=!Station; else w.Post("系泊完成后会自动开启风力发电。");
                return;
            case ActionKind.Ramp:
                if (Trimming && !Ramp) { w.Post("待系泊高度稳定后再放梯。"); return; }
                if (Landed) Ramp=!Ramp; else w.Post("请停泊后再放下舷梯。");
                return;
            case ActionKind.Cruise:
                Cruise=Math.Clamp(arg.X,10,MaxCruise);
                if (target!=null || throttle>0) throttle=Cruise;
                return;
            case ActionKind.Alt or ActionKind.Rise when Landed:
                if (Ramp || Extension>0) { w.Post("请先收妥舷梯，再调整系泊高度。"); return; }
                if (Editing || Building) { w.Post("请先退出建造并解除锁船。"); return; }
                float floor=Highest(w,Position,Yaw)+Dock-Ground(w,Position);
                if (!float.IsFinite(floor) || floor>MaxBerth) { w.Post("地势起伏过大，请换个系泊点。"); return; }
                BerthHeight=Math.Clamp((action==ActionKind.Rise ? Altitude : 0)+arg.X,Dock,MaxBerth);
                Altitude=Math.Max(floor,BerthHeight);
                FixedY=Ground(w,Position)+Altitude;
                return;
            case ActionKind.Go when Landed: w.Post(LaunchFirst); return;
            case ActionKind.Go: break;
            case ActionKind.Takeoff: Station=Ramp=false; break;
            case ActionKind.Stop: case ActionKind.Build: case ActionKind.Land: break;
            default:
                if (Ramp) { w.Post("先点「升空」收回舷梯。"); return; }
                break;
        }
        switch (action)
        {
            case ActionKind.Build:
                Halt();
                throttle = 0;
                heading = Yaw;
                target = null;
                descending = false;
                Building = !Building;
                return;
            case ActionKind.Stop:
                target=null;
                heading=Yaw;
                descending=false;
                throttle=yawRate=liftRate=0;
                FixedY=Position.Y;
                if (!Landed) Altitude=Math.Clamp(Position.Y-Ground(w,Position),Dock,MaxAltitude);
                return;
            case ActionKind.Land:
                if (Landed) return;
                Building = false;
                target = null;
                heading = Yaw;
                throttle = 0;
                descending = true;
                ResetTerrain(Ground(w,Position));
                return;
            case ActionKind.Takeoff:
                Depart(w);
                return;
            case ActionKind.Alt:
            case ActionKind.Rise:
                float terrain=Ground(w,Position);
                // In fixed-altitude mode trim the actual reference, not a
                // stale clearance recorded over different terrain.
                float reference=Follow || Landed || descending ? Altitude : FixedY-terrain;
                Altitude=Math.Clamp((action==ActionKind.Rise ? reference : 0)+arg.X,Dock,MaxAltitude);
                FlightHeight=Altitude;
                FixedY=terrain+Altitude;
                Station = Building = descending = Landed = false;
                return;
            case ActionKind.Go:
                if (MathF.Max(MathF.Abs(arg.X),MathF.Abs(arg.Y))>Edge) { w.Post("航点超出地图范围。"); return; }
                Station=Ramp=false;
                Navigate(arg);
                break;
            case ActionKind.Turn:
            case ActionKind.Heading:
                target = null;
                heading = Wrap((action==ActionKind.Turn ? heading : 0) + arg.X * (MathF.PI/180));
                break;
            case ActionKind.Fly:
            case ActionKind.Speed:
            case ActionKind.Throttle:
                target = null;
                throttle = action==ActionKind.Fly ? 35 : Math.Clamp((action==ActionKind.Throttle ? throttle : 0)+arg.X,-30,MaxThrottle);
                break;
            default: return;
        }
        if (Landed || descending) Depart(w);
        Building=false;
    }

    static float Wrap(float a) => MathF.IEEERemainder(a,MathF.Tau);
    static float Approach(float value,float goal,float amount) =>
        MathF.Abs(goal-value)<=amount ? goal : value+MathF.CopySign(amount,goal-value);
    static float Ground(World w, Vector3 p) => w.Walkability.TerrainHeight(p.X,p.Z);

    // Keep the craft level. Check the footprint as well as the forward path;
    // a ridge pauses horizontal travel while the ship is still climbing.
    float Highest(World w, Vector3 origin,float yaw)
    {
        var rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY,yaw);
        float top = float.NegativeInfinity;
        void Sample(float x,float z,float relief=0)
        {
            float h=Ground(w,origin+Vector3.Transform(new Vector3(x,0,z),rotation));
            top=MathF.Max(top,h-relief);
        }
        // Main hull, lowered stern and bow, then the high motor arms. Don't
        // project the keel depth onto the empty corners outside the hull.
        for(int x=-3;x<=3;x++)
        {
            for(int z=-4;z<=4;z++) Sample(x*181,z*161);
            Sample(x*137,-808);
        }
        for(int side=-1;side<=1;side+=2)
        {
            Sample(side*266,701);
            Sample(side*266,-867);
            for(int i=0;i<3;i++)
                for(int j=-1;j<=1;j+=2) Sample(side*(700+i*190),297*j,135);
        }
        return top;
    }

    public float Advance(World w)
    {
        TerrainHold=false;
        Vertical=0;
        GroundLevel=Ground(w,Position);
        float dt=w.TickSeconds;
        Extension=Approach(Extension,Ramp ? 1 : 0,dt/3.2f);
        // Start wind power once per berth. A manual shutdown stays off
        // until the next mooring, even if the crew cycles the gangway.
        bool secured=Moor>=1;
        Moor=Approach(Moor,Landed ? 1 : 0,dt*(Landed ? .5f : .85f));
        if (!Landed) Station=false;
        else if (!secured && Moor>=1) Station=true;
        Fold=Approach(Fold,Station && Moor>=1 ? 1 : 0,dt*.4f);
        if (Landed && !Editing && !Building && !Ramp && Extension<=0 && float.IsFinite(GroundLevel))
        {
            // Only the winches move. Keep the wind station, yaw and ground
            // anchors fixed, and respect the terrain under the whole hull.
            float berth=GroundLevel+Altitude;
            if (Math.Abs(Position.Y-berth)>.001f)
            {
                berth=Math.Max(berth,Highest(w,Position,Yaw)+Dock);
                if (float.IsFinite(berth))
                {
                    Altitude=berth-GroundLevel;
                    float height=Lift(berth,dt);
                    Vertical=height-Position.Y;
                    Position=Position with {Y=height};
                }
            }
        }
        if (Editing || Building || Landed || Extension>0 || Fold>0 || Moor>0) return 0;
        var prior=velocity;
        float turn=Steer(dt);
        float yaw=turn==Wrap(heading-Yaw) ? heading : Wrap(Yaw+turn);
        var drift=new Vector3(velocity.X,0,velocity.Y);
        var next=Position+(drift+new Vector3(prior.X,0,prior.Y))*(.5f*dt);
        if (MathF.Max(MathF.Abs(next.X),MathF.Abs(next.Z))>Edge)
        {
            target = null;
            Halt(); throttle=0;
            next = Position;
        }
        float ground = Ground(w,next);
        float top = Highest(w,next,yaw);
        // The keel extends 132.3 dm below the origin. In direct drive
        // skip the lead probe and allow retreat out of an existing overlap.
        bool direct=Manual && target==null && !descending;
        float clearance=direct ? 136 : Dock;
        if (!float.IsFinite(ground+top)) { Halt(); return 0; }
        if (descending && speed == 0)
        {
            if (top+Dock-ground>900)
            {
                descending = false;
                Altitude = Math.Clamp(Position.Y-ground,Dock,MaxAltitude);
                w.Post("地势起伏过大，已取消降落。");
            }
            else Altitude = Math.Max(top+Dock-ground,BerthHeight);
        }
        if (direct) ResetTerrain(ground);
        float desired=direct || descending ? (Follow || descending ? ground+Altitude : FixedY)
            : FlightLevel(w,next,yaw,ground,top,dt);
        desired=Math.Max(desired,top+clearance);
        float y = Lift(desired,dt);
        if (y < top+clearance-0.01f && (next!=Position || yaw!=Yaw) &&
            !(direct && top<=Highest(w,Position,Yaw) && y>=Position.Y))
        { TerrainHold=true; speed=0; velocity=Vector2.Zero; next=Position; yaw=Yaw; turn=0; }
        if (next!=Position) GroundLevel=ground;
        Vertical=y-Position.Y;
        Position = next with { Y=y };
        Yaw = yaw;
        if (descending && speed==0 && Math.Abs(y-(ground+Altitude))<.01f)
        {
            Landed=true;
            descending=false;
            w.Post("飞艇已停泊，可以放下舷梯。");
        }
        return turn;
    }
}
