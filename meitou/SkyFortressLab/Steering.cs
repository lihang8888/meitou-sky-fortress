// SPDX-License-Identifier: GPL-3.0-or-later
using System.Numerics;

namespace SkyFortressLab;

internal sealed partial class Helm
{
    // Same control law as DeckCruise / DeckYaw, without the legacy native
    // collision transaction's per-step travel limit. Velocity stays in world
    // space through a turn. Gear is selected once for each new waypoint.
    // VehicleDeckTerrain::beginSky radius, DeckYaw::EffectiveAccel / MaxRate.
    static readonly float Radius=MathF.Sqrt(538*538+638*638);
    static readonly float YawAccel=Math.Max(.045f,.80f*MathF.Pow(120/Radius,1.6f));
    static readonly float HoverRate=Math.Max(.12f,.45f*MathF.Pow(120/Radius,.65f));
    const float Accel=10, Brake=5.5f, ReverseLimit=30;
    Vector2 velocity;
    float yawRate,liftRate;
    bool backing;
    static Vector2 Axis(float yaw)=>new(MathF.Sin(yaw),MathF.Cos(yaw));
    static float TurnLimit(float v)=>HoverRate/(1+MathF.Abs(v)/24);

    void Navigate(Vector2 goal)
    {
        var delta=goal-new Vector2(Position.X,Position.Z);
        float angle=MathF.Abs(Wrap(MathF.Atan2(delta.X,delta.Y)-Yaw));
        float length=delta.Length();
        float saved=(2*angle-MathF.PI)/TurnLimit(Vector2.Dot(velocity,Axis(Yaw)));
        float cost=length*(1/Math.Min(Cruise,ReverseLimit)-1/Cruise)+Vector2.Dot(velocity,Axis(Yaw))/Brake;
        backing=angle>MathF.PI/2+.04f && (length<=100 || angle>=2.18f && length<=450 || saved>cost);
        target=goal;
        throttle=Cruise;
    }

    Vector2 Course(Vector2 goal)
    {
        var delta=goal-new Vector2(Position.X,Position.Z);
        float distance=delta.Length();
        if (distance<=.15f && velocity.LengthSquared()<=.25f)
        {
            target=null;
            throttle=yawRate=0;
            heading=Yaw;
            velocity=Vector2.Zero;
            return Vector2.Zero;
        }
        var direct=distance>.0001f ? delta/distance : Vector2.Zero;
        float limit=backing ? Math.Min(ReverseLimit,throttle) : throttle;
        float wanted=Math.Min(limit,Math.Min(distance*1.8f,MathF.Sqrt(1.4f*Brake*distance)));
        if (distance<4) { heading=Yaw; yawRate=0; return direct*wanted; }
        heading=Wrap(MathF.Atan2(delta.X,delta.Y)+(backing ? MathF.PI : 0));
        float angle=MathF.Abs(Wrap(heading-Yaw));
        if (angle<=.20f) return direct*wanted;
        float sine=angle>=MathF.PI/2 ? 1 : Math.Max(.20f,MathF.Sin(angle));
        float curve=distance*TurnLimit(speed)/(2.1f*sine);
        float factor=.45f+.55f*Math.Max(0,MathF.Cos(angle));
        if (angle>2.6f && distance<100) factor=.12f;
        float dock=Math.Clamp((140-distance)/40,0,1);
        float assist=dock*.72f+(1-dock)*(backing ? .45f : 0);
        var along=Axis(Yaw)*(backing ? -1 : 1);
        return Vector2.Lerp(along,direct,assist)*Math.Min(wanted*factor,curve);
    }

    float Steer(float dt)
    {
        Vector2 desired=target is { } g ? Course(g) : Axis(Yaw)*throttle;
        if (!descending && !(Manual && target==null) && desired.LengthSquared()>terrainSpeed*terrainSpeed)
            desired=Vector2.Normalize(desired)*terrainSpeed;
        float error=Wrap(heading-Yaw),size=Math.Abs(error);
        float rate=Math.Min(TurnLimit(speed),Math.Min(size*2.2f,MathF.Sqrt(1.6f*YawAccel*size)));
        yawRate=Approach(yawRate,MathF.CopySign(rate,error),YawAccel*dt);
        float turn=yawRate*dt;
        if (Math.Abs(turn)>=size && turn*error>=0 || size<.0001f) { turn=error; yawRate=0; }
        var change=desired-velocity;
        bool slowing=Vector2.Dot(desired,velocity)<0 || desired.LengthSquared()<velocity.LengthSquared();
        float amount=dt*(slowing ? Math.Clamp(velocity.Length()*.24f,Brake,24) : Accel);
        velocity=change.LengthSquared()<=amount*amount ? desired : velocity+Vector2.Normalize(change)*amount;
        speed=MathF.CopySign(velocity.Length(),Vector2.Dot(velocity,Axis(Yaw)));
        return turn;
    }

    void Halt()
    {
        velocity=Vector2.Zero;
        speed=yawRate=liftRate=0;
        backing=false;
    }

    float Lift(float desired,float dt)
    {
        float gap=desired-Position.Y;
        float limit=descending ? 50 : 48;
        float wanted=Math.Min(limit,MathF.Sqrt(100*Math.Abs(gap)));
        liftRate=Approach(liftRate,MathF.CopySign(wanted,gap),60*dt);
        if (Math.Abs(gap)<=.002f || liftRate*gap>=0 && Math.Abs(liftRate*dt)>=Math.Abs(gap))
        { liftRate=0; return desired; }
        return Position.Y+liftRate*dt;
    }
}
