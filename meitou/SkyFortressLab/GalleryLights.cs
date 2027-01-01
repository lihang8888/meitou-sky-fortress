// SPDX-License-Identifier: GPL-3.0-or-later
using Meitou.Data.World;
using Meitou.Modding;
using System.Numerics;
using M=System.Numerics.Matrix4x4;

namespace SkyFortressLab;

public sealed partial class Rig
{
    float lightTime;
    static readonly Vector3[] Lanterns=[
        new(-24,-18,349),new(24,-18,262),new(-24,-18,116),new(24,-18,53),
        new(-24,-18,-116),new(24,-18,-219),new(-246,-18,-205),new(246,-18,92)
    ];

    // Visual clock only. One small fault every 12 real seconds across the
    // entire hold; never multiply the flash rate with simulation speed.
    internal static float SparkAge(float clock,int i)=>(clock+89+36*i)%96;
    internal static bool Spark(Vector3 post,float age,int n,out M transform)
    {
        transform=M.Identity;
        float t=age-n*.014f;
        if (t<0 || t>.65f) return false;
        float a=n*2.4f;
        var velocity=new Vector3(-Math.Sign(post.X)*(6+5*MathF.Cos(a)),3+n%4,9*MathF.Sin(a));
        var at=post+new Vector3(0,16,0)+velocity*t-Vector3.UnitY*(49*t*t);
        if (at.Y<Hold.GalleryY+.5f) return false;
        var axis=Vector3.Normalize(velocity-Vector3.UnitY*(98*t));
        var right=Vector3.Normalize(Vector3.Cross(Vector3.UnitY,axis));
        var up=Vector3.Cross(axis,right);
        transform=M.CreateScale(1-t,.95f-t,1.1f-t)*new M(
            right.X,right.Y,right.Z,0, up.X,up.Y,up.Z,0,
            axis.X,axis.Y,axis.Z,0, at.X,at.Y,at.Z,1);
        return true;
    }

    // Pool work lights at the nearest open grates. No lamps or geometry
    // are attached to solid tiles or left behind after dismantling.
    internal const int WindowBudget=12;
    static readonly string[] windowKeys=Enumerable.Range(0,Deck.Columns*Deck.Rows)
        .Select(i=>"hold/window/"+i).ToArray();
    static readonly string[] windowPlacements=Array.ConvertAll(windowKeys,key=>Deck.ModId+"/"+key);
    internal static void WindowLamps(ModMeshes output,List<WorldLight> lamps,Deck deck,
        int[] windows,Vector3 focus)
    {
        Span<(float distance,int slot)> nearest=stackalloc (float,int)[WindowBudget];
        int count=0;
        for(int row=0;row<Math.Min(windows.Length,Deck.Rows);row++)
        {
            uint bits=(uint)windows[row]&((1u<<Deck.Columns)-1);
            for(;bits!=0;bits&=bits-1)
            {
                int slot=row*Deck.Columns+BitOperations.TrailingZeroCount(bits);
                var p=Deck.Windows[slot].Position;
                float d=Vector3.DistanceSquared(p,focus);
                if (count==WindowBudget && d>=nearest[^1].distance) continue;
                int j=Math.Min(count,WindowBudget-1);
                while(j>0 && nearest[j-1].distance>d) j--;
                if (j<WindowBudget-1 && j<count)
                    nearest[j..Math.Min(count,WindowBudget-1)].CopyTo(nearest[(j+1)..]);
                nearest[j]=(d,slot);
                count=Math.Min(WindowBudget,count+1);
            }
        }
        for(int i=0;i<count;i++)
        {
            int slot=nearest[i].slot;
            string key=windowKeys[slot];
            var p=Deck.Windows[slot].Position;
            // Tuck the strip under the transverse rib and aim inward,
            // keeping the cone below the walking surface.
            var strip=p+new Vector3(0,-4.5f,30);
            output.DrawBuilding(key,Fittings["Indicator"],
                M.CreateScale(4,.65f,.9f)*M.CreateTranslation(strip)*deck.Transform,null,Deck.Id);
            var direction=Vector3.Transform(Vector3.Normalize(new Vector3(0,-1,-.65f)),deck.Rotation);
            lamps.Add(new WorldLight(deck.ToWorld(strip-new Vector3(0,1,1)),
                (slot%Deck.Columns+slot/Deck.Columns)%5==0 ? new(.53f,.78f,.86f) : new(1,.62f,.28f),
                2.15f,85,WorldLightType.Spot,direction,.48f,.88f,1,WorldLightEffect.None,
                WorldLightRule.WhenBuildingOn,false,0,key,"sky",windowPlacements[slot],true));
        }
    }

    void GalleryLamps(Deck deck,bool enabled)
    {
        void Point(string key,Vector3 p,Vector3 rgb,float intensity,float range)
        {
            lights.Add(new WorldLight(deck.ToWorld(p),rgb,intensity,range,
                WorldLightType.Point,-Vector3.UnitY,0,0,1,WorldLightEffect.None,
                WorldLightRule.WhenBuildingOn,false,0,key,"sky",key,true));
        }
        for(int i=0;i<Lanterns.Length;i++)
        {
            var post=Lanterns[i];
            var lamp=post+new Vector3(-Math.Sign(post.X)*7,17,0);
            if (!enabled)
            {
                if (i%2==0) Point("reserve/"+i,lamp,new(1,.35f,.11f),.17f,38);
                continue;
            }
            float age=SparkAge(lightTime,i);
            float power=age switch {<.22f=>.15f,<.38f=>.55f,<.58f=>.26f,<1.1f=>.26f+.74f*(age-.58f)/.52f,_=>1};
            Point("aisle/"+i,lamp,i%3==1 ? new(.52f,.77f,.8f) : new(1,.54f,.22f),power*.78f,59);
            if (age<.22f) Point("contact/"+i,post+Vector3.UnitY*16,new(.62f,.8f,1),1.15f*(1-age/.22f),19);
        }
    }
}
