// SPDX-License-Identifier: GPL-3.0-or-later
using System.Numerics;
using SkyFortressLab;
using Meitou.Game.Rendering.Frame;
using Meitou.Game.Host.Cameras;

static class CameraChecks
{
    public static void Run()
    {
        static void Check(bool ok,string text) { if (!ok) throw new Exception(text); }
        DeckCamera.InstallPan(new HarmonyLib.Harmony("skyfortress.checks.pan"));
        var native=new StrategyCamera((_,_)=>3500,new CameraSettings{MoveSpeed=600});
        var pan=HarmonyLib.AccessTools.Method(typeof(StrategyCamera),"Pan");
        foreach(float distance in new[]{12f,500f,1800f})
        {
            var rig=new DeckCamera();
            native.Place(new(1500,2000),0,.57f,distance);
            void Step(float expected)
            {
                var view=new WorldCamera{Target=native.Pivot,Distance=native.Distance};
                rig.Apply(view,.016,false,false);
                rig.MatchPan(native);
                var initial=native.PivotXz;
                pan.Invoke(native,[0f,1f,.05f]);
                Check(Math.Abs((native.PivotXz-initial).Length()-expected*.05f)<.01f &&
                    native.Distance==distance && view.Distance==expected,"pan speed or native zoom");
            }
            rig.Centre();
            Step(1900);
            rig.Inspect(Vector3.Zero);
            Step(420);
            DeckCamera.ReleasePan();
            var startPan=native.PivotXz;
            pan.Invoke(native,[0f,1f,.05f]);
            Check(Math.Abs((native.PivotXz-startPan).Length()-distance*.05f)<.01f,"retained ship pan");
        }
        Console.WriteLine("PASS native pan after near and far recenter and inspection, unchanged zoom and native release");
        var close=new DeckCamera();
        close.Track(new(new(1500,3700,2000),Quaternion.Identity),false,false);
        foreach(int x in new[]{1500,3600})
        {
            native.Place(new(x,2000),0,.57f,30);
            var view=new WorldCamera{Target=native.Pivot,Distance=native.Distance};
            close.Apply(view,.016,false,false);
            close.MatchPan(native);
            var at=native.PivotXz;
            pan.Invoke(native,[0f,1f,.05f]);
            Check(Math.Abs((native.PivotXz-at).Length()-(x==1500 ? 16 : 1.5f))<.01f,"near-ship speed floor");
        }
        DeckCamera.ReleasePan();
        Console.WriteLine("PASS close pan floor by hull and normal speed at distance");
        var follow=new DeckCamera();
        Deck start=new(new(35500,3700,-35400),Quaternion.Identity);
        Deck end=new(start.Position+new Vector3(0,0,2.5f),Quaternion.CreateFromAxisAngle(Vector3.UnitY,.004f));
        double elapsed=0;
        foreach(int ms in new[]{5,11,32,70,4,8,20,11,13})
        {
            elapsed+=ms*.001;
            float fraction=(float)(elapsed*30%1);
            follow.Track(start,true,true);
            var now=Preview.Blend(start.Floor(false),end.Floor(false),fraction);
            follow.DrawAt(now);
            var v=new WorldCamera {Target=Vector3.Zero,Distance=500,Pitch=.57f};
            follow.Apply(v,ms*.001,false,false);
            Vector3 actor=Meitou.Simulation.Session.Interp.Lerp(start.Position,end.Position,fraction)+16*Vector3.UnitY;
            Check(Vector3.Distance(v.Target,actor)<.001,"camera drifted from interpolated deck centre");
        }
        Console.WriteLine("PASS follow camera matches interpolated crew position at uneven frame intervals");
        // Simulate a leashed pivot travelling with the ship, including
        // small corrections that the previous delta threshold accepted.
        DeckCamera.ReleasePan();
        native.Place(new(35500,-35400),0,.57f,500);
        follow.MatchPan(native);
        for(int i=0;i<400;i++)
        {
            var at=start with {Position=start.Position+new Vector3(i*12,0,i*8)};
            follow.DrawAt(at);
            native.Place(new(at.Position.X+(i%30==0 ? 220 : 0),at.Position.Z),0,.57f,500);
            var view=new WorldCamera{Target=native.Pivot,Distance=500,Pitch=.57f};
            follow.Apply(view,.02,false,false,DeckCamera.ReleasePan());
            Check(follow.Offset==Vector2.Zero && view.Target==at.Position+16*Vector3.UnitY,"leash moved follow focus");
            follow.MatchPan(native);
        }
        var origin=native.PivotXz;
        for(int i=0;i<3;i++) pan.Invoke(native,[0f,1f,.016f]);
        var input=native.PivotXz-origin;
        native.Place(new(36000,-35000),0,.57f,500);
        follow.Apply(new WorldCamera{Target=native.Pivot,Distance=500},.02,false,false,DeckCamera.ReleasePan());
        Check(input.Length()>1 && Vector2.Distance(follow.Offset,input)<.001f &&
            DeckCamera.ReleasePan()==Vector2.Zero,"lost or repeated explicit pan");
        Console.WriteLine("PASS 400 strategy pivot corrections ignored, three pan steps applied exactly once");
        var camera=new DeckCamera();
        Deck ship=new(new(1000,4050,2200),Quaternion.Identity);
        Vector3 pivot=ship.Position;
        WorldCamera Frame(float yaw=0,float boom=500,bool manual=false,Vector2 panInput=default)
        {
            var limits=camera.Bounds(pivot);
            if (limits?.Radius==0) pivot=new(limits.Centre.X,3500,limits.Centre.Y);
            var v=new WorldCamera {Target=pivot,Distance=boom,Yaw=yaw,Pitch=.57f};
            camera.Apply(v,.05,manual,false,panInput);
            return v;
        }
        camera.Track(ship,false,true);
        camera.Enter();
        Check(camera.Mode==DeckCamera.Lens.Free,"stationary camera");
        camera.Track(ship,true,true);
        for(int i=0;i<6;i++) Frame();
        pivot+=new Vector3(-120,200,50);
        var first=Frame(panInput:new(-120,50));
        Check(first.Target==ship.ToWorld(new(-120,16,50)),"pan fixed deck height");
        ship=new(new(1100,4200,2300),Quaternion.CreateFromAxisAngle(Vector3.UnitY,1));
        camera.Track(ship,true,false);
        var next=Frame(.4f);
        Check(Vector3.Distance(next.Target,ship.ToWorld(new(-120,16,50)))<.01f,"team mode lost workbench");
        camera.Cycle();
        Frame(.4f);
        var look=Frame(1.2f);
        Check(MathF.Abs(MathF.Sin(look.Yaw-1-MathF.PI))>.5f,"tail orbit");
        for(int i=0;i<12;i++) Check(Frame(1.2f).Yaw==look.Yaw,"forced return during look");
        for(int i=0;i<60;i++) Frame(1.2f);
        Check(MathF.Cos(Frame(1.2f).Yaw-1-MathF.PI)>.999f,"tail return");
        camera.NextLayer();
        pivot+=new Vector3(42,-530,30);
        var lower=Frame(1.2f,panInput:new(42,30));
        Check(lower.Target.Y==ship.Position.Y-48 && camera.Offset!=new Vector2(-120,50),"tail pan and lower deck");
        var before=camera.Offset;
        pivot.X+=17;
        Frame(1.2f,500,true,new(17,0));
        Check(camera.Offset==before,"manual throttle also panned");
        for(int i=0;i<12;i++) { pivot.X+=99; Frame(1.2f,panInput:new(99,0)); }
        Check(Math.Abs(camera.Offset.X)<=1080 && Math.Abs(camera.Offset.Y)<=1000 && camera.Offset.Length()>900,"inspection extents");
        camera.Centre();
        Check(Frame().Target==ship.ToWorld(new(0,16,0)),"recentre");
        camera.Track(ship,false,false);
        Check(camera.Mode==DeckCamera.Lens.Tail,"released at a momentary stop");
        camera.Track(ship,true,true);
        Check(camera.Mode==DeckCamera.Lens.Tail,"changed camera on retarget");
        for(int k=0;k<7;k++) camera.Track(ship,false,false,.1);
        Check(camera.Mode==DeckCamera.Lens.Free,"did not release after stop");
        for(int i=0;i<4;i++) Frame();
        pivot.Y=3300;
        Check(Frame().Target.Y==ship.Position.Y+16,"height lock");
        float previous=Frame().Target.Y;
        for(int k=0;k<=160;k++)
        {
            pivot=ship.ToWorld(new(960+5*k,3300-ship.Position.Y,840));
            float y=Frame().Target.Y;
            Check(y<=previous+.01f && y>=3300 && previous-y<20,"camera height discontinuity");
            if (k==46) Check(y>3740 && y<3800,"camera midpoint");
            previous=y;
        }
        Check(previous==3300,"never returned to terrain");
        pivot=ship.Position with {Y=3300};
        Check(Frame().Target.Y>3300,"camera did not ease back up");
        Console.WriteLine("PASS camera rotated 960-unit envelope and 460-unit transition");
        camera.ToggleHeight();
        Check(Frame().Target.Y==3300,"unlock height");
        pivot=ship.ToWorld(new(100,0,70));
        Frame();
        camera.Track(ship,true,true);
        Check(camera.Mode==DeckCamera.Lens.Follow && Vector2.Distance(camera.Offset,new(100,70))<.01f,"lost inspection pivot");
        camera.Select(DeckCamera.Lens.Free);
        camera.Track(ship,true,false);
        camera.Enter();
        Check(camera.Mode==DeckCamera.Lens.Free,"re-enter stole free view");
        camera.Track(ship,false,true,0,true);
        camera.Track(ship,true,true);
        Check(camera.Mode==DeckCamera.Lens.Follow,"next flight not followed");
        camera.Select(DeckCamera.Lens.Tail);
        camera.ToggleAuto(true);
        camera.Track(ship,false,true,.1,true);
        Check(camera.Mode==DeckCamera.Lens.Tail,"manual tail unlocked while parked");
        camera.Select(DeckCamera.Lens.Free);
        camera.Track(ship,true,true);
        Check(camera.Mode==DeckCamera.Lens.Free,"manual free lost at launch");
        camera.ToggleAuto(true);
        Check(camera.Mode==DeckCamera.Lens.Follow,"auto did not resume");
        Console.WriteLine("PASS adaptive camera release, manual override, local inspection and opt-out");
        Console.WriteLine("PASS camera lifecycle, local pan through yaw and climb, team inspection, orbit, tail delay and height lock");
    }
}
