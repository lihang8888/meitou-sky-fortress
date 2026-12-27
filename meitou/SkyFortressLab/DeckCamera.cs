// SPDX-License-Identifier: GPL-3.0-or-later
using System.Numerics;
using Meitou.Game.Rendering.Frame;
using Meitou.Game.Host.Cameras;
using HarmonyLib;
using Meitou.Modding;

namespace SkyFortressLab;

// The host also moves the ground pivot to enforce its leash and bounds.
// Only displacements made inside StrategyCamera.Pan are inspection input.
internal sealed class DeckCamera
{
    internal enum Lens { Free, Follow, Tail }
    internal Lens Mode { get; private set; }
    internal Vector2 Offset { get; private set; }
    internal float Level { get; private set; }=16;
    internal string Label=>Mode switch {Lens.Follow=>"跟随", Lens.Tail=>"尾随", _=>"自由"};
    internal string Layer=>Level switch {16=>"主甲板",-48=>"炮台层",100=>"上方",_=>"队员高度"};
    internal bool HoldHeight {get;private set;}=true;
    internal bool Automatic {get;private set;}=true;
    bool chosenFree;
    double still;
    Vector2? freePivot;
    Deck deck;
    bool moving,initialized,recenter,resetTail,attached,returning;
    float zoom,rawZoom,rawYaw,tailDelta,delay;
    int settle;
    float? freeHeight;
    Vector3 Anchor=>deck.ToWorld(new(Offset.X,Level,Offset.Y));
    static Vector2 Xz(Vector3 p)=>new(p.X,p.Z);
    static float Wrap(float a)=>MathF.IEEERemainder(a,MathF.Tau);

    // Switch once per flight, not once per command. A brief zero-speed
    // interval at a waypoint or a reversal must not release the camera.
    public void Track(Deck pose,bool underway,bool drive,double dt=1.0/60,bool parked=false)
    {
        deck=pose;
        if (underway)
        {
            still=0;
            if (moving) return;
            moving=true;
            if (drive) Enter();
            return;
        }
        if (!moving) return;
        still+=Math.Clamp(dt,0,.1);
        if (!parked && still<.6) return;
        moving=chosenFree=false;
        if (Automatic && attached) Free();
    }

    // Draw-only refresh. The later frame callback owns mode changes.
    public void DrawAt(Deck pose)=>deck=pose;

    public void Enter()
    {
        if (Automatic && moving && !chosenFree && Mode==Lens.Free) Follow();
    }

    public void ToggleAuto(bool drive)
    {
        Automatic=!Automatic;
        chosenFree=false;
        if (drive) Enter();
    }

    void Follow()
    {
        Mode=Lens.Follow;
        attached=true;
        // Preserve the workstation the player was inspecting. If they
        // were looking far away, bring the ship back into view instead.
        if (freePivot is { } pivot)
        {
            var p=Xz(deck.ToLocal(new(pivot.X,deck.Position.Y,pivot.Y)));
            if (Math.Abs(p.X)<=1080 && Math.Abs(p.Y)<=1000) { Offset=p; initialized=true; }
            else Centre();
        }
        if (!initialized) Centre();
        freePivot=null;
    }

    public void Centre()
    {
        Offset=Vector2.Zero;
        freePivot=null;
        Level=16;
        recenter=resetTail=true;
        settle=3;
        returning=initialized=true;
    }

    public void Inspect(Vector3 local)
    {
        chosenFree=false;
        if (Mode==Lens.Free) Follow();
        Offset=Xz(local);
        Level=local.Y;
        resetTail=true;
        recenter=false;
        settle=3;
        zoom=420;
        rawZoom=0;
    }

    public void Select(Lens mode)
    {
        chosenFree=mode==Lens.Free && moving;
        if (mode==Mode) return;
        if (mode==Lens.Free) { Free(); return; }
        Follow();
        Mode=mode;
        resetTail=true;
    }

    public void Cycle()
    {
        Select(Mode switch {Lens.Free=>Lens.Follow,Lens.Follow=>Lens.Tail,_=>Lens.Free});
    }

    void Free()
    {
        Mode=Lens.Free;
        attached=false;
        returning=true;
        settle=3;
    }

    public void Section(bool lower)
    {
        Level=lower ? -48 : 16;
        if (Mode==Lens.Free)
        {
            initialized=true;
            freeHeight=null;
        }
    }

    public void NextLayer()
    {
        if (Mode==Lens.Free) Select(Lens.Follow);
        Level=Level switch {16=>-48,-48=>100,_=>16};
    }
    public void ToggleHeight()
    {
        HoldHeight=!HoldHeight;
        freeHeight=null;
    }

    // VehicleFreeCamera::MakeShipFootprint / Step. The transition follows
    // the rotated ship, including its corners. Never lower the native pivot.
    void EaseToGround(WorldCamera view,double seconds)
    {
        const float half=960, width=460;
        var local=deck.ToLocal(view.Target);
        float beyond=Vector2.Max(Vector2.Abs(Xz(local))-new Vector2(half),Vector2.Zero).Length();
        if (beyond>=width) returning=false;
        if (!HoldHeight || !initialized || beyond>=width*2)
        {
            freeHeight=null;
            return;
        }
        float ground=view.Target.Y;
        float u=Math.Clamp(beyond/width,0,1);
        float weight=1-u*u*(3-2*u);
        float goal=ground+weight*Math.Max(0,deck.Position.Y+Level-ground);
        float alpha=1-MathF.Exp(-12*(float)Math.Clamp(seconds,.001,.25));
        float y=freeHeight is { } previous ? previous+(goal-previous)*alpha : goal;
        if (Math.Abs(y-goal)<.01f) y=goal;
        freeHeight=Math.Max(ground,y);
        view.Target=view.Target with {Y=freeHeight.Value};
    }

    // Rebase only when entering, handing the view back, or after long travel.
    // A tiny permanent leash would erase the player's keyboard and edge pan.
    public ModCameraBounds? Bounds(Vector3 pivot)
    {
        if (Mode==Lens.Free && settle<=0) return null;
        if (settle>0 || Vector2.DistanceSquared(Xz(pivot),Xz(deck.Position))>1600*1600)
        {
            if (settle>0) settle--;
            return new(Xz(Anchor),0,8,6000);
        }
        return new(Xz(deck.Position),2400,8,6000);
    }

    // Meitou 0.51 PanSpeed is proportional to the strategy boom. Our
    // rendered distance can differ after Centre/Inspect. Correct just the
    // keyboard/edge pan step, never place the camera or clamp its zoom.
    static WeakReference<StrategyCamera>? strategy;
    static float panScale=1;
    static Vector2 accumulatedPan;
    internal static void InstallPan(Harmony harmony)=>
        harmony.Patch(AccessTools.Method(typeof(StrategyCamera),"Pan",[typeof(float),typeof(float),typeof(float)]),
            prefix:new HarmonyMethod(typeof(DeckCamera),nameof(ScalePan)),
            postfix:new HarmonyMethod(typeof(DeckCamera),nameof(RecordPan)));

    static void ScalePan(StrategyCamera __instance,ref float __2,out Vector2? __state)
    {
        __state=null;
        if (strategy==null || !strategy.TryGetTarget(out var active) || active!=__instance) return;
        __state=__instance.PivotXz;
        __2*=panScale;
    }

    static void RecordPan(StrategyCamera __instance,Vector2? __state)
    {
        if (__state is { } start) accumulatedPan+=__instance.PivotXz-start;
    }

    internal static Vector2 ReleasePan()
    {
        var input=accumulatedPan;
        accumulatedPan=default;
        panScale=1;
        return input;
    }

    bool nearHull;
    internal string Diagnostics=>$"near={nearHull} zoom={rawZoom:F0}/{zoom:F0} pan={panScale:F2} offset={Offset}";
    internal void MatchPan(StrategyCamera native)
    {
        if (strategy==null || !strategy.TryGetTarget(out var last) || last!=native)
            strategy=new(native);
        // Near the deck the native pivot can be almost against terrain.
        // Use a minimum pan speed at close zoom without moving the lens.
        float distance=nearHull || Mode!=Lens.Free ? Math.Max(zoom,320) : zoom;
        panScale=(nearHull || Mode!=Lens.Free || returning) && native.Distance>0 && zoom>0 ?
            distance/native.Distance : 1;
    }

    public void Apply(WorldCamera view,double seconds,bool manual,bool paused,Vector2 delta=default)
    {
        Vector2 pivot=Xz(view.Target);
        var p=deck.ToLocal(view.Target);
        nearHull=Math.Abs(p.X)<1000 && Math.Abs(p.Z)<960;
        if (Mode==Lens.Free && !recenter && settle==0)
        {
            freePivot=pivot;
            EaseToGround(view,seconds);
            float current=view.Distance;
            if (returning && rawZoom>0 && current>0)
            {
                zoom=Math.Clamp(zoom*current/rawZoom,55,6000);
                view.Distance=zoom;
            }
            else zoom=current;
            rawZoom=current;
            rawYaw=view.Yaw;
            return;
        }
        float dt=(float)Math.Clamp(seconds,0,.1);
        float raw=view.Distance;
        if (recenter || zoom<=0) zoom=1900;
        else if (rawZoom>0 && raw>0) zoom=Math.Clamp(zoom*raw/rawZoom,55,6000);
        rawZoom=raw;
        Vector3 fwd=Vector3.Transform(Vector3.UnitZ,deck.Rotation);
        float yaw=MathF.Atan2(fwd.X,fwd.Z);
        float turn=Wrap(view.Yaw-rawYaw);
        rawYaw=view.Yaw;
        float renderedYaw=rawYaw;
        if (Mode==Lens.Tail)
        {
            if (resetTail) { tailDelta=delay=0; }
            else if (Math.Abs(turn)>.00005f) { tailDelta=Wrap(tailDelta+turn); delay=1; }
            else if (!paused)
            {
                delay=Math.Max(0,delay-dt);
                if (delay==0) tailDelta*=MathF.Exp(-3*dt);
            }
            renderedYaw=Wrap(yaw+MathF.PI+tailDelta);
        }
        if (!recenter && !manual && Mode!=Lens.Free && delta.LengthSquared() is >.000001f and <250000)
        {
            // The native pan is along the strategy camera. In tail view its
            // axes differ from the drawn camera, so rotate before accumulating.
            var local=Offset+Vector2.Transform(delta,Matrix3x2.CreateRotation(yaw+rawYaw-renderedYaw));
            // Clamp each axis separately. The old circle squeezed a pan
            // along the bow into ever smaller steps near its outer edge.
            Offset=Vector2.Clamp(local,new(-1080,-1000),new(1080,1000));
        }
        view.Target=Anchor;
        freeHeight=view.Target.Y;
        view.Distance=zoom;
        view.Yaw=renderedYaw;
        view.Pitch=Math.Clamp(view.Pitch,.16f,1.54f);
        resetTail=recenter=false;
    }
}
