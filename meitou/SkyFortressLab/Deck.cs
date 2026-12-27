// SPDX-License-Identifier: GPL-3.0-or-later
using System.Numerics;
using Meitou.Simulation.Carriers;

namespace SkyFortressLab;

// Same local frame as build/sky_gun_decks.py. Native floors for placement,
// connected slopes for riders, with a single common carrier transform.
public readonly record struct Deck(Vector3 Position, Quaternion Rotation)
{
    public const string ModId = "sky-fortress-lab";
    public static readonly CarrierId Id = CarrierId.Of(ModId, 1);
    internal static readonly FloorArea[] Main=[
        new(new(-550,49),new(-530,81)),new(new(530,49),new(550,81)),
        new(new(-520,-600),new(520,600)),new(new(-530,-590),new(530,590)),
        new(new(-490,-630),new(490,-600)),new(new(-490,600),new(-260,630)),
        new(new(260,600),new(490,630)),new(new(-60,600),new(60,630))];
    static readonly FloorArea[] Port=[new(new(-740,-190),new(-640,190))];
    static readonly FloorArea[] Starboard=[new(new(640,-190),new(740,190))];
    internal static int Side(float x)=>x<0 ? 1 : 2;
    internal CarrierFloor[] Terraces(int mask)=>mask==0 ? [] :
        [new(Id,Position,Rotation,100,mask==1 ? Port : mask==2 ? Starboard : [..Port,..Starboard])];
    static readonly FloorArea[] Lower=[
        new(new(-258,626),new(-202,694)), new(new(202,626),new(258,694)),
        new(new(-410,-810),new(410,SternFoot)),
        new(new(-258,-866),new(-202,-810)),new(new(202,-866),new(258,-810))];
    internal const string Stair="100120-SkyFortressLab.mod";
    internal const int StairNode=100120;
    internal const string Grate="100274-SkyFortressLab.mod";
    internal const int GrateNode=100274;
    internal const int Columns=13,Rows=15;
    internal static readonly FloorNode[] Windows=Enumerable.Range(0,Columns*Rows)
        .Select(i=>new FloorNode(GrateNode,new((i%Columns-6)*80,16,(i/Columns-7)*80),0)).ToArray();
    internal static int WindowAt(Vector3 p)
    {
        int x=(int)MathF.Round(p.X/80)+6,z=(int)MathF.Round(p.Z/80)+7;
        return x>=0 && x<Columns && z>=0 && z<Rows && Math.Abs(p.Y-16)<1 ? z*Columns+x : -1;
    }

    internal static readonly FloorNode[] Berths=Enumerable.Range(-7,15)
        .Select(i=>new FloorNode(StairNode,new Vector3(i*50,16,-584),0)).ToArray();
    public static readonly FloorNode[] Guns =
        (from end in new[] { 1,-1 } from x in new[] { -243,-217,217,243 }
         select new FloorNode(3, new Vector3(x,-48,end>0 ? 692 : -864),
            end>0 ? 0 : MathF.PI)).ToArray();

    // The slab in lower_gallery_meshes extends forward of the stair toes.
    // Only the lanes with a completed stair replace the flat walk surface.
    internal const float SternEdge=-646,SternTop=-648,SternFoot=-738;
    internal static IEnumerable<FloorArea> SternBays(IEnumerable<float> stairs)
    {
        float left=-410;
        foreach(float x in stairs.Order())
        {
            if (x-19>left) yield return new(new(left,SternFoot),new(x-19,SternEdge));
            left=Math.Max(left,x+19);
        }
        if (left<410) yield return new(new(left,SternFoot),new(410,SternEdge));
    }
    internal static FloorArea[] GalleryAreas(float[] stairs)=>[..Lower,..SternBays(stairs)];
    const float StairHalfWidth=18.01f; // allow sub-centimetre mesh and world rounding
    public static float Height(float z) => 16-64*Math.Clamp((SternTop-z)/(SternTop-SternFoot),0,1);
    internal static bool OnSternStair(Vector3 p,float centre)=>
        p.Z is >=SternFoot and <=-590 && Math.Abs(p.X-centre)<=StairHalfWidth;

    // The nav funnel can shave the bottom corner of a stringer. Bend the
    // path at the foot instead of widening the stair along its entire run.
    internal static bool FitStairFoot(ref Vector3 joint,Vector3 apron,Vector3 tread,ReadOnlySpan<float> stairs)
    {
        if (joint.Z!=SternFoot || apron.Z>=SternFoot || Math.Abs(apron.Y+48)>2 ||
            tread.Z is <=SternFoot or >=SternTop || Math.Abs(tread.Y-Height(tread.Z))>2) return false;
        foreach(float x in stairs)
        {
            if (!OnSternStair(tread,x) || Math.Abs(joint.X-x)>StairHalfWidth+2) continue;
            joint.X=x+Math.Clamp(joint.X-x,-17,17);
            return true;
        }
        return false;
    }
    internal static bool StairAt(float x,float z,ReadOnlySpan<float> stairs)
    {
        if (z is >SternFoot and < -590)
            foreach(float cx in stairs) if (Math.Abs(x-cx)<=StairHalfWidth) return true;
        return false;
    }
    public static float Height(float x,float z,ReadOnlySpan<float> stairs=default)=>
        z<=SternEdge ? StairAt(x,z,stairs) ? Height(z) : -48 :
        Hold.SocketPad(x,z) ? 16 : Math.Abs(x)>530 && Math.Abs(z)<=190 ? 16+84*Math.Clamp((Math.Abs(x)-530)/110,0,1) :
        z>600 && Math.Abs(x)<260 ? 16-64*Math.Clamp((Math.Abs(x)-100)/100,0,1) : Height(z);
    public static Vector3 Point(float x,float z,ReadOnlySpan<float> stairs=default) => new(x,Height(x,z,stairs),z);
    public static bool Inside(float x,float z,ReadOnlySpan<float> stairs=default,int terraces=0)
    {
        if (StairAt(x,z,stairs)) return true;
        if (Hold.SocketPad(x,z)) return true;
        if (Math.Abs(x)>530 && (terraces&Side(x))!=0)
            return Math.Abs(x)<=740 && Math.Abs(z)<=(Math.Abs(x)>=640 ? 190 : 18);
        x=MathF.Abs(x);
        if (z is >596 and <=600 && x is >100 and <260) return false;
        if (Math.Abs(z)<=590 && x<=530 || Math.Abs(z)<=600 && x<=520) return true;
        if (Math.Abs(z)<=630 && x<=490 && (z<0 || x<=60 || x>=260)) return true;
        if (z>596 && z<=ShipView.Gate.Z && x<=18) return true;
        if (z>596 && z<=638 && x is >=62 and <=100) return true;
        if (z>=604 && z<=636 && x is >=100 and <=256) return true;
        if (z>636 && z<=694 || z>=-866 && z< -810) return x>=204 && x<=256;
        if (z>=-810 && z<=SternEdge) return x<=410;
        return false;
    }
    // Pre-refit slots had x=240 and 266. Only relocate an exact match,
    // after the original saved world pose and ownership have been verified.
    internal static Vector3 RefitGun(Vector3 at,bool wing)
    {
        bool bow=at.Z>0;
        float x=Math.Abs(at.X);
        float old=wing ? (bow ? 660 : -832) : (bow ? (x>253 ? 699.5f : 693.5f) : -865.5f);
        if (Math.Abs(at.Y+48)>.1f || Math.Abs(at.Z-old)>.1f ||
            Math.Abs(x-240)>.1f && (wing || Math.Abs(x-266)>.1f)) return at;
        return new(MathF.CopySign(wing ? 230 : x>253 ? 243 : 217,at.X),-48,
            wing ? (bow ? 678 : -850) : (bow ? 692 : -864));
    }

    internal static Vector3 RefitRider(Vector3 p)
    {
        if (Math.Abs(p.Y+48)>.5f || Math.Abs(p.X) is <201.9f or >278.1f ||
            !(p.Z is >638 and <=701.1f || p.Z is >=-867.1f and < -810) || Inside(p.X,p.Z)) return p;
        return new(MathF.CopySign(230,p.X),-48,p.Z>0 ? 648 : -820);
    }
    public Matrix4x4 Transform => Matrix4x4.CreateFromQuaternion(Rotation) * Matrix4x4.CreateTranslation(Position);
    public Vector3 ToWorld(Vector3 local) => Vector3.Transform(local, Transform);
    public Vector3 ToLocal(Vector3 world) => Vector3.Transform(world - Position, Quaternion.Conjugate(Rotation));
    internal static readonly FloorNode[] UpperNodes=[..Berths,..Hold.Ladders,..Windows];
    public CarrierFloor Floor(bool closed) => new(Id, Position, Rotation, 16, Main) { Closed = closed, Nodes=UpperNodes };
    static readonly FloorNode[] Mounts=[..Guns,..BallTurret.Stations];
    public CarrierFloor Gallery(bool closed,FloorArea[] areas) => new(Id, Position, Rotation,-48,areas) { Closed=closed, Nodes=Mounts };
}
