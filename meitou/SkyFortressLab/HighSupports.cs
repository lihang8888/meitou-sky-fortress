// SPDX-License-Identifier: GPL-3.0-or-later
using System.Numerics;
using M=System.Numerics.Matrix4x4;

namespace SkyFortressLab;

internal sealed partial class HighDeck
{
    // Same stations as sack() in build_sky_hull_mesh.py. Never run a
    // column through the working deck to reach an imaginary hull floor.
    static readonly (float Z,float Scale)[] skin=[
        (-712,.095f),(-690,.30f),(-650,.48f),(-588,.654f),(-510,.80f),(-414,.898f),(-306,.957f),(-186,.989f),(-64,1),
        (64,1),(186,.996f),(306,.978f),(414,.94f),(510,.868f),(588,.761f),
        (650,.616f),(690,.432f),(714,.20f),(720,.105f)];
    internal readonly List<(float Y,M Pose)> Struts=[];
    internal static float? Envelope(float x,float z)
    {
        if (z<skin[0].Z) return null;
        for(int i=1;i<skin.Length;i++)
        {
            var a=skin[i-1]; var b=skin[i];
            if (z>b.Z) continue;
            float r=a.Scale+(b.Scale-a.Scale)*(z-a.Z)/(b.Z-a.Z);
            float dx=(Math.Abs(x)-677)/117;
            if (Math.Abs(dx)>r*.94f) return null;
            return -24+106*MathF.Sqrt(r*r-dx*dx);
        }
        return null;
    }

    void InitSupports()
    {
        void Brace(float floor,Vector3 a,Vector3 b)
        {
            var v=b-a;
            float length=v.Length();
            if (length<3) return;
            var y=v/length;
            var x=Vector3.Normalize(Vector3.Cross(y,Math.Abs(y.Z)<.9f ? Vector3.UnitZ : Vector3.UnitX));
            var z=Vector3.Cross(x,y);
            // Repeat the lattice on long drops to keep the rivet and band scale.
            int n=(int)MathF.Ceiling(length/38);
            for(int i=0;i<n;i++)
            {
                var origin=a+v*((float)i/n);
                var u=v/(24*n);
                Struts.Add((floor,new(x.X,x.Y,x.Z,0,u.X,u.Y,u.Z,0,z.X,z.Y,z.Z,0,origin.X,origin.Y,origin.Z,1)));
            }
        }

        foreach(var p in Built)
        {
            if (p.Kind.Bare) continue;
            var y=p.Centre.Y;
            int legs=0;
            foreach(int sign in new[]{-1,1})
            foreach(int end in new[]{-1,1})
            {
                float inset=p.Kind.Octagon ? 22 : 6;
                var cap=p.Centre+p.Side*(sign*(p.Kind.Width/2-inset))+p.Dir*(end*(p.Kind.Length/2-inset));
                float? baseY=Envelope(cap.X,cap.Z);
                foreach(var lower in Built)
                {
                    var h=lower.Centre.Y;
                    if (h>=y || h<=baseY || !lower.Flat(cap with {Y=h},-2)) continue;
                    baseY=h;
                }
                if (baseY is not { } h0 || h0>=y-6) continue;
                // Stay clear of the two sliding rotor saddles on each side.
                if (h0<72 && Math.Abs(cap.X)>655 && Math.Abs(Math.Abs(cap.Z)-297)<24) continue;
                // Leave stairs and mounted furniture clear.
                if (Built.Any(s=>s.Kind.Run>0 && Math.Max(s.Lip.Y,s.At.Y)>h0 && Math.Min(s.Lip.Y,s.At.Y)<y &&
                    Math.Abs(Vector3.Dot(cap-s.Foot,s.Side)-Vector3.Dot(cap-s.Foot,s.Dir)*s.Kind.Shift/s.Kind.Run)<19 &&
                    Math.Abs(Vector3.Dot(cap-(s.Foot+s.Lip)*.5f,s.Dir))<s.Kind.Run*.5f+3) ||
                    Obstacles.Any(o=>o.At.Y>=h0-2 && o.At.Y<y-2 &&
                        o.Half.Length()+4>new Vector2(cap.X-o.At.X,cap.Z-o.At.Z).Length())) continue;
                Brace(y,cap with {Y=h0-1},cap-Vector3.UnitY);
                legs++;
            }
            // Over clear air, tie the outer beams back to the supporting
            // edge as a pair of triangular cantilevers, never to the ground.
            if (legs<2)
            foreach(int sign in new[]{-1,1})
            {
                var anchor=p.Lip+p.Side*(sign*8)-Vector3.UnitY*3;
                var knee=anchor+p.Dir*10-Vector3.UnitY*17;
                var hinge=anchor-p.Dir*7;
                if (Array.Find(Built,parent=>parent.Kind.Bare && parent.Joins(p)) is { } stair)
                    hinge.Y-=7f*stair.Kind.Rise/stair.Kind.Run;
                Brace(y,hinge,knee);
                Brace(y,knee,anchor+p.Dir*(p.Kind.Length-6));
            }
        }
    }
}
