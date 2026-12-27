// SPDX-License-Identifier: GPL-3.0-or-later
using System.Numerics;
using Meitou.Simulation.Carriers;

namespace SkyFortressLab;

[Flags]
internal enum Access { None=0, PortDoor=1, StarboardDoor=2, PortLadder=4, StarboardLadder=8, All=15 }

// Local units are decimetres. The space is part of the same town and moves
// with the same pose. Give the host a separate floor id for cutaway picking.
internal static class Hold
{
    public static readonly CarrierId Id=CarrierId.Of(Deck.ModId,2);
    public const string Door="100160-SkyFortressLab.mod", Ladder="100162-SkyFortressLab.mod";
    public static bool Ours(CarrierId? id)=>id==Deck.Id || id==Id;
    public static bool Equipment(string id)=>id is ShipTown.Engine or ShipTown.Battery or ShipTown.Pump;
    public static int? Node(string id)=>id switch {
        ShipTown.Battery=>100012,ShipTown.Engine=>100009,ShipTown.Pump=>100014,
        Door=>100160,Ladder=>100162,_=>null };
    public static Access Flag(string record,float x)=>record switch {
        Door=>x<0 ? Access.PortDoor : Access.StarboardDoor,
        Ladder=>x<0 ? Access.PortLadder : Access.StarboardLadder,_=>0 };
    public static readonly FloorNode[] Seats=(from side in new[]{-1,1}
        from site in new[]{(ShipTown.Battery,160,265),(ShipTown.Engine,160,55),(ShipTown.Engine,68,55),(ShipTown.Pump,160,-245),(Door,390,-568)}
        select new FloorNode(Node(site.Item1)!.Value,new(side*site.Item2,-48,site.Item3),0)).ToArray();
    // The deck ends at 530 and the inboard gasbag rib begins near 552.
    // Keep the socket pad on the upper floor even before a ladder is built.
    internal const int SideX=540;
    public static Vector3 Socket(float side)=>new(MathF.CopySign(SideX,side),16,65);
    public static readonly FloorNode[] Ladders=[new(100162,Socket(-1),0),new(100162,Socket(1),0)];
    internal static bool SocketPad(float x,float z)=>Math.Abs(x) is >530 and <=545 && z is >=50 and <=80;
    // A v11 stair ran underneath the deck lip. Only the inclined strip
    // moved. Leave anyone standing on the flat deck above it in place.
    internal static bool OnSide(Vector3 p,bool legacy)
    {
        float x=Math.Abs(p.X);
        if (legacy && x is >=510 and <=530 && p.Z is >=-81 and <50 && p.Y<16)
            return Math.Abs(p.Y-(-48+64*Math.Clamp((p.Z+50)/100,0,1)))<2;
        return !legacy && (SocketPad(x,p.Z) && Math.Abs(p.Y-16)<1 ||
            x>496 && p.Z is >=-81 and <=50 && Below(p));
    }
    internal static Vector3 RefitSide(Vector3 p)=>OnSide(p,true) ?
        new(MathF.CopySign(SideX,p.X),Height(SideX,p.Z),p.Z) : p;

    static readonly FloorArea[] Floors=[
        new(new(-300,-480),new(300,480)),
        new(new(-410,-600),new(-368,-480)),new(new(368,-600),new(410,-480)),
        new(new(-410,-480),new(410,-410)),
        new(new(-255,480),new(-205,600)),new(new(205,480),new(255,600)),
        new(new(-500,-85),new(500,-45))];
    public static CarrierFloor Floor(Deck deck)=>new(Id,deck.Position,deck.Rotation,-48,Floors){Nodes=Seats};
    // The grating is the walk surface. The space underneath carries pipes,
    // not a second walkable tile at the same X/Z. Bays remain on the old datum.
    public const float GalleryY=-18;
    static readonly int[] Crossings=[-365,-65,155,395];
    static readonly int[] Banks=[-245,55,265];
    static readonly int[] Steps=[-295,-20,215];
    public static Vector3 Panel(Vector3 mount)=>mount-Vector3.UnitZ*50;
    public static Vector3 Console(Vector3 mount)=>new(mount.X,GalleryY,mount.Z>200 ? 165 : mount.Z<0 ? -355 : -55);
    public static bool OnGallery(Vector3 mount,Vector3 at)=>Math.Abs(at.Y-GalleryY)<6 &&
        Vector3.DistanceSquared(at,Console(mount))<=14*14;
    static readonly FloorArea[] Galleries=[
        new(new(-24,-385),new(24,415)),
        new(new(-296,-385),new(-246,415)),new(new(246,-385),new(296,415)),
        ..Crossings.Select(z=>new FloorArea(new(-296,z-20),new(296,z+20)))];
    public static CarrierFloor Gallery(Deck d)=>new(Id,d.Position,d.Rotation,GalleryY,Galleries);

    static bool Rack(float x,float z)
    {
        if (x is <25 or >241) return false;
        if (z is >=-173 and <=-92 && x>=78) return true; // reservoir
        if (z is >=98 and <=131) return true; // exhaust manifolds
        if (z is >=16 and <98) return x>205;
        if (x<79) return x<=46 && (z is >=244 and <=335 or >=-262 and <=-180);
        foreach(int bank in Banks)
            if (bank!=55 && z-bank is >=-39 and <=74 && (x<115 || x>205 || z-bank>=43)) return true;
        return false;
    }
    public static bool Inside(float x,float z,Access links)
    {
        var side=x;
        x=Math.Abs(x);
        if (x<=296 && z is >=-476 and <=476)
        {
            if (z is >415 and <475 or <-385 and >-445) return x is >=216 and <=244;
            return !Rack(x,z);
        }
        if (x is >=210 and <=250 && z is >=476 and <=604) return true;
        if (x<=406 && z is >=-476 and <=-414 && (x>296 || z<=-445)) return true;
        if (x is >=370 and <=406 && z<=-476 && ((links&Flag(Door,side))!=0 ? z>Deck.SternEdge : z>=-590)) return true;
        if ((links&Flag(Ladder,side))==0) return false;
        return x<=545 && z is >=-81 and <=-49 || x is >=535 and <=545 && z is >=-50 and <=50;
    }
    public static float Height(float x,float z)
    {
        x=Math.Abs(x);
        if (x>=535 && z is >=-81 and <=50) return -48+64*Math.Clamp((z+50)/100,0,1);
        if (x>296) return z is >=-81 and <=-49 ? GalleryY-.5f*Math.Clamp(x-300,0,60) : -48;
        if (z>415 || z< -385) return x is >=216 and <=244 ?
            GalleryY-.5f*Math.Clamp(Math.Max(z-415,-385-z),0,60) : -48;
        if (x<=24 || x>=246) return GalleryY;
        foreach(int level in Crossings) if (Math.Abs(level-z)<=20) return GalleryY;
        foreach(int step in Steps)
            if (Math.Abs(z-step)<=14 && x<80) return GalleryY-.5f*(x-20);
        return -48;
    }

    // Called only after verifying the original saved actor and world pose.
    public static Vector3 RefitWalk(Vector3 p)
    {
        if (Math.Abs(p.Y+48)>1 || Math.Abs(p.X)>360 || p.Z is <-476 or >476) return p;
        if (Math.Abs(p.X)>296 && (p.Z is <-81 or >-49)) return p;
        if (Math.Abs(Math.Abs(p.X)-68)<=45 && p.Z is >=11 and <=99)
            return Panel(new(MathF.CopySign(68,p.X),-48,55));
        if (Inside(p.X,p.Z,Access.All)) return p with {Y=Height(p.X,p.Z)};
        if (Math.Abs(p.X)>296) return p;
        // Old flat floor now occupied by a rack or the enclosed pipe chase.
        float z=Math.Clamp(p.Z,-380,410);
        float x=MathF.CopySign(Math.Abs(p.X)<125 ? 0 : 270,p.X);
        return new(x,GalleryY,z);
    }
    public static bool On(Vector3 p,Access links)=>Inside(p.X,p.Z,links) && Math.Abs(p.Y-Height(p.X,p.Z))<2;
    public static bool Below(Vector3 p)=>p.Y<16 && On(p,Access.All);
    public static bool Interior(Vector3 p)=>Below(p) && Math.Abs(p.X)<=496 && p.Z is >=-610 and <=600;

    // Outside stops are shared by both views. Only the ends of connected
    // passages belong here, never another deck at the same horizontal point.
    // The rest of the stern catwalk belongs to the exterior. Keep its
    // walkable connection to the gallery, but expose only the first 7 m in section.
    internal const float SternPad=-680;
    internal static bool SternLanding(Vector3 p)=>Math.Abs(p.X) is >=370 and <=406 &&
        p.Z is >=SternPad and < -610 && Math.Abs(p.Y+48)<=2;

    internal static bool Landing(Vector3 p,Access links)
    {
        if (Math.Abs(p.Y+48)>2) return false;
        float x=Math.Abs(p.X);
        return x is >=200 and <=256 && p.Z is >600 and <=636 ||
            SternLanding(p) && (links&Flag(Door,p.X))!=0 ||
            x is >496 and <=545 && p.Z is >=-81 and <=-49 && (links&Flag(Ladder,p.X))!=0;
    }

    // A visible patch of corridor is a valid walk target even with the roof on.
    // In local decimetres these are the bow apron, stern hatch and side foot
    // openings in sky_hold.py. Never project through the deck or a sealed hatch.
    static bool ThroughDoor(Vector3 eye,Vector3 floor,Access links)
    {
        // Trace back from the floor to the outside. Keep the whole segment
        // inside the narrow passage before it opens into the machinery room.
        bool Clear(Vector3 entry)
        {
            int n=(int)MathF.Ceiling(Vector3.Distance(entry,floor)/4);
            for(int i=1;i<n;i++)
            {
                var p=Vector3.Lerp(entry,floor,(float)i/n);
                if (!Inside(p.X,p.Z,links)) return false;
            }
            return true;
        }
        var v=eye-floor;
        if (eye.Z>600 && floor.Z<=600)
        {
            var p=floor+v*((600-floor.Z)/v.Z);
            if (p.Y<=-22 && Math.Abs(Math.Abs(p.X)-230)<=17 && Clear(p)) return true;
        }
        if (eye.Z< -604 && floor.Z>=-604)
        {
            var p=floor+v*((-604-floor.Z)/v.Z);
            if (p.Y<=-19 && Math.Abs(Math.Abs(p.X)-390)<=17 &&
                (links&Flag(Door,p.X))!=0 && Clear(p)) return true;
        }
        if (Math.Abs(eye.X)>501 && (links&Flag(Ladder,eye.X))!=0)
        {
            var p=floor+v*((MathF.CopySign(501,eye.X)-floor.X)/v.X);
            if (p.Y<=-15.5f && p.Z is >=-81 and <=-50 && Clear(p)) return true;
        }
        return false;
    }

    public static bool Pick(Deck deck,Vector3 origin,Vector3 ray,Access links,bool cut,out Vector3 at,out float t)
    {
        var p=deck.ToLocal(origin);
        var d=Vector3.Transform(ray,Quaternion.Conjugate(deck.Rotation));
        at=default;
        t=float.PositiveInfinity;
        foreach(var (h,slope,sx) in Planes)
        {
            float denom=d.Y-slope*d.Z-sx*d.X;
            if (denom>=-.0001f) continue;
            float hit=(h+slope*p.Z+sx*p.X-p.Y)/denom;
            if (!(hit>0 && hit<t)) continue;
            var point=p+d*hit;
            if (cut && point.Z<SternPad) continue;
            // Include only the small exterior pads drawn in the section.
            // A shot at the corridor may cross the hidden deck first.
            if (On(point,links))
            {
                if (Math.Abs(point.Y-Height(point.X,point.Z))>.035f ||
                    !cut && Interior(point) && !ThroughDoor(p,point,links)) continue;
            }
            else if (h!=-48 || !Deck.Inside(point.X,point.Z) ||
                !(cut && Landing(point,links) || !cut && point.Z is >=Deck.SternFoot and <=Deck.SternEdge &&
                  Math.Abs(point.X) is >=370 and <=406 && (links&Flag(Door,point.X))!=0)) continue;
            at=point;
            t=hit;
        }
        if (cut)
        {
            // A right click on a console targets the clear space on its
            // gallery side, even when looking down onto the pit behind it.
            foreach(var seat in Seats)
            {
                if (seat.NodeType==Node(Door)) continue;
                var top=Console(seat.Position);
                var q=p-top;
                float first=0,last=t;
                bool Slab(float a,float b,float min,float max)
                {
                    if (Math.Abs(b)<1e-6f) return a>=min && a<=max;
                    float l=(min-a)/b,r=(max-a)/b;
                    first=Math.Max(first,Math.Min(l,r));
                    last=Math.Min(last,Math.Max(l,r));
                    return last>=first;
                }
                if (Slab(q.X,d.X,-13,13) && Slab(q.Y,d.Y,3,17.5f) && Slab(q.Z,d.Z,6,17) && first>0 && first<t)
                {
                    at=top;
                    t=first;
                }
            }
        }
        return float.IsFinite(t);
    }
    static readonly (float,float,float)[] Planes=[
        (-48,0,0),(-16,.64f,0),(16,0,0),(GalleryY,0,0),
        (189.5f,-.5f,0),(174.5f,.5f,0),(-8,0,-.5f),(-8,0,.5f),
        (132,0,-.5f),(132,0,.5f)];
}
