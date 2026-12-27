// SPDX-License-Identifier: GPL-3.0-or-later
using System.Numerics;
using M=System.Numerics.Matrix4x4;

namespace SkyFortressLab;

public sealed partial class Rig
{
    static float Ease(float x)
    {
        x=Math.Clamp(x,0,1);
        return x*x*(3-2*x);
    }
    // Cable and hydraulic cylinder meshes are one unit along local +Y.
    void Link(string mesh,Vector3 a,Vector3 b,float radius,M parent)
    {
        var d=b-a;
        float length=d.Length();
        if (length<.001f) return;
        var axis=Vector3.Cross(Vector3.UnitY,d);
        var rot=axis.LengthSquared()<1e-8f ? M.CreateRotationX(d.Y<0 ? MathF.PI : 0) :
            M.CreateFromAxisAngle(Vector3.Normalize(axis),MathF.Atan2(axis.Length(),d.Y));
        Part(mesh,S(radius,length,radius)*rot*M.CreateTranslation(a)*parent);
    }

    internal static Vector3 CableAt(Vector3 a,Vector3 anchor,float deployment,float u)
    {
        float shot=Math.Clamp(deployment/.70f,0,1);
        float slack=Ease((deployment-.60f)/.40f);
        var end=Vector3.Lerp(a,anchor,shot);
        end.Y+=4*shot*(1-shot)*Math.Min(62,(a.Y-anchor.Y)*.52f);
        float sag=Math.Min((a.Y-anchor.Y)*.205f,34)*slack;
        return Vector3.Lerp(a,end,u)-Vector3.UnitY*(4*sag*u*(1-u));
    }

    // The flat hull skin is at -82. Seat the hose inside the lower
    // ferrule of the fixed pump outlet in sky_hold.py (lip at -91).
    internal static Vector3 IntakeRoot(int i)=>new(i==0 ? -160 : 160,-90,-245);
    void DrawIntakes(M parent,ShipView s)
    {
        for(int i=0;i<s.Intakes.Length;i++)
        {
            var foot=s.Intakes[i];
            if (foot==default) continue;
            var root=IntakeRoot(i);
            float f=Ease(s.Moor);
            var end=Vector3.Lerp(root,foot+Vector3.UnitY*7,f);
            var previous=root;
            for(int j=1;j<=12;j++)
            {
                float t=j/12f;
                float bow=MathF.Sin(t*MathF.PI)*f*Math.Min(11,(root.Y-foot.Y)*.05f);
                var p=Vector3.Lerp(root,end,t)+new Vector3((i==0 ? -1 : 1)*bow,0,bow*.55f);
                Link("Hose",previous,p,2.1f,parent);
                previous=p;
            }
            Part("Strainer",M.CreateTranslation(end)*parent);
        }
    }

    void DrawBerth(M parent,ShipView s)
    {
        for(int i=0;i<s.Anchors.Length;i++)
        {
            var a=ShipView.Legs[i];
            var b=s.Anchors[i];
            if (a==b) continue;
            float amount=Math.Clamp((s.Moor-(i%2)*.055f-(i/2)*.075f)/.87f,0,1);
            if (amount<=0) continue;
            var eye=b+Vector3.UnitY*Math.Min(14.5f,(a.Y-b.Y)*.45f);
            var tip=a;
            for(int k=1;k<=14;k++)
            {
                var point=CableAt(a,eye,amount,k/14f);
                Link("Cable",tip,point,.88f,parent);
                tip=point;
            }
            Part("Anchor",M.CreateRotationY(MathF.Atan2(b.X-a.X,b.Z-a.Z))*M.CreateTranslation(tip-(eye-b))*parent);
        }
    }

    internal const int Stages=14;
    void DrawStair(M parent,ShipView s,Deck pose)
    {
        // The cassette lives entirely outside the 600-unit deck lip.
        // Keep every rigid section and the shoe present even at rest.
        const float stage=70;
        float t=Math.Clamp(s.Extension,0,1);
        var hinge=ShipView.Gate;
        Part("Apron",M.CreateTranslation(hinge)*parent);
        var delta=pose.ToLocal(s.Foot)-hinge;
        float launch=Ease(t/.28f), travel=Ease((t-.28f)/.72f);
        float angle=delta.Z>0 ? MathF.Atan2(-delta.Y,delta.Z)*Ease((t-.28f)/.66f) : 0;
        var rotation=M.CreateRotationX(angle);
        var basis=rotation*M.CreateTranslation(hinge)*parent;
        float stroke=Math.Max(0,delta.Length()-stage)*travel;
        float nest=1-Ease((t-.26f)/.74f);
        Vector3 tip=default;
        for (int i=0;i<Stages;i++)
        {
            float u=i/(Stages-1f);
            // Slight overlap at 90m. Thin landings are stepped vertically
            // for storage. Deployed plates cannot share a coplanar face.
            tip=new(0,-2.6f*(1-launch)-u*7.8f*nest+.35f*(1-u)*(1-nest),stage*launch+stroke*u);
            Part("Runner",M.CreateTranslation(tip)*basis);
        }
        var foot=hinge+Vector3.Transform(tip,rotation);
        Part("Shoe",M.CreateTranslation(foot)*parent);
        // Upright folding rope rails collapse along the cradle. The hand
        // lines are thin cables, never a textured runway stretched to fit.
        if (launch<=0) return;
        foreach(int side in new[]{-1,1})
        {
            var top=hinge+new Vector3(side*19,12*launch,0);
            for(int i=1;i<=7;i++)
            {
                float u=i/7f;
                var at=Vector3.Lerp(hinge,foot,u)+Vector3.UnitX*(side*18);
                var next=at+Vector3.UnitY*(launch*(i==7 ? 5 : 11));
                Link("Cable",at,next,.58f,parent);
                Link("Cable",top,next,.42f,parent);
                top=next;
            }
        }
    }
}
