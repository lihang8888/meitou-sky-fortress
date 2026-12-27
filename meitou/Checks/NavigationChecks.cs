// SPDX-License-Identifier: GPL-3.0-or-later
using System.Numerics;
using Meitou.Simulation;
using Meitou.Simulation.Movement;
using SkyFortressLab;

static class NavigationChecks
{
    static void Check(bool ok,string why)
    {
        if (!ok) throw new Exception(why);
    }

    public static void Run()
    {
        using var w=new World(new WorldSettings {Threads=1},new OpenGroundWalkability((_,_)=>3500),[]);
        var h=new Helm();
        Vector3 start=new(29151.723f,3690,-9483.413f);
        var high=new Helm();
        high.Reset(start,0,190);
        high.Order(w,ActionKind.Alt,new(900,0));
        high.Order(w,ActionKind.Rise,new(50,0));
        Check(high.Altitude==950,"trim above 90m");
        high.Order(w,ActionKind.Cruise,new(150,0));
        high.Order(w,ActionKind.Go,new(start.X,start.Z+12000));
        for(int i=0;i<780;i++) high.Advance(w);
        Check(Math.Abs(high.Speed-150)<.01f && Math.Abs(high.Position.Y-4450)<.1f,"15 m/s at 95m");
        high.Order(w,ActionKind.Follow,default);
        high.Order(w,ActionKind.Rise,new(-50,0));
        Check(Math.Abs(high.FixedY-4400)<.1f,"fixed altitude trim");
        high.Order(w,ActionKind.Throttle,new(100,0));
        Check(high.Throttle==180,"manual throttle cap");
        Console.WriteLine("PASS trim past 90m, fixed trim, 15 m/s cruise and 18 m/s manual cap");
        using(var ledge=new World(new WorldSettings{Threads=1},new OpenGroundWalkability((_,z)=>z>=700 ? 3580 : 3500),[]))
        {
            Helm Try(bool direct,bool autopilot=false)
            {
                var pilot=new Helm();
                pilot.Reset(new(0,3690,0),0,190);
                pilot.Manual=direct;
                if (autopilot) pilot.Order(ledge,ActionKind.Go,new(0,2000));
                else pilot.Order(ledge,ActionKind.Speed,new(-20,0));
                for(int i=0;i<10;i++) pilot.Advance(ledge);
                return pilot;
            }
            var escape=Try(true);
            Check(Try(false).Position.Z==0 && escape.Position.Z<-.2f && escape.Position.Y>=3690 &&
                Try(true,true).Position.Z==0,"manual terrain retreat or waypoint protection");
            escape.Order(ledge,ActionKind.Land,default);
            for(int i=0;i<500;i++) escape.Advance(ledge);
            Check(escape.Landed && escape.Position.Y>=3655,"manual bypass leaked into landing");
            Console.WriteLine("PASS direct helm backs away from trapped edge, waypoint and landing keep normal protection");
        }
        h.Reset(start,79*MathF.PI/180,190);
        h.Order(w,ActionKind.Speed,new(40,0));
        for(int i=0;i<150;i++) h.Advance(w);
        var turn=new Helm();
        turn.Reset(start,0,190);
        turn.Order(w,ActionKind.Speed,new(40,0));
        for(int i=0;i<150;i++) turn.Advance(w);
        var origin=turn.Position;
        turn.Order(w,ActionKind.Turn,new(90,0));
        for(int i=0;i<300;i++) turn.Advance(w);
        float angle=turn.Yaw*180/MathF.PI;
        float advance=(turn.Position.Z-origin.Z)/10;
        Check(angle is >23 and <27 && advance>37,"heavy turn");
        Console.WriteLine($"PASS cruise turn over 10s: yaw={angle:F1} degrees forward={advance:F1}m");
        h.Position=start;
        // Retarget sequence in the 0.6.0 session. Same ticks and waypoints on flat ground.
        Dictionary<int,Vector2> orders=new() {
            [14301]=new(28489.748f,-9896.566f),[14392]=new(28464.97f,-9201.2295f),
            [14461]=new(28660.541f,-8574.933f),[14591]=new(28182.105f,-9440.96f),
            [14770]=new(29028.87f,-10924.277f),[14866]=new(28151.707f,-10228.416f)
        };
        float travel=0;
        int idle=0,longest=0;
        for(int i=14250;i<=14866;i++)
        {
            if (orders.TryGetValue(i,out var p)) h.Order(w,ActionKind.Go,p);
            var before=h.Position;
            h.Advance(w);
            if (i<14400 || i>=14850) continue;
            float step=Vector3.Distance(h.Position,before);
            travel+=step;
            idle=step<.001f ? idle+1 : 0;
            longest=Math.Max(longest,idle);
        }
        for(int i=0;i<5000 && h.Target!=null;i++) h.Advance(w);
        Check(travel>100 && longest<30 && h.Target==null &&
            Vector2.Distance(new(h.Position.X,h.Position.Z),orders[14866])<.25f,$"route {travel} idle {longest} at {h.Position}");
        Console.WriteLine($"PASS navigation replay on flat ground: ticks 14400..14850 travel={travel/10:F1}m, longest idle={longest} ticks, final reached");
        h.Reset(new(0,3655,0),0,155,true);
        for(int i=0;i<160;i++) h.Advance(w);
        h.Order(w,ActionKind.Alt,new(550,0));
        for(int i=0;i<360;i++) h.Advance(w);
        Check(h.Landed && h.Moor==1 && h.Station && h.Fold==1 && h.Position==new Vector3(0,4050,0),"mooring altitude");
        h.Order(w,ActionKind.Rise,new(50,0));
        for(int i=0;i<130;i++) h.Advance(w);
        Check(h.Landed && h.Station && h.Position.Y==4100 && !h.Trimming,"moored rise");
        h.Order(w,ActionKind.Ramp,default);
        h.Order(w,ActionKind.Rise,new(-50,0));
        Check(h.Ramp && h.Altitude==600,"moved open ramp");
        Console.WriteLine("PASS moored altitude, wind and anchor retention, trim and gangway lock");
        h.Ramp=false;
        h.Order(w,ActionKind.Takeoff,default);
        Check(h.Altitude==1200,"missing default flight setting");
        h.Order(w,ActionKind.Alt,new(310,0));
        for(int i=0;i<600;i++) h.Advance(w);
        Check(!h.Landed && h.Position.Y==3810,"independent flight altitude");
        h.Order(w,ActionKind.Land,default);
        for(int i=0;i<600;i++) h.Advance(w);
        Check(h.Landed && h.Position.Y==4100 && h.Station,"remembered berth");
        h.Order(w,ActionKind.Takeoff,default);
        for(int i=0;i<400;i++) h.Advance(w);
        Check(h.Position.Y==3810 && h.Altitude==310 && h.BerthHeight==600,"launch did not recover lower flight height");
        h.Order(w,ActionKind.Land,default);
        for(int i=0;i<400;i++) h.Advance(w);
        Console.WriteLine("PASS remembered 60m berth independent of 31m cruise");
        using(var slope=new World(new WorldSettings{Threads=1},new OpenGroundWalkability((_,z)=>
            3500+Math.Clamp(1000-Math.Abs(z-6500),0,1000)),[]))
        foreach(bool follow in new[]{true,false})
        {
            var pilot=new Helm();
            pilot.Reset(new(0,4100,0),0,600);
            pilot.Follow=follow;
            pilot.Order(slope,ActionKind.Cruise,new(150,0));
            pilot.Order(slope,ActionKind.Go,new(0,13000));
            int stops=0;
            float peak=0;
            bool slowed=false,resumed=false;
            for(int i=0;i<5500;i++)
            {
                float z=pilot.Position.Z;
                pilot.Advance(slope);
                if (z>3500 && z<10000 && pilot.Position.Z==z) stops++;
                if (z>4000 && z<6500 && pilot.Speed<145) slowed=true;
                if (z>8500 && pilot.Speed>=149) resumed=true;
                peak=Math.Max(peak,pilot.Position.Y);
            }
            Check(pilot.Target==null && stops==0 && slowed && resumed && peak>=4655 && peak<=5101 &&
                pilot.FlightHeight==600 && pilot.FixedY==4100 && pilot.Position.Y==4100,
                $"ridge follow={follow} stops={stops} peak={peak} slow={slowed} resumed={resumed} end={pilot.Position}");
        }
        Console.WriteLine("PASS anticipatory climb, speed recovery, fixed and terrain reference return after ridge");
        using(var ridge=new World(new WorldSettings{Threads=1},new OpenGroundWalkability((x,_)=>x>150 ? 3800 : 3500),[]))
        {
            h.Order(w,ActionKind.Alt,new(300,0));
            h.Order(w,ActionKind.Takeoff,default);
            h.Order(ridge,ActionKind.Land,default);
            for(int i=0;i<600;i++) h.Advance(ridge);
            Check(h.Landed && h.Position.Y==3955,"unsafe remembered height on ridge");
            h.Order(ridge,ActionKind.Takeoff,default);
            h.Order(w,ActionKind.Land,default);
            for(int i=0;i<600;i++) h.Advance(w);
            Check(h.Landed && h.Position.Y==3800,"ridge overwrote preferred berth");
            Console.WriteLine("PASS temporary terrain clearance does not change the next berth");
        }
        h.Reset(new(0,3655,0),0,155,true);
        h.Order(w,ActionKind.Ramp,default);
        for(int i=0;i<40;i++) h.Advance(w);
        Check(!h.Station && h.Fold==0 && h.Moor<1,"started charging before mooring");
        for(int i=0;i<120;i++) h.Advance(w);
        Check(h.Extension==1 && h.Fold==1 && h.Moor==1,"berth deployment");
        h.Order(w,ActionKind.Station,default);
        for(int i=0;i<100;i++) h.Advance(w);
        Check(!h.Station && h.Fold==0,"manual wind override ignored");
        h.Order(w,ActionKind.Station,default);
        for(int i=0;i<100;i++) h.Advance(w);
        h.Order(w,ActionKind.Go,new(0,-90));
        Check(h.Landed && h.Target==null && h.Station && h.Ramp && h.Moor==1,"parked click released berth");
        h.Order(w,ActionKind.Takeoff,default);
        h.Order(w,ActionKind.Go,new(0,-90));
        for(int i=0;i<90;i++) h.Advance(w);
        Check(h.Position==new Vector3(0,3655,0) && h.Target!=null && !h.Ramp && !h.Station,"moved during retraction");
        for(int i=0;i<50;i++) h.Advance(w);
        Check(h.Speed<0 && h.Yaw==0 && h.Extension==0 && h.Moor==0,"astern departure");
        var a=ShipView.Legs[0];
        var anchor=a+new Vector3(-130,-110,-125);
        Check(Rig.CableAt(a,anchor,.35f,1).Y>a.Y && Rig.CableAt(a,anchor,1,0)==a &&
            Rig.CableAt(a,anchor,1,1)==anchor && Rig.CableAt(a,anchor,1,.5f).Y<(a.Y+anchor.Y)/2-10,"cable geometry");
        Console.WriteLine("PASS berth arc, sag, retraction interlock and reverse departure");
    }
}
